using System.Threading;
using System.Threading.Tasks;
using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public class ModifierOverflowGuardTests
    {
        private const string Full81 = "Tried to add more than 81 modifiers! The last modifier will be ignored!";
        private const string Full4096 = "Tried to add more than 4096 modifiers! The last modifier will be ignored!";
        private const long Trial1 = CoopTrialPolicy.FirstPlaylist;
        private const long Trial2 = BossRushPolicy.Playlist;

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

        [Theory]
        [InlineData(Full81)]
        [InlineData(Full4096)]
        public void FloodReachesTheEngineOnceAndAllDuplicatesAreAccountedFor(string message)
        {
            var guard = new ModifierOverflowGuard();
            guard.Update(Trial1, 0);
            int forwarded = 0, reported = 0;
            for (int i = 0; i < 2212; i++)
            {
                if (guard.Forward(message)) forwarded++;
                if (i % 25 == 0) reported += guard.Update(Trial1, i * 10);
            }
            reported += guard.Update(Trial1, 30000);
            Assert.Equal(1, forwarded);
            Assert.Equal(2211, reported);
            Assert.Equal(0, guard.Update(Trial1, 35000));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Tried to add more than  modifiers! The last modifier will be ignored!")]
        [InlineData("Tried to add more than 81x modifiers! The last modifier will be ignored!")]
        [InlineData("Tried to add more than 12345 modifiers! The last modifier will be ignored!")]
        [InlineData("Unstable environment, too many exceptions, terminating build.")]
        [InlineData("Exception: " + Full81)]
        [InlineData(Full81 + " details")]
        public void OtherErrorsAlwaysPassThrough(string other)
        {
            var guard = new ModifierOverflowGuard();
            guard.Update(Trial1, 0);
            Assert.True(guard.Forward(other));
            Assert.True(guard.Forward(Full4096));
            Assert.True(guard.Forward(other));
            Assert.Equal(0, guard.Update(Trial1, 5000));
        }

        [Fact]
        public void Trial1AndTrial2AreActiveAndLeavingFlushesTheLastPartialWindow()
        {
            var guard = new ModifierOverflowGuard();
            Assert.True(guard.Forward(Full4096));
            Assert.True(guard.Forward(Full4096));
            guard.Update(Trial1, 0);
            Assert.True(guard.Forward(Full4096));
            Assert.False(guard.Forward(Full4096));
            Assert.Equal(0, guard.Update(Trial1, 4999));
            Assert.Equal(1, guard.Update(Trial1, 5000));
            Assert.False(guard.Forward(Full4096));
            // Staying in supported Trial 2 keeps coalescing active; leaving to 0 flushes.
            Assert.Equal(0, guard.Update(Trial2, 5100));
            Assert.False(guard.Forward(Full4096));
            Assert.Equal(2, guard.Update(0, 5200));
            Assert.True(guard.Forward(Full4096));
            Assert.True(guard.Forward(Full4096));
            guard.Update(Trial2, 5300);
            Assert.True(guard.Forward(Full4096));
            Assert.False(guard.Forward(Full4096));
            Assert.Equal(1, guard.Update(999L, 5400));
            Assert.True(guard.Forward(Full4096));
        }

        [Fact]
        public void ConcurrentCallersShareOneFirstError()
        {
            var guard = new ModifierOverflowGuard();
            guard.Update(Trial1, 0);
            int forwarded = 0;
            Parallel.For(0, 10000, _ =>
            {
                if (guard.Forward(Full4096)) Interlocked.Increment(ref forwarded);
            });
            Assert.Equal(1, forwarded);
            Assert.Equal(9999, guard.Update(Trial1, 5000));
        }

        [Fact]
        public void IsSafePatchPrologue_AcceptsFullMethodBodiesAndRejectsStubs()
        {
            // Moon.LogCommon.Error(string) prologue on OpenBeta 27657695 (16B linear prologue, 71B .pdata).
            byte[] logCommonError =
            {
                0x40, 0x53, 0x48, 0x83, 0xEC, 0x20, 0x80, 0x3D,
                0x7A, 0xE1, 0x95, 0x05, 0x00, 0x48, 0x8B, 0xD9
            };
            Assert.True(ModifierOverflowGuard.IsSafePatchPrologue(logCommonError));

            // Short buffers, direct jumps, traps/rets, and known 8B/10B tail-jump stubs are rejected.
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[14]));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0x45, 0x33, 0xC9, 0xE9, 0x9C, 0xE0, 0xFF, 0xFF,
                0x48, 0x89, 0x5C, 0x24, 0x08, 0x48, 0x89, 0x6C
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0x48, 0x8B, 0xCA, 0x33, 0xD2, 0xE9, 0x02, 0x00,
                0x00, 0x00, 0xCC, 0xCC, 0x40, 0x53, 0x48, 0x83
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0xE9, 0x10, 0x00, 0x00, 0x00, 0x90, 0x90, 0x90,
                0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0xC3, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC,
                0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0xFF, 0x25, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
            }));
            // Zero-filled page, ret imm16, retf imm16, unprefixed jmp [reg], and REX indirect jumps.
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[16]));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0xC2, 0x08, 0x00, 0x90, 0x90, 0x90, 0x90, 0x90,
                0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0xCA, 0x08, 0x00, 0x90, 0x90, 0x90, 0x90, 0x90,
                0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0xFF, 0x20, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90,
                0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0x41, 0xFF, 0xE0, 0x90, 0x90, 0x90, 0x90, 0x90,
                0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0x48, 0xFF, 0x25, 0x00, 0x00, 0x00, 0x00, 0x90,
                0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90
            }));
            Assert.False(ModifierOverflowGuard.IsSafePatchPrologue(new byte[]
            {
                0x49, 0xFF, 0x60, 0x08, 0x90, 0x90, 0x90, 0x90,
                0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90
            }));
        }

        [Fact]
        public void IsValidFunctionEntry_RequiresExactStartAndMinimumLength()
        {
            const ulong gaStart = 0x100000;
            const ulong gaEnd = 0x200000;
            Assert.True(ModifierOverflowGuard.IsValidFunctionEntry(0x101000, gaStart, gaEnd, gaStart, 0x101000, 0x10100F, out string ok));
            Assert.Equal(string.Empty, ok);
            Assert.False(ModifierOverflowGuard.IsValidFunctionEntry(0x101000, gaStart, gaEnd, gaStart, 0x101000, 0x10100E, out string shortReason));
            Assert.Equal("pdata-short", shortReason);
            Assert.False(ModifierOverflowGuard.IsValidFunctionEntry(0x101004, gaStart, gaEnd, gaStart, 0x101000, 0x101040, out string startReason));
            Assert.Equal("pdata-start", startReason);
            Assert.False(ModifierOverflowGuard.IsValidFunctionEntry(0x101000, gaStart, gaEnd, 0x300000, 0x101000, 0x101040, out string baseReason));
            Assert.Equal("pdata-base", baseReason);
            Assert.False(ModifierOverflowGuard.IsValidFunctionEntry(0x101000, gaStart, gaEnd, gaStart, 0x101000, 0x200001, out string boundsReason));
            Assert.Equal("pdata-bounds", boundsReason);
            Assert.False(ModifierOverflowGuard.IsValidFunctionEntry(0x200000, gaStart, gaEnd, gaStart, 0x200000, 0x200020, out string rangeReason));
            Assert.Equal("entry-range", rangeReason);
        }

        [Fact]
        public void CoalescingIsKeyedByObservedNumericLimitAndFlagsMismatch()
        {
            var guard = new ModifierOverflowGuard();
            guard.Update(Trial1, 0);

            Assert.True(ModifierOverflowGuard.TryParseOverflowLimit(Full81, out int parsed81));
            Assert.Equal(81, parsed81);
            Assert.True(ModifierOverflowGuard.TryParseOverflowLimit(Full4096, out int parsed4096));
            Assert.Equal(4096, parsed4096);
            Assert.False(ModifierOverflowGuard.TryParseOverflowLimit(
                "Tried to add more than 0 modifiers! The last modifier will be ignored!", out _));
            Assert.False(ModifierOverflowGuard.TryParseOverflowLimit(
                "Tried to add more than 081 modifiers! The last modifier will be ignored!", out _));

            // Both distinct limits reach the engine once and are counted separately.
            Assert.True(guard.Forward(Full81));
            Assert.False(guard.Forward(Full81));
            Assert.False(guard.Forward(Full81));
            Assert.True(guard.Forward(Full4096));
            Assert.False(guard.Forward(Full4096));

            var reports = guard.DrainReports(Trial1, 5000, activeCap: 4096);
            Assert.Equal(2, reports.Length);
            Assert.Equal(new OverflowReport(81, 2, false), reports[0]);
            Assert.Equal(new OverflowReport(4096, 1, true), reports[1]);
        }
    }
}
