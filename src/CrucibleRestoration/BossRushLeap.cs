using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static IntPtr _findCoordinator;

        private static void InstallWarrickLeap(PatchOwner harmony)
        {
            RuntimeHelpers.RunClassConstructor(typeof(AiCoordinatorSystem).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(TransformComponent).TypeHandle);
            const string lookup = "NativeMethodInfoPtr_FindCoordinatorWithAgent_Public_Static_Boolean_Frame_EntityRef_byref_ptr_AiCoordinatorComponent_0";
            var field = typeof(AiCoordinatorSystem).GetField(lookup, BindingFlags.Static | BindingFlags.NonPublic);
            if (field?.GetValue(null) is not IntPtr pointer || pointer == IntPtr.Zero ||
                sizeof(FPVector3) != 24 || sizeof(EntityRef) != 8 ||
                !LeapField<LeapAttackInstanceData>(nameof(LeapAttackInstanceData.TargetPosition), 0x30) ||
                !LeapField<LeapAttackInstanceData>(nameof(LeapAttackInstanceData.TargetPositionDirectly), 0x70) ||
                !LeapField<AiCoordinatorComponent>(nameof(AiCoordinatorComponent.StaticData), 0x60))
                throw new InvalidOperationException("Incompatible OpenBeta leap layout or coordinator lookup.");
            _findCoordinator = pointer;
            // 27653031, unique 0x3A285EC. The successful return stores all three
            // coordinates at +0x30..+0x47 before the first action update.
            PatchRequired(harmony, typeof(LeapAttackData), "Execute", new[] { typeof(Frame), typeof(EntityRef) },
                typeof(bool), postfix: nameof(PostfixWarrickLeap));
        }

        private static bool LeapField<T>(string name, int offset) where T : struct
        {
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            IntPtr klass = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (!ComponentSizeMatches(klass, Unsafe.SizeOf<T>()) || Marshal.OffsetOf<T>(name).ToInt64() != offset) return false;
            var field = IL2CPP.il2cpp_class_get_field_from_name(klass, name);
            return field != IntPtr.Zero && IL2CPP.il2cpp_field_get_offset(field) == offset + 16;
        }

        private static long CoordinatorForLeap(Frame frame, EntityRef actor)
        {
            // The generated out wrapper tries to construct a managed object on
            // AiCoordinatorComponent*. Pass a native pointer slot instead.
            AiCoordinatorComponent* component = null;
            void** args = stackalloc void*[3];
            args[0] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(frame);
            args[1] = &actor;
            args[2] = &component;
            var error = IntPtr.Zero;
            var result = IL2CPP.il2cpp_runtime_invoke(_findCoordinator, IntPtr.Zero, args, ref error);
            Il2CppException.RaiseExceptionIfNecessary(error);
            if (component == null || result == IntPtr.Zero) return 0;
            var success = IL2CPP.il2cpp_object_unbox(result);
            return success != IntPtr.Zero && *(byte*)success != 0 ? component->StaticData.Id.Value : 0;
        }

        private static LeapPoint RawPoint(FPVector3 point) => new(point.X.RawValue, point.Y.RawValue, point.Z.RawValue);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixWarrickLeap(LeapAttackData __instance, Frame __0, EntityRef __1, bool __result)
        {
            if (!__result || !_installed || __instance == null || __0 == null || !__1.IsValid) return;
            try
            {
                if (__instance.Guid.Value != BossRushLeapPolicy.Action || !IsBossRush(__0)) return;
                // This is per-entity simulation data, not a shared streaming write.
                // A predicted frame and every replay must make the same correction.
                bool repaired = RedirectLeap(__instance, __0, __1);
                if (__0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[boss-leap] frame={__0.Number} hero={__1.Index} repaired={repaired}");
            }
            catch (Exception ex) { ReportRoomError("leap", ex); }
        }

        private static bool RedirectLeap(LeapAttackData action, Frame frame, EntityRef actor)
        {
            long coordinator = CoordinatorForLeap(frame, actor);
            if (coordinator != BossRushLeapPolicy.Coordinator) return false;
            ulong* blocks = stackalloc ulong[8];
            int index = ResolveComponentIndex<TransformComponent>(ref _transformComponentIndex);
            if (!TryGetComponentSetBlocks(frame, actor, blocks) || !IsComponentBitSet(blocks, index) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<TransformComponent>.NativeClassPtr, sizeof(TransformComponent)))
                return false;
            var transform = (TransformComponent*)frame.GetPointer(actor, index, EcsAccess.Read);
            if (transform == null) return false;
            var position = transform->Position;
            var instance = action.GetOwnInstanceData<LeapAttackInstanceData>(frame, actor);
            if (instance == null || !BossRushLeapPolicy.ShouldRedirect(action.Guid.Value, coordinator,
                instance->TargetPositionDirectly, RawPoint(instance->TargetPosition), RawPoint(position))) return false;
            // Match the native non-zone-bound fallback. Preserve timing, height,
            // taunt, direction, damage and every other action field.
            instance->TargetPosition = position;
            return RawPoint(instance->TargetPosition) == RawPoint(position);
        }
    }
}
