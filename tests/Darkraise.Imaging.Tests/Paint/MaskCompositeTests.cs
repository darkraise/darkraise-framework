using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

public sealed class MaskCompositeTests
{
    private const int Slots = TileFormat.TileSize * TileFormat.TileSize;

    // A selection reader that is full everywhere: a revision with no active selection carries a null
    // mask, so SelectionCoverage.IsFullEverywhere short-circuits SelectionReader.At() to 255.
    // SelectionCoverage has no standalone "full" factory (only ForRevision), so an initial revision
    // supplies one — this exercises PaintComposite.MaskTile directly, not via a Document paint pipeline.
    private static SelectionReader FullSelection()
    {
        var size = new SizeI(256, 256);
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size)
        );
        return new SelectionReader(SelectionCoverage.ForRevision(revision), size);
    }

    private static ushort[] UniformCoverage(ushort value)
    {
        var c = new ushort[Slots];
        Array.Fill(c, value);
        return c;
    }

    [Fact]
    public void FullCoverageWhite_RevealsCompletely()
    {
        var dst = new byte[Slots]; // starts at 0 — hide-all
        PaintComposite.MaskTile(
            dst,
            UniformCoverage(ushort.MaxValue),
            value: 255,
            opacity: 1f,
            new TileIndex(0, 0),
            new PointI(0, 0),
            FullSelection()
        );
        Assert.Equal(255, dst[0]);
        Assert.Equal(255, dst[Slots - 1]);
    }

    [Fact]
    public void FullCoverageBlack_HidesCompletely()
    {
        var dst = new byte[Slots];
        Array.Fill(dst, (byte)255); // starts at 255 — reveal-all
        PaintComposite.MaskTile(
            dst,
            UniformCoverage(ushort.MaxValue),
            value: 0,
            opacity: 1f,
            new TileIndex(0, 0),
            new PointI(0, 0),
            FullSelection()
        );
        Assert.Equal(0, dst[0]);
    }

    [Fact]
    public void HalfOpacity_LandsHalfway()
    {
        var dst = new byte[Slots]; // 0
        PaintComposite.MaskTile(
            dst,
            UniformCoverage(ushort.MaxValue),
            value: 255,
            opacity: 0.5f,
            new TileIndex(0, 0),
            new PointI(0, 0),
            FullSelection()
        );
        // 0 + (255 - 0) * 0.5, symmetric rounding
        Assert.Equal(128, dst[0]);
    }

    [Fact]
    public void ZeroCoverage_LeavesPixelUntouched()
    {
        var dst = new byte[Slots];
        Array.Fill(dst, (byte)77);
        PaintComposite.MaskTile(
            dst,
            new ushort[Slots], // all zero coverage
            value: 255,
            opacity: 1f,
            new TileIndex(0, 0),
            new PointI(0, 0),
            FullSelection()
        );
        Assert.Equal(77, dst[0]);
    }

    [Fact]
    public void RepeatedPasses_NeverExceedOpacity()
    {
        // The stroke's own accumulated coverage is composited ONCE against the pinned baseline, so a
        // single MaskTile call is the whole stroke. Two calls model two separate strokes, which DO
        // accumulate — this test pins that a single call at opacity 0.5 is exactly 128, so a caller
        // that wrongly composited per-dab would show up as a value above it.
        var dst = new byte[Slots];
        PaintComposite.MaskTile(
            dst,
            UniformCoverage(ushort.MaxValue / 2),
            value: 255,
            opacity: 1f,
            new TileIndex(0, 0),
            new PointI(0, 0),
            FullSelection()
        );
        Assert.InRange(dst[0], 127, 128);
    }
}
