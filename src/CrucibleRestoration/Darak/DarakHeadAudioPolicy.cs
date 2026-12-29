using System;
using System.Collections.Generic;

namespace DarakDualBoss
{
    internal readonly struct HeadAudioCue
    {
        public readonly float TriggerTimeSec;
        public readonly uint EventId;
        public readonly string DebugName;

        public HeadAudioCue(float triggerTimeSec, uint eventId, string debugName)
        {
            TriggerTimeSec = triggerTimeSec;
            EventId = eventId;
            DebugName = debugName;
        }
    }

    /// <summary>
    /// Curated shipped Wwise event catalog for darakMutantHead.
    /// Every event lives in the permanently resident global "Character" SoundBank (Id = 436743010)
    /// so zero LoadBank calls are required across Sewer, Crucible F4, and World Plague Outbreak.
    /// Pure-managed with zero Unity/IL2CPP dependencies.
    /// </summary>
    internal static class DarakHeadAudioCatalog
    {
        internal const long Light = 4028819361211046250L;
        internal const long Medium = 2799392153253769314L;
        internal const long Heavy = 903386003195285065L;
        internal const long Death = 3616052996108672836L;

        // Spawn (darakMutantHeadSpawnActionData = 2282961971137914121L)
        public const uint EvtSpawnGoreBlood01 = 2047945810u;      // darakMutantCombatSpawnGoreBlood01
        public const uint EvtSpawnTentacleDrop = 4291226109u;     // darakMutantCombatSpawnTentacleDrop
        public const uint EvtSpawnShriek = 2518805293u;           // darakMutantVoxSpawnShriek

        // Leap Attack (darakMutantHeadLeapAttackData = 267877945282115981L)
        public const uint EvtLeapTelegraphGrowl = 779784167u;     // darakMutantVoxSlamAttackBCAntic
        public const uint EvtLeapWhoosh = 3344079476u;            // darakMutantCombatLeapTentWhoosh
        public const uint EvtLeapImpact = 1468519151u;            // darakMutantCombatLeapImpact
        public const uint EvtLeapSuctionSlap = 2917826531u;       // darakCombatSpawnSuctionSlap001

        // Hand Swipe melee (darakMutantHeadSwipeAttackData = 2140943383552410167L)
        public const uint EvtSwipeGrunt = 3539112778u;            // darakMutantVoxMultiSlamFastSwing
        public const uint EvtSwipeSharpWhoosh = 2856515848u;      // darakMutantCombatMultiSlamTentWhooshSharp
        public const uint EvtSwipeHeavySweep = 1033008447u;       // darakMutantCombatMultiSlamWhoosh

        // Hand Swipe ranged spit mode (when target dist >= 4.4m / ranged cast latched)
        public const uint EvtSpitAntic = 2641046335u;             // enemyPlagueBearVoxSpitAttackAntic
        public const uint EvtSpitPump = 3480849533u;              // darakCombatSludgeAOETentaclePump

        // Hit Reactions
        public const uint EvtHitLight = 4251020015u;              // darakMutantVoxEvade02
        public const uint EvtHitMedium = 4251020012u;             // darakMutantVoxEvade01
        public const uint EvtHitHeavy = 1650446479u;              // darakMutantVoxHeavyHitReact

        // Death (darakMutantHeadDeathReactionData = 3616052996108672836L)
        public const uint EvtDeathScreech = 2023201644u;          // darakMutantVoxDeath
        public const uint EvtDeathHeadDrop = 1539467028u;         // plaguedHeartMvmtHeadDrop

        // One-Shots: Survivor Enrage & Eruption Ring
        public const uint EvtEnrageRoar = 1903996439u;            // darakMutantVoxSpawn
        public const uint EvtEnrageGoreBlood02 = 2047945809u;     // darakMutantCombatSpawnGoreBlood02
        public const uint EvtEruptionExplode = 2630136485u;       // DarakCombatSludgeBlastExplode
        public const uint EvtEruptionImpact = 505169536u;         // DarakCombatSludgeBlastImpact

        public static readonly HeadAudioCue[] SpawnCues =
        {
            new HeadAudioCue(0.250f, EvtSpawnGoreBlood01, "darakMutantCombatSpawnGoreBlood01"),
            new HeadAudioCue(1.600f, EvtSpawnTentacleDrop, "darakMutantCombatSpawnTentacleDrop"),
            new HeadAudioCue(3.200f, EvtSpawnShriek, "darakMutantVoxSpawnShriek"),
        };

        public static readonly HeadAudioCue[] LeapNormalCues =
        {
            new HeadAudioCue(0.150f, EvtLeapTelegraphGrowl, "darakMutantVoxSlamAttackBCAntic"),
            new HeadAudioCue(0.520f, EvtLeapWhoosh, "darakMutantCombatLeapTentWhoosh"),
            new HeadAudioCue(1.020f, EvtLeapImpact, "darakMutantCombatLeapImpact"),
            new HeadAudioCue(1.080f, EvtLeapSuctionSlap, "darakCombatSpawnSuctionSlap001"),
        };

