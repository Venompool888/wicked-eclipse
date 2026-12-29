using System;

namespace CrucibleRestoration
{
    // Quantum.InfiniteDungeonState, OpenBeta 27544212.
    public enum TrialPhase { Locked = 0, Generating = 1, Open = 2, Resetting = 3, Finished = 4 }
    public enum TrialCheck { Proceed, PlayersChanging, Transition, AlreadyOffered, WrongPlaylist, MissingCharacter, MissingFloor, MissingSpawn }
    internal enum OpenEntryAction { Start, Join, Retry, Wait }

    // Build from one verified frame. A hero can already be participating
    // while still in the pool waiting for the first room to load.
    internal struct OpenEntryRoster
    {
        private bool _peerInRun, _livingPeer, _leavingFirstRoom;
        internal bool Participating { get; private set; }
        internal bool PeerStarted { get; private set; }

        internal void Include(bool self, bool inRun, int completed, bool started,
            bool alive = true, bool changingFloor = false)
        {
            if (!inRun) return;
            _leavingFirstRoom |= completed != 0;
            if (self) Participating = true;
            else
            {
                _peerInRun = true;
                // A downed character can keep both native flags until respawn.
                // That prevents a second Start, but cannot authorize a Join.
                if (!alive) return;
                _livingPeer = true;
                _leavingFirstRoom |= changingFloor;
                PeerStarted |= started;
            }
        }

        internal OpenEntryAction Plan(bool transferring, int currentFloor, TrialPhase phase = TrialPhase.Open)
        {
            if (phase is not (TrialPhase.Open or TrialPhase.Locked) ||
                _leavingFirstRoom || transferring || currentFloor > 0) return OpenEntryAction.Wait;
            if (Participating) return OpenEntryAction.Retry;
            if (_peerInRun) return _livingPeer ? OpenEntryAction.Join : OpenEntryAction.Wait;
            return phase == TrialPhase.Open ? OpenEntryAction.Start : OpenEntryAction.Wait;
        }
    }

    public static class CoopTrialPolicy
    {
        public const long FirstPlaylist = 1485587607739743779L;
        internal const long EnterRunAction = 3311094110084308404L;
        internal const long EchoKnightBattle = 2948154980826799008L;
        internal const long EchoKnightFloor = 402881206395237272L;

        // Both trials use BossC. Validate the statue/source pair before looking at
        // the room. In-place resurrection is independent of pool re-entry.
        internal static bool AllowBossRescue(PolicyDecision policy, TrialPhase phase, long statue, long source) =>
            policy.IsCoop && policy.Allowed && phase == TrialPhase.Locked &&
            Matches(policy.Config, statue, source);

        // A battle membership bit can survive a transfer. A fall needs a living
        // ally in the exact room containing the grounded position.
        internal static bool RescueFloorMatches(int floor, long room, int requiredFloor) =>
            floor > 0 && room == EchoKnightFloor && (requiredFloor == 0 || floor == requiredFloor);

        // ResurrectActionData checks the rescuer's HP outside the trial (FP, 16 fractional bits).
        internal static bool CanPayRescueCost(bool alive, bool infinite, long healthRaw) =>
            alive && (infinite || healthRaw > (1L << 16));

        internal static long Expected(EchoTrialConfig config, long key) => key switch
        {
            QuestGateEvaluator.Step011Unlock1stTrial when config?.UnlockTrial1 == true => FirstPlaylist,
            QuestGateEvaluator.Step012Unlock2ndTrial when BossRushPolicy.Enabled(config) => BossRushPolicy.Playlist,
            _ => 0
        };

        internal static bool Supported(EchoTrialConfig config, long source) =>
            (source == FirstPlaylist && config?.UnlockTrial1 == true) ||
            (source == BossRushPolicy.Playlist && BossRushPolicy.Enabled(config));

        internal static bool ShouldDetachDiveTarget(PolicyDecision policy, long source, long action,
            ulong target, bool exists) =>
            action == EnterRunAction && target != 0 && !exists &&
            policy.Config?.HookPoolDive == true && Supported(policy.Config, source);

        internal static bool UseFirstRoomGroup(PolicyDecision policy, long source, int activePlayers) =>
            policy.IsCoop && activePlayers > 1 && Supported(policy.Config, source);

