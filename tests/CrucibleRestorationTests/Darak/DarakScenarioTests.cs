using System;
using System.Runtime.InteropServices;
using DarakDualBoss;
using Il2CppQuantum;
using MelonLoader;
using Xunit;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

internal enum DarakStart { Varied, Observed, Continuous }

// Per-case inputs. Every process reconstructs the schedule locally. No decisions
// or expected controller bytes come from the host until a peer rejoins.
internal sealed class DarakSchedule
{
    internal readonly int Seed, Order, Caretaker, Shield, Cut, Resume, Short, Long;
    internal readonly int Body, Head, Block, Controller, Action, Character, List, Physics, Flags, Receiver, Npc, Minion;
    internal readonly int Gap, EmptyUntil, ThrowEnd, Wake, Vulnerable, Cast, Kill, Last, Contact;
    internal readonly bool Plague, Interrupt, LowerLayer, MissingClock, NoTarget, Ranged, Parry;
    internal readonly DarakStart Start;
    internal bool Incident => Start != DarakStart.Varied;
    internal bool Continuous => Start == DarakStart.Continuous;
    internal int End => Last + 4;
    internal bool RetrySpawn => !Incident && (Seed & 1) == 0;
    internal bool LogFault => !Incident && (Seed & 2) == 0;

    internal DarakSchedule(int seed, DarakStart start = DarakStart.Varied)
    {
        var random = new Random(seed);
        bool Coin() => random.Next(2) == 0;
        int Delay() => random.Next(4) switch
        {
            0 => 0, 1 => random.Next(1, 58), 2 => random.Next(286, 323), _ => random.Next(293, 300)
        };
        Seed = seed;
        Start = start;
        Order = random.Next(3);
        Caretaker = random.Next(3);
        Shield = random.Next(4);
        Short = random.Next(1, 6);
        Long = random.Next(6, 19);
        Plague = Coin();
        Interrupt = Coin();
        LowerLayer = Coin();
        NoTarget = Coin();
        Ranged = Coin();
        Parry = Coin();
        // In the missing-clock case the original paired body has the launch tick.
        MissingClock = random.Next(4) == 0;
        Body = MissingClock ? 0 : Delay();
        Block = MissingClock ? 0 : Delay();
        Head = Delay();
        Controller = Delay();
        Action = Delay();
        Character = Delay();
        List = Delay();
        Physics = Delay();
        Flags = Delay();
        Receiver = Delay();
        Gap = random.Next(20, 41);
        EmptyUntil = Gap + random.Next(1, 18);
        ThrowEnd = random.Next(292, 310);
        // Draw extra integration faults separately to keep previous seeds reproducible.
        var components = new Random(seed ^ 0x41ef29);
        Npc = components.Next(3) == 0 ? components.Next(1, 318) : 0;
        Minion = Block == 0 && (Body == 0 || Head == 0) ? components.Next(0, 312)
            : Npc == 0 ? components.Next(0, 286) : 0;
        if (Incident)
        {
            // Match the two observed frames. The fixture assumes components
            // are ready at the split and injects a gap only after tick 31.
            Plague = LowerLayer = MissingClock = false;
            Body = Head = Block = Controller = Action = Character = List = 0;
            Physics = Flags = Receiver = Npc = Minion = 0;
            Gap += 12;
            EmptyUntil += 12;
            if (Continuous)
            {
                Gap = EmptyUntil = int.MaxValue;
                Interrupt = false;
            }
        }
        int children = Math.Max(Math.Max(Character, List), Math.Max(Flags, Receiver));
        int native = Math.Max(Math.Max(Math.Max(296, ThrowEnd), Npc),
            Math.Max(Math.Max(Controller, Action), Math.Max(Head, Physics)));
        // An untracked promotion needs all children. A tracked one can defer them.
        Wake = Math.Max(native, Math.Min(Block, children)) + (Interrupt ? 1 : 0);
        Vulnerable = Math.Max(Wake, children);
        Cast = random.Next(330, 347);
        Contact = random.Next(350, 414);
        Kill = random.Next(515, 545);
        Last = Kill + random.Next(1, 48);
        Cut = random.Next(5) switch
        {
            0 => 0, 1 => random.Next(21, 44), 2 => random.Next(280, 301),
            3 => random.Next(Wake - 4, Vulnerable + 2), _ => random.Next(Cast, Kill + 1)
        };
        if (Incident && Cut <= 31) Cut = 32 + Cut % 12;
        Resume = Math.Min(Last, Cut + random.Next(1, 52));
        if (Continuous) Cut = Resume = End;
    }

