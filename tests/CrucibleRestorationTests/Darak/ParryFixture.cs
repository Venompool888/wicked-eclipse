using System;
using DarakDualBoss;
using Il2CppQuantum;

namespace Il2CppQuantum
{
    internal sealed class ActionData { internal AssetGuid Guid; }
    internal readonly record struct Damage(int Id, EntityRef HitEntity = default, ProxyGroup Proxy = default);
    internal enum DamagePayloadResponseType { Taken = 2, Blocked = 3, Parried = 4, Dodged = 5 }
    internal struct DamageResponse
    {
        internal DamagePayloadResponseType Type;
        internal EntityRef HitEntity;
        internal Il2CppPhoton.Deterministic.FP HealthLost;
    }
    internal enum HitReactionType { Ordinary, Stagger, Death }

    internal static class HitReactionResolverSystem
    {
        // The generated OpenBeta proxy derives from Il2CppSystem.ValueType,
        // so assignment shares the same boxed native reaction.
        internal sealed class HitReactionInfo
        {
            internal ActionData ActionData;
            internal int HitDirection;
            internal HitReactionType ReactionType;
            internal long KickbackScale;
            internal bool EnforceKickbackScale;
            internal EntityRef ParryingEntity;
        }

        public static void ExecuteHitReaction(Frame f, EntityRef actor, Damage damage,
            DamageResponse response, HitReactionInfo info)
        {
            if (++f.ReactionCount > 2) throw new InvalidOperationException("Recursive reaction");
            f.LastRecipient = actor;
            f.LastReaction = info;
            f.LastDamage = damage;
            f.LastResponse = response;
            f.NestedReaction?.Invoke(f, actor);
        }
    }

    internal partial class Frame
    {
        internal int ReactionCount;
        internal EntityRef LastRecipient;
        internal Damage LastDamage;
        internal DamageResponse LastResponse;
        internal HitReactionResolverSystem.HitReactionInfo LastReaction;
        internal Action<Frame, EntityRef> NestedReaction;
    }
}

namespace DarakDualBoss
{
    internal static partial class Encounter
    {
        internal static void React(Frame f, EntityRef actor, HitReactionResolverSystem.HitReactionInfo info,
            DamagePayloadResponseType response = DamagePayloadResponseType.Parried)
        {
            bool saved = DarakMod.BlindBody;
            DarakMod.BlindBody = BattlePolicy.BuiltIn.BlindBody;
            try { AfterHitReaction(f, actor, new Damage(121), new DamageResponse { Type = response }, info); }
            finally { DarakMod.BlindBody = saved; }
        }
    }
}
