using System;
using System.Buffers.Binary;
using System.Threading;

namespace CrucibleRestoration
{
    // Local presentation only. No Frame, Unity object or native pointer is retained.
    internal sealed unsafe class BossRushAudioPolicy
    {
        internal const int PlayRva = 0x1005D0;
        internal const int ContainsRva = 0x101280;
        internal const int Failed = 2;

        internal sealed class Snapshot
        {
            internal static readonly Snapshot Empty = new(0, 0, false, 0, TrialPhase.Finished, null, false);

            internal readonly long SessionEpoch;
            internal readonly long VerifiedFrame;
            internal readonly bool HasFrame;
            internal readonly long Playlist;
            internal readonly TrialPhase Phase;
            internal readonly BossRushAudioTracePolicy.Run Run;
            internal readonly bool Generating;
            internal readonly long OwnerSessionId;
            internal readonly long RejectedSessionId;
            internal readonly long RejectedEpoch;

            internal Snapshot(long sessionEpoch, long verifiedFrame, bool hasFrame,
                long playlist, TrialPhase phase, BossRushAudioTracePolicy.Run run, bool generating,
                long ownerSessionId = 0, long rejectedSessionId = 0, long rejectedEpoch = 0)
            {
                SessionEpoch = sessionEpoch;
                VerifiedFrame = verifiedFrame;
                HasFrame = hasFrame;
                Playlist = playlist;
                Phase = phase;
                Run = run;
                Generating = generating;
                OwnerSessionId = ownerSessionId;
                RejectedSessionId = rejectedSessionId;
                RejectedEpoch = rejectedEpoch;
            }
        }

        internal static bool IsValidTrampoline(nint trampoline, nint target, nint detour) =>
            trampoline != 0 && trampoline != target && trampoline != detour;

        // Manages publish, pass-through retention, and confirmed detach for the play detour.
        // Never publishes an unvalidated trampoline and only clears Original after confirmed detach.
        internal sealed class HookLifecycle
        {
            internal enum DetachResult
            {
                NotAttached,
                Detached,
                DeferredInFlight,
                FailedRetainedPassThrough,
                FailedInvalidTrampoline,
            }

            private nint _original;
            private int _inFlight;
            private int _attached;
            private int _invalidAttached;
            private int _detaching;

            internal nint Original => Volatile.Read(ref _original);
            internal int InFlight => Volatile.Read(ref _inFlight);
            internal bool IsAttached => Volatile.Read(ref _attached) != 0;
            internal bool HasInvalidAttached => Volatile.Read(ref _invalidAttached) != 0;
            internal bool IsDetaching => Volatile.Read(ref _detaching) != 0;

            internal void MarkAttachStarted() => Volatile.Write(ref _attached, 1);

            internal bool TryPublish(nint trampoline, nint target, nint detour)
            {
                if (!IsValidTrampoline(trampoline, target, detour))
                {
                    Volatile.Write(ref _invalidAttached, 1);
                    return false;
                }
                Volatile.Write(ref _original, trampoline);
                Volatile.Write(ref _invalidAttached, 0);
                Volatile.Write(ref _detaching, 0);
                return true;
            }

            internal bool TryEnter(out nint original)
            {
                original = IntPtr.Zero;
                if (Volatile.Read(ref _detaching) != 0)
                    return false;
                Interlocked.Increment(ref _inFlight);
                // Full barrier pairs with Interlocked.Exchange in TryDetach so no caller
                // can enter the trampoline concurrently with detach().
                if (Volatile.Read(ref _detaching) != 0)
                {
                    Interlocked.Decrement(ref _inFlight);
                    return false;
                }
                original = Volatile.Read(ref _original);
                if (original == IntPtr.Zero)
                {
                    Interlocked.Decrement(ref _inFlight);
                    return false;
                }
                return true;
            }

            internal void Exit() => Interlocked.Decrement(ref _inFlight);

