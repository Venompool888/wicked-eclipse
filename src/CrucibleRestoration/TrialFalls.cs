using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _movementIndex = -1;
        private static int _controllerIndex = -1;

        // Harmony keeps this value local to one call, including nested deaths.
        private readonly record struct TrialFall(RuntimeCharacterReference Owner, FPVector3 Position, int Floor,
            bool RestoreKillZone = false);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixHeroDeath(Frame __0, EntityRef __1, ref Damage __2, out TrialFall __state)
        {
            __state = default;
            if (!_installed) return;
            try
            {
                if (__0 == null || !__0.IsVerified || !__1.IsValid) return;
                var source = __2.Proxy.m_anonymousProxies;
                bool fall = (source & AnonymousProxyTypeFlags.Fall) != 0;
                bool zone = (source & AnonymousProxyTypeFlags.KillZone) != 0;
                bool bounds = (source & AnonymousProxyTypeFlags.Environment) != 0 &&
                    (__2.Flags & DamageFlags.InstaKill) != 0;
                bool drown = (source & AnonymousProxyTypeFlags.Drown) != 0;
                if (drown || !(fall || zone || bounds)) return;
                long playlist = SharedRescuePlaylist(__0);
                if (playlist == 0) return;

                var owner = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                if (!owner.IsValid || !RuntimeCharacterDataAPI.FindAllActiveCharacters(__0).Has(owner) ||
                    !TryReadHero(__0, __1, owner, out var hero) ||
                    TeleportAPI.IsTeleportingOrAboutToTeleport(__0, hero.Player)) return;
                var roster = InfiniteDungeonAPI.GetPerCharacterData(__0);
                int slot = FindCharacterSlot(roster, owner);
                if (slot < 0 || !roster[slot].IsInActiveRun) return;

                var history = ReadGroundHistory(__0, __1, out bool airborne);
                if (history == null || !TrialFallPolicy.IsFall(fall, zone, bounds, history.IsSwimming, airborne)) return;

                int completed = roster[slot].CompletedFloors;
                if (!TryLedge(__0, owner, completed, hero.Position, history.LastSafeGroundedPosition, out var ledge) &&
                    !TryLedge(__0, owner, completed, hero.Position, history.PreviousSafeGroundedPosition, out ledge))
                    return;

                // Only trial one needs a fallback position for echo recovery.
                if (playlist == CoopTrialPolicy.FirstPlaylist) __state = ledge;
                if (!TryPlaceForRescue(__0, __1, playlist, completed, ledge)) return;
                // HeroData tests KillZone independently of ShouldForceRespawn.
                // Only a successfully relocated fighter can take the downed path.
                if (zone)
                {
                    __state = __state with { RestoreKillZone = true };
                    __2.Proxy.m_anonymousProxies &= ~AnonymousProxyTypeFlags.KillZone;
                }
                _logBuffer?.EnqueueInfo($"[coop-rescue] frame={__0.Number} floor={ledge.Floor} safeGround=True");
            }
            catch (Exception ex) { RecordHookFailure(_rescueBreaker, ex); }
        }

        // Damage is passed by reference. Keep the original cause for every
        // caller, including if native death handling raises an exception.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FinalizerHeroDeath(ref Damage __2, TrialFall __state)
        {
            if (__state.RestoreKillZone) __2.Proxy.m_anonymousProxies |= AnonymousProxyTypeFlags.KillZone;
        }

        // SetActiveResurrectionState uses the body to find a free spot, clear
        // falling velocity and sync the interaction trigger. Move it beforehand.
        private static bool TryPlaceForRescue(Frame frame, EntityRef entity, long playlist, int completed, TrialFall ledge)
        {
            if (!frame.IsVerified || !TryGetRescueRoster(frame, entity, playlist, out var fighters) ||
                !fighters.Has(ledge.Owner) || !IsRescueFloor(frame, playlist, completed, ledge.Floor) ||
                !HasRescuingPeer(frame, ledge.Owner, fighters, playlist, ledge.Floor)) return false;
            // TryReadHero already checked both component bits and native sizes.
            int heroIndex = ResolveComponentIndex<HeroComponent>(ref _heroComponentIndex);
            int transformIndex = ResolveComponentIndex<TransformComponent>(ref _transformComponentIndex);
            if (heroIndex < 0 || transformIndex < 0) return false;
            var hero = (HeroComponent*)frame.GetPointer(entity, heroIndex, EcsAccess.Read);
            if (hero == null || hero->CharacterReference != ledge.Owner || hero->IsHardcore) return false;
            var body = (TransformComponent*)frame.GetPointer(entity, transformIndex, EcsAccess.Write);
            if (body == null) return false;
            body->Position = ledge.Position;
            body->SetHasDiscontinuousMovement();
            return true;
        }

        // Read the simulation's own history before resurrection resets movement.
        // MovementComponent is an IL2CPP wrapper. Box a read-only copy.
        private static MovementInternal ReadGroundHistory(Frame frame, EntityRef entity, out bool airborne)
        {
            airborne = false;
            ulong* blocks = stackalloc ulong[8];
            if (!TryGetComponentSetBlocks(frame, entity, blocks)) return null;
            int movement = ResolveComponentIndex<MovementComponent>(ref _movementIndex);
            int controller = ResolveComponentIndex<CharacterControllerComponent>(ref _controllerIndex);
            var klass = Il2CppClassPointerStore<MovementComponent>.NativeClassPtr;
            if (!IsComponentBitSet(blocks, movement) || !IsComponentBitSet(blocks, controller) ||
                !ComponentSizeMatches(klass, MovementComponent.SIZE) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<CharacterControllerComponent>.NativeClassPtr,
                    sizeof(CharacterControllerComponent))) return null;
            var control = (CharacterControllerComponent*)frame.GetPointer(entity, controller, EcsAccess.Read);
            var pointer = frame.GetPointer(entity, movement, EcsAccess.Read);
            if (control == null || pointer == null) return null;
            var boxed = IL2CPP.il2cpp_value_box(klass, (IntPtr)pointer);
            if (boxed == IntPtr.Zero) return null;
            var history = new MovementComponent(boxed).Internal;
            if (history != null) airborne = history.IsFalling || !control->IsGrounded;
            return history;
        }

        private static bool TryLedge(Frame frame, RuntimeCharacterReference owner, int completed,
            FPVector3 death, FPVector3 candidate, out TrialFall ledge)
        {
            ledge = default;
            if (!TrialFallPolicy.IsLedge(death.Y.RawValue, candidate.X.RawValue, candidate.Y.RawValue,
                candidate.Z.RawValue)) return false;
            int floor = InfiniteDungeonAPI.GetFloorIndexForPosition(frame, owner, candidate, out bool lobby);
            if (!TrialFallPolicy.SameFloor(completed, floor, lobby)) return false;
            ledge = new TrialFall(owner, candidate, floor);
            return true;
        }

        // HeroData writes LastDeathPosition during this call. Use the same point
        // for the immediate drop, checkpoint fallback and the pool's floor test.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixHeroDeath(Frame __0, EntityRef __1, TrialFall __state)
        {
            if (!_installed || !_config.AllowCoopReentry || !RecoveryEnabled) return;
            if (__state.Floor > 0)
            {
                try
                {
                    if (__0 == null || !__0.IsVerified || !__1.IsValid) return;
                    int index = ResolveComponentIndex<HeroComponent>(ref _heroComponentIndex);
                    var hero = index < 0 ? null : (HeroComponent*)__0.GetPointer(__1, index, EcsAccess.Write);
                    if (hero != null && hero->CharacterReference == __state.Owner)
                    {
                        hero->LastDeathPosition = __state.Position;
                        _logBuffer?.EnqueueInfo($"[echo-bag] frame={__0.Number} floor={__state.Floor} safeGround=True");
                    }
                }
                catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
            }
            PostfixTrialDeath(__0, __1);
        }
    }
}
