// Only the presentation boundary is simulated. The test runs the plugin's
// installed handlers without loading Unity or the game assemblies.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Il2CppQuantum;

namespace HarmonyLib
{
    internal record HarmonyMethod(MethodInfo Handler);
    internal static class AccessTools
    {
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] args) => type.GetMethod(name, args);
    }
    internal sealed class Harmony
    {
        private readonly Dictionary<(string, bool), MethodInfo> _handlers = new();
        public void Patch(MethodInfo target, HarmonyMethod prefix, HarmonyMethod postfix)
        {
            if (prefix != null) _handlers.Add((target.Name, true), prefix.Handler);
            if (postfix != null) _handlers.Add((target.Name, false), postfix.Handler);
        }
        internal object Run(string target, bool before, object view, object argument = null, object second = null)
        {
            var hook = _handlers[(target, before)];
            var parameters = hook.GetParameters();
            var args = parameters.Select(p => p.Name switch
            {
                "__instance" => view, "__0" => argument, "__1" => second ?? 0.016f, "__result" => argument,
                _ => throw new ArgumentException(p.Name)
            }).ToArray();
            hook.Invoke(null, args);
            int result = Array.FindIndex(parameters, p => p.Name == "__result");
            return result < 0 ? null : args[result];
        }
    }
}

namespace MelonLoader
{
    internal static class MelonLogger
    {
        [ThreadStatic] internal static bool Fail;
        [ThreadStatic] internal static int Failures;
        public static void Msg(string message)
        {
            if (!Fail) return;
            ++Failures;
            throw new System.IO.IOException("Injected log failure");
        }
        public static void Warning(string message) => throw new InvalidOperationException(message);
        public static void Error(string message) => throw new InvalidOperationException(message);
    }
}

namespace Il2CppSystem.Collections.Generic
{
    internal class List<T> : System.Collections.Generic.List<T> { }
}

namespace Il2CppQuantum
{
    internal record struct EntityRef(ulong Raw)
    {
        public bool IsValid => Raw != 0;
    }
    internal record struct AssetGuid(long Value)
    {
        public static explicit operator AssetGuid(long value) => new(value);
    }
    internal partial class Frame
    {
        public int Number { get; set; } = 85184;
        public bool BodyAlive = true, HeadAlive = true;
        public float BodyHealth = 0.66f, HeadHealth = 0.25f, BodyStagger = 0.7f, HeadStagger = 0.3f;
        public bool IsPrivateBattle = true;
        public bool Exists(EntityRef entity) => entity.Raw is 77 or 91;
    }
    internal static partial class BossBattleAPI
    {
        public static void GetValidBossesInZone(Frame f, int zone, List<EntityRef> output)
        {
            if (zone == 8) DarakDualBoss.Encounter.CollectFromCoordinator(f, new(77), output);
        }
    }
}