        public static readonly HeadAudioCue[] LeapEruptionCues =
        {
            new HeadAudioCue(0.150f, EvtLeapTelegraphGrowl, "darakMutantVoxSlamAttackBCAntic"),
            new HeadAudioCue(0.520f, EvtLeapWhoosh, "darakMutantCombatLeapTentWhoosh"),
            new HeadAudioCue(1.020f, EvtLeapImpact, "darakMutantCombatLeapImpact"),
            new HeadAudioCue(1.050f, EvtEruptionImpact, "DarakCombatSludgeBlastImpact"),
            new HeadAudioCue(1.080f, EvtEruptionExplode, "DarakCombatSludgeBlastExplode"),
        };

        public static readonly HeadAudioCue[] SwipeMeleeCues =
        {
            new HeadAudioCue(0.120f, EvtSwipeGrunt, "darakMutantVoxMultiSlamFastSwing"),
            new HeadAudioCue(0.420f, EvtSwipeSharpWhoosh, "darakMutantCombatMultiSlamTentWhooshSharp"),
            new HeadAudioCue(0.560f, EvtSwipeHeavySweep, "darakMutantCombatMultiSlamWhoosh"),
        };

        public static readonly HeadAudioCue[] SwipeRangedSpitCues =
        {
            new HeadAudioCue(0.120f, EvtSpitAntic, "enemyPlagueBearVoxSpitAttackAntic"),
            new HeadAudioCue(0.480f, EvtSpitPump, "darakCombatSludgeAOETentaclePump"),
        };

        public static readonly HeadAudioCue[] HitLightCues =
        {
            new HeadAudioCue(0.000f, EvtHitLight, "darakMutantVoxEvade02"),
        };

        public static readonly HeadAudioCue[] HitMediumCues =
        {
            new HeadAudioCue(0.000f, EvtHitMedium, "darakMutantVoxEvade01"),
        };

        public static readonly HeadAudioCue[] HitHeavyCues =
        {
            new HeadAudioCue(0.000f, EvtHitHeavy, "darakMutantVoxHeavyHitReact"),
        };

        public static readonly HeadAudioCue[] DeathCues =
        {
            new HeadAudioCue(0.000f, EvtDeathScreech, "darakMutantVoxDeath"),
            new HeadAudioCue(0.650f, EvtDeathHeadDrop, "plaguedHeartMvmtHeadDrop"),
        };

        public static readonly uint[] EnrageOneShotEvents =
        {
            EvtEnrageRoar,
            EvtEnrageGoreBlood02,
        };

        public static readonly uint[] EruptionRingOneShotEvents =
        {
            EvtEruptionExplode,
            EvtEruptionImpact,
        };

        public static readonly uint[] AllCuratedEventIds =
        {
            EvtSpawnGoreBlood01,
            EvtSpawnTentacleDrop,
            EvtSpawnShriek,
            EvtLeapTelegraphGrowl,
            EvtLeapWhoosh,
            EvtLeapImpact,
            EvtLeapSuctionSlap,
            EvtSwipeGrunt,
            EvtSwipeSharpWhoosh,
            EvtSwipeHeavySweep,
            EvtSpitAntic,
            EvtSpitPump,
            EvtHitLight,
            EvtHitMedium,
            EvtHitHeavy,
            EvtDeathScreech,
            EvtDeathHeadDrop,
            EvtEnrageRoar,
            EvtEnrageGoreBlood02,
            EvtEruptionExplode,
            EvtEruptionImpact,
        };

        public static HeadAudioCue[] ResolveCues(long actionGuid, bool rangedSpitMode, bool useEruptionLeapAudio)
        {
            if (actionGuid == EncounterPolicy.Throw)
                return SpawnCues;
            if (actionGuid == MovesPolicy.Leap)
                return useEruptionLeapAudio ? LeapEruptionCues : LeapNormalCues;
            if (actionGuid == MovesPolicy.Swipe)
                return rangedSpitMode ? SwipeRangedSpitCues : SwipeMeleeCues;
            if (actionGuid == DarakHeadAudioCatalog.Light)
                return HitLightCues;
            if (actionGuid == DarakHeadAudioCatalog.Medium)
                return HitMediumCues;
            if (actionGuid == DarakHeadAudioCatalog.Heavy)
                return HitHeavyCues;
            if (actionGuid == DarakHeadAudioCatalog.Death)
                return DeathCues;
            return Array.Empty<HeadAudioCue>();
        }
    }

    // Presentation-only deduplication survives a pooled view changing hands.
    // Allow skipped render frames but never replay a stale roar on a late join.
    internal sealed class DarakBodyRoarGate
    {
        private readonly HashSet<(ulong Body, int Frame)> _played = new();