    internal int Connected(int tick) => tick >= Cut && tick < Resume ? 2 : 3;
    // The spawn itself can bind the lower controller without the head NPC.
    // A delayed bind requires both the private block and the NPC attachment.
    internal int AirHits => Continuous ? (Seed >> 6) & 3 :
        Body == 0 && Block == 0 || Body <= 31 && Block <= 31 && Npc <= 31
        ? Connected(31) : 0;
    public override string ToString() =>
        $"seed={Seed} order={Order}/{Caretaker}/{Shield} cut={Cut}..{Resume} wake={Wake} targetable={Vulnerable}" +
        $" body={Body} head={Head} block={Block} cc={Controller} action={Action} physics={Physics}" +
        $" char={Character} list={List} flags={Flags} receiver={Receiver} npc={Npc} minion={Minion} fault={Interrupt} clockGap={MissingClock}" +
        $" coordinator={(Plague ? "plague" : "trial")} airHits={AirHits}" + (Incident ? " incident=True" : "");
}

// The fixture substitutes engine component lookups and native physics. Use the
// mod's actual binding, landing, controller, sensing and victory code.
internal sealed unsafe class DarakScenario
{
    private const int Split = 44802;
    private const long Tick = 1092;
    private static readonly EntityRef Body = new(11), Head = new(12);
    private readonly int _role, _depth;
    private readonly int[] _two, _three;
    private readonly DarakSchedule _plan;
    private readonly Frame _frame;
    internal struct Scene
    {
        internal BindingPair Pair;
        internal LandingData Data;
        internal AiCoordinatorComponent Coordinator;
        internal int Next, Dead, Frenzies, Interruptions, Finishes;
        internal int Staggers;
        internal ulong StaggerTarget;
        internal long BodyMax, BodyDamage, HeadMax, HeadDamage;
    }

    internal Scene Current;
    internal DarakScenario(DarakSchedule plan, int role, Scene restored = default)
    {
        _plan = plan;
        _role = role;
        _depth = role == 0 ? 0 : role == 1 ? plan.Short : plan.Long;
        _two = role == 0 ? new[] { 1, 2 } : new[] { 2, 1 };
        _three = new[] { role + 1, (role + 1) % 3 + 1, (role + 2) % 3 + 1 };
        Current = restored;
        _frame = new Frame
        {
            BodyReady = Split + plan.Body, HeadReady = Split + plan.Head, BlockReady = Split + plan.Block,
            ControllerReady = Split + plan.Controller, ActionReady = Split + plan.Action,
            CharacterReady = Split + plan.Character, ListReady = Split + plan.List,
            FlagsReady = Split + plan.Flags, ReceiverReady = Split + plan.Receiver,
            PhysicsReady = Split + plan.Physics, Plague = plan.Plague, NpcReady = Split + plan.Npc,
            MinionReady = Split + plan.Minion, Pointer = new IntPtr(1 + role)
        };
    }

    internal static int Width => sizeof(Scene);
    internal byte[] Advance(int count)
    {
        if (count is < 1 or > 64 || Current.Next + count > _plan.End)
            throw new ArgumentOutOfRangeException(nameof(count));
        var output = new Scene[count];
        for (int i = 0; i < count; ++i)
        {
            Confirm();
            output[i] = Current;
        }
        return MemoryMarshal.AsBytes(output.AsSpan()).ToArray();
    }

    internal void Confirm()
    {
        int t = Current.Next;
        if (_depth > 0 && (t % 23 == 0 || t == 29 || t == 294 || t == _plan.Wake - 1 ||
            t == _plan.Contact || t == _plan.Cut || t == _plan.Kill - 1))
        {
            // Speculate a different kill order, then discard every mutated component.
            var saved = Current;
            for (int i = 0; i < _depth; ++i) Step(true);
            Current = saved;
        }
        Step(false);
    }

