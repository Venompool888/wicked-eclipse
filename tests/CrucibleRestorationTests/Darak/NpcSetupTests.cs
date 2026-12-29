using System;
using DarakDualBoss;
using Il2CppQuantum;
using Xunit;
using static DarakDualBoss.SessionPolicy;

namespace Il2CppQuantum
{
    internal struct AssetRefEntityData { public AssetGuid Id; }
    internal struct AssetRefAiControllerData { public AssetGuid Id; }
    internal sealed class NpcEntityData
    {
        internal AssetGuid Guid;
        internal bool EnableCulling;
    }
    internal sealed class AiControllerData
    {
        internal AssetGuid Guid;
        internal bool EnableCulling;
    }
    internal sealed class NpcGenericData
    {
        internal AssetGuid Guid;
        internal AssetRefEntityData EntityData;
        internal AssetRefAiControllerData ControllerData;
        internal AssetRefEntityData EntityDataAssetRef => EntityData;
        internal AssetRefAiControllerData ControllerDataAssetRef => ControllerData;
    }
}

namespace DarakDualBossTests
{
    public sealed class NpcSetupTests
    {
        [Theory]
        [InlineData(HeadNpc, OriginalHeadEntity, HeadEntity, HeadAi, true)]
        [InlineData(PlagueHeadNpc, OriginalHeadEntity, HeadEntity, HeadAi, true)]
        [InlineData(NormalNpc, OriginalNormalEntity, NormalEntity, NormalAi, false)]
        [InlineData(PlagueNpc, OriginalPlagueEntity, PlagueEntity, PlagueAi, true)]
        public void ClonedCombatantsNeverNeedPerFrameCullingRequests(long id, long original, long actor,
            long controller, bool donorCulling)
        {
            var npc = new NpcGenericData { Guid = new(id), EntityData = new() { Id = new(original) } };
            var entity = new NpcEntityData { Guid = new(actor), EnableCulling = donorCulling };
            var ai = new AiControllerData { Guid = new(controller), EnableCulling = true };
            NpcSetupPolicy.Attach(npc, entity, ai);
            Assert.False(entity.EnableCulling);
            Assert.False(ai.EnableCulling);
            Assert.Equal(actor, npc.EntityData.Id.Value);
            Assert.Equal(controller, npc.ControllerData.Id.Value);
            Assert.NotEqual(original, actor);
            Assert.Equal(original, Prefab(actor));
            Assert.Equal(original, Prefab(original));
        }

        [Fact]
        public void RejectsSharedOrMismatchedInputsBeforeChangingAnyAsset()
        {
            for (int fault = 0; fault < 5; ++fault)
            {
                long source = fault == 1 ? OriginalHeadEntity : OriginalPlagueEntity;
                var npc = new NpcGenericData
                {
                    Guid = new(fault == 0 ? EncounterPolicy.PlaguedBody : PlagueNpc),
                    EntityData = new() { Id = new(source) }
                };
                var entity = new NpcEntityData
                {
                    Guid = new(fault == 2 ? OriginalPlagueEntity : fault == 3 ? NormalEntity : PlagueEntity),
                    EnableCulling = true
                };
                var ai = new AiControllerData { Guid = new(fault == 4 ? NormalAi : PlagueAi), EnableCulling = true };
                Assert.Throws<InvalidOperationException>(() => NpcSetupPolicy.Attach(npc, entity, ai));
                Assert.True(entity.EnableCulling && ai.EnableCulling);
                Assert.Equal(source, npc.EntityData.Id.Value);
                Assert.Equal(0, npc.ControllerData.Id.Value);
            }
        }
    }
}
