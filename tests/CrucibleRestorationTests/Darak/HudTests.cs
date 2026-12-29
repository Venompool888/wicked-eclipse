using System;
using DarakDualBoss;
using HarmonyLib;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;
using Xunit;

namespace DarakDualBossTests;

public sealed class HudTests : IDisposable
{
    private readonly Harmony _hooks = new();
    private readonly Frame _frame = new();
    private readonly BossStatsView _view = new();

    public HudTests()
    {
        DualHud.Install(_hooks);
        HeadView.Install(_hooks);
        _view.Releasing = () => _hooks.Run("ReleaseViewStrategy", true, _view);
    }
    public void Dispose()
    {
        Core.SettingsData.Enabled = true;
        DarakMod.BlindBody = DarakMod.HeadAudio = DarakMod.SurvivorEnrage = false;
        DualHud.Reset();
        HeadView.Reset();
    }

    // OpenBeta picks or replaces the strategy in UpdateHudCore, then publishes
    // the active pooled groups before returning from UpdateHud.
    private BossBarsState Tick(ABossHealthBarStrategy selected = null)
    {
        if (selected != null) _view.m_currentViewStrategy = selected;
        _hooks.Run("UpdateHudCore", false, _view, _frame);
        var bars = new BossBarsState { Alpha = _view.Alpha };
        foreach (var group in _view.ViewElementGroups)
            if (group.gameObject.activeSelf) bars.SetBar(bars.Count++, true, group.HealthbarFill.fillAmount,
                group.StaggerBarFill.fillAmount, group.StaggerBarRoot.activeSelf, LocStr.Literal(group.BossName.text));
        _hooks.Run("PublishBars", false, _view, bars);
        return bars;
    }

    [Fact]
    public void CoordinatorOnlyBattleShowsBothBarsOnFirstTickAndRestoresOriginalStrategy()
    {
        var original = new SingleBossHealthBarStrategy { AiCoordinatorRef = new(77) };
        var bars = Tick(original);
        Assert.Equal(2, bars.Count);
        Assert.Equal("达拉克", bars.m_bars[0].Name);
        Assert.Equal("颠覆者达拉克（残躯）", _view.ViewElementGroups[1].BossName.text);
        Assert.Equal("颠覆者达拉克（残躯）", bars.m_bars[1].Name);
        Assert.Equal(0.3f, bars.m_bars[1].Stagger);
        _frame.HeadAlive = false;
        Assert.Equal(1, Tick().Count);
        Assert.Same(original, _view.m_currentViewStrategy);
    }

    [Fact]
    public void ReleasedStrategyCannotReturnInAnotherRoom()
    {
        Assert.Equal(2, Tick(new SingleBossHealthBarStrategy { AiCoordinatorRef = new(77) }).Count);
        _view.ReleaseViewStrategy();
        _view.SetElementsCount(1);
        var other = new SingleBossHealthBarStrategy { AiCoordinatorRef = new(91) };
        var bars = Tick(other);
        Assert.Same(other, _view.m_currentViewStrategy);
        Assert.Equal(1, bars.Count);
        Assert.Equal("达拉克", bars.m_bars[0].Name);
    }

    [Fact]
    public void ZoneBattleSupportsSequentialStrategyAndReactivatesPooledSecondGroup()
    {
        var original = new MultiBossOneAfterAnotherHealthBarStrategy { BossBattleZoneId = 8 };
        Assert.Equal(2, Tick(original).Count);
        _view.ViewElementGroups[1].gameObject.activeSelf = false;
        _view.ViewElementGroups[1].HealthbarFill.fillAmount = 0f;
        var repaired = Tick();
        Assert.Equal(2, repaired.Count);
        Assert.Equal(0.25f, repaired.m_bars[1].Health);
        _frame.BodyAlive = false;
        var bars = Tick();
        Assert.Equal(1, bars.Count);
        Assert.Equal("颠覆者达拉克（残躯）", bars.m_bars[0].Name);
        Assert.Equal(0.25f, bars.m_bars[0].Health);
    }

    [Fact]
    public void NativeMultiTracksOnlyLiveMembersInBodyHeadOrder()
    {
        var multi = new MultipleHealthBarsForMultipleBossesStrategy { StatsView = _view, AiCoordinatorRef = new(77) };
        var list = new Il2CppSystem.Collections.Generic.List<EntityRef> { new(10), new(12), new(11) };
        _hooks.Run("UpdateTrackedEntities", true, multi, list, _frame);
        Assert.Equal(new[] { new EntityRef(11), new EntityRef(12) }, list);
        _frame.BodyAlive = false;
        _hooks.Run("UpdateTrackedEntities", true, multi, list, _frame);
        Assert.Equal(new EntityRef(12), Assert.Single(list));
        multi.AiCoordinatorRef = new(91);
        list[0] = new(45);
        _hooks.Run("UpdateTrackedEntities", true, multi, list, _frame);
        Assert.Equal(new EntityRef(45), Assert.Single(list));
    }