        internal static bool Matches(EchoTrialConfig config, long key, long source) =>
            source != 0 && source == Expected(config, key);

        // StartRunForCharacter reintegrates the room even when it skips UpdateStreaming.
        // Let the verified replay own both writes, including on ordinary first entry.
        internal static bool SkipPredictedPoolTrigger(PolicyDecision policy, bool verified, long source) =>
            policy.IsCoop && !verified && Supported(policy.Config, source);

        // A transfer can outlive the altar selection. The active playlist still
        // owns the shared BossC node even if the selection has already cleared.
        internal static bool SkipPredictedRushTransfer(PolicyDecision policy, bool verified, long source) =>
            source == BossRushPolicy.Playlist && SkipPredictedPoolTrigger(policy, verified, source);

        internal static bool ExecutePredictedRushTransferGuard(
            PolicyDecision policy,
            bool verified,
            Func<long> readSource,
            Action<Exception> onError = null)
        {
            if (verified || !policy.IsCoop || !BossRushPolicy.Enabled(policy.Config)) return true;
            try
            {
                return !SkipPredictedRushTransfer(policy, verified, readSource());
            }
            catch (Exception ex)
            {
                // The diagnostics sink can be disposed independently of the
                // frame. Its failure must not reach the native fall-through.
                try { onError?.Invoke(ex); }
                catch (Exception) { }
                // A failed read during prediction cannot authorize a shared
                // write. The verified replay always executes the native path.
                return false;
            }
        }

        // The two legacy teleports call UpdateStreaming(forceNuggetUpdate: true)
        // even during prediction. Its payload requests belong to SharedVerifiedData.
        // Never carry this decision forward to another evaluation of the same frame.
        // The source owns the shared payload even when the statue key is being reset.
        public static bool SkipPredictedStreaming(PolicyDecision policy, bool verified, bool forced, long source) =>
            forced && SkipPredictedPoolTrigger(policy, verified, source);

        // Null leaves the interaction to the native pool.
        internal static TrialCheck? CheckPoolAdmission(EchoTrialConfig config, int active, int connected,
            TrialPhase phase, long source, long key)
        {
            long expected = Expected(config, key);
            // The altar can clear during a queued dive. Its existing source
            // still owns the pool until the route itself has been released.
            if (expected == 0 && !Supported(config, source)) return null;
            return CheckEntry(active, connected, phase, source, expected);
        }

        public static TrialCheck CheckEntry(int active, int connected, TrialPhase phase, long source,
            long expected = FirstPlaylist)
        {
            var check = CheckRosterAndPhase(active, connected, phase);
            if (check != TrialCheck.Proceed) return check;
            return source != 0 && source == expected ? TrialCheck.Proceed : TrialCheck.WrongPlaylist;
        }

        public static TrialCheck CheckDestination(int index, long floor, long chunk, long spawn)
        {
            if (index < 0 || floor == 0 || chunk == 0) return TrialCheck.MissingFloor;
            return spawn == 0 ? TrialCheck.MissingSpawn : TrialCheck.Proceed;
        }

        private static TrialCheck CheckRosterAndPhase(int active, int connected, TrialPhase phase)
        {
            if (active <= 0 || active != connected) return TrialCheck.PlayersChanging;
            // Vanilla switches Open -> Locked when the first player arrives. The
            // remaining players must still be able to join under the native checks.
            return phase is TrialPhase.Locked or TrialPhase.Open ? TrialCheck.Proceed : TrialCheck.Transition;
        }

        // Each supported statue has one playlist for every offering level. Check it *before*
        // TryPayForRunOffering. A missing mapping otherwise falls back to a random playlist.
        public static TrialCheck CheckOffering(int active, int connected, TrialPhase phase, long pending, long playlist,
            bool encounterPending = false, long expectedPlaylist = FirstPlaylist)
        {
            var check = CheckRosterAndPhase(active, connected, phase);
            if (check != TrialCheck.Proceed) return check;
            if (pending != 0 || encounterPending) return TrialCheck.AlreadyOffered;
            return playlist != 0 && playlist == expectedPlaylist ? TrialCheck.Proceed : TrialCheck.WrongPlaylist;
        }
    }
}
