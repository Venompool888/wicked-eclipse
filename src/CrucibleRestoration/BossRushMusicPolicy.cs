using System;
using System.Collections.Generic;

namespace CrucibleRestoration
{
    internal readonly record struct StoryBossMusicTarget(
        int Floor,
        string BossLabel,
        long BossCStrategyGuid,
        long StoryStrategyGuid,
        string StateGuidText,
        ulong StateGuidData1,
        ulong StateGuidData2,
        uint StateId)
    {
        internal string GroupGuidText => BossRushMusicPolicy.BossMusicGroupGuidText;
        internal ulong GroupGuidData1 => BossRushMusicPolicy.BossMusicGroupData1;
        internal ulong GroupGuidData2 => BossRushMusicPolicy.BossMusicGroupData2;
        internal uint GroupId => BossRushMusicPolicy.BossMusicGroupId;
    }

    // Pure offline mapping from Trial 2 Boss Rush (BossC) strategy GUIDs to
    // OpenBeta Story boss Wwise State descriptors inside always-loaded Music.pck.
    internal static class BossRushMusicPolicy
    {
        // Wwise State Group `musicBoss` in Packages/Music.pck.
        internal const string BossMusicGroupGuidText = "A7FE8B94-A5BE-4556-8CF5-D1043081C5E8";
        internal const ulong BossMusicGroupData1 = 4996363074894990228UL;
        internal const ulong BossMusicGroupData2 = 16772954430450562444UL;
        internal const uint BossMusicGroupId = 2935806393u;

        // BossC director strategy asset GUIDs (OpenBeta).
        internal const long Floor1WarrickStrategyGuid = 1379353382702939381L;
        internal const long Floor2RivenTwinsStrategyGuid = 3484702256751323333L;
        internal const long Floor3SewerDarakStrategyGuid = 3966694298083862108L;
        internal const long Floor4LostHuntressDonorAStrategyGuid = 220368044461660881L;
        internal const long Floor5CaretakerDonorBStrategyGuid = 584547528318145847L;
        internal const long Floor6EchoKnightStrategyGuid = 2948154980826799008L;
        internal const long Floor7BrokenVowStrategyGuid = 3763531183571783452L;

        // BossC arena BossBattleZone m_zoneId values (OpenBeta interactives scenes).
        internal const int Floor1WarrickZoneId = 414716789;
        internal const int Floor2RivenTwinsZoneId = 1994980528;
        internal const int Floor3SewerDarakZoneId = -1457271000;
        internal const int Floor4PlagueBearDonorAZoneId = -1626030785;
        internal const int Floor5CaretakerDonorBZoneId = -874381071;
        internal const int Floor6EchoKnightZoneId = -908706334;
        internal const int Floor7BrokenVowZoneId = 1129824205;

        // Story director strategy asset GUIDs (OpenBeta) for optional live asset lookup.
        internal const long StoryWarrickStrategyGuid = 71944678000728249L;
        internal const long StoryRivenTwinsStrategyGuid = 3165564968491659905L;
        internal const long StorySewerDarakStrategyGuid = 1856272989380713448L;
        internal const long StoryPlagueBearStrategyGuid = 2269303412806068251L;
        internal const long StoryCaretakerStrategyGuid = 193589286115033219L;

        private static readonly StoryBossMusicTarget Floor1Warrick = new(
            Floor: 1,
            BossLabel: "Warrick",
            BossCStrategyGuid: Floor1WarrickStrategyGuid,
            StoryStrategyGuid: StoryWarrickStrategyGuid,
            StateGuidText: "DF8CA81D-F954-40C4-9A88-C60ADBCB6566",
            StateGuidData1: 4667129256785782813UL,
            StateGuidData2: 7378527706155485338UL,
            StateId: 1558041638u);

        private static readonly StoryBossMusicTarget Floor2RivenTwins = new(
            Floor: 2,
            BossLabel: "RivenTwins",
            BossCStrategyGuid: Floor2RivenTwinsStrategyGuid,
            StoryStrategyGuid: StoryRivenTwinsStrategyGuid,
            StateGuidText: "ABE71A4D-178E-4FD7-9CE2-7A32C62C6DE3",
            StateGuidData1: 5753092950525942349UL,
            StateGuidData2: 16387803848833163932UL,
            StateId: 1941444726u);

        private static readonly StoryBossMusicTarget Floor3SewerDarak = new(
            Floor: 3,
            BossLabel: "SewerDarak",
            BossCStrategyGuid: Floor3SewerDarakStrategyGuid,
            StoryStrategyGuid: StorySewerDarakStrategyGuid,
            StateGuidText: "631BF9B5-6EF8-42AD-A0AB-691F691D4B0F",
            StateGuidData1: 4804618390567909813UL,
            StateGuidData2: 1102006871158008736UL,
            StateId: 2485388143u);

