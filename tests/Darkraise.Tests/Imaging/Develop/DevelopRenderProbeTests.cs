using System.Security.Cryptography;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopRenderProbeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Exposure(double ev) =>
        DevelopParameters.Defaults with
        {
            Tone = DevelopParameters.Defaults.Tone with { ExposureEv = ev },
        };

    [Fact]
    public async Task DigestLevel_HashesEveryTileTheProviderRenders_AndMovesWithTheParameters()
    {
        using var h = DevelopTestHarness.TexturedDocument(600, 300);
        var session = await h.Document.BeginDevelopAsync(Ct);
        try
        {
            await session.UpdateAsync(Exposure(0.5), Ct);
            string first = DevelopRenderProbe.DigestLevel(h.Document, 1);

            // Level 1 of 600 x 300 is 300 x 150: two tiles across, one down.
            var provider = h.Document.Compositor.Provider;
            var revision = h.Document.CurrentRevision;
            var dst = new byte[revision.Format.BytesPerTile];
            using var expected = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int tx = 0; tx < 2; tx++)
            {
                Assert.True(provider.TryRenderLevelTile(revision, 1, new TileIndex(tx, 0), dst));
                expected.AppendData(dst);
            }
            Assert.Equal(Convert.ToHexStringLower(expected.GetHashAndReset()), first);
            Assert.Equal(first, DevelopRenderProbe.DigestLevel(h.Document, 1));

            await session.UpdateAsync(Exposure(1.0), Ct);
            Assert.NotEqual(first, DevelopRenderProbe.DigestLevel(h.Document, 1));
        }
        finally
        {
            await session.CancelAsync();
        }
    }

    [Fact]
    public void DigestLevel_RefusesADocumentOutsideDevelop()
    {
        using var h = DevelopTestHarness.TexturedDocument(256, 256);
        Assert.Throws<InvalidOperationException>(() => DevelopRenderProbe.DigestLevel(h.Document, 0));
    }

    [Fact]
    public void DigestBaseLayer_HashesTheBottomLayersTilesInRowMajorOrder()
    {
        using var h = DevelopTestHarness.TexturedDocument(300, 260);
        var surface = h.BaseRasterSurface();
        using var expected = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            expected.AppendData(lease.Pixels);
        }
        Assert.Equal(4, surface.TilesX * surface.TilesY);
        Assert.Equal(Convert.ToHexStringLower(expected.GetHashAndReset()), DevelopRenderProbe.DigestBaseLayer(h.Document));
    }
}
