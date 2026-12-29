using System;
using Il2CppQuantum;
using static DarakDualBoss.SessionPolicy;

namespace DarakDualBoss;

// Configure detached clones once, before they enter the asset table. The
// simulation must not acquire extra culling references on verified frames.
internal static class NpcSetupPolicy
{
    internal static void Attach(NpcGenericData npc, NpcEntityData entity, AiControllerData ai)
    {
        var (original, actor, controller) = npc.Guid.Value switch
        {
            HeadNpc or PlagueHeadNpc => (OriginalHeadEntity, HeadEntity, HeadAi),
            NormalNpc => (OriginalNormalEntity, NormalEntity, NormalAi),
            PlagueNpc => (OriginalPlagueEntity, PlagueEntity, PlagueAi),
            _ => throw new InvalidOperationException("Expected a private Darak NPC.")
        };
        if (npc.EntityData.Id.Value != original || entity.Guid.Value != actor || ai.Guid.Value != controller)
            throw new InvalidOperationException("Unexpected Darak entity or controller identity.");
        entity.EnableCulling = false;
        ai.EnableCulling = false;
        npc.EntityData = new AssetRefEntityData { Id = entity.Guid };
        npc.ControllerData = new AssetRefAiControllerData { Id = ai.Guid };
        if (npc.EntityDataAssetRef.Id.Value != actor || npc.ControllerDataAssetRef.Id.Value != controller ||
            entity.EnableCulling || ai.EnableCulling)
            throw new InvalidOperationException("NPC did not retain private Darak attachments.");
    }
}
