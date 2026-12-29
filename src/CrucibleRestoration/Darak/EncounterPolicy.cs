namespace DarakDualBoss;

internal static class EncounterPolicy
{
    internal const long Head = 3446874345664778689L;
    internal const long Throw = 2282961971137914121L;
    internal const long Body = 3711191055483541011L;
    internal const long PlaguedBody = 1224234026857907349L;
    internal const long BodyStagger = 3541222753367376471L;
    internal const long HeadStagger = 903386003195285065L;
    internal const long HeadMediumHit = 2799392153253769314L;
    internal const long HeadLightHit = 4028819361211046250L;
    internal const long BodyDeath = 1271011606104120234L;
    internal const long HeadDeath = 3616052996108672836L;

    internal static bool IsHitReaction(long id) =>
        id is BodyStagger or HeadStagger or HeadMediumHit or HeadLightHit or BodyDeath or HeadDeath;

    internal static bool CanSympatheticStagger(bool partnerAlive, long partnerAction, long partnerBase,
        bool partnerAirborne = false)
    {
        if (!partnerAlive || partnerAirborne) return false;
        if (partnerAction is Throw or BodyDeath or HeadDeath or BodyStagger or HeadStagger) return false;
        if (partnerBase is Throw or BodyDeath or HeadDeath or BodyStagger or HeadStagger) return false;
        return true;
    }

    internal static long SympatheticStaggerReaction(bool partnerIsHead) =>
        partnerIsHead ? HeadStagger : BodyStagger;

    internal static bool IsParryReaction(bool responseParried, bool hasParrier, bool isDeath) =>
        !isDeath && (responseParried || hasParrier);

    internal static bool IsDarak(long id) =>
        id is 4509566759746115499L or 2477050474038556132L or 1792616620072187003L;

    internal static bool CanReplace(long id, ulong parent, ulong agent, bool slotFree) =>
        slotFree && parent != 0 && parent == agent && id == Head;

    internal static bool CanBind(int phase, ulong body, ulong head, ulong current) =>
        phase == 2 && body != 0 && head != 0 && head != body && (current == 0 || current == head);

    internal static bool CanWake(long lower, long upper, bool spawnedThisFrame) =>
        !spawnedThisFrame && lower != Throw && upper != Throw;

    // After a partial landing, finish only the missing steps. Never undo later
    // combat or cleanup flags just because the character is still alive.
    internal static bool ShouldClearDormantFlags(bool promotedNow, bool pending = false) => promotedNow || pending;

    // Vanilla darakMutantHeadData ships with no damage receivers during its throw
    // flight. Keep damage receivers and target-lock disabled until Wake() promotes
    // combat physics on landing.
    internal static bool ShouldProtectAirborneHead(bool justSpawned, bool promoted, bool flightFinished) =>
        justSpawned || (!promoted && !flightFinished);

    internal static bool ShouldRestoreHeadDamageReceivers(bool promotedNow, bool pending = false) => promotedNow || pending;

    // The OpenBeta throw has 296 animation ticks. Empty layers while the
    // native command is being queued are not proof that it has landed.
    internal const long ThrowDuration = 323310L;
    internal static bool FlightFinished(long lower, long upper, bool justSpawned,
        bool alreadyPromoted, long now, long spawnTime, long delta) =>
        CanWake(lower, upper, justSpawned) &&
        (alreadyPromoted || (spawnTime >= 0 && now >= spawnTime && delta > 0 &&
            now - spawnTime >= ThrowDuration - delta));

    private const long TargetRange = 60L * 65536;

    // Reject remote coordinates before squaring. A displacement of 2^32
    // fixed-point units would otherwise wrap its squared distance to zero.
    internal static long TargetDistanceSquared(long fromX, long fromZ, long toX, long toZ)
    {
        static ulong Gap(long a, long b) => unchecked(a >= b ? (ulong)a - (ulong)b : (ulong)b - (ulong)a);
        ulong x = Gap(fromX, toX), z = Gap(fromZ, toZ);
        if (x > TargetRange || z > TargetRange) return -1;
        long square = (long)(x * x + z * z);
        return square <= TargetRange * TargetRange ? square : -1;
    }

    internal static bool PreferTarget(ulong candidate, long distanceSquared, ulong best, long bestDistanceSquared) =>
        candidate != 0 && distanceSquared >= 0 && distanceSquared <= TargetRange * TargetRange &&
        (best == 0 || distanceSquared < bestDistanceSquared ||
         (distanceSquared == bestDistanceSquared && candidate < best));

    internal const long SwipeWindupEnd = 34079L; // 0.52s, before ActiveStartTime (0.533s) and spit release (0.55s)
    internal const long LeapWindupEnd = 42598L;  // 0.65s, takeoff charge well before landing ActiveStartTime (1.008s)

    internal static int WindupTurnSpeedDeg(long clip, long time)
    {
        if (time < 0) return 0;
        if (clip == MovesPolicy.Swipe && time <= SwipeWindupEnd) return 460;
        if (clip == MovesPolicy.Leap && time <= LeapWindupEnd) return 420;
        return 0;
    }

    // Idle only. Never write over a swipe, leap, hit reaction or the
    // original aerial throw. Let native steering handle the final arc.
    internal static bool NeedsTurn(long lower, long upper, long idle, long distanceSquared, long dot) =>
        lower == 0 && upper == 0 && idle >= 2 * 65536L &&
        distanceSquared >= 16384L * 16384 && distanceSquared <= 3600L * 65536 * 65536 &&
        dot < 46341; // outside the narrowest (45 degree) attack cone

    // A value scoped to one invocation of UpdateDarakMutant. Confirm the
    // native spawn result before accepting the next member of the pair.
    internal struct Transformation
    {
        public ulong Parent;
        public ulong BodyEntity;
        public ulong HeadEntity;
        public bool Plague { get; private set; }
        private readonly long SelectedHead => Plague ? SessionPolicy.PlagueHeadNpc : SessionPolicy.HeadNpc;

        public long Select(long npc, ulong parent, bool primary)
        {
            if (parent == 0 || parent != Parent || HeadEntity != 0) return npc;
            if (primary && BodyEntity == 0 && npc is Body or PlaguedBody)
            {
                // Native stat queries can already run inside SpawnMinion.
                // Use this attempt's variant, even when retrying a failed spawn.
                Plague = npc == PlaguedBody;
                return Plague ? SessionPolicy.PlagueNpc : SessionPolicy.NormalNpc;
            }
            if (BodyEntity != 0 && !primary && CanReplace(npc, parent, Parent, HeadEntity == 0))
                return SelectedHead;
            return npc;
        }

        public void Accept(long npc, ulong parent, ulong spawned)
        {
            if (parent == 0 || Parent != parent || HeadEntity != 0) return;
            if (BodyEntity == 0 && npc is SessionPolicy.NormalNpc or SessionPolicy.PlagueNpc)
            {
                Plague = spawned != 0 && npc == SessionPolicy.PlagueNpc;
                BodyEntity = spawned;
            }
            else if (npc == SelectedHead && spawned != 0 && BodyEntity != 0 && BodyEntity != spawned)
                HeadEntity = spawned;
        }
    }

    internal static bool CanFinish(bool nativeDecision, bool bodyAlive, bool headAlive) =>
        nativeDecision && !bodyAlive && !headAlive;
}