        internal bool TryTake(ulong body, int start, int verifiedFrame) =>
            body != 0 && start > 0 && verifiedFrame >= start && verifiedFrame - start <= 60 &&
            _played.Add((body, start));

        internal void Reset() => _played.Clear();
    }

    // Deduplicates Phase 2B Desperate Bond roar once per entity per session.
    // Requires observing false -> true so late joins and view rebinds stay silent.
    internal sealed class DarakSynapseRoarGate
    {
        private readonly HashSet<ulong> _seen = new();
        private readonly HashSet<ulong> _played = new();

        internal bool Observe(ulong entity, bool phase2B)
        {
            if (entity == 0) return false;
            if (_seen.Add(entity))
            {
                if (phase2B) _played.Add(entity);
                return false;
            }
            return phase2B && _played.Add(entity);
        }

        internal void Reset()
        {
            _seen.Clear();
            _played.Clear();
        }
    }

    // Baselines byte sequence counters on the first observed frame so late joins
    // and view rebinds never replay stale telegraphs.
    internal struct DarakSeqObserver
    {
        private bool _initialized;
        private byte _lastSeq;

        internal bool Observe(byte currentSeq)
        {
            if (!_initialized)
            {
                _initialized = true;
                _lastSeq = currentSeq;
                return false;
            }
            if (currentSeq == _lastSeq) return false;
            _lastSeq = currentSeq;
            return true;
        }

        internal void Reset()
        {
            _initialized = false;
            _lastSeq = 0;
        }
    }

    // Adds a minimum presentation cooldown on top of DarakSeqObserver (e.g. >=2.0s for relay shriek).
    internal struct DarakRelayAudioGate
    {
        private DarakSeqObserver _seq;
        private bool _hasPlayed;
        private long _lastPlayTime;

        internal bool Observe(byte currentSeq, long now, long minInterval = 2 * UnboundPolicy.One)
        {
            if (!_seq.Observe(currentSeq)) return false;
            if (_hasPlayed && now >= _lastPlayTime && now - _lastPlayTime < minInterval) return false;
            _hasPlayed = true;
            _lastPlayTime = now;
            return true;
        }

        internal void Reset()
        {
            _seq.Reset();
            _hasPlayed = false;
            _lastPlayTime = 0;
        }
    }

    /// <summary>
    /// Deterministic bitmask cue scheduler for darakMutantHead actions.
    /// Ensures every cue fires at most once per (headRaw, actionGuid, castId) execution,
    /// tracks death reaction observation so death screeches are allowed to ring out,
    /// and operates with zero heap allocations on the Unity OnUpdate hot path.
    /// </summary>
    internal sealed class DarakHeadAudioScheduler
    {
        private ulong _lastHeadRaw;
        private long _lastActionGuid;
        private int _lastCastId;
        private uint _firedMask;
        private bool _sawDeathReaction;

        public ulong LastHeadRaw => _lastHeadRaw;
        public long LastActionGuid => _lastActionGuid;
        public int LastCastId => _lastCastId;
        public uint FiredMask => _firedMask;
        public bool SawDeathReaction => _sawDeathReaction;

        public void Reset()
        {
            _lastHeadRaw = 0UL;
            _lastActionGuid = 0L;
            _lastCastId = 0;
            _firedMask = 0u;
            _sawDeathReaction = false;
        }

        public int EvaluateDueCues(
            ulong headRaw,
            long actionGuid,
            int castId,
            float actionTimeSec,
            bool rangedSpitMode,
            bool useEruptionLeapAudio,
            Span<uint> dueEventIds)
        {
            if (headRaw == 0UL || actionGuid == 0L)
                return 0;

            if (headRaw != _lastHeadRaw)
            {
                _lastHeadRaw = headRaw;
                _lastActionGuid = actionGuid;
                _lastCastId = castId;
                _firedMask = 0u;
                _sawDeathReaction = false;
            }
            else if (actionGuid != _lastActionGuid || castId != _lastCastId)
            {
                _lastActionGuid = actionGuid;
                _lastCastId = castId;
                _firedMask = 0u;
            }

            if (actionGuid == DarakHeadAudioCatalog.Death)
                _sawDeathReaction = true;

            HeadAudioCue[] cues = DarakHeadAudioCatalog.ResolveCues(actionGuid, rangedSpitMode, useEruptionLeapAudio);
            if (cues.Length == 0 || actionTimeSec < 0f)
                return 0;

            int count = 0;
            int limit = Math.Min(cues.Length, 31);
            for (int i = 0; i < limit; ++i)
            {
                uint bit = 1u << i;
                if ((_firedMask & bit) != 0u)
                    continue;
                if (actionTimeSec + 0.0005f < cues[i].TriggerTimeSec)
                    continue;

                if (count == dueEventIds.Length) break;
                _firedMask |= bit;

                dueEventIds[count++] = cues[i].EventId;
            }

            return count;
        }
    }
}
