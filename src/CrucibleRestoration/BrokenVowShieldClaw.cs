using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UnityEngine;
using PatchOwner = HarmonyLib.Harmony;
using Role = CrucibleRestoration.BrokenVowPolicy.EncounterCombatantRole;
using static CrucibleRestoration.BrokenVowShieldClawPolicy;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static readonly Dictionary<IntPtr, ShieldClawBinding> ShieldClaws = new();
        private static readonly List<ShieldCulling> PendingShieldRestores = new();
        private static long _nextShieldRestoreRetry;
        private static volatile IntPtr[] _visibleShieldRigs = Array.Empty<IntPtr>();
        private static int _shieldClawWarnings;

        private static void InstallBrokenVowShieldClaw(PatchOwner harmony)
        {
            var bind = new[] { typeof(Frame), typeof(EntityRef) };
            PatchRequired(harmony, typeof(ExecutionerView), "OnBoundToEntity", bind, typeof(void),
                postfix: nameof(PostfixBindHeldShieldClaw));
            PatchRequired(harmony, typeof(ExecutionerShieldView), "OnBoundToEntity", bind, typeof(void),
                postfix: nameof(PostfixBindDetachedShieldClaw));
            PatchRequired(harmony, typeof(CharacterView), "OnUpdate",
                new[] { typeof(ViewFrame), typeof(Frame), typeof(EntityRef), typeof(float) }, typeof(void),
                postfix: nameof(PostfixUpdateShieldClaw));
            // Both folded death overrides call this unique base before playing DeadAnimation.
            PatchRequired(harmony, typeof(CharacterView), "OnCharacterDied", Type.EmptyTypes, typeof(void),
                prefix: nameof(ReleaseShieldClaw));
            PatchRequired(harmony, typeof(CharacterView), "OnUnboundFromEntity", Type.EmptyTypes, typeof(void),
                prefix: nameof(ReleaseShieldClaw));
            PatchRequired(harmony, typeof(GenericNpcEntityView), "OnReturnedToPool", Type.EmptyTypes, typeof(void),
                prefix: nameof(ReleaseShieldClaw));
            PatchRequired(harmony, typeof(MoonAnimator), "get_IsVisible", Type.EmptyTypes, typeof(bool),
                postfix: nameof(PostfixShieldClawVisible));
        }

        private static void ResetBrokenVowShieldClaw()
        {
            _visibleShieldRigs = Array.Empty<IntPtr>();
            foreach (var binding in ShieldClaws.Values) binding.Release();
            ShieldClaws.Clear();
            RetryShieldRestores();
            PendingShieldRestores.Clear();
            _shieldClawWarnings = 0;
        }

        internal static void LateUpdateBrokenVow()
        {
            if (!_installed || ShieldClaws.Count == 0) return;
            foreach (var binding in ShieldClaws.Values)
            {
                try { binding.LateUpdate(); }
                catch (Exception error) { ReportShieldClawError("socket", error); }
                try { binding.SettleCloth(); }
                catch (Exception error) { ReportShieldClawError("cloth", error); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBindHeldShieldClaw(ExecutionerView __instance, Frame __0, EntityRef __1) =>
            BindShieldClaw(__instance, __0, __1, Role.Executioner);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBindDetachedShieldClaw(ExecutionerShieldView __instance, Frame __0, EntityRef __1) =>
            BindShieldClaw(__instance, __0, __1, Role.BulwarkShield);

        private static void BindShieldClaw(CharacterView view, Frame frame, EntityRef entity, Role role)
        {
            if (!_installed || ReferenceEquals(view, null)) return;
            IntPtr pointer = IntPtr.Zero;
            try
            {
                if (!TryGetShieldViewPointer(view, out pointer)) return;
                if (view == null)
                {
                    ReleaseShieldClawByPointer(pointer);
                    return;
                }
                bool valid = entity.IsValid;
                if (ShieldClaws.TryGetValue(pointer, out var previous) && valid && previous.Entity != entity)
                {
                    ReleaseShieldClawByPointer(pointer);
                    previous = null;
                }
                if (view.IsDead)
                {
                    ReleaseShieldClawByPointer(pointer);
                    return;
                }
                if (ReferenceEquals(frame, null) || !valid) return;
                RetryShieldRestores();
                // A repeated bind for the same entity can also straddle a session glitch.
                bool rush = IsBossRush(frame);
                if (previous != null && !previous.TryContinueSession(rush)) return;
                if (!rush || !TracksView(ResolveBossRushRole(frame, entity), role)) return;
                var body = role == Role.Executioner ? view.Cast<ExecutionerView>() : null;
                if (body != null && body.m_charType != CharacterType.Executioner) return;
                var binding = new ShieldClawBinding(pointer, view, entity, body, body != null ? body.ShieldAnimator : view.CharacterAnimator);
                if (previous != null) ReleaseShieldClawByPointer(pointer);
                ShieldClaws.Add(pointer, binding);
                binding.Update(view, frame);
            }
            catch (Exception error)
            {
                ShieldClawFault(pointer, view, "bind", error);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixUpdateShieldClaw(CharacterView __instance, Frame __1, EntityRef __2)
        {
            if (!_installed || ReferenceEquals(__instance, null)) return;
            if (ShieldClaws.Count == 0 && PendingShieldRestores.Count == 0) return;
            IntPtr pointer = IntPtr.Zero;
            try
            {
                // OnUpdate runs for every character; don't retry a failed setter once per NPC.
                if (PendingShieldRestores.Count != 0 && Environment.TickCount64 >= _nextShieldRestoreRetry)
                    RetryShieldRestores();
                if (ShieldClaws.Count == 0) return;
                if (!TryGetShieldViewPointer(__instance, out pointer) || !ShieldClaws.TryGetValue(pointer, out var binding)) return;
                if (__instance == null)
                {
                    ReleaseShieldClawByPointer(pointer);
                    return;
                }
                bool valid = __2.IsValid;
                bool matches = binding.Entity == __2;
                bool dead = (!valid || matches) && __instance.IsDead;
                var decision = CheckView(!ReferenceEquals(__1, null), valid, matches, dead);
                if (decision == UpdateDecision.Release) ReleaseShieldClawByPointer(pointer);
                else if (decision == UpdateDecision.Update && binding.TryContinueSession(IsBossRush(__1)))
                    binding.Update(__instance, __1);
            }
            catch (Exception error)
            {
                ShieldClawFault(pointer, __instance, "update", error);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReleaseShieldClaw(CharacterView __instance)
        {
            if (ReferenceEquals(__instance, null)) return;
            RetryShieldRestores();
            if (ShieldClaws.Count == 0) return;
            IntPtr pointer;
            try { pointer = IsViewCollected(__instance) ? CachedShieldViewPointer(__instance) : __instance.Pointer; }
            catch (Exception error)
            {
                ReportShieldClawError("release", error);
                pointer = CachedShieldViewPointer(__instance);
            }
            ReleaseShieldClawByPointer(pointer);
        }

        private static bool IsViewCollected(CharacterView view) => ReferenceEquals(view, null) || view.WasCollected;

        private static bool TryGetShieldViewPointer(CharacterView view, out IntPtr pointer)
        {
            pointer = IsViewCollected(view) ? IntPtr.Zero : view.Pointer;
            if (pointer != IntPtr.Zero) return true;
            ReleaseShieldClawByPointer(CachedShieldViewPointer(view));
            return false;
        }

        // Never call a Unity operator on a collected wrapper.
        private static IntPtr CachedShieldViewPointer(CharacterView view)
        {
            foreach (var binding in ShieldClaws.Values)
                if (ReferenceEquals(binding.View, view)) return binding.ViewPointer;
            return IntPtr.Zero;
        }

        private static void ShieldClawFault(IntPtr pointer, CharacterView view, string operation, Exception error)
        {
            ReportShieldClawError(operation, error);
            if (pointer == IntPtr.Zero) pointer = CachedShieldViewPointer(view);
            if (error is ObjectCollectedException || IsViewCollected(view))
            {
                ReleaseShieldClawByPointer(pointer);
                return;
            }
            if (ShieldClaws.TryGetValue(pointer, out var binding)) binding.OnFault();
        }

        private static void ReleaseShieldClawByPointer(IntPtr viewPointer)
        {
            if (!ShieldClaws.Remove(viewPointer, out var binding)) return;
            PublishShieldRigVisibility();
            binding.Release();
        }

        private static void RetryShieldRestores()
        {
            for (int i = PendingShieldRestores.Count - 1; i >= 0; i--)
                if (PendingShieldRestores[i].TryRestore()) PendingShieldRestores.RemoveAt(i);
            if (PendingShieldRestores.Count != 0) _nextShieldRestoreRetry = Environment.TickCount64 + 100;
        }

        // UpdateAnimations.Tick can disconnect an invisible graph independently of Unity's
        // cullingMode. Animation queries only read a snapshot, never the view dictionary.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixShieldClawVisible(MoonAnimator __instance, ref bool __result)
        {
            if (!_installed || __result) return;
            var rigs = _visibleShieldRigs;
            if (rigs.Length == 0 || ReferenceEquals(__instance, null)) return;
            try { __result = Array.IndexOf(rigs, __instance.Pointer) >= 0; }
            catch (Exception) { /* Collected wrapper: keep the native result on this hot path. */ }
        }

        private static void PublishShieldRigVisibility()
        {
            var rigs = new List<IntPtr>(ShieldClaws.Count);
            foreach (var binding in ShieldClaws.Values)
                if (binding.Active) rigs.Add(binding.RigPointer);
            _visibleShieldRigs = rigs.ToArray();
        }

        private static void ReportShieldClawError(string operation, Exception error)
        {
            if (++_shieldClawWarnings <= 5)
                _logBuffer?.EnqueueWarning($"[broken-vow-claw] {operation} failed ({error.GetType().Name})");
        }

        // AnimationModule is not a project reference. Keep the two verified wrapper
        // lookups independent: a failed first-pose sample must not disable native playback.
        private sealed class ShieldCulling : BrokenVowShieldClawPolicy.CullingOverride
        {
            internal static readonly PropertyInfo Animator = typeof(MoonAnimator).GetProperty("UnityAnimator");
            private static readonly PropertyInfo Mode = Animator.PropertyType.GetProperty("cullingMode");
            internal static readonly object Always = Enum.Parse(Mode.PropertyType, "AlwaysAnimate");
            internal readonly UnityEngine.Object Target;
            internal readonly IntPtr TargetPointer;

            internal ShieldCulling(UnityEngine.Object target)
            {
                Target = target;
                TargetPointer = target.Pointer;
            }

            protected override bool Destroyed => ReferenceEquals(Target, null) || Target.WasCollected || Target == null;
            protected override object CurrentMode
            {
                get => Mode.GetValue(Target);
                set => Mode.SetValue(Target, value);
            }

            internal bool TryRestore()
            {
                try { Restore(); return true; }
                catch (Exception error) { ReportShieldClawError("restore", error); return false; }
            }
        }

        private static class ShieldIdleSample
        {
            private static readonly PropertyInfo Clip = typeof(ClipAnimation).GetProperty("Clip");
            private static readonly MethodInfo Sample = Clip.PropertyType.GetMethod("SampleAnimation", new[] { typeof(GameObject), typeof(float) });

            internal static void Apply(MoonAnimation idle, GameObject root) =>
                Sample.Invoke(Clip.GetValue(idle.Cast<ClipAnimation>()), new object[] { root, 0f });
        }

        private sealed class ShieldClawBinding
        {
            internal readonly IntPtr ViewPointer;
            internal readonly CharacterView View;
            internal readonly EntityRef Entity;
            internal readonly IntPtr RigPointer;
            private UpdateState _session;
            private readonly ExecutionerView _body;
            private readonly MoonAnimator _moon;
            private readonly GameObject _root;
            private readonly Transform _rig;
            private readonly Transform _joint;
            private RigMode _mode;
            private BrokenVowClothPolicy.ResetWindow _cloth;
            private bool _bodyUpdated;
            private bool _checkedHeldSocket;
            private ShieldCulling _culling;
            private SeedState _seed;
            private bool _loggedActivation;
            private bool _loggedSeed;

            internal bool Active => _culling?.Active == true;

            internal ShieldClawBinding(IntPtr viewPointer, CharacterView view, EntityRef entity, ExecutionerView body, MoonAnimator moon)
            {
                if (moon == null || moon.transform.name != "executionerShieldRig")
                    throw new InvalidOperationException("Unexpected shield animator.");
                _root = moon.EffectiveAnimatedObject;
                if (_root == null || _root != moon.gameObject) throw new InvalidOperationException("Unexpected clip root.");
                ViewPointer = viewPointer;
                View = view;
                Entity = entity;
                RigPointer = moon.Pointer;
                _body = body;
                _moon = moon;
                if (body != null)
                {
                    _rig = _root.transform;
                    _joint = _rig.Find("Skeleton_GRP/root_JNT");
                    if (_joint == null) throw new InvalidOperationException("Missing held shield root.");
                }
            }

            // shieldIdle contains a full actor-space position (~1.89 m up) and rotation.
            // The native left-hand socket already moves shieldRoot. Only the two nested
            // animation roots need their prefab local pose, never the hand or claw joints.
            private void RestoreSocketPose()
            {
                _rig.localPosition = Vector3.zero;
                _rig.localRotation = Quaternion.identity;
                _joint.localPosition = Vector3.zero;
                _joint.localRotation = Quaternion.identity;
            }

            // A pooled view can bind offscreen and again at battle entry. Reset each
            // simulation once against the animated body, never its frozen pool pose.
            internal void SettleCloth()
            {
                if (!_bodyUpdated || !_cloth.Pending || IsViewCollected(_body) || _body == null || _body.IsDead) return;
                _bodyUpdated = false;
                var animator = _body.CharacterAnimator;
                if (!_cloth.Tick(animator != null && animator.IsConnectedToPlayableGraph && animator.IsVisible &&
                        !animator.IsSuspended && !animator.IsInPreview && !_body.DisablesClothSims)) return;
                var registered = _body.m_registeredCloth;
                if (registered is not { WasCollected: false }) return;
                for (int i = 0; i < registered.Count; ++i)
                {
                    var cloth = registered[i];
                    if (cloth is not { WasCollected: false } || cloth == null || !cloth.isActiveAndEnabled ||
                        !cloth.StartEnabled || !cloth.m_clothInitialized || cloth.RootTransform == null) continue;
                    var part = BrokenVowClothPolicy.Identify(cloth.gameObject.name, cloth.RootTransform.name,
                        cloth.m_ownerCharacter == _body);
                    if (!_cloth.Needs(part) || cloth.IsDisabledByOwnerCharacter || cloth.SharedParameters == null ||
                        cloth.GetSimulationId() < 0 || !cloth.SimulationValid()) continue;
                    // Interop emits two indistinguishable zero-argument constructors.
                    // Use a fresh zeroed box, with no sim cache or shared override.
                    RuntimeHelpers.RunClassConstructor(typeof(MoonClothCinematicControl).TypeHandle);
                    var box = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<MoonClothCinematicControl>.NativeClassPtr);
                    if (box == IntPtr.Zero) return;
                    cloth.TriggerReset(new MoonClothCinematicControl(box)
                    {
                        SimulationEnabled = true,
                        SkipInitialization = false,
                        CustomShotPreroll = 0f,
                        ResetType = MoonClothComponentBase.SimulationResetType.FullReset
                    });
                    _cloth.Applied(part);
                    _logBuffer?.EnqueueInfo($"[broken-vow-cloth] reset={part}");
                }
            }

            internal void LateUpdate()
            {
                // The graph can write the idle pose again after CharacterView.OnUpdate.
                // Check its live queue in case the detach timeline took over in between.
                if (_mode != RigMode.Held || !Active || IsViewCollected(_body) || _body == null ||
                    _body.m_shieldDetached || _body.IsDead || _moon.WasCollected || _moon == null ||
                    !_moon.isActiveAndEnabled || _joint.WasCollected || _joint == null || _rig.WasCollected || _rig == null) return;
                var layer = _moon.BaseLayer;
                var queue = layer?.m_activeAnimations;
                var idle = _body.ShieldIdleAnimation;
                if (queue == null || idle == null) return;
                bool Other(IAnimation clip) => clip != null && clip.Pointer != idle.Pointer;
                int count = queue.Count;
                if (!AnchorToSocket(_mode, count, count == 1 && queue[0].m_animation?.Pointer == idle.Pointer,
                        Other(layer.m_currentAnimation) || Other(layer.m_transitionTargetAnimation))) return;
                RestoreSocketPose();
                if (_checkedHeldSocket || !_body.WeaponLftHandIsShield) return;
                var weapon = _body.WeaponLftHand;
                if (weapon == null || _rig.parent?.parent != weapon.transform) return;
                var socket = _body.AvatarView?.LeftHandShieldSocket;
                if (socket == null) return;
                // Only repair a view still in the prefab hierarchy. A different
                // parent can belong to a native handoff, even with idle queued.
                var parent = weapon.transform.parent;
                if (parent == socket) { _checkedHeldSocket = true; return; }
                if (parent != _body.transform) return;
                var scale = _body.m_originalWeaponLftScale;
                if (scale.x == 0f || scale.y == 0f || scale.z == 0f) return;
                _checkedHeldSocket = true;
                _body.SocketLeftWeapon();
                _logBuffer?.EnqueueInfo($"[broken-vow-claw] native socket restored={weapon.transform.parent == socket}");
            }

            internal bool TryContinueSession(bool rush)
            {
                var decision = _session.ObserveSession(rush);
                if (decision == UpdateDecision.Update) return true;
                Suspend(decision);
                return false;
            }

            internal void OnFault() => Suspend(_session.Faulted());

            private void Suspend(UpdateDecision decision)
            {
                _bodyUpdated = false;
                if (decision == UpdateDecision.Release) ReleaseShieldClawByPointer(ViewPointer);
                else Restore();
            }

            internal void Update(CharacterView view, Frame frame)
            {
                UpdateRig(view, frame);
                _bodyUpdated = !ReferenceEquals(_body, null);
                _session.Succeeded();
            }

            private void UpdateRig(CharacterView view, Frame frame)
            {
                _mode = RigMode.Inactive;
                var mode = _moon == null ? RigMode.Inactive : ReadMode(view, frame);
                if (mode == RigMode.Inactive)
                {
                    _checkedHeldSocket = false;
                    Restore();
                    return;
                }

                if (!_moon.m_initialized) _moon.AssureInitialized();
                if (!_moon.IsValid) throw new InvalidOperationException("Invalid shield graph.");
                if (!EnsureCulling()) return;
                if (!_moon.IsRegisteredToManager) _moon.UpdateSystemRegistration();
                _seed.Enter(mode);
                _mode = mode;
                if (mode != RigMode.Held) _checkedHeldSocket = false;
                if (mode == RigMode.Timeline) return; // A and B own their clocks, priorities and root motion.

                var layer = _moon.BaseLayer;
                var queue = layer?.m_activeAnimations;
                if (queue == null) return;
                int count = queue.Count;
                if (_seed.Attempts >= MaxSeedAttempts || (count != 0 && !_seed.NeedsSeed)) return;
                var idle = _body.ShieldIdleAnimation;
                if (idle == null) return;
                bool Other(IAnimation clip) => clip != null && clip.Pointer != idle.Pointer;
                var repair = Repair(mode, _seed.NeedsSeed, count, count == 1 && queue[0].m_animation?.Pointer == idle.Pointer,
                    Other(layer.m_currentAnimation) || Other(layer.m_transitionTargetAnimation), _seed.Attempts);
                if (repair == IdleRepair.None) return;

                // OnDisable clears the layers. OnBound does not replay idle and native
                // OnUpdate only plays it on a detached -> attached edge. Never stack it.
                if (repair == IdleRepair.StartAndSeed) layer.Play(idle.Cast<IAnimation>(), 0, null, null);
                _seed.BeginAttempt();
                try
                {
                    // The holders have identical rest and idle rotations. Probe an actual
                    // arm joint once for diagnostics only (rest |w|=1, idle |w|=0.8852).
                    var arm = _loggedSeed ? null : _root.transform.Find("Skeleton_GRP/root_JNT/shieldC1_main_JNT/" +
                        "shieldArmL1_mainJointHolder_JNT/shieldArmL1_mainJoint1_JNT");
                    float before = ArmRotation(arm);
                    try { ShieldIdleSample.Apply(idle, _root); }
                    finally { RestoreSocketPose(); }
                    _seed.Succeeded();
                    if (!_loggedSeed)
                    {
                        _loggedSeed = true;
                        _logBuffer?.EnqueueInfo($"[broken-vow-claw] held={repair} queuedBefore={count} socketPose=restored armW={before:F4}->{ArmRotation(arm):F4}");
                    }
                }
                catch (Exception error) { ReportShieldClawError("seed", error); }
            }

            private static float ArmRotation(Transform joint) => joint == null ? float.NaN : Math.Abs(joint.localRotation.w);

            private RigMode ReadMode(CharacterView view, Frame frame)
            {
                if (!_moon.isActiveAndEnabled || _moon.IsSuspended || _moon.IsInPreview) return RigMode.Inactive;
                var actions = (ActionComponent*)ReadStructComponent<ActionComponent>(frame, Entity, ref _actionComponentIndex);
                if (actions == null) return RigMode.Inactive;
                bool heldRig = !ReferenceEquals(_body, null);
                bool detached = false;
                bool known = heldRig && TryReadBrokenVowShieldState(frame, Entity, out detached, out _);
                return Mode(heldRig ? Role.Executioner : Role.BulwarkShield, heldRig && _body.m_shieldDetached, known, detached,
                    actions->BaseLayerData.Id.Value, actions->ActionLayerData.Id.Value,
                    view.CurrentBaseActionLayerActionData?.Guid.Value ?? 0, view.CurrentActionLayerActionData?.Guid.Value ?? 0);
            }

            private bool EnsureCulling()
            {
                var animator = (UnityEngine.Object)ShieldCulling.Animator.GetValue(_moon);
                try
                {
                    if (ReferenceEquals(animator, null) || animator.WasCollected || animator == null)
                    {
                        Restore();
                        return false;
                    }
                    var pointer = animator.Pointer;
                    if (_culling != null && (!Active || _culling.Target.WasCollected || _culling.TargetPointer != pointer))
                    {
                        Restore();
                        if (_culling != null) return false; // Retry the previous animator before capturing another.
                    }
                    if (_culling == null)
                    {
                        // A pooled target must not inherit AlwaysAnimate as its new baseline.
                        foreach (var pending in PendingShieldRestores)
                            if (pending.TargetPointer == pointer && !pending.Target.WasCollected) return false;
                        _culling = new ShieldCulling(animator);
                    }
                }
                catch (ObjectCollectedException)
                {
                    // The wrapper can disappear between WasCollected and a native access.
                    Restore();
                    return false;
                }
                bool activating = !Active;
                _culling.Apply(ShieldCulling.Always);
                if (activating) PublishShieldRigVisibility();
                if (!_loggedActivation)
                {
                    _loggedActivation = true;
                    _logBuffer?.EnqueueInfo($"[broken-vow-claw] active: held={_body != null} originalCulling={_culling.OriginalMode} " +
                        $"visible={_moon.IsVisible} registered={_moon.IsRegisteredToManager} connected={_moon.IsConnectedToPlayableGraph}");
                }
                return true;
            }

            private void Restore()
            {
                _mode = RigMode.Inactive;
                _seed.Enter(RigMode.Inactive);
                if (_culling == null) return;
                bool wasActive = Active;
                if (_culling.TryRestore()) _culling = null;
                if (wasActive) PublishShieldRigVisibility();
            }

            internal void Release()
            {
                // The binding is gone from the visibility snapshot. Retain only the
                // animator and baseline on failure, never a pooled view or its graph.
                if (_culling != null && !_culling.TryRestore()) PendingShieldRestores.Add(_culling);
                _culling = null;
            }
        }
    }
}
