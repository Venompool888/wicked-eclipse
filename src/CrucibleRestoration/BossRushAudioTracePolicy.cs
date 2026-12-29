using System;
using System.Collections.Generic;
using System.Threading;

namespace CrucibleRestoration
{
    // Capture scalar IDs only. A new run has a distinct identity even on the same playlist.
    internal sealed class BossRushAudioTracePolicy
    {
        internal const long MaxPendingAgeMs = 1000;
        internal const long MaxAttributionAgeMs = 30_000;
        internal const long WarningWindowMs = 10_000;
        internal const int MaxWarningsPerWindow = 16;

        internal sealed class Run
        {
            internal readonly long Playlist;
            internal Run(long playlist) => Playlist = playlist;
        }

        internal struct Pending
        {
            internal readonly Run Trial;
            internal readonly uint Event, Node;
            internal readonly long Started;
            internal uint Playing;

            internal Pending(Run run, uint eventId, uint node, long now)
            {
                Trial = run;
                Event = eventId;
                Node = node;
                Started = now;
                Playing = 0;
            }

            internal void Open(uint id)
            {
                if (Playing != 0 || id == 0) this = default;
                else Playing = id;
            }
        }

        // Per-thread state for Resolve -> Open -> Enqueue tracking. Zero heap allocations.
        // Guards against same-thread overlapping/abandoned resolves and nested Open overwrites
        // by tracking sequence and call depth so ambiguous chains report event=unknown.
        internal struct ThreadState
        {
            private Pending _active;
            private bool _hasActive;
            private bool _poisoned;
            private long _poisonedAt;
            private uint _sequence;
            private int _depth;

            internal readonly struct ResolveFrame
            {
                internal readonly uint Sequence;
                internal readonly bool Overlap;
                internal ResolveFrame(uint sequence, bool overlap)
                {
                    Sequence = sequence;
                    Overlap = overlap;
                }
            }

            internal readonly struct OpenFrame
            {
                internal readonly Pending Saved;
                internal readonly bool HasActive;
                internal readonly bool Poisoned;
                internal readonly uint Sequence;
                internal OpenFrame(Pending saved, bool hasActive, bool poisoned, uint sequence)
                {
                    Saved = saved;
                    HasActive = hasActive;
                    Poisoned = poisoned;
                    Sequence = sequence;
                }
            }

            internal ResolveFrame EnterResolve(long now)
            {
                uint seq = ++_sequence;
                bool overlap = _depth > 0 ||
                    (_poisoned && (ulong)(now - _poisonedAt) <= MaxPendingAgeMs) ||
                    (_hasActive && (ulong)(now - _active.Started) <= MaxPendingAgeMs);
                _active = default;
                _hasActive = false;
                if (overlap)
                {
                    _poisoned = true;
                    _poisonedAt = now;
                }
                else
                {
                    _poisoned = false;
                }
                _depth++;
                return new ResolveFrame(seq, overlap);
            }

            internal void ExitResolve(in ResolveFrame frame, Run run, uint eventId, uint node, long now)
            {
                _depth = Math.Max(0, _depth - 1);
                if (frame.Overlap || _sequence != frame.Sequence)
                {
                    _active = default;
                    _hasActive = false;
                    _poisoned = true;
                    _poisonedAt = now;
                    return;
                }
                if (run != null && node != 0 && eventId != 0)
                {
                    _active = new Pending(run, eventId, node, now);
                    _hasActive = true;
                    _poisoned = false;
                }
                else
                {
                    _active = default;
                    _hasActive = false;
                    _poisoned = false;
                }
            }

            internal void AbortResolve(in ResolveFrame frame, long now)
            {
                _depth = Math.Max(0, _depth - 1);
                _active = default;
                _hasActive = false;
                if (frame.Overlap || _sequence != frame.Sequence)
                {
                    _poisoned = true;
                    _poisonedAt = now;
                }
                else
                {
                    _poisoned = false;
                }
            }

            internal OpenFrame EnterOpen()
            {
                uint seq = ++_sequence;
                var frame = new OpenFrame(_active, _hasActive, _poisoned, seq);
                _active = default;
                _hasActive = false;
                _poisoned = false;
                _depth++;
                return frame;
            }

