using System;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class TrialAudioTraceTests
    {
        private static readonly BossRushAudioTracePolicy.Run First = new(CoopTrialPolicy.FirstPlaylist);
        private static readonly BossRushAudioTracePolicy.Run Second = new(BossRushPolicy.Playlist);

        private static void Bind(BossRushAudioTracePolicy trace, BossRushAudioTracePolicy.Run run,
            uint id, uint evt, uint node, long now)
        {
            var pending = new BossRushAudioTracePolicy.Pending(run, evt, node, now);
            pending.Open(id);
            trace.Enqueued(ref pending, run, node, now + 1);
        }

        [Fact]
        public void DifferentThreadsCanInterleaveWithIdenticalNodesAndDifferentEvents()
        {
            var trace = new BossRushAudioTracePolicy();
            var a = new BossRushAudioTracePolicy.Pending(First, 1866025847, 123, 1000);
            var b = new BossRushAudioTracePolicy.Pending(First, 2750468159, 123, 1001);
            b.Open(32);
            a.Open(31);
            trace.Enqueued(ref b, First, 123, 1002);
            trace.Enqueued(ref a, First, 123, 1003);
            trace.Skip(First, 31, false, 1004);
            trace.Skip(First, 32, false, 1005);
            Assert.True(trace.TryRead(out var first));
            Assert.Contains("event=Footstep", first);
            Assert.Contains("eventId=1866025847", first);
            Assert.Contains("node=123", first);
            Assert.Contains("playingId=31", first);
            Assert.True(trace.TryRead(out var second));
            Assert.Contains("event=AIVoice", second);
            Assert.False(trace.TryRead(out _));
        }

        [Theory]
        [InlineData(0, 18, 1001)]
        [InlineData(23, 0, 1001)]
        [InlineData(23, 19, 1001)]
        [InlineData(23, 18, 4000)]
        public void StaleMissingOrMismatchedResolutionIsNotAttributed(uint playing, uint node, long now)
        {
            var trace = new BossRushAudioTracePolicy();
            var pending = new BossRushAudioTracePolicy.Pending(First, 1866025847, 18, 1000);
            pending.Open(playing);
            trace.Enqueued(ref pending, First, node, now);
            trace.Enqueued(ref pending, First, 18, 1001);
            trace.Skip(First, 23, true, 4001);
            Assert.True(trace.TryRead(out var line));
            Assert.Contains("cause=missing-manager", line);
            Assert.Contains("event=unknown", line);
        }

        [Fact]
        public void NewRunEvenOnSamePlaylistAndRingCollisionsNeverBorrowAnEvent()
        {
            var trace = new BossRushAudioTracePolicy();
            Bind(trace, First, 25, 99, 17, 100);
            trace.Skip(new BossRushAudioTracePolicy.Run(First.Playlist), 25, false, 105);
            trace.Skip(Second, 25, false, 105);
            Bind(trace, First, 25 + BossRushAudioTracePolicy.Capacity, 99, 18, 106);
            trace.Skip(First, 25, false, 110);
            for (int i = 0; i < 3; i++)
            {
                Assert.True(trace.TryRead(out var line));
                Assert.Contains("event=unknown", line);
            }
        }

        [Fact]
        public void UnknownNamesPreserveBothNumbersAndPendingEvidenceSurvivesExit()
        {
            var trace = new BossRushAudioTracePolicy();
            Bind(trace, First, 41, 909, 123, 1);
            trace.Skip(First, 41, false, 33);
            Bind(trace, Second, 41, 910, 124, 44);
            Assert.True(trace.TryRead(out var line));
            Assert.Contains("eventId=909", line);
            Assert.Contains("node=123", line);
            Assert.Contains("event=unknown", line);
            Assert.Contains("cause=missing-id", line);
        }

        [Fact]
        public void RestartOnSamePlaylistDoesNotReuseThePriorRun()
        {
            var policy = new BossRushAudioPolicy();
            policy.Observe(First.Playlist, TrialPhase.Locked);
            var previous = policy.Current;
            policy.Observe(First.Playlist, TrialPhase.Generating);
            Assert.NotSame(previous, policy.Current);
            var generation = policy.Current;
            policy.Observe(First.Playlist, TrialPhase.Generating);
            policy.Observe(First.Playlist, TrialPhase.Open);
            policy.Observe(First.Playlist, TrialPhase.Locked);
            Assert.Same(generation, policy.Current);
        }

        [Fact]
        public void NestedOpenOrSessionSwitchInvalidatesTheChain()
        {
            var trace = new BossRushAudioTracePolicy();
            var pending = new BossRushAudioTracePolicy.Pending(First, 1866025847, 18, 10);
            pending.Open(100);
            pending.Open(101);
            trace.Enqueued(ref pending, First, 18, 11);
            pending = new BossRushAudioTracePolicy.Pending(First, 1866025847, 18, 20);
            pending.Open(102);
            trace.Enqueued(ref pending, Second, 18, 21);
            Assert.Equal(0, trace.TakeLinked());
        }

        [Fact]
        public void DiagnosticHooksRejectTruncatedOrChangedCallSites()
        {
            byte[] game = new byte[0xC5B61C];
            byte[] sound = new byte[0x13280];
            var sites = new (byte[] Image, int Offset, string Bytes)[]
            {
                (game, 0xC5B55B, "E8B4D17D00"), (game, 0xC5B5DB, "E8C0020000"),
                (game, 0xC5B600, "E8FF010000"), (game, 0xC5B617, "E860D3FD00"),
                (sound, 0x13260, "48895C24084889742410574883EC30418BD8488BFA8BF1"),
                (sound, 0xB880, "48895C240848896C24104889742418574883EC30498BD9498BF88BF2488BE9"),
                (sound, 0xB790, "48895C2408574883EC308BDA488BF9")
            };
            foreach (var site in sites) Convert.FromHexString(site.Bytes).CopyTo(site.Image, site.Offset);
            Assert.True(BossRushAudioPolicy.TraceCompatible(game, sound));
            Assert.False(BossRushAudioPolicy.TraceCompatible(game.AsSpan(0, game.Length - 1), sound));
            Assert.False(BossRushAudioPolicy.TraceCompatible(game, Array.Empty<byte>()));
            foreach (var site in sites)
            {
                site.Image[site.Offset] ^= 1;
                Assert.False(BossRushAudioPolicy.TraceCompatible(game, sound));
                site.Image[site.Offset] ^= 1;
            }
        }

        [Fact]
        public void AudioThreadHasBoundedStorageAndNoPerSkipAllocations()
        {
            var trace = new BossRushAudioTracePolicy();
            trace.Skip(First, 1, false, 10);
            Assert.True(trace.TryRead(out _));
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (uint i = 1; i <= 5000; i++) trace.Skip(First, i, false, 50);
            long delta = GC.GetAllocatedBytesForCurrentThread() - start;
            int count = 0;
            while (trace.TryRead(out _)) count++;
            Assert.Equal(0, delta);
            Assert.InRange(count, 1, 128);
            Assert.Equal(5000 - count, trace.TakeDropped());
            Assert.Equal(0, trace.TakeDropped());
        }
    }
}
