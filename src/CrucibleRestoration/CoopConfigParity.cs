using System;
using System.Globalization;

namespace CrucibleRestoration
{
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

        public static CoopConfigParityInfo Compute(EchoTrialConfig config)
        {
            var cfg = config ?? EchoTrialConfig.CreateDefault();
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
                (cfg.DirectAltarBloodSacrifice ? " directSacrifice=1" : "");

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
