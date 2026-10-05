using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

// Direct DocumentRevision construction, mirroring DocumentRevisionTests/MaskCombineTests — no shared
// TestDoc helper exists yet in this suite.
file static class TestDoc
{
    public static DocumentRevision Revision(int width, int height) =>
        DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(width, height),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(new SizeI(width, height))
        );

    // ReadTile always materializes through a TileStore-backed pool (even for uniform tiles), so the
    // store-less MaskSurface.CreateUniform factory is unusable wherever a test reads pixels back.
    public static DocumentRevision RevisionWithUniformSelection(
        int width,
        int height,
        byte coverage
    )
    {
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var size = new SizeI(width, height);
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, coverage, store);
        return RevisionWithMaskSelection(width, height, MaskSurface.FromSurface(surface));
    }

    public static DocumentRevision RevisionWithMaskSelection(
        int width,
        int height,
        MaskSurface mask
    )
    {
        var size = new SizeI(width, height);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        return new DocumentRevision(
            new RevisionId(0),
            size,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size),
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );
    }
}

public sealed class SelectionCoverageTests
{
    [Fact]
    public void NoSelection_ClassifiesEveryTileFull_AndIsFullEverywhere()
    {
        var rev = TestDoc.Revision(512, 512);
        using var cov = SelectionCoverage.ForRevision(rev);
        Assert.True(cov.IsFullEverywhere);
        Assert.Equal(TileCoverageKind.Full, cov.Classify(new TileIndex(1, 1)));
        Assert.Equal(new RectI(0, 0, 512, 512), cov.Bounds);
    }

    [Fact]
    public void Uniform128Coverage_HalvesEffect_PerNormativeFormula()
    {
        var rev = TestDoc.RevisionWithUniformSelection(512, 512, coverage: 128);
        using var cov = SelectionCoverage.ForRevision(rev);
        Assert.False(cov.IsFullEverywhere);
        Assert.Equal(TileCoverageKind.Partial, cov.Classify(new TileIndex(0, 0)));
        // O=40, R=240 ⇒ written = 40 + (240-40)*128/255 = 40 + 100 = 140 (round-to-nearest).
        using var lease = cov.ReadTile(new TileIndex(0, 0));
        int written = CoverageMath.Apply(original: 40, result: 240, coverage: lease.Pixels[0]);
        Assert.Equal(140, written);
    }

    [Fact]
    public void ReadTile_OnFullCoverage_ThrowsWithGuidanceMessage()
    {
        var rev = TestDoc.Revision(256, 256);
        using var cov = SelectionCoverage.ForRevision(rev);
        var ex = Assert.Throws<InvalidOperationException>(() => cov.ReadTile(new TileIndex(0, 0)));
        Assert.Equal("no mask; classify first", ex.Message);
    }

    [Fact]
    public void Classify_UniformZero_UniformFull_AndPaintedTile_ReturnExpectedKinds()
    {
        var zeroRev = TestDoc.RevisionWithUniformSelection(256, 256, coverage: 0);
        using var zeroCov = SelectionCoverage.ForRevision(zeroRev);
        Assert.Equal(TileCoverageKind.None, zeroCov.Classify(new TileIndex(0, 0)));

        var fullRev = TestDoc.RevisionWithUniformSelection(256, 256, coverage: 255);
        using var fullCov = SelectionCoverage.ForRevision(fullRev);
        Assert.Equal(TileCoverageKind.Full, fullCov.Classify(new TileIndex(0, 0)));

        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var size = new SizeI(256, 256);
        var src = MaskSurface.CreateUniform(size, 0);
        using var writer = new SurfaceWriter(src.Surface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Fill(128);
        span[0] = 200; // break tile uniformity so TryGetUniform reports false ⇒ conservative Partial
        var completed = writer.Complete(out var delta);
        var paintedRev = TestDoc.RevisionWithMaskSelection(
            256,
            256,
            MaskSurface.FromSurface(completed)
        );
        delta.ReleaseAfters(); // hand off the writer ref -> revision is sole owner
        delta.Dispose();

        using var paintedCov = SelectionCoverage.ForRevision(paintedRev);
        Assert.Equal(TileCoverageKind.Partial, paintedCov.Classify(new TileIndex(0, 0)));
    }

    [Fact]
    public void Partial_StorelessUniformSelection_ReadsCoverageWithoutNre()
    {
        // MaskSurface.CreateUniform(size, coverage) is public and store-less: nothing stops a caller
        // from building a selection straight from it, so Classify->Partial->ReadTile must not depend
        // on a TileStore existing (regression for the NRE this factory used to trigger via Store!.Pool).
        var mask = MaskSurface.CreateUniform(new SizeI(256, 256), 128);
        var rev = TestDoc.RevisionWithMaskSelection(256, 256, mask);
        using var cov = SelectionCoverage.ForRevision(rev);

        Assert.Equal(TileCoverageKind.Partial, cov.Classify(new TileIndex(0, 0)));
        using var lease = cov.ReadTile(new TileIndex(0, 0));
        Assert.Equal(128, lease.Pixels[0]);
        Assert.Equal(128, lease.Pixels[^1]);
    }
}

public sealed class CoverageMathTests
{
    [Fact]
    public void Apply_RoundsSymmetrically_ForMirroredDeltas()
    {
        // The naive "+127 then truncating /" bias rounds negative products toward zero, so a
        // mirrored pair of operations at the same coverage would move by unequal amounts (O=240,R=40
        // would land on 141 instead of 140). Both directions must move by exactly 100.
        int down = CoverageMath.Apply(original: 240, result: 40, coverage: 128);
        int up = CoverageMath.Apply(original: 40, result: 240, coverage: 128);
        Assert.Equal(140, down);
        Assert.Equal(140, up);
        Assert.Equal(280, down + up);
    }

    [Fact]
    public void Apply_Supports16BitDomain()
    {
        // coverage stays byte-domain (0..255) regardless of image depth; 65535 = 255*257, so the
        // lerp divides evenly and pins the 16-bit path without rounding ambiguity.
        Assert.Equal(32896, CoverageMath.Apply(original: 0, result: 65535, coverage: 128));
    }

    [Fact]
    public void Apply_16BitDomain_RoundsNonExactRemainder()
    {
        // 65535 = 255*257 exactly, so Apply(0, 65535, *) divides evenly for *any* coverage and can
        // never independently stress rounding. Drop the result by one to 65534: 65534*100 =
        // 6,553,400, which is 155 short of the nearest multiple of 255 (255*25699 = 6,553,245), so
        // the exact quotient is 25699.607843... and round-to-nearest must land on 25700 - one more
        // than a naive truncating division (25699) would give.
        Assert.Equal(25700, CoverageMath.Apply(original: 0, result: 65534, coverage: 100));
    }
}
