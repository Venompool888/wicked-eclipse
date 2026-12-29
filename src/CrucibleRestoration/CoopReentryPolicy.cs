using System;

namespace CrucibleRestoration
{
    internal enum ReentryDecision { Native, Return, NoSurvivor, Transition, MissingDestination, Unavailable }
    internal enum PoolAction { Native, Stay, Teleport }

    internal readonly record struct ReentryMember(
        int Character, bool InRun, bool Alive, bool InTransit, int Floor, int Completed, bool Started);

    // Captures the active DirectorSystem.OnHeroRespawned dispatch on the current thread so
    // EndRunAndLeaveInstancedRealm receives the exact RespawnInfo without hooking the 8-byte
    // InfiniteDungeonDirector.OnHeroRespawned tail-jump stub.
    internal readonly record struct HeroRespawnScope(IntPtr FramePointer, ulong HeroRaw, int RespawnInfo, bool Active)
    {
        // Suspend before touching the frame. Even a nested dispatch whose
        // arguments cannot be read must shadow the caller until its finalizer.
        internal static HeroRespawnScope Suspend(ref HeroRespawnScope current)
        {
            var previous = current;
            current = default;
            return previous;
        }

        internal static HeroRespawnScope Enter(IntPtr framePointer, ulong heroRaw, int respawnInfo) =>
            framePointer != IntPtr.Zero && heroRaw != 0 ? new(framePointer, heroRaw, respawnInfo, true) : default;

        internal bool TryMatch(IntPtr framePointer, ulong heroRaw, out int respawnInfo)
        {
            if (Active && FramePointer == framePointer && HeroRaw == heroRaw)
            {
                respawnInfo = RespawnInfo;
                return true;
            }

            respawnInfo = 0;
            return false;
        }
    }

    internal static class CoopReentryPolicy
    {
        internal static bool ShowReturnHint(long pool, bool canInteract, ReentryDecision decision) =>
            pool == EchoTrialPolicy.CrucibleEntrancePoolGuid && canInteract && decision == ReentryDecision.Return;

        // Only Trial 1 uses per-player boon shops. Boss Rush has no boon shop,
        // so post-death reentry must neither require CurrentShop nor roll cards.
        internal static bool UsesBoonShop(long source) => source == CoopTrialPolicy.FirstPlaylist;

        internal static bool HasRequiredShop(long source, bool diedInTrial, bool hasShop) =>
            !diedInTrial || !UsesBoonShop(source) || hasShop;

        // Boss Rush's final room is the reward room (FloorType == 4). After a
        // player exits back to the atrium, do not advertise a stale reentry back
        // into the reward room while teammates finish looting.
        internal static bool CanReenterFloor(long source, int targetFloor) =>
            targetFloor > 0 && (source != BossRushPolicy.Playlist || targetFloor < BossRushPolicy.LastRoom);

        // A missing shop is not an empty one. Even a single remaining card
        // means the native roll (or a partially bought shop) must survive.
        internal static bool NeedsBoonSet(int floor, long[] offers)
        {
            if (floor <= 0 || offers == null) return false;
            foreach (long id in offers)
                if (id != 0) return false;
            return true;
        }

        internal static PoolAction PlanInteraction(ReentryDecision decision, bool verified) => decision switch
        {
            ReentryDecision.Native => PoolAction.Native,
            ReentryDecision.Return when verified => PoolAction.Teleport,
            _ => PoolAction.Stay
        };

        internal static bool CanBeginFloorChange(bool otherInRun, bool otherTeleporting) =>
            !otherInRun || !otherTeleporting;

        internal static ReentryDecision CheckLanding(bool changingFloor, bool integrated) =>
            changingFloor || !integrated ? ReentryDecision.Transition : ReentryDecision.Return;

        // Boss Rush reuses BossC across all 7 fights. Wait until BossBucket's
        // integrated nugget matches the survivor's floor and is active, stable, and not busy.
        internal static ReentryDecision CheckBossRushLanding(
            bool changingFloor,
            bool chunkIntegrated,
            int floor,
            long integratedNugget,
            bool bucketActiveAndStable,
            bool bucketBusy)
        {
            if (changingFloor || !chunkIntegrated) return ReentryDecision.Transition;
            return BossRushRoomPolicy.IsBucketReadyForRebind(floor, integratedNugget, bucketActiveAndStable, bucketBusy)
                ? ReentryDecision.Return
                : ReentryDecision.Transition;
        }

        internal static bool Enabled(PolicyDecision policy, TrialPhase phase, long statue, long source) =>
            policy.IsCoop && phase == TrialPhase.Locked &&
            policy.TrialRules(true, phase, statue, source)?.AllowCoopReentry == true;

        // Arriving for the first time and returning after a death have different
        // permissions. Neither may restart the first fight for the rest of the party.
        internal static ReentryDecision PlanJoin(bool allowRespawn, bool liveFirstRoom, bool diedInTrial) =>
            diedInTrial
                ? (allowRespawn ? ReentryDecision.Return : ReentryDecision.Unavailable)
                : (liveFirstRoom ? ReentryDecision.Return : ReentryDecision.Native);

        // HealthSystem stamps the respawn in PersistentClock ticks. The director
        // stores the start as frame count * FP delta. Reconstruct the two session
        // tick readings separately, as TimeAPI.GetSessionTime does in 27544212.
        internal static bool RespawnedDuringRun(ulong runId, long startRaw, long deltaRaw,
            int frames, int rate, long nowTicks, long respawnTicks)
        {
            if (runId == 0 || startRaw <= 0 || deltaRaw <= 0 || frames <= 0 || rate <= 0 ||
                respawnTicks <= 0 || respawnTicks > nowTicks || startRaw % deltaRaw != 0) return false;
            long firstFrame = startRaw / deltaRaw;
            if (firstFrame >= frames) return false;
            long elapsed = frames * TimeSpan.TicksPerSecond / rate - firstFrame * TimeSpan.TicksPerSecond / rate;
            return nowTicks - respawnTicks < elapsed;
        }

        // Index zero is the atrium. Only actual living participants count. If the
        // party is between floors wait for a single consistent destination.
        internal static ReentryDecision FindSurvivor(int returning, int deathFloor,
            ReadOnlySpan<ReentryMember> members, out ReentryMember anchor)
        {
            anchor = default;
            if (returning <= 0 || deathFloor <= 0) return ReentryDecision.Unavailable;
            foreach (var member in members)
            {
                if (member.Character <= 0 || member.Character == returning || !member.InRun || !member.Alive) continue;
                if (member.InTransit || member.Floor <= 0 || member.Completed != member.Floor - 1 ||
                    member.Floor < deathFloor || (anchor.Floor > 0 && anchor.Floor != member.Floor))
                {
                    anchor = default;
                    return ReentryDecision.Transition;
                }
                // Prefer a fighter over someone still at the door. The selected
                // character is also used to resolve the repeated arena's spawn.
                if (anchor.Floor == 0 || (member.Started && !anchor.Started) ||
                    (member.Started == anchor.Started && member.Character < anchor.Character))
                    anchor = member;
            }
            return anchor.Floor == 0 ? ReentryDecision.NoSurvivor : ReentryDecision.Return;
        }
    }
}
