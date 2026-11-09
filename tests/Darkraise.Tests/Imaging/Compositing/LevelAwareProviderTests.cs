using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class LevelAwareProviderTests
{
    private sealed class CountingProvider : ICompositeProvider
    {
        public int BaseTileCalls;
        public int LevelTileCalls;
        public bool AnswerLevels;

        public bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst, CancellationToken ct = default)
        {
            BaseTileCalls++;
            dst.Fill(0x11);
            return true;
        }

        public bool TryRenderLevelTile(
            DocumentRevision revision,
            int level,
            TileIndex tile,
            Span<byte> dst,
            CancellationToken ct = default
        )
        {
            LevelTileCalls++;
            if (!AnswerLevels)
                return false;
            dst.Fill(0x22);
            return true;
        }
    }

    [Fact]
    public void ARevisionWithoutAPreviewDeclinesEveryLevel()
    {
        ICompositeProvider provider = new LayerTreeCompositeProvider(global::Darkraise.Imaging.Testing.TestEngines.Text);
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(new SizeI(256, 256))
        );
        var dst = new byte[TileFormat.TileSize * TileFormat.TileSize * 4];
        Assert.False(provider.TryRenderLevelTile(revision, 2, default, dst));
        revision.Release();
    }

    [Fact]
    public void DecliningProvider_FallsBackToDeriveFromLevelZero()
    {
        var p = new CountingProvider { AnswerLevels = false };
        using var h = DevelopTestHarness.WithProvider(p, width: 512, height: 512);

        var lease = h.CompositeTile(level: 1, new TileIndex(0, 0));
        Assert.True(p.LevelTileCalls > 0, "the level hook was never offered the tile");
        Assert.True(p.BaseTileCalls > 0, "declining did not fall back to the level-0 path");
        Assert.Equal(0x11, lease.Span[0]);
    }

    [Fact]
    public void AnsweringProvider_SkipsLevelZeroEntirely()
    {
        var p = new CountingProvider { AnswerLevels = true };
        using var h = DevelopTestHarness.WithProvider(p, width: 512, height: 512);

        var lease = h.CompositeTile(level: 1, new TileIndex(0, 0));
        Assert.Equal(0, p.BaseTileCalls);
        Assert.Equal(0x22, lease.Span[0]);
    }

    [Fact]
    public void LevelZero_NeverConsultsTheLevelHook()
    {
        var p = new CountingProvider { AnswerLevels = true };
        using var h = DevelopTestHarness.WithProvider(p, width: 512, height: 512);

        h.CompositeTile(level: 0, new TileIndex(0, 0));
        Assert.Equal(0, p.LevelTileCalls);
        Assert.Equal(1, p.BaseTileCalls);
    }

    [Fact]
    public void LayerTreeComposites_AreByteIdenticalAcrossTheChange()
    {
        // The layer-tree provider does not implement the hook, so every level must composite exactly
        // as it did before this interface grew. Compare level 1 against a level-0-derived reference
        // built by the same code path the old Compositor used.
        using var h = DevelopTestHarness.WithLayerTree(width: 512, height: 512);
        var viaCompositor = h.CompositeTile(level: 1, new TileIndex(0, 0)).Span.ToArray();
        var viaDerive = h.DeriveFromLevelZero(level: 1, new TileIndex(0, 0));
        Assert.Equal(viaDerive, viaCompositor);
    }
}
