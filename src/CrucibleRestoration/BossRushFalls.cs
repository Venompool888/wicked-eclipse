using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static bool TryGetRushGround(Frame frame, EntityRef entity,
            RuntimeCharacterReference owner, int completed, out FPVector3 position)
        {
            position = default;
            var state = (RushGroundState*)TrialStorage(frame, EcsAccess.Read);
            if (state == null || !state->TryGet(InfiniteDungeonAPI.GetRunId(frame), owner.Raw,
                entity.Raw, completed + 1, out var point)) return false;
            position = new FPVector3(FP.FromRaw(point.X), FP.FromRaw(point.Y), FP.FromRaw(point.Z));
            return true;
        }

        // Called by the verified trial update. Rebuild from the active roster
        // so disconnects, transfers and respawns cannot leave reusable slots.
        private static void UpdateRushGround(Frame frame, RushGroundState* state)
        {
            if (!frame.IsVerified || state != null && !state->Owned) return;
            ulong run = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value == BossRushPolicy.Playlist &&
                SharedRescuePlaylist(frame) == BossRushPolicy.Playlist ? InfiniteDungeonAPI.GetRunId(frame) : 0;
            if (run == 0)
            {
                int instanceIndex = System.Threading.Volatile.Read(ref _instanceIndex);
                if (state != null && instanceIndex >= 0) frame.Remove(InfiniteDungeonAPI.StateEntity(frame), instanceIndex);
                return;
            }

            var previous = state == null ? default : *state;
            var next = RushGroundState.Create(run);
            var active = RuntimeCharacterDataAPI.FindAllActiveCharacters(frame);
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            int count = active.Count();
            for (int i = 0; i < count; i++)
            {
                var owner = active.GetCharacterRef(i);
                if (!owner.IsValid) continue;
                int slot = FindCharacterSlot(roster, owner);
                if (slot < 0 || !roster[slot].IsInActiveRun) continue;
                int completed = roster[slot].CompletedFloors;
                int floor = completed + 1;
                if (!IsRescueFloor(frame, BossRushPolicy.Playlist, completed, floor)) continue;
                var entity = RuntimeCharacterDataAPI.GetCharacterHero(frame, owner);
                if (!TryReadHero(frame, entity, owner, out var hero)) continue;

                // Preserve the prior matching record across transient dead or
                // teleporting ticks (e.g. native fall rewind); only update the
                // coordinates while alive and not teleporting.
                bool teleporting = TeleportAPI.IsTeleportingOrAboutToTeleport(frame, hero.Player);
                var p = hero.Alive && !teleporting ? hero.Position : default;
                bool standing = hero.Alive && !teleporting && IsStandingOnRushGround(frame, entity);
                if (RushGroundState.TryRefreshSlot(ref previous, run, owner.Raw, entity.Raw, floor,
                        hero.Alive, teleporting, p.X.RawValue, p.Y.RawValue, p.Z.RawValue, standing, out var point))
                    next.Record(point);
            }

            if (!next.HasPoints && state == null) return;
            var writable = (RushGroundState*)TrialStorage(frame, EcsAccess.Write, &next);
            if (writable != null && writable->Owned) *writable = next;
        }

        private static bool IsStandingOnRushGround(Frame frame, EntityRef entity)
        {
            var control = (CharacterControllerComponent*)ReadStructComponent<CharacterControllerComponent>(
                frame, entity, ref _controllerIndex);
            if (control == null || !control->Enabled || !control->IsGrounded || control->IsInWater ||
                control->IsOnThinPlatform || (control->GroundSurfaceFlags & (int)MeshTriangleFlags.DamageSurface) != 0)
                return false;
            // Match the native ground-movement check. A wall climb, knockback
            // or roll over the edge must not replace the last walkable point.
            var actions = (ActionComponent*)ReadStructComponent<ActionComponent>(frame, entity, ref _actionComponentIndex);
            return actions != null && actions->IsExecutingGroundMovement(frame);
        }
    }
}
