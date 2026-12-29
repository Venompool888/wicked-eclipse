using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CrucibleRestoration;
using DarakDualBoss;
using Xunit;
using static CrucibleRestoration.BossRushPolicy;
using static CrucibleRestoration.BossRushRoomPolicy;
using static CrucibleRestoration.CoopReentryPolicy;

namespace CrucibleRestorationTests;

// Native stages are scripted inputs. The roster, landing, transfer, room selection,
// Darak finish gate and boss-specific overrides are the code shipped by the mod.
internal static class RushJourney
{
    internal const long Key = QuestGateEvaluator.Step012Unlock2ndTrial;
    internal enum Stage
    {
        Pool, Approach, StoryLeap, Pursuit, TwinsHigh, TwinsMiddle, TwinsLow,
        Human, Split, Airborne, Landed, Half, BodyOnly, HeadOnly,
        Huntress, HuntressSecond, Both, CaretakerOnly, TuskOnly,
        Mounted, Dismount, OnFoot, ShieldHeld, Detaching, Detached, Reattached, ShieldDead,
        Cleared, Reward, Return
    }

    internal readonly record struct Step(int Floor, Stage At);

    // The expected route is independent of the production room lookup table.
    private static readonly long[] Expected =
    {
        0, 738488087421578882L, 347037536032162506L, 4088593489119459626L,
        4168046500656966451L, 1895530167724632230L, 4566086479376758879L,
        494262534656620643L, 2272854189133140808L
    };
    private static readonly long[] Strategies =
    {
        0, 1379353382702939381L, 3484702256751323333L, 3966694298083862108L,
        220368044461660881L, 584547528318145847L, 2948154980826799008L, 3763531183571783452L
    };

    // Enumerate the Cartesian product of the two paired fights and the finale.
    internal static IEnumerable<Step> Route(int darak, int caretaker, int vow)
    {
        yield return new(0, Stage.Pool);
        for (int floor = 1; floor <= 7; floor++)
        {
            foreach (var stage in Fight(floor, darak, caretaker, vow)) yield return new(floor, stage);
            yield return new(floor, Stage.Cleared);
        }
        yield return new(8, Stage.Reward);
        yield return new(0, Stage.Return);
    }

    private static IEnumerable<Stage> Fight(int floor, int darak, int caretaker, int vow)
    {
        switch (floor)
        {
            case 1:
                yield return Stage.Approach;
                yield return Stage.StoryLeap;
                yield return Stage.Pursuit;
                break;
            case 2:
                yield return Stage.TwinsHigh;
                yield return Stage.TwinsMiddle;
                yield return Stage.TwinsLow;
                break;
            case 3:
                yield return Stage.Human;
                yield return Stage.Split;
                yield return Stage.Airborne;
                yield return Stage.Landed;
                yield return Stage.Half;
                if (darak == 0) yield return Stage.BodyOnly;
                if (darak == 1) yield return Stage.HeadOnly;
                break;
            case 4:
                yield return Stage.Huntress;
                yield return Stage.HuntressSecond;
                break;
            case 5:
                yield return Stage.Both;
                if (caretaker == 0) yield return Stage.CaretakerOnly;
                if (caretaker == 1) yield return Stage.TuskOnly;
                break;
            case 6:
                yield return Stage.Mounted;
                yield return Stage.Dismount;
                yield return Stage.OnFoot;
                break;
            case 7:
                yield return Stage.ShieldHeld;
                if (vow == 0) break; // burst before detachment
                yield return Stage.Detaching;
                yield return Stage.Detached;
                if (vow == 1) yield return Stage.ShieldDead;
                if (vow == 2)
                {
                    yield return Stage.Reattached;
                    yield return Stage.Detaching;
                    yield return Stage.Detached;
                }
                break; // body kill also ends the detached shield
        }
    }

    internal static PolicyDecision Policy(bool offline, int count) =>
        EchoTrialPolicy.EvaluateGameplayOverrides(SessionSafetySnapshot.FromFrame(offline, count,
            offline ? 0 : count, false, false), EchoTrialConfig.CreateDefault());

    // State to send across the test connection. No object references or local clocks.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct Snapshot
    {
        internal int Sequence, Floor, Started, Clears, Exits, Rebinds, Visits;
        internal long Selected;
        internal uint Music;
        internal int Bars;
        internal RushGroundState Ground;
        internal int Anchor;
        internal UnboundPolicy.State Body, Head;
    }