            // Policy must be cleared before calling this.
            internal DetachResult TryDetach(Func<bool> detach)
            {
                if (Volatile.Read(ref _attached) == 0)
                {
                    Volatile.Write(ref _original, IntPtr.Zero);
                    Volatile.Write(ref _invalidAttached, 0);
                    Volatile.Write(ref _detaching, 0);
                    return DetachResult.NotAttached;
                }
                if (Interlocked.Exchange(ref _detaching, 1) != 0)
                    return DetachResult.DeferredInFlight;
                // Full barrier from Interlocked.Exchange ensures any concurrent TryEnter
                // either increments _inFlight visibly here or observes _detaching == 1.
                if (Volatile.Read(ref _inFlight) != 0)
                {
                    Volatile.Write(ref _detaching, 0);
                    return DetachResult.DeferredInFlight;
                }

                bool confirmed;
                try
                {
                    confirmed = detach == null || detach();
                }
                catch
                {
                    confirmed = false;
                }

                if (!confirmed)
                {
                    Volatile.Write(ref _detaching, 0);
                    return Volatile.Read(ref _original) != IntPtr.Zero
                        ? DetachResult.FailedRetainedPassThrough
                        : DetachResult.FailedInvalidTrampoline;
                }

                Volatile.Write(ref _original, IntPtr.Zero);
                Volatile.Write(ref _attached, 0);
                Volatile.Write(ref _invalidAttached, 0);
                Volatile.Write(ref _detaching, 0);
                return DetachResult.Detached;
            }
        }

        private Snapshot _state = Snapshot.Empty;
        internal Snapshot State => Volatile.Read(ref _state);
        internal BossRushAudioTracePolicy.Run Current => Volatile.Read(ref _state).Run;
        internal long Playlist => Volatile.Read(ref _state).Playlist;
        internal long SessionEpoch => Volatile.Read(ref _state).SessionEpoch;
        internal readonly BossRushAudioTracePolicy Trace = new();
        private int _forwarded;
        private int _skipped;

        // Audio safety is local and independent of the unlock or multiplayer policies.
        internal static bool ShouldInstall(EchoTrialConfig config, bool inRealm, bool attempted) =>
            !attempted && inRealm && config != null;

        private static bool IsActivePhase(long playlist, TrialPhase phase) =>
            playlist != 0 && phase is TrialPhase.Generating or TrialPhase.Open or TrialPhase.Locked;

        // Unframed overload kept for callers/tests without a verified frame number.
        internal void Observe(long playlist, TrialPhase phase)
        {
            while (true)
            {
                var prev = Volatile.Read(ref _state);
                var next = ComputeNext(prev, prev.SessionEpoch, prev.VerifiedFrame, prev.HasFrame, playlist, phase);
                if (next == null || ReferenceEquals(Interlocked.CompareExchange(ref _state, next, prev), prev))
                    return;
            }
        }

        // Reject stale (sessionEpoch, verifiedFrame) observations atomically.
        // Returns true if the observation was accepted, false if rejected as stale.
        internal bool Observe(long sessionEpoch, long verifiedFrame, long playlist, TrialPhase phase,
            long ownerSessionId = 0)
        {
            while (true)
            {
                var prev = Volatile.Read(ref _state);
                if (sessionEpoch < prev.SessionEpoch) return false;
                bool sameSession = sessionEpoch == prev.SessionEpoch;
                if (ownerSessionId == 0 && (prev.OwnerSessionId != 0 || prev.RejectedSessionId != 0))
                    return false;
                if (ownerSessionId != 0)
                {
                    if (prev.RejectedSessionId != 0 && ownerSessionId == prev.RejectedSessionId &&
                        sessionEpoch == prev.RejectedEpoch)
                        return false;
                    if (prev.OwnerSessionId != 0 && ownerSessionId != prev.OwnerSessionId &&
                        sameSession)
                        return false;
                }
                if (sameSession && prev.HasFrame)
                {
                    if (verifiedFrame < prev.VerifiedFrame) return false;
                    if (verifiedFrame == prev.VerifiedFrame)
                    {
                        bool nextActive = IsActivePhase(playlist, phase);
                        bool prevActive = prev.Run != null;
                        if (prevActive && nextActive && playlist == prev.Playlist && phase == prev.Phase)
                            return true;
                        // Reject intra-frame re-arm after an explicit clear on the same frame.
                        if (!prevActive && nextActive)
                            return false;
                        // Reject intra-frame regression (e.g. Open/Locked -> stale Generating).
                        if (prevActive && nextActive && playlist == prev.Playlist && phase == TrialPhase.Generating &&
                            prev.Phase != TrialPhase.Generating)
                            return false;
                    }
                }
                long nextOwner = ownerSessionId != 0 ? ownerSessionId : (sameSession ? prev.OwnerSessionId : 0);
                // Clear transient rejection once a different non-zero session takes ownership.
                bool replacedByDifferentSession = ownerSessionId != 0 && ownerSessionId != prev.OwnerSessionId;
                long nextRejected = replacedByDifferentSession ? 0 : prev.RejectedSessionId;
                long nextRejectedEpoch = replacedByDifferentSession ? 0 : prev.RejectedEpoch;
                var next = ComputeNext(prev, sessionEpoch, verifiedFrame, hasFrame: true, playlist, phase,
                    nextOwner, nextRejected, nextRejectedEpoch);
                if (next == null) return true;
                if (ReferenceEquals(Interlocked.CompareExchange(ref _state, next, prev), prev))
                    return true;
            }
        }

