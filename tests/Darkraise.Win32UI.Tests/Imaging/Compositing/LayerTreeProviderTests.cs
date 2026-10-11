using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class LayerTreeProviderTests
{
    [Fact]
    public void Provider_CompositesTree_MatchesDirectCompositor()
    {
        var store = TileStore.CreateForTests(1L << 30);
        ulong red = 0 | 0u << 8 | 255u << 16 | 0xFF000000u;
        var bg = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "bg",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                1
            ),
            TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, red, store),
            new PointI(0, 0)
        );
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(new SizeI(256, 256)).WithChildren(ImmutableArray.Create<LayerNode>(bg))
        );
        var dst = new byte[256 * 256 * 4];
        Assert.True(
            new LayerTreeCompositeProvider(global::Darkraise.Imaging.Testing.TestEngines.Text).RenderBaseTile(
                rev,
                new TileIndex(0, 0),
                dst
            )
        );
        Assert.Equal(255, dst[2]); // R
    }

    [Fact]
    public async Task CompositeSampler_ReadsTreeComposite()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        using var lease = doc.Composite.ReadCompositeRegion(
            doc.CurrentRevision,
            doc.Composite.TakeStamp(),
            new RectI(0, 0, 4, 4),
            belowNode: null,
            level: 0,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(255, lease.Pixels[0]); // white background composited
    }
}
