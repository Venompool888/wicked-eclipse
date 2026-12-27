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
        private BossRushAudioTracePolicy.Run _run;
        private int _generating;
        internal BossRushAudioTracePolicy.Run Current => Volatile.Read(ref _run);
        internal long Playlist => Current?.Playlist ?? 0;
        internal readonly BossRushAudioTracePolicy Trace = new();
        private int _forwarded;
        private int _skipped;

        // Audio safety is local and independent of the unlock or multiplayer policies.
        internal static bool ShouldInstall(EchoTrialConfig config, bool inRealm, bool attempted) =>
            !attempted && inRealm && config != null;

        // The native dungeon owns the playlist, including trials not enabled by this mod.
        // Open is the pool, Locked also covers combat and the reward room.
        internal void Observe(long playlist, TrialPhase phase)
        {
            int generating = phase == TrialPhase.Generating ? 1 : 0;
            bool restarted = Interlocked.Exchange(ref _generating, generating) == 0 && generating != 0;
            if (playlist == 0 || phase is not (TrialPhase.Generating or TrialPhase.Open or TrialPhase.Locked))
                Clear();
            else if (restarted || playlist != Playlist)
                Volatile.Write(ref _run, new BossRushAudioTracePolicy.Run(playlist));
        }

        internal void Clear() => Volatile.Write(ref _run, null);
        internal int TakeForwarded() => Interlocked.Exchange(ref _forwarded, 0);
        internal int TakeSkipped() => Interlocked.Exchange(ref _skipped, 0);

        // Called on the sound thread. No logging, allocation, managed locks or frame access.
        // Wwise's own lookup takes and releases its own lock. Do not hold it across playback.
        internal int Dispatch(long now, delegate* unmanaged<nint, uint, byte> contains,
            delegate* unmanaged<nint, uint, nint, nint, nint, int> play,
            nint manager, uint playingId, nint sequence, nint host, nint transition)
        {
            var run = Current;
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