    internal static Snapshot Advance(Snapshot saved, Step step, PolicyDecision policy, int players, int first)
    {
        var s = saved;
        s.Sequence++;
        if (step.At == Stage.Pool)
        {
            Assert.Equal(0, s.Floor);
            Assert.True(ValidPoolProbe(0, Entrance, EntranceChunk, ReturnPoint));
            if (policy.IsCoop)
                Assert.Equal(TrialCheck.Proceed, CoopTrialPolicy.CheckEntry(players, players,
                    TrialPhase.Open, Playlist, CoopTrialPolicy.Expected(policy.Config, Key)));
            Assert.True(CoopTrialPolicy.Matches(policy.Config, Key, Playlist));
            s = new Snapshot { Sequence = s.Sequence, Exits = s.Exits };
            if (!CoopTrialPolicy.UseFirstRoomGroup(policy, Playlist, players))
            {
                // Solo dive follows the native start path.
                Assert.Equal(1, players);
                s.Started = 1;
                return s;
            }
            // First-room dives may be processed in one tick or arrive after the lock.
            int arrived = 0;
            for (int i = 0; i < players; i++)
            {
                int self = (first + i) % players;
                var open = new OpenEntryRoster();
                for (int n = 0; n < players; n++)
                    open.Include(n == self, (arrived & 1 << n) != 0, 0, i > 1);
                var action = open.Plan(false, 0, i == 0 ? TrialPhase.Open : TrialPhase.Locked);
                Assert.Equal(i == 0 ? OpenEntryAction.Start : OpenEntryAction.Join, action);
                if (action == OpenEntryAction.Start) s.Started++;
                arrived |= 1 << self;
            }
            return s;
        }
        if (step.At == Stage.Return)
        {
            Assert.Equal(8, s.Floor);
            Assert.Equal(7, s.Clears);
            Assert.False(Active(policy.Config, TrialPhase.Finished, Key, Playlist));
            Assert.False(CoopReentryPolicy.Enabled(policy, TrialPhase.Finished, Key, Playlist));
            Assert.False(BossRushDropPolicy.ShouldZeroEnemyDrop(policy.Config, TrialPhase.Finished, Key, Playlist, 0));
            return new Snapshot { Sequence = s.Sequence, Exits = s.Exits + 1 };
        }
        int floor = step.Floor;
        var room = Room(floor);
        Assert.Equal(1, s.Started);
        Assert.Equal(s.Clears + 1, floor);
        Assert.True(ValidDestination(floor, room.Floor, room.Chunk, Spawn(floor)));
        Assert.True(ValidGeneratedContent(floor, 1, Expected[floor]));
        Assert.True(Active(policy.Config, TrialPhase.Locked, Key, Playlist));
        Assert.False(TrialEnemyPolicy.Enabled(policy, TrialPhase.Locked, Key, Playlist));
        if (s.Floor != floor)
        {
            Assert.Equal(s.Floor + 1, floor);
            var arrived = new BossRushMember[players];
            Array.Fill(arrived, new BossRushMember(true, true, floor - 1));
            if (players > 1)
            {
                var partial = arrived.AsSpan(0, players - 1);
                Assert.Equal(-1, CurrentFloor(partial, players));
                Assert.Equal(floor, CurrentFloor(partial, players - 1));
                arrived[first] = new BossRushMember(true, true, floor - 2);
                Assert.Equal(-1, CurrentFloor(arrived, players));
                arrived[first] = new BossRushMember(true, true, floor - 1);
            }
            Assert.Equal(floor, CurrentFloor(arrived, players));
            s.Floor = floor;
            s.Visits++;
            s.Body = s.Head = default;
            s.Ground = default;
            s.Anchor = 0;
            s.Music = 0;
            s.Bars = 0;
            if (step.At == Stage.Reward)
            {
                Assert.Equal(8, floor);
                Assert.Equal(4, room.Type);
                Assert.False(CanReenterFloor(Playlist, floor));
                Assert.Equal(0, BossNugget(floor));
                Assert.Equal(Expected[floor], room.Nugget);
                s.Selected = room.Nugget;
                return s;
            }

            // The previous content can still be integrated when the next teleport arrives.
            Assert.False(IsBucketReadyForRebind(floor, s.Selected, true, false));
            var choice = new RoomNugget(room.Bucket, room.Nugget);
            var other = new RoomNugget(123, 456);
            s.Selected = SelectBossNugget(floor, room.Chunk, first == 0
                ? new[] { choice, other } : new[] { other, choice });
            Assert.Equal(Expected[floor], s.Selected);
            Assert.Equal(floor, FindBossFloor(BossInstance(floor)));
            Assert.False(IsBucketReadyForRebind(floor, s.Selected, true, true));
            Assert.True(IsBucketReadyForRebind(floor, s.Selected, true, false));
            // One stale binding following a simulated asynchronous chunk reload.
            int bound = 2 * floor, integrated = bound + 1;
            for (int retry = 0; retry < 3; retry++)
                if (ShouldRebind(room.Chunk, bound, integrated, true))
                {
                    s.Rebinds++;
                    bound = integrated;
                }
            Assert.Equal(s.Visits, s.Rebinds);
        }
        Assert.Equal(Expected[floor], s.Selected);
        Assert.Equal(floor <= 5, BossRushMusicPolicy.TryResolveStoryBossMusic(
            policy.Config, TrialPhase.Locked, Key, Playlist, true, Strategies[floor], out var track));
        if (floor <= 5) Assert.Equal(floor, track.Floor);
        s.Music = track.StateId;
        Assert.True(BossRushDropPolicy.ShouldZeroEnemyDrop(policy.Config, TrialPhase.Locked, Key, Playlist, 0));
        Assert.False(BossRushDropPolicy.ShouldZeroEnemyDrop(policy.Config, TrialPhase.Locked, Key, Playlist, 1));
        Assert.Equal(floor - 1, EchoTrialPolicy.FloorLabelIndex(floor, 0));
        Assert.False(EchoTrialPolicy.MissingFloorLabel(floor - 1, 7));

        if (policy.IsCoop && players > 1)
            Rescue(ref s, players, first, step.At == Stage.Cleared);
        Boss(ref s, step, policy, players, first);
        if (step.At == Stage.Cleared)
        {
            Assert.False(CoopTrialPolicy.SkipPredictedRushTransfer(policy, true, Playlist));
            s.Clears++;
            s.Bars = 0;
        }
        return s;
    }