            internal void ExitOpen(in OpenFrame frame, uint id)
            {
                _depth = Math.Max(0, _depth - 1);
                if (_sequence != frame.Sequence || frame.Poisoned || !frame.HasActive || id == 0)
                {
                    _active = default;
                    _hasActive = false;
                    _poisoned = false;
                    return;
                }
                var pending = frame.Saved;
                pending.Open(id);
                if (pending.Playing != 0)
                {
                    _active = pending;
                    _hasActive = true;
                }
                else
                {
                    _active = default;
                    _hasActive = false;
                }
            }

            internal void AbortOpen()
            {
                _depth = Math.Max(0, _depth - 1);
                _active = default;
                _hasActive = false;
                _poisoned = false;
            }

            internal bool TryConsumeEnqueue(out Pending pending)
            {
                ++_sequence;
                pending = _active;
                bool valid = _hasActive && !_poisoned;
                _active = default;
                _hasActive = false;
                _poisoned = false;
                return valid;
            }
        }

        private struct Slot
        {
            internal int Busy;
            internal Pending Sound;
        }

        private readonly record struct Miss(long Playlist, uint Id, bool MissingManager, long At, Pending Sound, bool Stale);
        private readonly record struct WarningKey(uint Id, bool MissingManager, uint Event, uint Node, bool Stale);

        internal const int Capacity = 2048;
        private readonly Slot[] _sources = new Slot[Capacity];
        private readonly Miss[] _misses = new Miss[64];
        private readonly HashSet<WarningKey> _seenWarnings = new();
        private int _read, _write, _publishing, _dropped, _slotDropped, _linked, _suppressed;
        private bool _warningWindowActive;
        private long _warningWindowEnd;
        private int _warningsInWindow;

        // Resolve -> Open -> Enqueue is synchronous in SoundHandleProtected.Play.
        // Reject incomplete chains, including nested opens or a different resolved node.
        internal void Enqueued(ref Pending pending, Run run, uint node, long now)
        {
            var sound = pending;
            pending = default;
            if (run == null || !ReferenceEquals(sound.Trial, run) || sound.Playing == 0 ||
                sound.Event == 0 || node == 0 || sound.Node != node || (ulong)(now - sound.Started) > MaxPendingAgeMs) return;
            ref Slot slot = ref _sources[sound.Playing % Capacity];
            if (Interlocked.CompareExchange(ref slot.Busy, 1, 0) != 0)
            {
                Interlocked.Increment(ref _slotDropped);
                return;
            }
            slot.Sound = sound;
            Volatile.Write(ref slot.Busy, 0);
            Interlocked.Increment(ref _linked);
        }

        // Never wait for a writer or allocate on the sound thread. If busy, record an unknown
        // origin rather than delaying playback or borrowing another request's attribution.
        internal void Skip(Run run, uint id, bool missingManager, long now)
        {
            if (Interlocked.CompareExchange(ref _publishing, 1, 0) != 0)
            {
                Interlocked.Increment(ref _dropped);
                return;
            }
            int next = (_write + 1) % _misses.Length;
            if (next == Volatile.Read(ref _read))
                Interlocked.Increment(ref _dropped);
            else
            {
                Pending sound = default;
                bool stale = false;
                ref Slot slot = ref _sources[id % Capacity];
                if (Interlocked.CompareExchange(ref slot.Busy, 1, 0) == 0)
                {
                    var candidate = slot.Sound;
                    if (candidate.Playing == id && ReferenceEquals(candidate.Trial, run) && candidate.Started <= now)
                    {
                        if ((ulong)(now - candidate.Started) > (ulong)MaxAttributionAgeMs)
                        {
                            // Conservative age cutoff: keep age for diagnostics, do not report stale event name.
                            stale = true;
                            sound = candidate;
                            slot.Sound = default;
                        }
                        else
                        {
                            sound = candidate;
                        }
                    }
                    Volatile.Write(ref slot.Busy, 0);
                }
                _misses[_write] = new Miss(run.Playlist, id, missingManager, now, sound, stale);
                Volatile.Write(ref _write, next);
            }
            Volatile.Write(ref _publishing, 0);
        }

