using System;
using System.Buffers.Binary;

namespace CrucibleRestoration.Diagnostics
{
    /// <summary>
    /// Pure x64 structural pattern validator and recovery policy for lifting
    /// Quantum's hero modifier list cap from 81 (0x51) to 4096 (0x1000).
    /// OpenBeta uses PageBasedHeap (2 MiB / 10,082-item segment ceiling);
    /// 4096 * 208B = 851,968B fits inside a single 1 MiB buddy block even in
    /// Segment 0, with lazy doubling from 81 (Site 2 untouched so <=81 is
    /// 100% vanilla and 82..162 allocates only a 64 KiB bin).
    /// </summary>
    internal static class ModifierCapPolicy
    {
        internal const int VanillaCap = 81;
        internal const int DefaultRaisedCap = 4096;
        internal const int MaxSafeCap = 4096;
        internal const int MinFunctionLength = 64;
        internal const int MaxFunctionLength = 8192;

        internal const int ClassComponentNativeSize = 752;
        internal const int ClassComponentTraitsOffset = 688;
        internal const int ClassComponentTraitsBufferSize = 48;
        internal const int ClassComponentAttributeOffset = 736;
        internal const int ClassTraitSlotCount = 6;

        internal delegate bool ProtectMemoryFunc(uint newProtect, out uint oldProtect);

        internal static bool IsClassTraitLayoutValid(
            int classSize,
            int traitsOffset,
            int traitsBufferSize,
            int attributeOffset,
            int traitElementSize = 8)
        {
            if (classSize != ClassComponentNativeSize) return false;
            if (traitsOffset != ClassComponentTraitsOffset) return false;
            if (traitsBufferSize != ClassComponentTraitsBufferSize) return false;
            if (attributeOffset != ClassComponentAttributeOffset) return false;
            if (traitElementSize <= 0 || traitsBufferSize != ClassTraitSlotCount * traitElementSize) return false;
            return traitsOffset >= 0 &&
                   traitsOffset + traitsBufferSize <= attributeOffset &&
                   attributeOffset < classSize;
        }

        internal static bool TryReadClassTraitGuid(ReadOnlySpan<byte> classBytes, int slot, out long guid)
        {
            guid = 0;
            if ((uint)slot >= ClassTraitSlotCount) return false;
            int offset = ClassComponentTraitsOffset + slot * sizeof(long);
            if (offset + sizeof(long) > ClassComponentAttributeOffset ||
                offset + sizeof(long) > classBytes.Length)
                return false;
            guid = BinaryPrimitives.ReadInt64LittleEndian(classBytes.Slice(offset, sizeof(long)));
            return true;
        }

        /// <summary>
        /// Tracks native immediate ownership, original page protection, and
        /// pending cache-flush / protection-restore obligations so a failed
        /// rollback never forgets the original protection or clears ownership
        /// before bytes, instruction cache flush, and page protection are all
        /// confirmed restored.
        /// </summary>
        internal sealed class PatchOwnershipState
        {
            private const uint DefaultRwxProtect = 0x40;

            internal bool HasOwnership { get; private set; }
            internal int OwnedValue { get; private set; }
            internal bool HasOriginalProtect { get; private set; }
            internal uint OriginalProtect { get; private set; }
            internal bool FlushPending { get; private set; }
            internal bool ProtectRestorePending { get; private set; }

            internal bool HasPendingObligation =>
                HasOwnership || FlushPending || ProtectRestorePending;

            internal void Clear()
            {
                HasOwnership = false;
                OwnedValue = 0;
                HasOriginalProtect = false;
                OriginalProtect = 0;
                FlushPending = false;
                ProtectRestorePending = false;
            }