    private static void Rescue(ref Snapshot s, int players, int first, bool clearing)
    {
        ulong run = (ulong)s.Exits + 1;
        var ground = RushGroundState.Create(run);
        Span<ReentryMember> party = stackalloc ReentryMember[players];
        for (int i = 0; i < players; ++i)
        {
            int id = (i + first) % players + 1;
            bool alive = !clearing || id != 1;
            party[i] = new ReentryMember(id, true, alive, false, s.Floor, s.Floor - 1, true);
            if (RushGroundState.TryRefreshSlot(ref s.Ground, run, id, (ulong)(10 + id),
                s.Floor, alive, false, -237043712 + id, 3655503, -99549184, true, out var point))
                ground.Record(point);
        }
        Assert.True(ground.TryGet(run, 1, 11, s.Floor, out _));
        s.Ground = ground;
        if (clearing)
        {
            Assert.Equal(ReentryDecision.Return, FindSurvivor(1, s.Floor, party, out var anchor));
            s.Anchor = anchor.Character;
            Assert.Equal(2, s.Anchor);
        }
    }

    private static void Boss(ref Snapshot s, Step step, PolicyDecision policy, int players, int first)
    {
        var at = step.At;
        bool alive = at != Stage.Cleared;
        switch (step.Floor)
        {
            case 1:
                var actor = new LeapPoint(-237043712, 3655503, -99549184);
                bool story = at == Stage.StoryLeap;
                Assert.Equal(story, BossRushLeapPolicy.ShouldRedirect(BossRushLeapPolicy.Action,
                    BossRushLeapPolicy.Coordinator, true, story ? BossRushLeapPolicy.StoryTarget : actor, actor));
                break;
            case 2:
                Assert.False(BossRushHudPolicy.IsInEncounterRoom(step.Floor));
                Assert.Equal(-151632346, BossInstance(step.Floor));
                break;
            case 3:
                if (at == Stage.Human)
                {
                    Assert.False(s.Head.OwnedBy(102));
                    break;
                }
                if (at == Stage.Split)
                {
                    Assert.True(SessionPolicy.CanTransform(!policy.IsCoop, true, false, players,
                        policy.IsCoop ? players : 0));
                    var pair = new EncounterPolicy.Transformation { Parent = 17 };
                    pair.Accept(pair.Select(EncounterPolicy.Body, 17, true), 17, 101);
                    pair.Accept(pair.Select(EncounterPolicy.Head, 17, false), 17, 102);
                    Assert.True(EncounterPolicy.CanBind(2, pair.BodyEntity, pair.HeadEntity, 0));
                    s.Body = UnboundPolicy.State.Create(pair.BodyEntity, pair.HeadEntity);
                    s.Head = UnboundPolicy.State.Create(pair.HeadEntity, pair.BodyEntity);
                    s.Body.Senses.Spawn(44802L * 1092);
                    s.Head.BeginThrow(44802L * 1092);
                }
                Assert.True(s.Body.OwnedBy(101) && s.Head.OwnedBy(102));
                bool airborne = at is Stage.Split or Stage.Airborne;
                Assert.Equal(!airborne, EncounterPolicy.FlightFinished(0, at == Stage.Split ? EncounterPolicy.Throw : 0,
                    at == Stage.Split, !s.Head.Airborne, (airborne ? 44833L : 45098L) * 1092,
                    s.Head.FlightStart(first == 0 ? 44802L * 1092 : -1), 1092));
                if (at == Stage.Landed)
                {
                    s.Head.MarkLanded();
                    s.Head.ReceiversRestored();
                    s.Head.AiWoken();
                }
                if (at == Stage.Airborne)
                {
                    for (int i = 0; i < players; ++i)
                    {
                        int hero = (first + i) % players + 1;
                        s.Body.SenseHit(44833L * 1092, BattlePolicy.BuiltIn.MemoryDuration, false, (ulong)hero,
                            new BlindPolicy.Point(hero * 65536, 0, 0), true, out _);
                    }
                    Assert.Equal(players, s.Body.NoiseSeq);
                }
                if (at == Stage.Half)
                    Assert.True(UnboundPolicy.IsHalfHealthOrBelow(50, 100, false));
                bool body = alive && at != Stage.HeadOnly;
                bool head = alive && at != Stage.BodyOnly;
                s.Body.StartEnrage(true, body, head);
                s.Head.StartEnrage(true, head, body);
                Assert.Equal(!alive, EncounterPolicy.CanFinish(true, body, head));
                Assert.False(EncounterPolicy.CanFinish(false, body, head));
                s.Bars = (body ? 1 : 0) + (head ? 1 : 0);
                if (alive && s.Bars == 1)
                    Assert.True(body ? s.Body.Enraged : s.Head.Enraged);
                break;
            case 4:
                Assert.Equal(BossRushDonorPolicy.DonorA.PrimaryInstanceId, BossInstance(4));
                Assert.False(BossRushDonorPolicy.DonorA.HasSecondary);
                Assert.Equal(0, SecondaryBossInstance(4));
                Assert.False(s.Head.OwnedBy(102) || s.Body.OwnedBy(101));
                break;
            case 5:
                var pairSpec = BossRushDonorPolicy.DonorB;
                Assert.Equal(5, FindBossFloor(pairSpec.SecondaryInstanceId));
                if (alive && at != Stage.TuskOnly)
                    CheckStat(pairSpec.PrimaryEntityDataGuid, pairSpec.PrimaryNpcGuid, BossInstance(5), 114688);
                if (alive && at != Stage.CaretakerOnly)
                    CheckStat(pairSpec.SecondaryEntityDataGuid, pairSpec.SecondaryNpcGuid, SecondaryBossInstance(5), 81920);
                break;
            case 6:
                Assert.Equal(CoopTrialPolicy.EchoKnightBattle, Strategies[step.Floor]);
                Assert.Equal(0u, s.Music);
                Assert.False(TrialEnemyPolicy.InFirstTrial(policy, TrialPhase.Locked, Key, Playlist));
                break;
            case 7:
                bool detached = at is Stage.Detached or Stage.ShieldDead;
                var slots = BossRushHudPolicy.ResolveBarSlots(alive, detached, at == Stage.Detached);
                s.Bars = BossRushHudPolicy.BarCount(slots);
                Assert.Equal(at == Stage.Detached ? 2 : alive ? 1 : 0, s.Bars);
                Assert.Equal(alive, BossRushHudPolicy.ShouldBlendInHud(s.Bars > 0, false));
                Assert.Equal(80, BrokenVowPolicy.BodyPercentOfKnight);
                break;
        }
    }

    private static void CheckStat(long entity, long npc, int instance, long expected)
    {
        var role = BrokenVowPolicy.ResolveCombatantRole(true, entity, npc, instance);
        Assert.True(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(true, role, out var extra));
        Assert.Equal(expected, extra);
        Assert.False(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(false, role, out _));
    }

    internal static byte[] Encode<T>(T value) where T : unmanaged =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref value, 1)).ToArray();
}