        private static readonly StoryBossMusicTarget Floor4PlagueBear = new(
            Floor: 4,
            BossLabel: "PlagueBear",
            BossCStrategyGuid: Floor4LostHuntressDonorAStrategyGuid,
            StoryStrategyGuid: StoryPlagueBearStrategyGuid,
            StateGuidText: "39BC62EC-E26C-4163-BC6A-74869BE21834",
            StateGuidData1: 4711858589612663532UL,
            StateGuidData2: 3753999447016893116UL,
            StateId: 3449407729u);

        private static readonly StoryBossMusicTarget Floor5Caretaker = new(
            Floor: 5,
            BossLabel: "Caretaker",
            BossCStrategyGuid: Floor5CaretakerDonorBStrategyGuid,
            StoryStrategyGuid: StoryCaretakerStrategyGuid,
            StateGuidText: "295C0FDA-9566-4369-A2C7-9008C8352AC2",
            StateGuidData1: 4857577939108892634UL,
            StateGuidData2: 13991054325633304482UL,
            StateId: 3860983935u);

        /// <summary>
        /// Resolve the Story boss Wwise State override for floors 1-5 during an active Boss Rush.
        /// Explicitly passes through Floor 6 (Echo Knight, native 970093893), Floor 7 (Broken Vow, untouched),
        /// non-BossRush sessions, and unknown/zero strategy GUIDs.
        /// </summary>
        internal static bool TryResolveStoryBossMusic(bool isBossRush, long strategyGuid, out StoryBossMusicTarget target)
        {
            if (!isBossRush || strategyGuid <= 0L)
            {
                target = default;
                return false;
            }

            switch (strategyGuid)
            {
                case Floor1WarrickStrategyGuid:
                    target = Floor1Warrick;
                    return true;
                case Floor2RivenTwinsStrategyGuid:
                    target = Floor2RivenTwins;
                    return true;
                case Floor3SewerDarakStrategyGuid:
                    target = Floor3SewerDarak;
                    return true;
                case Floor4LostHuntressDonorAStrategyGuid:
                    target = Floor4PlagueBear;
                    return true;
                case Floor5CaretakerDonorBStrategyGuid:
                    target = Floor5Caretaker;
                    return true;
                case Floor6EchoKnightStrategyGuid:
                case Floor7BrokenVowStrategyGuid:
                default:
                    target = default;
                    return false;
            }
        }

        /// <summary>
        /// Scope music override strictly to a verified active Trial 2 Boss Rush session.
        /// </summary>
        internal static bool TryResolveStoryBossMusic(
            EchoTrialConfig config,
            TrialPhase phase,
            long playlistKey,
            long sourcePlaylist,
            bool isBossRushMode,
            long strategyGuid,
            out StoryBossMusicTarget target) =>
            TryResolveStoryBossMusic(
                isBossRushMode && BossRushPolicy.Active(config, phase, playlistKey, sourcePlaylist),
                strategyGuid,
                out target);

        /// <summary>
        /// Confirm that a live or constructed StateReference resolved to the exact verified Wwise IDs.
        /// </summary>
        internal static bool IsResolvedStateValid(StoryBossMusicTarget target, uint resolvedStateId, uint resolvedGroupId) =>
            target.StateId != 0u &&
            resolvedStateId == target.StateId &&
            resolvedGroupId == BossMusicGroupId;

        /// <summary>
        /// Identify any Trial 2 Boss Rush (BossC) floor strategy GUID (F1-F7).
        /// </summary>
        internal static bool IsBossRushFloorStrategy(long strategyGuid) =>
            strategyGuid switch
            {
                Floor1WarrickStrategyGuid => true,
                Floor2RivenTwinsStrategyGuid => true,
                Floor3SewerDarakStrategyGuid => true,
                Floor4LostHuntressDonorAStrategyGuid => true,
                Floor5CaretakerDonorBStrategyGuid => true,
                Floor6EchoKnightStrategyGuid => true,
                Floor7BrokenVowStrategyGuid => true,
                _ => false,
            };

        /// <summary>
        /// Suppress legacy BossC F1-F5 BossBattleZone WwiseStateAnimator musicBoss writes
        /// (OnStartPlayback/OnStopPlayback) so scene timelines cannot clobber Story boss BGM
        /// or prematurely cut off death cadence. Explicitly leaves F6, F7 Broken Vow,
        /// non-BossRush sessions, unknown zones, and non-musicBoss state groups untouched.
        /// </summary>
        internal static bool ShouldSuppressZoneMusicAnimator(bool isBossRush, uint groupId, int zoneId)
        {
            if (!isBossRush || groupId != BossMusicGroupId) return false;

            return zoneId switch
            {
                Floor1WarrickZoneId => true,
                Floor2RivenTwinsZoneId => true,
                Floor3SewerDarakZoneId => true,
                Floor4PlagueBearDonorAZoneId => true,
                Floor5CaretakerDonorBZoneId => true,
                Floor6EchoKnightZoneId => false,
                Floor7BrokenVowZoneId => false,
                _ => false,
            };
        }

