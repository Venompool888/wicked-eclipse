namespace CrucibleRestoration
{
    public enum DirectSacrificeDecision
    {
        PassThrough = 0,
        DirectOffer = 1,
        Block = 2,
    }

    public enum StatueMutexDecision
    {
        Allow = 0,
        BlockedByOtherPlayer = 1,
        MissingCallerSlot = 2,
    }

    public readonly struct StatueSlotState
    {
        public StatueSlotState(bool isCaller, bool holdingStatue, ulong statueRaw)
        {
            IsCaller = isCaller;
            HoldingStatue = holdingStatue;
            StatueRaw = statueRaw;
        }

        public bool IsCaller { get; }
        public bool HoldingStatue { get; }
        public ulong StatueRaw { get; }
    }

    public readonly struct DirectOfferingInitPlan
    {
        public DirectOfferingInitPlan(ulong statueRaw)
        {
            EncounterIdLow = 0;
            EncounterIdHigh = 0;
            OfferingGuid = DirectSacrificePolicy.BaselineOfferingGuid;
            StatueRaw = statueRaw;
            OfferingLevel = 0;
            KeepActionExecutionId = false;
        }

        public ulong EncounterIdLow { get; }
        public ulong EncounterIdHigh { get; }
        public long OfferingGuid { get; }
        public ulong StatueRaw { get; }
        public int OfferingLevel { get; }
        public bool KeepActionExecutionId { get; }
    }

    /// <summary>
    /// Pure deterministic policy for skipping the Crucible offering item selection screen
    /// and directly executing the Trial 1 / Trial 2 altar blood-cut sacrifice.
    /// </summary>
    public static class DirectSacrificePolicy
    {
        // OfferingLevel 1 (Common offering) evaluates at 0.0 on the hero scaling curve,
        // avoiding both the null-item NRE in MakeRunOffering and the -0.5 penalty at level 0.
        public const long BaselineOfferingGuid = EchoTrialPolicy.CrucibleOfferingCommonGuid;

        // OpenBeta ContributeCrucibleRunUpgradeItemActionInstanceData unboxed layout.
        public const int ExpectedInstanceSize = 0x58;
        public const int ExpectedEncounterOfferingOffset = 0x30;
        public const int ExpectedRunOfferingOffset = 0x40;
        public const int ExpectedStatueEntityOffset = 0x48;
        public const int ExpectedOfferingLevelOffset = 0x50;

        // OpenBeta InfiniteDungeonPerCharacterData unboxed layout.
        public const int ExpectedPerCharacterDataSize = 0x40;
        public const int ExpectedInteractingStatueOffset = 0x0;

        public static bool HasExpectedInstanceOffsets(
            int instanceSize,
            int encounterOfferingOffset,
            int runOfferingOffset,
            int statueEntityOffset,
            int offeringLevelOffset)
        {
            return instanceSize == ExpectedInstanceSize &&
                   encounterOfferingOffset == ExpectedEncounterOfferingOffset &&
                   runOfferingOffset == ExpectedRunOfferingOffset &&
                   statueEntityOffset == ExpectedStatueEntityOffset &&
                   offeringLevelOffset == ExpectedOfferingLevelOffset;
        }

        public static DirectOfferingInitPlan CreateOfferingInitPlan(ulong statueRaw) =>
            new DirectOfferingInitPlan(statueRaw);

        public static StatueMutexDecision EvaluateStatueMutex(
            StatueSlotState[] slots,
            out ulong previousCallerStatueRaw)
        {
            previousCallerStatueRaw = 0;
            if (slots == null) return StatueMutexDecision.MissingCallerSlot;

            bool callerFound = false;
            bool otherHolding = false;
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                if (slot.IsCaller)
                {
                    callerFound = true;
                    previousCallerStatueRaw = slot.HoldingStatue ? slot.StatueRaw : 0;
                }
                else if (slot.HoldingStatue)
                {
                    otherHolding = true;
                }
            }

            if (otherHolding) return StatueMutexDecision.BlockedByOtherPlayer;
            return callerFound ? StatueMutexDecision.Allow : StatueMutexDecision.MissingCallerSlot;
        }

        public static bool ShouldRollbackStatue(
            int executionId,
            int invalidExecutionId,
            int blockedExecutionId,
            bool callbackInvoked,
            bool threw)
        {
            return threw ||
                   !callbackInvoked ||
                   executionId == invalidExecutionId ||
                   executionId == blockedExecutionId;
        }

        public static bool ShouldInstallAltarHooks(EchoTrialConfig config) =>
            config != null && config.DirectAltarBloodSacrifice;

        public static bool ShouldInstallOfferingHook(EchoTrialConfig config) =>
            config != null && (config.AllowMultiplayer || BossRushPolicy.Enabled(config) || config.DirectAltarBloodSacrifice);

        public static bool IsConfiguredStatue(EchoTrialConfig config, long statueStepGuid)
        {
            if (config == null || !config.DirectAltarBloodSacrifice) return false;
            return statueStepGuid switch
            {
                QuestGateEvaluator.Step011Unlock1stTrial => config.UnlockTrial1,
                QuestGateEvaluator.Step012Unlock2ndTrial => BossRushPolicy.Enabled(config),
                _ => false,
            };
        }

        public static bool IsEligibleStatue(EchoTrialConfig config, long statueStepGuid, bool bossRushReady = true)
        {
            if (!IsConfiguredStatue(config, statueStepGuid)) return false;
            return statueStepGuid != QuestGateEvaluator.Step012Unlock2ndTrial || bossRushReady;
        }

        public static bool ShouldBlockAltarCanInteract(
            EchoTrialConfig config,
            long statueStepGuid,
            long pendingPlaylistGuid,
            bool encounterPending)
        {
            return IsConfiguredStatue(config, statueStepGuid) &&
                   (pendingPlaylistGuid != 0 || encounterPending);
        }

        public static DirectSacrificeDecision EvaluateAltarInteract(
            EchoTrialConfig config,
            long statueStepGuid,
            bool canInteract,
            bool runInProgress,
            long pendingPlaylistGuid,
            bool encounterPending,
            bool bossRushReady = true)
        {
            if (!IsConfiguredStatue(config, statueStepGuid))
                return DirectSacrificeDecision.PassThrough;

            if (!IsEligibleStatue(config, statueStepGuid, bossRushReady) ||
                !canInteract ||
                runInProgress ||
                pendingPlaylistGuid != 0 ||
                encounterPending)
            {
                return DirectSacrificeDecision.Block;
            }

            return DirectSacrificeDecision.DirectOffer;
        }

        public static DirectSacrificeDecision EvaluateRunOffering(
            EchoTrialConfig config,
            long playlistKeyGuid,
            bool runInProgress,
            TrialCheck offeringCheck,
            bool bossRushReady = true)
        {
            if (!IsConfiguredStatue(config, playlistKeyGuid))
                return DirectSacrificeDecision.PassThrough;

            if (!IsEligibleStatue(config, playlistKeyGuid, bossRushReady) ||
                runInProgress ||
                offeringCheck != TrialCheck.Proceed)
            {
                return DirectSacrificeDecision.Block;
            }

            return DirectSacrificeDecision.DirectOffer;
        }
    }
}
