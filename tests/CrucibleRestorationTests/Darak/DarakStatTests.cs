using System;
using DarakDualBoss;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Xunit;

namespace Il2CppQuantum
{
    internal enum StatType { MaxHealth, Damage, PoiseDefense, PoiseDamage, BuildupThresholdCoefficient, Other }
}

namespace DarakDualBoss
{
    internal static unsafe partial class Encounter
    {
        internal static long Stat(Frame f, EntityRef entity, StatType type, long raw = 100)
        {
            FP result = new(raw);
            bool original = DarakMod.BlindBody;
            DarakMod.BlindBody = BattlePolicy.BuiltIn.BlindBody;
            try { ScaleStat(f, entity, type, ref result); }
            finally { DarakMod.BlindBody = original; }
            return result.RawValue;
        }
    }
}

namespace DarakDualBossTests
{
    public sealed unsafe class DarakStatTests
    {
        private const int Split = 44802;
        private static readonly EntityRef Head = new(12);

        private static void Check(Frame f, bool plague)
        {
            Assert.Equal(plague ? 475 : 340, Encounter.Stat(f, Head, StatType.MaxHealth));
            Assert.Equal(plague ? 180 : 160, Encounter.Stat(f, Head, StatType.Damage));
            Assert.Equal(175, Encounter.Stat(f, Head, StatType.BuildupThresholdCoefficient));
            Assert.Equal(65636, Encounter.Stat(f, Head, StatType.PoiseDefense));
            Assert.Equal(23038, Encounter.Stat(f, Head, StatType.PoiseDamage));
            Assert.Equal(100, Encounter.Stat(f, Head, StatType.Other));
        }

        [Theory]
        [InlineData(false, 0, 31)]
        [InlineData(true, 0, 31)]
        [InlineData(false, 31, 0)]
        [InlineData(true, 31, 0)]
        [InlineData(false, 322, 295)]
        [InlineData(true, 322, 295)]
        public void HeadStatsStayConstantAcrossSpawnScopeAndLateController(bool plague, int bodyDelay, int headDelay)
        {
            BindingPair pair = default;
            LandingData data = default;
            data.Child = new(81);
            var coord = Encounter.NewDarak(plague ? Encounter.PlagueCoordinator : Encounter.TrialCoordinator);
            var f = new Frame { Number = Split, Pair = &pair, Data = &data, Coordinator = &coord,
                BodyReady = Split + bodyDelay, HeadReady = Split + headDelay, Plague = plague };
            Encounter.Phase(f, current =>
            {
                var parent = current.Coordinator->_Agents_;
                Encounter.Spawn(current, plague ? EncounterPolicy.Body : EncounterPolicy.PlaguedBody, parent, true, default);
                var selected = Encounter.Spawn(current, plague ? EncounterPolicy.PlaguedBody : EncounterPolicy.Body,
                    parent, true, new(11));
                Assert.Equal(plague ? SessionPolicy.PlagueNpc : SessionPolicy.NormalNpc, selected);
                current.Coordinator->Body = new(11);
                Encounter.Spawn(current, EncounterPolicy.Head, parent, false, Head);
                current.Coordinator->Phase = 2;
                Check(current, plague);
            });
            Check(f, plague);
            f.Pointer = new IntPtr(27);
            for (int tick = 1; tick <= headDelay + 1; ++tick)
            {
                ++f.Number;
                Check(f, plague);
                Encounter.Phase(f);
                Check(f, plague);
            }
            Assert.Equal(1, pair.HeadWrites);
            Assert.Equal(plague, pair.Second.Plague);
        }

        [Fact]
        public void EveryPrivateIndexMustBeUnambiguousAndPositive()
        {
            int valid = 0;
            for (int normal = -1; normal <= 4; ++normal)
            for (int head = -1; head <= 4; ++head)
            for (int plague = -1; plague <= 4; ++plague)
            for (int second = -1; second <= 4; ++second)
            {
                var indices = new DarakNpcIndices(normal, head, plague, second);
                var ids = new[] { normal, head, plague, second };
                Array.Sort(ids);
                bool usable = ids.AsSpan().SequenceEqual(new[] { 1, 2, 3, 4 });
                Assert.Equal(usable, indices.Valid);
                Assert.Equal(usable, indices.Signature != "unavailable");
                if (usable) ++valid;
                for (int i = -1; i <= 5; ++i)
                {
                    bool owned = indices.Identify(i, out bool isHead, out bool isPlague);
                    Assert.Equal(usable && i is >= 1 and <= 4, owned);
                    if (!owned) continue;
                    Assert.Equal(i == head || i == second, isHead);
                    Assert.Equal(i == plague || i == second, isPlague);
                }
            }
            Assert.Equal(24, valid);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void VariantCannotLeakFromAnUnrelatedSpawnOnTheSameFrame(bool plague)
        {
            BindingPair pair = default;
            LandingData data = default;
            data.SpawnedHeadIndex = plague ? BattleAssets.PlagueHeadIndex : BattleAssets.HeadIndex;
            var coord = Encounter.NewDarak();
            var f = new Frame { Number = Split, Pair = &pair, Data = &data, Coordinator = &coord,
                HeadReady = Split + 31, Plague = !plague };
            Encounter.Phase(f, current =>
            {
                Encounter.Spawn(current, plague ? EncounterPolicy.Body : EncounterPolicy.PlaguedBody,
                    current.Coordinator->_Agents_, true, new(11));
                Check(current, plague);
            });
            Check(f, plague);
            f.Foreign = true;
            Assert.Equal(100, Encounter.Stat(f, Head, StatType.MaxHealth));
            f.Foreign = false;
            f.AssetsReady = false;
            Assert.Equal(100, Encounter.Stat(f, Head, StatType.Damage));
            f.AssetsReady = true;
            f.NpcReady = Split + 1;
            Assert.Equal(100, Encounter.Stat(f, Head, StatType.MaxHealth));
            ++f.Number;
            Check(f, plague);
        }

        [Fact]
        public void AlreadyBoundPlagueControllerOnEarlierHeadIdentityRetainsItsVariantAfterRestore()
        {
            BindingPair pair = default;
            pair.Second = UnboundPolicy.State.Create(12, 11);
            pair.Second.Plague = true;
            LandingData data = default;
            data.SpawnedHeadIndex = BattleAssets.HeadIndex;
            var f = new Frame { Number = Split + 31, Pair = &pair, Data = &data };
            Check(f, true);
            Assert.Equal(0, pair.HeadWrites);
            Assert.Equal(100, Encounter.Stat(f, default, StatType.Damage));
        }
    }
}
