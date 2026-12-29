// Only the proxy and device fields consumed by BlindDamage.Resolved. The
// component table belongs to the current frame, including on a cold replay.
using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static Il2CppQuantum.ProxyTypeFlags;

namespace Il2CppQuantum
{
    [Flags] internal enum ProxyTypeFlags { Hero = 1, Enemy = 2, Weapon = 4, Projectile = 8, Cascade = 16 }
    [Flags] internal enum AnonymousProxyTypeFlags { StatusEffect = 16 }

    internal readonly record struct TestProxy(EntityRef Entity, ProxyTypeFlags Type);
    internal readonly record struct ProxyGroup(TestProxy First, TestProxy Second = default,
        EntityRef Stats = default, AnonymousProxyTypeFlags m_anonymousProxies = default)
    {
        internal ProxyTypeFlags m_typeFlags => First.Type | Second.Type;
        internal TestProxy[] GetProxies() => new[] { First, Second };

        internal bool TryGetStatsProxy(out EntityRef stats)
        {
            stats = Stats;
            return stats.IsValid;
        }

        internal bool TryGetProxyOfType(ProxyTypeFlags type, out EntityRef entity, out int item)
        {
            item = 0;
            entity = (First.Type & type) != 0 ? First.Entity :
                (Second.Type & type) != 0 ? Second.Entity : default;
            return entity.IsValid;
        }
    }

    internal struct ProjectileComponent { internal ProxyGroup Proxy; }
    internal struct CascadeInstanceComponent
    {
        internal ControllerRef Data;
        internal FP Duration;
        internal EntityRef Caster;
    }

    internal struct EntityInstanceDataTypeComponent { internal int TypeId; }
    [StructLayout(LayoutKind.Sequential, Size = 24)]
    internal struct DamageTotemEntityInstanceData { internal EntityRef SpawnerRef; }
    [StructLayout(LayoutKind.Sequential, Size = 128)]
    internal struct EntityInstanceData128Component { internal DamageTotemEntityInstanceData Totem; }

    internal static class EntityInstanceDataHelper
    {
        internal const int Spike = 1;
        internal static NativeType GetTypeFromId(int id) => id switch
        {
            Spike => Il2CppType.Of<DamageTotemEntityInstanceData>(),
            2 => Il2CppType.Of<ProjectileComponent>(),
            _ => null
        };
    }

    internal struct DamageSource
    {
        internal NpcAttachmentComponent Npc;
        internal ProjectileComponent Shot;
        internal CascadeInstanceComponent Area;
        internal EntityInstanceDataTypeComponent Tag;
        internal EntityInstanceData128Component Block;
        internal bool HasShot, HasArea, HasBlock;
    }

    internal unsafe partial class Frame
    {
        internal DamageSource* DamageSources;
    }
}

namespace DarakDualBoss
{
    internal static unsafe class DamageInputs
    {
        internal static void Attach(Frame f, DamageSource* devices)
        {
            new Span<DamageSource>(devices, 16).Clear();
            f.DamageSources = devices;
            devices[11].Npc.NpcData.m_index = f.Plague ? BattleAssets.PlagueIndex : BattleAssets.BodyIndex;
            if (f.Number >= f.NpcReady) devices[12].Npc.NpcData.m_index = BattleAssets.HeadAttachment(f);
        }

        internal static ProxyGroup Via(Frame f, int owner, string source)
        {
            var origin = new TestProxy(new((ulong)owner), owner <= 3 ? Hero : Enemy);
            var devices = f.DamageSources;
            switch (source)
            {
                case "direct": return new(origin);
                case "stats": return new(default, Stats: origin.Entity);
                case "shot":
                    devices[5].HasShot = true;
                    devices[5].Shot.Proxy = new(origin);
                    return new(new(new(5), Projectile));
                case "ring":
                    devices[6].HasArea = true;
                    devices[6].Area.Caster = origin.Entity;
                    devices[6].Area.Data.Id = new(SessionPolicy.Ring);
                    return new(new(new(6), Cascade));
                case "spike":
                    devices[7].HasBlock = true;
                    devices[7].Tag.TypeId = EntityInstanceDataHelper.Spike;
                    devices[7].Block.Totem.SpawnerRef = origin.Entity;
                    return new(new(new(7), 0));
                default: throw new ArgumentOutOfRangeException(nameof(source));
            }
        }

        internal static void Resolve(Frame f, EntityRef victim, ProxyGroup proxy,
            DamagePayloadResponseType response = DamagePayloadResponseType.Taken,
            long lost = UnboundPolicy.One, EntityRef resolved = default) =>
            BlindDamage.Resolved(f, new Damage(1, victim, proxy), new DamageResponse
                { Type = response, HealthLost = new(lost), HitEntity = resolved });
    }

    internal static partial class BattleAssets
    {
        internal const int HeadIndex = 1, BodyIndex = 3, PlagueIndex = 4, PlagueHeadIndex = 5;
        internal static readonly DarakNpcIndices Npcs = new(BodyIndex, HeadIndex, PlagueIndex, PlagueHeadIndex);
        internal static bool IsPrivateNpc(int index, out bool head) => Npcs.Identify(index, out head, out _);
        internal static unsafe int HeadAttachment(Frame f) => f.Foreign ? 2 :
            f.Data != null && f.Data->SpawnedHeadIndex != 0 ? f.Data->SpawnedHeadIndex :
            f.Plague ? PlagueHeadIndex : HeadIndex;
    }

    internal static unsafe partial class Components
    {
        private static bool TryDevice<T>(Frame f, EntityRef e, out void* result)
        {
            result = null;
            if (!e.IsValid || e.Raw >= 16) return true;
            var source = f.DamageSources + e.Raw;
            if (typeof(T) == typeof(NpcAttachmentComponent))
                result = source->Npc.NpcData.m_index > 0 ? &source->Npc : null;
            else if (typeof(T) == typeof(ProjectileComponent))
                result = source->HasShot ? &source->Shot : null;
            else if (typeof(T) == typeof(CascadeInstanceComponent))
                result = source->HasArea ? &source->Area : null;
            else if (typeof(T) == typeof(EntityInstanceDataTypeComponent))
                result = source->Tag.TypeId != 0 ? &source->Tag : null;
            else if (typeof(T) == typeof(EntityInstanceData128Component))
                result = source->HasBlock ? &source->Block : null;
            else return false;
            return true;
        }
    }
}
