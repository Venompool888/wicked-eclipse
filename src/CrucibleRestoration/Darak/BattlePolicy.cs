namespace DarakDualBoss;

// One immutable release preset for the whole content lifetime, including
// offline play, shared realms before anyone joins, and restored snapshots.
internal sealed class BattlePolicy
{
    internal static readonly BattlePolicy BuiltIn = new();
    private BattlePolicy() { }

    internal bool Multiplayer => true;
    internal bool UseUnbound => true;
    internal bool Balanced => true;
    internal int CooldownPercent => 100;
    internal bool PoisonPool => true;
    internal bool SurvivorEnrage => true;
    internal int HeadHealth => 100;
    internal int HeadDamage => 100;
    internal bool ParryLink => true;
    internal bool DuoCombos => true;
    internal bool BlindBody => true;
    internal bool PairRhythm => true;
    internal bool SynapseEscalation => true;
    internal long MemoryDuration => 7 * UnboundPolicy.One;
    internal bool HeadAudio => true;
    internal bool Diagnostics => false;
    internal int HeadActions => UnboundPolicy.Moves(Balanced).Length;

    internal long Scale(SurvivorPolicy.Stat stat, long raw, bool head, bool plague, bool enraged) =>
        SurvivorPolicy.Scale(stat, raw, head, plague, enraged, HeadHealth, HeadDamage, BlindBody);
}

// NPC attachments carry these storage indices in the frame. The extra NPC
// distinguishes the two heads before either controller block is available.
internal readonly record struct DarakNpcIndices(int Normal, int Head, int Plague, int PlagueHead)
{
    internal bool Valid => Normal > 0 && Head > 0 && Plague > 0 && PlagueHead > 0 &&
        Normal != Head && Normal != Plague && Normal != PlagueHead &&
        Head != Plague && Head != PlagueHead && Plague != PlagueHead;

    internal string Signature => Valid
        ? System.FormattableString.Invariant($"blind-v3/{Normal}/{Head}/{Plague}/{PlagueHead}")
        : "unavailable";

    internal bool Identify(int index, out bool head, out bool plague)
    {
        head = plague = false;
        if (index <= 0 || (index != Normal && index != Head && index != Plague && index != PlagueHead) || !Valid)
            return false;
        head = index == Head || index == PlagueHead;
        plague = index == Plague || index == PlagueHead;
        return true;
    }
}
