namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The glyph paths are authored on Lucide's 24-unit grid, and <see cref="IconPainter"/> bakes the
/// requested size into the geometry as a scale factor. The stroke has to travel through that same
/// factor: passed straight to the renderer it lands in device pixels, so every icon drawn below 24px
/// — which is nearly all chrome — came out heavier than its own artwork calls for, and the smaller
/// the slot the heavier it read.
/// </summary>
[Collection("ThemeManager")]
public class IconStrokeWeightTests
{
    public IconStrokeWeightTests() => ThemeManager.Initialize();

    private static float ThicknessAt(float size, float? weight = null)
    {
        var ctx = new RecordingDrawingContext();
        if (weight is { } w)
            IconPainter.Stroke(ctx, IconKind.Settings, 0, 0, size, Color.White, w);
        else
            IconPainter.Stroke(ctx, IconKind.Settings, 0, 0, size, Color.White);
        return ctx.Rects.Single(r => r.Op == "StrokePath").Thickness;
    }

    [Theory]
    [InlineData(16f, 1.0f)] // the chrome size: exactly one pixel
    [InlineData(24f, 1.5f)] // the design grid itself: the weight as authored
    [InlineData(32f, 2.0f)]
    public void DefaultStrokeScalesWithTheIconSize(float size, float expected) => Assert.Equal(expected, ThicknessAt(size), 3);

    [Fact]
    public void AnExplicitWeightIsReadOnTheDesignGridToo()
    {
        // A caller asking for 3 asks for three grid units, not three device pixels — so half-size
        // halves it. Without that the parameter would mean something different from the default.
        Assert.Equal(1.5f, ThicknessAt(12f, 3f), 3);
    }

    [Fact]
    public void TheDefaultIsLighterThanTheOldFlatTwoPixels()
    {
        // Guards the regression this fixes: a 16px icon used to stroke at a flat 2px.
        Assert.True(ThicknessAt(16f) < 2f);
    }
}