    private void Step(bool prediction)
    {
        fixed (Scene* scene = &Current)
        {
            var f = _frame;
            var p = _plan;
            int t = scene->Next++;
            f.Number = Split + t;
            f.Pair = &scene->Pair;
            f.Data = &scene->Data;
            f.NativeTime = p.MissingClock && t >= p.Gap && t < p.EmptyUntil ? 0 : Split * Tick;
            f.Promoted = f.Data->Controller.Data.Id.Value == BattleAssets.CombatController;
            f.BodyAlive = (scene->Dead & 1) == 0;
            f.HeadAlive = (scene->Dead & 2) == 0;
            if (t == p.Flags) f.Data->Flags.Enabled = true;
            if (t == p.Receiver) f.Data->Receiver.CanBeTargetLocked = true;
            bool throwing = t < p.ThrowEnd && (t < p.Gap || t >= p.EmptyUntil);
            f.Data->Action.BaseLayerData.Id = new(throwing && p.LowerLayer ? EncounterPolicy.Throw : 0);
            f.Data->Action.ActionLayerData.Id = new(throwing && !p.LowerLayer ? EncounterPolicy.Throw : 0);
            bool locked = t >= 296 && t < p.Cast - 3;
            f.Data->Action.BlockActionExecution = locked && (p.Seed & 8) != 0;
            f.Data->Action.ExclusiveLayerMask = locked && (p.Seed & 16) != 0 ? 1 << (int)ActionLayer.Action : 0;
            f.Data->BodyAction.BlockActionExecution = t is >= 296 and < 312 && (p.Seed & 32) != 0;
            if (f.Data->BodyAction.ActionLayerData.Id.Value != 0)
                f.Data->BodyAction.ActionCtx.Time = new((f.Number - f.Data->BodyAction.UpperRequestId) * Tick);
            // The engine supplies the clip and its local clock. Let the full
            // plugin driver decide if, where and when to emit anything.
            if (t >= p.Cast && t < p.Cast + 160)
            {
                bool swipe = t < p.Cast + 80;
                int start = p.Cast + (swipe ? 0 : 80);
                var clip = new AssetGuid(swipe ? MovesPolicy.Swipe : MovesPolicy.Leap);
                if (swipe == p.LowerLayer)
                {
                    f.Data->Action.BaseLayerData.Id = clip;
                    f.Data->Action.CurrentExecutionRequestId = Split + start;
                }
                else
                {
                    f.Data->Action.ActionLayerData.Id = clip;
                    f.Data->Action.UpperRequestId = Split + start;
                }
                f.Data->Action.ActionCtx.Time = new((t - start) * Tick);
                if (t == start) f.Data->Action.ActionCtx.SpeedScalar = new(One);
            }
            f.BodyHealth = t >= p.Contact && p.Plague ? 0.5f : 0.9f;
            f.HeadHealth = t >= p.Contact && !p.Plague ? 0.5f : 0.9f;
            if (p.Incident && t == 0) f.BodyHealth = f.HeadHealth = 1f;
            bool wasEnraged = f.Pair->Main.Enraged || f.Pair->Second.Enraged;
            int spikesBefore = f.Data->Effects.Spikes;
            int requestsBefore = f.Data->Effects.HeadRequests;
            f.Coordinator = &scene->Coordinator;
            f.Verified = !prediction && (_role == 0 || _role == 2 && (t % 3 == 0 || t == p.Wake));
            f.Connected = p.Connected(t);
            CombatActor* actors = stackalloc CombatActor[16];
            f.Actors = null;
            if (t >= 296) PrepareTargets(f, actors, t);
            if (t == 0)
            {
                scene->Coordinator = Encounter.NewDarak(p.Plague ? Encounter.PlagueCoordinator : Encounter.TrialCoordinator);
                f.Data->Child = new(81);
                f.Data->Controller.Interrupt = p.Interrupt;
                f.Pair->Ai.Flags = AiFlags.Other;
            }
            bool dropped = !p.Continuous && !prediction && _role != 0 && t >= 323 && (f.HeadAlive || f.BodyAlive) &&
                (t == 323 || t == p.Contact || t == p.Resume || t == p.Kill + 1);
            if (dropped)
            {
                if (f.HeadAlive && (_role == 2 || !f.BodyAlive)) scene->Coordinator.Head = default;
                else scene->Coordinator.Body = default;
            }
            bool logger = MelonLogger.Fail;
            MelonLogger.Fail = _role == 2 && p.LogFault;
            try { Encounter.Phase(f, t == 0 ? Spawn : null); }
            catch (InvalidOperationException error) when (error.InnerException is OperationCanceledException &&
                p.Interrupt && !f.Data->Controller.Interrupt && scene->Interruptions == 0)
            {
                ++scene->Interruptions;
                if (f.Data->Controller.Enabled || f.Data->Controller.Data.Id.Value == BattleAssets.CombatController)
                    Fail(t, "partial promotion");
            }
            finally { MelonLogger.Fail = logger; }
            if (t == 0 && (scene->Coordinator.Head != Head || scene->Coordinator.Body != Body))
                Fail(t, "unbound phase transition");
            if (p.Incident && !prediction && (t == 0 || t == 31))
            {
                if (f.Connected != 3 || f.ActivePlayerCount != 3 || !f.BodyAlive || !f.HeadAlive ||
                    !f.Pair->Main.OwnedBy(11) || !f.Pair->Second.OwnedBy(12) ||
                    f.Pair->Main.Plague || f.Pair->Second.Plague || !f.Pair->Second.Airborne ||
                    f.Pair->Second.FlightStart(-1) != Split * Tick || f.HeadActive ||
                    f.Data->Flags.Changes != 1 || f.Data->Flags.Enabled || f.Data->Receiver.CanBeTargetLocked)
                    Fail(t, "unexpected incident split");
                if (t == 31 && (f.Data->Action.BaseLayerData.Id.Value != 0 ||
                    f.Data->Action.ActionLayerData.Id.Value != EncounterPolicy.Throw))
                    Fail(t, "unexpected incident throw");
            }
            if (dropped)
            {
                if (scene->Coordinator.Head.IsValid && scene->Coordinator.Body.IsValid) Fail(t, "wrote native slot");
                if (Encounter.CanDefeat(f, true)) Fail(t, "lost survivor");
                scene->Coordinator.Body = Body;
                scene->Coordinator.Head = Head;
            }
            if (!prediction) CheckStats(scene, t);
            bool active = f.HeadActive;
            bool attached = t >= p.List && t >= p.Character && t >= p.Flags && t >= p.Receiver;
            bool canHit = attached && f.Data->Flags.Enabled && f.Data->Receiver.CanBeTargetLocked;
            bool vulnerable = canHit && f.Data->Character[25] == 0;
            if (!prediction && f.HeadAlive)
            {
                if (active != (t >= p.Wake)) Fail(t, "unexpected wake");
                if (canHit && !active) Fail(t, "exposed before promotion");
                if (!active && t >= p.Head && f.Pair->Ai.Flags !=
                    (AiFlags.Other | AiFlags.DisableController | AiFlags.DisablePerception))
                    Fail(t, "AI active before landing");
                if (vulnerable != (t >= p.Vulnerable)) Fail(t, "unexpected targetability");
                if (active && (f.Pair->Ai.Flags != AiFlags.Other || !f.Data->Controller.Enabled))
                    Fail(t, "controller dormant or unrelated flag overwritten");
            }
            if (t == p.Gap || t == p.Wake - 1 || t == p.Kill + 1)
                React(scene, t, false, prediction);
            if (f.BodyAlive && (t == 31 || t == p.Contact || t == p.Contact + 1))
                Hits(scene, actors, t, prediction);
            if (!wasEnraged && (f.Pair->Main.Enraged || f.Pair->Second.Enraged)) ++scene->Frenzies;
            if (!prediction)
            {
                if (t == p.Cast + 47 && scene->Pair.Ai.AttackTargetRef.Raw != 1) Fail(t, "initial targeting");
                if (t == p.Cast + 48 && scene->Pair.Ai.AttackTargetRef.Raw != (p.NoTarget ? 0ul : 2ul))
                    Fail(t, "stale or ambiguous release target");
                bool half = t >= p.Contact;
                if (locked && (p.Seed & 24) != 0 &&
                    (f.Data->Effects.HeadRequests != requestsBefore || f.Data->Effects.Spikes != spikesBefore))
                    Fail(t, "combo while native action layer locked");
                CheckSpike(scene, t, spikesBefore, half);
                if (((f.Pair->Main.SynapseFlags & SynapsePhase2B) != 0) != half ||
                    ((f.Pair->Second.SynapseFlags & SynapsePhase2B) != 0) != half)
                    Fail(t, "half-health mirror");
            }
            f.Actors = null;

            int strike = prediction ? (_role == 1 ? 1 : 2) :
                t >= p.Last ? 3 : t == p.Kill ? p.Order == 0 ? 2 : p.Order == 1 ? 1 : 3 : 0;
            scene->Dead |= vulnerable ? strike : strike & 1;
            if (prediction) return;
            bool wasAlive = f.BodyAlive || f.HeadAlive;
            f.BodyAlive = (scene->Dead & 1) == 0;
            f.HeadAlive = (scene->Dead & 2) == 0;
            bool expectedFinish = t >= (p.Order == 2 ? p.Kill : p.Last);
            bool finished = Encounter.CanDefeat(f, true);
            if (finished != expectedFinish || Encounter.CanDefeat(f, false)) Fail(t, "bad exit");
            if (finished && wasAlive) ++scene->Finishes;
            if (t == p.Kill && scene->Dead != (p.Order == 0 ? 2 : p.Order == 1 ? 1 : 3)) Fail(t, "kill order");
            if (t == p.End - 1) CheckEnd();
        }
    }

