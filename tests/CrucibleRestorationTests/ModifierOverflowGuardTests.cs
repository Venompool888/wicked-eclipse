using System.Threading;
using System.Threading.Tasks;
using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public class ModifierOverflowGuardTests
    {
        private const string Full = "Tried to add more than 81 modifiers! The last modifier will be ignored!";
        private const long Trial = CoopTrialPolicy.FirstPlaylist;

        [Fact]
        public void GuardDoesNotRequireDiagnosticsOrAnAddModifierHook()
        {
            var settings = new EchoTrialConfig { AllowMultiplayer = true }.Normalize();
            Assert.False(settings.CoopDiagnostics);
            Assert.True(settings.CoalesceModifierOverflow);
            Assert.True(settings.Cooperative.CoalesceModifierOverflow);
            Assert.False(settings.HookModifierAdds);
            Assert.False(settings.Cooperative.HookModifierAdds);
            var disabled = new EchoTrialConfig { CoalesceModifierOverflow = false }.Normalize();
            Assert.False(disabled.CoalesceModifierOverflow);
            Assert.False(disabled.Cooperative.CoalesceModifierOverflow);
        }

        [Fact]
        public void FloodReachesTheEngineOnceAndAllDuplicatesAreAccountedFor()
        {
            var guard = new ModifierOverflowGuard();
            guard.Update(Trial, 0);
            int forwarded = 0, reported = 0;
            for (int i = 0; i < 2212; i++)
            {
                if (guard.Forward(Full)) forwarded++;
                if (i % 25 == 0) reported += guard.Update(Trial, i * 10);
            }
            reported += guard.Update(Trial, 30000);
            Assert.Equal(1, forwarded);
            Assert.Equal(2211, reported);
            Assert.Equal(0, guard.Update(Trial, 35000));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Tried to add more than 82 modifiers! The last modifier will be ignored!")]
        [InlineData("Unstable environment, too many exceptions, terminating build.")]
        [InlineData("Exception: " + Full)]
        [InlineData(Full + " details")]
        public void OtherErrorsAlwaysPassThrough(string other)
        {
            var guard = new ModifierOverflowGuard();
            guard.Update(Trial, 0);
            Assert.True(guard.Forward(other));
            Assert.True(guard.Forward(Full));
            Assert.True(guard.Forward(other));
            Assert.Equal(0, guard.Update(Trial, 5000));
        }

        [Fact]
        public void OnlyFirstTrialIsAffectedAndLeavingFlushesTheLastPartialWindow()
        {
            var guard = new ModifierOverflowGuard();
            Assert.True(guard.Forward(Full));
            Assert.True(guard.Forward(Full));
            guard.Update(Trial, 0);
            Assert.True(guard.Forward(Full));
            Assert.False(guard.Forward(Full));
            Assert.Equal(0, guard.Update(Trial, 4999));
            Assert.Equal(1, guard.Update(Trial, 5000));
            Assert.False(guard.Forward(Full));
            Assert.Equal(1, guard.Update(BossRushPolicy.Playlist, 5100));
            Assert.True(guard.Forward(Full));
            Assert.True(guard.Forward(Full));
            guard.Update(Trial, 5300);
            Assert.True(guard.Forward(Full));
            Assert.False(guard.Forward(Full));
            Assert.Equal(1, guard.Update(0, 5400));
            Assert.True(guard.Forward(Full));
        }

        [Fact]
        public void ConcurrentCallersShareOneFirstError()
        {
            var guard = new ModifierOverflowGuard();
            guard.Update(Trial, 0);
            int forwarded = 0;
            Parallel.For(0, 10000, _ =>
            {
                if (guard.Forward(Full)) Interlocked.Increment(ref forwarded);
            });
            Assert.Equal(1, forwarded);
            Assert.Equal(9999, guard.Update(Trial, 5000));
        }
    }
}
