using System;
using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppQuantum;

namespace DarakDualBoss;

// The generated ComponentSet wrapper only reserves one ulong for a fixed buffer
// of eight. Follow EchoTrialRestoration and pass native-sized scratch storage.
internal static unsafe class Components
{
    private static IntPtr _tryGetSet;
    private static int _health;
    private static int _character;
    private static int _qlistCountOffset;
    private static int _qlistStrideOffset;
    private static int _qlistItemsOffset;
    private static int _qlistCapacityOffset;
    internal static bool ProbeReady { get; private set; }

    private static class Index<T> { internal static int Value; }

    public static void Initialize()
    {
        ProbeReady = false;
        _tryGetSet = (IntPtr)typeof(Il2CppQuantum.Core.FrameBase).GetField(
            "NativeMethodInfoPtr_TryGetComponentSet_Public_Boolean_EntityRef_byref_ComponentSet_0",
            BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        if (_tryGetSet == IntPtr.Zero || Size<ComponentSet>() != 64 || sizeof(EntityRef) != 8 ||
            Size<HealthComponent>() != 80 || Offset<HealthComponent>("m_amount") != 0 ||
            Offset<HealthComponent>("m_maxAmount") != 40 ||
            Offset<HealthComponent>("m_infiniteEnabled") != 72 ||
            Offset<AiCoordinatorComponent>("_Agents_") != 64 || Offset<AiCoordinatorComponent>("StaticData") != 96)
            throw new InvalidOperationException("Unsupported OpenBeta component layouts.");
        _health = Lookup<HealthComponent>();
        Register<AiCoordinatorComponent>(sizeof(AiCoordinatorComponent));
        Register<PawnComponent>(sizeof(PawnComponent));
        Register<AiControllerComponent>(sizeof(AiControllerComponent));
        Register<ActionComponent>(sizeof(ActionComponent));
        Register<MinionComponent>(sizeof(MinionComponent));
        Register<PhysicsComponent>(sizeof(PhysicsComponent));
        Register<CharacterControllerComponent>(sizeof(CharacterControllerComponent));
        Register<NpcAttachmentComponent>(sizeof(NpcAttachmentComponent));
        Register<TransformComponent>(sizeof(TransformComponent));
        Register<HeroComponent>(sizeof(HeroComponent));
        if (Size<CharacterComponent>() != 32 ||
            Offset<CharacterComponent>("DamageReceivers") != 20 ||
            Offset<CharacterComponent>("AreDamageReceiversDisabled") != 25 ||
            Offset<DamageReceiverComponent>("CanBeTargetLocked") != 12)
            throw new InvalidOperationException("Unsupported Darak damage receiver layouts.");
        int qlistItemsOffset = Offset<Il2CppQuantum.Collections.QListInternal>("_items");
        int qbufLengthOffset = Offset<Il2CppQuantum.Collections.QBuffer>("Length");
        int qbufStrideOffset = Offset<Il2CppQuantum.Collections.QBuffer>("Stride");
        int qbufPtrOffset = Offset<Il2CppQuantum.Collections.QBuffer>("Ptr");
        _qlistCountOffset = Offset<Il2CppQuantum.Collections.QListInternal>("_count");
        if (_qlistCountOffset < 0 || qlistItemsOffset < 0 || qbufLengthOffset < 0 || qbufStrideOffset < 0 || qbufPtrOffset < 0)
            throw new InvalidOperationException("Unsupported QListInternal layout.");
        _qlistCapacityOffset = qlistItemsOffset + qbufLengthOffset;
        _qlistStrideOffset = qlistItemsOffset + qbufStrideOffset;
        _qlistItemsOffset = qlistItemsOffset + qbufPtrOffset;
        _character = Lookup<CharacterComponent>();
        Register<DamageReceiverComponent>(sizeof(DamageReceiverComponent));
        Register<PhysicsFlagsComponent>(sizeof(PhysicsFlagsComponent));
        if (DarakMod.UseUnbound)
        {
            if (Offset<ActionComponent>("CurrentExecutionRequestId") != 736 || Offset<ActionComponent>("ActionCtx") != 0 ||
                Offset<ActionRuntime>("Time") != 592 || Offset<ActionRuntime>("SpeedScalar") != 568 ||
                Offset<CharacterControllerComponent>("PositionDeltaBetweenFrames") != 160)
                throw new InvalidOperationException("Unsupported Darak combat layouts.");
            Register<EntityInstanceData128Component>(sizeof(UnboundPolicy.State));
            Register<EntityInstanceDataTypeComponent>(4);
            if (DarakMod.BlindBody)
            {
                if (Offset<ActionRuntime>("Target") != 544 || Offset<ActionRuntime>("TargetPosition") != 320 ||
                    Offset<ActionRuntime>("Direction") != 376 || Offset<ActionRuntime>("InputDirection") != 400 ||
                    Offset<ActionRuntime>("AimRef") != 520 || Offset<ActionRuntime>("WasParried") != 657 ||
                    Offset<ActionRuntime>("RootMotionScale") != 448 ||
                    Offset<ActionComponent>("BlockActionExecution") != 786 ||
                    Offset<ActionComponent>("ExclusiveLayerMask") != 784 ||
                    Size<DamageTotemEntityInstanceData>() != sizeof(DamageTotemEntityInstanceData))
                    throw new InvalidOperationException("Unsupported Darak blind combat layouts.");
                Register<CascadeInstanceComponent>(sizeof(CascadeInstanceComponent));
                if (Offset<CascadeInstanceComponent>("Data") != 328)
                    throw new InvalidOperationException("Unexpected CascadeInstanceComponent layout.");
            }
        }
        if (DarakMod.BlindBody)
            Register<ProjectileComponent>(sizeof(ProjectileComponent));
        if (DarakMod.Diagnostics)
        {
            try
            {
                if (!DarakMod.BlindBody) Register<ProjectileComponent>(sizeof(ProjectileComponent));
                Register<OrbitingProjectileComponent>(sizeof(OrbitingProjectileComponent));
                ProbeReady = true;
            }
            catch (Exception error) { DarakMod.Report("proj-probe-layout", error); }
        }
    }

    private static int Size<T>()
    {
        var type = Il2CppClassPointerStore<T>.NativeClassPtr;
        uint alignment = 0;
        return type != IntPtr.Zero && IL2CPP.il2cpp_class_is_valuetype(type)
            ? IL2CPP.il2cpp_class_value_size(type, ref alignment) : -1;
    }

    private static int Offset<T>(string field)
    {
        IntPtr info = IL2CPP.il2cpp_class_get_field_from_name(Il2CppClassPointerStore<T>.NativeClassPtr, field);
        return info == IntPtr.Zero ? -1 : (int)IL2CPP.il2cpp_field_get_offset(info) - 2 * IntPtr.Size;
    }

    private static int Lookup<T>()
    {
        if (ComponentTypeId._reverseLookup.TryGetValue(Il2CppType.Of<T>(), out int index) && index > 0 && index < 512)
            return index;
        throw new InvalidOperationException("Missing component " + typeof(T).Name);
    }

    private static void Register<T>(int expected)
    {
        if (Size<T>() != expected) throw new InvalidOperationException("Unexpected component size " + typeof(T).Name);
        Index<T>.Value = Lookup<T>();
    }

    private static bool TrySetBits(Frame frame, EntityRef entity, ulong* bits)
    {
        void** args = stackalloc void*[2];
        args[0] = &entity;
        args[1] = bits;
        IntPtr error = IntPtr.Zero;
        var found = IL2CPP.il2cpp_runtime_invoke(_tryGetSet, frame.Pointer, args, ref error);
        Il2CppException.RaiseExceptionIfNecessary(error);
        return found != IntPtr.Zero && *(byte*)IL2CPP.il2cpp_object_unbox(found) != 0;
    }

    private static bool Has(ulong* bits, int index) => (bits[index >> 6] & (1UL << (index & 63))) != 0;

    private static void* Find(Frame frame, EntityRef entity, int index, EcsAccess access)
    {
        if (entity.Raw == 0 || index == 0 || frame == null) return null;
        ulong* bits = stackalloc ulong[8];
        if (!TrySetBits(frame, entity, bits) || !Has(bits, index)) return null;
        return frame.GetPointer(entity, index, access);
    }

    // Controller lifetime == encounter agent lifetime. As in EchoBags, use only
    // an unoccupied, untyped instance block and check ownership on every read.
    internal static UnboundPolicy.State* CombatState(Frame frame, EntityRef entity, EcsAccess access,
        UnboundPolicy.State* initial = null)
    {
        var pawn = (PawnComponent*)Get<PawnComponent>(frame, entity);
        if (pawn == null || pawn->ControllerRef.Raw == 0) return null;
        var controller = pawn->ControllerRef;
        int index = Index<EntityInstanceData128Component>.Value;
        ulong* bits = stackalloc ulong[8];
        if (index == 0 || !TrySetBits(frame, controller, bits) || !Has(bits, Index<AiControllerComponent>.Value) ||
            Has(bits, Index<EntityInstanceDataTypeComponent>.Value)) return null;
        if (!Has(bits, index))
        {
            if (initial == null || access != EcsAccess.Write || !initial->OwnedBy(entity.Raw) ||
                initial->Partner == 0 || initial->Partner == entity.Raw) return null;
            if (frame.Set(controller, index, initial) != SetResult.ComponentAdded) return null;
        }
        var data = (UnboundPolicy.State*)frame.GetPointer(controller, index, access);
        return data != null && data->OwnedBy(entity.Raw) ? data : null;
    }

    internal static bool TryReadPair(Frame f, EntityRef body, EntityRef head, out bool plague,
        out long timestamp, out bool promoted)
    {
        plague = promoted = false;
        timestamp = -1;
        if (!Encounter.IsHead(f, head)) return false;
        var npc = (NpcAttachmentComponent*)Get<NpcAttachmentComponent>(f, body);
        if (npc == null || npc->NpcData.m_index <= 0) return false;
        var id = npc->NpcData.Get(f)?.Guid.Value;
        if (id is not (SessionPolicy.NormalNpc or SessionPolicy.PlagueNpc)) return false;
        plague = id == SessionPolicy.PlagueNpc;
        var minion = (MinionComponent*)Get<MinionComponent>(f, head);
        if (minion != null) timestamp = minion->SpawnTimestamp.RawValue;
        var cc = (CharacterControllerComponent*)Get<CharacterControllerComponent>(f, head);
        promoted = cc != null && cc->Data.Id.Value == BattleAssets.CombatController;
        return true;
    }

    internal static void* Get<T>(Frame frame, EntityRef entity, EcsAccess access = EcsAccess.Read) =>
        Find(frame, entity, Index<T>.Value, access);

    internal static byte* Character(Frame frame, EntityRef entity, EcsAccess access = EcsAccess.Read) =>
        (byte*)Find(frame, entity, _character, access);

    internal static bool TryReadDamageReceiverList(Frame frame, byte* character, out EntityRef* items, out int count)
    {
        items = null;
        count = 0;
        if (frame == null || character == null) return false;
        int listOffset = *(int*)(character + 20);
        if (listOffset == 0) return true;
        if (listOffset < 0 || (listOffset & 3) != 0) return false;
        byte* header = (byte*)(IntPtr)frame.ResolveList(new Ptr(listOffset));
        if (header == null) return false;
        int n = *(int*)(header + _qlistCountOffset);
        int capacity = *(int*)(header + _qlistCapacityOffset);
        int stride = *(int*)(header + _qlistStrideOffset);
        int bufOffset = *(int*)(header + _qlistItemsOffset);
        if (n < 0 || n > 64 || capacity < 0 || n > capacity) return false;
        if (n == 0) return true;
        if (stride != sizeof(EntityRef) || bufOffset <= 0 || (bufOffset & 3) != 0) return false;
        var heap = frame.Heap;
        if (heap == null) return false;
        items = (EntityRef*)heap.Void(new Ptr(bufOffset));
        if (items == null) return false;
        count = n;
        return true;
    }

    internal static bool Alive(Frame frame, EntityRef entity)
    {
        // HealthComponent is boxed by interop. Read only the verified native
        // fixed-point amount and one-byte infinite flag, never a managed bool*.
        byte* hp = (byte*)Find(frame, entity, _health, EcsAccess.Read);
        return hp != null && (hp[72] != 0 || *(long*)hp > 0);
    }

    internal static bool IsHalfHealthOrBelow(Frame frame, EntityRef entity)
    {
        // Compare verified native fixed-point m_amount (0) and m_maxAmount (40)
        // directly to avoid float drift and StatsComponent.GetStat recursion.
        byte* hp = (byte*)Find(frame, entity, _health, EcsAccess.Read);
        if (hp == null) return false;
        return UnboundPolicy.IsHalfHealthOrBelow(*(long*)hp, *(long*)(hp + 40), hp[72] != 0);
    }

    internal static int HealthPercent(Frame frame, EntityRef entity)
    {
        byte* hp = (byte*)Find(frame, entity, _health, EcsAccess.Read);
        if (hp == null) return -1;
        if (hp[72] != 0) return 100;
        long cur = *(long*)hp;
        long max = *(long*)(hp + 40);
        if (max <= 0) return -1;
        if (cur <= 0) return 0;
        return (int)Math.Clamp((cur * 100L + max / 2) / max, 0, 100);
    }

    internal static int SafeStaggerPercent(Frame frame, EntityRef entity)
    {
        try { return (int)MathF.Round(StaggerFraction(frame, entity) * 100f); }
        catch { return -1; }
    }

    internal static float DistanceMeters(Frame frame, EntityRef a, EntityRef b)
    {
        if (!a.IsValid || !b.IsValid) return -1f;
        var ta = (TransformComponent*)Get<TransformComponent>(frame, a);
        var tb = (TransformComponent*)Get<TransformComponent>(frame, b);
        if (ta == null || tb == null) return -1f;
        long dx = tb->RawPosition.X.RawValue - ta->RawPosition.X.RawValue;
        long dz = tb->RawPosition.Z.RawValue - ta->RawPosition.Z.RawValue;
        return new UnboundPolicy.Plane(dx, dz).Length / 65536f;
    }

    internal static bool IsDarakCombatant(Frame frame, EntityRef entity)
    {
        if (!BattleAssets.Ready(frame)) return false;
        var npc = (NpcAttachmentComponent*)Get<NpcAttachmentComponent>(frame, entity);
        return npc != null && npc->NpcData.m_index > 0 &&
            npc->NpcData.Get(frame)?.Guid.Value is SessionPolicy.HeadNpc or SessionPolicy.PlagueHeadNpc
                or SessionPolicy.NormalNpc or SessionPolicy.PlagueNpc;
    }

    // Use a boxed copy for the native Ratio getter, leaving the simulation's health untouched.
    internal static float HealthFraction(Frame frame, EntityRef entity)
    {
        var hp = Find(frame, entity, _health, EcsAccess.Read);
        if (hp == null) return -1f;
        var boxed = IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<HealthComponent>.NativeClassPtr, (IntPtr)hp);
        return boxed == IntPtr.Zero ? -1f : Math.Clamp(new HealthComponent(boxed).Ratio.AsFloat, 0f, 1f);
    }

    internal static float StaggerFraction(Frame frame, EntityRef entity)
    {
        // Optional HUD reads must never prevent the gameplay assets from registering.
        if (Index<PoiseComponent>.Value == 0) Register<PoiseComponent>(sizeof(PoiseComponent));
        var poise = (PoiseComponent*)Get<PoiseComponent>(frame, entity);
        float ratio = poise == null ? 0f : poise->GetStaggerFrac().AsFloat;
        return float.IsFinite(ratio) ? Math.Clamp(ratio, 0f, 1f) : 0f;
    }

    internal static AiControllerComponent* Ai(Frame frame, EntityRef entity, EcsAccess access)
    {
        var pawn = (PawnComponent*)Get<PawnComponent>(frame, entity);
        return pawn == null ? null : (AiControllerComponent*)Get<AiControllerComponent>(frame, pawn->ControllerRef, access);
    }
}
