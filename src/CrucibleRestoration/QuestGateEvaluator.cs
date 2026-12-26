namespace CrucibleRestoration
{
    /// <summary>
    /// Pure runtime evaluator for OpenBeta Crucible quest step gates and conditions.
    /// </summary>
    public static class QuestGateEvaluator
    {
        internal const long AllRoadsLead = 3131458977587129349L;
        internal const long Sacrament = 2344511009826408226L;
        internal const long Step010TalkWithElsaAtMarket = 2701925613416510916L;
        internal const long Step020MeetElsaInAntechamber = 1161011678786717236L;
        internal const long Step030TalkToElsaInAntechamber = 813149623632863025L;
        internal const long Step050AwakenTheCrypt = 3367255505117487731L;
        internal const long Step055TalkWithElsaInAtrium = 3830583146270084709L;
        internal const long GuardMontainInteraction = 3547025458926443680L;
        internal const long ElsaCrucibleDialog = 102447488335519336L;

        public const long Step011Unlock1stTrial = 2251363314814285506L;
        public const long Step012Unlock2ndTrial = 346285554720904463L;
        public const long Step013Unlock3rdTrial = 3364572276970703445L;
        public const long Step014Unlock4thTrial = 3608783914008302703L;
        public const long Step040MakeBloodOffering = 2667563965767196101L;
        public const long Step023UnlockShop = 4149605938994617421L;

        public const int QuestStepStateInactive = 0;
        public const int QuestStepStateActive = 1;
        public const int QuestStepStateCompleted = 2;

        public readonly record struct GateDecision(bool ShouldOverride, bool ResultValue, string RuleName);

        // Also invert the earlier dialogue branches. Otherwise they win before
        // the marketplace branch can play its native step 010 action.
        internal static GateDecision EvaluateElsaPrerequisite(long quest, int state, bool invert,
            bool isElsa, bool registered, bool sacramentComplete) =>
            quest == AllRoadsLead && state == 2 && isElsa && !registered && sacramentComplete
                ? new GateDecision(true, !invert, "ElsaMarket") : default;

        // OpenBeta gates stonemasonsShop/{default, floorDestroyed} on the stripped
        // All Roads Lead quest via globalCrucibleStateBefore/AfterAllRoadsLead.
        // Match only those two AmbienceStateDefinitionData conditions when atrium
        // access is allowed (both StoryEntrance and shortcut UnlockAtriumAccess).
        internal static GateDecision EvaluateMasonryFloorPrerequisite(
            long quest,
            int state,
            bool invert,
            bool isMasonryFloorCondition,
            bool registered,
            EchoTrialConfig config,
            bool overridesAllowed,
            SpokenEntranceProgress progress = default) =>
            quest == AllRoadsLead &&
            state == QuestStepStateCompleted &&
            isMasonryFloorCondition &&
            !registered &&
            EchoTrialPolicy.ShouldUnlockAtriumAccess(config, overridesAllowed, progress)
                ? new GateDecision(true, !invert, "MasonryFloor")
                : default;

        public static bool IsCompletedStepEnabled(long stepGuid, EchoTrialConfig config, bool introComplete = false) =>
            IsConfiguredUnlock(stepGuid, config) && (!config.StoryEntrance || introComplete);

        internal static bool IsConfiguredUnlock(long stepGuid, EchoTrialConfig config)
        {
            if (config == null) return false;
            return stepGuid switch
            {
                Step011Unlock1stTrial => config.UnlockTrial1,
                Step012Unlock2ndTrial => BossRushPolicy.Enabled(config),
                Step013Unlock3rdTrial => config.UnlockTrial3,
                Step014Unlock4thTrial => config.UnlockTrial4,
                Step023UnlockShop => config.UnlockSeneschalShop,
                _ => false,
            };
        }

        public static bool TryGetTargetConditionState(long stepGuid, EchoTrialConfig config, out int targetState,
            out string ruleName, bool introComplete = false)
        {
            if (config != null)
            {
                if (IsCompletedStepEnabled(stepGuid, config, introComplete))
                {
                    targetState = QuestStepStateCompleted;
                    ruleName = GetRuleName(stepGuid);
                    return true;
                }

                if (stepGuid == Step040MakeBloodOffering && config.UnlockBloodDoor && !config.StoryEntrance)
                {
                    targetState = QuestStepStateActive;
                    ruleName = "BloodDoor";
                    return true;
                }
            }

            targetState = QuestStepStateInactive;
            ruleName = string.Empty;
            return false;
        }

        /// <summary>
        /// Evaluates QuantumConditionQuestStepState.ConditionPassedInternal.
        /// Matches both step GUID and expected State so unrelated state queries pass through to native save state.
        /// </summary>
        public static GateDecision EvaluateCondition(
            long stepGuid,
            int expectedState,
            bool invert,
            EchoTrialConfig config,
            bool overridesAllowed,
            bool introComplete = false)
        {
            if (!overridesAllowed || config == null)
            {
                return new GateDecision(false, false, string.Empty);
            }

            if (!TryGetTargetConditionState(stepGuid, config, out int targetState, out string ruleName, introComplete))
            {
                return new GateDecision(false, false, string.Empty);
            }

            if (expectedState != targetState)
            {
                return new GateDecision(false, false, string.Empty);
            }

            return new GateDecision(true, !invert, ruleName);
        }

        public static GateDecision EvaluateIsQuestStepComplete(
            long stepGuid,
            EchoTrialConfig config,
            bool overridesAllowed,
            bool introComplete = false)
        {
            if (!overridesAllowed || config == null)
            {
                return new GateDecision(false, false, string.Empty);
            }

            if (!IsCompletedStepEnabled(stepGuid, config, introComplete))
            {
                return new GateDecision(false, false, string.Empty);
            }

            return new GateDecision(true, true, GetRuleName(stepGuid));
        }

        private static string GetRuleName(long stepGuid) => stepGuid switch
        {
            Step011Unlock1stTrial => "Trial1",
            Step012Unlock2ndTrial => "Trial2",
            Step013Unlock3rdTrial => "Trial3",
            Step014Unlock4thTrial => "Trial4",
            Step040MakeBloodOffering => "BloodDoor",
            Step023UnlockShop => "SeneschalShop",
            _ => "Unknown",
        };
    }
}