            internal int ApplyVerifiedCap(
                int target,
                Func<int> read,
                ProtectMemoryFunc protect,
                Action<int> writeInt32,
                Func<bool> flush,
                uint writeProtect = DefaultRwxProtect)
            {
                if (HasPendingObligation)
                    throw new InvalidOperationException("previous modifier limit restoration pending");
                if (target <= VanillaCap || target > MaxSafeCap || read() != VanillaCap)
                    throw new InvalidOperationException("unexpected modifier limit");

                bool confirmed = false;
                try
                {
                    bool wrote = WriteProtected(target, target, protect, writeInt32, flush, writeProtect);
                    confirmed = wrote && !FlushPending && !ProtectRestorePending && read() == target;
                }
                finally
                {
                    if (!confirmed && !TryRestore(read, protect, writeInt32, flush, writeProtect))
                        throw new InvalidOperationException("modifier limit rollback not confirmed");
                }

                if (confirmed)
                    return target;

                Clear();
                return VanillaCap;
            }

            internal bool TryRestore(
                Func<int> read,
                ProtectMemoryFunc protect,
                Action<int> writeInt32,
                Func<bool> flush,
                uint writeProtect = DefaultRwxProtect)
            {
                int current = read();

                if (current == VanillaCap)
                {
                    bool flushed = !FlushPending || SafeCall(flush);
                    if (flushed)
                        FlushPending = false;

                    bool protectionRestored = !ProtectRestorePending || TryRestoreProtection(protect);

                    if (!flushed || !protectionRestored || read() != VanillaCap || FlushPending || ProtectRestorePending)
                        return false;

                    Clear();
                    return true;
                }

                // Do not overwrite a foreign immediate change. Still attempt to
                // restore our original page protection if we left the page writable.
                if (!HasOwnership || current != OwnedValue)
                {
                    if (ProtectRestorePending)
                        TryRestoreProtection(protect);
                    return false;
                }

                bool wrote = WriteProtected(OwnedValue, VanillaCap, protect, writeInt32, flush, writeProtect);
                if (!wrote || FlushPending || ProtectRestorePending)
                    return false;

                if (read() != VanillaCap)
                    return false;

                Clear();
                return true;
            }

            private bool WriteProtected(
                int ownershipTarget,
                int value,
                ProtectMemoryFunc protect,
                Action<int> writeInt32,
                Func<bool> flush,
                uint writeProtect)
            {
                if (!protect(writeProtect, out uint observedOldProtect))
                    return false;

                HasOwnership = true;
                OwnedValue = ownershipTarget;
                // Never replace a saved non-RWX original protection with RWX on retry/rollback.
                if (!HasOriginalProtect || (!ProtectRestorePending && observedOldProtect != writeProtect))
                {
                    OriginalProtect = observedOldProtect;
                    HasOriginalProtect = true;
                }
                ProtectRestorePending = true;

                bool flushOk = false;
                try
                {
                    FlushPending = true;
                    writeInt32(value);
                    flushOk = SafeCall(flush);
                    if (flushOk)
                        FlushPending = false;
                }
                finally
                {
                    TryRestoreProtection(protect);
                }

                return flushOk && !ProtectRestorePending;
            }

            private bool TryRestoreProtection(ProtectMemoryFunc protect)
            {
                if (!ProtectRestorePending || !HasOriginalProtect)
                    return !ProtectRestorePending;
                bool restored;
                try
                {
                    restored = protect(OriginalProtect, out _);
                }
                catch
                {
                    return false;
                }
                if (restored)
                    ProtectRestorePending = false;
                return restored;
            }

            private static bool SafeCall(Func<bool> action)
            {
                try { return action(); }
                catch { return false; }
            }
        }

        internal static int NormalizeCap(int cap)
        {
            if (cap <= VanillaCap) return VanillaCap;
            return Math.Clamp(cap, VanillaCap, MaxSafeCap);
        }

        // Called only during installation. Failure after a write must leave
        // either the verified original limit or an explicit installation error.
        internal static int ApplyVerifiedCap(int target, Func<int> read, Func<int, bool> write)
        {
            if (target <= VanillaCap || target > MaxSafeCap || read() != VanillaCap)
                throw new InvalidOperationException("unexpected modifier limit");

            bool confirmed = false;
            try
            {
                confirmed = write(target) && read() == target;
            }
            finally
            {
                if (!confirmed && !TryRestoreCap(target, read, write))
                    throw new InvalidOperationException("modifier limit rollback not confirmed");
            }
            return confirmed ? target : VanillaCap;
        }

