namespace CrucibleRestoration
{
    internal static class BossRushDropPolicy
    {
        // ViewSidePickupIntegerContentsType.CrucibleTrace in the OpenBeta interop enum.
        internal const int CrucibleTraceContentType = 0;

        /// <summary>Suppress only enemy-sourced traces in an active Boss Rush run.</summary>
        internal static bool ShouldZeroEnemyDrop(bool isBossRush, int contentType) =>
            isBossRush && contentType == CrucibleTraceContentType;

        /// <summary>Use the session-resolved config and both playlist identifiers to scope the override.</summary>
        internal static bool ShouldZeroEnemyDrop(EchoTrialConfig config, TrialPhase phase,
            long playlistKey, long sourcePlaylist, int contentType) =>
            ShouldZeroEnemyDrop(BossRushPolicy.Active(config, phase, playlistKey, sourcePlaylist), contentType);

        /// <summary>Preserve the exact native fixed-point amount unless the drop is suppressed.</summary>
        internal static long ResolveEnemyDropRawAmount(bool isBossRush, int contentType, long nativeRawAmount) =>
            ShouldZeroEnemyDrop(isBossRush, contentType) ? 0L : nativeRawAmount;
    }
}
