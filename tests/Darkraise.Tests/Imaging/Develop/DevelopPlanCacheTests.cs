using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

// v0.30 finding 9: a cancelled frame's last tiles finish beside the newer frame's, and with one cached plan
// the two alternate and recompile on every tile.
public sealed class DevelopPlanCacheTests
{
    private static DevelopParameters Exposure(double ev) =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = ev },
        };

    private static void Render(DevelopTestHarness h, DevelopParameters p)
    {
        var dst = new byte[TileFormat.TileSize * TileFormat.TileSize * 4];
        Assert.True(h.Provider.TryRenderLevelTile(h.RevisionWithDevelop(p), 0, new TileIndex(0, 0), dst));
    }

    [Fact]
    public void TwoAlternatingParameterSets_CompileTwoPlans()
    {
        using var h = DevelopTestHarness.WithPaintedSource(256, 256);
        for (int i = 0; i < 20; i++)
            Render(h, Exposure(i % 2 == 0 ? 0.1 : 0.2));
        Assert.Equal(2, h.Provider.CompileCount);
    }

    [Fact]
    public void AThirdSet_EvictsTheOlderPlan()
    {
        using var h = DevelopTestHarness.WithPaintedSource(256, 256);
        Render(h, Exposure(0.1));
        Render(h, Exposure(0.2));
        Render(h, Exposure(0.3));
        Assert.Equal(3, h.Provider.CompileCount);

        Render(h, Exposure(0.2));
        Assert.Equal(3, h.Provider.CompileCount);

        Render(h, Exposure(0.1));
        Assert.Equal(4, h.Provider.CompileCount);
    }
}
