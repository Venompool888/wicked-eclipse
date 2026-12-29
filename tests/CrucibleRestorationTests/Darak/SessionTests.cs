using System;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.EncounterPolicy;
using static DarakDualBoss.SessionPolicy;
using static DarakDualBoss.TempoPolicy;

namespace DarakDualBossTests;

public class SessionTests
{
    [Theory]
    [InlineData("Darak Dual Boss", "Renamed", true)]
    [InlineData(null, "DarakDualBoss", true)]
    [InlineData("Darak Dual Boss", "DarakDualBoss", true)]
    [InlineData("Crucible Restoration", "CrucibleRestoration", false)]
    [InlineData("Darak Rematch Realm", "DarakRematchRealm", false)]
    public void OnlyTheStandalonePluginOwnsTheLegacyHooks(string name, string assembly, bool standalone) =>
        Assert.Equal(standalone, IsStandalonePlugin(name, assembly));

    [Theory]
    [InlineData(null, true, false, 1, 1, false)]
    [InlineData(true, false, false, 1, 1, true)]
    [InlineData(true, false, false, 1, 0, true)]
    [InlineData(false, false, false, 1, 1, false)]
    [InlineData(false, true, false, 0, 0, false)]
    [InlineData(false, true, false, 0, 1, false)]
    [InlineData(false, true, false, 1, 1, true)]
    [InlineData(false, true, false, 1, 2, true)]
    [InlineData(false, true, false, 2, 1, true)]
    [InlineData(false, true, false, 2, 2, true)]
    [InlineData(false, true, false, 3, 3, true)]
    [InlineData(false, true, false, 4, 4, true)]
    [InlineData(false, true, true, 2, 2, false)]
    [InlineData(false, false, false, 2, 2, false)]
    [InlineData(true, true, false, 2, 2, false)]
    public void MemberTransitionsDoNotLoseTheOnlySpawnWindow(bool? offline, bool multiplayer, bool excluded, int active,
        int connected, bool expected) =>
        Assert.Equal(expected, CanTransform(offline, multiplayer, excluded, active, connected));

    [Fact]
    public void ContentIsPreparedBeforeCharactersJoin()
    {
        Assert.True(Prepare(false, true, false));
        Assert.True(Prepare(null, true, false));
        Assert.True(Prepare(true, false, false));
        Assert.False(Prepare(false, false, false));
        Assert.False(Prepare(false, true, true));
    }

    [Theory]
    [InlineData(HeadNpc, Head)]
    [InlineData(PlagueHeadNpc, Head)]
    [InlineData(HeadEntity, OriginalHeadEntity)]
    [InlineData(NormalEntity, OriginalNormalEntity)]
    [InlineData(PlagueEntity, OriginalPlagueEntity)]
    [InlineData(NormalNpc, Body)]
    [InlineData(PlagueNpc, PlaguedBody)]
    [InlineData(Body, Body)]
    [InlineData(Prefix + 3, Prefix + 3)]
    [InlineData(123456789, 123456789)]
    public void ViewUsesOnlyTheMatchingNativeWrapper(long asset, long expected) =>
        Assert.Equal(expected, Prefab(asset));

    [Theory]
    [InlineData(Body, NormalNpc)]
    [InlineData(PlaguedBody, PlagueNpc)]
    public void BothSpawnsMustCompleteInOneScope(long body, long selected)
    {
        var scope = new Transformation { Parent = 8 };
        Assert.Equal(Head, scope.Select(Head, 8, false));
        Assert.Equal(body, scope.Select(body, 7, true));
        Assert.Equal(body, scope.Select(body, 8, false));
        Assert.Equal(selected, scope.Select(body, 8, true));
        scope.Accept(selected, 8, 0);
        Assert.Equal(Head, scope.Select(Head, 8, false));
        scope.Accept(selected, 8, 101);
        Assert.Equal(Head, scope.Select(Head, 7, false));
        long expected = body == PlaguedBody ? PlagueHeadNpc : HeadNpc;
        Assert.Equal(expected, scope.Select(Head, 8, false));
        scope.Accept(body == PlaguedBody ? HeadNpc : PlagueHeadNpc, 8, 102);
        Assert.Equal(0UL, scope.HeadEntity);
        scope.Accept(expected, 8, 101);
        Assert.False(CanBind(2, 101, scope.HeadEntity, 0));
        scope.Accept(expected, 8, 102);
        Assert.Equal(Head, scope.Select(Head, 8, false));
        Assert.True(CanBind(2, scope.BodyEntity, scope.HeadEntity, 0));
        Assert.Equal(Head, new Transformation { Parent = 8 }.Select(Head, 8, false));
    }