    // Ask the real GetStat postfix outside the spawn scope, including the
    // first tick after a cold restore. Keep the answers in the wire image.
    private void CheckStats(Scene* scene, int t)
    {
        var f = _frame;
        var p = _plan;
        if (f.BodyAlive)
        {
            scene->BodyMax = Encounter.Stat(f, Body, StatType.MaxHealth);
            scene->BodyDamage = Encounter.Stat(f, Body, StatType.Damage);
            if (scene->BodyMax != 115 || scene->BodyDamage != (t > p.Kill && p.Order == 0 ? 115 : 100))
                Fail(t, "lower body stat changed");
        }
        if (!f.HeadAlive) return;
        scene->HeadMax = Encounter.Stat(f, Head, StatType.MaxHealth);
        scene->HeadDamage = Encounter.Stat(f, Head, StatType.Damage);
        long health = t < p.Npc ? 100 : p.Plague ? 475 : 340;
        bool solo = t > p.Kill && p.Order == 1;
        long damage = t < p.Npc ? 100 : p.Plague ? (solo ? 207 : 180) : (solo ? 184 : 160);
        if (scene->HeadMax != health || scene->HeadDamage != damage)
            Fail(t, $"head stats {scene->HeadMax}/{scene->HeadDamage}, expected {health}/{damage}");
    }

