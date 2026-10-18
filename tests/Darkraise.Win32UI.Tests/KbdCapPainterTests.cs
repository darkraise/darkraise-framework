namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class KbdCapPainterTests
{
    public KbdCapPainterTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(Kbd.KbdSize.Sm)]
    [InlineData(Kbd.KbdSize.Md)]
    [InlineData(Kbd.KbdSize.Lg)]
    public void MeasureMatchesTheKbdControl(Kbd.KbdSize size)
    {
        var kbd = new Kbd { Text = "Ctrl", Size = size };

        Assert.Equal(kbd.Measure(new Darkraise.Win32UI.Layout.Size(400, 100)), KbdCapPainter.Measure("Ctrl", size));
    }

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