        internal static bool TryRestoreCap(int ownedValue, Func<int> read, Func<int, bool> write)
        {
            int current = read();
            if (current == VanillaCap) return true;
            // Another mod may have changed the limit since our installation.
            return current == ownedValue && write(VanillaCap) && read() == VanillaCap;
        }

        internal static bool ShouldRecoverOnExit(
            int preCleanupCount,
            int activeCap,
            int missingTraits,
            out bool refreshTraits,
            out bool refreshEquip)
        {
            bool wasAtCap = activeCap > 0 && preCleanupCount >= activeCap;
            refreshTraits = missingTraits > 0 || wasAtCap;
            refreshEquip = wasAtCap;
            return refreshTraits || refreshEquip;
        }

        /// <summary>
        /// Locates the unique 4-byte immediate inside ModifierSystem.AddModifier (9-arg)
        /// that controls the cap check, QList growth clamp, and overflow message argument:
        ///   test listReg64, listReg64
        ///   je   ...
        ///   mov  capReg32, 0x00000051      (callee-saved: EBX/ESI/EDI/R12D..R15D)
        ///   cmp  [listReg64], capReg32
        ///   jge  ...
        /// and confirms a matching QList growth clamp in the same function body:
        ///   cmp  tmp32, 1
        ///   jle  ...
        ///   cmp  tmp32, capReg32
        ///   jl   ...
        /// Site 2 (initial Hero QList alloc `and r8d, 50h; inc r8d`) is never matched.
        /// </summary>
        internal static bool TryFindPatchSite(
            ReadOnlySpan<byte> fnBytes,
            int targetCap,
            out int immOffset,
            out string detail)
        {
            immOffset = -1;
            if (targetCap <= VanillaCap || targetCap > MaxSafeCap)
            {
                detail = $"invalid-cap({targetCap})";
                return false;
            }

            if (fnBytes.Length < MinFunctionLength || fnBytes.Length > MaxFunctionLength)
            {
                detail = $"invalid-length({fnBytes.Length})";
                return false;
            }

            int matchCount = 0;
            int foundImmOffset = -1;
            int foundCapReg = -1;
            int foundListReg = -1;

            for (int i = 0; i < fnBytes.Length; i++)
            {
                if (!TryMatchTestSelf64(fnBytes, i, out int listReg, out int pos))
                    continue;
                if (!TryMatchJe(fnBytes, pos, out pos))
                    continue;
                if (!TryMatchMovCalleeSavedCap(fnBytes, pos, out int capReg, out int candidateImmOffset, out pos))
                    continue;
                if (capReg == listReg)
                    continue;
                if (!TryMatchCmpMemReg32(fnBytes, pos, listReg, capReg, out pos))
                    continue;
                if (!TryMatchJge(fnBytes, pos, out _))
                    continue;

                matchCount++;
                foundImmOffset = candidateImmOffset;
                foundCapReg = capReg;
                foundListReg = listReg;
            }

            if (matchCount == 0)
            {
                detail = "cap-site-not-found";
                return false;
            }

            if (matchCount > 1)
            {
                detail = $"ambiguous-cap-site({matchCount})";
                return false;
            }

            if (!HasGrowthClampForRegister(fnBytes, foundCapReg))
            {
                detail = $"growth-clamp-not-found(reg={RegName(foundCapReg)})";
                return false;
            }

            immOffset = foundImmOffset;
            detail = $"reg={RegName(foundCapReg)},list={RegName64(foundListReg)},imm=+0x{immOffset:X}";
            return true;
        }

        private static bool TryMatchTestSelf64(ReadOnlySpan<byte> bytes, int index, out int reg64, out int next)
        {
            reg64 = -1;
            next = index;
            if (index + 3 > bytes.Length) return false;
            byte rex = bytes[index];
            if (rex != 0x48 && rex != 0x4D) return false;
            if (bytes[index + 1] != 0x85) return false;
            byte modrm = bytes[index + 2];
            if ((modrm & 0xC0) != 0xC0) return false;
            int reg = (modrm >> 3) & 7;
            int rm = modrm & 7;
            if (reg != rm) return false;
            reg64 = rex == 0x4D ? 8 + rm : rm;
            next = index + 3;
            return true;
        }