    private void Spawn(Frame f)
    {
        var parent = f.Coordinator->_Agents_;
        if (_plan.RetrySpawn)
            Encounter.Spawn(f, _plan.Plague ? EncounterPolicy.Body : EncounterPolicy.PlaguedBody, parent, true, default);
        var id = Encounter.Spawn(f, _plan.Plague ? EncounterPolicy.PlaguedBody : EncounterPolicy.Body, parent, true, Body);
        if (id != (_plan.Plague ? SessionPolicy.PlagueNpc : SessionPolicy.NormalNpc)) Fail(0, "variant");
        f.Coordinator->Body = Body;
        if (Encounter.Spawn(f, EncounterPolicy.Head, parent, false, Head) !=
            (_plan.Plague ? SessionPolicy.PlagueHeadNpc : SessionPolicy.HeadNpc))
            Fail(0, "head not replaced");
        f.Coordinator->Phase = 2;
    }

    private void React(Scene* scene, int t, bool inCombat, bool prediction)
    {
        var f = _frame;
        f.Promoted = scene->Data.Controller.Data.Id.Value == BattleAssets.CombatController;
        f.ReactionCount = 0;
        bool strikeHead = (_plan.Seed & 4) != 0;
        if (inCombat && f.HeadAlive && f.BodyAlive)
        {
            scene->Pair.Second.Duo.Phase = 1;
            scene->Pair.Second.Duo.ActiveKind = ComboPolicy.Kind.CrossLeap;
        }
        var info = new HitReactionResolverSystem.HitReactionInfo
        {
            HitDirection = 7, ParryingEntity = new(1), KickbackScale = 88
        };
        Encounter.React(f, strikeHead ? Head : Body, info);
        scene->Staggers += f.ReactionCount;
        if (f.ReactionCount != 0) scene->StaggerTarget = f.LastRecipient.Raw;
        if (prediction) return;
        if (info.ParryingEntity.Raw != 1 || info.KickbackScale != 88 || info.ActionData != null)
            Fail(t, "overwritten parry");
        if (f.ReactionCount != (inCombat ? 1 : 0)) Fail(t, "unexpected stagger count");
        if (inCombat && (f.LastRecipient != (strikeHead ? Body : Head) ||
            f.LastReaction.HitDirection != 7 || f.LastReaction.ParryingEntity.IsValid ||
            f.LastReaction.ActionData.Guid.Value != (strikeHead ? EncounterPolicy.BodyStagger : EncounterPolicy.HeadStagger) ||
            !scene->Pair.Main.Senses.IsBlinded(f.TimeSinceStart.RawValue)))
            Fail(t, "bad linked reaction");
    }

