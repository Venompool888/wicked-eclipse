using CrucibleRestoration;
using DarakDualBoss;
using Xunit;

namespace DarakDualBossTests;

public class BattlePolicyTests
{
    [Fact]
    public void FreshInstallUsesAllNineTacticsAndCombatFeatures()
    {
        var rules = BattlePolicy.BuiltIn;
        Assert.True(rules.UseUnbound);
        Assert.True(rules.Multiplayer);
        Assert.True(rules.Balanced);
        Assert.Equal(9, rules.HeadActions);
        Assert.True(rules.BlindBody);
        Assert.True(rules.PairRhythm);
        Assert.True(rules.SynapseEscalation);
        Assert.True(rules.DuoCombos);
        Assert.True(rules.ParryLink);
        Assert.True(rules.PoisonPool);
        Assert.True(rules.SurvivorEnrage);
        Assert.True(rules.HeadAudio);
        Assert.False(rules.Diagnostics);
        Assert.Equal(7 * UnboundPolicy.One, rules.MemoryDuration);
        Assert.Equal(100, rules.CooldownPercent);
        Assert.Equal(100, rules.HeadDamage);
        Assert.Equal(100, rules.HeadHealth);
    }

    [Theory]
    [InlineData(true, 1, 0)]
    [InlineData(false, 1, 1)]
    [InlineData(false, 3, 3)]
    [InlineData(false, 3, 2)]
    [InlineData(false, 4, 4)]
    public void SoloAndSharedWorldsUseTheSameKitAndStats(bool offline, int active, int connected)
    {
        var rules = BattlePolicy.BuiltIn;
        Assert.True(SessionPolicy.Prepare(offline, rules.Multiplayer, false));
        Assert.True(SessionPolicy.CanTransform(offline, rules.Multiplayer, false, active, connected));
        Assert.Equal(9, rules.HeadActions);
        Assert.Equal(11500, rules.Scale(SurvivorPolicy.Stat.Health, 10000, false, false, false));
        Assert.Equal(34000, rules.Scale(SurvivorPolicy.Stat.Health, 10000, true, false, false));
        Assert.Equal(47500, rules.Scale(SurvivorPolicy.Stat.Health, 10000, true, true, false));
        Assert.False(SessionPolicy.CanTransform(offline, rules.Multiplayer, true, active, connected));
    }

    [Fact]
    public void NoPublicConstructorOrWritableOverridesCanReplaceTheBuiltInKit()
    {
        Assert.Empty(typeof(BattlePolicy).GetConstructors());
        var properties = typeof(BattlePolicy).GetProperties(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic);
        Assert.NotEmpty(properties);
        Assert.All(properties, property => Assert.False(property.CanWrite, property.Name));
    }

    [Fact]
    public void RuntimeParityReportsTheRegisteredKitAndDetectsMissingOrReorderedContent()
    {
        var runtime = new CoopRuntimeStatus(4096, 4096, true, true);
        CoopConfigParityInfo Parity(string signature) =>
            CoopConfigParity.ComputeRuntime(EchoTrialConfig.CreateDefault(), runtime, signature);
        var ready = Parity(new DarakNpcIndices(11, 12, 13, 14).Signature);
        Assert.Contains("darak=blind-v3/11/12/13/14", ready.Flags);
        Assert.NotEqual(ready.Hash, Parity("blind-v1/11/12/13").Hash);
        Assert.NotEqual(ready.Hash, Parity("blind-v2/11/12/13").Hash);
        Assert.NotEqual(ready.Hash, Parity(new DarakNpcIndices(12, 11, 13, 14).Signature).Hash);
        Assert.NotEqual(ready.Hash, Parity(new DarakNpcIndices(11, 14, 13, 12).Signature).Hash);
        Assert.NotEqual(ready.Hash, Parity("off").Hash);
        Assert.NotEqual(ready.Hash, Parity("unavailable").Hash);
        Assert.NotEqual(ready.Hash, Parity(null).Hash);
        Assert.Equal("unavailable", new DarakNpcIndices(0, 12, 13, 14).Signature);
        Assert.Equal("unavailable", new DarakNpcIndices(11, 11, 13, 14).Signature);
        Assert.Equal("unavailable", new DarakNpcIndices(11, 12, 13, 0).Signature);
        Assert.Equal("unavailable", new DarakNpcIndices(11, 12, 13, 13).Signature);
    }
}
