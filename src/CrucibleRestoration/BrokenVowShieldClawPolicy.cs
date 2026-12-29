using Role = CrucibleRestoration.BrokenVowPolicy.EncounterCombatantRole;

namespace CrucibleRestoration
{
    internal static class BrokenVowShieldClawPolicy
    {
        internal const long DetachAction = 456445854451197738L;
        internal const long ShieldSpawnAction = 4241003375543575259L; // detachAction, not detachAttack

        internal const int ExitMissLimit = 3;
        internal const int UpdateFaultLimit = 8;
        internal const int MaxSeedAttempts = 3;

        internal enum RigMode { Inactive, Timeline, Held }
        internal enum IdleRepair { None, Seed, StartAndSeed, StartOnly }
        internal enum UpdateDecision { Skip, Update, Restore, Release }

        internal static UpdateDecision CheckView(bool frameValid, bool entityValid, bool matches, bool dead)
        {
            if (dead || (entityValid && !matches)) return UpdateDecision.Release;
            return frameValid && entityValid ? UpdateDecision.Update : UpdateDecision.Skip;
        }

        internal struct UpdateState
        {
            private int _misses;
            private int _faults;

            internal UpdateDecision ObserveSession(bool isBossRush)
            {
                if (isBossRush)
                {
                    _misses = 0;
                    return UpdateDecision.Update;
                }
                _faults = 0;
                return ++_misses >= ExitMissLimit ? UpdateDecision.Release : UpdateDecision.Restore;
            }

            internal void Succeeded() => _faults = 0;

            internal UpdateDecision Faulted()
            {
                _misses = 0;
                return ++_faults >= UpdateFaultLimit ? UpdateDecision.Release : UpdateDecision.Restore;
            }
        }

        internal static bool TracksView(Role resolved, Role view) =>
            resolved == view && view is Role.Executioner or Role.BulwarkShield;

        // The frame and the interpolated view can cross either handoff a tick apart.
        internal static RigMode Mode(Role role, bool viewDetached, bool simDetachedKnown, bool simDetached,
            long frameBase, long frameAction, long viewBase, long viewAction)
        {
            bool Has(long id) => frameBase == id || frameAction == id || viewBase == id || viewAction == id;

            if (role == Role.BulwarkShield)
                return Has(ShieldSpawnAction) ? RigMode.Timeline : RigMode.Inactive;
            if (role != Role.Executioner || viewDetached || !simDetachedKnown || simDetached) return RigMode.Inactive;
            return Has(DetachAction) || Has(BrokenVowPolicy.ShieldAttachGuid) || Has(ShieldSpawnAction)
                ? RigMode.Timeline : RigMode.Held;
        }

        internal struct SeedState
        {
            internal bool NeedsSeed { get; private set; }
            internal int Attempts { get; private set; }

            private RigMode _lastMode;

            internal void Enter(RigMode mode)
            {
                if (mode == RigMode.Held && _lastMode != RigMode.Held)
                {
                    NeedsSeed = true;
                    Attempts = 0;
                }
                _lastMode = mode;
            }

            // An empty layer can need repair even after a previous successful sample.
            internal void BeginAttempt()
            {
                NeedsSeed = true;
                Attempts++;
            }

            internal void Succeeded()
            {
                NeedsSeed = false;
                Attempts = 0;
            }
        }

        // Layer.Play queues an entry before current/transition necessarily reflect it.
        internal static bool AnchorToSocket(RigMode mode, int queued, bool onlyIdle, bool otherCurrentOrTransition) =>
            mode == RigMode.Held && queued == 1 && onlyIdle && !otherCurrentOrTransition;

        internal static IdleRepair Repair(RigMode mode, bool needsSeed, int queued, bool onlyIdle,
            bool otherCurrentOrTransition, int seedAttempts)
        {
            if (mode != RigMode.Held || otherCurrentOrTransition) return IdleRepair.None;
            bool canSeed = seedAttempts < MaxSeedAttempts;
            if (queued == 0) return canSeed ? IdleRepair.StartAndSeed : IdleRepair.StartOnly;
            return canSeed && needsSeed && AnchorToSocket(mode, queued, onlyIdle, otherCurrentOrTransition)
                ? IdleRepair.Seed : IdleRepair.None;
        }

        // One override per animator. A thrown getter/setter must leave the original
        // mode available for retry, but must not keep the visibility override alive.
        internal abstract class CullingOverride
        {
            protected abstract bool Destroyed { get; }
            protected abstract object CurrentMode { get; set; }
            internal object OriginalMode { get; private set; }
            internal bool Active { get; private set; }

            internal void Apply(object alwaysAnimate)
            {
                var current = CurrentMode;
                OriginalMode ??= current;
                if (!alwaysAnimate.Equals(current)) CurrentMode = alwaysAnimate;
                Active = true;
            }

            internal void Restore()
            {
                Active = false;
                if (OriginalMode != null && !Destroyed && !OriginalMode.Equals(CurrentMode))
                    CurrentMode = OriginalMode;
                OriginalMode = null;
            }
        }
    }
}
