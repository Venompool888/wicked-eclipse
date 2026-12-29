using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using MelonLoader;
using UnityEngine;

namespace DarakDualBoss;

// The throw moves the animated mesh up to 13.81 m above the floor. Quantum
// can finish the throw while the off-camera animator is still at its apex.
// Keep the view alive from binding, independently of the simulation hooks.
internal sealed partial class HeadView
{
    private readonly record struct Skin(SkinnedMeshRenderer Mesh, Transform Root, Bounds Bounds, bool Offscreen);
    private readonly List<Skin> _skins = new();
    private readonly CharacterView _boundView;
    private readonly EntityRef _entity;
    private readonly bool _bodyAudioOnly;
    private Animator _animator;
    private AnimatorCullingMode _mode;
    private IntPtr _moon;
    private int _attempts;
    private bool _reported;
    private static readonly Dictionary<IntPtr, HeadView> Bound = new();
    private static readonly DarakBodyRoarGate BodyRoars = new();
    private static readonly DarakSynapseRoarGate SynapseRoars = new();
    private static readonly DarakSynapseRoarGate HeadEnrageRoars = new();
    private static volatile IntPtr[] _visible = Array.Empty<IntPtr>();

    partial void AttachSound(CharacterView view, EntityRef entity);
    partial void ReleaseSound();
    static partial void ResolveBodySoundEligibility(ref bool allowed);
    partial void ResolveSoundRetry(ref bool retry);

    private HeadView(CharacterView view, EntityRef entity, bool bodyAudioOnly)
    {
        _boundView = view;
        _entity = entity;
        _bodyAudioOnly = bodyAudioOnly;
    }

