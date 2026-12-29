namespace CrucibleRestoration
{
    internal static class BossRushHudPolicy
    {
        internal const int Zone = 1129824205;
        internal const int Room = 7;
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
            LangTraditionalChinese => "堡壘",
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
            // Keep a surviving boss's already resolved label if its sibling died before a fresh native read.
            else if (previous.Body == body && string.IsNullOrWhiteSpace(nativeName) && !string.IsNullOrWhiteSpace(previous.Name))
                nativeName = previous.Name;
            return body ? ExecutionerName(language, nativeName) : BulwarkName(language, nativeName);
        }

        internal static ulong SelectBindingEntity(bool body, ulong executionerRaw, ulong shieldRaw) =>
            body ? executionerRaw : shieldRaw;

        internal struct HudNameCache
        {
            private int _language;
            private ulong _bodyEntity, _shieldEntity;
            private string _bodyName, _shieldName;

            internal void Sync(int language, ulong bodyEntity, ulong shieldEntity)
            {
                if (_language != language)
                {
                    _language = language;
                    _bodyEntity = _shieldEntity = 0UL;
                    _bodyName = _shieldName = null;
                    return;
                }
                if (_bodyEntity != bodyEntity) { _bodyEntity = bodyEntity; _bodyName = null; }
                if (_shieldEntity != shieldEntity) { _shieldEntity = shieldEntity; _shieldName = null; }
            }

            internal string Get(int language, bool body, ulong entity)
            {
                if (_language != language || entity == 0UL) return null;
                return body
                    ? (_bodyEntity == entity ? _bodyName : null)
                    : (_shieldEntity == entity ? _shieldName : null);
            }

            internal void Store(int language, bool body, ulong entity, string resolved)
            {
                if (_language != language || entity == 0UL || string.IsNullOrWhiteSpace(resolved)) return;
                if (body) { _bodyEntity = entity; _bodyName = resolved; }
                else { _shieldEntity = entity; _shieldName = resolved; }
            }

            internal bool MatchesOtherRole(int language, bool body, string candidate)
            {
                if (string.IsNullOrWhiteSpace(candidate) || _language != language) return false;
                string other = body ? _shieldName : _bodyName;
                return !string.IsNullOrWhiteSpace(other) && candidate == other;
            }

            internal void Clear()
            {
                _language = -1;
                _bodyEntity = _shieldEntity = 0UL;
                _bodyName = _shieldName = null;
            }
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

        internal static int ViewedRoom(int room, int zone, long bounty, bool duel, int? viewZone) =>
            IsInEncounterRoom(room) && Matches(zone, bounty, duel, viewZone) ? Room : 0;

        internal static string ResolveName(int zone, string name) => zone switch
        {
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
