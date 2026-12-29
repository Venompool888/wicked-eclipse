using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using static DarakDualBoss.MovesPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBoss;

internal static class HeadSetup
{
    // All inputs, including the donor of the lock-on receiver, are private deep copies.
    internal static void Configure(NpcGenericData npc, NpcEntityData entity, NpcEntityData donorMutant,
        GenericBossAiControllerData ai, MovementData movement, DamageResolverData headResolver)
    {
        // Keep the head's original hit/death resolver and its flight collider and character
        // controller. Only the live entity changes to combat physics after the throw ends.
        var receivers = donorMutant.DamageReceiversConfigs;
        if (receivers == null || receivers.Length != 1 || receivers[0] == null)
            throw new InvalidOperationException("Unexpected Darak damage receiver layout.");
        var receiver = receivers[0];
        receiver.CanBeTargetLocked = true;
        receiver.TargetLockId = 0;
        receiver.LocalPosition = default;
        receiver.LocalRotation = default;
        receiver.RelativeToJointWithName = string.Empty;
        var shape = receiver.Shape;
        shape.ColliderType = PhysicsColliderType.Cylinder;
        shape.Center = default;
        shape.Radius = Fixed(85, 100);
        shape.CylinderHeight = Fixed(16, 10);
        shape.PlaceBottomOnGround = true;
        receiver.Shape = shape;
        entity.DamageReceiversConfigs = receivers;
        entity.IsBoss = true;
        entity.Immovable = false;
        entity.MovementData = new AssetRefMovementData { Id = movement.Guid };
        headResolver.StaggerHitReaction = new AssetRefActionData { Id = new AssetGuid { Value = EncounterPolicy.HeadStagger } };
        entity.DamageResolverData = new AssetRefDamageResolverData { Id = headResolver.Guid };
        entity.ParriedHitReaction = new AssetRefActionData { Id = new AssetGuid { Value = EncounterPolicy.HeadStagger } };

        // The head has no walking animation. Movement comes from the two attack clips.
        movement.MaxPlanarSpeed = default;
        movement.RotationChangeSpeed = Fixed(200);
        ai.AffixMoveset = default;
        if (ai.DeathTauntConfig != null) ai.DeathTauntConfig.Enabled = false;
        if (ai.RangedRetaliationConfig != null) ai.RangedRetaliationConfig.Enabled = false;
        if (ai.UnlockActions != null)
            ai.UnlockActions.Actions = new Il2CppReferenceArray<UnlockActionSelection>(0);
        ai.IdleConfig.WalkSpeed = default;
        ai.IdleConfig.PatrolSpeed = default;
        var senses = ai.PerceptionData;
        senses.VisionRadius = Fixed(60);
        senses.HearingRadiusLoud = Fixed(60);
        senses.VisionAngle = Fixed(360);
        senses.MaxDistanceFromOrigin = default;
        var combat = ai.CombatConfig;
        combat.AggroAction = default;
        combat.FirstCombatActionDelay = new FPVector2 { X = Fixed(8, 10), Y = Fixed(12, 10) };
        combat.MainCombatSpeed = default;
        combat.AcceptanceDist = Fixed(100);
        combat.OrientBypassAngle = Fixed(181);
        combat.OrientAcceptanceAngle = Fixed(181);
        // OrientToTask dereferences the distance curve on every entry.
        combat.OrientAnglesMulByDist = BalanceCurve.CreateSingleValueCurve(Fixed(1))
            ?? throw new InvalidOperationException("Missing head orientation curve.");
        combat.ForceOrientToVelocity = false;
        combat.AllowActionBasedTurns = false;
        combat.StrafeConfig.EnableStrafe = false;
        combat.ChaseConfig.EnableChase = false;
        if (DarakMod.UseUnbound)
        {
            if (ai.RangedRetaliationConfig != null)
            {
                ai.RangedRetaliationConfig.Enabled = true;
                ai.RangedRetaliationConfig.MinRangedHits = DarakMod.Balanced ? 5 : 3;
                ai.RangedRetaliationConfig.MaxDistance = Fixed(45);
                ai.RangedRetaliationConfig.RaycastCheck = false;
            }
            combat.FirstCombatActionDelay = default;
        }
        ConfigureAttacks(ai.ActionList);

        NpcSetupPolicy.Attach(npc, entity, ai);
    }

