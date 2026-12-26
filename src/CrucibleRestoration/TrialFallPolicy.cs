namespace CrucibleRestoration
{
    internal static class TrialFallPolicy
    {
        // Death on impact can arrive after the controller has already landed.
        // Scene bounds use an instant environment kill, unlike ordinary hazards.
        internal static bool IsFall(bool fall, bool killZone, bool boundsKill, bool swimming, bool airborne) =>
            !swimming && (fall || (killZone || boundsKill) && airborne);

        // Transform positions use signed 32-bit Q16.16 coordinates. Zero is the
        // native "no safe ground yet" sentinel. Never turn a step into a rewind.
        internal static bool IsLedge(long deathY, long x, long y, long z) =>
            (x | y | z) != 0 && x is >= int.MinValue and <= int.MaxValue &&
            y is >= int.MinValue and <= int.MaxValue && z is >= int.MinValue and <= int.MaxValue &&
            deathY is >= int.MinValue and <= int.MaxValue && y - deathY >= (1L << 16);

        internal static bool SameFloor(int completed, int floor, bool lobby) =>
            !lobby && floor > 0 && completed == floor - 1;
    }
}
