using System;
using System.Buffers.Binary;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class ModifierCapPolicyTests
    {
        [Theory]
        [InlineData(true, true, 4096)]
        [InlineData(false, false, 81)]
        [InlineData(true, false, 81)]
        [InlineData(false, true, 81)]
        public void InstallRequiresBothSuccessfulWriteAndReadback(bool wrote, bool flushed, int expected)
        {
            int observed = 81;
            int active = ModifierCapPolicy.ApplyVerifiedCap(4096, () => observed, value =>
            {
                if (wrote) observed = value;
                return value == 81 || flushed;
            });
            Assert.Equal(expected, observed);
            Assert.Equal(expected, active);
        }

        [Fact]
        public void FailedRestorationCanRetryAndRequiresAnActualReadback()
        {
            int current = 4096;
            Assert.False(ModifierCapPolicy.TryRestoreCap(4096, () => current, _ => false));
            Assert.False(ModifierCapPolicy.TryRestoreCap(4096, () => current, _ => true));
            Assert.True(ModifierCapPolicy.TryRestoreCap(4096, () => current, limit =>
            {
                current = limit;
                return true;
            }));
            Assert.Equal(81, current);
            Assert.True(ModifierCapPolicy.TryRestoreCap(4096, () => current, _ => throw new Exception("second write")));
            current = 144;
            Assert.False(ModifierCapPolicy.TryRestoreCap(4096, () => current, _ => throw new Exception("foreign limit")));
        }

        [Fact]
        public void UnverifiedLimitDoesNotTurnVanillaCountIntoAnEquipmentRefresh()
        {
            Assert.False(ModifierCapPolicy.ShouldRecoverOnExit(81, 0, 0, out bool traits, out bool equipment));
            Assert.False(traits);
            Assert.False(equipment);
        }

        [Fact]
        public void InterruptedWriteRestoresTheOriginalBeforePropagatingTheError()
        {
            int observed = 81;
            var expected = new InvalidOperationException("interrupted write");
            var error = Assert.Throws<InvalidOperationException>(() =>
                ModifierCapPolicy.ApplyVerifiedCap(4096, () => observed, value =>
                {
                    observed = value;
                    if (value == 4096) throw expected;
                    return true;
                }));
            Assert.Same(expected, error);
            Assert.Equal(81, observed);
        }

        [Fact]
        public void ForeignChangeDuringVerificationIsNotRolledBackAsOurWrite()
        {
            int observed = 81, writes = 0;
            Assert.Throws<InvalidOperationException>(() =>
                ModifierCapPolicy.ApplyVerifiedCap(4096, () => observed, value =>
                {
                    writes++;
                    observed = 144;
                    return true;
                }));
            Assert.Equal(1, writes);
            Assert.Equal(144, observed);
        }

        [Fact]
        public void UnknownStateIsNeverOverwrittenOrReportedAsVanilla()
        {
            int observed = 144;
            Assert.Throws<InvalidOperationException>(() =>
                ModifierCapPolicy.ApplyVerifiedCap(4096, () => observed, _ => throw new Exception("unexpected write")));
            Assert.Equal(144, observed);
            observed = 81;
            Assert.Throws<InvalidOperationException>(() =>
                ModifierCapPolicy.ApplyVerifiedCap(4096, () => observed, value =>
                {
                    if (value == 4096) observed = value;
                    return false;
                }));
            Assert.Equal(4096, observed);
        }

        // Mirrors OpenBeta 27544212 ModifierSystem.AddModifier (0x853AE8):
        // - Site 1 (+0x1b7..+0x1de): test rax,rax; je +rel32; mov ebx, 51h; cmp [rax], ebx; jge +rel32
        // - Site 2 (+0x41a..+0x428): neg al; sbb r8d,r8d; and r8d, 50h; inc r8d (initial hero alloc = 81)
        // - Growth clamp (+0x469..+0x49c): lea eax,[rcx+rcx]; cmp eax,1; jle +1Ch; cmp eax,ebx; jl +1Dh
        private static byte[] BuildOpenBetaAddModifierFixture(bool use39ClampEncoding = false, bool includeClamp = true)
        {
            var fn = new byte[0x562];
            Array.Fill<byte>(fn, 0x90);

            // Site 1 at +0x1b7
            byte[] site1 =
            {
                0x48, 0x89, 0x44, 0x24, 0x50,             // mov [rsp+50h], rax
                0x48, 0x85, 0xC0,                         // test rax, rax
                0x0F, 0x84, 0x97, 0x03, 0x00, 0x00,       // je +0x55c
                0xBB, 0x51, 0x00, 0x00, 0x00,             // mov ebx, 51h  (imm32 at +0x1c6)
                0x39, 0x18,                               // cmp [rax], ebx
                0x0F, 0x8D, 0x94, 0x2F, 0xFD, 0x00,       // jge cold
                0x48, 0x8B, 0x85, 0xA0, 0x01, 0x00, 0x00, // mov rax, [rbp+1A0h]
                0x48, 0x8B, 0x4C, 0x24, 0x70,             // mov rcx, [rsp+70h]
                0xC6, 0x00, 0x01,                         // mov byte ptr [rax], 1
            };
            site1.CopyTo(fn, 0x1B7);

            // Site 2 at +0x41a (must NEVER be matched or patched)
            byte[] site2 =
            {
                0xF6, 0xD8,             // neg al
                0x45, 0x1B, 0xC0,       // sbb r8d, r8d
                0x41, 0x83, 0xE0, 0x50, // and r8d, 50h
                0x41, 0xFF, 0xC0,       // inc r8d
            };
            site2.CopyTo(fn, 0x41A);

            if (includeClamp)
            {
                byte[] clamp =
                {
                    0x8B, 0x8D, 0xA0, 0x01, 0x00, 0x00, // mov ecx, [rbp+1A0h]
                    0x8D, 0x04, 0x09,                   // lea eax, [rcx+rcx]
                    0x83, 0xF8, 0x01,                   // cmp eax, 1
                    0x7E, 0x1C,                         // jle +0x493
                    (byte)(use39ClampEncoding ? 0x39 : 0x3B),
                    (byte)(use39ClampEncoding ? 0xD8 : 0xC3), // cmp eax, ebx
                    0x7C, 0x1D,                         // jl +0x498
                };
                clamp.CopyTo(fn, 0x469);
            }

            return fn;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TryFindPatchSite_MatchesRealOpenBetaFixtureAndLeavesSite2Untouched(bool use39Clamp)
        {
            byte[] fn = BuildOpenBetaAddModifierFixture(use39ClampEncoding: use39Clamp);
            byte[] site2Before = fn.AsSpan(0x41A, 12).ToArray();

            bool ok = ModifierCapPolicy.TryFindPatchSite(fn, ModifierCapPolicy.DefaultRaisedCap, out int immOffset, out string detail);

            Assert.True(ok, detail);
            Assert.Equal(4096, ModifierCapPolicy.DefaultRaisedCap);
            Assert.Equal(4096, ModifierCapPolicy.MaxSafeCap);
            Assert.Equal(0x1C6, immOffset);
            Assert.Equal(81, BinaryPrimitives.ReadInt32LittleEndian(fn.AsSpan(immOffset, 4)));
            Assert.Contains("reg=ebx", detail);
            Assert.Contains("list=rax", detail);
            // Verify Site 2 (0x41A..0x425) is nowhere near immOffset and remains untouched after patching imm32.
            Assert.NotInRange(immOffset, 0x41A, 0x425);
            BinaryPrimitives.WriteInt32LittleEndian(fn.AsSpan(immOffset, 4), ModifierCapPolicy.DefaultRaisedCap);
            Assert.Equal(4096, BinaryPrimitives.ReadInt32LittleEndian(fn.AsSpan(immOffset, 4)));
            Assert.Equal(site2Before, fn.AsSpan(0x41A, 12).ToArray());
        }

        [Fact]
        public void TryFindPatchSite_SupportsAlternateCalleeSavedAndExtendedRegisters()
        {
            // listReg = r12 (4D 85 E4), capReg = r14d (41 BE 51 00 00 00),
            // cmp [r12], r14d => REX 0x45 (R|B), 0x39, ModRM 0x34 (reg=6, rm=4), SIB 0x24
            // clamp: cmp r9d, 1 (41 83 F9 01), jle (0F 8E rel32), cmp r9d, r14d (45 3B CE), jl (0F 8C rel32)
            var fn = new byte[128];
            Array.Fill<byte>(fn, 0x90);
            byte[] site1 =
            {
                0x4D, 0x85, 0xE4,                   // test r12, r12
                0x74, 0x20,                         // je rel8
                0x41, 0xBE, 0x51, 0x00, 0x00, 0x00, // mov r14d, 51h (imm at +0x17)
                0x45, 0x39, 0x34, 0x24,             // cmp [r12], r14d
                0x7D, 0x10,                         // jge rel8
            };
            site1.CopyTo(fn, 0x10);

            byte[] clamp =
            {
                0x41, 0x83, 0xF9, 0x01,             // cmp r9d, 1
                0x0F, 0x8E, 0x10, 0x00, 0x00, 0x00, // jle rel32
                0x45, 0x3B, 0xCE,                   // cmp r9d, r14d
                0x0F, 0x8C, 0x08, 0x00, 0x00, 0x00, // jl rel32
            };
            clamp.CopyTo(fn, 0x50);

            bool ok = ModifierCapPolicy.TryFindPatchSite(fn, 2048, out int immOffset, out string detail);

            Assert.True(ok, detail);
            Assert.Equal(0x17, immOffset);
            Assert.Contains("reg=r14d", detail);
            Assert.Contains("list=r12", detail);
        }

        [Fact]
        public void TryFindPatchSite_SupportsRbpAndR13BaseDisp8Zero()
        {
            // listReg = r13 (4D 85 ED), capReg = esi (BE 51 00 00 00),
            // cmp [r13+0], esi => REX 0x41 (B), 0x39, ModRM 0x75 (mod=01, reg=6, rm=5), disp8=0x00
            var fn = new byte[128];
            Array.Fill<byte>(fn, 0x90);
            byte[] site1 =
            {
                0x4D, 0x85, 0xED,             // test r13, r13
                0x74, 0x20,                   // je rel8
                0xBE, 0x51, 0x00, 0x00, 0x00, // mov esi, 51h (imm at +0x16)
                0x41, 0x39, 0x75, 0x00,       // cmp [r13+0], esi
                0x7D, 0x10,                   // jge rel8
            };
            site1.CopyTo(fn, 0x10);

            byte[] clamp =
            {
                0x83, 0xFA, 0x01, // cmp edx, 1
                0x7E, 0x08,       // jle rel8
                0x39, 0xF2,       // cmp edx, esi (39 /r: reg=esi(6), rm=edx(2) -> 0xF2)
                0x7C, 0x04,       // jl rel8
            };
            clamp.CopyTo(fn, 0x50);

            bool ok = ModifierCapPolicy.TryFindPatchSite(fn, 4096, out int immOffset, out string detail);

            Assert.True(ok, detail);
            Assert.Equal(0x16, immOffset);
            Assert.Contains("reg=esi", detail);
            Assert.Contains("list=r13", detail);
        }

        [Fact]
        public void TryFindPatchSite_RejectsMissingGrowthClampOrMismatchedClampRegister()
        {
            byte[] noClamp = BuildOpenBetaAddModifierFixture(includeClamp: false);
            Assert.False(ModifierCapPolicy.TryFindPatchSite(noClamp, 4096, out _, out string detail1));
            Assert.Contains("growth-clamp-not-found", detail1);

            // Change growth clamp from `cmp eax, ebx` (3B C3) to `cmp eax, esi` (3B C6)
            byte[] wrongReg = BuildOpenBetaAddModifierFixture(includeClamp: true);
            wrongReg[0x469 + 15] = 0xC6;
            Assert.False(ModifierCapPolicy.TryFindPatchSite(wrongReg, 4096, out _, out string detail2));
            Assert.Contains("growth-clamp-not-found", detail2);
        }

        [Fact]
        public void TryFindPatchSite_RejectsAmbiguousMatches()
        {
            byte[] fn = BuildOpenBetaAddModifierFixture();
            // Duplicate Site 1 at +0x240
            fn.AsSpan(0x1B7, 27).CopyTo(fn.AsSpan(0x240, 27));

            Assert.False(ModifierCapPolicy.TryFindPatchSite(fn, 4096, out _, out string detail));
            Assert.Contains("ambiguous-cap-site(2)", detail);
        }

        [Fact]
        public void TryFindPatchSite_RejectsSite2OnlyAndNonCalleeSavedRegisters()
        {
            // Only Site 2 present -> must not match
            var onlySite2 = new byte[128];
            Array.Fill<byte>(onlySite2, 0x90);
            new byte[] { 0xF6, 0xD8, 0x45, 0x1B, 0xC0, 0x41, 0x83, 0xE0, 0x50, 0x41, 0xFF, 0xC0 }
                .CopyTo(onlySite2, 0x20);
            Assert.False(ModifierCapPolicy.TryFindPatchSite(onlySite2, 4096, out _, out string d1));
            Assert.Equal("cap-site-not-found", d1);

            // Non-callee-saved capReg (ecx = B9) -> must not match
            byte[] fn = BuildOpenBetaAddModifierFixture();
            fn[0x1C5] = 0xB9; // mov ecx, 51h
            fn[0x1CB] = 0x08; // cmp [rax], ecx
            Assert.False(ModifierCapPolicy.TryFindPatchSite(fn, 4096, out _, out string d2));
            Assert.Equal("cap-site-not-found", d2);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(80)]
        [InlineData(81)]
        [InlineData(4097)]
        [InlineData(10083)]
        public void TryFindPatchSite_RejectsOutOfRangeTargetCaps(int badCap)
        {
            byte[] fn = BuildOpenBetaAddModifierFixture();
            Assert.False(ModifierCapPolicy.TryFindPatchSite(fn, badCap, out _, out string detail));
            Assert.Contains("invalid-cap", detail);
        }

        [Fact]
        public void TryFindPatchSite_RejectsInvalidBufferLengths()
        {
            Assert.False(ModifierCapPolicy.TryFindPatchSite(ReadOnlySpan<byte>.Empty, 4096, out _, out _));
            Assert.False(ModifierCapPolicy.TryFindPatchSite(new byte[63], 4096, out _, out _));
            Assert.False(ModifierCapPolicy.TryFindPatchSite(new byte[8193], 4096, out _, out _));
        }

        [Theory]
        [InlineData(-5, 81)]
        [InlineData(0, 81)]
        [InlineData(81, 81)]
        [InlineData(144, 144)]
        [InlineData(2048, 2048)]
        [InlineData(4096, 4096)]
        [InlineData(4097, 4096)]
        [InlineData(10082, 4096)]
        public void NormalizeCap_ClampsSafelyToMaxSafeCap(int raw, int expected)
        {
            Assert.Equal(expected, ModifierCapPolicy.NormalizeCap(raw));
        }

        [Theory]
        [InlineData(40, 4096, 0, false, false, false)]
        [InlineData(4095, 4096, 0, false, false, false)]
        [InlineData(50, 4096, 2, true, true, false)]
        [InlineData(4096, 4096, 0, true, true, true)]
        [InlineData(4096, 4096, 3, true, true, true)]
        [InlineData(81, 81, 0, true, true, true)]
        [InlineData(-1, 4096, 1, true, true, false)]
        [InlineData(-1, 4096, 0, false, false, false)]
        public void ShouldRecoverOnExit_TriggersOnlyWhenMissingTraitsOrAtCap(
            int preCount, int cap, int missingTraits,
            bool expectRecover, bool expectTraits, bool expectEquip)
        {
            bool recover = ModifierCapPolicy.ShouldRecoverOnExit(
                preCount, cap, missingTraits, out bool traits, out bool equip);
            Assert.Equal(expectRecover, recover);
            Assert.Equal(expectTraits, traits);
            Assert.Equal(expectEquip, equip);
        }

        [Fact]
        public void ClassTraitLayout_MatchesSixSlotOpenBetaLayoutAndRejectsOverread()
        {
            Assert.Equal(6, ModifierCapPolicy.ClassTraitSlotCount);
            Assert.Equal(48, ModifierCapPolicy.ClassComponentTraitsBufferSize);
            Assert.Equal(736, ModifierCapPolicy.ClassComponentAttributeOffset);
            Assert.True(ModifierCapPolicy.IsClassTraitLayoutValid(752, 688, 48, 736, 8));

            Assert.False(ModifierCapPolicy.IsClassTraitLayoutValid(752, 688, 64, 736, 8));
            Assert.False(ModifierCapPolicy.IsClassTraitLayoutValid(752, 688, 48, 744, 8));
            Assert.False(ModifierCapPolicy.IsClassTraitLayoutValid(768, 688, 48, 736, 8));
            Assert.False(ModifierCapPolicy.IsClassTraitLayoutValid(752, 680, 48, 736, 8));
            Assert.False(ModifierCapPolicy.IsClassTraitLayoutValid(752, 688, 48, 736, 12));

            var classBytes = new byte[ModifierCapPolicy.ClassComponentNativeSize];
            for (int slot = 0; slot < 6; slot++)
                BinaryPrimitives.WriteInt64LittleEndian(classBytes.AsSpan(688 + slot * 8, 8), 0x100 + slot);
            // Nonzero sentinel bytes in Attribute (736..743), Class (744..747), Refresh+pad (748..751).
            classBytes.AsSpan(736, 16).Fill(0xAA);

            for (int slot = 0; slot < 6; slot++)
            {
                Assert.True(ModifierCapPolicy.TryReadClassTraitGuid(classBytes, slot, out long guid));
                Assert.Equal(0x100 + slot, guid);
            }
            Assert.False(ModifierCapPolicy.TryReadClassTraitGuid(classBytes, 6, out long slot6));
            Assert.Equal(0, slot6);
            Assert.False(ModifierCapPolicy.TryReadClassTraitGuid(classBytes, 7, out long slot7));
            Assert.Equal(0, slot7);
            Assert.False(ModifierCapPolicy.TryReadClassTraitGuid(classBytes, -1, out _));
        }

        [Fact]
        public void PatchOwnershipState_PreservesOriginalRxProtectionWhenForwardRestoreFails()
        {
            const uint rx = 0x20;
            const uint rwx = 0x40;
            int memValue = 81;
            uint memProtect = rx;
            int failRestoreCalls = 1; // Fail the very first restore to RX during forward write.
            var state = new ModifierCapPolicy.PatchOwnershipState();

            bool Protect(uint next, out uint prev)
            {
                prev = memProtect;
                if (next == rx && failRestoreCalls > 0)
                {
                    failRestoreCalls--;
                    return false;
                }
                memProtect = next;
                return true;
            }

            int active = state.ApplyVerifiedCap(
                4096,
                () => memValue,
                Protect,
                v => memValue = v,
                () => true,
                rwx);

            // Rollback must restore BOTH 81 AND original RX (0x20), never leaving 0x40!
            Assert.Equal(81, active);
            Assert.Equal(81, memValue);
            Assert.Equal(rx, memProtect);
            Assert.False(state.HasPendingObligation);
        }

        [Fact]
        public void PatchOwnershipState_RetriesPendingFlushAndProtectionEvenWhenBytesAreVanilla()
        {
            const uint rx = 0x20;
            const uint rwx = 0x40;
            int memValue = 81;
            uint memProtect = rx;
            bool allowFlush = false;
            bool allowRestoreProtect = false;
            int flushAttempts = 0;
            var state = new ModifierCapPolicy.PatchOwnershipState();

            bool Protect(uint next, out uint prev)
            {
                prev = memProtect;
                if (next == rx && !allowRestoreProtect) return false;
                memProtect = next;
                return true;
            }

            bool Flush()
            {
                flushAttempts++;
                return allowFlush;
            }

            // Forward write writes 4096, flush fails, protect restore fails; rollback writes 81, both still fail.
            Assert.Throws<InvalidOperationException>(() =>
                state.ApplyVerifiedCap(4096, () => memValue, Protect, v => memValue = v, Flush, rwx));

            Assert.Equal(81, memValue);
            Assert.Equal(rwx, memProtect);
            Assert.Equal(rx, state.OriginalProtect);
            Assert.True(state.FlushPending);
            Assert.True(state.ProtectRestorePending);
            Assert.True(state.HasPendingObligation);

            // Retry while flush still fails: MUST NOT early-return true even though memValue == 81.
            int beforeRetry = flushAttempts;
            Assert.False(state.TryRestore(() => memValue, Protect, v => memValue = v, Flush, rwx));
            Assert.Equal(beforeRetry + 1, flushAttempts);
            Assert.True(state.HasPendingObligation);

            // Now flush succeeds, but RX restore still fails: ownership stays held.
            allowFlush = true;
            Assert.False(state.TryRestore(() => memValue, Protect, v => memValue = v, Flush, rwx));
            Assert.False(state.FlushPending);
            Assert.True(state.ProtectRestorePending);
            Assert.Equal(rwx, memProtect);
            Assert.True(state.HasPendingObligation);

            // Once RX restore succeeds, ownership clears cleanly and page is back at 0x20.
            allowRestoreProtect = true;
            Assert.True(state.TryRestore(() => memValue, Protect, v => memValue = v, Flush, rwx));
            Assert.Equal(81, memValue);
            Assert.Equal(rx, memProtect);
            Assert.False(state.HasPendingObligation);
        }

        [Fact]
        public void PatchOwnershipState_DoesNotOverwriteForeignValueWhileRestoringOriginalProtect()
        {
            const uint rx = 0x20;
            const uint rwx = 0x40;
            int memValue = 81;
            uint memProtect = rx;
            bool allowRestoreProtect = false;
            int writes = 0;
            var state = new ModifierCapPolicy.PatchOwnershipState();

            bool Protect(uint next, out uint prev)
            {
                prev = memProtect;
                if (next == rx && !allowRestoreProtect) return false;
                memProtect = next;
                return true;
            }

            Assert.Throws<InvalidOperationException>(() =>
                state.ApplyVerifiedCap(4096, () => memValue, Protect, v =>
                {
                    writes++;
                    memValue = 144; // Foreign modification during write.
                }, () => true, rwx));

            Assert.Equal(1, writes);
            Assert.Equal(144, memValue);
            Assert.Equal(rwx, memProtect);
            Assert.True(state.ProtectRestorePending);

            allowRestoreProtect = true;
            Assert.False(state.TryRestore(() => memValue, Protect, _ => writes++, () => true, rwx));
            Assert.Equal(1, writes);
            Assert.Equal(144, memValue);
            Assert.Equal(rx, memProtect);
            Assert.False(state.ProtectRestorePending);
            Assert.True(state.HasOwnership);
        }

        [Fact]
        public void PatchOwnershipState_CleanInstallAndUninstallCycle()
        {
            const uint rx = 0x20;
            const uint rwx = 0x40;
            int memValue = 81;
            uint memProtect = rx;
            int flushes = 0;
            var state = new ModifierCapPolicy.PatchOwnershipState();

            bool Protect(uint next, out uint prev)
            {
                prev = memProtect;
                memProtect = next;
                return true;
            }

            int active = state.ApplyVerifiedCap(4096, () => memValue, Protect, v => memValue = v, () => { flushes++; return true; }, rwx);
            Assert.Equal(4096, active);
            Assert.Equal(4096, memValue);
            Assert.Equal(rx, memProtect);
            Assert.True(state.HasOwnership);
            Assert.False(state.FlushPending);
            Assert.False(state.ProtectRestorePending);

            Assert.True(state.TryRestore(() => memValue, Protect, v => memValue = v, () => { flushes++; return true; }, rwx));
            Assert.Equal(81, memValue);
            Assert.Equal(rx, memProtect);
            Assert.Equal(2, flushes);
            Assert.False(state.HasPendingObligation);
        }

        [Fact]
        public void TryRestoreOnVanillaAttemptsProtectionRestoreEvenWhenFlushFails()
        {
            const uint rx = 0x20;
            const uint rwx = 0x40;
            int memValue = 81;
            uint memProtect = rx;
            int protectRestores = 0;
            bool allowFlush = false;
            bool allowProtectRestore = false;
            var state = new ModifierCapPolicy.PatchOwnershipState();

            bool Protect(uint next, out uint prev)
            {
                prev = memProtect;
                if (next == rx && !allowProtectRestore)
                {
                    protectRestores++;
                    return false;
                }
                memProtect = next;
                if (next == rx) protectRestores++;
                return true;
            }

            Assert.Throws<InvalidOperationException>(() =>
                state.ApplyVerifiedCap(4096, () => memValue, Protect, v => memValue = v, () => allowFlush, rwx));
            Assert.Equal(81, memValue);
            Assert.Equal(rwx, memProtect);
            Assert.True(state.FlushPending);
            Assert.True(state.ProtectRestorePending);

            // On retry with flush STILL failing, TryRestore must still attempt and complete protection restore.
            allowProtectRestore = true;
            int restoresBefore = protectRestores;
            Assert.False(state.TryRestore(() => memValue, Protect, v => memValue = v, () => allowFlush, rwx));
            Assert.True(protectRestores > restoresBefore);
            Assert.Equal(rx, memProtect);
            Assert.True(state.FlushPending);
            Assert.False(state.ProtectRestorePending);

            // Once flush succeeds, TryRestore completes cleanly.
            allowFlush = true;
            Assert.True(state.TryRestore(() => memValue, Protect, v => memValue = v, () => allowFlush, rwx));
            Assert.False(state.HasPendingObligation);
        }
    }
}