    private static void ConfigureAttacks(ActionListContainer list)
    {
        // The first donor group has two initialized selections, gated to multiplayer.
        // Replace both selections and remove all phase, party and weapon requirements.
        var groups = list.ActionGroups;
        if (groups == null || groups.Length == 0 || groups[0].Actions?.Length != 2)
            throw new InvalidOperationException("Unexpected Darak action group layout.");
        var group = groups[0];
        Enable(group.DebugParams, "Darak Head");
        group.Conditions = new Il2CppStructArray<ConditionData>(0);
        // Keep the native object graph from the cloned donor, including
        // initialized cooldown containers. Never reuse one selection twice.
        var moves = Moves(DarakMod.Balanced);
        var actions = new Il2CppReferenceArray<ActionSelection>(moves.Length);
        var slots = actions.Cast<Il2CppSystem.Array>();
        int count = 0;
        foreach (var donor in groups)
        {
            foreach (var entry in donor.Actions)
            {
                if (count == moves.Length) break;
                ConfigureMove(entry, DarakMod.BlindBody ? BlindPolicy.Pursuit(moves[count]) : moves[count]);
                slots.SetValue(entry, count++);
            }
            if (count == moves.Length) break;
        }
        if (count != moves.Length) throw new InvalidOperationException("Insufficient head selections.");
        group.Actions = actions;

        // The interop getter boxes ActionSelectionGroup. Publish the edited value through
        // the native array API so its managed references receive the GC write barrier.
        var single = new Il2CppReferenceArray<ActionSelectionGroup>(1);
        single.Cast<Il2CppSystem.Array>().SetValue(group, 0);
        if (single[0].Conditions?.Length != 0 || single[0].Actions?.Pointer != actions.Pointer)
            throw new InvalidOperationException("Darak head group did not round-trip.");
        list.Conditions = new Il2CppStructArray<ConditionData>(0);
        list.ActionGroups = single;
    }

    private static void ConfigureMove(ActionSelection action, Move move)
    {
        SetAttack(action, move.Clip, "Darak Head " + move.Name, FP.FromRaw(Raw(move.From)),
            FP.FromRaw(Raw(move.To)), move.Angle, move.Weight, FP.FromRaw(Scale((int)Raw(move.Cooldown), DarakMod.CooldownPercent)));
        var selection = action.SelectionParams;
        var delay = selection.Cooldown;
        if (move.Retaliate) delay.Flags |= CooldownFlags.RangedRetaliation;
        var cooldown = delay.BaseCooldown;
        cooldown.VariationFrac = FP.FromRaw(DarakMod.Balanced ? 16384 : 7864);
        delay.BaseCooldown = cooldown;

        if (move.When != Reaction.None)
        {
            var extra = move.When switch
            {
                Reaction.Hit => Condition(ConditionType.TimeSinceHitTakenFromEnemy, 2, 0, Raw(1.2m)),
                Reaction.Healing => Condition(ConditionType.TargetPlayerIsHealing, 0),
                Reaction.Kited => Condition(ConditionType.TimeKited, 1, Raw(DarakMod.Balanced ? 3.5m : 2.0m)),
                Reaction.LowHealth => Condition(ConditionType.TargetHealthFrac, 2, 0, Raw(.4m)),
                Reaction.Idle => Condition(ConditionType.TimeSinceLastActionEnded, 1, Raw(DarakMod.Balanced ? 1.2m : 0.40m)),
                _ => throw new ArgumentOutOfRangeException()
            };
            var original = selection.Conditions;
            var next = new Il2CppStructArray<ConditionData>(original.Length + 1);
            for (int i = 0; i < original.Length; i++) next[i] = original[i];
            next[original.Length] = extra;
            selection.Conditions = next;
        }
        if (move.Combo == 0) return;
        var follow = new ComboParams
        {
            Action = new AssetRefCommonActionData { Id = new AssetGuid { Value = Swipe } },
            Probability = FP.FromRaw(Raw(move.Combo)),
            IgnoreTarget = false, Skippable = false,
            Timeout = move.FollowDelay > 0 ? (NullableFP)FP.FromRaw(move.FollowDelay) : default,
            Conditions = new Il2CppStructArray<ConditionData>(1)
                { [0] = Condition(ConditionType.Distance, 2, 0, move.FollowRange) }
        };
        var combo = new Il2CppReferenceArray<ComboParams>(1);
        combo.Cast<Il2CppSystem.Array>().SetValue(follow, 0);
        action.ComboParams = combo;
    }

