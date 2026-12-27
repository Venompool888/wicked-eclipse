using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _instanceIndex = -1;
        private static int _instanceTypeIndex = -1;
        private static HookCircuitBreaker _recoveryBreaker;
        private static bool RecoveryEnabled => _config.DropEchoBag || _config.KeepEchoBoons;

        // The first-floor signal also grants starting currency. Scope the
        // suppression to the synchronous signal for the returning hero alone.
        [ThreadStatic] private static (IntPtr Frame, int Owner) _returningToFirstFloor;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixFirstFloorAward(Frame __0, RuntimeCharacterReference __1) =>
            _returningToFirstFloor.Frame == IntPtr.Zero || __0 == null ||
            _returningToFirstFloor.Frame != __0.Pointer || _returningToFirstFloor.Owner != __1.Raw;

        // Store the claim in the Quantum frame. A client joining mid-run must see
        // exactly the same uncollected amounts as the original participants.
        private static EchoRecoveryState* Recovery(Frame frame, EcsAccess access, ulong createFor = 0)
        {
            var entity = InfiniteDungeonAPI.StateEntity(frame);
            ulong* blocks = stackalloc ulong[8];
            if (!entity.IsValid || !TryGetComponentSetBlocks(frame, entity, blocks)) return null;
            int index = ResolveComponentIndex<EntityInstanceData128Component>(ref _instanceIndex);
            int type = ResolveComponentIndex<EntityInstanceDataTypeComponent>(ref _instanceTypeIndex);
            if ((uint)index >= 512 || (uint)type >= 512 || IsComponentBitSet(blocks, type) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<EntityInstanceData128Component>.NativeClassPtr,
                    sizeof(EchoRecoveryState))) return null;
            if (!IsComponentBitSet(blocks, index))
            {
                if (createFor == 0 || access != EcsAccess.Write || !frame.IsVerified) return null;
                var initial = EchoRecoveryState.Create(createFor);
                if (frame.Set(entity, index, &initial) != SetResult.ComponentAdded) return null;
            }
            var data = (EchoRecoveryState*)frame.GetPointer(entity, index, access);
            return data != null && data->Owned ? data : null;
        }

        private static ulong RecoveryRun(Frame frame) =>
            _config.AllowCoopReentry && IsSharedFirstRun(frame) ? InfiniteDungeonAPI.GetRunId(frame) : 0;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTrialDeath(Frame __0, EntityRef __1)
        {
            if (!_installed) return;
            try
            {
                if (__0 == null || !__0.IsVerified || !__1.IsValid) return;
                ulong run = RecoveryRun(__0);
                if (run == 0) return;
                var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                if (!character.IsValid || !TryReadHero(__0, __1, character, out var hero)) return;
                // Being downed is reversible. In the rescue arena only commit
                // the new death at the checkpoint, keeping an older bag intact.
                if (hero.Rescuable || (TryGetEchoKnightFight(__0, __1, out var fighters) && fighters.Has(character)))
                    return;
                RecordDrop(__0, run, character, hero.LastDeath);
            }
            catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
        }

        private static void RecordDrop(Frame frame, ulong run, RuntimeCharacterReference character, FPVector3 position)
        {
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            int slot = FindCharacterSlot(roster, character);
            if (slot < 0 || !roster[slot].IsInActiveRun) return;
            int floor = InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, position, out bool lobby);
            if (lobby || floor <= 0) return;
            int amount = _config.DropEchoBag ? roster[slot].ExperiencePoints : 0;
            var state = Recovery(frame, EcsAccess.Write, amount > 0 || _config.KeepEchoBoons ? run : 0);
            if (state == null)
            {
                if (amount > 0 || _config.KeepEchoBoons)
                    _logBuffer?.EnqueueWarning("[echo-recovery] Trial instance storage unavailable.");
                return;
            }
            if (state->Run != run)
            {
                var expired = *state;
                *state = EchoRecoveryState.Create(run);
                ReleaseAllBoons(frame, expired);
                state = Recovery(frame, EcsAccess.Write);
                if (state == null) return;
            }
            var slots = EchoRecoveryState.Slots(ref *state);
            int index = EchoRecoveryState.Find(slots, character.Raw, true);
            if (index < 0) return;
            var bag = EchoBag.Drop(character.Raw, floor, amount,
                position.X.RawValue, position.Y.RawValue, position.Z.RawValue);
            var replaced = slots[index];
            slots[index] = bag;
            ReleaseBoons(frame, run, replaced);
            if (_config.KeepEchoBoons)
                CaptureBoons(frame, run, character, roster[slot], floor, index);
            if (bag.Amount > 0)
                _logBuffer?.EnqueueInfo($"[echo-bag] frame={frame.Number} floor={floor} dropped={bag.Amount}");
        }

        // Called before native checkpoint cleanup. A death that went directly
        // to respawn can still use LastDeathPosition and the original balance.
        private static void BeforeTrialRespawn(Frame frame, EntityRef entity, RespawnInfo info)
        {
            if (!RecoveryEnabled || !frame.IsVerified || info != RespawnInfo.RespawnAtCheckpoint) return;
            ulong run = RecoveryRun(frame);
            if (run == 0) return;
            var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(frame, entity);
            if (!character.IsValid) return;
            var state = Recovery(frame, EcsAccess.Read);
            if (state != null && state->Run == run)
            {
                var slots = EchoRecoveryState.Slots(ref *state);
                int index = EchoRecoveryState.Find(slots, character.Raw);
                if (index >= 0 && slots[index].Phase == EchoBagPhase.Fallen) return;
            }
            if (TryReadHero(frame, entity, character, out var hero))
                RecordDrop(frame, run, character, hero.LastDeath);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTrialEndRunOnRespawn(Frame __0, EntityRef __1)
        {
            if (!_installed || !_activeHeroRespawn.Active) return;
            try
            {
                if (__0 == null || !__0.IsVerified || !__1.IsValid ||
                    !_activeHeroRespawn.TryMatch(__0.Pointer, __1.Raw, out int infoValue)) return;
                var info = (RespawnInfo)infoValue;
                ulong run = RecoveryRun(__0);
                if (run == 0) return;
                var state = Recovery(__0, EcsAccess.Write);
                if (state == null || state->Run != run) return;
                var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                var slots = EchoRecoveryState.Slots(ref *state);
                int index = EchoRecoveryState.Find(slots, character.Raw);
                if (index < 0) return;
                var roster = InfiniteDungeonAPI.GetPerCharacterData(__0);
                int slot = FindCharacterSlot(roster, character);
                bool cleared = info == RespawnInfo.RespawnAtCheckpoint && slot >= 0 && !roster[slot].IsInActiveRun;
                var previous = slots[index];
                if (cleared && roster[slot].ExperiencePoints != 0) slots[index].Amount = 0;
                slots[index].Respawn(cleared);
                if (!cleared) ReleaseBoons(__0, run, previous);
            }
            catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
        }

        private static void AcceptRecovery(Frame frame, RuntimeCharacterReference character, int floor)
        {
            if (!RecoveryEnabled || !frame.IsVerified) return;
            var state = Recovery(frame, EcsAccess.Write);
            if (state == null || state->Run != InfiniteDungeonAPI.GetRunId(frame)) return;
            var slots = EchoRecoveryState.Slots(ref *state);
            int index = EchoRecoveryState.Find(slots, character.Raw);
            if (index < 0) return;
            var pending = slots[index];
            if (slots[index].Return(floor) != 0)
                RestoreBoons(frame, state->Run, character, pending);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTrialRecoveryUpdate(Frame __0)
        {
            if (!_installed) return;
            try
            {
                if (__0 == null || !__0.IsVerified) return;
                var state = Recovery(__0, EcsAccess.Read);
                if (state == null) return;
                ulong run = RecoveryRun(__0);
                if (run == 0 || state->Run != run)
                {
                    var expired = *state;
                    if (__0.Remove(InfiniteDungeonAPI.StateEntity(__0), _instanceIndex))
                        ReleaseAllBoons(__0, expired);
                    return;
                }

                var active = RuntimeCharacterDataAPI.FindAllActiveCharacters(__0);
                var roster = InfiniteDungeonAPI.GetPerCharacterData(__0);
                var snapshot = *state;
                var slots = EchoRecoveryState.Slots(ref snapshot);
                for (int i = 0; i < slots.Length; i++)
                {
                    var bag = slots[i];
                    if (bag.Owner == 0) continue;
                    var owner = new RuntimeCharacterReference { Raw = bag.Owner };
                    int slot = FindCharacterSlot(roster, owner);
                    if (slot < 0 || !active.Has(owner))
                    {
                        var orphan = Recovery(__0, EcsAccess.Write);
                        if (orphan != null)
                        {
                            EchoRecoveryState.Slots(ref *orphan)[i] = default;
                            ReleaseBoons(__0, run, bag);
                        }
                        continue;
                    }
                    if (bag.Phase != EchoBagPhase.Returned) continue;
                    var progress = roster[slot];
                    if (!progress.IsInActiveRun || progress.CompletedFloors != bag.Floor - 1) continue;
                    var entity = RuntimeCharacterDataAPI.GetCharacterHero(__0, owner);
                    if (!TryReadHero(__0, entity, owner, out var hero) || !hero.Alive ||
                        TeleportAPI.IsTeleportingOrAboutToTeleport(__0, hero.Player)) continue;
                    var p = hero.Position;
                    int floor = InfiniteDungeonAPI.GetFloorIndexForPosition(__0, owner, p, out bool lobby);
                    if (!bag.TryCollect(owner.Raw, floor, !lobby, p.X.RawValue, p.Y.RawValue, p.Z.RawValue,
                        progress.ExperiencePoints, out int balance)) continue;

                    // AwardExperiencePoints would also increment the lifetime
                    // total and fire the earned signal a second time.
                    var writable = Recovery(__0, EcsAccess.Write);
                    if (writable == null) continue;
                    progress.ExperiencePoints = balance;
                    roster[slot] = progress;
                    EchoRecoveryState.Slots(ref *writable)[i] = default;
                    _logBuffer?.EnqueueInfo($"[echo-bag] frame={__0.Number} floor={bag.Floor} returned={bag.Amount}");
                }
            }
            catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
        }

        // Unity runs on the main thread. This view never authorizes a pickup.
        internal static void UpdateBagView()
        {
            try
            {
                var frame = ViewFrame.ActiveNoAssertMaybeNull?.GetQtnVerified();
                var state = frame == null ? null : Recovery(frame, EcsAccess.Read);
                var markers = Array.Empty<EchoBagMarker>();
                if (state != null && state->Run == RecoveryRun(frame))
                {
                    int floor = InfiniteDungeonAPI.GetCurrentFloorIndex(frame);
                    var slots = EchoRecoveryState.Slots(ref *state);
                    int count = 0;
                    foreach (var bag in slots)
                        if (bag.Amount > 0 && bag.Floor == floor) count++;
                    if (count > 0)
                    {
                        markers = new EchoBagMarker[count];
                        int i = 0;
                        foreach (var bag in slots)
                            if (bag.Amount > 0 && bag.Floor == floor)
                                markers[i++] = new EchoBagMarker(bag.Owner, bag.X / 256f, bag.Y / 256f, bag.Z / 256f);
                    }
                }
                EchoBagView.Update(markers);
            }
            catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
        }
    }
}
