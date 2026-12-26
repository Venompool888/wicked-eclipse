namespace CrucibleRestoration
{
    internal readonly record struct LeapPoint(long X, long Y, long Z);

    internal static class BossRushLeapPolicy
    {
        internal const long Action = 2591609858920008649L;
        internal const long Coordinator = 3137259840216040318L;
        internal static readonly LeapPoint StoryTarget = new(9481093, 2752512, 6336020);

        // BossC ChunkBounds in Quantum raw units. Even the nearest edge is
        // thousands of metres from the scripted story jump. Compare fixed-point
        // values directly so a nearby ordinary leap can never be redirected.
        internal static bool ShouldRedirect(long action, long coordinator, bool direct, LeapPoint target, LeapPoint actor) =>
            action == Action && coordinator == Coordinator && direct && target == StoryTarget &&
            actor.X >= -236912640L - 4259840 && actor.X <= -236912640L + 4259840 &&
            actor.Y >= 3017716L - 3025496 && actor.Y <= 3017716L + 3025496 &&
            actor.Z >= -100106240L - 5668864 && actor.Z <= -100106240L + 5668864;
    }
}
