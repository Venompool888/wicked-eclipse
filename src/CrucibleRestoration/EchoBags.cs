using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _instanceIndex = -1;
        private static int _instanceTypeIndex = -1;
        private static HookCircuitBreaker _recoveryBreaker;
        private static bool RecoveryEnabled => _config.DropEchoBag || _config.KeepEchoBoons;

        // The first-floor signal also grants starting currency. Scope the
        // suppression to the synchronous signal for the returning hero alone.
        [ThreadStatic] private static (IntPtr Frame, int Owner) _returningToFirstFloor;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixFirstFloorAward(Frame __0, RuntimeCharacterReference __1) =>
            _returningToFirstFloor.Frame == IntPtr.Zero || __0 == null ||
            _returningToFirstFloor.Frame != __0.Pointer || _returningToFirstFloor.Owner != __1.Raw;

        // Store the claim in the Quantum frame. A client joining mid-run must see
        // exactly the same uncollected amounts as the original participants.
        private static EchoRecoveryState* Recovery(Frame frame, EcsAccess access, ulong createFor = 0)
        {
            var initial = EchoRecoveryState.Create(createFor);
            var data = (EchoRecoveryState*)TrialStorage(frame, access, createFor == 0 ? null : &initial);
            return data != null && data->Owned ? data : null;
        }

        // Both playlists use the trial's 128-byte slot. Never initialize an
        // occupied component. Each reader checks its own tag before use.
        private static void* TrialStorage(Frame frame, EcsAccess access, void* initial = null)
        {
            var entity = InfiniteDungeonAPI.StateEntity(frame);
            ulong* blocks = stackalloc ulong[8];
            if (!entity.IsValid || !TryGetComponentSetBlocks(frame, entity, blocks)) return null;
            int index = ResolveComponentIndex<EntityInstanceData128Component>(ref _instanceIndex);
            int type = ResolveComponentIndex<EntityInstanceDataTypeComponent>(ref _instanceTypeIndex);
            if ((uint)index >= 512 || (uint)type >= 512 || IsComponentBitSet(blocks, type) ||
                sizeof(RushGroundState) != 128 || sizeof(EchoRecoveryState) != 128 ||
                !ComponentSizeMatches(Il2CppClassPointerStore<EntityInstanceData128Component>.NativeClassPtr, 128))
                return null;
            if (!IsComponentBitSet(blocks, index))
            {
                if (initial == null || access != EcsAccess.Write || !frame.IsVerified) return null;
                if (frame.Set(entity, index, initial) != SetResult.ComponentAdded) return null;
            }
            return frame.GetPointer(entity, index, access);
        }

        private static ulong RecoveryRun(Frame frame) =>
            _config.AllowCoopReentry && IsSharedFirstRun(frame) ? InfiniteDungeonAPI.GetRunId(frame) : 0;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTrialDeath(Frame __0, EntityRef __1)
        {
            if (!_installed) return;
            try
            {
                if (__0 == null || !__0.IsVerified || !__1.IsValid) return;
                ulong run = RecoveryRun(__0);
                if (run == 0) return;
                var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                if (!character.IsValid || !TryReadHero(__0, __1, character, out var hero)) return;
                // Being downed is reversible. In the rescue arena only commit
                // the new death at the checkpoint, keeping an older bag intact.
                if (hero.Rescuable || (TryGetEchoKnightFight(__0, __1, out var fighters) && fighters.Has(character)))
                    return;
                RecordDrop(__0, run, character, hero.LastDeath);
            }
            catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
        }

        private static void RecordDrop(Frame frame, ulong run, RuntimeCharacterReference character, FPVector3 position)
        {
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            int slot = FindCharacterSlot(roster, character);
            if (slot < 0 || !roster[slot].IsInActiveRun) return;
            int floor = InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, position, out bool lobby);
            if (lobby || floor <= 0) return;
            int amount = _config.DropEchoBag ? roster[slot].ExperiencePoints : 0;
            var state = Recovery(frame, EcsAccess.Write, amount > 0 || _config.KeepEchoBoons ? run : 0);
            if (state == null)
            {
                if (amount > 0 || _config.KeepEchoBoons)
                    _logBuffer?.EnqueueWarning("[echo-recovery] Trial instance storage unavailable.");
                return;
            }
            if (state->Run != run)
            {
                var expired = *state;
                *state = EchoRecoveryState.Create(run);
                ReleaseAllBoons(frame, expired);
                state = Recovery(frame, EcsAccess.Write);
                if (state == null) return;
            }
            var slots = EchoRecoveryState.Slots(ref *state);
            int index = EchoRecoveryState.Find(slots, character.Raw, true);
            if (index < 0) return;
            var bag = EchoBag.Drop(character.Raw, floor, amount,
                position.X.RawValue, position.Y.RawValue, position.Z.RawValue);
            var replaced = slots[index];
            slots[index] = bag;
            ReleaseBoons(frame, run, replaced);
            if (_config.KeepEchoBoons)
                CaptureBoons(frame, run, character, roster[slot], floor, index);
            if (bag.Amount > 0)
                _logBuffer?.EnqueueInfo($"[echo-bag] frame={frame.Number} floor={floor} dropped={bag.Amount}");
        }

        // Called before native checkpoint cleanup. A death that went directly
        // to respawn can still use LastDeathPosition and the original balance.
        private static void BeforeTrialRespawn(Frame frame, EntityRef entity, RespawnInfo info)
        {
            if (!RecoveryEnabled || !frame.IsVerified || info != RespawnInfo.RespawnAtCheckpoint) return;
            ulong run = RecoveryRun(frame);
            if (run == 0) return;
            var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(frame, entity);
            if (!character.IsValid) return;
            var state = Recovery(frame, EcsAccess.Read);
            if (state != null && state->Run == run)
            {
                var slots = EchoRecoveryState.Slots(ref *state);
                int index = EchoRecoveryState.Find(slots, character.Raw);
                if (index >= 0 && slots[index].Phase == EchoBagPhase.Fallen) return;
            }
            if (TryReadHero(frame, entity, character, out var hero))
                RecordDrop(frame, run, character, hero.LastDeath);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTrialEndRunOnRespawn(Frame __0, EntityRef __1)
        {
            if (!_installed || !_activeHeroRespawn.Active) return;
            try
            {
                if (__0 == null || !__0.IsVerified || !__1.IsValid ||
                    !_activeHeroRespawn.TryMatch(__0.Pointer, __1.Raw, out int infoValue)) return;
                var info = (RespawnInfo)infoValue;
                ulong run = RecoveryRun(__0);
                if (run == 0) return;
                var state = Recovery(__0, EcsAccess.Write);
                if (state == null || state->Run != run) return;
                var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                var slots = EchoRecoveryState.Slots(ref *state);
                int index = EchoRecoveryState.Find(slots, character.Raw);
                if (index < 0) return;
                var roster = InfiniteDungeonAPI.GetPerCharacterData(__0);
                int slot = FindCharacterSlot(roster, character);
                bool cleared = info == RespawnInfo.RespawnAtCheckpoint && slot >= 0 && !roster[slot].IsInActiveRun;
                var previous = slots[index];
                if (cleared && EchoBag.CanClearAmountOnRespawn(cleared, roster[slot].ExperiencePoints, previous.Phase))
                    slots[index].Amount = 0;
                slots[index].Respawn(cleared);
                if (EchoBag.ShouldReleaseBoonsAfterRespawn(previous, slots[index]))
                    ReleaseBoons(__0, run, previous);
            }
            catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
        }

        private static void AcceptRecovery(Frame frame, RuntimeCharacterReference character, int floor)
        {
            if (!RecoveryEnabled || !frame.IsVerified) return;
            var state = Recovery(frame, EcsAccess.Write);
            if (state == null || state->Run != InfiniteDungeonAPI.GetRunId(frame)) return;
            ulong run = state->Run;
            var slots = EchoRecoveryState.Slots(ref *state);
            int index = EchoRecoveryState.Find(slots, character.Raw);
            if (index < 0) return;
            var pending = slots[index];
            if (!pending.CanReturn(floor)) return;
            if (pending.BoonOffset == 0)
            {
                slots[index].CompleteReturn(floor, boonsCommitted: true);
                return;
            }
            // Validate destination and commit boon restoration BEFORE clearing
            // BoonOffset or freeing the archive handle. If restore fails here,
            // transition to PendingBoons so verified updates retry deterministically
            // and never strand the player's boons or currency bag in AtCheckpoint.
            if (!RestoreBoons(frame, run, character, pending))
            {
                var deferred = Recovery(frame, EcsAccess.Write);
                if (deferred != null && deferred->Run == run)
                {
                    var deferredSlots = EchoRecoveryState.Slots(ref *deferred);
                    int deferredIndex = EchoRecoveryState.Find(deferredSlots, character.Raw);
                    if (deferredIndex >= 0 && deferredSlots[deferredIndex].BoonOffset == pending.BoonOffset)
                    {
                        if (deferredSlots[deferredIndex].MarkPendingBoons(floor))
                            _logBuffer?.EnqueueWarning($"[echo-recovery] frame={frame.Number} floor={floor} deferred boons to PendingBoons");
                    }
                }
                return;
            }

            var refreshed = Recovery(frame, EcsAccess.Write);
            if (refreshed == null || refreshed->Run != run) return;
            var refreshedSlots = EchoRecoveryState.Slots(ref *refreshed);
            int refreshedIndex = EchoRecoveryState.Find(refreshedSlots, character.Raw);
            if (refreshedIndex < 0 || refreshedSlots[refreshedIndex].BoonOffset != pending.BoonOffset) return;
            int offset = refreshedSlots[refreshedIndex].CompleteReturn(floor, boonsCommitted: true);
            if (offset != 0)
                frame.HeapFree(new Ptr(offset));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTrialRecoveryUpdate(Frame __0)
        {
            if (!_installed) return;
            var breaker = _recoveryBreaker;
            try
            {
                if (__0 == null || !__0.IsVerified) return;
                var state = (EchoRecoveryState*)TrialStorage(__0, EcsAccess.Read);
                if (state == null || !state->Owned)
                {
                    if (!_config.HookBossRushCoop) return;
                    breaker = _rescueBreaker;
                    UpdateRushGround(__0, (RushGroundState*)state);
                    return;
                }
                ulong run = RecoveryRun(__0);
                if (run == 0 || state->Run != run)
                {
                    var expired = *state;
                    int instanceIndex = System.Threading.Volatile.Read(ref _instanceIndex);
                    if (instanceIndex >= 0 && __0.Remove(InfiniteDungeonAPI.StateEntity(__0), instanceIndex))
                        ReleaseAllBoons(__0, expired);
                    return;
                }

                var active = RuntimeCharacterDataAPI.FindAllActiveCharacters(__0);
                var roster = InfiniteDungeonAPI.GetPerCharacterData(__0);
                var snapshot = *state;
                var slots = EchoRecoveryState.Slots(ref snapshot);
                for (int i = 0; i < slots.Length; i++)
                {
                    var bag = slots[i];
                    if (bag.Owner == 0) continue;
                    var owner = new RuntimeCharacterReference { Raw = bag.Owner };
                    int slot = FindCharacterSlot(roster, owner);
                    if (slot < 0 || !active.Has(owner))
                    {
                        var orphan = Recovery(__0, EcsAccess.Write);
                        if (orphan != null)
                        {
                            EchoRecoveryState.Slots(ref *orphan)[i] = default;
                            ReleaseBoons(__0, run, bag);
                        }
                        continue;
                    }
                    if (bag.Phase == EchoBagPhase.PendingBoons)
                    {
                        if ((__0.Number % 30) != 0) continue;
                        var progressPending = roster[slot];
                        if (!progressPending.IsInActiveRun) continue;
                        var heroPending = RuntimeCharacterDataAPI.GetCharacterHero(__0, owner);
                        if (!TryReadHero(__0, heroPending, owner, out var pendingHero) || !pendingHero.Alive ||
                            TeleportAPI.IsTeleportingOrAboutToTeleport(__0, pendingHero.Player)) continue;
                        int currentFloor = progressPending.CompletedFloors + 1;
                        bool archiveMissing = false;
                        try { archiveMissing = FindBoons(__0, run, bag) == null; }
                        catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
                        bool restored = !archiveMissing && RestoreBoons(__0, run, owner, bag);
                        var completed = Recovery(__0, EcsAccess.Write);
                        if (completed == null || completed->Run != run) continue;
                        var completedSlots = EchoRecoveryState.Slots(ref *completed);
                        int completedIndex = EchoRecoveryState.Find(completedSlots, owner.Raw);
                        if (completedIndex < 0 || completedSlots[completedIndex].BoonOffset != bag.BoonOffset) continue;
                        if (archiveMissing || restored)
                        {
                            int freed = completedSlots[completedIndex].CompletePendingBoons(currentFloor, boonsCommitted: true);
                            if (freed != 0 && !archiveMissing)
                            {
                                try { __0.HeapFree(new Ptr(freed)); }
                                catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
                            }
                            if (archiveMissing)
                                _logBuffer?.EnqueueWarning($"[echo-recovery] frame={__0.Number} pending boon archive missing; unlocked bag floor={bag.Floor}");
                        }
                        else
                        {
                            int freed = completedSlots[completedIndex].RecordPendingBoonFailure(currentFloor, out bool exhausted);
                            if (exhausted)
                            {
                                if (freed != 0)
                                {
                                    var expiredBag = bag;
                                    expiredBag.BoonOffset = freed;
                                    try { ReleaseBoons(__0, run, expiredBag); }
                                    catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
                                }
                                _logBuffer?.EnqueueWarning($"[echo-recovery] frame={__0.Number} pending boons exhausted after {EchoBag.MaxPendingBoonAttempts} attempts; unlocked bag floor={bag.Floor}");
                            }
                        }
                        continue;
                    }
                    if (bag.Phase != EchoBagPhase.Returned) continue;
                    var progress = roster[slot];
                    if (!progress.IsInActiveRun || progress.CompletedFloors != bag.Floor - 1) continue;
                    var entity = RuntimeCharacterDataAPI.GetCharacterHero(__0, owner);
                    if (!TryReadHero(__0, entity, owner, out var hero) || !hero.Alive ||
                        TeleportAPI.IsTeleportingOrAboutToTeleport(__0, hero.Player)) continue;
                    var p = hero.Position;
                    int floor = InfiniteDungeonAPI.GetFloorIndexForPosition(__0, owner, p, out bool lobby);
                    if (!bag.TryCollect(owner.Raw, floor, !lobby, p.X.RawValue, p.Y.RawValue, p.Z.RawValue,
                        progress.ExperiencePoints, out int balance)) continue;

                    // AwardExperiencePoints would also increment the lifetime
                    // total and fire the earned signal a second time.
                    var writable = Recovery(__0, EcsAccess.Write);
                    if (writable == null) continue;
                    progress.ExperiencePoints = balance;
                    roster[slot] = progress;
                    EchoRecoveryState.Slots(ref *writable)[i] = default;
                    _logBuffer?.EnqueueInfo($"[echo-bag] frame={__0.Number} floor={bag.Floor} returned={bag.Amount}");
                }
            }
            catch (Exception ex) { RecordHookFailure(breaker, ex); }
        }

        // Unity runs on the main thread. This view never authorizes a pickup.
        internal static void UpdateBagView()
        {
            try
            {
                var frame = ViewFrame.ActiveNoAssertMaybeNull?.GetQtnVerified();
                var state = frame == null ? null : Recovery(frame, EcsAccess.Read);
                var markers = Array.Empty<EchoBagMarker>();
                if (state != null && state->Run == RecoveryRun(frame))
                {
                    int floor = InfiniteDungeonAPI.GetCurrentFloorIndex(frame);
                    var slots = EchoRecoveryState.Slots(ref *state);
                    int count = 0;
                    foreach (var bag in slots)
                        if (bag.Amount > 0 && bag.Floor == floor) count++;
                    if (count > 0)
                    {
                        markers = new EchoBagMarker[count];
                        int i = 0;
                        foreach (var bag in slots)
                            if (bag.Amount > 0 && bag.Floor == floor)
                                markers[i++] = new EchoBagMarker(bag.Owner, bag.X / 256f, bag.Y / 256f, bag.Z / 256f);
                    }
                }
                EchoBagView.Update(markers);
            }
            catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
        }
    }
}
