using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class CodeDisplayLineBackgroundTests
{
    public CodeDisplayLineBackgroundTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Display(string code)
    {
        var display = new CodeDisplay
        {
            Code = code,
            Width = 400,
            Height = 200,
        };
        display.IsVisualNode = true;
        display.Measure(new Size(400, 200));
        display.ArrangeOverride(new Rectangle(0, 0, 400, 200));
        return display;
    }

    private static string Lines(int count) => string.Join("\n", Enumerable.Range(0, count).Select(i => $"line {i}"));

    [Fact]
    public void ALineBackground_PaintsBehindThatLineOnly()
    {
        var tint = MergeViewTests.Colors.Ours;
        var display = Display("a\nb\nc");
        display.LineBackground = line => line == 1 ? tint : null;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(display, ctx, 400, 200);

        Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tint);
    }

    [Fact]
    public void WithoutAHook_NothingIsTinted()
    {
        var display = Display("a\nb\nc");
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(display, ctx, 400, 200);

        Assert.Null(display.LineBackground);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == MergeViewTests.Colors.Ours);
    }

    [Fact]
    public void SettingTheVerticalOffset_ScrollsClampsAndRaisesScrollChangedOnce()
    {
        var display = Display(Lines(200));
        var raised = 0;
        display.ScrollChanged += () => raised++;

        display.VerticalScrollOffset = 100;
        var set = display.VerticalScrollOffset;
        display.VerticalScrollOffset = 100;
        display.VerticalScrollOffset = int.MaxValue;

        Assert.Equal(100, set);
        Assert.Equal(2, raised);
        Assert.True(display.VerticalScrollOffset < int.MaxValue);
    }

    [Fact]
    public void SettingTheHorizontalOffset_ScrollsALongLine()
    {
        var display = Display(new string('x', 2000));
        var raised = 0;
        display.ScrollChanged += () => raised++;

        display.HorizontalScrollOffset = 300;

        Assert.Equal(300, display.HorizontalScrollOffset);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void TheWheel_RaisesScrollChanged()
    {
        var display = Display(Lines(200));
        var raised = 0;
        display.ScrollChanged += () => raised++;

        ((IScrollable)display).HandleScroll(-120, false);

        Assert.True(raised >= 1);
    }
}