    [Fact]
    public void ActiveSlotsRefreshBothRatiosEvenWhenTheNativeTrackerHasStaleData()
    {
        _view.SetElementsCount(2);
        Tick(new MultipleHealthBarsForMultipleBossesStrategy { StatsView = _view, AiCoordinatorRef = new(77) });
        _frame.HeadHealth = 0.12f;
        _frame.BodyHealth = 0.49f;
        _frame.HeadStagger = 0.89f;
        var bars = Tick();
        Assert.Equal(0.49f, bars.m_bars[0].Health);
        Assert.Equal(0.12f, bars.m_bars[1].Health);
        Assert.Equal(0.7f, bars.m_bars[0].Stagger);
        Assert.Equal(0.89f, bars.m_bars[1].Stagger);
        Assert.Equal(0.12f, _view.ViewElementGroups[1].HealthbarFill.fillAmount);
        Core.SettingsData.Enabled = false;
        Assert.False(Tick().m_bars[1].StaggerShown);
        Assert.False(_view.ViewElementGroups[0].StaggerBarRoot.activeSelf);
    }

    [Theory]
    [InlineData(0, 0f)]
    [InlineData(1, 1f)]
    [InlineData(2, 0f)]
    [InlineData(2, 1f)]
    public void PublicationRepairsMissingHiddenOrFadedBars(int count, float alpha)
    {
        _view.m_currentViewStrategy = new SingleBossHealthBarStrategy { AiCoordinatorRef = new(77) };
        _hooks.Run("UpdateHudCore", false, _view, _frame);
        var bars = new BossBarsState { Count = count, Alpha = alpha };
        _hooks.Run("PublishBars", false, _view, bars);
        Assert.Equal(2, bars.Count);
        Assert.True(bars.Alpha > 0f);
        Assert.True(bars.m_bars[0].Shown);
        Assert.True(bars.m_bars[1].Shown);
        Assert.Equal(_frame.BodyHealth, bars.m_bars[0].Health);
        Assert.Equal(_frame.HeadHealth, bars.m_bars[1].Health);
        Assert.NotEqual(bars.m_bars[0].Name, bars.m_bars[1].Name);
    }

