// Engine-facing data for the exact same CombatTargets.cs used in the plugin.
// The stack allocation and the order of the roster belong to one simulated frame.
using System;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Il2CppQuantum
{
    internal readonly record struct RuntimeCharacterReference(int Raw)
    {
        public bool IsValid => Raw > 0;
    }

    internal readonly record struct PlayerRef(int Index)
    {
        public bool IsValid => Index > 0;
    }

    internal struct HeroComponent
    {
        public RuntimeCharacterReference CharacterReference;
        public bool IsRespawning, IsBeingResurrected;
    }

    internal struct TransformComponent
    {
        public FPVector3 RawPosition;
        public FPVector3 Forward { get; set; }
    }

    internal struct AiControllerComponent
    {
        public AiFlags Flags;
        public EntityRef AttackTargetRef;
        public int Writes;
        public int CombatActionAllowedFrame { get; set; }
        public void SetAttackTarget(Frame f, EntityRef target) { AttackTargetRef = target; Writes++; }
        public void UnsetAttackTarget(Frame f) { AttackTargetRef = default; Writes++; }
    }

    internal struct CombatActor
    {
        public bool Alive, Teleporting, NoTransform;
        public bool Rolling { get; set; }
        public bool Sprinting { get; set; }
        public ActionComponent Action;
        public CharacterControllerComponent Controller;
        public int Battle;
        public HeroComponent Hero;
        public TransformComponent Transform;
        public AiControllerComponent Ai;
    }

    internal unsafe partial class Frame
    {
        public CombatActor* Actors;
        public int[] Order = { 1, 2, 3 };
        public int[] Engaged = { 1, 2, 3 };
        public bool TryGetPlayerRef(EntityRef hero, out PlayerRef player)
        {
            player = new((int)hero.Raw);
            return player.IsValid && player.Index != MissingPlayer;
        }

        public EntityRef GetPlayerHero(PlayerRef player) =>
            player.Index == MismatchedPlayer ? default : new((ulong)player.Index);
    }

    internal readonly record struct CharacterMask(int[] Order)
    {
        public int Count() => Order.Length;
        public bool Has(RuntimeCharacterReference c) => Array.IndexOf(Order, c.Raw) >= 0;
        public RuntimeCharacterReference GetCharacterRef(int index) => new(Order[index]);
    }

    internal static class RuntimeCharacterDataAPI
    {
        public static CharacterMask FindAllActiveCharacters(Frame f) => new(f.Order);
        public static EntityRef GetCharacterHero(Frame f, RuntimeCharacterReference c) => new((ulong)c.Raw);
    }

    internal static unsafe class TeleportAPI
    {
        public static bool IsTeleportingOrAboutToTeleport(Frame f, PlayerRef player) => f.Actors[player.Index].Teleporting;
    }

    internal static partial class BossBattleAPI
    {
        public static unsafe bool IsHeroInBossBattle(Frame f, EntityRef hero, out BossBattleDirector battle)
        {
            int id = f.Actors[hero.Raw].Battle;
            battle = id == 0 ? null : new BossBattleDirector(id);
            return battle != null;
        }
    }

    internal sealed record BossBattleDirector(int Id)
    {
        public static bool IsActiveState(int id) => id > 0;
        public int GetBattleState(Frame f) => Id;
        public CharacterMask GetEngagedCharacters(Frame f) => new(f.Engaged);
    }
}

namespace DarakDualBoss
{
    internal static partial class Encounter
    {
        internal static unsafe bool TryPair(Frame f, BossBattleDirector battle, out EntityRef body, out EntityRef head)
        {
            if (f.Coordinator != null) return TryPair(f, new EntityRef(battle.Id == 1 ? 77ul : 78ul), out body, out head);
            body = new(battle.Id == 1 ? 11ul : 14ul);
            head = new(battle.Id == 1 ? 12ul : 15ul);
            return true;
        }
    }

    internal static unsafe partial class Components
    {
        internal static bool Alive(Frame frame, EntityRef e) => frame.Pair != null && e.Raw is 11 or 12
            ? e.Raw == 11 ? frame.BodyAlive : frame.HeadAlive
            : frame.Actors != null && e.IsValid && e.Raw < 16 && frame.Actors[e.Raw].Alive;

        private static AiControllerComponent* ActorAi(Frame f, EntityRef e) =>
            e.IsValid ? &f.Actors[e.Raw].Ai : null;

        private static void* GetActorComponent<T>(Frame f, EntityRef e)
        {
            if (!e.IsValid || e.Raw >= 16) return null;
            var actor = f.Actors + e.Raw;
            if (typeof(T) == typeof(HeroComponent)) return actor->Hero.CharacterReference.IsValid ? &actor->Hero : null;
            if (typeof(T) == typeof(TransformComponent)) return actor->NoTransform ? null : &actor->Transform;
            throw new InvalidOperationException(typeof(T).Name);
        }
    }
}