        internal void Clear()
        {
            while (true)
            {
                var prev = Volatile.Read(ref _state);
                var next = new Snapshot(prev.SessionEpoch, prev.VerifiedFrame, prev.HasFrame,
                    0, TrialPhase.Finished, null, false, prev.OwnerSessionId, prev.RejectedSessionId,
                    prev.RejectedEpoch);
                if (ReferenceEquals(Interlocked.CompareExchange(ref _state, next, prev), prev))
                    return;
            }
        }

        internal void Clear(long sessionEpoch, long verifiedFrame) =>
            Observe(sessionEpoch, verifiedFrame, 0, TrialPhase.Finished);

        // Advance monotonic sessionEpoch and clear scope cleanly without requiring a menu scene.
        internal long InvalidateSession(long newOwnerSessionId = 0)
        {
            while (true)
            {
                var prev = Volatile.Read(ref _state);
                long nextEpoch = prev.SessionEpoch + 1;
                // Preserve the evicted owner across consecutive menu loads (A -> 0 -> 0)
                // until a new non-zero session enters a realm (including reused pointer A).
                long rejected = prev.OwnerSessionId != 0 && prev.OwnerSessionId != newOwnerSessionId
                    ? prev.OwnerSessionId
                    : (newOwnerSessionId == 0 ? prev.RejectedSessionId : 0);
                long rejectedEpoch = rejected != 0 ? nextEpoch : 0;
                var next = new Snapshot(nextEpoch, 0, false, 0, TrialPhase.Finished, null, false,
                    newOwnerSessionId, rejected, rejectedEpoch);
                if (ReferenceEquals(Interlocked.CompareExchange(ref _state, next, prev), prev))
                    return nextEpoch;
            }
        }

        private static Snapshot ComputeNext(Snapshot prev, long sessionEpoch, long verifiedFrame,
            bool hasFrame, long playlist, TrialPhase phase, long ownerSessionId = 0,
            long rejectedSessionId = 0, long rejectedEpoch = 0)
        {
            bool active = IsActivePhase(playlist, phase);
            if (!active)
                return new Snapshot(sessionEpoch, verifiedFrame, hasFrame, 0, phase, null, false,
                    ownerSessionId, rejectedSessionId, rejectedEpoch);

            bool sameSession = sessionEpoch == prev.SessionEpoch;
            bool generating = phase == TrialPhase.Generating;
            bool restarted = (!sameSession || !prev.Generating) && generating;
            var run = (!sameSession || prev.Run == null || restarted || prev.Run.Playlist != playlist)
                ? new BossRushAudioTracePolicy.Run(playlist)
                : prev.Run;
            return new Snapshot(sessionEpoch, verifiedFrame, hasFrame, playlist, phase, run, generating,
                ownerSessionId, rejectedSessionId, rejectedEpoch);
        }

        internal int TakeForwarded() => Interlocked.Exchange(ref _forwarded, 0);
        internal int TakeSkipped() => Interlocked.Exchange(ref _skipped, 0);