namespace DarakDualBoss
{
    internal sealed partial class HeadView
    {
        private Il2CppMoon.Forsaken.CharacterView _audioView;
        partial void AttachSound(Il2CppMoon.Forsaken.CharacterView view, EntityRef entity)
        {
            _audioView = view;
            view.SoundBindings++;
        }
        partial void ReleaseSound()
        {
            if (_audioView != null) _audioView.SoundReleases++;
            _audioView = null;
        }
    }
    internal static class DarakMod
    {
        [ThreadStatic] public static bool Diagnostics;
        [ThreadStatic] public static bool BlindBody, HeadAudio, SurvivorEnrage;
        public static bool UseUnbound => BattlePolicy.BuiltIn.UseUnbound;
        public static bool PairRhythm => BattlePolicy.BuiltIn.PairRhythm;
        public static bool ParryLink => BattlePolicy.BuiltIn.ParryLink;
        public static bool Balanced => BattlePolicy.BuiltIn.Balanced;
        public static bool SynapseEscalation => BattlePolicy.BuiltIn.SynapseEscalation;
        public static bool DuoCombos => BattlePolicy.BuiltIn.DuoCombos;
        public static bool PoisonPool => BattlePolicy.BuiltIn.PoisonPool;
        public static int CooldownPercent => BattlePolicy.BuiltIn.CooldownPercent;
        public static long MemoryDuration => BattlePolicy.BuiltIn.MemoryDuration;
        public static void Record(int number, int players, bool paired, TempoPolicy.Fighter lower,
            TempoPolicy.Fighter upper, TempoPolicy.Gates gates, string text) { }
        public static void TryLogMissingAssets(int number, bool? offline) { }
        public static void LogDiag(string message) { }
        public static void Report(string stage, Exception error) => throw new InvalidOperationException(stage, error);
    }
    internal static partial class Encounter
    {
        public static bool IsHead(Frame f, EntityRef entity) =>
            f.IsPrivateBattle && entity.Raw == 12 && f.Number >= f.NpcReady;
        public static void CollectFromCoordinator(Frame f, EntityRef coordinator, List<EntityRef> output)
        {
            if (!f.IsPrivateBattle || coordinator.Raw != 77) return;
            output.Clear();
            if (f.BodyAlive) output.Add(new(11));
            if (f.HeadAlive) output.Add(new(12));
        }
    }
    internal static partial class Components
    {
        public static float HealthFraction(Frame frame, EntityRef entity) => entity.Raw switch
        {
            11 => frame.BodyHealth, 12 => frame.HeadHealth, _ => throw new ArgumentOutOfRangeException(nameof(entity))
        };
        public static float StaggerFraction(Frame frame, EntityRef entity) => entity.Raw switch
        {
            11 => frame.BodyStagger, 12 => frame.HeadStagger, _ => throw new ArgumentOutOfRangeException(nameof(entity))
        };
        public static bool IsDarakCombatant(Frame frame, EntityRef entity) =>
            frame.IsPrivateBattle && entity.Raw is 11 or 12;
    }
}

