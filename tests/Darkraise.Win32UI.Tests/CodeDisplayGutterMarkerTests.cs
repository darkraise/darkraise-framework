using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class CodeDisplayGutterMarkerTests
{
    public CodeDisplayGutterMarkerTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Display(string code, Func<int, GutterMarker>? markers)
    {
        var display = new CodeDisplay
        {
            Code = code,
            Width = 400,
            Height = 200,
            GutterMarkers = markers,
        };
        display.IsVisualNode = true;
        display.Measure(new Size(400, 200));
        display.ArrangeOverride(new Rectangle(0, 0, 400, 200));
        return display;
    }

    private static int AccentFills(CodeDisplay display)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(display, ctx, 400, 200);
        return ctx.Rects.Count(r => r.Color == ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void WithoutAHook_NoLineHasAMarker()
    {
        var display = Display("a\nb", null);

        Assert.Null(display.GutterMarkers);
        Assert.Null(display.GutterMarkerRect(0));
    }

    [Fact]
    public void OnlyMarkedLines_GetAMarker_InsideTheGutter()
    {
        var display = Display("a\nb\nc", line => line == 1 ? GutterMarker.Unticked : GutterMarker.None);

        var rect = display.GutterMarkerRect(1);

        Assert.NotNull(rect);
        Assert.Null(display.GutterMarkerRect(0));
        Assert.Null(display.GutterMarkerRect(2));
        Assert.True(
            rect.Value.X + rect.Value.Width <= display.DebugGutterWidth(),
            $"marker ends at {rect.Value.X + rect.Value.Width}"
        );
    }

    [Fact]
    public void ATickedMarker_PaintsTheAccentFill_AnUntickedOneDoesNot()
    {
        var ticked = Display("a\nb", line => line == 0 ? GutterMarker.Ticked : GutterMarker.None);
        var unticked = Display("a\nb", line => line == 0 ? GutterMarker.Unticked : GutterMarker.None);

        Assert.True(AccentFills(ticked) > AccentFills(unticked));
    }

    [Fact]
    public void ClickingAMarker_RaisesGutterMarkerClicked_WithItsLine()
    {
        var display = Display("a\nb\nc", line => line == 1 ? GutterMarker.Ticked : GutterMarker.None);
        var clicked = new List<int>();
        display.GutterMarkerClicked += clicked.Add;
        var rect = display.GutterMarkerRect(1)!.Value;

        display.OnMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        display.OnMouseUp(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.Equal([1], clicked);
    }

    [Fact]
    public void ClickingTheGutterOfAnUnmarkedLine_RaisesNothing()
    {
        var display = Display("a\nb\nc", line => line == 1 ? GutterMarker.Ticked : GutterMarker.None);
        var clicked = new List<int>();
        display.GutterMarkerClicked += clicked.Add;
        var rect = display.GutterMarkerRect(1)!.Value;

        display.OnMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2 + rect.Height * 2);

        Assert.Empty(clicked);
    }

    [Fact]
    public void ClickingAMarkedLinesGutterBesideItsMarker_RaisesNothing()
    {
        var display = Display("a\nb\nc", line => line == 1 ? GutterMarker.Ticked : GutterMarker.None);
        var clicked = new List<int>();
        display.GutterMarkerClicked += clicked.Add;
        var rect = display.GutterMarkerRect(1)!.Value;

        display.OnMouseDown(MouseButton.Left, rect.X - 4, rect.Y + rect.Height / 2);
        display.OnMouseUp(MouseButton.Left, rect.X - 4, rect.Y + rect.Height / 2);

        Assert.True(rect.X - 4 > 0);
        Assert.Empty(clicked);
    }
}
