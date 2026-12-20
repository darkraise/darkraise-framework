namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

public sealed class ShapedTextTests
{
    [Fact]
    public void OutlineFontRunsAvoidColorTranslationAndEmojiRetainsIt()
    {
        using var outline = DirectWriteShaper.Shape("ABC", "Consolas", 15, 0, [new(0, 3, 27)]);
        Assert.All(outline.Runs, run => Assert.False(run.HasColorGlyphs));
        using var emoji = DirectWriteShaper.Shape("😀", "Segoe UI Emoji", 20, 0, [new(0, 2, 24)]);
        Assert.Contains(emoji.Runs, run => run.HasColorGlyphs);
        using var fallback = DirectWriteShaper.Shape("A😀", "Consolas", 20, 0, [new(0, 1, 12), new(1, 2, 24)]);
        Assert.Contains(fallback.Runs, run => !run.HasColorGlyphs);
        Assert.Contains(fallback.Runs, run => run.HasColorGlyphs);
    }

    [Fact]
    public void AFamilyWithoutABoldFaceKeepsItsRegularShapeForEmboldening()
    {
        using var simulated = DirectWriteShaper.Shape("ABC", "Lucida Console", 20, 700 << 16, [new(0, 3, 36)]);
        Assert.NotNull(simulated.Regular);
        Assert.All(simulated.Regular.Runs, run => Assert.False(run.IsEmboldened));
        using var bold = DirectWriteShaper.Shape("ABC", "Consolas", 20, 700 << 16, [new(0, 3, 36)]);
        Assert.Null(bold.Regular);
    }

    [Theory]
    [InlineData(0xd800)]
    [InlineData(0xdc00)]
    public void InvalidUtf16IsRejectedBeforeNativeShaping(int surrogate)
    {
        string text = "A" + (char)surrogate;
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape(text, "Consolas", 14, 0, [new(0, text.Length, 16)]));
    }

    [Fact]
    public void BoundariesCannotSplitSurrogatesOrLeaveGaps()
    {
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape("😀", "Consolas", 14, 0, [new(0, 1, 8), new(1, 1, 8)]));
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape("ab", "Consolas", 14, 0, [new(1, 1, 8)]));
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape("ab", "Consolas", 14, 0, [new(0, 1, 8)]));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void InvalidAdvancesAreRejected(float advance)
    {
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape("a", "Consolas", 14, 0, [new(0, 1, advance)]));
    }

    [Theory]
    [InlineData("A", 1)]
    [InlineData("界", 2)]
    [InlineData("é", 1)]
    [InlineData("👩‍💻", 2)]
    public void SuppliedAdvanceSurvivesShapingAndFallback(string text, int columns)
    {
        using var shaped = DirectWriteShaper.Shape(text, "Consolas", 14, 0, [new(0, text.Length, columns * 9)]);
        Assert.Equal(columns * 9, shaped.Advance);
        Assert.True(shaped.Ascent > 0);
        Assert.True(shaped.Descent >= 0);
        Assert.NotEmpty(shaped.Runs);
        Assert.All(shaped.Placements, placement => Assert.True(float.IsFinite(placement.ScaleX)));
    }

    [Fact]
    public void LigaturesKeepTheCombinedAdvanceOfTheirInputClusters()
    {
        using var shaped = DirectWriteShaper.Shape("ffi", "Times New Roman", 20, 0, [new(0, 1, 8), new(1, 1, 12), new(2, 1, 9)]);
        Assert.Equal(29, shaped.Advance);
        Assert.Equal(29, shaped.Placements.Max(p => p.DestinationX + p.Advance));
    }

    [Fact]
    public void LogicalOrderSurvivesBidirectionalLayout()
    {
        using var shaped = DirectWriteShaper.Shape(
            "aאבb",
            "Consolas",
            14,
            0,
            [new(0, 1, 8), new(1, 1, 8), new(2, 1, 8), new(3, 1, 8)]
        );
        foreach (var placement in shaped.Placements)
            Assert.Equal(placement.TextStart * 8, placement.DestinationX);
    }

    [Fact]
    public void DisposalIsIdempotentAndReleasesFontReferences()
    {
        var shaped = DirectWriteShaper.Shape("abc", "Consolas", 14, 0, [new(0, 3, 24)]);
        var runs = shaped.Runs.ToArray();
        shaped.Dispose();
        shaped.Dispose();
        Assert.True(shaped.IsDisposed);
        Assert.All(runs, run => Assert.Equal(IntPtr.Zero, run.FontFace));
    }

    [Fact]
    public void NativeDrawingProducesPixelsAndRestoresTheTransform()
    {
        var surface = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                using var shaped = context.Shape("A界é", "Consolas", 20, 0, [new(0, 1, 12), new(1, 1, 24), new(2, 2, 12)]);
                context.Translate(4, 4);
                context.Draw(shaped, 0, 28, Color.White);
                context.FillRectangle(60, 60, 4, 4, new Color(255, 0, 0));
            }
        );
        Assert.Contains(Enumerable.Range(4, 44), x => Enumerable.Range(4, 30).Any(y => surface.At(x, y).A != 0));
        Assert.Equal((B: (byte)0, G: (byte)0, R: (byte)255, A: (byte)255), surface.At(65, 65));
        Assert.True(surface.IsTransparent(61, 61));
    }

    [Fact]
    public void ColorGlyphsProduceColoredPixelsWhenTheTargetSupportsThem()
    {
        bool supported = false;
        var surface = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                supported = context.SupportsColorGlyphs;
                using var shaped = context.Shape("😀", "Segoe UI Emoji", 40, 0, [new(0, 2, 48)]);
                context.Draw(shaped, 4, 52, Color.White);
            }
        );
        Assert.Contains(surface.Bgra, component => component != 0);
        if (supported)
            Assert.True(
                Enumerable.Range(0, surface.Size * surface.Size).Any(i => surface.Bgra[i * 4] != surface.Bgra[i * 4 + 2]),
                "The color glyph path only produced grayscale pixels."
            );
    }

    [Fact]
    public void FractionalClippingPreservesTheEdgeCoverage()
    {
        var surface = D2DOffscreenHarness.Render(
            16,
            context =>
            {
                context.SetClip(1.5f, 1.5f, 5f, 5f);
                context.FillRectangle(0, 0, 16, 16, Color.White);
                context.ResetClip();
            }
        );
        Assert.True(surface.IsTransparent(0, 3));
        Assert.InRange(surface.At(1, 3).A, (byte)1, (byte)254);
        Assert.Equal(255, surface.At(3, 3).A);
        Assert.InRange(surface.At(6, 3).A, (byte)1, (byte)254);
        Assert.True(surface.IsTransparent(7, 3));
    }
}
