using System;
using System.Runtime.InteropServices;
using DarakDualBoss;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Xunit;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public unsafe class UnboundEngineTests
{
    private static readonly EntityRef Body = new(11), Head = new(12), Target = new(1);
    private const int Start = 45108;

    private static Frame Place(LandingData* data, BindingPair* pair, CombatActor* actors)
    {
        new Span<CombatActor>(actors, 16).Clear();
        actors[1].Alive = true;
        actors[1].Transform.RawPosition = (new(2 * One), default);
        pair->Main = State.Create(11, 12);
        pair->Second = State.Create(12, 11);
        pair->Ai.AttackTargetRef = Target;
        return new Frame
        {
            Data = data, Pair = pair, Actors = actors, Number = Start, Promoted = true,
            HeadHealth = 1, BodyHealth = 1, Verified = true
        };
    }

    private static void Drive(Frame f, EntityRef target) =>
        UnboundCombat.Update(f, Body, Head, default, target);

    private static byte[] Bytes(LandingData data) =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref data, 1)).ToArray();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PendingComboCannotOverrideNativeActionLocksOrFireAfterExpiry(int restriction)
    {
        CombatActor* actors = stackalloc CombatActor[16];
        foreach (int wait in new[] { 1, 17, 60, 61, 125 })
        foreach (bool half in new[] { true, false })
        foreach (bool closeSlam in new[] { false, true })
        {
            LandingData data = default;
            BindingPair pair = default;
            var f = Place(&data, &pair, actors);
            f.HeadHealth = half ? .5f : 1f;
            data.BodyAction.ActionLayerData.Id = new(closeSlam ? ComboPolicy.MultiSlam : ComboPolicy.BodyLeap);
            data.BodyAction.UpperRequestId = 71;
            Drive(f, Target);
            var due = Start + (closeSlam ? 36 : 30);
            data.Action.BlockActionExecution = restriction is 0 or 2;
            data.Action.ExclusiveLayerMask = restriction switch
            {
                1 or 2 => 1 << (int)ActionLayer.Action,
                3 => 1 << 5,
                _ => 0
            };
            bool held = restriction != 3;
            for (f.Number = due; f.Number < due + wait; ++f.Number)
            {
                Drive(f, Target);
                if (!held) continue;
                Assert.Equal(0, data.Effects.Requests);
                Assert.Equal(0, data.Effects.Spikes);
                Assert.Equal(0, pair.Second.Duo.LastComboFrame);
            }
            data.Action.BlockActionExecution = false;
            data.Action.ExclusiveLayerMask = 0;
            Drive(f, Target);
            ++f.Number;
            Drive(f, Target);
            bool fires = !held || wait <= 60;
            Assert.Equal(fires && !closeSlam ? 1 : 0, data.Effects.Requests);
            Assert.Equal(fires && (closeSlam || half) ? 1 : 0, data.Effects.Spikes);
            Assert.Equal(fires ? due + (held ? wait : 0) : 0, pair.Second.Duo.LastComboFrame);
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void OnlyTheLaunchedCastOwnsTheComboBonus(bool leap, int replacement)
    {
        LandingData data = default;
        BindingPair pair = default;
        CombatActor* actors = stackalloc CombatActor[16];
        var f = Place(&data, &pair, actors);
        long clip = leap ? MovesPolicy.Leap : MovesPolicy.Swipe;
        long other = leap ? MovesPolicy.Swipe : MovesPolicy.Leap;
        int trigger = Start + (leap ? 30 : 27);
        data.BodyAction.ActionLayerData.Id = new(leap ? ComboPolicy.BodyLeap : MovesPolicy.Throws[0]);
        data.BodyAction.UpperRequestId = 71;
        Drive(f, Target);
        Assert.True(pair.Second.Duo.IsArmedOrActive);
        f.Number = trigger;
        Drive(f, Target);
        Assert.Equal(1, data.Effects.Requests);
        Assert.Equal(clip, data.Action.ActionLayerData.Id.Value);
        Assert.Equal(leap, pair.Second.Duo.BonusRing);
        Assert.Equal(!leap, pair.Second.Duo.ForcedRanged);
        var before = Bytes(data);
        var controllers = pair;
        byte[] verified = null;
        for (int role = 0; role < 3; ++role)
        {
            data = MemoryMarshal.Read<LandingData>(before);
            pair = controllers;
            f.Verified = role == 0;
            f.Number = trigger + 1;
            if (replacement == 2) data.Action.ActionLayerData.Id = new(other);
            if (replacement != 0) data.Action.UpperRequestId = 72;
            Drive(f, role == 2 ? default : Target);
            if (replacement == 2)
            {
                data.Action.ActionLayerData.Id = new(clip);
                data.Action.UpperRequestId = 73;
            }
            if (replacement == 3)
            {
                data.Action.ActionLayerData.Id = default;
                data.Action.BaseLayerData.Id = new(clip);
                data.Action.CurrentExecutionRequestId = 74;
            }
            f.Number = trigger + 80;
            data.Action.ActionCtx.Time = new(leap ? LeapPoolTime : SpitReleaseTime);
            Drive(f, Target);
            Drive(f, Target);
            Assert.Equal(leap && replacement == 0 ? 1 : 0, data.Effects.Rings);
            Assert.Equal(leap ? 1 : 0, data.Effects.Pools);
            Assert.Equal(!leap && replacement == 0 ? 3 : 0, data.Effects.Released);
            Assert.Equal(data.Effects.Released, data.Effects.Spawns);
            Assert.Equal(trigger, pair.Second.Duo.LastComboFrame);
            Assert.Equal(replacement == 0, pair.Second.Duo.IsArmedOrActive);
            verified ??= Bytes(data);
            Assert.Equal(verified, Bytes(data));
        }
    }
}
