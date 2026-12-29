using System;
using System.Globalization;
using CrucibleRestoration.Diagnostics;

namespace CrucibleRestoration
{
    // One installation survives multiple realms. Never use this diagnostic
    // snapshot to make peer-local decisions about a running simulation.
    internal sealed class CoopRuntimeStatus
    {
        internal readonly int RequestedCap;
        internal readonly int? ActiveCap;
        internal readonly bool RecoveryReady;
        internal readonly bool EntranceReady;

        internal CoopRuntimeStatus(int requestedCap, int? activeCap, bool recoveryReady, bool entranceReady)
        {
            RequestedCap = requestedCap;
            ActiveCap = activeCap;
            RecoveryReady = recoveryReady;
            EntranceReady = entranceReady;
        }

        internal bool Ready => ActiveCap == RequestedCap && RecoveryReady && EntranceReady;
        internal string Active => ActiveCap?.ToString(CultureInfo.InvariantCulture) ?? "unknown";

        internal string FormatLogLine() => FormattableString.Invariant(
            $"[coop-runtime] requested={RequestedCap} active={Active} recovery={RecoveryReady} entrance={EntranceReady}");
    }

    public readonly record struct CoopConfigParityInfo(string Hash, string Flags)
    {
        public string FormatLogLine() => $"[coop] parity={Hash} flags=({Flags})";
    }

    /// <summary>
    /// Computes a deterministic FNV-1a 32-bit parity hash and compact flag summary
    /// over lockstep-critical cooperative gameplay flags so peers can confirm parity
    /// before entering the Crucible. Local/diagnostic/offline-only flags are excluded.
    /// </summary>
    public static class CoopConfigParity
    {
        private const uint FnvOffsetBasis = 2166136261u;
        private const uint FnvPrime = 16777619u;
        private const string SchemaPrefix = "coop-parity-v1|";

        public static CoopConfigParityInfo Compute(EchoTrialConfig config) => ComputeFlags(config, null);

        internal static CoopConfigParityInfo ComputeRuntime(EchoTrialConfig config, CoopRuntimeStatus runtime,
            string darak = null) =>
            ComputeFlags(config, runtime ?? new CoopRuntimeStatus(config?.HeroModifierCap ?? ModifierCapPolicy.DefaultRaisedCap,
                null, false, false), darak);

        private static CoopConfigParityInfo ComputeFlags(EchoTrialConfig config, CoopRuntimeStatus runtime, string darak = null)
        {
            var cfg = config ?? EchoTrialConfig.CreateDefault();
            string cap = cfg.HeroModifierCap == ModifierCapPolicy.VanillaCap ? "" : $" modCap={cfg.HeroModifierCap}";
            if (runtime != null && (!runtime.Ready || runtime.RequestedCap != cfg.HeroModifierCap))
                cap = $" modCap={runtime.Active} requestedCap={runtime.RequestedCap}" +
                      $" recovery={Bit(runtime.RecoveryReady)} entranceStreaming={Bit(runtime.EntranceReady)}";
            string flags =
                $"mp={Bit(cfg.AllowMultiplayer)} " +
                $"t1={Bit(cfg.UnlockTrial1)} " +
                $"legacy={Bit(cfg.DisableContentInstancing)} " +
                $"t2={Bit(cfg.UnlockTrial2)} " +
                $"reentry={Bit(cfg.AllowCoopReentry)} " +
                $"food={Bit(cfg.RestoreFoodHealingAndDisableTraceHeal)} " +
                $"noDebuff={Bit(cfg.DisableStageModifierChoices)} " +
                $"atrium={Bit(cfg.UnlockAtriumAccess)} " +
                $"blood={Bit(cfg.UnlockBloodDoor)} " +
                $"shop={Bit(cfg.UnlockSeneschalShop)} " +
                $"bag={Bit(cfg.DropEchoBag)} " +
                $"boons={Bit(cfg.KeepEchoBoons)}" +
                (cfg.StoryEntrance ? " story=1" : "") +
                (cfg.DirectAltarBloodSacrifice ? " directSacrifice=1" : "") +
                (BossRushPolicy.Enabled(cfg)
                    ? $" rushRoster={BossRushPolicy.RosterRevision} vowPct={BrokenVowPolicy.BodyPercentOfKnight}"
                    : "") + cap + (darak == null ? "" : $" darak={darak}");

            uint hash = Fnv1a32(SchemaPrefix);
            hash = Fnv1a32(flags, hash);
            return new CoopConfigParityInfo(hash.ToString("X8", CultureInfo.InvariantCulture), flags);
        }

        private static char Bit(bool value) => value ? '1' : '0';

        private static uint Fnv1a32(string ascii, uint seed = FnvOffsetBasis)
        {
            uint hash = seed;
            for (int i = 0; i < ascii.Length; i++)
            {
                hash ^= (byte)ascii[i];
                hash *= FnvPrime;
            }
            return hash;
        }
    }
}