        private static bool TryMatchJe(ReadOnlySpan<byte> bytes, int index, out int next)
        {
            next = index;
            if (index + 2 <= bytes.Length && bytes[index] == 0x74)
            {
                next = index + 2;
                return true;
            }
            if (index + 6 <= bytes.Length && bytes[index] == 0x0F && bytes[index + 1] == 0x84)
            {
                next = index + 6;
                return true;
            }
            return false;
        }

        private static bool TryMatchJge(ReadOnlySpan<byte> bytes, int index, out int next)
        {
            next = index;
            if (index + 2 <= bytes.Length && bytes[index] == 0x7D)
            {
                next = index + 2;
                return true;
            }
            if (index + 6 <= bytes.Length && bytes[index] == 0x0F && bytes[index + 1] == 0x8D)
            {
                next = index + 6;
                return true;
            }
            return false;
        }

        private static bool TryMatchMovCalleeSavedCap(
            ReadOnlySpan<byte> bytes,
            int index,
            out int capReg,
            out int immOffset,
            out int next)
        {
            capReg = -1;
            immOffset = -1;
            next = index;

            if (index + 5 <= bytes.Length)
            {
                byte op = bytes[index];
                if (op is 0xBB or 0xBE or 0xBF)
                {
                    int imm = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(index + 1, 4));
                    if (imm == VanillaCap)
                    {
                        capReg = op - 0xB8; // EBX=3, ESI=6, EDI=7
                        immOffset = index + 1;
                        next = index + 5;
                        return true;
                    }
                }
            }

            if (index + 6 <= bytes.Length && bytes[index] == 0x41)
            {
                byte op = bytes[index + 1];
                if (op is 0xBC or 0xBD or 0xBE or 0xBF)
                {
                    int imm = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(index + 2, 4));
                    if (imm == VanillaCap)
                    {
                        capReg = 8 + (op - 0xB8); // R12D=12..R15D=15
                        immOffset = index + 2;
                        next = index + 6;
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TryMatchCmpMemReg32(
            ReadOnlySpan<byte> bytes,
            int index,
            int listReg,
            int capReg,
            out int next)
        {
            next = index;
            int pos = index;
            byte expectedRex = (byte)(0x40 | (capReg >= 8 ? 4 : 0) | (listReg >= 8 ? 1 : 0));
            if (expectedRex != 0x40)
            {
                if (pos >= bytes.Length || bytes[pos] != expectedRex) return false;
                pos++;
            }

            if (pos + 2 > bytes.Length || bytes[pos] != 0x39) return false;
            pos++;

            int regLow = capReg & 7;
            int rmLow = listReg & 7;
            byte modrm = bytes[pos++];

            if (rmLow == 4) // [rsp] / [r12] requires SIB 0x24
            {
                byte expectedModrm = (byte)((regLow << 3) | 4);
                if (modrm != expectedModrm || pos >= bytes.Length || bytes[pos] != 0x24) return false;
                pos++;
            }
            else if (rmLow == 5) // [rbp+0] / [r13+0] requires mod=01 + disp8=0
            {
                byte expectedModrm = (byte)(0x40 | (regLow << 3) | 5);
                if (modrm != expectedModrm || pos >= bytes.Length || bytes[pos] != 0x00) return false;
                pos++;
            }
            else
            {
                byte expectedModrm = (byte)((regLow << 3) | rmLow);
                if (modrm != expectedModrm) return false;
            }

            next = pos;
            return true;
        }

        private static bool HasGrowthClampForRegister(ReadOnlySpan<byte> bytes, int capReg)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (!TryMatchCmpRegImm1(bytes, i, out int tmpReg, out int pos))
                    continue;
                if (tmpReg == capReg)
                    continue;
                if (!TryMatchJle(bytes, pos, out pos))
                    continue;
                if (!TryMatchCmpRegReg32(bytes, pos, tmpReg, capReg, out pos))
                    continue;
                if (!TryMatchJl(bytes, pos, out _))
                    continue;
                return true;
            }

            return false;
        }

