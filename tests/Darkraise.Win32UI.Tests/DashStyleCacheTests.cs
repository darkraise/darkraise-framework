namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

public class DashStyleCacheTests
{
    [Fact]
    public void Solid_IsSolid_AndDashIsNot()
    {
        Assert.True(DashStyle.Solid.IsSolid);
        Assert.False(DashStyle.Dash(4, 4).IsSolid);
    }

    [Fact]
    public void Key_DiffersByOffset_SameByEquivalentPattern()
    {
        var a = DashStyle.Dash(4, 4, offset: 0f);
        var b = DashStyle.Dash(4, 4, offset: 2f);
        var c = DashStyle.Dash(4, 4, offset: 0f);
        Assert.NotEqual(a.Key(0, 0), b.Key(0, 0));
        Assert.Equal(a.Key(0, 0), c.Key(0, 0));
    }

    [Fact]
    public void Lru_NeverExceedsBound_Over1000DistinctOffsets()
    {
        int created = 0,
            evicted = 0;
        var lru = new StrokeStyleLru<nint>(capacity: 32, release: _ => evicted++);
        for (int i = 0; i < 1000; i++)
        {
            var dash = DashStyle.Dash(4, 4, offset: i * 0.1f);
            lru.GetOrCreate(in dash, 0, 0, static () => (nint)1, out bool wasNew);
            if (wasNew)
                created++;
        }
        Assert.True(lru.Count <= 32, $"LRU held {lru.Count} entries, cap is 32");
        Assert.True(created >= 1000 - 32, "distinct offsets should force evictions and recreations");
        Assert.True(evicted > 0, "eviction release callback should have fired");
    }

    [Fact]
    public void Lru_CacheHit_ReturnsSameHandle_WithoutCallingFactoryAgain()
    {
        int factoryCalls = 0;
        var lru = new StrokeStyleLru<nint>(capacity: 32);
        var dash = DashStyle.Dash(4, 4, offset: 1f);

        nint first = lru.GetOrCreate(
            in dash,
            0,
            0,
            () =>
            {
                factoryCalls++;
                return (nint)42;
            },
            out bool wasNewFirst
        );
        nint second = lru.GetOrCreate(
            in dash,
            0,
            0,
            () =>
            {
                factoryCalls++;
                return (nint)99;
            },
            out bool wasNewSecond
        );

        Assert.True(wasNewFirst);
        Assert.False(wasNewSecond);
        Assert.Equal(first, second);
        Assert.Equal(1, factoryCalls);
    }

    /// <summary>
    /// The property the name promises and the bound alone does not prove: eviction is by LAST USE,
    /// not by insertion. An insertion-order cache passes every other test in this file while
    /// throwing away the entry being asked for every frame — which is the one that costs most to
    /// rebuild.
    /// </summary>
    [Fact]
    public void Lru_EvictsTheLeastRecentlyUsedEntry_NotTheOldest()
    {
        var released = new List<nint>();
        var lru = new StrokeStyleLru<nint>(capacity: 3, release: released.Add);
        nint next = 1;
        void Add(float offset)
        {
            var dash = DashStyle.Dash(4, 4, offset: offset);
            lru.GetOrCreate(in dash, 0, 0, () => next++, out _);
        }

        Add(1f); // handle 1, the oldest by insertion
        Add(2f); // handle 2
        Add(3f); // handle 3
        Add(1f); // a HIT on the oldest: it is now the most recently used
        Add(4f); // over capacity — something must go

        Assert.Equal([(nint)2], released);
        Assert.Equal(3, lru.Count);
    }

    [Fact]
    public void Clear_ReleasesEveryEntry_AndEmptiesTheCache()
    {
        int released = 0;
        var lru = new StrokeStyleLru<nint>(capacity: 32, release: _ => released++);
        for (int i = 0; i < 5; i++)
        {
            var dash = DashStyle.Dash(4, 4, offset: i);
            lru.GetOrCreate(in dash, 0, 0, static () => (nint)1, out _);
        }

        lru.Clear();

        Assert.Equal(0, lru.Count);
        Assert.Equal(5, released);
    }
}
