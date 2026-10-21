using System.Reflection;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Controls;

using Color = Darkraise.Win32UI.Graphics.Color;
using ColorRgba = Darkraise.Imaging.Primitives.ColorRgba;

[Collection("ThemeManager")]
public sealed class GradientSwatchButtonTests
{
    private static (Color First, Color Last) Ends(GradientSwatchButton swatch)
    {
        var ctx = new RecordingDrawingContext();
        swatch.PaintSwatch(ctx, new Rectangle(0, 0, 72, 24));
        return (ctx.Fills[0].Color, ctx.Fills[^1].Color);
    }

    [Fact]
    public void WithNoAuthoredGradientItRunsBlackToWhite()
    {
        var swatch = new GradientSwatchButton(new GradientOptionsViewModel());

        Assert.Equal((new Color(0, 0, 0), new Color(255, 255, 255)), Ends(swatch));
    }

    [Fact]
    public void AnAuthoredGradientPaintsItsOwnEnds()
    {
        var gradient = new GradientOptionsViewModel
        {
            Authored = new GradientStopModel(new ColorRgba(255, 0, 0, 255), new ColorRgba(0, 0, 255, 255)),
        };

        Assert.Equal((new Color(255, 0, 0), new Color(0, 0, 255)), Ends(new GradientSwatchButton(gradient)));
    }

    [Fact]
    public void ReverseRunsTheGradientRightToLeft()
    {
        var gradient = new GradientOptionsViewModel
        {
            Authored = new GradientStopModel(new ColorRgba(255, 0, 0, 255), new ColorRgba(0, 0, 255, 255)),
            Reverse = true,
        };

        Assert.Equal((new Color(0, 0, 255), new Color(255, 0, 0)), Ends(new GradientSwatchButton(gradient)));
    }

    private static RecordingDrawingContext.Outline OutlineOf(GradientSwatchButton swatch)
    {
        var ctx = new RecordingDrawingContext();
        swatch.PaintSwatch(ctx, new Rectangle(0, 0, 72, 24));
        return Assert.Single(ctx.Outlines);
    }

    [Fact]
    public void KeyboardFocusDrawsTheFocusOutline()
    {
        var swatch = new GradientSwatchButton(new GradientOptionsViewModel());
        Assert.Equal(ThemeManager.Current.Border, OutlineOf(swatch).Color);

        typeof(Control).GetProperty(nameof(Control.IsFocusVisible))!.SetValue(swatch, true);

        var focused = OutlineOf(swatch);
        Assert.Equal(ThemeManager.Current.BorderFocus, focused.Color);
        Assert.Equal(2f, focused.Thickness);
    }

    private static bool PressKey(Control control, string handler, int keyCode)
    {
        var method = typeof(Control).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance)!;
        return method.Invoke(control, [keyCode]) is true;
    }

    [Fact]
    public void EnterOpensTheEditorFromTheKeyboard()
    {
        var swatch = new GradientSwatchButton(new GradientOptionsViewModel());
        int clicks = 0;
        swatch.Click += () => clicks++;

        Assert.True(PressKey(swatch, "OnKeyDown", 0x0D));

        Assert.Equal(1, clicks);
    }

    [Fact]
    public void SpaceOpensTheEditorWhenItIsReleased()
    {
        var swatch = new GradientSwatchButton(new GradientOptionsViewModel());
        int clicks = 0;
        swatch.Click += () => clicks++;

        Assert.True(PressKey(swatch, "OnKeyDown", 0x20));
        Assert.Equal(0, clicks);
        PressKey(swatch, "OnKeyUp", 0x20);

        Assert.Equal(1, clicks);
    }
}
