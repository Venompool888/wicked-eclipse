using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _levelComponentIndex = -1;

        private static void InstallBossRushCoop(PatchOwner harmony)
        {
            // 27653031 unique RVAs 0x3B9407C and 0x3B8E944. Never hook the
            // shared Level getter. Only observe the completed native assignment.
            PatchRequired(harmony, typeof(InfiniteDungeonDirector), "TeleportToNextSpawnPoint",
                new[] { typeof(Frame), typeof(RuntimeCharacterReference) }, typeof(void),
                prefix: nameof(PrefixBossRushTransfer));
            // Shared by both trials. Even the first room spawns through this
            // method, so quiet peers must use the same native call path.
            RuntimeHelpers.RunClassConstructor(typeof(LevelComponent).TypeHandle);
            PatchRequired(harmony, typeof(InfiniteDungeonBasePlaylistRuleDirector), "InitializeEnemyLevel",
                new[] { typeof(Frame), typeof(EntityRef) }, typeof(void), postfix: nameof(PostfixEnemyLevel));
        }

        // A fresh pool dive always starts at the first room. Once the party
        // moves on, only the single-character return path may join a survivor.
        private static bool CanStartBossRushFromPool(Frame frame)
        {
            if (!InfiniteDungeonAPI.IsCrucibleRunInProgress(frame)) return true;
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            for (int i = 0; i < roster.Count; i++)
            {
                var member = roster[i];
                if (member.IsInActiveRun && member.CompletedFloors != 0) return false;
            }
            return true;
        }

        private static int IdentifyBoss(Frame frame, EntityRef enemy)
        {
            for (int i = 1; i < BossRushPolicy.LastRoom; i++)
            {
                int primary = BossRushPolicy.BossInstance(i);
                if (primary != 0 && frame.GetNpcEntity(new PureId(primary)) == enemy) return i;
                int secondary = BossRushPolicy.SecondaryBossInstance(i);
                if (secondary != 0 && frame.GetNpcEntity(new PureId(secondary)) == enemy) return i;
            }
            return 0; // A summon, a second phase, or a spawner still being initialized.
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixBossRushTransfer(Frame __0)
        {
            if (!_installed || __0 == null) return true;
            try
            {
                // Consecutive BossC visits also call ForceReIntegrateNodeRecursively
                // after UpdateStreaming. Defer the entire native transition, before
                // FindNextFloorForPlayer can advance only the initiating character.
                if (__0.IsVerified) return true;
                var policy = Resolve(__0);
                if (!policy.IsCoop) return true;
                return CoopTrialPolicy.ExecutePredictedRushTransferGuard(
                    policy,
                    verified: false,
                    () => InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value,
                    ex => ReportRoomError("transfer", ex));
            }
            catch (Exception ex)
            {
                ReportRoomError("transfer", ex);
                return true;
            }
        }

        // GetRunLevel uses the frame's roster. Do not base enemy stats on a
        // local hero or call SetLevel / distribute scaling modifiers again.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixEnemyLevel(InfiniteDungeonBasePlaylistRuleDirector __instance, Frame __0, EntityRef __1)
        {
            if (!_installed || __0 == null || __instance == null || !__1.IsValid) return;
            try
            {
                if (!__0.IsVerified || __instance.Id.Value != BossRushPolicy.Rule ||
                    !IsBossRush(__0) || !SessionSafetyGate.ResolveFrame(__0, _config).IsCoop) return;
                int floor = CurrentBossRoom(__0);
                if (BossRushPolicy.BossNugget(floor) == 0) return;

                ulong* blocks = stackalloc ulong[8];
                int index = ResolveComponentIndex<LevelComponent>(ref _levelComponentIndex);
                if (!TryGetComponentSetBlocks(__0, __1, blocks) || !IsComponentBitSet(blocks, index) ||
                    !ComponentSizeMatches(Il2CppClassPointerStore<LevelComponent>.NativeClassPtr, sizeof(LevelComponent))) return;
                var data = (LevelComponent*)__0.GetPointer(__1, index, EcsAccess.Read);
                if (data == null) return;
                int level = unchecked(data->m_level + data->m_levelOffset);
                int boss = IdentifyBoss(__0, __1);
                _logBuffer?.EnqueueInfo($"[boss-level] frame={__0.Number} hero={__1.Index} index={floor} " +
                    $"level={level} offering={InfiniteDungeonAPI.GetOfferingLevel(__0)} boss={boss}");
                if (boss != 0 && boss != floor)
                    _logBuffer?.EnqueueWarning($"[boss-rush] Unexpected encounter: frame={__0.Number} index={floor} boss={boss}");
            }
            catch (Exception ex) { ReportRoomError("level", ex); }
        }
    }
}
