using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

// v0.38 spec §3.5: a develop tile render takes its render's token, and the coarse build stops only when no
// live render still wants it.
public sealed class DevelopProviderCancellationTests
{
    private const int S = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static readonly DevelopParameters Colour = DevelopParameters.Defaults with
    {
        Tone = new ToneSettings { ExposureEv = 0.3 },
    };

    internal static readonly DevelopParameters Spatial = Colour with
    {
        Presence = new PresenceSettings { Clarity = 30 },
        Detail = new DetailSettings { NoiseReduction = new NoiseReductionSettings { Luminance = 30 } },
    };

    internal static DevelopParameters Look(string name) =>
        name switch
        {
            "colour" => Colour,
            "spatial" => Spatial,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such look"),
        };

    internal static DevelopCompositeProvider ProviderOver(DevelopTestHarness h, PlanePool pool) =>
        new(h.BaseSurface, h.Store, Matrix3.SRgbToXyz, pool: pool);

    internal static byte[] Render(DevelopCompositeProvider provider, DocumentRevision revision, CancellationToken ct)
    {
        var dst = new byte[S * S * 4];
        Assert.True(provider.TryRenderLevelTile(revision, 0, new TileIndex(0, 0), dst, ct));
        return dst;
    }

    [Theory]
    [InlineData("colour")]
    [InlineData("spatial")]
    public void ARenderCancelledBeforeItStarts_ThrowsAndDoesNoWork(string look)
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var pool = new PlanePool();
        using var provider = ProviderOver(h, pool);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => Render(provider, h.RevisionWithDevelop(Look(look)), cancelled.Token));
        Assert.Equal(0, provider.CompileCount);
        Assert.Equal(0, provider.CoarseBuildCount);
        Assert.Equal(0, pool.Outstanding);
    }

    [Theory]
    [InlineData("colour")]
    [InlineData("spatial")]
    public void ALiveToken_RendersWhatTheDefaultTokenRenders(string look)
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var revision = h.RevisionWithDevelop(Look(look));
        using var withToken = ProviderOver(h, new PlanePool());
        using var withoutToken = ProviderOver(h, new PlanePool());
        var dst = new byte[S * S * 4];
        Assert.True(withoutToken.TryRenderLevelTile(revision, 0, new TileIndex(0, 0), dst));

        Assert.Equal(dst, Render(withToken, revision, Ct));
    }
}