        // Called on the sound thread. Single Volatile.Read of snapshot; no logging, allocation,
        // managed locks or frame access. Wwise's own lookup takes and releases its own lock.
        // Do not hold it across playback.
        internal int Dispatch(long now, delegate* unmanaged<nint, uint, byte> contains,
            delegate* unmanaged<nint, uint, nint, nint, nint, int> play,
            nint manager, uint playingId, nint sequence, nint host, nint transition)
        {
            var run = Volatile.Read(ref _state).Run;
            if (run != null)
            {
                if (manager == 0 || contains(manager, playingId) == 0)
                {
                    Interlocked.Increment(ref _skipped);
                    Trace.Skip(run, playingId, manager == 0, now);
                    return Failed;
                }
                Interlocked.Increment(ref _forwarded);
            }
            return play(manager, playingId, sequence, host, transition);
        }

        // Mapped PE images, Windows x64 OpenBeta 27657695 only. Validate both call sites,
        // function entries, the unchecked lookup and the boolean return of the safe lookup.
        internal static bool Compatible(ReadOnlySpan<byte> game, ReadOnlySpan<byte> sound) =>
            MatchesImage(game, 0x7743000, 0x6B2D75D3) &&
            MatchesImage(sound, 0x36D000, 0x6B200360) &&
            Matches(sound, 0xC36FF, "E8CCCE030083F8017407C7472800000000") &&
            Matches(sound, PlayRva, "48895C2410488974241857415641574881EC800000004C8BF1498BF94883C1204D8BF88BF2FF150D3A1800") &&
            Matches(sound, 0x10060F, "488B1CD04885DB740E39731C740B488B5B704885DB75F233DB48837B2000") &&
            Matches(sound, 0xDEDBE, "E8BD24020084C0") &&
            Matches(sound, ContainsRva, "48895C24084889742410574883EC20488D5920488BF9488BCB8BF2FF15672D1800") &&
            Matches(sound, 0x1012C0, "39771C740B488B7F704885FF75F233FF488BCBFF15372D1800488B5C24304885FF488B7424380F95C04883C4205FC3");

        internal const int ResolveRva = 0x13260, OpenRva = 0xB880, EnqueueRva = 0xB790;

        // Optional diagnostics only. Require both the verified producer call chain and
        // the three distinct, non-folded SWIG entry points on this exact x64 build.
        internal static bool TraceCompatible(ReadOnlySpan<byte> game, ReadOnlySpan<byte> sound) =>
            Matches(game, 0xC5B55B, "E8B4D17D00") &&
            Matches(game, 0xC5B5DB, "E8C0020000") &&
            Matches(game, 0xC5B600, "E8FF010000") &&
            Matches(game, 0xC5B617, "E860D3FD00") &&
            Matches(sound, ResolveRva, "48895C24084889742410574883EC30418BD8488BFA8BF1") &&
            Matches(sound, OpenRva, "48895C240848896C24104889742418574883EC30498BD9498BF88BF2488BE9") &&
            Matches(sound, EnqueueRva, "48895C2408574883EC308BDA488BF9");

        private static bool Matches(ReadOnlySpan<byte> image, int offset, string signature) =>
            offset <= image.Length - signature.Length / 2 &&
            image.Slice(offset, signature.Length / 2).SequenceEqual(Convert.FromHexString(signature));

        private static bool MatchesImage(ReadOnlySpan<byte> image, int size, uint timestamp)
        {
            if (image.Length != size || BinaryPrimitives.ReadUInt16LittleEndian(image) != 0x5A4D) return false;
            int pe = BinaryPrimitives.ReadInt32LittleEndian(image[60..]);
            if (pe is < 64 or > 0x800) return false;
            return BinaryPrimitives.ReadUInt32LittleEndian(image[pe..]) == 0x4550 &&
                   BinaryPrimitives.ReadUInt16LittleEndian(image[(pe + 4)..]) == 0x8664 &&
                   BinaryPrimitives.ReadUInt32LittleEndian(image[(pe + 8)..]) == timestamp &&
                   BinaryPrimitives.ReadUInt16LittleEndian(image[(pe + 24)..]) == 0x20B &&
                   BinaryPrimitives.ReadInt32LittleEndian(image[(pe + 80)..]) == size;
        }
    }
}
