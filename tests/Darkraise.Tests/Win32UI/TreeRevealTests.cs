namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class TreeRevealTests
{
    private const int H = 20;

    private static TreeReveal Expanding(float progressMs, int anchor = 1, int count = 4)
    {
        var r = new TreeReveal();
        r.Start(expanding: true, anchor, count, [], durationMs: 100f);
        r.Tick(progressMs);
        return r;
    }

    private static TreeReveal Collapsing(float progressMs, int anchor = 1, int count = 4)
    {
        var departed = Enumerable.Range(0, count).Select(i => new TreeNode { Text = $"c{i}" }).ToList();
        var r = new TreeReveal();
        r.Start(expanding: false, anchor, count, departed, durationMs: 100f);
        r.Tick(progressMs);
        return r;
    }

    [Fact]
    public void Idle_IsTheSettledArithmetic()
    {
        var r = new TreeReveal();

        Assert.False(r.IsLive);
        Assert.Equal(5 * H, r.RowTop(5, H));
        Assert.Equal(5, r.FlatIndexAt(5 * H + 3, H, 10));
        Assert.Equal(-1, r.FlatIndexAt(10 * H, H, 10));
        Assert.Equal(0, r.Shift(H));
    }

    [Fact]
    public void ZeroDurationOrZeroRows_NeverGoesLive()
    {
        var r = new TreeReveal();
        r.Start(true, 1, 4, [], 0f);
        Assert.False(r.IsLive);
        r.Start(true, 1, 0, [], 100f);
        Assert.False(r.IsLive);
    }

    [Fact]
    public void Expand_StartsShut_AndSettlesOpen()
    {
        var r = new TreeReveal();
        r.Start(true, 1, 4, [], 100f);
        Assert.True(r.IsLive);
        Assert.Equal(0f, r.Progress);
        Assert.Equal(-4 * H, r.Shift(H));

        Assert.False(r.Tick(100f));
        Assert.False(r.IsLive);
        Assert.Equal(0, r.Shift(H));
    }

    [Fact]
    public void Expand_MidWay_ShiftsOnlyRowsAfterTheSubtree()
    {
        var r = Expanding(50f);
        int band = r.BandHeight(H);

        Assert.InRange(band, 1, 4 * H - 1);
        Assert.Equal(1 * H, r.RowTop(1, H)); // the toggled row
        Assert.Equal(3 * H, r.RowTop(3, H)); // inside the band: settled
        Assert.True(r.IsInBand(3));
        Assert.Equal(6 * H + band - 4 * H, r.RowTop(6, H)); // first row after the subtree
        Assert.Equal(2 * H + band, r.RowTop(6, H));
    }

    [Fact]
    public void Expand_MidWay_MapsYBackToRows()
    {
        var r = Expanding(50f);
        int band = r.BandHeight(H);

        Assert.Equal(1, r.FlatIndexAt(1 * H + 5, H, 10));
        Assert.Equal(2, r.FlatIndexAt(2 * H + 1, H, 10)); // top of the band
        Assert.Equal(6, r.FlatIndexAt(2 * H + band + 1, H, 10)); // just under the band
        Assert.Equal(7, r.FlatIndexAt(2 * H + band + H + 1, H, 10));
    }

    [Fact]
    public void Collapse_MidWay_PushesRowsDownByTheBand_AndTheBandHitsNothing()
    {
        var r = Collapsing(50f);
        int band = r.BandHeight(H);

        Assert.Equal(4, r.Departed.Count);
        Assert.InRange(band, 1, 4 * H - 1);
        Assert.False(r.IsInBand(2));
        Assert.Equal(2 * H + band, r.RowTop(2, H)); // the row after the toggled one, in the shrunk list
        Assert.Equal(-1, r.FlatIndexAt(2 * H + 1, H, 10)); // inside the band: a departed row
        Assert.Equal(2, r.FlatIndexAt(2 * H + band + 1, H, 10));
    }

    [Fact]
    public void Collapse_Settles_AndDropsTheDepartedRows()
    {
        var r = Collapsing(100f);

        Assert.False(r.IsLive);
        Assert.Empty(r.Departed);
        Assert.Equal(2 * H, r.RowTop(2, H));
    }

    [Fact]
    public void Stop_EndsAtOnce()
    {
        var r = Expanding(10f);
        r.Stop();

        Assert.False(r.IsLive);
        Assert.Equal(0, r.Shift(H));
        Assert.Equal(6 * H, r.RowTop(6, H));
    }
}
