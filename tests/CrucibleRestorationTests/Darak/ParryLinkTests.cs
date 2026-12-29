using System;
using DarakDualBoss;
using Il2CppQuantum;
using Xunit;
using static Il2CppQuantum.HitReactionResolverSystem;

namespace DarakDualBossTests;

public unsafe class ParryLinkTests
{
    private const int Split = 44802;
    private static readonly EntityRef Body = new(11), Head = new(12);

    private static HitReactionInfo Original() => new()
    {
        ActionData = new ActionData { Guid = new(732) },
        ReactionType = HitReactionType.Ordinary,
        HitDirection = 47, ParryingEntity = new(3), KickbackScale = 1024
    };

    private static Frame Attach(LandingData* head, BindingPair* pair, bool promoted = true)
    {
        var f = new Frame { Data = head, Pair = pair, Number = Split, Promoted = promoted };
        Assert.True(CombatBinding.Ensure(f, Body, Head, false));
        if (promoted)
        {
            head->Controller.Data.Id = new(BattleAssets.CombatController);
            head->Controller.Enabled = true;
            pair->Second.MarkLanded();
            pair->Second.AiWoken();
            pair->Second.ReceiversRestored();
            f.Number += 320;
            pair->Second.Duo.ActiveKind = ComboPolicy.Kind.CrossLeap;
            pair->Second.Duo.Phase = 2;
            pair->Second.Ranged = pair->Second.Eruption = true;
        }
        return f;
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void StaggerUsesSeparateReactionAndNeverRecurses(bool parriedHead, bool verified)
    {
        LandingData data = default;
        BindingPair pair = default;
        var f = Attach(&data, &pair);
        f.Verified = verified;
        f.NestedReaction = (frame, actor) => Encounter.React(frame, actor, Original());
        var info = Original();
        var originalAction = info.ActionData;
        Encounter.React(f, parriedHead ? Head : Body, info);
        Assert.Equal(1, f.ReactionCount);
        Assert.Equal(parriedHead ? Body : Head, f.LastRecipient);
        Assert.Equal(parriedHead ? EncounterPolicy.BodyStagger : EncounterPolicy.HeadStagger,
            f.LastReaction.ActionData.Guid.Value);
        Assert.Equal(HitReactionType.Stagger, f.LastReaction.ReactionType);
        Assert.True(f.LastReaction.EnforceKickbackScale);
        Assert.Equal(0, f.LastReaction.KickbackScale);
        Assert.Equal(47, f.LastReaction.HitDirection);
        Assert.False(f.LastReaction.ParryingEntity.IsValid);
        Assert.Equal(121, f.LastDamage.Id);
        Assert.Equal(DamagePayloadResponseType.Taken, f.LastResponse.Type);
        Assert.Equal(1, pair.Second.CounterSeq);
        Assert.False(pair.Second.Ranged || pair.Second.Eruption || pair.Second.Duo.IsArmedOrActive);
        Assert.True(pair.Main.Senses.IsBlinded(f.TimeSinceStart.RawValue));
        Assert.NotSame(info, f.LastReaction);
        Assert.Same(originalAction, info.ActionData);
        Assert.Equal(1024, info.KickbackScale);
        Assert.False(info.EnforceKickbackScale);
        Assert.Equal(3ul, info.ParryingEntity.Raw);
        Assert.Equal(HitReactionType.Ordinary, info.ReactionType);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EmptyThrowLayersAndLateNpcCannotStartAStaggerOrChangeEitherController(
        bool parriedHead, bool hasNpc)
    {
        LandingData data = default;
        BindingPair pair = default;
        var f = Attach(&data, &pair, false);
        f.NpcReady = hasNpc ? Split : Split + 300;
        var original = pair;
        for (int tick = 0; tick < 296; tick++)
        {
            f.Number = Split + tick;
            f.Verified = tick % 2 == 0;
            f.ControllerReady = Split + 37;
            f.ActionReady = Split + 17;
            Encounter.React(f, parriedHead ? Head : Body, Original());
            Assert.Equal(0, f.ReactionCount);
            Assert.True(new ReadOnlySpan<byte>(&original, sizeof(BindingPair))
                .SequenceEqual(new ReadOnlySpan<byte>(&pair, sizeof(BindingPair))));
        }
    }

    [Theory]
    [InlineData(0)] // non-private target
    [InlineData(1)] // reverse link to another boss
    [InlineData(2)] // stale callback from a dead actor
    [InlineData(3)] // surviving controller has not woken yet
    [InlineData(4)] // NPC data temporarily absent
    [InlineData(5)] // partner already dead
    [InlineData(6)] // source and partner are the same actor
    public void CannotWriteAnUnconfirmedOrInactivePair(int fault)
    {
        LandingData data = default;
        BindingPair pair = default;
        var f = Attach(&data, &pair);
        switch (fault)
        {
            case 0: f.Foreign = true; break;
            case 1: pair.Second.Partner = 44; break;
            case 2: f.BodyAlive = false; break;
            case 3: pair.Second.BeginThrow(f.NativeTime); break;
            case 4: f.NpcReady = f.Number + 1; break;
            case 5: f.HeadAlive = false; break;
            case 6: pair.Main.Partner = Body.Raw; break;
        }
        var before = pair;
        Encounter.React(f, Body, Original());
        Assert.Equal(0, f.ReactionCount);
        Assert.True(new ReadOnlySpan<byte>(&before, sizeof(BindingPair))
            .SequenceEqual(new ReadOnlySpan<byte>(&pair, sizeof(BindingPair))));
    }

    [Fact]
    public void MissingActionCannotDispatchAnUnguardedNativeReaction()
    {
        LandingData data = default;
        BindingPair pair = default;
        var f = Attach(&data, &pair);
        f.ActionReady = f.Number + 1;
        Encounter.React(f, Body, Original());
        Assert.Equal(0, f.ReactionCount);
        Assert.Equal(1, pair.Second.CounterSeq);
        Assert.False(pair.Second.Duo.IsArmedOrActive);
        ++f.Number;
        Encounter.React(f, Body, Original());
        Assert.Equal(1, f.ReactionCount);
        Assert.Equal(1, pair.Second.CounterSeq);
    }

    [Theory]
    [InlineData(EncounterPolicy.Throw)]
    [InlineData(EncounterPolicy.BodyStagger)]
    [InlineData(EncounterPolicy.HeadStagger)]
    [InlineData(EncounterPolicy.BodyDeath)]
    [InlineData(EncounterPolicy.HeadDeath)]
    public void ExistingReactionOrThrowOnEitherLayerIsNotInterrupted(long protectedClip)
    {
        foreach (bool upper in new[] { true, false })
        {
            LandingData data = default;
            BindingPair pair = default;
            var f = Attach(&data, &pair);
            if (upper) data.Action.ActionLayerData.Id = new(protectedClip);
            else data.Action.BaseLayerData.Id = new(protectedClip);
            Encounter.React(f, Body, Original());
            Assert.Equal(0, f.ReactionCount);
        }
    }

    [Fact]
    public void ThrowingPartnerCallbackCannotLeavePropagationDisabled()
    {
        LandingData data = default;
        BindingPair pair = default;
        var f = Attach(&data, &pair);
        f.NestedReaction = (_, _) => throw new OperationCanceledException("mock interrupted reaction");
        var original = Original();
        var e = Assert.Throws<InvalidOperationException>(() => Encounter.React(f, Body, original));
        Assert.IsType<OperationCanceledException>(e.InnerException);
        f.NestedReaction = null;
        Encounter.React(f, Head, Original());
        Assert.Equal(2, f.ReactionCount);
        Assert.Equal(Body, f.LastRecipient);
        Assert.Equal(1, pair.Second.CounterSeq);
        Assert.Equal(732, original.ActionData.Guid.Value);
        Assert.Equal(3ul, original.ParryingEntity.Raw);
    }
}