    [Fact]
    public void LastAliveAndRetryMoveTheHeadWithoutLeakingItsLabel()
    {
        _frame.BodyAlive = false;
        var native = new MultipleHealthBarsForMultipleBossesStrategy { StatsView = _view, AiCoordinatorRef = new(77) };
        var survivor = Tick(native);
        Assert.Equal(_frame.HeadHealth, survivor.m_bars[0].Health);
        Assert.Contains("残躯", survivor.m_bars[0].Name);
        _frame.BodyAlive = true;
        var both = Tick();
        Assert.Equal("达拉克", both.m_bars[0].Name);
        Assert.Contains("残躯", both.m_bars[1].Name);
        _frame.HeadAlive = false;
        var body = Tick();
        Assert.Equal(1, body.Count);
        Assert.Equal(_frame.BodyHealth, body.m_bars[0].Health);
        Assert.Equal("达拉克", _view.ViewElementGroups[1].BossName.text);
        _frame.BodyAlive = false;
        Assert.Equal(0, Tick().Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReleaseRestoresOnlyOurOwnPooledText(bool nativeRebound)
    {
        _frame.BodyAlive = false;
        Tick(new SingleBossHealthBarStrategy { AiCoordinatorRef = new(77) });
        var label = _view.ViewElementGroups[0].BossName;
        Assert.Contains("残躯", label.text);
        if (nativeRebound) label.text = "下一战";
        _view.ReleaseViewStrategy();
        Assert.Equal(nativeRebound ? "下一战" : "达拉克", label.text);
    }

    [Fact]
    public void CinematicOrDisabledHudNeverShowsTheDarakOverlay()
    {
        Tick(new SingleBossHealthBarStrategy { AiCoordinatorRef = new(77) });
        _view.IsPlayerWatchingCinematic = true;
        var hidden = Tick();
        Assert.Equal(0, hidden.Count);
        Assert.Equal(0f, hidden.Alpha);
        _view.IsPlayerWatchingCinematic = false;
        Assert.Equal(2, Tick().Count);
        _view.isActiveAndEnabled = false;
        Assert.Equal(0, Tick().Count);
        _view.isActiveAndEnabled = true;
        Assert.Equal(2, Tick().Count);
    }

    [Fact]
    public void PublicationCannotLeakIntoAnotherViewOrAnotherRoomWithTheSameStrategy()
    {
        var current = new SingleBossHealthBarStrategy { AiCoordinatorRef = new(77) };
        _view.m_currentViewStrategy = current;
        _hooks.Run("UpdateHudCore", false, _view, _frame);
        Assert.Same(current, _view.m_currentViewStrategy);
        var other = new BossStatsView { m_currentViewStrategy = current };
        var bars = new BossBarsState { Count = 1 };
        bars.SetBar(0, true, .2f, .4f, true, "下一战");
        _hooks.Run("PublishBars", false, other, bars);
        Assert.Equal(1, bars.Count);
        current.AiCoordinatorRef = new(91);
        _hooks.Run("PublishBars", false, _view, bars);
        Assert.Equal(1, bars.Count);
        Assert.Equal("下一战", bars.m_bars[0].Name);
        Assert.Equal(.2f, bars.m_bars[0].Health);
    }

    [Fact]
    public void NativeOnlyBattleAndMenuCleanupKeepOriginalNames()
    {
        var current = new SingleBossHealthBarStrategy { AiCoordinatorRef = new(77) };
        _frame.IsPrivateBattle = false;
        Assert.Equal(1, Tick(current).Count);
        _frame.IsPrivateBattle = true;
        _frame.BodyAlive = false;
        Assert.Contains("残躯", Tick().m_bars[0].Name);
        DualHud.Reset();
        Assert.Equal("达拉克", _view.ViewElementGroups[0].BossName.text);
    }

    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(8, 91, 0, false)]
    [InlineData(8, 77, 3, false)]
    [InlineData(8, 77, 0, true)]
    public void NeverHijacksOtherBattles(int zone, ulong coordinator, long bounty, bool duel)
    {
        var original = new SingleBossHealthBarStrategy
            { BossBattleZoneId = zone, AiCoordinatorRef = new(coordinator), BountyId = new(bounty) };
        _view.m_currentViewStrategy = original;
        _view.IsDuelOverride = duel;
        Assert.Equal(1, Tick().Count);
        Assert.Same(original, _view.m_currentViewStrategy);
    }

    [Theory]
    [InlineData("OnUnboundFromEntity")]
    [InlineData("OnReturnedToPool")]
    public void ThrownHeadStaysVisibleAcrossApexAndRestoresPooledMesh(string release)
    {
        var view = new CharacterView();
        var animator = view.CharacterAnimator.UnityAnimator;
        var mesh = view.gameObject.Skin;
        var bone = mesh.rootBone;
        var bounds = mesh.localBounds;
        _hooks.Run("OnBoundToEntity", false, view, _frame, new EntityRef(11));
        Assert.Equal(AnimatorCullingMode.CullCompletely, animator.cullingMode);
        Assert.Same(bone, mesh.rootBone);
        _hooks.Run("OnBoundToEntity", false, view, _frame, new EntityRef(12));
        Assert.Equal(AnimatorCullingMode.AlwaysAnimate, animator.cullingMode);
        Assert.Equal(true, _hooks.Run("get_IsVisible", false, view.CharacterAnimator, false));
        Assert.Equal(false, _hooks.Run("get_IsVisible", false, new CharacterView().CharacterAnimator, false));
        Assert.Same(animator.transform, mesh.rootBone);
        Assert.True(mesh.localBounds.center.y + mesh.localBounds.size.y / 2 >= 13.81f);
        Assert.True(mesh.localBounds.center.y - mesh.localBounds.size.y / 2 <= 0);
        _hooks.Run("OnBoundToEntity", false, view, _frame, new EntityRef(12));
        _hooks.Run(release, true, view);
        Assert.Equal(false, _hooks.Run("get_IsVisible", false, view.CharacterAnimator, false));
        Assert.Equal(AnimatorCullingMode.CullCompletely, animator.cullingMode);
        Assert.Same(bone, mesh.rootBone);
        Assert.Equal(bounds, mesh.localBounds);
        Assert.True(mesh.updateWhenOffscreen);
    }

    [Theory]
    [InlineData(false, true, true, true, 11)]
    [InlineData(true, false, true, true, 11)]
    [InlineData(true, true, false, true, 11)]
    [InlineData(true, true, true, false, 11)]
    [InlineData(true, true, true, true, 91)]
    public void BodyEmitterRequiresPrivateBodyAndAllThreeOptions(
        bool blind, bool audio, bool enrage, bool paired, ulong entity)
    {
        DarakMod.BlindBody = blind;
        DarakMod.HeadAudio = audio;
        DarakMod.SurvivorEnrage = enrage;
        _frame.IsPrivateBattle = paired;
        var view = new CharacterView { EntityRef = new(entity) };
        _hooks.Run("OnBoundToEntity", false, view, _frame, view.EntityRef);
        HeadView.PumpPending();
        Assert.Equal(0, view.SoundBindings);
        Assert.Equal(0, view.gameObject.MeshLookups);
    }

    [Fact]
    public void BlindBodyOnlyBindsSoundAndCannotInheritHeadVisualsFromPool()
    {
        DarakMod.BlindBody = DarakMod.HeadAudio = DarakMod.SurvivorEnrage = true;
        var view = new CharacterView();
        var animator = view.CharacterAnimator.UnityAnimator;
        var original = view.gameObject.Skin.rootBone;
        _hooks.Run("OnBoundToEntity", false, view, _frame, view.EntityRef);
        Assert.Equal(AnimatorCullingMode.AlwaysAnimate, animator.cullingMode);
        int lookups = view.gameObject.MeshLookups;
        view.EntityRef = new(11);
        _hooks.Run("OnBoundToEntity", false, view, _frame, view.EntityRef);
        _hooks.Run("OnBoundToEntity", false, view, _frame, view.EntityRef);
        for (int i = 0; i < 60; i++) HeadView.PumpPending();
        Assert.Equal(2, view.SoundBindings);
        Assert.Equal(1, view.SoundReleases);
        Assert.Equal(lookups, view.gameObject.MeshLookups);
        Assert.Equal(AnimatorCullingMode.CullCompletely, animator.cullingMode);
        Assert.Same(original, view.gameObject.Skin.rootBone);
        Assert.Equal(false, _hooks.Run("get_IsVisible", false, view.CharacterAnimator, false));
        _hooks.Run("OnReturnedToPool", true, view);
        Assert.Equal(2, view.SoundReleases);
    }

    [Fact]
    public void MenuResetRestoresAllBoundViewsAndOriginalAnimationModes()
    {
        var first = new CharacterView();
        var second = new CharacterView();
        second.CharacterAnimator.UnityAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        _hooks.Run("OnBoundToEntity", false, first, _frame, new EntityRef(12));
        _hooks.Run("OnBoundToEntity", false, second, _frame, new EntityRef(12));
        HeadView.Reset();
        Assert.Equal(false, _hooks.Run("get_IsVisible", false, first.CharacterAnimator, false));
        Assert.Equal(false, _hooks.Run("get_IsVisible", false, second.CharacterAnimator, false));
        Assert.Equal(AnimatorCullingMode.CullCompletely, first.CharacterAnimator.UnityAnimator.cullingMode);
        Assert.Equal(AnimatorCullingMode.AlwaysAnimate, second.CharacterAnimator.UnityAnimator.cullingMode);
    }

    [Fact]
    public void LateAnimatorAndMeshBindIndependentlyWithoutRestartingSound()
    {
        var view = new CharacterView();
        var moon = view.CharacterAnimator;
        var animator = moon.UnityAnimator;
        var mesh = view.gameObject.Skin;
        var original = mesh.rootBone;
        view.CharacterAnimator = null;
        moon.UnityAnimator = null;
        view.gameObject.Skin = null;
        _hooks.Run("OnBoundToEntity", false, view, _frame, view.EntityRef);
        Assert.Equal(1, view.SoundBindings);
        view.CharacterAnimator = moon;
        HeadView.PumpPending();
        Assert.Equal(true, _hooks.Run("get_IsVisible", false, moon, false));
        moon.UnityAnimator = animator;
        HeadView.PumpPending();
        Assert.Equal(AnimatorCullingMode.AlwaysAnimate, animator.cullingMode);
        view.gameObject.Skin = mesh;
        HeadView.PumpPending();
        int lookups = view.gameObject.MeshLookups;
        for (int i = 0; i < 120; i++) HeadView.PumpPending();
        Assert.Equal(lookups, view.gameObject.MeshLookups);
        Assert.Same(animator.transform, mesh.rootBone);
        Assert.True(mesh.localBounds.center.y + mesh.localBounds.size.y / 2 >= 13.81f);
        _hooks.Run("OnBoundToEntity", false, view, _frame, view.EntityRef);
        Assert.Equal(1, view.SoundBindings);
        Assert.Equal(0, view.SoundReleases);
        _hooks.Run("OnUnboundFromEntity", true, view);
        Assert.Same(original, mesh.rootBone);
        Assert.Equal(1, view.SoundReleases);
    }

    [Fact]
    public void DelayedMeshDoesNotReplaceTheOriginalAnimatorModeOnEachRetry()
    {
        var view = new CharacterView();
        var animator = view.CharacterAnimator.UnityAnimator;
        view.gameObject.Skin = null;
        _hooks.Run("OnBoundToEntity", false, view, _frame, view.EntityRef);
        for (int i = 0; i < 90; i++) HeadView.PumpPending();
        Assert.Equal(AnimatorCullingMode.AlwaysAnimate, animator.cullingMode);
        var mesh = view.gameObject.Skin = new SkinnedMeshRenderer();
        var original = mesh.rootBone;
        for (int i = 0; i < 15; i++) HeadView.PumpPending();
        Assert.Same(animator.transform, mesh.rootBone);
        _hooks.Run("OnReturnedToPool", true, view);
        Assert.Equal(AnimatorCullingMode.CullCompletely, animator.cullingMode);
        Assert.Same(original, mesh.rootBone);
    }

    [Theory]
    [InlineData("pool")]
    [InlineData("reused")]
    [InlineData("collected")]
    [InlineData("menu")]
    public void PendingMeshCannotFollowAPooledOrReassignedView(string transition)
    {
        var view = new CharacterView();
        view.gameObject.Skin = null;
        _hooks.Run("OnBoundToEntity", false, view, _frame, view.EntityRef);
        switch (transition)
        {
            case "pool": _hooks.Run("OnReturnedToPool", true, view); break;
            case "reused": view.EntityRef = new EntityRef((1UL << 32) | 12); break;
            case "collected": view.WasCollected = true; break;
            case "menu": HeadView.Reset(); break;
        }
        var mesh = view.gameObject.Skin = new SkinnedMeshRenderer();
        var root = mesh.rootBone;
        for (int i = 0; i < 20; i++) HeadView.PumpPending();
        Assert.Same(root, mesh.rootBone);
        Assert.Equal(AnimatorCullingMode.CullCompletely, view.CharacterAnimator.UnityAnimator.cullingMode);
        Assert.Equal(false, _hooks.Run("get_IsVisible", false, view.CharacterAnimator, false));
        Assert.Equal(1, view.SoundReleases);
    }

    [Fact]
    public void PendingViewsStayIndependentWhenAnAnimatorIsReplacedAndAnotherViewLeaves()
    {
        var first = new CharacterView();
        var next = new CharacterView();
        var oldMoon = next.CharacterAnimator;
        next.gameObject.Skin = first.gameObject.Skin = null;
        _hooks.Run("OnBoundToEntity", false, first, _frame, first.EntityRef);
        _hooks.Run("OnBoundToEntity", false, next, _frame, next.EntityRef);
        first.EntityRef = default;
        next.CharacterAnimator = new Il2CppMoon.MoonAnimator();
        var mesh = next.gameObject.Skin = new SkinnedMeshRenderer();
        HeadView.PumpPending();
        Assert.Equal(1, first.SoundReleases);
        Assert.Equal(0, next.SoundReleases);
        Assert.Equal(1, next.SoundBindings);
        Assert.Equal(AnimatorCullingMode.CullCompletely, oldMoon.UnityAnimator.cullingMode);
        Assert.Equal(false, _hooks.Run("get_IsVisible", false, oldMoon, false));
        Assert.Equal(true, _hooks.Run("get_IsVisible", false, next.CharacterAnimator, false));
        Assert.Same(next.CharacterAnimator.UnityAnimator.transform, mesh.rootBone);
    }

    [Fact]
    public void HudAndHeadView_RunCleanlyWithDiagnosticsEnabled()
    {
        bool previous = DarakMod.Diagnostics;
        DarakMod.Diagnostics = true;
        try
        {
            var strategy = new MultipleHealthBarsForMultipleBossesStrategy();
            strategy.Initialize(_view, 8, new EntityRef(77), default);
            var bars = Tick(strategy);
            Assert.Equal(2, bars.Count);

            _view.isActiveAndEnabled = false;
            bars = Tick();
            Assert.Equal(0, bars.Count);

            _hooks.Run("ReleaseViewStrategy", true, _view);

            var head = new CharacterView();
            _hooks.Run("OnBoundToEntity", false, head, _frame, new EntityRef(12));
            _hooks.Run("OnUnboundFromEntity", true, head);
            Assert.Equal(1, head.SoundBindings);
            Assert.Equal(1, head.SoundReleases);
        }
        finally
        {
            DarakMod.Diagnostics = previous;
        }
    }
}
