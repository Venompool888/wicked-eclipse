using System;
using System.Threading;

namespace CrucibleRestoration
{
    // Capture scalar IDs only. A new run has a distinct identity even on the same playlist.
    internal sealed class BossRushAudioTracePolicy
    {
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

        private struct Slot
        {
            internal int Busy;
            internal Pending Sound;
        }

        private readonly record struct Miss(long Playlist, uint Id, bool MissingManager, long At, Pending Sound);

        internal const int Capacity = 2048;
        private readonly Slot[] _sources = new Slot[Capacity];
        private readonly Miss[] _misses = new Miss[64];
        private int _read, _write, _publishing, _dropped, _linked;

        // Resolve -> Open -> Enqueue is synchronous in SoundHandleProtected.Play.
        // Reject incomplete chains, including nested opens or a different resolved node.
        internal void Enqueued(ref Pending pending, Run run, uint node, long now)
        {
            var sound = pending;
            pending = default;
            if (run == null || !ReferenceEquals(sound.Trial, run) || sound.Playing == 0 ||
                sound.Event == 0 || node == 0 || sound.Node != node || (ulong)(now - sound.Started) > 1000) return;
            ref Slot slot = ref _sources[sound.Playing % Capacity];
            if (Interlocked.CompareExchange(ref slot.Busy, 1, 0) != 0) return;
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
                ref Slot slot = ref _sources[id % Capacity];
                if (Interlocked.CompareExchange(ref slot.Busy, 1, 0) == 0)
                {
                    var candidate = slot.Sound;
                    Volatile.Write(ref slot.Busy, 0);
                    if (candidate.Playing == id && ReferenceEquals(candidate.Trial, run) && candidate.Started <= now)
                        sound = candidate;
                }
                _misses[_write] = new Miss(run.Playlist, id, missingManager, now, sound);
                Volatile.Write(ref _write, next);
            }
            Volatile.Write(ref _publishing, 0);
        }

        internal int TakeDropped() => Interlocked.Exchange(ref _dropped, 0);
        internal int TakeLinked() => Interlocked.Exchange(ref _linked, 0);

        // Main thread only. Report the captured context even after a return to the menu.
        internal bool TryRead(out string message)
        {
            message = null;
            if (_read == Volatile.Read(ref _write)) return false;
            Miss miss = _misses[_read];
            Volatile.Write(ref _read, (_read + 1) % _misses.Length);
            var sound = miss.Sound;
            long age = sound.Event == 0 ? -1 : miss.At - sound.Started;
            message = $"[boss-audio] blocked playingId={miss.Id} cause={(miss.MissingManager ? "missing-manager" : "missing-id")}" +
                $" playlist={miss.Playlist} eventId={sound.Event} event={Name(sound.Event)} node={sound.Node} ageMs={age}";
            return true;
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
