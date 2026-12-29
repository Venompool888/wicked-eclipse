using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using CrucibleRestoration.Diagnostics;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    /// <summary>
    /// Runtime in-memory cap lift for Quantum.ModifierSystem.AddModifier (9-arg),
    /// raising the hero modifier cap from 81 to 4096 inside a single 1 MiB
    /// PageBasedHeap buddy block (<= 2 MiB segment ceiling) while leaving initial
    /// allocation at 81 for <=81 vanilla parity and lazy doubling above 81.
    /// </summary>
    internal static unsafe class ModifierCapPatch
    {
        private const uint PageExecuteReadWrite = 0x40;

        [StructLayout(LayoutKind.Sequential)]
        private struct RuntimeFunction
        {
            public uint BeginAddress;
            public uint EndAddress;
            public uint UnwindInfoAddress;
        }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr RtlLookupFunctionEntry(ulong controlPc, out ulong imageBase, IntPtr historyTable);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr lpAddress, UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern bool FlushInstructionCache(IntPtr hProcess, IntPtr lpBaseAddress, UIntPtr dwSize);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr GetCurrentProcess();

        private static readonly object Gate = new();
        private static readonly ModifierCapPolicy.PatchOwnershipState PatchState = new();
        private static IntPtr _patchedImmAddress;
        private static int _activeCap;

        // Zero is unknown. Never substitute 81 for a failed layout check.
        internal static int ActiveCap => Volatile.Read(ref _activeCap);
        internal static string LimitLabel => ActiveCap > 0 ? ActiveCap.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown";

        internal static bool TryLookupFunctionEntry(
            ulong fnAddr,
            ulong gaStart,
            ulong gaEnd,
            out ulong imageBase,
            out ulong fnStart,
            out ulong fnEnd,
            out string error)
        {
            imageBase = 0;
            fnStart = 0;
            fnEnd = 0;
            error = string.Empty;

            if (fnAddr < gaStart || fnAddr >= gaEnd)
            {
                error = "entry-range";
                return false;
            }

            IntPtr pdataEntry = RtlLookupFunctionEntry(fnAddr, out imageBase, IntPtr.Zero);
            if (pdataEntry == IntPtr.Zero || imageBase != gaStart)
            {
                error = "pdata-entry";
                return false;
            }

            RuntimeFunction rf = *(RuntimeFunction*)pdataEntry;
            fnStart = imageBase + rf.BeginAddress;
            fnEnd = imageBase + rf.EndAddress;
            if (fnStart > fnAddr || fnAddr >= fnEnd || fnEnd > gaEnd)
            {
                error = "pdata-bounds";
                return false;
            }

            return true;
        }

        internal static int? Install(EchoTrialConfig config, DiagnosticLogBuffer logBuffer)
        {
            int targetCap = ModifierCapPolicy.NormalizeCap(config?.HeroModifierCap ?? ModifierCapPolicy.VanillaCap);
            lock (Gate)
            {
                if (_patchedImmAddress != IntPtr.Zero || PatchState.HasPendingObligation)
                    throw new InvalidOperationException("previous modifier limit restoration pending");
                Volatile.Write(ref _activeCap, 0);

                IntPtr immAddr;
                int fnLen;
                ulong fnRva;
                string detail;
                try
                {
                    if (!ModifierSnapshot.Supported())
                        throw new InvalidOperationException("modifier-snapshot-layout");

                    if (!EchoTrialHooks.TryGetGameAssemblyRange(out ulong gaStart, out ulong gaEnd))
                        throw new InvalidOperationException("game-assembly-range");

                    MethodInfo target = ResolveAddModifierMethod();
                    FieldInfo methodInfoField = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(target);
                    if (methodInfoField?.GetValue(null) is not IntPtr methodInfoPtr || methodInfoPtr == IntPtr.Zero)
                        throw new MissingFieldException(typeof(ModifierSystem).FullName, "AddModifier(9) MethodInfo");

                    IntPtr fnPtr = Marshal.ReadIntPtr(methodInfoPtr);
                    ulong fnAddr = (ulong)fnPtr.ToInt64();
                    if (!TryLookupFunctionEntry(fnAddr, gaStart, gaEnd, out _, out ulong fnStart, out ulong fnEnd, out string pdataError))
                        throw new InvalidOperationException(pdataError);

                    ulong fnLenU = fnEnd - fnStart;
                    if (fnLenU < ModifierCapPolicy.MinFunctionLength || fnLenU > ModifierCapPolicy.MaxFunctionLength)
                        throw new InvalidOperationException($"pdata-size({fnLenU})");

                    fnLen = (int)fnLenU;
                    fnRva = fnAddr - gaStart;
                    var buffer = new byte[fnLen];
                    new ReadOnlySpan<byte>((void*)fnStart, fnLen).CopyTo(buffer);

                    int scanCap = targetCap <= ModifierCapPolicy.VanillaCap
                        ? ModifierCapPolicy.DefaultRaisedCap
                        : targetCap;
                    if (!ModifierCapPolicy.TryFindPatchSite(buffer, scanCap, out int immOffset, out detail))
                        throw new InvalidOperationException(detail);

                    immAddr = (IntPtr)(long)(fnStart + (ulong)immOffset);
                    if (Marshal.ReadInt32(immAddr) != ModifierCapPolicy.VanillaCap)
                        throw new InvalidOperationException("unexpected-imm");
                }
                catch (Exception ex)
                {
                    logBuffer?.EnqueueWarning($"[modcap] skipped ({ex.GetType().Name}: {ex.Message}); limit unverified");
                    return null;
                }

                if (targetCap <= ModifierCapPolicy.VanillaCap)
                {
                    Volatile.Write(ref _activeCap, ModifierCapPolicy.VanillaCap);
                    logBuffer?.EnqueueInfo(
                        $"[modcap] hero modifier cap verified at vanilla {ModifierCapPolicy.VanillaCap} " +
                        $"rva=0x{fnRva:X} fnLen={fnLen} ({detail})");
                    return ModifierCapPolicy.VanillaCap;
                }

                // Do not treat an uncertain write as a preflight failure. Let
                // the installation unwind if the original cannot be confirmed.
                _patchedImmAddress = immAddr;
                int active = PatchState.ApplyVerifiedCap(
                    targetCap,
                    () => Marshal.ReadInt32(immAddr),
                    (uint newProtect, out uint oldProtect) => VirtualProtect(immAddr, (UIntPtr)4, newProtect, out oldProtect),
                    value => Marshal.WriteInt32(immAddr, value),
                    () => FlushInstructionCache(GetCurrentProcess(), immAddr, (UIntPtr)4),
                    PageExecuteReadWrite);

                Volatile.Write(ref _activeCap, active);
                if (active != targetCap)
                {
                    if (!PatchState.HasPendingObligation)
                        _patchedImmAddress = IntPtr.Zero;
                    logBuffer?.EnqueueWarning($"[modcap] installation failed, verified original limit={active}");
                    return active;
                }
                logBuffer?.EnqueueInfo(
                    $"[modcap] raised hero modifier cap {ModifierCapPolicy.VanillaCap} -> {targetCap} " +
                    $"rva=0x{fnRva:X} fnLen={fnLen} ({detail})");
                return active;
            }
        }

        internal static void Uninstall(DiagnosticLogBuffer logBuffer)
        {
            lock (Gate)
            {
                if (_patchedImmAddress == IntPtr.Zero && !PatchState.HasPendingObligation)
                    return;
                Volatile.Write(ref _activeCap, 0);
                try
                {
                    IntPtr immAddr = _patchedImmAddress;
                    if (immAddr == IntPtr.Zero)
                        throw new InvalidOperationException("missing modifier limit address");

                    if (!PatchState.TryRestore(
                            () => Marshal.ReadInt32(immAddr),
                            (uint newProtect, out uint oldProtect) => VirtualProtect(immAddr, (UIntPtr)4, newProtect, out oldProtect),
                            value => Marshal.WriteInt32(immAddr, value),
                            () => FlushInstructionCache(GetCurrentProcess(), immAddr, (UIntPtr)4),
                            PageExecuteReadWrite))
                        throw new InvalidOperationException("modifier limit changed or restore failed");

                    _patchedImmAddress = IntPtr.Zero;
                    Volatile.Write(ref _activeCap, ModifierCapPolicy.VanillaCap);
                }
                catch (Exception error)
                {
                    logBuffer?.EnqueueError($"[modcap] original limit not confirmed ({error.GetType().Name}); restart before playing.");
                }
            }
        }

        private static MethodInfo ResolveAddModifierMethod()
        {
            var owner = typeof(ModifierSystem);
            RuntimeHelpers.RunClassConstructor(owner.TypeHandle);

            var expected = new[]
            {
                typeof(Frame),
                typeof(EntityRef),
                typeof(ItemRef),
                typeof(AssetRefModifierData),
                typeof(ProxyGroup),
                typeof(ScalingMeta),
                typeof(bool).MakeByRefType(),
                typeof(FP),
                typeof(bool),
            };

            MethodInfo target = owner.GetMethod(
                "AddModifier",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                expected,
                null);

            if (target == null || target.ReturnType != typeof(ModifierInstance*) || target.ContainsGenericParameters)
            {
                throw new MissingMethodException(owner.FullName, "AddModifier(9)");
            }

            return target;
        }
    }

    internal static unsafe partial class EchoTrialHooks
    {
        private static HookCircuitBreaker _modifierRecoveryBreaker;
        private static bool _modifierRecoveryReady;
        private static int _classComponentIndex = -1;

        private static void InstallModifierRecovery(HarmonyLib.Harmony harmony)
        {
            try
            {
                if (!VerifyClassTraitRecoveryLayout())
                    throw new InvalidOperationException("class-trait-layout");

                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonAPI),
                    "RestoreCharacterFromInfiniteDungeonState",
                    new[] { typeof(Frame), typeof(RuntimeCharacterReference) },
                    typeof(void),
                    prefix: nameof(PrefixRestoreCharacterModifiers),
                    postfix: nameof(PostfixRestoreCharacterModifiers));
            }
            catch (Exception ex)
            {
                _modifierRecoveryReady = false;
                _logBuffer?.EnqueueWarning($"[modcap] post-run recovery disabled ({ex.GetType().Name}: {ex.Message})");
                return;
            }
            _modifierRecoveryReady = true;
            _logBuffer?.EnqueueInfo("[modcap] post-run trait/equipment recovery ready");
        }

        private static bool VerifyClassTraitRecoveryLayout()
        {
            if (!ModifierSnapshot.Supported()) return false;
            int traitElementSize = sizeof(AssetRefCharacterClassTraitData);
            if (traitElementSize != 8) return false;

            RuntimeHelpers.RunClassConstructor(typeof(ClassComponent).TypeHandle);
            IntPtr klass = Il2CppClassPointerStore<ClassComponent>.NativeClassPtr;
            if (klass == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(klass)) return false;

            uint alignment = 0;
            int valueSize = IL2CPP.il2cpp_class_value_size(klass, ref alignment);

            IntPtr traitsField = IL2CPP.il2cpp_class_get_field_from_name(klass, "_Traits_");
            if (traitsField == IntPtr.Zero) return false;
            int traitsOffset = checked((int)IL2CPP.il2cpp_field_get_offset(traitsField) - 2 * IntPtr.Size);

            IntPtr traitsType = IL2CPP.il2cpp_field_get_type(traitsField);
            if (traitsType == IntPtr.Zero) return false;
            IntPtr traitsKlass = IL2CPP.il2cpp_class_from_type(traitsType);
            if (traitsKlass == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(traitsKlass)) return false;
            uint traitsAlignment = 0;
            int traitsBufferSize = IL2CPP.il2cpp_class_value_size(traitsKlass, ref traitsAlignment);

            IntPtr attributeField = IL2CPP.il2cpp_class_get_field_from_name(klass, "Attribute");
            if (attributeField == IntPtr.Zero) return false;
            int attributeOffset = checked((int)IL2CPP.il2cpp_field_get_offset(attributeField) - 2 * IntPtr.Size);

            return ModifierCapPolicy.IsClassTraitLayoutValid(
                valueSize, traitsOffset, traitsBufferSize, attributeOffset, traitElementSize);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixRestoreCharacterModifiers(
            Frame __0,
            RuntimeCharacterReference __1,
            out int __state)
        {
            __state = -1;
            if (!_installed || !_modifierRecoveryReady || _modifierRecoveryBreaker == null)
                return;
            try
            {
                if (__0 == null || !__1.IsValid) return;
                var policy = Resolve(__0);
                if (!policy.CanApplyCore(_modifierRecoveryBreaker.CanExecute)) return;

                EntityRef hero = RuntimeCharacterDataAPI.GetCharacterHero(__0, __1);
                if (!hero.IsValid || !HeroComponentExtension.IsHero(hero, __0)) return;

                if (ModifierSnapshot.TryList(__0, hero, out _, out int count, ModifierCapPatch.ActiveCap))
                {
                    __state = count;
                }
            }
            catch (Exception ex)
            {
                RecordHookFailure(_modifierRecoveryBreaker, ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixRestoreCharacterModifiers(
            Frame __0,
            RuntimeCharacterReference __1,
            int __state)
        {
            if (!_installed || !_modifierRecoveryReady || _modifierRecoveryBreaker == null)
                return;
            try
            {
                if (__0 == null || !__1.IsValid) return;
                var policy = Resolve(__0);
                if (!policy.CanApplyCore(_modifierRecoveryBreaker.CanExecute)) return;

                EntityRef hero = RuntimeCharacterDataAPI.GetCharacterHero(__0, __1);
                if (!hero.IsValid || !HeroComponentExtension.IsHero(hero, __0)) return;

                int activeCap = ModifierCapPatch.ActiveCap;
                int postCount = -1;
                int missingTraits = 0;
                if (ModifierSnapshot.TryList(__0, hero, out ModifierInstance* first, out int count, activeCap))
                {
                    postCount = count;
                    missingTraits = CountMissingClassTraits(__0, hero, first, count);
                }

                if (!ModifierCapPolicy.ShouldRecoverOnExit(
                        __state, activeCap, missingTraits, out bool refreshTraits, out bool refreshEquip))
                {
                    return;
                }

                if (refreshTraits)
                {
                    ModifierSystem.RefreshClassTraits(__0, hero);
                }
                if (refreshEquip)
                {
                    ModifierSystem.RefreshModifiersForEquipment(__0, hero, default);
                }

                if (__0.IsVerified)
                {
                    _logBuffer?.EnqueueInfo(
                        $"[modcap] post-run recovery frame={__0.Number} hero={hero.Index} " +
                        $"preCount={__state} postCount={postCount} cap={activeCap} " +
                        $"missingTraits={missingTraits} refreshedTraits={refreshTraits} refreshedEquip={refreshEquip}");
                }
            }
            catch (Exception ex)
            {
                RecordHookFailure(_modifierRecoveryBreaker, ex);
            }
        }

        private static int CountMissingClassTraits(Frame frame, EntityRef hero, ModifierInstance* first, int count)
        {
            int classIndex = ResolveComponentIndex<ClassComponent>(ref _classComponentIndex);
            ulong* blocks = stackalloc ulong[8];
            if (classIndex < 0 || !TryGetComponentSetBlocks(frame, hero, blocks) ||
                !IsComponentBitSet(blocks, classIndex))
            {
                return 0;
            }

            byte* classPtr = (byte*)frame.GetPointer(hero, classIndex, EcsAccess.Read);
            if (classPtr == null) return 0;

            IResourceManager manager = frame.Context?.ResourceManager;
            if (manager == null) return 0;

            var traits = (AssetRefCharacterClassTraitData*)(classPtr + ModifierCapPolicy.ClassComponentTraitsOffset);
            int missing = 0;
            for (int slot = 0; slot < ModifierCapPolicy.ClassTraitSlotCount; slot++)
            {
                long traitGuid = traits[slot].Id.Value;
                if (traitGuid == 0) continue;

                CharacterClassTraitData traitData = manager.GetAsset((AssetGuid)traitGuid)?.TryCast<CharacterClassTraitData>();
                long expectedModGuid = traitData == null ? 0 : traitData.Modifier.Id.Value;
                if (expectedModGuid == 0) continue;

                bool found = false;
                if (first != null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if ((first[i].proxy.m_anonymousProxies & AnonymousProxyTypeFlags.ClassTrait) != 0 &&
                            first[i].Modifier.Id.Value == expectedModGuid)
                        {
                            found = true;
                            break;
                        }
                    }
                }

                if (!found) missing++;
            }

            return missing;
        }
    }
}