        /// <summary>
        /// Detects Boss Rush floor transitions and death-cadence completions per PlayerMusicManager
        /// instance so stale native m_bossTypeId / m_bossPhaseId caches are cleared once per
        /// transition (never every tick), while preserving F7 Broken Vow m_bossTypeId.
        /// </summary>
        internal sealed class FloorMusicCacheResetTracker
        {
            private bool _hasLast;
            private long _lastCoreKey;
            private long _lastStrategyGuid;
            private bool _lastWaitForDeathCadence;

            internal (bool ResetTypeId, bool ResetPhaseId) Evaluate(
                long coreKey,
                long strategyGuid,
                bool waitForDeathCadence)
            {
                if (coreKey == 0L || !IsBossRushFloorStrategy(strategyGuid))
                {
                    return (false, false);
                }

                bool floorOrCoreChanged = !_hasLast ||
                    _lastCoreKey != coreKey ||
                    _lastStrategyGuid != strategyGuid;
                bool deathCadenceEnded = !floorOrCoreChanged &&
                    _lastWaitForDeathCadence &&
                    !waitForDeathCadence;

                _hasLast = true;
                _lastCoreKey = coreKey;
                _lastStrategyGuid = strategyGuid;
                _lastWaitForDeathCadence = waitForDeathCadence;

                if (!floorOrCoreChanged && !deathCadenceEnded)
                {
                    return (false, false);
                }

                bool resetTypeId = strategyGuid != Floor7BrokenVowStrategyGuid;
                return (resetTypeId, true);
            }

            internal void Clear()
            {
                _hasLast = false;
                _lastCoreKey = 0L;
                _lastStrategyGuid = 0L;
                _lastWaitForDeathCadence = false;
            }
        }

        internal const int DefaultMaxResolveRetries = 3;
        internal const long DefaultRetryCooldownMs = 1000L;

        /// <summary>
        /// Bounds per-strategy StateReference build/resolve retries with a cooldown and session latch
        /// so a missing or incompatible Wwise state never retries on every tick.
        /// </summary>
        internal sealed class StrategyResolveRetryTracker
        {
            private readonly struct FailureState
            {
                internal readonly int FailureCount;
                internal readonly long LastFailureMs;

                internal FailureState(int failureCount, long lastFailureMs)
                {
                    FailureCount = failureCount;
                    LastFailureMs = lastFailureMs;
                }
            }

            private readonly Dictionary<long, FailureState> _failures = new(5);
            private readonly int _maxAttempts;
            private readonly long _cooldownMs;

            internal StrategyResolveRetryTracker(
                int maxAttempts = DefaultMaxResolveRetries,
                long cooldownMs = DefaultRetryCooldownMs)
            {
                _maxAttempts = Math.Clamp(maxAttempts, 1, 16);
                _cooldownMs = Math.Max(0L, cooldownMs);
            }

            internal int MaxAttempts => _maxAttempts;
            internal long CooldownMs => _cooldownMs;

            internal bool CanAttempt(long strategyGuid, long nowMs)
            {
                if (strategyGuid <= 0L) return false;
                if (!_failures.TryGetValue(strategyGuid, out var state)) return true;
                if (state.FailureCount >= _maxAttempts) return false;
                return _cooldownMs <= 0L || unchecked(nowMs - state.LastFailureMs) >= _cooldownMs;
            }

            internal bool RecordFailure(long strategyGuid, long nowMs, out int failureCount)
            {
                if (strategyGuid <= 0L)
                {
                    failureCount = 0;
                    return false;
                }

                int next = _failures.TryGetValue(strategyGuid, out var prev) ? prev.FailureCount + 1 : 1;
                _failures[strategyGuid] = new FailureState(next, nowMs);
                failureCount = next;
                return next >= _maxAttempts;
            }

            internal void RecordSuccess(long strategyGuid)
            {
                if (strategyGuid > 0L) _failures.Remove(strategyGuid);
            }

            internal bool IsLatched(long strategyGuid) =>
                strategyGuid > 0L &&
                _failures.TryGetValue(strategyGuid, out var state) &&
                state.FailureCount >= _maxAttempts;

            internal void Clear() => _failures.Clear();
        }
    }
}
