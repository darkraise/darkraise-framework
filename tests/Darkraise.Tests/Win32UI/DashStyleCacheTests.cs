namespace Darkraise.Tests.Win32UI;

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
