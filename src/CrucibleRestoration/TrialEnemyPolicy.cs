namespace CrucibleRestoration
{
    internal static class TrialEnemyPolicy
    {
        // Quantum FP stores a signed number with sixteen fractional bits.
        internal const long HealthDeltaRaw = -(1L << 14);

        internal static bool InFirstTrial(PolicyDecision policy, TrialPhase phase, long statue, long source) =>
            policy.Config?.UnlockTrial1 == true &&
            phase is TrialPhase.Open or TrialPhase.Locked &&
            statue == QuestGateEvaluator.Step011Unlock1stTrial && source == CoopTrialPolicy.FirstPlaylist;

        internal static bool Enabled(PolicyDecision policy, TrialPhase phase, long statue, long source) =>
            !policy.IsCoop && policy.Config?.ReduceTrialEnemyStats == true &&
            InFirstTrial(policy, phase, statue, source);

        // Round positive FP damage to the nearest raw unit, with ties up, as
        // native FP multiplication does. Avoid overflowing the intermediate.
        internal static long DamageRaw(long raw) =>
            raw <= 0 ? raw : raw - raw / 4 - ((raw & 3) == 3 ? 1 : 0);
    }
}
