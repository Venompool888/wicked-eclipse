namespace CrucibleRestoration
{
    internal readonly record struct RushRoom(long Floor, int Type, long Chunk, long Bucket, long Nugget);

    // OpenBeta 27653031. Index zero is the entrance, supplied by FinishGenerating.
    // The old second playlist GUID now belongs to the fourth statue.
    internal static class BossRushPolicy
    {
        internal const long Playlist = 5973112006018325L;
        internal const long Rule = 2946075651551688602L;
        internal const long BossChunk = 2924819513664309194L;
        internal const long BossBucket = 3520999958539599033L;
        internal const long BossFloor = 402881206395237272L;
        internal const long Entrance = 1492637227369307384L;
        internal const long EntranceChunk = 2273908412218907354L;
        internal const long ReturnPoint = 641656453459156268L; // Nearest spawn to bowl two in this build.
        internal const int LastRoom = 8;
        internal const int RosterRevision = 2;

        internal static long BossNugget(int index) => index switch
        {
            1 => 738488087421578882L,  // Warrick
            2 => 347037536032162506L,  // Riven Twins
            3 => 4088593489119459626L, // Sewer Darak (plaguedDarakBossFight, native P1->P2)
            4 => 4168046500656966451L, // Lost Huntress (Plague Bear) on Donor A
            5 => 1895530167724632230L, // Caretaker + Tusk on Donor B
            6 => 4566086479376758879L, // Mounted Echo Knight, including the native dismount
            7 => 494262534656620643L,  // Broken Vow (Executioner)
            _ => 0
        };

        internal static RushRoom Room(int index) => index switch
        {
            // The original second statue's choice chests have their own loot source.
            LastRoom => new(1761522270753473358L, 4, 4357950812996533142L, 1770080150265468370L, 2272854189133140808L),
            >= 1 and <= 7 => new(BossFloor, 6, BossChunk, BossBucket, BossNugget(index)),
            _ => default
        };

        internal static bool Enabled(EchoTrialConfig config) =>
            config is { UnlockTrial2: true, DisableContentInstancing: true };

        internal static bool Active(EchoTrialConfig config, TrialPhase phase, long key, long source) =>
            Enabled(config) && phase is TrialPhase.Open or TrialPhase.Locked &&
            key == QuestGateEvaluator.Step012Unlock2ndTrial && source == Playlist;

        internal static long Spawn(int index) => index switch
        {
            LastRoom => 2674669725237112112L,
            >= 1 and <= 7 => 2668302819646313143L,
            _ => 0
        };

        // Primary NPC instance in each individual BossC encounter. Floor 5 also
        // carries a deterministic secondary instance (Tusk) on Donor B.
        internal static int BossInstance(int index) => index switch
        {
            1 => -195804871, 2 => -151632346, 3 => 877923870, 4 => -214597907,
            5 => 92273670, 6 => 1078548516, 7 => -1736484318,
            _ => 0
        };

        internal static int SecondaryBossInstance(int index) =>
            index == 5 ? BossRushDonorPolicy.TuskInstanceId : 0;

        internal static bool MatchesBossInstance(int index, int instanceId) =>
            instanceId != 0 && (BossInstance(index) == instanceId || SecondaryBossInstance(index) == instanceId);

        internal static int FindBossFloor(int instanceId)
        {
            if (instanceId == 0) return 0;
            for (int i = 1; i < LastRoom; i++)
                if (MatchesBossInstance(i, instanceId)) return i;
            return 0;
        }

        internal static bool ValidDestination(int index, long floor, long chunk, long spawn) =>
            spawn != 0 && spawn == Spawn(index) && Room(index).Floor == floor && Room(index).Chunk == chunk;

        // Check the generated contents separately from the destination. BossC
        // reuses the same floor, chunk and spawn for seven different encounters.
        internal static bool ValidGeneratedContent(int index, int count, long nugget) =>
            count == 1 && nugget != 0 && Room(index).Nugget == nugget;

        // FindNextFloorForPosition probes the pool's target in the entrance
        // chunk (0). The later trigger resolves the first fight (1) separately.
        internal static bool ValidPoolProbe(int index, long floor, long chunk, long spawn) => index switch
        {
            0 => floor == Entrance && chunk == EntranceChunk && spawn == ReturnPoint,
            1 => ValidDestination(1, floor, chunk, spawn),
            _ => false
        };
    }
}
