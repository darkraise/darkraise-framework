namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class KbdCapPainterTests
{
    public KbdCapPainterTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(Kbd.KbdSize.Sm, 4, 1)]
    [InlineData(Kbd.KbdSize.Md, 6, 2)]
    [InlineData(Kbd.KbdSize.Lg, 8, 3)]
    public void ACapIsItsBoldMonospaceTextPlusTheSizesPadding(Kbd.KbdSize size, int padX, int padY)
    {
        var (textWidth, textHeight) = Graphics.ThemeRenderer.MeasureText(
            "Ctrl",
            ThemeTokens.FontFamilyMono,
            KbdCapPainter.FontSize(size),
            fontWeight: ThemeManager.Current.FontWeightBold
        );
        var expected = new Darkraise.Win32UI.Layout.Size(
            (int)Math.Ceiling(textWidth) + 2 * padX,
            (int)Math.Ceiling(textHeight) + 2 * padY
        );

        Assert.Equal(expected, KbdCapPainter.Measure("Ctrl", size));
        Assert.Equal(expected, new Kbd { Text = "Ctrl", Size = size }.Measure(new Darkraise.Win32UI.Layout.Size(400, 100)));
    }

    [Fact]
    public void AnEmptyCapIsThePaddingAroundOneLineOfTheCapFont() =>
        Assert.Equal(
            new Darkraise.Win32UI.Layout.Size(12, (int)ThemeManager.Current.FontSizeSmall + 4),
            KbdCapPainter.Measure("", Kbd.KbdSize.Md)
        );

    [Fact]
    public void PaintCapDrawsTheKeycapRecipe()
    {
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();

        KbdCapPainter.PaintCap(ctx, "S", Kbd.KbdSize.Md, 10, 4, 20, 20);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface3);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderHover);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == tokens.BorderSubtle);
        var text = Assert.Single(ctx.Texts);
        Assert.Equal("S", text.Text);
        Assert.Equal(ThemeTokens.FontFamilyMono, text.FontFamily);
        Assert.Equal(tokens.Foreground, text.Color);
    }

    [Fact]
    public void PaintCapUsesAGivenTextColour()
    {
        var ctx = new RecordingDrawingContext();

        KbdCapPainter.PaintCap(ctx, "S", Kbd.KbdSize.Md, 0, 0, 20, 20, ThemeManager.Current.Destructive.Base);

        Assert.Equal(ThemeManager.Current.Destructive.Base, ctx.Texts.Single().Color);
    }
}
