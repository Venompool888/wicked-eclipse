using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.BlindPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace CrucibleRestorationTests.Darak
{
    public sealed class SameFrameDamageTests
    {
        private const long Now = 44841L * 1092;
        private const long Lifetime = 7 * One;

        private static IEnumerable<string> Orders(string events)
        {
            if (events.Length == 0) yield return "";
            for (int i = 0; i < events.Length; i++)
                foreach (var rest in Orders(events.Remove(i, 1))) yield return events[i] + rest;
        }

        private static byte[] Play(string events, bool check = false)
        {
            var body = State.Create(101, 102);
            var head = State.Create(102, 101);
            body.Senses.Hit(Now - One, Lifetime, false, 2, new(7 * One, 0, 2 * One));
            body.Senses.Launched(Now - One, true, ComboPolicy.BodyLeap);
            foreach (var e in events)
            {
                if (e == 'P')
                {
                    body.Senses.BlindOut(Now);
                    continue;
                }
                // A, B and C are one hero sampled before and after displacement.
                bool relay = e is 'R' or 'S';
                ulong hero = e == 'D' ? 3ul : relay ? 2ul : 1ul;
                var point = e switch
                {
                    'A' or 'R' => new Point(5 * One, 0, One),
                    'B' or 'S' => new Point(5 * One - 1, 0, One),
                    'C' => new Point(5 * One - 1, -1, One),
                    _ => new Point(2 * One, 0, -One)
                };
                body.SenseHit(Now, Lifetime, relay, hero, point, e is 'B' or 'D', out bool sound);
                if (sound) head.RelaySeq++;
            }
            if (check)
            {
                bool contact = events.IndexOfAny(new[] { 'A', 'B', 'C', 'D' }) >= 0;
                bool parried = events.Contains('P');
                var expected = contact ? Signal.Contact : parried ? Signal.None : Signal.Relay;
                Assert.Equal(expected, body.Senses.Known(Now));
                Assert.Equal(expected == Signal.Relay ? 1 : 0, body.Senses.RelayEventSeq);
                if (parried)
                {
                    Assert.False(body.Senses.Hit(Now + 1, Lifetime, true, 1, default));
                    Assert.True(body.Senses.IsBlinded(Now + 4 * One - 1));
                    Assert.False(body.Senses.IsBlinded(Now + 4 * One));
                }
            }
            return MemoryMarshal.AsBytes(new[] { body, head }.AsSpan()).ToArray();
        }

        [Theory]
        [InlineData("AB")]
        [InlineData("ACB")]
        [InlineData("RS")]
        [InlineData("PR")]
        [InlineData("PRS")]
        [InlineData("PA")]
        [InlineData("PRAD")]
        [InlineData("ABCDRSP")]
        public void SnapshotDoesNotDependOnSameTickCallbackOrder(string events)
        {
            var expected = Play(events, check: true);
            Assert.Equal(256, expected.Length);
            foreach (string order in Orders(events))
            {
                byte[] actual = Play(order);
                Assert.True(expected.AsSpan().SequenceEqual(actual), $"Orders {events} and {order} differ.");
            }
        }

        [Fact]
        public void ASecondCounterDuringBlindnessCannotAdmitAnOrderDependentRelay()
        {
            const int frame = 44841;
            static byte[] PlayCounter(int hz, string order)
            {
                var body = State.Create(101, 102);
                var head = State.Create(102, 101);
                int next = frame + ComboPolicy.CounterRespiteFrames;
                long now = Now + (next - frame) * (One / hz);
                head.Duo.Step(frame, ComboPolicy.BodyLeap, 1, false, false, 8 * One, true, 100);
                Assert.NotEqual(ComboPolicy.Kind.None, head.Duo.CancelByParry(frame));
                body.Senses.BlindOut(Now);
                head.Duo.Step(next, ComboPolicy.BodyLeap, 2, false, false, 8 * One, true, 100);
                Assert.NotEqual(ComboPolicy.Kind.None, head.Duo.CancelByParry(next));
                foreach (char key in order)
                {
                    if (key == 'P') body.Senses.BlindOut(now);
                    else
                    {
                        body.SenseHit(now, Lifetime, true, 2, new(2 * One, 0, 0), false, out bool sound);
                        if (sound) ++head.RelaySeq;
                    }
                }
                Assert.Equal(Signal.None, body.Senses.Known(now));
                Assert.True(body.Senses.IsBlinded(now + 4 * One - 1));
                Assert.True(body.Senses.CanSampleRelay(now + 4 * One));
                Assert.Equal(now - Now >= 4 * One ? 1 : 0, head.RelaySeq);
                return MemoryMarshal.AsBytes(new[] { body, head }.AsSpan()).ToArray();
            }

            foreach (int hz in new[] { 30, 60, 75, 90, 120 })
            {
                var baseline = PlayCounter(hz, "RPP");
                foreach (string order in new[] { "PRP", "PPR", "PRR", "RRP" })
                    Assert.Equal(baseline, PlayCounter(hz, order));
            }
        }

        [Fact]
        public void RepeatedParryKeepsOldLocationsOutOfTheNextRelayAndCounter()
        {
            var s = State.Create(101, 102);
            s.SenseHit(Now, Lifetime, true, 1, default, false, out _);
            s.Senses.BlindOut(Now);
            s.Senses.BlindOut(Now);
            Assert.False(s.Senses.HasFreshClue(Now));
            Assert.False(s.SenseHit(Now + One, Lifetime, true, 2, default, false, out bool earlySound));
            Assert.False(earlySound);
            Assert.Equal(0, s.Senses.RelayEventSeq);
            Assert.True(s.SenseHit(Now + 4 * One, Lifetime, true, 2, default, false, out bool sound));
            Assert.True(sound);
            Assert.Equal(1, s.Senses.RelayEventSeq);
            Assert.True(s.Senses.HasFreshClue(Now + 4 * One));
        }
    }
}
