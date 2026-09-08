namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

public sealed class GlyphDrawBatchTests
{
    [Fact]
    public void UniformAdjacentCellsShareOneDrawWithoutChangingTheOriginalRun()
    {
        var run = new GlyphRunData
        {
            EmSize = 15,
            X = 0,
            Y = 12,
            BidiLevel = 0,
            TextStart = 0,
            Indices = [1, 2, 3],
            ClusterMap = [0, 1, 2],
            Advances = [7, 7, 7],
            Offsets = new DWRITE_GLYPH_OFFSET[3],
        };
        GlyphPlacement[] placements =
        [
            new(0, 0, 1, 0, 0, 0, 0, 8, 1),
            new(0, 1, 1, 1, 7, 7, 8, 8, 1),
            new(0, 2, 1, 2, 14, 14, 16, 8, 1),
        ];
        var batch = Assert.Single(GlyphDrawBatch.Build([run], placements));
        Assert.Equal(3, batch.GlyphCount);
        Assert.Equal(new float[] { 8, 8, 7 }, batch.Advances);
        Assert.Equal(new float[] { 7, 7, 7 }, run.Advances);
    }

    [Theory]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "Consolas")]
    [InlineData("mixed á 界 letters", "Consolas")]
    [InlineData("aאבb", "Consolas")]
    [InlineData("ffi", "Times New Roman")]
    [InlineData("😀😀", "Segoe UI Emoji")]
    public void EveryGlyphRetainsItsPositionAcrossBatchBoundaries(string text, string font)
    {
        var clusters = new List<TextCluster>();
        int start = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            clusters.Add(new(start, rune.Utf16SequenceLength, 12));
            start += rune.Utf16SequenceLength;
        }
        using var shaped = DirectWriteShaper.Shape(text, font, 20, 0, clusters.ToArray());
        foreach (var original in shaped.Placements)
        {
            var batch = Assert.Single(
                shaped.DrawBatches,
                batch =>
                    shaped.Placements[batch.PlacementIndex].RunIndex == original.RunIndex
                    && shaped.Placements[batch.PlacementIndex].GlyphStart <= original.GlyphStart
                    && shaped.Placements[batch.PlacementIndex].GlyphStart + batch.GlyphCount
                        >= original.GlyphStart + original.GlyphCount
            );
            var placement = shaped.Placements[batch.PlacementIndex];
            var run = shaped.Runs[original.RunIndex];
            double originalOffset = 0,
                batchOffset = 0;
            int advanceStart = batch.Advances is null ? placement.GlyphStart : 0;
            var advances = batch.Advances ?? run.Advances;
            for (int glyph = placement.GlyphStart; glyph < original.GlyphStart; glyph++)
                batchOffset += advances[advanceStart + glyph - placement.GlyphStart];
            for (int glyph = 0; glyph < original.GlyphCount; glyph++)
            {
                double direction = (run.BidiLevel & 1) == 0 ? 1 : -1;
                double expected =
                    original.DestinationX
                    + original.ScaleX * (original.BaselineX - original.NaturalLeft + direction * originalOffset);
                double actual =
                    placement.DestinationX
                    + placement.ScaleX * (placement.BaselineX - placement.NaturalLeft + direction * batchOffset);
                Assert.InRange(Math.Abs(actual - expected), 0, 0.001);
                originalOffset += run.Advances[original.GlyphStart + glyph];
                batchOffset += advances[advanceStart + original.GlyphStart + glyph - placement.GlyphStart];
            }
            if (run.HasColorGlyphs || (run.BidiLevel & 1) != 0)
                Assert.Null(batch.Advances);
        }
    }
}