    private void Hits(Scene* scene, CombatActor* actors, int t, bool prediction)
    {
        var f = _frame;
        if (f.Actors == null) PrepareTargets(f, actors, t);
        DamageSource* devices = stackalloc DamageSource[16];
        DamageInputs.Attach(f, devices);
        int players = f.Connected;
        bool release = t == _plan.Cast + 48;
        bool parry = t == _plan.Contact && _plan.Parry;
        int before = scene->Pair.Main.NoiseSeq;
        int relay = scene->Pair.Second.RelaySeq;
        try
        {
            // Same physical hits in independent callback orders. Only the
            // lower body takes damage during the throw. A missing controller
            // cannot retain an event for the next frame.
            for (int i = 0; i <= players; ++i)
            {
                if (parry && i == _role % (players + 1)) React(scene, t, true, prediction);
                if (i == players) break;
                int hero = 1 + (i + _role) % players;
                if (t == 31 && _plan.Continuous && hero > _plan.AirHits) continue;
                if (release && (hero == 1 || _plan.NoTarget)) continue;
                EntityRef player = new((ulong)hero);
                actors[hero].Transform.RawPosition.Z = new((hero - 2) * One / 4);
                bool outgoing = t != 31 && f.HeadAlive;
                bool first = (_role + hero) % 2 == 0;
                if (outgoing && first)
                    DamageInputs.Resolve(f, player, DamageInputs.Via(f, 12, "ring"));
                // Hero, projectile and spike ownership are supplied by
                // the frame, never by the host sending the winning cue.
                var source = DamageInputs.Via(f, hero, hero == 1 ? "direct" : hero == 2 ? "shot" : "spike");
                DamageInputs.Resolve(f, Body, source, hero == 2
                    ? DamagePayloadResponseType.Blocked : DamagePayloadResponseType.Taken);
                if (outgoing && !first)
                    DamageInputs.Resolve(f, player, DamageInputs.Via(f, 12, "ring"));
            }
        }
        finally { f.DamageSources = null; }
        if (prediction) return;
        int hits = release ? _plan.NoTarget ? 0 : players - 1 : players;
        int hurt = t == 31 ? _plan.AirHits : hits;
        if (scene->Pair.Main.NoiseSeq - before != hurt) Fail(t, "wrong number of hero hits");
        bool suppressed = t > _plan.Contact && _plan.Parry;
        bool expectRelay = t != 31 && relay == 0 && hits > 0 && !suppressed;
        if (scene->Pair.Second.RelaySeq - relay != (expectRelay ? 1 : 0))
            Fail(t, "missing or repeated relay");
    }

