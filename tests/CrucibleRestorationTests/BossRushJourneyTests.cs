using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleRestoration;
using Xunit;
using static CrucibleRestoration.BossRushPolicy;
using static CrucibleRestoration.BossRushRoomPolicy;
using static CrucibleRestoration.CoopReentryPolicy;
using static CrucibleRestoration.CoopTrialPolicy;
using static CrucibleRestorationTests.RushJourney;

namespace CrucibleRestorationTests;

public class BossRushJourneyTests
{
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    public void AllPairedKillOrdersAndShieldPathsReturnToThePoolAndRestart(bool offline, int players)
    {
        var policy = Policy(offline, players);
        Assert.Equal(!offline, policy.IsCoop);
        Snapshot saved = default;
        int runs = 0;
        for (int darak = 0; darak < 3; darak++)
        for (int caretaker = 0; caretaker < 3; caretaker++)
        for (int vow = 0; vow < 4; vow++)
        {
            int first = runs % players;
            Sacrifice(policy, players, first);
            foreach (var step in Route(darak, caretaker, vow))
            {
                if (step.At == Stage.Pool && runs > 0)
                    Assert.Equal(RoomRecordAction.Reacquire, RoomBufferState.Decide(false, default, default));
                var next = Advance(saved, step, policy, players, first);
                if (step.At == Stage.Reward)
                {
                    Assert.Equal(7, next.Rebinds);
                    Assert.Equal(8, next.Visits);
                    Assert.Equal(0, next.Bars);
                    Assert.Equal(0u, next.Music);
                    Assert.False(CanReenterFloor(Playlist, next.Floor));
                    Assert.True(EchoTrialPolicy.MissingFloorLabel(7, 7));
                }
                if (step.At == Stage.Cleared)
                    Assert.Equal(step.Floor, next.Clears);
                saved = next;
            }
            Assert.Equal(++runs, saved.Exits);
            Assert.Equal(0, saved.Floor);
            Assert.Equal(0, saved.Selected);
            Assert.False(Active(policy.Config, TrialPhase.Open, QuestGateEvaluator.Step011Unlock1stTrial, FirstPlaylist));
            Assert.Equal(FirstPlaylist, Expected(policy.Config, QuestGateEvaluator.Step011Unlock1stTrial));
        }
        Assert.Equal(36, runs);
    }

    private static void Sacrifice(PolicyDecision policy, int players, int first)
    {
        var slots = new StatueSlotState[players];
        slots[first] = new StatueSlotState(true, false, 0);
        Assert.Equal(StatueMutexDecision.Allow, DirectSacrificePolicy.EvaluateStatueMutex(slots, out _));
        if (players > 1)
        {
            slots[(first + 1) % players] = new StatueSlotState(false, true, 77);
            Assert.Equal(StatueMutexDecision.BlockedByOtherPlayer, DirectSacrificePolicy.EvaluateStatueMutex(slots, out _));
        }
        for (int mask = 0; mask < 8; ++mask)
        {
            bool content = BossRushDonorPolicy.AreBossRushContentAssetsReady((mask & 1) != 0,
                (mask & 2) != 0, (mask & 4) != 0);
            var expected = mask == 7 ? DirectSacrificeDecision.DirectOffer : DirectSacrificeDecision.Block;
            Assert.Equal(expected, DirectSacrificePolicy.EvaluateAltarInteract(policy.Config, Key,
                true, false, 0, false, content));
            Assert.Equal(expected, DirectSacrificePolicy.EvaluateRunOffering(policy.Config, Key,
                false, CheckOffering(players, players, TrialPhase.Open, 0, Playlist, false, Playlist), content));
        }
        Assert.Equal(TrialCheck.AlreadyOffered, CheckOffering(players, players, TrialPhase.Open, Key,
            Playlist, false, Playlist));
        Assert.Equal(TrialCheck.Transition, CheckEntry(players, players, TrialPhase.Generating, Playlist, Playlist));
        Assert.Equal(TrialCheck.PlayersChanging, CheckEntry(players, players - 1, TrialPhase.Open, Playlist, Playlist));
    }

    private static IEnumerable<Step> Stages() =>
        (from a in Enumerable.Range(0, 3)
         from b in Enumerable.Range(0, 3)
         from c in Enumerable.Range(0, 4)
         from step in Route(a, b, c) where step.Floor is >= 1 and <= 7 select step).Distinct();