        private static bool TryMatchCmpRegImm1(ReadOnlySpan<byte> bytes, int index, out int reg32, out int next)
        {
            reg32 = -1;
            next = index;
            if (index + 3 <= bytes.Length && bytes[index] == 0x83 && bytes[index + 2] == 0x01)
            {
                byte modrm = bytes[index + 1];
                if (modrm >= 0xF8)
                {
                    reg32 = modrm & 7;
                    next = index + 3;
                    return true;
                }
            }
            if (index + 4 <= bytes.Length && bytes[index] == 0x41 && bytes[index + 1] == 0x83 && bytes[index + 3] == 0x01)
            {
                byte modrm = bytes[index + 2];
                if (modrm >= 0xF8)
                {
                    reg32 = 8 + (modrm & 7);
                    next = index + 4;
                    return true;
                }
            }
            return false;
        }

        private static bool TryMatchJle(ReadOnlySpan<byte> bytes, int index, out int next)
        {
            next = index;
            if (index + 2 <= bytes.Length && bytes[index] == 0x7E)
            {
                next = index + 2;
                return true;
            }
            if (index + 6 <= bytes.Length && bytes[index] == 0x0F && bytes[index + 1] == 0x8E)
            {
                next = index + 6;
                return true;
            }
            return false;
        }

        private static bool TryMatchJl(ReadOnlySpan<byte> bytes, int index, out int next)
        {
            next = index;
            if (index + 2 <= bytes.Length && bytes[index] == 0x7C)
            {
                next = index + 2;
                return true;
            }
            if (index + 6 <= bytes.Length && bytes[index] == 0x0F && bytes[index + 1] == 0x8C)
            {
                next = index + 6;
                return true;
            }
            return false;
        }

        private static bool TryMatchCmpRegReg32(
            ReadOnlySpan<byte> bytes,
            int index,
            int tmpReg,
            int capReg,
            out int next)
        {
            // Encoding 1: 3B /r -> cmp tmpReg (reg), capReg (rm)
            if (TryMatchExactRegRegCmp(bytes, index, 0x3B, reg: tmpReg, rm: capReg, out next))
                return true;
            // Encoding 2: 39 /r -> cmp tmpReg (rm), capReg (reg)
            if (TryMatchExactRegRegCmp(bytes, index, 0x39, reg: capReg, rm: tmpReg, out next))
                return true;
            next = index;
            return false;
        }

        private static bool TryMatchExactRegRegCmp(
            ReadOnlySpan<byte> bytes,
            int index,
            byte opcode,
            int reg,
            int rm,
            out int next)
        {
            next = index;
            int pos = index;
            byte expectedRex = (byte)(0x40 | (reg >= 8 ? 4 : 0) | (rm >= 8 ? 1 : 0));
            if (expectedRex != 0x40)
            {
                if (pos >= bytes.Length || bytes[pos] != expectedRex) return false;
                pos++;
            }
            if (pos + 2 > bytes.Length || bytes[pos] != opcode) return false;
            byte expectedModrm = (byte)(0xC0 | ((reg & 7) << 3) | (rm & 7));
            if (bytes[pos + 1] != expectedModrm) return false;
            next = pos + 2;
            return true;
        }

        private static string RegName(int reg) => reg switch
        {
            0 => "eax",
            1 => "ecx",
            2 => "edx",
            3 => "ebx",
            4 => "esp",
            5 => "ebp",
            6 => "esi",
            7 => "edi",
            8 => "r8d",
            9 => "r9d",
            10 => "r10d",
            11 => "r11d",
            12 => "r12d",
            13 => "r13d",
            14 => "r14d",
            15 => "r15d",
            _ => $"r{reg}d"
        };

        private static string RegName64(int reg) => reg switch
        {
            0 => "rax",
            1 => "rcx",
            2 => "rdx",
            3 => "rbx",
            4 => "rsp",
            5 => "rbp",
            6 => "rsi",
            7 => "rdi",
            _ => $"r{reg}"
        };
    }
}
