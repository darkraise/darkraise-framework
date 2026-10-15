// tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasHostViewTests.cs
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §5.6: the canvas under a floating layer, and the zoom capsule that floats in it.</summary>
[Collection("ThemeManager")]
public sealed class CanvasHostViewTests
{
    private static ZoomCapsule NewCapsule(List<string> pressed) =>
        new(() => pressed.Add("out"), () => pressed.Add("in"), () => pressed.Add("fit"), () => pressed.Add("1:1"));

    [Fact]
    public void TheHostHoldsTheCanvasUnderAnOverlayThatLetsPressesThrough()
    {
        using var canvas = new CanvasControl(post: _ => { });
        using var host = new CanvasHostView(canvas);

        Assert.Same(canvas, host.Canvas);
        Assert.Same(host, canvas.Parent);
        Assert.Equal(new Control[] { canvas, host.Overlay }, host.Children);
        Assert.False(host.Overlay.IsHitTestVisible);
        Assert.Null(host.Overlay.BackgroundColor);
        Assert.Equal(SurfaceLevel.None, host.Overlay.Surface);
        Assert.Same(host.OverlayLayout, host.Overlay.Layout);
    }

    [Fact]
    public void AFloatingPiece_IsAnchoredToTheEdgesItNames_AndStaysClickable()
    {
        using var host = new CanvasHostView(new CanvasControl(post: _ => { }));
        var capsule = NewCapsule([]);
        host.Overlay.Add(capsule);
        int inset = ThemeManager.Current.SpacingMd;
        host.OverlayLayout.SetPosition(capsule, right: inset, bottom: inset);

        var size = capsule.Measure(new Size(1000, 700));
        host.OverlayLayout.Arrange(host.Overlay.Children, new Rectangle(0, 0, 1000, 700), Padding.Zero);

        Assert.Equal(1000 - inset - size.Width, capsule.X);
        Assert.Equal(700 - inset - size.Height, capsule.Y);
        Assert.True(capsule.IsHitTestVisible);
    }

    [Fact]
    public void TheCapsulesButtonsAreSquare_AndEachRunsItsAction()
    {
        var pressed = new List<string>();
        using var capsule = NewCapsule(pressed);
        Button[] buttons = [capsule.ZoomOutButton, capsule.ZoomInButton, capsule.FitButton, capsule.ActualPixelsButton];

        Assert.All(
            buttons,
            b =>
            {
                Assert.Equal(EditorMetrics.IconButton, b.Width);
                Assert.Equal(EditorMetrics.IconButton, b.Height);
            }
        );

        foreach (var button in buttons)
            button.PerformClick();

        Assert.Equal(["out", "in", "fit", "1:1"], pressed);
        Assert.Equal("1:1", capsule.ActualPixelsButton.Text);
    }

    [Theory]
    [InlineData(45.8333, "45.8%")]
    [InlineData(12.5, "12.5%")]
    [InlineData(100.0, "100%")]
    [InlineData(1600.0, "1600%")]
    public void ThePercentage_HasOneDecimalBelowAHundred(double percent, string text)
    {
        using var capsule = NewCapsule([]);

        capsule.ZoomPercent = percent;

        Assert.Equal(text, ZoomCapsule.Format(percent));
        Assert.Equal(text, capsule.PercentTextForTest);
    }

    [Fact]
    public void ThePlateIsTheThemesOverlaySurface_SeenThrough()
    {
        using var capsule = NewCapsule([]);
        var surface = ThemeManager.Current.SurfaceOverlay;

        var plate = Assert.IsType<Darkraise.Win32UI.Graphics.Color>(capsule.BackgroundColor);

        Assert.Equal((surface.R, surface.G, surface.B), (plate.R, plate.G, plate.B));
        Assert.True(plate.A is > 0 and < 255);
        Assert.True(capsule.ShowBorder);
    }
}