    [Fact]
    public void AFullWipeAtAnyStageCanStartTheNextRunWithoutInheritingThePreviousFight()
    {
        var policy = Policy(false, 3);
        var seen = new HashSet<Step>();
        foreach (var (darak, caretaker, vow) in new[] { (0, 1, 2), (1, 0, 1) })
        {
            Snapshot confirmed = default;
            foreach (var step in Route(darak, caretaker, vow))
            {
                confirmed = Advance(confirmed, step, policy, 3, 0);
                if (step.Floor is < 1 or > 7) continue;
                seen.Add(step);
                var dead = new BossRushMember(true, false, confirmed.Floor - 1);
                Assert.Equal(-1, CurrentFloor(new[] { dead, dead, dead }));
                Assert.False(CoopReentryPolicy.Enabled(policy, TrialPhase.Resetting, Key, Playlist));
                Assert.False(Active(policy.Config, TrialPhase.Resetting, Key, Playlist));
                Assert.Equal(TrialCheck.Transition, CheckEntry(3, 3, TrialPhase.Resetting, Playlist, Playlist));
                Assert.Equal(OpenEntryAction.Wait, new OpenEntryRoster().Plan(false, 0, TrialPhase.Resetting));

                // The engine clears per-character progress after a wipe. Retain the other
                // fields deliberately, including any previous Darak controller blocks.
                var retry = confirmed;
                retry.Floor = 0;
                retry = Advance(retry, new Step(0, Stage.Pool), policy, 3, 1);
                retry = Advance(retry, new Step(1, Stage.Approach), policy, 3, 1);
                Assert.Equal(1, retry.Started);
                Assert.Equal(1, retry.Visits);
                Assert.Equal(0, retry.Clears);
                Assert.Equal(0, retry.Exits);
                Assert.Equal(0UL, retry.Body.Partner);
                Assert.Equal(0UL, retry.Head.Partner);
                Assert.Equal(BossNugget(1), retry.Selected);
            }
        }
        Assert.True(seen.SetEquals(Stages()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EachCheckpointDeathAndReviveUsesOnlyTheCurrentLivingParty(int players)
    {
        var policy = Policy(false, players);
        foreach (var stage in Stages())
        {
            int floor = stage.Floor;
            var room = Room(floor);
            Assert.True(AllowBossRescue(policy, TrialPhase.Locked, Key, Playlist));
            Assert.True(CoopReentryPolicy.Enabled(policy, TrialPhase.Locked, Key, Playlist));
            // Each bit marks a surviving player, including a full wipe and a single survivor.
            for (int live = 0; live < 1 << players; live++)
            {
                var party = new ReentryMember[players];
                var members = new BossRushMember[players];
                for (int p = 0; p < players; ++p)
                {
                    bool alive = (live & (1 << p)) != 0;
                    party[p] = new ReentryMember(p + 1, true, alive, false, floor, floor - 1, true);
                    members[p] = new BossRushMember(true, alive, floor - 1);
                }
                Assert.Equal(live == 0 ? -1 : floor, CurrentFloor(members));
                for (int p = 0; p < players; ++p)
                {
                    if (party[p].Alive) continue;
                    Assert.False(CanPayRescueCost(false, true, 0));
                    var decision = FindSurvivor(p + 1, floor, party, out var anchor);
                    if (live == 0)
                    {
                        Assert.Equal(ReentryDecision.NoSurvivor, decision);
                        Assert.Equal(PoolAction.Stay, PlanInteraction(decision, true));
                        Assert.Equal(OpenEntryAction.Start, new OpenEntryRoster().Plan(false, 0, TrialPhase.Open));
                        continue;
                    }
                    Assert.True(CanPayRescueCost(true, false, 65537));
                    Assert.False(CanPayRescueCost(true, false, 65536));
                    Assert.Equal(ReentryDecision.Return, decision);
                    Assert.Equal(floor, anchor.Floor);
                    Assert.True(IsRescueRoom(floor, anchor.Completed, room.Floor, room.Chunk, Spawn(floor), floor));
                    Assert.False(IsRescueRoom(floor, anchor.Completed, room.Floor, room.Chunk, Spawn(floor), floor + 1));
                    Assert.True(HasRequiredShop(Playlist, true, false));
                    Assert.Equal(PoolAction.Stay, PlanInteraction(decision, false));
                    Assert.Equal(PoolAction.Teleport, PlanInteraction(decision, true));
                    Assert.False(CanBeginFloorChange(true, true));
                    Assert.Equal(ReentryDecision.Return, CheckBossRushLanding(false, true, floor, room.Nugget, true, false));
                    var moving = (ReentryMember[])party.Clone();
                    moving[anchor.Character - 1] = anchor with { InTransit = true };
                    Assert.Equal(ReentryDecision.Transition, FindSurvivor(p + 1, floor, moving, out _));
                }
            }
        }
    }

    [Fact]
    public void GeneratedRouteRejectsMissingDuplicateAndSwappedContentIncludingReward()
    {
        for (int destination = 0; destination <= 9; destination++)
        for (int supplied = 0; supplied <= 9; supplied++)
        for (int count = 0; count <= 2; count++)
            Assert.Equal(destination is >= 1 and <= 8 && supplied == destination && count == 1,
                ValidGeneratedContent(destination, count, Room(supplied).Nugget));
    }

    [Fact]
    public void ReusedArenaNeverAdmitsTheWrongFightOrBusyBucketForRespawnOrRebind()
    {
        for (int target = 1; target <= 7; target++)
        for (int loaded = 0; loaded <= 8; loaded++)
        for (int flags = 0; flags < 16; flags++)
        {
            bool moving = (flags & 1) != 0, integrated = (flags & 2) != 0;
            bool stable = (flags & 4) != 0, busy = (flags & 8) != 0;
            var decision = CheckBossRushLanding(moving, integrated, target, Room(loaded).Nugget, stable, busy);
            bool ready = loaded == target && stable && !busy;
            Assert.Equal(ready && !moving && integrated ? ReentryDecision.Return : ReentryDecision.Transition, decision);
            Assert.Equal(ready, IsBucketReadyForRebind(target, Room(loaded).Nugget, stable, busy));
            Assert.Equal(loaded == target ? Room(target).Nugget : 0,
                SelectBossNugget(target, BossChunk, new[] { new RoomNugget(BossBucket, Room(loaded).Nugget) }));
        }
    }
}
