namespace CrucibleRestoration
{
    internal static class BossRushHudPolicy
    {
        internal const int Zone = 1129824205;
        internal const int Room = 7;

        internal static bool Matches(int zone, long bounty, bool duel, int? viewZone) =>
            zone == Zone && bounty == 0 && !duel && (viewZone == null || viewZone == Zone);

        // Only the known reused Darak labels from the old trial. Preserve
        // native translations, custom localization and the real Darak fight.
        internal static string ResolveName(int zone, string name) => zone != Zone ? name : name switch
        {
            "颠覆者达拉克" => "背誓人",
            "福斯泰德達拉克" => "破誓人",
            "Falstead Darak" => "Broken Vow",
            "Général Darak" => "Serment brisé",
            "Darak Inesorabile" => "Voto infranto",
            "Darak el falstead" => "Votivo quebrado",
            "팰스테드 다락" => "깨진 맹세",
            "Фальстед Дарак" => "Нарушенная Клятва",
            "ファルステッド・ダラク" => "破られた誓い",
            "Darak Falstead" => "Złamana Przysięga",
            _ => name
        };
    }
}