    private void PrepareTargets(Frame f, CombatActor* actors, int t)
    {
        new Span<CombatActor>(actors, 16).Clear();
        f.Actors = actors;
        f.Order = f.Engaged = f.Connected == 2 ? _two : _three;
        long x = _plan.Ranged ? 11 * One : 2 * One;
        for (int i = 1; i <= 3; ++i)
        {
            actors[i].Alive = true;
            actors[i].Battle = 1;
            actors[i].Hero.CharacterReference = new(i);
            actors[i].Transform.RawPosition = (new(x), new(0));
        }
        if (t != _plan.Cast + 48) return;
        // Lose the old target on the release tick, even off the regular scan
        // cadence. The two replacements tie on distance in different orders.
        switch (_plan.Seed % 6)
        {
            case 0: actors[1].Teleporting = true; break;
            case 1: actors[1].Hero.IsRespawning = true; break;
            case 2: actors[1].Hero.IsBeingResurrected = true; break;
            case 3: actors[1].Alive = false; break;
            case 4: actors[1].Battle = 2; break;
            case 5: actors[1].Transform.RawPosition = (new(61 * One), new(0)); break;
        }
        if (_plan.NoTarget)
        {
            actors[2].Hero.IsRespawning = true;
            actors[3].Battle = 2;
        }
    }

    private void CheckSpike(Scene* scene, int tick, int before, bool half)
    {
        var trace = scene->Data.Effects;
        var duo = scene->Pair.Second.Duo;
        long move = scene->Data.BodyAction.ActionLayerData.Id.Value;
        bool slam = move is ComboPolicy.MultiSlam or ComboPolicy.SlamCombo;
        bool burrow = move is ComboPolicy.BurrowTentacles or ComboPolicy.BurrowAoE or ComboPolicy.BurrowAoEMulti;
        bool leap = move is ComboPolicy.BodyLeap or ComboPolicy.LeapMulti;
        bool pincer = half && (burrow || leap);
        bool expected = duo.LastComboFrame == Split + tick && (slam || pincer);
        if (trace.Spikes - before != (expected ? 1 : 0)) Fail(tick, "unexpected combo spike");
        if (!expected) return;
        int delay = slam ? 36 : burrow ? 24 : 30;
        int age = trace.SpikeFrame - duo.TriggerFrame;
        long side = pincer ? ((duo.BodyCast & 1) == 0 ? 1 : -1) * 3 * One / 2 : 0;
        if (before != 0 || scene->Dead != 0 || trace.SpikeFrame != Split + tick ||
            age < delay || age > delay + 60 || !scene->Pair.Ai.AttackTargetRef.IsValid ||
            trace.SpikePoint.X.RawValue != (_plan.Ranged ? 11 : 2) * One || trace.SpikePoint.Z.RawValue != side)
            Fail(tick, "invalid combo spike timing or position");
    }

