using System;
using System.Collections.Generic;
using DarakDualBoss;
using Il2CppQuantum;
using Xunit;
using static DarakDualBoss.BlindPolicy;
using static DarakDualBoss.UnboundPolicy;
using static DarakDualBoss.DamageInputs;

namespace DarakDualBossTests;

public unsafe class BlindDamageCallbackTests
{
    private const int Split = 44802;
    private static readonly EntityRef Body = new(11), Head = new(12);
    private static Point Position(int hero) => new(hero * One, -hero, -2 * One);

    private static Frame Attach(BindingPair* pair, LandingData* landing, CombatActor* actors,
        DamageSource* sources, bool plague, bool verified, int age = 340)
    {
        var f = new Frame { Data = landing, Pair = pair, Actors = actors,
            Verified = verified, Plague = plague, Number = Split };
        new Span<CombatActor>(actors, 16).Clear();
        DamageInputs.Attach(f, sources);
        for (int i = 1; i <= 3; ++i)
        {
            actors[i].Alive = true;
            actors[i].Hero.CharacterReference = new(i);
            var p = Position(i);
            actors[i].Transform.RawPosition = new(new(p.X), new(p.Y), new(p.Z));
        }
        Assert.True(CombatBinding.Ensure(f, Body, Head, plague));
        f.Number += age;
        if (age < 296) return f;
        f.Promoted = landing->Controller.Enabled = true;
        landing->Controller.Data.Id = new(BattleAssets.CombatController);
        pair->Main.Senses.FinishWake();
        pair->Second.MarkLanded();
        pair->Second.AiWoken();
        pair->Second.ReceiversRestored();
        pair->Second.Duo.ActiveKind = ComboPolicy.Kind.CrossLeap;
        pair->Second.Duo.Phase = 2;
        return f;
    }

    [Theory]
    [InlineData("direct")]
    [InlineData("shot")]
    [InlineData("ring")]
    [InlineData("spike")]
    [InlineData("stats")]
    public void DamageOwnerAndVictimAreReadFromTheCurrentFrame(string path)
    {
        CombatActor* actors = stackalloc CombatActor[16];
        DamageSource* devices = stackalloc DamageSource[16];
        foreach (bool plague in new[] { true, false })
        foreach (int owner in new[] { 1, 11, 12 })
        foreach (bool verified in new[] { true, false })
        {
            if (owner == 1 && path == "stats") continue;
            BindingPair pair = default;
            LandingData landing = default;
            Frame f = Attach(&pair, &landing, actors, devices, plague, verified);
            var proxy = Via(f, owner, path);
            EntityRef victim = owner == 1 ? Body : new(3);
            Resolve(f, verified ? victim : default, proxy, DamagePayloadResponseType.Blocked, 1,
                verified ? default : victim);
            long now = f.TimeSinceStart.RawValue;
            var memory = pair.Main.Senses;
            Assert.Equal(owner == 12 ? Signal.Relay : Signal.Contact, memory.Known(now));
            Assert.Equal(Position(owner == 1 ? 1 : 3), memory.Plan(now, Body.Raw, default).At);
            Assert.Equal(owner == 1 ? 1 : 0, pair.Main.NoiseSeq);
            Assert.Equal(owner == 12 ? 1 : 0, pair.Second.RelaySeq);
            Assert.Equal(Signal.None, memory.Known(now + BattlePolicy.BuiltIn.MemoryDuration));
        }
    }

    private static byte[] Snapshot(BindingPair* pair) => new ReadOnlySpan<byte>(pair, sizeof(BindingPair)).ToArray();

    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    public void ARejectedHitCannotChangeAnyByteEvenWithAValidDeviceOwner(int owner)
    {
        CombatActor* actors = stackalloc CombatActor[16];
        DamageSource* devices = stackalloc DamageSource[16];
        BindingPair pair = default;
        LandingData landing = default;
        Frame f = Attach(&pair, &landing, actors, devices, false, true);
        EntityRef victim = owner == 1 ? Body : new(1);
        var direct = Via(f, owner, "direct");
        var original = Snapshot(&pair);
        Resolve(f, victim, direct, lost: 0);
        Resolve(f, victim, direct, DamagePayloadResponseType.Parried);
        Resolve(f, victim, direct, DamagePayloadResponseType.Dodged);
        Resolve(f, victim, direct, resolved: new(3));
        var spike = Via(f, owner, "spike");
        devices[7].Tag.TypeId = 2;
        Resolve(f, victim, spike);
        devices[7].Tag.TypeId = 99;
        Resolve(f, victim, spike);
        devices[7].Tag.TypeId = EntityInstanceDataHelper.Spike;
        devices[7].HasBlock = false;
        Resolve(f, victim, spike);
        if (owner == 1)
        {
            Resolve(f, Head, direct);
            Resolve(f, victim, direct with { m_anonymousProxies = AnonymousProxyTypeFlags.StatusEffect });
        }
        else
        {
            devices[8].HasArea = true;
            foreach (long id in new[] { SessionPolicy.Pool, SessionPolicy.SludgeCascade, 0L })
            {
                devices[8].Area.Data.Id = new(id);
                devices[8].Area.Duration = new(BlindDamagePolicy.PoolCascadeDuration);
                // The just-created puddle does not yet have a Cascade flag.
                var pool = new TestProxy(new(8), 0);
                Resolve(f, victim, new(direct.First, pool));
                Resolve(f, victim, new(pool, direct.First));
            }
            f.HeadAlive = false;
            Resolve(f, victim, Via(f, owner, "shot"));
            f.HeadAlive = true;
        }
        var shot = Via(f, owner, "shot");
        actors[1].Teleporting = true;
        Resolve(f, victim, shot);
        actors[1].Teleporting = false;
        actors[1].Hero.IsBeingResurrected = true;
        Resolve(f, victim, shot);
        actors[1].Hero.IsBeingResurrected = false;
        actors[1].Hero.IsRespawning = true;
        Resolve(f, victim, shot);
        actors[1].Hero.IsRespawning = false;
        actors[1].NoTransform = true;
        Resolve(f, victim, shot);
        actors[1].NoTransform = false;
        f.MissingPlayer = 1;
        Resolve(f, victim, shot);
        f.MissingPlayer = 0;
        f.BodyAlive = false;
        Resolve(f, victim, shot);
        Assert.Equal(original, Snapshot(&pair));
        f.BodyAlive = true;
        Resolve(f, victim, shot);
        Assert.NotEqual(original, Snapshot(&pair));
    }