        internal int TakeDropped() => Interlocked.Exchange(ref _dropped, 0);
        internal int TakeSlotDropped() => Interlocked.Exchange(ref _slotDropped, 0);
        internal int TakeLinked() => Interlocked.Exchange(ref _linked, 0);
        internal int TakeSuppressed() => Interlocked.Exchange(ref _suppressed, 0);

        // Main thread only. Report the captured context even after a return to the menu.
        internal bool TryRead(out string message)
        {
            if (!TryRead(out Miss miss))
            {
                message = null;
                return false;
            }
            message = Format(in miss);
            return true;
        }

        // Main thread only. Drain up to maxDrain entries from the ring while deduplicating
        // and rate-limiting emitted warnings to MaxWarningsPerWindow per WarningWindowMs.
        internal int Drain(long now, int maxDrain, Action<string> emit)
        {
            if (!_warningWindowActive || now >= _warningWindowEnd)
            {
                _warningWindowActive = true;
                _warningWindowEnd = now + WarningWindowMs;
                _warningsInWindow = 0;
                _seenWarnings.Clear();
            }

            int emitted = 0;
            int limit = Math.Max(0, maxDrain);
            for (int i = 0; i < limit && TryRead(out Miss miss); i++)
            {
                uint keyEvent = miss.Stale ? 0 : miss.Sound.Event;
                uint keyNode = miss.Stale ? 0 : miss.Sound.Node;
                var key = new WarningKey(miss.Id, miss.MissingManager, keyEvent, keyNode, miss.Stale);
                if (_warningsInWindow >= MaxWarningsPerWindow || _seenWarnings.Contains(key))
                {
                    Interlocked.Increment(ref _suppressed);
                    continue;
                }
                _seenWarnings.Add(key);
                _warningsInWindow++;
                emitted++;
                emit?.Invoke(Format(in miss));
            }
            return emitted;
        }

        private bool TryRead(out Miss miss)
        {
            if (_read == Volatile.Read(ref _write))
            {
                miss = default;
                return false;
            }
            miss = _misses[_read];
            Volatile.Write(ref _read, (_read + 1) % _misses.Length);
            return true;
        }

        private static string Format(in Miss miss)
        {
            var sound = miss.Sound;
            if (miss.Stale)
            {
                long staleAge = miss.At - sound.Started;
                return $"[boss-audio] blocked playingId={miss.Id} cause={(miss.MissingManager ? "missing-manager" : "missing-id")}" +
                    $" playlist={miss.Playlist} eventId=0 event=unknown node=0 ageMs={staleAge} stale=true";
            }
            long age = sound.Event == 0 ? -1 : miss.At - sound.Started;
            return $"[boss-audio] blocked playingId={miss.Id} cause={(miss.MissingManager ? "missing-manager" : "missing-id")}" +
                $" playlist={miss.Playlist} eventId={sound.Event} event={Name(sound.Event)} node={sound.Node} ageMs={age}";
        }

        // OpenBeta WwiseDefinitions fields, restricted to IDs also present in the current
        // SoundbanksTable. Aliases share an ID. A node is not necessarily one media file.
        private static string Name(uint id) => id switch
        {
            2692747942 => "LootPeeked",
            2841757004 => "LootToasted",
            125521090 => "LootRarity",
            675888965 => "BodyArmorImpact",
            807275683 => "BodyArmorFoley",
            2173199992 => "PantsFoley",
            2970559825 => "WeaponHandling",
            1819077132 => "ShieldHandling",
            182313143 => "AccessoryFoley(Helmet/Body/Pants)",
            1786804762 => "DamageVisual",
            3186563982 => "DamageBlocked",
            2750468159 => "AIVoice",
            2370845206 => "TimelineVoice",
            2929522306 => "VarmintVoice",
            1866025847 => "Footstep",
            1875145627 => "PhysicsImpact",
            2688840514 => "ProgressionToast",
            1705061820 => "UIControlInteraction",
            3837146252 => "ClassAbilityTrigger",
            3632399590 => "WeaponImpact/WeaponPierce",
            3630462808 => "WeaponScrape",
            155005296 => "MeleeAction",
            2403701623 => "MeleeSpecials",
            2793687225 => "RangedAction",
            1650332568 => "RangedSpecials",
            _ => "unknown"
        };
    }
}