    [Theory]
    [InlineData(PlaguedBody, Body)]
    [InlineData(Body, PlaguedBody)]
    [InlineData(PlaguedBody, PlaguedBody)]
    [InlineData(Body, Body)]
    public void FailedPrimarySpawnDoesNotChooseTheVariantOfTheNextAttempt(long failed, long accepted)
    {
        var scope = new Transformation { Parent = 17 };
        var attempt = scope.Select(failed, 17, true);
        Assert.Equal(failed == PlaguedBody, scope.Plague);
        scope.Accept(attempt, 17, 0);
        Assert.False(scope.Plague);
        Assert.Equal(0UL, scope.BodyEntity);
        Assert.Equal(Head, scope.Select(Head, 17, false));
        var second = scope.Select(accepted, 17, true);
        bool expected = accepted == PlaguedBody;
        Assert.Equal(expected, scope.Plague);
        scope.Accept(second, 17, 11);
        scope.Select(failed, 19, true);
        scope.Accept(attempt, 19, 77);
        scope.Accept(attempt, 17, 0);
        long selectedHead = scope.Select(Head, 17, false);
        Assert.Equal(expected ? PlagueHeadNpc : HeadNpc, selectedHead);
        scope.Accept(selectedHead, 17, 12);
        Assert.Equal(expected, scope.Plague);
        Assert.Equal(11UL, scope.BodyEntity);
        Assert.Equal(12UL, scope.HeadEntity);
        var rules = BattlePolicy.BuiltIn;
        Assert.Equal(expected ? 475L : 340L, rules.Scale(SurvivorPolicy.Stat.Health, 100, true, scope.Plague, false));
        Assert.Equal(expected ? 180L : 160L, rules.Scale(SurvivorPolicy.Stat.Damage, 100, true, scope.Plague, false));
    }

    [Theory]
    [InlineData(PlaguedBody, Body)]
    [InlineData(Body, PlaguedBody)]
    public void RetryBeforeSpawnResultUsesItsOwnVariantForStatQueries(long interrupted, long retry)
    {
        var scope = new Transformation { Parent = 17 };
        scope.Select(interrupted, 17, true);
        Assert.Equal(interrupted == PlaguedBody, scope.Plague);
        // The first attempt ended before the result callback. Stats can
        // already be requested inside the next call, before its own result.
        bool plague = retry == PlaguedBody;
        long selected = scope.Select(retry, 17, true);
        Assert.Equal(plague ? PlagueNpc : NormalNpc, selected);
        Assert.Equal(plague, scope.Plague);
        Assert.Equal(0ul, scope.BodyEntity);
        Assert.Equal(plague ? 475L : 340L,
            BattlePolicy.BuiltIn.Scale(SurvivorPolicy.Stat.Health, 100, true, scope.Plague, false));
        scope.Accept(selected, 17, 11);
        Assert.Equal(plague, scope.Plague);
        Assert.Equal(11ul, scope.BodyEntity);
    }

    private readonly record struct Snapshot(Fighter Body, Fighter Head, bool Bound, bool BodyAlive, bool HeadAlive);

    private static Snapshot Tick(Snapshot state, int frame, int active, int connected)
    {
        if (frame == 5 && CanTransform(false, true, false, active, connected))
        {
            var scope = new Transformation { Parent = 17 };
            scope.Accept(scope.Select(Body, 17, true), 17, 1001);
            scope.Accept(scope.Select(Head, 17, false), 17, 1002);
            state = state with { Bound = CanBind(2, scope.BodyEntity, scope.HeadEntity, 0) };
        }
        if (!state.Bound) return state;
        if (frame == 800) state = state with { BodyAlive = false };
        if (frame == 900) state = state with { HeadAlive = false };
        long main = frame is >= 310 and < 580 ? MovesPolicy.Throws[1] : 0;
        long second = frame is >= 710 and < 790 ? MovesPolicy.Swipe : 0;
        var a = state.Body with { Action = main, LastAttack = frame >= 310 ? 310 : 0, HasTarget = true };
        var b = state.Head with { Action = second, LastAttack = frame >= 710 ? 710 : 0, HasTarget = true };
        if (frame == 580) a = a with { LastEnd = 580L * 1092 };
        if (frame == 790) b = b with { LastEnd = 790L * 1092 };
        if (!CanWake(0, frame < 300 ? Throw : 0, frame == 5)) return state;
        var gates = Decide(frame, 1092L * frame, 1092, 5 * 1092, a, b, state.BodyAlive && state.HeadAlive);
        return state with { Body = a with { Allowed = gates.Body }, Head = b with { Allowed = gates.Head } };
    }

    [Fact]
    public void PredictionRewindAndJoinUseOnlyCurrentFrameState()
    {
        var canonical = new Snapshot(default, default, false, true, true);
        var peer = canonical;
        var random = new Random(2401);
        for (int i = 1; i <= 920; i++)
        {
            int active = i is >= 250 and <= 600 ? 1 : 2;
            int connected = i is >= 600 and < 620 ? 3 : active;
            // Discard a varying number of wrong speculative future states,
            // including one with no players during the initial transformation.
            var speculative = peer;
            for (int j = 0, count = random.Next(1, 30); j < count; j++)
                speculative = Tick(speculative, i + j, 0, 0);
            canonical = Tick(canonical, i, active, connected);
            peer = Tick(peer, i, active, connected);
            Assert.Equal(canonical, peer);
            Assert.Equal(i >= 5, canonical.Bound);
            if (i is 300 or 600 or 800)
            {
                // A peer joining from a snapshot has no remembered turn.
                peer = new Snapshot(canonical.Body, canonical.Head, canonical.Bound, canonical.BodyAlive, canonical.HeadAlive);
            }
            Assert.Equal(i >= 900, CanFinish(true, peer.BodyAlive, peer.HeadAlive));
        }
    }

    [Theory]
    [InlineData("mainMenu", true)]
    [InlineData("Main_Menu", true)]
    [InlineData("Assets/Scenes/TitleScreen.unity", true)]
    [InlineData("title", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("Gameplay_Sewers", false)]
    public void MainMenuSceneMatchesExpectedNames(string sceneName, bool expected) =>
        Assert.Equal(expected, IsMainMenuScene(sceneName));
}
