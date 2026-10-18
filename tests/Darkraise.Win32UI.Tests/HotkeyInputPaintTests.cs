namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HotkeyInputPaintTests
{
    public HotkeyInputPaintTests() => ThemeManager.Initialize();

    private static readonly KeySequence CtrlS = new(new KeyChord(0x53, true, false, false));

    [Fact]
    public void RestIsTheSunkenWell()
    {
        var input = new HotkeyInput();

        Assert.Equal(ThemeManager.Current.SurfaceSunken, input.CurrentBoxStyle.Background);
        Assert.Equal(ThemeManager.Current.Border, input.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void AConflictTurnsTheBorderDestructive()
    {
        var input = new HotkeyInput { ConflictCheck = _ => "Save" };

        input.Value = CtrlS;

        Assert.Equal(ThemeManager.Current.Destructive.Base, input.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ItIsAtLeast160WideAndCellTall()
    {
        var size = new HotkeyInput().Measure(new Darkraise.Win32UI.Layout.Size(1000, 100));

        Assert.True(size.Width >= 160);
        Assert.Equal(ThemeManager.Current.Cell, size.Height);
    }

    [Fact]
    public void LargeIsCellLgTall()
    {
        var size = new HotkeyInput { Size = HotkeyInputSize.Lg }.Measure(new Darkraise.Win32UI.Layout.Size(1000, 100));

        Assert.Equal(ThemeManager.Current.CellLg, size.Height);
    }

    [Fact]
    public void AnEmptyInputPaintsThePlaceholder()
    {
        var input = new HotkeyInput();
        input.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 200, 32));
        var ctx = new RecordingDrawingContext();

        input.PaintForTest(ctx);

        Assert.Contains(ctx.Texts, t => t.Text == "Press a shortcut" && t.Color == ThemeManager.Current.ForegroundSubtle);
    }

    [Theory]
    [InlineData(true, 102)]
    [InlineData(false, 255)]
    public void TheRecordDotPulsesOnlyWithMotion(bool animations, int expectedAlpha)
    {
        using var motion = new MotionSettingsScope(animations);
        var input = new HotkeyInput();
        input.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 200, 32));
        input.StartRecording();
        ((IFrameTickable)input).OnFrameTick(600f);
        var ctx = new RecordingDrawingContext();

        input.PaintForTest(ctx);

        var dot = Assert.Single(ctx.Rects, r => r.Op == "FillEllipse" && r.W == 8f);
        Assert.Equal(expectedAlpha, dot.Color.A);
    }

    [Fact]
    public void AValuePaintsOneCapPerKey()
    {
        var input = new HotkeyInput { Value = CtrlS };
        input.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 200, 32));
        var ctx = new RecordingDrawingContext();

        input.PaintForTest(ctx);

        Assert.Equal(["Ctrl", "S"], ctx.Texts.Where(t => t.FontFamily == ThemeTokens.FontFamilyMono).Select(t => t.Text));
    }
}
