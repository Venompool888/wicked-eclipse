using System;

namespace CrucibleRestoration
{
    internal enum BossRushMemberLifeState { Alive, Dead, Unknown }
    internal readonly record struct RoomNugget(long Bucket, long Nugget);
    internal readonly record struct BossRushMember(bool InRun, bool Alive, int Completed, BossRushMemberLifeState Life)
    {
        internal BossRushMember(bool InRun, bool Alive, int Completed)
            : this(InRun, Alive, Completed, Alive ? BossRushMemberLifeState.Alive : BossRushMemberLifeState.Dead)
        {
        }
    }

    internal static class BossRushRoomPolicy
    {
        // All seven fights reuse the same physical arena. Only the character's
        // own progress distinguishes consecutive visits, including after a clear.
        internal static bool IsRescueRoom(int floor, int completed, long room, long chunk, long spawn, int requiredFloor = 0) =>
            BossRushPolicy.BossNugget(floor) != 0 && completed == floor - 1 &&
            (requiredFloor == 0 || floor == requiredFloor) &&
            BossRushPolicy.ValidDestination(floor, room, chunk, spawn);

        // TeleportPlayersTo commits max(0, destination - 1) per participant.
        // During the call the group can still span two progress values. The
        // teleport argument owns that interval. Never break a tie by list order.
        internal static int CurrentFloor(ReadOnlySpan<int> completed)
        {
            if (completed.IsEmpty || completed[0] < 0 || completed[0] >= BossRushPolicy.LastRoom) return -1;
            foreach (int value in completed)
                if (value != completed[0]) return -1;
            return completed[0] + 1;
        }

        // Until all active characters are represented, the visible subset
        // could consist entirely of players still on the preceding floor.
        internal static int CurrentFloor(ReadOnlySpan<BossRushMember> members, int expectedMembers) =>
            expectedMembers == members.Length ? CurrentFloor(members) : -1;

        // Native TeleportPlayersTo skips dead heroes during floor transitions.
        // Exclude dead participants in the respawn window so living teammates
        // keep BossBucket and clear-condition rebinding pinned to the next boss.
        // Return -1 whenever any active participant's life state is unknown.
        internal static int CurrentFloor(ReadOnlySpan<BossRushMember> members)
        {
            int expected = -1;
            foreach (var member in members)
            {
                if (!member.InRun) continue;
                if (member.Life == BossRushMemberLifeState.Unknown) return -1;
                if (member.Life != BossRushMemberLifeState.Alive) continue;
                if (member.Completed < 0 || member.Completed >= BossRushPolicy.LastRoom) return -1;
                if (expected < 0) expected = member.Completed;
                else if (member.Completed != expected) return -1;
            }
            return expected < 0 ? -1 : expected + 1;
        }

        internal static bool IsBucketReadyForRebind(int floor, long integratedNugget, bool activeAndStable, bool busy)
        {
            long expected = BossRushPolicy.BossNugget(floor);
            return expected != 0 && activeAndStable && !busy && integratedNugget == expected;
        }

        internal static bool ShouldReturnBelowPool(bool alive, bool teleporting, int floor, bool inLobby, bool accepted) =>
            alive && !teleporting && !accepted && (inLobby || floor <= 0);

        internal static long SelectBossNugget(int floor, long chunk, ReadOnlySpan<RoomNugget> candidates)
        {
            if (chunk != BossRushPolicy.BossChunk) return 0;
            long expected = BossRushPolicy.BossNugget(floor);
            if (expected == 0) return 0;

            long selected = 0;
            foreach (var candidate in candidates)
            {
                if (candidate.Bucket == 0 || candidate.Nugget == 0) return 0;
                if (candidate.Bucket != BossRushPolicy.BossBucket) continue;
                if (candidate.Nugget != expected || selected != 0) return 0;
                selected = candidate.Nugget;
            }
            return selected;
        }

        // SetFloor clears enemy counts and timers. Never reset a live encounter
        // twice, nor steal the first binding (-1) from the native resolver.
        internal static bool ShouldRebind(long boundChunk, int boundId, int actualId, bool integrated) =>
            boundChunk == BossRushPolicy.BossChunk && integrated &&
            boundId >= 0 && actualId >= 0 && boundId != actualId;
    }
}
