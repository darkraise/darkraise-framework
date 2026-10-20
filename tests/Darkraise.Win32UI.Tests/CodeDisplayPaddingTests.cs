namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Padding is part of <see cref="CodeDisplay"/>'s content box: the renderer paints the text inside it, so the
/// pre-paint input layout and the measure must read the same box.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayPaddingTests
{
    // Lines: 0 "line one" (len 8), 1 "  two" (len 5), 2 "third line here" (len 15)
    private const string Doc = "line one\n  two\nthird line here";

    public CodeDisplayPaddingTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(Padding padding) =>
        new()
        {
            Code = Doc,
            Width = 400,
            Height = 200,
            ReadOnly = false,
            Padding = padding,
        };

    private sealed class RelayoutSpyHost : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout() => LayoutCount++;
    }

    [Fact]
    public void APressBeforeTheFirstPaint_LandsWhereThePaddedTextIsPainted()
    {
        var padding = new Padding(48, 32, 0, 0);
        var painted = Editor(padding);
        VisualTreeRenderer.Render(painted, new RecordingDrawingContext(), painted.Width, painted.Height);
        var (x, y) = painted.PointAtForTest(1, 3);

        // Never painted, so its input runs on the pre-paint fallback layout.
        var fresh = Editor(padding);
        fresh.OnMouseDown(MouseButton.Left, x, y);
        fresh.OnMouseUp(MouseButton.Left, x, y);

        Assert.Equal((1, 3), (fresh.CaretLine, fresh.CaretColumn));
    }

    [Fact]
    public void TheMeasureAddsThePaddingAndTheBorderAroundTheContent()
    {
        var unbounded = new Size(int.MaxValue, int.MaxValue);
        var plain = new CodeDisplay { Code = Doc }.MeasureOverride(unbounded);
        var padded = new CodeDisplay { Code = Doc, Padding = new Padding(10, 6, 14, 8) }.MeasureOverride(unbounded);
        var borderless = new CodeDisplay { Code = Doc, ShowBorder = false }.MeasureOverride(unbounded);

        Assert.Equal((24, 14), (padded.Width - plain.Width, padded.Height - plain.Height));
        Assert.Equal((2, 2), (plain.Width - borderless.Width, plain.Height - borderless.Height));
    }

    [Fact]
    public void PaddingIsAddedWithOrWithoutTheBorder_AndTheBorderOnlyOnce()
    {
        var unbounded = new Size(int.MaxValue, int.MaxValue);
        var padding = new Padding(10, 6, 14, 8);
        var bare = new CodeDisplay { Code = Doc, ShowBorder = false }.MeasureOverride(unbounded);
        var borderlessPadded = new CodeDisplay
        {
            Code = Doc,
            ShowBorder = false,
            Padding = padding,
        }.MeasureOverride(unbounded);
        var borderedPadded = new CodeDisplay { Code = Doc, Padding = padding }.MeasureOverride(unbounded);

        Assert.Equal((24, 14), (borderlessPadded.Width - bare.Width, borderlessPadded.Height - bare.Height));
        Assert.Equal((26, 16), (borderedPadded.Width - bare.Width, borderedPadded.Height - bare.Height));
    }

    [Fact]
    public void TogglingShowBorder_AsksTheHostToRelayout()
    {
        var host = new RelayoutSpyHost { IsVisualNode = false };
        var cd = new CodeDisplay { Code = Doc };
        host.Add(cd);
        int before = host.LayoutCount;

        cd.ShowBorder = false;

        Assert.True(host.LayoutCount > before, $"expected the host to re-measure, but PerformLayout stayed at {before}");
    }
}