    private static ConditionData Condition(ConditionType type, int bits, long min = 0, long max = 0) =>
        new() { Parameter = type, PackedBits = bits, Fp0 = FP.FromRaw(min), Fp1 = FP.FromRaw(max) };

    private static void Enable(ActionDebugParams debug, string name)
    {
        if (debug == null) return;
        debug.Name = name;
        debug.Mute = false;
        debug.Solo = false;
    }

    private static void SetAttack(ActionSelection action, long id, string name, FP min, FP max,
        int angle, int weight, FP cooldown)
    {
        Enable(action.DebugParams, name);
        action.Data = new AssetRefCommonActionData { Id = new AssetGuid { Value = id } };
        action.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
        var selection = action.SelectionParams;
        selection.SelectionChance = Fixed(1);
        selection.BaseWeight = Fixed(weight);
        selection.Additives = new Il2CppStructArray<WeightData>(0);
        selection.Multipliers = new Il2CppStructArray<WeightData>(0);
        // Quantum distance comparisons use 2 for <= max and 3 for min <= distance <= max.
        var dist = new ConditionData
        {
            Parameter = ConditionType.Distance, Fp0 = min, Fp1 = max,
            PackedBits = Move.DistanceBits(min.RawValue),
        };
        // ConditionType.Angle is the full cone width; omit it for native 360-degree attacks.
        selection.Conditions = angle >= 360
            ? new Il2CppStructArray<ConditionData>(1) { [0] = dist }
            : new Il2CppStructArray<ConditionData>(2)
            {
                [0] = new ConditionData { Parameter = ConditionType.Angle, Fp0 = Fixed(angle) },
                [1] = dist,
            };
        var delay = selection.Cooldown;
        delay.Flags = CooldownFlags.IgnoreCoopMulti;
        delay.ReceiveChannels = CooldownChannel.None;
        delay.InitialCooldownTemp = default;
        delay.CooldownEvents = new Il2CppStructArray<CooldownEventData>(0);
        delay.BaseCooldown = new VariableCooldown { BaseValue = cooldown };
    }

    internal static void TuneTree(Il2CppQuantum.Tree tree)
    {
        var nodes = tree.m_nodes;
        bool hasLeap = false, hasSwipe = false;
        for (int i = 0; i < nodes.Count; i++)
        {
            var task = nodes[i]?.TryCast<MeleeAttackTask>();
            if (task?.MeleeAttack == null) continue;
            long id = task.MeleeAttack.Guid.Value;
            if (id == Leap) hasLeap = true;
            else if (id == Swipe) hasSwipe = true;
            else throw new InvalidOperationException("Unexpected donor melee attack in Darak head tree.");
            if (DarakMod.UseUnbound && id == Swipe && task.Parent?.TryCast<ActionComboSequence>() is { } combo &&
                combo.Children.Count > 0 && combo.Children[0]?.TryCast<MeleeAttackTask>()?.MeleeAttack?.Guid.Value == Swipe)
                task.SpeedScale = FP.FromRaw(74711);
            task.RootMotionStretchMode = MeleeAttackTaskBase.RootMotionStretchModes.None;
        }
        if (!hasLeap || !hasSwipe)
            throw new InvalidOperationException("Darak head tree requires both Leap and Swipe.");
    }

    private static FP Fixed(int numerator, int denominator = 1) =>
        new() { RawValue = (65536L * numerator + denominator / 2) / denominator };
}
