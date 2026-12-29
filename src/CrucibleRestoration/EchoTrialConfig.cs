using System;
using CrucibleRestoration.Diagnostics;

namespace CrucibleRestoration
{
    /// <summary>
    /// Immutable built-in runtime configuration snapshot.
    /// </summary>
    public sealed class EchoTrialConfig
    {
        public const int DefaultCircuitBreakerMaxErrors = 5;
        public const int DefaultLogRateLimitMs = 2000;
        public const int DefaultOfferingRestockQuantity = 5;

        public bool DisableContentInstancing { get; init; } = true;
        public bool UnlockAtriumAccess { get; init; } = true;
        public bool RestoreSpokenAndUnspoken => true;
        internal bool StoryEntrance => UnlockAtriumAccess;

        public bool UnlockTrial1 { get; init; } = true;
        public bool UnlockTrial2 { get; init; } = true;
        public bool UnlockTrial3 { get; init; } = false;
        public bool UnlockTrial4 { get; init; } = false;
        public bool UnlockBloodDoor { get; init; } = true;
        public bool UnlockSeneschalShop { get; init; } = true;

        public bool EnableOfferingsStock { get; init; } = true;
        public int OfferingRestockQuantity { get; init; } = DefaultOfferingRestockQuantity;
        public bool AllowFreeOfferingFallback { get; init; } = false;
        public bool DirectAltarBloodSacrifice => true;

        public bool DisableStageModifierChoices { get; init; } = true;
        public bool RestoreFoodHealingAndDisableTraceHeal { get; init; } = true;

        public bool EnableLoopGuards { get; init; } = true;
        public bool AllowMultiplayer { get; init; } = true;
        public bool AllowCoopReentry { get; init; } = true;
        public bool DropEchoBag { get; init; } = true;
        public bool KeepEchoBoons { get; init; } = true;
        public bool ReduceTrialEnemyStats { get; init; } = true;
        public bool CoalesceModifierOverflow { get; init; } = true;
        public int HeroModifierCap { get; init; } = ModifierCapPolicy.DefaultRaisedCap;
        public int CircuitBreakerMaxErrors { get; init; } = DefaultCircuitBreakerMaxErrors;
        public int LogRateLimitMs { get; init; } = DefaultLogRateLimitMs;
        public bool DiagnosticLogging { get; init; } = false;
        public bool CoopDiagnostics { get; init; } = false;

        // Hooks live for the process. A multiplayer launch can switch realms
        // without restarting, so local logging cannot select a simulation hook.
        internal bool HookModifierAdds => CoopDiagnostics && !AllowMultiplayer;
        internal bool HookPoolDive => DisableContentInstancing && (UnlockTrial1 || UnlockTrial2);
        internal bool HookBossRushCoop => AllowMultiplayer && BossRushPolicy.Enabled(this);
        // Both co-op packages take the same callbacks even with older preferences.
        // One launch can also visit a true offline world before returning online.
        internal bool HookEnemyStats => AllowMultiplayer || ReduceTrialEnemyStats;
        internal bool ReportEnemyReduction => AllowMultiplayer ? Cooperative.ReduceTrialEnemyStats : ReduceTrialEnemyStats;

        public static EchoTrialConfig CreateDefault() => new EchoTrialConfig();

        // Resolve once per preference snapshot. No writes to the user's single-player preferences.
        // An online world with only its first player present already needs these rules.
        private volatile EchoTrialConfig _cooperative;
        internal EchoTrialConfig Cooperative => _cooperative ??= new EchoTrialConfig
            {
                AllowMultiplayer = true,
                AllowCoopReentry = AllowCoopReentry,
                DropEchoBag = DropEchoBag,
                KeepEchoBoons = KeepEchoBoons,
                // An old preferences file and a new one can disagree even on the
                // same DLL. Never let a local difficulty setting change shared NPCs.
                ReduceTrialEnemyStats = false,
                CoalesceModifierOverflow = CoalesceModifierOverflow,
                HeroModifierCap = HeroModifierCap,
                DisableContentInstancing = DisableContentInstancing,
                UnlockTrial1 = UnlockTrial1,
                UnlockTrial2 = UnlockTrial2,
                UnlockTrial3 = false,
                UnlockTrial4 = false,
                UnlockAtriumAccess = UnlockAtriumAccess,
                UnlockBloodDoor = UnlockBloodDoor,
                UnlockSeneschalShop = UnlockSeneschalShop,
                EnableOfferingsStock = false,
                AllowFreeOfferingFallback = false,
                EnableLoopGuards = false,
                DisableStageModifierChoices = DisableStageModifierChoices,
                RestoreFoodHealingAndDisableTraceHeal = RestoreFoodHealingAndDisableTraceHeal,
                DiagnosticLogging = DiagnosticLogging,
                CoopDiagnostics = CoopDiagnostics,
                LogRateLimitMs = LogRateLimitMs,
            };

