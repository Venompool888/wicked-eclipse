namespace CrucibleRestoration
{
    internal static class BossRushHudPolicy
    {
        internal const int Zone = 1129824205;
        internal const int Room = 7;
        internal const int HuskZone = -1626030785;
        internal const int HuskRoom = 2;
        internal const int LangTraditionalChinese = 6;
        internal const int LangSimplifiedChinese = 7;
        internal const int LangEnglish = 0;

        internal static string ExecutionerName(int language, string nativeName) => language switch
        {
            LangTraditionalChinese => "破誓人",
            LangSimplifiedChinese => "背誓人",
            LangEnglish => "Broken Vow",
            _ => string.IsNullOrWhiteSpace(nativeName) ? "Broken Vow" : ResolveName(Zone, nativeName)
        };

        internal static string BulwarkName(int language, string nativeName) => language switch
        {
            LangTraditionalChinese => "壁壘",
            LangSimplifiedChinese => "壁垒",
            LangEnglish => "Bulwark",
            _ => string.IsNullOrWhiteSpace(nativeName) ? "Bulwark" : nativeName
        };

        internal static string ResolveBarName(int language, bool body, string nativeName,
            (bool Body, string Name) previous, (bool Body, string Name) other)
        {
            // A pooled slot may still show the dead boss when the survivor moves to slot zero.
            if (previous.Body != body && (nativeName == previous.Name || string.IsNullOrWhiteSpace(nativeName)))
                nativeName = other.Body == body ? other.Name : null;
            return body ? ExecutionerName(language, nativeName) : BulwarkName(language, nativeName);
        }

        // A shield that has not detached has no independent bar. Compact after either death.
        internal static (int ExecutionerSlot, int ShieldSlot) ResolveBarSlots(
            bool executionerAlive, bool shieldDetached, bool shieldAlive) =>
            (executionerAlive ? 0 : -1, shieldDetached && shieldAlive ? (executionerAlive ? 1 : 0) : -1);

        internal static int BarCount((int ExecutionerSlot, int ShieldSlot) slots) =>
            System.Math.Max(slots.ExecutionerSlot, slots.ShieldSlot) + 1;

        internal readonly record struct Bar(float Health, float Stagger);
        internal readonly record struct Bars(Bar Body, Bar Shield)
        {
            internal (int ExecutionerSlot, int ShieldSlot) Slots =>
                ResolveBarSlots(Body.Health > 0, Shield.Health > 0, Shield.Health > 0);
            internal int Count => BarCount(Slots);
        }

        internal interface IBarReader
        {
            Bar Read(bool body);
        }

        // Missing minion data during a handoff cannot invalidate an already read
        // body bar. Likewise a removed main entity must not hide its surviving shield.
        internal static Bars ReadBars<T>(ref T reader, System.Action<bool, System.Exception> fault)
            where T : struct, IBarReader
        {
            Bar body = default, shield = default;
            try { body = reader.Read(true); }
            catch (System.Exception ex) { fault(true, ex); }
            try { shield = reader.Read(false); }
            catch (System.Exception ex) { fault(false, ex); }
            return new Bars(body, shield);
        }

        internal static float HealthRatio(long amount, long maximum) =>
            maximum > 0 ? System.Math.Clamp((float)amount / maximum, 0f, 1f) : 0f;

        internal static bool RebuildPublication(int nativeCount, float alpha, int desiredCount) =>
            nativeCount != desiredCount || (desiredCount > 0) != (alpha > 0f);

        internal struct HealthTrace
        {
            private ulong _entity;
            private long _last;
            private bool _decreased, _dead;

            internal string Observe(ulong entity, long amount, bool dead)
            {
                bool first = _entity != entity;
                if (first) { _entity = entity; _dead = _decreased = false; }
                bool lower = !first && amount < _last;
                _last = amount;
                if (dead && !_dead) { _dead = true; return "dead"; }
                if (first) return "initial";
                if (lower && !_dead && !_decreased) { _decreased = true; return "decreased"; }
                return null;
            }
        }

        internal static bool ShouldBlendInHud(bool hasVisibleBoss, bool isWatchingCinematic) =>
            hasVisibleBoss && !isWatchingCinematic;

        internal static string DescribeSlotChange((int ExecutionerSlot, int ShieldSlot) previous,
            (int ExecutionerSlot, int ShieldSlot) current) => previous == current ? null :
            $"[boss-hud] bars={BarCount(previous)}->{BarCount(current)} executionerSlot={current.ExecutionerSlot} shieldSlot={current.ShieldSlot}";

        internal static bool IsInEncounterRoom(int room) => room == Room;

        internal static bool Matches(int zone, long bounty, bool duel, int? viewZone) =>
            zone == Zone && bounty == 0 && !duel && (viewZone == null || viewZone == Zone);

        // The Husk has a native single-boss strategy. Wait for it to replace
        // Warrick's before touching the pooled label. Broken Vow can lack one.
        internal static int ViewedRoom(int room, int zone, long bounty, bool duel, int? viewZone)
        {
            if (room == HuskRoom && zone == HuskZone && viewZone == HuskZone && bounty == 0 && !duel)
                return HuskRoom;
            return IsInEncounterRoom(room) && Matches(zone, bounty, duel, viewZone) ? Room : 0;
        }

        internal static bool ShouldRestoreHuskName(string original, string current) =>
            original != current && ResolveName(HuskZone, original) == current;

        // OpenBeta's entity uses warrickTheTorn.name while the NPC specifies
        // bossBounties.wallowingHusk.name. Keep other translations untouched.
        internal static string ResolveName(int zone, string name) => zone switch
        {
            HuskZone => name switch
            {
                "变异者沃里克" => "堕落外壳",
                "裂變者沃里克" => "泥濘外殼",
                "Warrick the Torn" => "Wallowing Husk",
                "Warrick l'Infecté" => "Carcasse bourbeuse",
                "Warrick il lacerato" => "Guscio autocommiserante",
                "Warrick der Entrissene" => "Suhlende Hülle",
                "Warrick el Guiñaposo" => "Cascarón revolcándose",
                "Warrick, o Infecto" => "Casca Chafurdeira",
                "토른 워릭" => "구르는 껍질",
                "Разделенный Варрик" => "Тяжелый панцирь",
                "異形化したウォリック" => "ワロウイング・ハスク",
                "Warrick Rozdarty" => "Pogrążona Łuska",
                "Çarpık Warrick" => "Debelenen Kabuk",
                _ => name
            },
            Zone => ResolveBrokenVowName(name),
            _ => name
        };

        // Only the known reused Darak labels from the old trial. Preserve
        // native translations, custom localization and the real Darak fight.
        private static string ResolveBrokenVowName(string name) => name switch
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
