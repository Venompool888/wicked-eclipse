using System;
using System.Collections.Generic;
using CrucibleRestoration;
using Xunit;
using static CrucibleRestoration.BossRushContentState;
using static CrucibleRestoration.BrokenVowPolicy;

namespace CrucibleRestorationTests;

public sealed class BossRushContentStateTests
{
    [Fact]
    public void AdmissionRequiresAllThreeGroupsFromThisRealm()
    {
        for (int mask = 0; mask < 8; mask++)
        {
            var proof = Publish(10, (mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0);
            Assert.Equal(mask == 7, proof.Refusal(10) == null);
            Assert.NotNull(proof.Refusal(20));
            Assert.NotNull(proof.Refusal(0));
        }
        Assert.NotNull(Publish(0, true, true, true).Refusal(0));
    }

    [Fact]
    public void ReplacingResourcesDuringValidationInvalidatesEvenAReusedSessionAddress()
    {
        var before = Publish(10, true, true, true);
        Assert.True(before.StillCurrent(before));
        Assert.False(before.StillCurrent(Blocked("undo")));
        Assert.False(before.StillCurrent(Publish(20, true, true, true)));
        Assert.False(before.StillCurrent(Publish(10, true, true, true)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterruptedBatchRestoresEveryLiveEditBeforeAdmittingAReplacement(bool afterWriting)
    {
        // Eight staged asset identities with multiple edits, including the
        // extra spawn and the two independent empty loot overrides on floor 5.
        const int size = 32;
        for (int fail = 0; fail < size; ++fail)
        for (int undo = -1; undo <= fail; ++undo)
        {
            var ledger = new ContentLedger();
            var cells = new int[size];
            var pointers = new List<IntPtr>();
            for (int i = 0; i < 8; i++) pointers.Add(new IntPtr(100 + i));
            var operations = new List<(Action, Action)>();
            var gate = Blocked("initializing");
            bool first = true;
            for (int i = 0; i < size; i++)
            {
                int slot = i;
                operations.Add((() =>
                {
                    if (first && slot == fail && !afterWriting) throw new InvalidOperationException("prepare");
                    cells[slot] = 1;
                    if (first && slot == fail) throw new InvalidOperationException("after write");
                }, () =>
                {
                    if (first && slot == undo) throw new InvalidOperationException("temporary unavailability");
                    cells[slot] = 0;
                }));
            }

            var failure = Record.Exception(() => ledger.CommitBatch(operations, pointers, 10));
            Assert.NotNull(failure);
            Assert.Equal(undo >= 0, ledger.IsDirty);
            Assert.NotNull(gate.Refusal(10));
            Assert.Equal(undo >= 0 ? 1 : 0, ledger.PendingUndoCount);
            foreach (var pointer in pointers) Assert.False(ledger.HasApplied(pointer));
            if (ledger.IsDirty)
                Assert.Throws<InvalidOperationException>(() => ledger.CommitBatch(operations, pointers, 20));
            first = false;
            Assert.True(ledger.PrepareForSession(20));
            Assert.Equal(new int[size], cells);
            ledger.CommitBatch(operations, pointers, 20);
            gate = Publish(ledger.OwnerSessionId, true, true, true);
            Assert.Null(gate.Refusal(20));
            Assert.NotNull(gate.Refusal(10));
            foreach (var pointer in pointers) Assert.True(ledger.HasApplied(pointer));
            Assert.All(cells, value => Assert.Equal(1, value));
            gate = Blocked("undo");
            Assert.True(ledger.UndoAll());
            Assert.NotNull(gate.Refusal(20));
            Assert.Equal(new int[size], cells);
        }
    }
}
