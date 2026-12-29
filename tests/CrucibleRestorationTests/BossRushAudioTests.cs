using System;
using System.Runtime.InteropServices;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed unsafe class BossRushAudioTests
    {
        // Native stand-ins so the test crosses the same x64 boundary without loading Wwise.
        private struct Calls
        {
            public uint Active, Queried, Played;
            public int Queries, Plays;
            public nint Sequence, Host, Transition;
        }

        [UnmanagedCallersOnly]
        private static byte Contains(nint manager, uint id)
        {
            if (manager == 0) return 1;
            var calls = (Calls*)manager;
            calls->Queries++;
            calls->Queried = id;
            return calls->Active == id ? (byte)1 : (byte)0;
        }

        [UnmanagedCallersOnly]
        private static int Play(nint manager, uint id, nint sequence, nint host, nint transition)
        {
            if (manager == 0) return 37;
            var calls = (Calls*)manager;
            calls->Plays++;
            calls->Played = id;
            calls->Sequence = sequence;
            calls->Host = host;
            calls->Transition = transition;
            return 37;
        }

        private static int Run(BossRushAudioPolicy policy, Calls* calls, long now, uint id) =>
            policy.Dispatch(now, &Contains, &Play, (nint)calls, id, 101, 202, 303);

        [Fact]
        public void OnlyBlockedRequestsReportTheResolvedEventAndNode()
        {
            var policy = new BossRushAudioPolicy();
            policy.Observe(CoopTrialPolicy.FirstPlaylist, TrialPhase.Open);
            var pending = new BossRushAudioTracePolicy.Pending(policy.Current, 3632399590, 1234, 1000);
            pending.Open(126221);
            policy.Trace.Enqueued(ref pending, policy.Current, 1234, 1001);
            policy.Observe(CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked);
            Calls calls = new Calls { Active = 126221 };
            Assert.Equal(37, Run(policy, &calls, 1002, 126221));
            Assert.False(policy.Trace.TryRead(out _));
            calls.Active = 0;
            Assert.Equal(2, Run(policy, &calls, 1003, 126221));
            policy.Clear();
            Assert.True(policy.Trace.TryRead(out var line));
            Assert.Contains("playingId=126221", line);
            Assert.Contains("event=WeaponImpact/WeaponPierce", line);
            Assert.Contains("node=1234 ageMs=3", line);
            Assert.Equal(1, policy.Trace.TakeLinked());
            Assert.Equal(0, policy.Trace.TakeLinked());
            Assert.Equal(37, Run(policy, &calls, 1004, 126221));
            Assert.False(policy.Trace.TryRead(out _));
        }

        [Fact]
        public void RemovedAfterQueueingCannotReachPlaybackButTheNextLiveSequenceCan()
        {
            var policy = new BossRushAudioPolicy();
            policy.Observe(BossRushPolicy.Playlist, TrialPhase.Locked);
            Calls calls = new Calls { Active = 125783 };
            uint queued = calls.Active;
            calls.Active++;
            Assert.Equal(2, Run(policy, &calls, 7723, queued));
            Assert.Equal(queued, calls.Queried);
            Assert.Equal(0, calls.Plays);
            Assert.Equal(1, policy.TakeSkipped());
            Assert.Equal(0, policy.TakeSkipped());
            Assert.Equal(37, Run(policy, &calls, 7724, calls.Active));
            Assert.Equal(2, calls.Queries);
            Assert.Equal(1, calls.Plays);
            Assert.Equal(calls.Active, calls.Played);
            Assert.Equal(1, policy.TakeForwarded());
            Assert.Equal(0, policy.TakeForwarded());
            Assert.Equal(((nint)101, (nint)202, (nint)303), (calls.Sequence, calls.Host, calls.Transition));
        }

        [Fact]
        public void MissingManagerDuringTransferCannotCallEitherNativeMethod()
        {
            var policy = new BossRushAudioPolicy();
            policy.Observe(CoopTrialPolicy.FirstPlaylist, TrialPhase.Open);
            Assert.Equal(2, Run(policy, null, 101, 7));
            Assert.Equal(1, policy.TakeSkipped());
            Assert.Equal(0, policy.TakeForwarded());
        }

        [Theory]
        [InlineData(CoopTrialPolicy.FirstPlaylist)]
        [InlineData(BossRushPolicy.Playlist)]
        [InlineData(639508639263583194L)]
        [InlineData(1509816363606571268L)]
        [InlineData(1947223579627560150L)]
        public void EntireRunIncludesGenerationLateJoinLongFightsAndReentry(long source)
        {
            var policy = new BossRushAudioPolicy();
            Calls calls = default;
            policy.Observe(source, TrialPhase.Generating);
            Assert.Equal(2, Run(policy, &calls, 1000, 99));
            policy.Observe(source, TrialPhase.Open);
            Assert.Equal(2, Run(policy, &calls, 2000, 99));
            policy.Observe(source, TrialPhase.Locked);
            Assert.Equal(2, Run(policy, &calls, 70000, 19664));
            Assert.Equal(2, Run(policy, &calls, 3600000, 126221));
            policy.Clear();
            Assert.Equal(37, Run(policy, &calls, 3600001, 99));
            policy.Observe(source, TrialPhase.Locked);
            Assert.Equal(2, Run(policy, &calls, 3600002, 99));
            Assert.Equal(5, calls.Queries);
            Assert.Equal(5, policy.TakeSkipped());
        }

        [Fact]
        public void NoPlaylistOrRunEndRestoresOriginalPlayback()
        {
            var policy = new BossRushAudioPolicy();
            Calls calls = default;
            Assert.Equal(37, Run(policy, &calls, 0, 99));
            foreach (var end in new[] { TrialPhase.Resetting, TrialPhase.Finished, (TrialPhase)42 })
            {
                policy.Observe(BossRushPolicy.Playlist, TrialPhase.Open);
                policy.Observe(BossRushPolicy.Playlist, end);
                Assert.Equal(37, Run(policy, &calls, 1, 99));
            }
            policy.Observe(CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked);
            policy.Observe(0, TrialPhase.Locked);
            Assert.Equal(37, Run(policy, &calls, 2, 99));
            Assert.Equal(0, calls.Queries);
        }

        [Fact]
        public void SameIdIsCheckedAgainOnEveryPlayAndNeverCachedAcrossRuns()
        {
            var policy = new BossRushAudioPolicy();
            Calls calls = default;
            for (int i = 0; i < 2048; i++)
            {
                long now = i * 20000L;
                policy.Observe(BossRushPolicy.Playlist, TrialPhase.Open);
                calls.Active = 123;
                Assert.Equal(37, Run(policy, &calls, now, 123));
                calls.Active = 0;
                Assert.Equal(2, Run(policy, &calls, now + 6700, 123));
                policy.Clear();
            }
            Assert.Equal(4096, calls.Queries);
            Assert.Equal(2048, calls.Plays);
            Assert.Equal(2048, policy.TakeSkipped());
        }

        [Fact]
        public void GuardIsBuiltInWithoutLaunchArguments()
        {
            var config = EchoTrialConfig.CreateDefault().Normalize();
            Assert.True(BossRushAudioPolicy.ShouldInstall(config, inRealm: true, attempted: false));
            Assert.True(BossRushAudioPolicy.ShouldInstall(config.Cooperative, inRealm: true, attempted: false));
        }

        [Fact]
        public void GuardWaitsForFirstRealmAndNeverRetriesAfterAttempt()
        {
            var config = EchoTrialConfig.CreateDefault().Normalize();
            Assert.False(BossRushAudioPolicy.ShouldInstall(config, inRealm: false, attempted: false));
            Assert.False(BossRushAudioPolicy.ShouldInstall(config, inRealm: false, attempted: true));
            Assert.False(BossRushAudioPolicy.ShouldInstall(config, inRealm: true, attempted: true));
        }

        [Fact]
        public void GuardDoesNotDependOnTheBossRushUnlock()
        {
            Assert.True(BossRushAudioPolicy.ShouldInstall(new EchoTrialConfig { UnlockTrial2 = false }, true, false));
            Assert.True(BossRushAudioPolicy.ShouldInstall(new EchoTrialConfig { DisableContentInstancing = false }, true, false));
        }

        [Fact]
        public void GuardRejectsUnrecognizedImages()
        {
            Assert.False(BossRushAudioPolicy.Compatible(Array.Empty<byte>(), Array.Empty<byte>()));
            Assert.False(BossRushAudioPolicy.Compatible(new byte[512], new byte[0x36D000]));
        }

        [Fact]
        public void StaleEpochAndFrameObservationsAreRejectedAtomically()
        {
            var policy = new BossRushAudioPolicy();
            long epoch = policy.SessionEpoch;
            Assert.True(policy.Observe(epoch, 500, CoopTrialPolicy.FirstPlaylist, TrialPhase.Generating));
            var run = policy.Current;
            Assert.NotNull(run);

            // Lagging source==0 frame 499 must not clear newer frame 500.
            Assert.False(policy.Observe(epoch, 499, 0, TrialPhase.Finished));
            Assert.Same(run, policy.Current);
            Assert.True(policy.State.Generating);

            // Lagging Locked frame 499 must not flap Generating -> Open/Locked -> Generating or mint a new Run.
            Assert.False(policy.Observe(epoch, 499, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked));
            Assert.True(policy.Observe(epoch, 500, CoopTrialPolicy.FirstPlaylist, TrialPhase.Generating));
            Assert.Same(run, policy.Current);

            // Newer Finished frame 600 clears and resets Generating; lagging Locked frame 599 must not re-arm.
            Assert.True(policy.Observe(epoch, 600, CoopTrialPolicy.FirstPlaylist, TrialPhase.Finished));
            Assert.Null(policy.Current);
            Assert.False(policy.State.Generating);
            Assert.False(policy.Observe(epoch, 599, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked));
            Assert.Null(policy.Current);

            // Same-frame Locked after explicit clear on frame 600 must not re-arm.
            Assert.False(policy.Observe(epoch, 600, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked));
            Assert.Null(policy.Current);

            // Intra-frame regression (Open -> stale Generating on same frame) is rejected.
            Assert.True(policy.Observe(epoch, 601, CoopTrialPolicy.FirstPlaylist, TrialPhase.Open));
            var nextRun = policy.Current;
            Assert.False(policy.Observe(epoch, 601, CoopTrialPolicy.FirstPlaylist, TrialPhase.Generating));
            Assert.Same(nextRun, policy.Current);
        }

        [Fact]
        public void ClearResetsGeneratingFlagAndMintsFreshRun()
        {
            var policy = new BossRushAudioPolicy();
            policy.Observe(CoopTrialPolicy.FirstPlaylist, TrialPhase.Generating);
            var first = policy.Current;
            Assert.NotNull(first);
            Assert.True(policy.State.Generating);

            policy.Clear();
            Assert.Null(policy.Current);
            Assert.False(policy.State.Generating);

            policy.Observe(CoopTrialPolicy.FirstPlaylist, TrialPhase.Generating);
            var second = policy.Current;
            Assert.NotNull(second);
            Assert.NotSame(first, second);
        }

        [Fact]
        public void InvalidateSessionAdvancesEpochRejectsOldFramesAndAllowsNewSession()
        {
            var policy = new BossRushAudioPolicy();
            long epoch1 = policy.SessionEpoch;
            Assert.True(policy.Observe(epoch1, 1000, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked));
            var oldRun = policy.Current;
            Assert.NotNull(oldRun);

            // Sustained null view (no observation) keeps protection active for short streaming gaps.
            Assert.Same(oldRun, policy.Current);

            // Authoritative disconnect/replacement clears scope without requiring a menu scene.
            long epoch2 = policy.InvalidateSession();
            Assert.Equal(epoch1 + 1, epoch2);
            Assert.Null(policy.Current);
            Assert.False(policy.State.Generating);
            Assert.Equal(0, policy.Playlist);

            // Stale frame from previous epoch is rejected.
            Assert.False(policy.Observe(epoch1, 1001, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked));
            Assert.Null(policy.Current);

            // New session starting at low frame number 1 on the same playlist gets a fresh Run identity.
            Assert.True(policy.Observe(epoch2, 1, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked));
            Assert.NotNull(policy.Current);
            Assert.NotSame(oldRun, policy.Current);
        }

        [Fact]
        public void HookLifecycleNeverPublishesInvalidTrampolineOrClearsBeforeConfirmedDetach()
        {
            nint target = 0x10000;
            nint detour = 0x20000;
            nint trampoline = 0x30000;

            Assert.False(BossRushAudioPolicy.IsValidTrampoline(0, target, detour));
            Assert.False(BossRushAudioPolicy.IsValidTrampoline(target, target, detour));
            Assert.False(BossRushAudioPolicy.IsValidTrampoline(detour, target, detour));
            Assert.True(BossRushAudioPolicy.IsValidTrampoline(trampoline, target, detour));

            // Invalid trampoline is never published; failed mid-game detach reports FailedInvalidTrampoline.
            var invalid = new BossRushAudioPolicy.HookLifecycle();
            invalid.MarkAttachStarted();
            Assert.False(invalid.TryPublish(0, target, detour));
            Assert.Equal(0, invalid.Original);
            Assert.True(invalid.HasInvalidAttached);
            Assert.Equal(BossRushAudioPolicy.HookLifecycle.DetachResult.FailedInvalidTrampoline,
                invalid.TryDetach(() => throw new InvalidOperationException("boom")));
            Assert.Equal(0, invalid.Original);
            Assert.False(invalid.IsDetaching);

            // Valid trampoline is retained for pass-through when in-flight or when detach fails/throws.
            var lifecycle = new BossRushAudioPolicy.HookLifecycle();
            lifecycle.MarkAttachStarted();
            Assert.True(lifecycle.TryPublish(trampoline, target, detour));
            Assert.True(lifecycle.TryEnter(out nint entered));
            Assert.Equal(trampoline, entered);
            Assert.Equal(BossRushAudioPolicy.HookLifecycle.DetachResult.DeferredInFlight,
                lifecycle.TryDetach(() => true));
            Assert.Equal(trampoline, lifecycle.Original);
            lifecycle.Exit();

            Assert.Equal(BossRushAudioPolicy.HookLifecycle.DetachResult.FailedRetainedPassThrough,
                lifecycle.TryDetach(() => throw new InvalidOperationException("detach failed")));
            Assert.Equal(trampoline, lifecycle.Original);
            Assert.False(lifecycle.IsDetaching);

            Assert.Equal(BossRushAudioPolicy.HookLifecycle.DetachResult.FailedRetainedPassThrough,
                lifecycle.TryDetach(() => false));
            Assert.Equal(trampoline, lifecycle.Original);
            Assert.False(lifecycle.IsDetaching);

            // Only confirmed detach clears Original.
            Assert.Equal(BossRushAudioPolicy.HookLifecycle.DetachResult.Detached,
                lifecycle.TryDetach(() => true));
            Assert.Equal(0, lifecycle.Original);
            Assert.False(lifecycle.IsAttached);
            Assert.False(lifecycle.IsDetaching);
        }

        [Fact]
        public void HookLifecycleBlocksEntryWhileDetachingAndPreventsConcurrentDetach()
        {
            var lifecycle = new BossRushAudioPolicy.HookLifecycle();
            lifecycle.MarkAttachStarted();
            Assert.True(lifecycle.TryPublish(0x30000, 0x10000, 0x20000));

            int enteredWhileDetaching = 0;
            bool detachCompleted = false;
            var insideDetach = new System.Threading.ManualResetEventSlim(false);
            var releaseDetach = new System.Threading.ManualResetEventSlim(false);

            var detachTask = System.Threading.Tasks.Task.Run(() =>
            {
                return lifecycle.TryDetach(() =>
                {
                    insideDetach.Set();
                    releaseDetach.Wait(2000);
                    detachCompleted = true;
                    return true;
                });
            });

            Assert.True(insideDetach.Wait(2000));
            Assert.False(lifecycle.TryEnter(out _));
            if (lifecycle.TryEnter(out _)) enteredWhileDetaching++;
            Assert.Equal(BossRushAudioPolicy.HookLifecycle.DetachResult.DeferredInFlight,
                lifecycle.TryDetach(() => true));
            releaseDetach.Set();

            Assert.Equal(BossRushAudioPolicy.HookLifecycle.DetachResult.Detached, detachTask.Result);
            Assert.True(detachCompleted);
            Assert.Equal(0, enteredWhileDetaching);
            Assert.Equal(0, lifecycle.Original);
            Assert.Equal(0, lifecycle.InFlight);
        }

        [Fact]
        public void LateOldSessionCallbackCannotStampHighFrameIntoNewEpoch()
        {
            const long gameA = 0x100000;
            const long gameB = 0x200000;
            var policy = new BossRushAudioPolicy();
            long epoch1 = policy.SessionEpoch;
            Assert.True(policy.Observe(epoch1, 5000, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameA));

            // Invalidate without knowing gameB yet.
            long epoch2 = policy.InvalidateSession();
            Assert.Equal(epoch1 + 1, epoch2);

            // Late frame from gameA arriving after invalidation even reading epoch2 must be rejected.
            Assert.False(policy.Observe(epoch2, 5001, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameA));
            Assert.Null(policy.Current);
            Assert.False(policy.State.HasFrame);

            // New session gameB at low frame 1 is accepted cleanly.
            Assert.True(policy.Observe(epoch2, 1, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameB));
            Assert.NotNull(policy.Current);
            Assert.Equal(1, policy.State.VerifiedFrame);
        }

        [Fact]
        public void ZeroOwnerSessionIdCannotBypassOwnedOrInvalidatedEpochAndReusedPointerAcceptedAfterMenu()
        {
            const long gameA = 0x100000;
            const long gameB = 0x200000;
            var policy = new BossRushAudioPolicy();
            long epoch1 = policy.SessionEpoch;
            Assert.True(policy.Observe(epoch1, 100, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameA));
            var runA = policy.Current;
            Assert.NotNull(runA);

            // ownerSessionId == 0 must not poison or clear an owned session.
            Assert.False(policy.Observe(epoch1, 200, 0, TrialPhase.Finished, ownerSessionId: 0));
            Assert.Same(runA, policy.Current);

            // A -> B replacement rejects late A and rejects ownerSessionId == 0 in epoch2.
            long epoch2 = policy.InvalidateSession(gameB);
            Assert.False(policy.Observe(epoch2, 500, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameA));
            Assert.False(policy.Observe(epoch2, 500, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, ownerSessionId: 0));
            Assert.True(policy.Observe(epoch2, 1, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameB));

            // Consecutive menu loads (A -> 0 -> 0) keep rejecting stale A until a new realm enters.
            var reused = new BossRushAudioPolicy();
            long e1 = reused.SessionEpoch;
            Assert.True(reused.Observe(e1, 400, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameA));
            long e2 = reused.InvalidateSession(0);
            Assert.False(reused.Observe(e2, 401, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, ownerSessionId: 0));
            Assert.False(reused.Observe(e2, 401, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameA));
            long e3 = reused.InvalidateSession(0);
            Assert.False(reused.Observe(e3, 402, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameA));
            // Entering a new realm (even if the OS/runtime reused pointer A) accepts A cleanly.
            long e4 = reused.InvalidateSession(gameA);
            Assert.True(reused.Observe(e4, 1, CoopTrialPolicy.FirstPlaylist, TrialPhase.Locked, gameA));
            Assert.NotNull(reused.Current);
            Assert.Equal(1, reused.State.VerifiedFrame);
        }
    }
}
