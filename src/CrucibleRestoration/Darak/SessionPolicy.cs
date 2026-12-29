using System;
using System.Collections.Generic;

namespace DarakDualBoss;

internal static class SessionPolicy
{
    // Keep the old plugin identities solely for duplicate installation detection.
    private const string StandaloneAssembly = "DarakDualBoss";
    private const string DisplayName = "Darak Dual Boss";

    internal static bool IsStandalonePlugin(string melonName, string assemblyName) =>
        string.Equals(melonName, DisplayName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(assemblyName, StandaloneAssembly, StringComparison.OrdinalIgnoreCase);

    private static readonly HashSet<string> MainMenuSceneNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "mainMenu",
        "main_menu",
        "startMenu",
        "start_menu",
        "title",
        "titleScreen",
        "title_screen",
    };

    internal static bool IsMainMenuScene(string sceneName)
    {
        if (string.IsNullOrWhiteSpace(sceneName)) return false;

        string candidate = sceneName.Trim();
        int slash = Math.Max(candidate.LastIndexOf('/'), candidate.LastIndexOf('\\'));
        if (slash >= 0 && slash + 1 < candidate.Length)
        {
            candidate = candidate.Substring(slash + 1);
        }

        if (candidate.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
        {
            candidate = candidate.Substring(0, candidate.Length - ".unity".Length);
        }

        return MainMenuSceneNames.Contains(candidate);
    }

    internal const long Prefix = 0x40004441524B0000L;
    internal const long HeadNpc = Prefix + 1;
    internal const long HeadEntity = Prefix + 2;
    internal const long HeadAi = Prefix + 3;
    internal const long NormalNpc = Prefix + 5;
    internal const long PlagueNpc = Prefix + 6;
    internal const long NormalAi = Prefix + 7;
    internal const long PlagueAi = Prefix + 8;
    internal const long Orb = Prefix + 9;
    internal const long Ring = Prefix + 10;
    internal const long Pool = Prefix + 11;
    internal const long HeadResolver = Prefix + 12;
    internal const long NormalEntity = Prefix + 13;
    internal const long PlagueEntity = Prefix + 14;
    internal const long PlagueHeadNpc = Prefix + 15;
    internal const long OriginalHeadResolver = 1215017956776084895L;
    internal const long SludgeProjectile = 3766448274741735532L;
    internal const long TentacleCascade = 325871214088544807L;
    internal const long SludgeCascade = 3762141233578195965L;
    internal const long TentaclePopup = 1999764700697118155L;
    internal const long OriginalHeadEntity = 3513222326488923676L;
    internal const long OriginalNormalEntity = 3157231098325887256L;
    internal const long OriginalPlagueEntity = 1412685858318819478L;

    // Asset registration is part of content initialization. Its order must
    // not depend on the order in which player characters become available.
    internal static bool Prepare(bool? offline, bool multiplayer, bool excluded) =>
        !excluded && (offline == true || multiplayer);

    internal static bool CanTransform(bool? offline, bool multiplayer, bool excluded, int active, int connected)
    {
        if (!offline.HasValue || excluded || active < 1) return false;
        // Native phase 1 has one spawn opportunity. Joining/leaving players
        // change the two roster counts at different ticks. Neither count is
        // needed to choose assets or to bind the native pair in a shared world.
        return offline.Value ? active == 1 && connected is 0 or 1 : multiplayer;
    }

    // Only prefab loading uses donor identities. Quantum resolves the private
    // simulation data and the original event/projection assets independently.
    internal static long Prefab(long id) => id switch
    {
        HeadNpc or PlagueHeadNpc => EncounterPolicy.Head,
        HeadEntity => OriginalHeadEntity,
        NormalEntity => OriginalNormalEntity,
        PlagueEntity => OriginalPlagueEntity,
        NormalNpc => EncounterPolicy.Body,
        PlagueNpc => EncounterPolicy.PlaguedBody,
        Orb => SludgeProjectile,
        Ring => TentacleCascade,
        Pool => SludgeCascade,
        _ => id
    };
}
