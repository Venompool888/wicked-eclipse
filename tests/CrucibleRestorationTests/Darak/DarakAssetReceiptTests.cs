using System;
using DarakDualBoss;
using Xunit;

namespace DarakDualBossTests;

public class DarakAssetReceiptTests
{
    private static DarakAssetReceipt Read(int storage, int change = -1, int missing = -1, bool shifted = false)
    {
        var result = new DarakAssetReceipt(new IntPtr(storage));
        // The same controller key appears in different native tables.
        for (int i = 0; i < 23; ++i)
            result.Record(100 + i / 2, i == missing ? 0 : i + (i == change && shifted ? 2 : 1),
                new IntPtr(150 + i + (i == change && !shifted ? 1 : 0)));
        return result;
    }

    [Fact]
    public void OnlyAnIntactRegistrationOnTheOriginalStorageCanBeReused()
    {
        var prior = Read(4);
        Assert.True(Read(4).Matches(prior));
        Assert.False(Read(3).Matches(prior));
        Assert.False(Read(0).Matches(Read(0)));
        Assert.False(Read(4).Matches(null));
        for (int i = 0; i < 23; ++i)
        {
            Assert.False(Read(4, change: i).Matches(prior));
            Assert.False(Read(4, change: i, shifted: true).Matches(prior));
            var partial = Read(4, missing: i);
            Assert.False(partial.Empty);
            Assert.False(partial.Complete);
            Assert.False(partial.Matches(prior));
            Assert.False(partial.Matches(Read(4, missing: i)));
        }
    }

    [Fact]
    public void EmptyInvalidAndReorderedTablesAreNeverAnExistingRegistration()
    {
        var empty = new DarakAssetReceipt(new IntPtr(1));
        empty.Record(1, 0, IntPtr.Zero);
        Assert.True(empty.Empty);
        Assert.False(empty.Matches(empty));
        var a = new DarakAssetReceipt(new IntPtr(1));
        var b = new DarakAssetReceipt(new IntPtr(1));
        a.Record(17, 1, new IntPtr(10));
        b.Record(18, 1, new IntPtr(10));
        Assert.False(a.Matches(b));
        a.Record(18, 2, new IntPtr(11));
        b.Record(17, 2, new IntPtr(11));
        Assert.False(a.Matches(b));
        b.Record(19, 1, IntPtr.Zero);
        Assert.False(b.Complete);
        Assert.False(b.Matches(b));
    }
}