    internal void CheckEnd()
    {
        var s = Current;
        if (s.Coordinator.Phase != 2 ||
            s.Coordinator.StaticData.Id.Value != (_plan.Plague ? Encounter.PlagueCoordinator : Encounter.TrialCoordinator))
            Fail(s.Next, "unexpected coordinator after restore");
        if (!s.Pair.Second.AttachmentsReady || !s.Data.Minion.IsMainBossProxy || !s.Data.Minion.DisableAutoDespawn ||
            !s.Data.Npc.PreventExperience || !s.Data.Npc.PreventLoot) Fail(s.Next, "missing boss flags");
        if (s.Next != _plan.End || s.Dead != 3 || s.Finishes != 1 ||
            s.Frenzies != (_plan.Order == 2 ? 0 : 1)) Fail(s.Next, "incomplete finish");
        if (s.Pair.HeadWrites != 1 || s.Pair.MainWrites != 1 || !s.Pair.Main.OwnedBy(11) ||
            !s.Pair.Second.OwnedBy(12) || s.Pair.Main.Partner != 12 || s.Pair.Second.Partner != 11 ||
            s.Pair.Main.Plague != _plan.Plague || s.Pair.Second.Plague != _plan.Plague)
            Fail(s.Next, "missing or duplicate binding");
        if (s.Pair.Second.Airborne || s.Pair.Second.RestoreReceivers || s.Pair.Second.WakeAi ||
            s.Interruptions != (_plan.Interrupt ? 1 : 0) || s.Data.Physics.Initializations != s.Interruptions + 1)
            Fail(s.Next, "landing not completed exactly once");
        var events = s.Data.Effects;
        int shots = _plan.Ranged && !_plan.NoTarget ? 3 : 0;
        if (events.Pools != 1 || events.PoolFrame != Split + _plan.Cast + 80 + 71 ||
            events.Spawns != shots || events.Released != shots || events.LastTarget != (shots == 0 ? 0ul : 2ul) ||
            events.ShotFrame != (shots == 0 ? 0 : Split + _plan.Cast + 48))
            Fail(s.Next, "missed or repeated release");
        if (events.Rings != (_plan.Order == 1 ? 1 : 0) ||
            events.RingFrame != (_plan.Order == 1 ? Split + _plan.Kill + 1 : 0) ||
            events.Ids != events.Rings + events.Pools + events.Spikes + shots ||
            s.Pair.Main.Enraged != (_plan.Order == 0) || s.Pair.Second.Enraged != (_plan.Order == 1))
            Fail(s.Next, $"wrong solo effects rings={events.Rings}@{events.RingFrame - Split} " +
                $"spikes={events.Spikes}@{events.SpikeFrame - Split} x={events.SpikePoint.X.RawValue / One} " +
                $"ids={events.Ids} main={s.Pair.Main.Enraged} head={s.Pair.Second.Enraged} " +
                $"move={s.Data.BodyAction.ActionLayerData.Id.Value} cast={s.Data.BodyAction.UpperRequestId - Split} " +
                $"combo={s.Pair.Second.Duo.LastComboFrame - Split}");
        if (s.Staggers != (_plan.Parry ? 1 : 0) || s.Pair.Second.CounterSeq != s.Staggers ||
            s.StaggerTarget != (!_plan.Parry ? 0ul : (_plan.Seed & 4) != 0 ? 11ul : 12ul))
            Fail(s.Next, "missed or repeated parry");
        if (BattlePolicy.BuiltIn.Scale(SurvivorPolicy.Stat.Health, 100, true, s.Pair.Second.Plague, false)
            != (_plan.Plague ? 475 : 340) ||
            BattlePolicy.BuiltIn.Scale(SurvivorPolicy.Stat.Damage, 100, true, s.Pair.Second.Plague, false)
            != (_plan.Plague ? 180 : 160)) Fail(s.Next, "incorrect variant scaling");
    }

    private void Fail(int t, string reason) =>
        throw new InvalidOperationException($"{reason} at {Split + t} (tick {t}) role={_role} {_plan}");
}

public class DarakScenarioTests
{
    [Fact]
    public void DifferentPredictionsAndHitOrdersConvergeOnEveryConfirmedFrame()
    {
        for (int seed = 1; seed <= 256; ++seed)
            Compare(seed);
    }

    internal static void Compare(int seed)
    {
        var p = new DarakSchedule(seed);
        var host = new DarakScenario(p, 0);
        var near = new DarakScenario(p, 1);
        var far = new DarakScenario(p, 2);
        for (int tick = 0; tick < p.End; ++tick)
        {
            if (tick == p.Resume) far = new DarakScenario(p, 2, host.Current);
            host.Confirm();
            near.Confirm();
            far.Confirm();
            if (!Bytes(ref host.Current).SequenceEqual(Bytes(ref near.Current)) ||
                !Bytes(ref host.Current).SequenceEqual(Bytes(ref far.Current)))
                Assert.Fail($"Divergence at tick {tick} {p}");
        }
    }

    private static ReadOnlySpan<byte> Bytes(ref DarakScenario.Scene value) =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref value, 1));
}