    internal static void Install(HarmonyLib.Harmony owner)
    {
        Patch(typeof(CharacterView), nameof(CharacterView.OnUnboundFromEntity), Type.EmptyTypes, nameof(Detach), true);
        Patch(typeof(CharacterView), nameof(CharacterView.OnReturnedToPool), Type.EmptyTypes, nameof(Detach), true);
        Patch(typeof(MoonAnimator), "get_IsVisible", Type.EmptyTypes, nameof(KeepVisible), false);
        Patch(typeof(CharacterView), nameof(CharacterView.OnBoundToEntity),
            new[] { typeof(Frame), typeof(EntityRef) }, nameof(Bind), false);

        void Patch(Type type, string name, Type[] signature, string handler, bool before)
        {
            var method = AccessTools.DeclaredMethod(type, name, signature);
            if (method == null || method.ReturnType != (type == typeof(MoonAnimator) ? typeof(bool) : typeof(void)))
                throw new MissingMethodException(type.Name, name);
            var callback = new HarmonyMethod(typeof(HeadView).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Static));
            owner.Patch(method, prefix: before ? callback : null, postfix: before ? null : callback);
        }
    }

    private static void Bind(CharacterView __instance, Frame __0, EntityRef __1)
    {
        try
        {
            if (__instance is not { WasCollected: false }) return;
            bool body = !Encounter.IsHead(__0, __1);
            if (body)
            {
                bool bodyAllowed = DarakMod.BlindBody && DarakMod.HeadAudio && DarakMod.SurvivorEnrage;
                ResolveBodySoundEligibility(ref bodyAllowed);
                if (!bodyAllowed || !Components.IsDarakCombatant(__0, __1))
                {
                    Detach(__instance);
                    return;
                }
            }
            if (Bound.TryGetValue(__instance.Pointer, out var previous))
            {
                bool needsSoundRetry = false;
                previous.ResolveSoundRetry(ref needsSoundRetry);
                if (previous._entity.Raw == __1.Raw && !previous._boundView.WasCollected && !needsSoundRetry) return;
                Detach(__instance);
            }
            var state = new HeadView(__instance, __1, body);
            Bound.Add(__instance.Pointer, state);
            // The emitter and cue cursor belong to the entity, not to a mesh
            // streaming attempt. Missing visuals must not lose the throw cue.
            state.AttachSound(__instance, __1);
            if (body) return;
            state.TryBindVisuals();
            MelonLogger.Msg($"[Darak/view] Head bound frame={__0.Number} meshes={state._skins.Count}.");
        }
        catch (Exception error)
        {
            Detach(__instance);
            DarakMod.Report("view", error);
        }
    }

    // OnUpdate on the presentation thread only. No Frame survives a bind.
    internal static void PumpPending()
    {
        if (Bound.Count == 0) return;
        foreach (var pair in Bound)
        {
            var state = pair.Value;
            try
            {
                var view = state._boundView;
                if (view.WasCollected || view == null || view.EntityRef.Raw != state._entity.Raw)
                {
                    Release(pair.Key);
                    continue;
                }
                if (state._bodyAudioOnly || state._skins.Count != 0) continue;
                // Back off expensive lookups for a meshless prefab, but let a
                // late stream finish without requiring another entity bind.
                if (++state._attempts <= 30 || state._attempts % 8 == 0)
                    state.TryBindVisuals();
            }
            catch (Exception error)
            {
                Release(pair.Key);
                DarakMod.Report("view-update", error);
            }
        }
    }

    private void TryBindVisuals()
    {
        try
        {
            var moon = _boundView.CharacterAnimator;
            if (moon is not { WasCollected: false } || moon == null) return;
            if (_moon != moon.Pointer)
            {
                _moon = moon.Pointer;
                RefreshVisible();
            }
            var animator = moon.UnityAnimator;
            if (animator is not { WasCollected: false } || animator == null) return;
            if (_animator is not { WasCollected: false } || _animator.Pointer != animator.Pointer)
            {
                RestoreAnimator();
                _mode = animator.cullingMode;
                _animator = animator;
            }
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            // Anchor the bounds to the animator instead of the airborne bone.
            // Bounds takes full size, covering Y = -4..16 in local space.
            var bounds = new Bounds(new Vector3(0, 6, 0), new Vector3(8, 20, 8));
            foreach (var component in _boundView.gameObject.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
            {
                if (component is not { WasCollected: false }) continue;
                var mesh = component.TryCast<SkinnedMeshRenderer>();
                if (mesh == null) continue;
                _skins.Add(new Skin(mesh, mesh.rootBone, mesh.localBounds, mesh.updateWhenOffscreen));
                mesh.updateWhenOffscreen = false;
                mesh.rootBone = animator.transform;
                mesh.localBounds = bounds;
            }
            if (_attempts > 0 && _skins.Count > 0)
                MelonLogger.Msg($"[Darak/view] Head visuals ready after {_attempts} updates, meshes={_skins.Count}.");
        }
        catch (Exception error)
        {
            // Do not mark a half-written renderer as ready. Restore the
            // original values before a later retry takes its own snapshot.
            RestoreSkins();
            if (_reported) return;
            _reported = true;
            DarakMod.Report("view-visuals", error);
        }
    }

    // Animation visibility queries only inspect an immutable snapshot. The
    // binding and retry callbacks are the sole owners of Unity objects.
    private static void KeepVisible(MoonAnimator __instance, ref bool __result)
    {
        var visible = _visible;
        if (!__result && visible.Length != 0 && __instance is { WasCollected: false } &&
            __instance.Pointer != IntPtr.Zero && Array.IndexOf(visible, __instance.Pointer) >= 0)
            __result = true;
    }

    private static void RefreshVisible()
    {
        var ids = new IntPtr[Bound.Count];
        int i = 0;
        foreach (var state in Bound.Values) ids[i++] = state._moon;
        _visible = ids;
    }

    private static void Detach(CharacterView __instance)
    {
        if (Bound.Count == 0 || ReferenceEquals(__instance, null)) return;
        if (!__instance.WasCollected) Release(__instance.Pointer);
        else
            foreach (var pair in Bound)
                if (ReferenceEquals(__instance, pair.Value._boundView))
                {
                    Release(pair.Key);
                    break;
                }
    }

    private static void Release(IntPtr pointer)
    {
        if (!Bound.Remove(pointer, out var state)) return;
        if (DarakMod.Diagnostics)
            MelonLogger.Msg($"[Darak/view] {(state._bodyAudioOnly ? "Body sound" : "Head")} detached entity={state._entity.Raw} meshes={state._skins.Count} attempts={state._attempts}.");
        RefreshVisible();
        state.Restore();
    }

    internal static void Reset()
    {
        _visible = Array.Empty<IntPtr>();
        foreach (var state in Bound.Values) state.Restore();
        Bound.Clear();
        BodyRoars.Reset();
        SynapseRoars.Reset();
        HeadEnrageRoars.Reset();
    }

    private void Restore()
    {
        ReleaseSound();
        RestoreSkins();
        RestoreAnimator();
    }

    private void RestoreSkins()
    {
        foreach (var skin in _skins)
        {
            try
            {
                if (skin.Mesh.WasCollected || skin.Mesh == null) continue;
                skin.Mesh.rootBone = skin.Root;
                skin.Mesh.localBounds = skin.Bounds;
                skin.Mesh.updateWhenOffscreen = skin.Offscreen;
            }
            catch (Exception error) { DarakMod.Report("mesh-reset", error); }
        }
        _skins.Clear();
    }

    private void RestoreAnimator()
    {
        try { if (_animator is { WasCollected: false } && _animator != null) _animator.cullingMode = _mode; }
        catch (Exception error) { DarakMod.Report("animator-reset", error); }
    }
}