namespace Il2CppMoon.Forsaken
{
    internal class Native
    {
        public bool WasCollected { get; set; }
        private static int _next;
        public IntPtr Pointer { get; } = new(++_next);
        public T TryCast<T>() where T : class => this as T;
    }
    internal class ABossHealthBarStrategy : Native
    {
        public int BossBattleZoneId;
        public EntityRef AiCoordinatorRef;
        public AssetGuid BountyId;
        public BossStatsView StatsView;
        public void Initialize(BossStatsView view, int zone, EntityRef coordinator, AssetGuid bounty) =>
            (StatsView, BossBattleZoneId, AiCoordinatorRef, BountyId) = (view, zone, coordinator, bounty);
        public virtual void UpdateHud(float dt) => StatsView.SetElementsCount(1);
    }
    internal class SingleBossHealthBarStrategy : ABossHealthBarStrategy { }
    internal class MultiBossOneAfterAnotherHealthBarStrategy : ABossHealthBarStrategy { }
    internal class MultipleHealthBarsForMultipleBossesStrategy : ABossHealthBarStrategy
    {
        public override void UpdateHud(float dt) { }
        public void UpdateTrackedEntities(Il2CppSystem.Collections.Generic.List<EntityRef> list, Frame frame) { }
    }
    internal class Group : Native
    {
        public Group gameObject => this;
        public Group BossName => this;
        public Group HealthbarFill => this;
        public readonly Gauge StaggerBarFill = new();
        public readonly Gauge StaggerBarRoot = new();
        public float fillAmount = 0.8f;
        public bool activeSelf = true;
        public string text = "达拉克";
    }
    internal class Gauge : Native
    {
        public float fillAmount;
        public bool activeSelf = true;
        public void SetActive(bool value) => activeSelf = value;
    }
    internal static class Core
    {
        public static Settings SettingsData = new();
        internal class Settings
        {
            public Settings ShowEnemiesStaggerBars => this;
            public bool Enabled = true;
            public bool GetValue() => Enabled;
        }
    }
    internal class BossStatsView : Native
    {
        public Action Releasing;
        public bool IsDuelOverride;
        public bool IsPlayerWatchingCinematic, isActiveAndEnabled = true;
        public float Alpha = 1;
        public void BossStatsViewBlend(bool visible, float fadeIn, float fadeOut, float dt) =>
            Alpha = visible ? 1f : 0f;
        public ABossHealthBarStrategy m_currentViewStrategy;
        public List<Group> ViewElementGroups = new() { new Group() };
        public void SetElementsCount(int count)
        {
            while (ViewElementGroups.Count < count) ViewElementGroups.Add(new Group());
            for (int i = 0; i < ViewElementGroups.Count; i++) ViewElementGroups[i].activeSelf = i < count;
        }
        public void ReleaseViewStrategy()
        {
            Releasing?.Invoke();
            m_currentViewStrategy = null;
        }
        public void UpdateHudCore(Frame f, float dt, EntityRef controller) { }
        public void PublishBars(BossBarsState bars) { }
    }
    internal class CharacterView : Native
    {
        public EntityRef EntityRef = new(12);
        public int SoundBindings, SoundReleases;
        public MoonAnimator CharacterAnimator = new();
        public UnityEngine.GameObject gameObject = new();
        public void OnBoundToEntity(Frame f, EntityRef entity) { }
        public void OnUnboundFromEntity() { }
        public void OnReturnedToPool() { }
    }
    internal record struct Bar(bool Shown, float Health, float Stagger, bool StaggerShown, string Name);
    internal class BossBarsState
    {
        public int Count;
        public float Alpha = 1f;
        public void Begin(int count, float alpha) => (Count, Alpha) = (count, alpha);
        public Bar[] m_bars = new Bar[4];
        public void SetBar(int i, bool visible, float hp, float stagger, bool showStagger, string name) =>
            m_bars[i] = new(visible, hp, stagger, showStagger, name);
    }
    internal static class LocStr { public static string Literal(string name) => name; }
    internal enum Language { SimplifiedChinese, TraditionalChinese }
    internal class LocalizationSystem
    {
        public static LocalizationSystem Get() => new();
        public Language ActiveLanguage => Language.SimplifiedChinese;
    }
}

namespace Il2CppMoon
{
    internal class MoonAnimator : Forsaken.Native
    {
        public UnityEngine.Animator UnityAnimator = new();
        public bool IsVisible => false;
    }
}

namespace Il2CppInterop.Runtime
{
    internal sealed record NativeType(Type Pointer);
    internal static class Il2CppType { public static NativeType Of<T>() => new(typeof(T)); }
}

namespace UnityEngine
{
    internal enum AnimatorCullingMode { CullCompletely, AlwaysAnimate }
    internal record struct Vector3(float x, float y, float z);
    internal record struct Bounds(Vector3 center, Vector3 size);
    internal class Transform { }
    internal class Animator : Il2CppMoon.Forsaken.Native
    {
        public AnimatorCullingMode cullingMode = AnimatorCullingMode.CullCompletely;
        public Transform transform = new();
    }
    internal class SkinnedMeshRenderer : Il2CppMoon.Forsaken.Native
    {
        public bool updateWhenOffscreen = true;
        public Bounds localBounds = new(new(0, 1, 0), new(2, 2, 2));
        public Transform rootBone = new();
    }
    internal class GameObject
    {
        public SkinnedMeshRenderer Skin = new();
        public int MeshLookups;
        public SkinnedMeshRenderer[] GetComponentsInChildren(Il2CppInterop.Runtime.NativeType type, bool inactive)
        {
            MeshLookups++;
            return Skin == null ? Array.Empty<SkinnedMeshRenderer>() : new[] { Skin };
        }
    }
}