    private static IEnumerable<string> Orders(string keys)
    {
        if (keys.Length == 0) yield return "";
        for (int i = 0; i < keys.Length; ++i)
            foreach (string rest in Orders(keys.Remove(i, 1))) yield return keys[i] + rest;
    }

    private static byte[] Play(int age, string order, bool verified, bool plague, int hurts, int relays)
    {
        CombatActor* actors = stackalloc CombatActor[16];
        DamageSource* devices = stackalloc DamageSource[16];
        BindingPair pair = default;
        LandingData landing = default;
        Frame f = Attach(&pair, &landing, actors, devices, plague, verified, age);
        foreach (char key in order)
        {
            switch (key)
            {
                case 'H': Resolve(f, new(3), Via(f, 12, "shot")); break;
                case 'R': Resolve(f, new(1), Via(f, 12, "ring")); break;
                case 'B': Resolve(f, new(2), Via(f, 11, "spike")); break;
                case 'W': Resolve(f, Body, Via(f, 1, "direct")); break;
                case 'S': Resolve(f, Body, Via(f, 3, "shot"), DamagePayloadResponseType.Blocked); break;
                case 'P': Encounter.React(f, Body, new() { ParryingEntity = new(2) }); break;
                case '1': case '2': case '3':
                    Resolve(f, Body, Via(f, key - '0', "direct"));
                    break;
                case 'X':
                    // The first attacker is sampled twice, a single raw position unit apart.
                    var previous = actors[1].Transform.RawPosition;
                    actors[1].Transform.RawPosition.X = new(previous.X.RawValue - 1);
                    Resolve(f, Body, Via(f, 1, "direct"));
                    actors[1].Transform.RawPosition = previous;
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(order));
            }
        }
        bool parried = age >= 296 && order.Contains('P');
        Assert.Equal(parried ? 1 : 0, f.ReactionCount);
        long now = f.TimeSinceStart.RawValue;
        var memory = pair.Main.Senses;
        Assert.Equal(parried, memory.IsBlinded(now));
        Assert.Equal(Signal.Contact, memory.Known(now));
        var expected = Position(1);
        if (order.Contains('X')) expected = expected with { X = expected.X - 1 };
        Assert.Equal(expected, memory.Plan(now, Body.Raw, default).At);
        Assert.Equal(hurts, pair.Main.NoiseSeq);
        Assert.Equal(relays, pair.Second.RelaySeq);
        return Snapshot(&pair);
    }

    [Theory]
    [InlineData(31, false)]
    [InlineData(31, true)]
    [InlineData(340, false)]
    [InlineData(340, true)]
    public void ThreeHeroesAndAParryProduceTheSamePairInAllCallbackOrders(int age, bool plague)
        => CompareOrders(age, plague, "HRBWSP", permutations: 720, hurts: 2, relays: 1);

    [Theory]
    [InlineData(31, false)]
    [InlineData(31, true)]
    [InlineData(340, false)]
    [InlineData(340, true)]
    public void SimultaneousHeroHitsAndDisplacementReproduceTheSameSnapshot(int age, bool plague)
    {
        // At split + 31 the pre-fix callbacks produced three possible states
        // for these three hits and twelve with the extra samples. Only the
        // timing is known from the incident. The hit inputs are synthetic.
        CompareOrders(age, plague, "123", permutations: 6, hurts: 3, relays: 0);
        CompareOrders(age, plague, "123XHB", permutations: 720, hurts: 4, relays: 1);
    }

    private static void CompareOrders(int age, bool plague, string events, int permutations, int hurts, int relays)
    {
        byte[] expected = Play(age, events, true, plague, hurts, relays);
        int count = 0;
        foreach (string order in Orders(events))
        {
            byte[] actual = Play(age, order, false, plague, hurts, relays);
            Assert.True(expected.AsSpan().SequenceEqual(actual),
                $"Frame {Split + age}, plague {plague}, order {order}");
            ++count;
        }
        Assert.Equal(permutations, count);
    }
}
