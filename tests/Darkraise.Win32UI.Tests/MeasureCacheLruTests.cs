namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics.Direct2D;

public class MeasureCacheLruTests
{
    [Theory]
    [InlineData("kept")]
    [InlineData("evicted")]
    public void A12_a_reread_entry_survives_a_full_cache_of_newer_entries(string checkpoint)
    {
        var lru = new NativeLru<string, (float, float)>(2048);
        lru.Add("hot", (1f, 1f));
        for (int i = 0; i < 2047; i++)
            lru.Add($"f{i}", (0f, 0f));
        Assert.True(lru.TryGet("hot", out _));
        for (int i = 0; i < 2047; i++)
            lru.Add($"n{i}", (0f, 0f));

        if (checkpoint == "kept")
        {
            Assert.True(lru.TryGet("hot", out var value));
            Assert.Equal((1f, 1f), value);
            Assert.False(lru.TryGet("f0", out _));
            Assert.False(lru.TryGet("f2046", out _));
        }
        else
        {
            lru.Add("n2047", (0f, 0f));
            Assert.False(lru.TryGet("hot", out _));
            Assert.True(lru.TryGet("n0", out _));
        }
    }

    [Fact]
    public void A12_the_measure_cache_holds_2048_entries_least_recently_used()
    {
        D2DOffscreenHarness.Render(
            8,
            ctx =>
            {
                void Measure(string text) => ctx.MeasureText(text, "Segoe UI", 14f, 0);

                Assert.Equal(0, ctx.MeasureCacheCountForTest);
                Measure("s0");
                Assert.Equal(1, ctx.MeasureCacheCountForTest);

                for (int i = 1; i < 2100; i++)
                    Measure($"s{i}");
                Assert.Equal(2048, ctx.MeasureCacheCountForTest);
                Assert.Equal(0, ctx.MeasureCacheHitsForTest);

                Measure("s2099");
                Assert.Equal(1, ctx.MeasureCacheHitsForTest);
                Assert.Equal(2048, ctx.MeasureCacheCountForTest);

                Measure("s0");
                Assert.Equal(1, ctx.MeasureCacheHitsForTest);

                Measure("s53");
                Assert.Equal(2, ctx.MeasureCacheHitsForTest);

                Measure("x");
                Measure("s54");
                Assert.Equal(2, ctx.MeasureCacheHitsForTest);
            }
        );
    }

    [Fact]
    public void The_measure_cache_keeps_no_long_text()
    {
        D2DOffscreenHarness.Render(
            8,
            ctx =>
            {
                ctx.MeasureText(new string('a', 100_000), "Segoe UI", 14f, 0);
                Assert.Equal(0, ctx.MeasureCacheCountForTest);
            }
        );
    }
}
