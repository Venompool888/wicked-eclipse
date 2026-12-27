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
    }
}