        public EchoTrialConfig Normalize()
        {
            int maxErrors = Math.Clamp(CircuitBreakerMaxErrors, 1, 100);
            int rateLimitMs = Math.Clamp(LogRateLimitMs, 0, 60_000);
            int restockQty = Math.Clamp(OfferingRestockQuantity, 1, 99);
            int heroModifierCap = ModifierCapPolicy.NormalizeCap(HeroModifierCap);
            return new EchoTrialConfig
            {
                DisableContentInstancing = DisableContentInstancing,
                UnlockAtriumAccess = UnlockAtriumAccess,
                UnlockTrial1 = UnlockTrial1,
                UnlockTrial2 = UnlockTrial2,
                UnlockTrial3 = UnlockTrial3,
                UnlockTrial4 = UnlockTrial4,
                UnlockBloodDoor = UnlockBloodDoor,
                UnlockSeneschalShop = UnlockSeneschalShop,
                EnableOfferingsStock = EnableOfferingsStock,
                OfferingRestockQuantity = restockQty,
                AllowFreeOfferingFallback = AllowFreeOfferingFallback,
                DisableStageModifierChoices = DisableStageModifierChoices,
                RestoreFoodHealingAndDisableTraceHeal = RestoreFoodHealingAndDisableTraceHeal,
                EnableLoopGuards = EnableLoopGuards,
                AllowMultiplayer = AllowMultiplayer,
                AllowCoopReentry = AllowCoopReentry,
                DropEchoBag = DropEchoBag,
                KeepEchoBoons = KeepEchoBoons,
                ReduceTrialEnemyStats = ReduceTrialEnemyStats,
                CoalesceModifierOverflow = CoalesceModifierOverflow,
                HeroModifierCap = heroModifierCap,
                CircuitBreakerMaxErrors = maxErrors,
                LogRateLimitMs = rateLimitMs,
                DiagnosticLogging = DiagnosticLogging,
                CoopDiagnostics = CoopDiagnostics,
            };
        }

        public string FormatSummary()
        {
            return $"legacyPool={DisableContentInstancing}, atrium={UnlockAtriumAccess}, " +
                   $"trials=[1:{UnlockTrial1},2:{UnlockTrial2},3:{UnlockTrial3},4:{UnlockTrial4}], " +
                   $"bloodDoor={UnlockBloodDoor}, seneschalShop={UnlockSeneschalShop}, " +
                   $"offeringsStock={EnableOfferingsStock}(qty={OfferingRestockQuantity}), " +
                   $"freeOfferingFallback={AllowFreeOfferingFallback}, " +
                   $"noDebuffChoices={DisableStageModifierChoices}, foodHealNoTraceHeal={RestoreFoodHealingAndDisableTraceHeal}, " +
                   $"loopGuards={EnableLoopGuards}, allowMultiplayer={AllowMultiplayer}, allowCoopReentry={AllowCoopReentry}, " +
                   $"dropEchoBag={DropEchoBag}, keepEchoBoons={KeepEchoBoons}, reduceTrialEnemyStats={ReportEnemyReduction}, " +
                   (StoryEntrance ? "storyEntrance=True, " : "") +
                   (DirectAltarBloodSacrifice ? "directSacrifice=True, " : "") +
                   $"offlineReduceTrialEnemyStats={ReduceTrialEnemyStats}, " +
                   $"coalesceModifierOverflow={CoalesceModifierOverflow}, heroModifierCap={HeroModifierCap}, coopDiagnostics={CoopDiagnostics}, maxHookErrors={CircuitBreakerMaxErrors}";
        }
    }
}
