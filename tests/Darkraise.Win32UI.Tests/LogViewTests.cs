namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class LogViewTests
{
    public LogViewTests() => ThemeManager.Initialize();

    private const int W = 300;
    private const int VisibleRows = 10;
    private const int VkEnter = 0x0D;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkUp = 0x26;
    private const int VkDown = 0x28;

    private static int RowH => LogView.RowHeightForTest;

    private static LogView Make(int lines, int maxLines = 10000)
    {
        var view = new LogView { MaxLines = maxLines };
        view.Width = W;
        view.Height = VisibleRows * RowH;
        view.IsVisualNode = true;
        view.ArrangeOverride(new Rectangle(0, 0, W, VisibleRows * RowH));
        for (int i = 0; i < lines; i++)
            view.Append(Line(i));
        return view;
    }

    private static LogViewLine Line(int i, LogViewLevel level = LogViewLevel.Info) => new(level, $"line {i}", i);

    private static string[] Texts(LogView view) =>
        Enumerable.Range(0, view.Count).Select(i => view.LineAtForTest(i).Text).ToArray();

    private static RecordingDrawingContext Render(LogView view)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, W, VisibleRows * RowH);
        return ctx;
    }

    private static List<int> PaintedLines(LogView view) =>
        Render(view)
            .Texts.Where(t => t.Text.StartsWith("line ", StringComparison.Ordinal))
            .Select(t => int.Parse(t.Text["line ".Length..], CultureInfo.InvariantCulture))
            .ToList();

    // The middle of a row in view, counted from the top one.
    private static int RowY(int row) => row * RowH + RowH / 2;

    // The line whose row is painted as hovered, or null.
    private static string? HoveredLine(LogView view)
    {
        var ctx = Render(view);
        var fill = ThemeManager.Current.HoverStepFor(view.HostSurface);
        var rows = ctx.Rects.Where(r => r.Op == "FillRectangle" && r.X == 0 && r.Color == fill).ToList();
        return rows.Count == 0 ? null : Assert.Single(ctx.Texts, t => t.Y == Assert.Single(rows).Y).Text;
    }

    [Fact]
    public void Append_KeepsLinesInOrderAndCountsThem()
    {
        var view = Make(3);
        Assert.Equal(3, view.Count);
        Assert.Equal(new[] { "line 0", "line 1", "line 2" }, Texts(view));
    }

    [Fact]
    public void MaxLines_DefaultsTo10000() => Assert.Equal(10000, new LogView().MaxLines);

    [Fact]
    public void BeyondMaxLines_TheOldestLinesDrop()
    {
        var view = Make(5, maxLines: 3);
        Assert.Equal(new[] { "line 2", "line 3", "line 4" }, Texts(view));
    }

    [Fact]
    public void AtTheDefaultCap_TheOldestLineDrops()
    {
        var view = Make(10001);
        Assert.Equal(10000, view.Count);
        Assert.Equal("line 1", view.LineAtForTest(0).Text);
        Assert.Equal("line 10000", view.LineAtForTest(9999).Text);
    }

    [Fact]
    public void LoweringMaxLines_DropsTheOldestAtOnce()
    {
        var view = Make(10);
        view.MaxLines = 4;
        Assert.Equal(new[] { "line 6", "line 7", "line 8", "line 9" }, Texts(view));
    }

    [Fact]
    public void MaxLinesBelowOne_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => new LogView { MaxLines = 0 });

    [Fact]
    public void Clear_RemovesEveryLine()
    {
        var view = Make(50);
        view.Clear();
        Assert.Equal(0, view.Count);
        Assert.Empty(PaintedLines(view));
        view.Append(Line(7));
        Assert.Equal(new[] { 7 }, PaintedLines(view));
    }

    [Fact]
    public void ALongLog_PaintsOnlyTheRowsInView()
    {
        var view = Make(1000);
        Assert.Equal(Enumerable.Range(990, 10), PaintedLines(view));
    }

    [Fact]
    public void AtTheBottom_NewLinesScrollIntoView()
    {
        var view = Make(100);
        Assert.Equal(view.MaxScrollForTest, view.ScrollOffsetForTest);
        view.Append(Line(100));
        Assert.Equal(view.MaxScrollForTest, view.ScrollOffsetForTest);
        Assert.Equal(Enumerable.Range(91, 10), PaintedLines(view));
    }

    [Fact]
    public void ScrolledUp_NewLinesLeaveTheViewWhereItIs()
    {
        var view = Make(100);
        view.SnapScrollForTest(20 * RowH);
        view.Append(Line(100));
        Assert.Equal(20 * RowH, view.ScrollOffsetForTest);
        Assert.Equal(Enumerable.Range(20, 10), PaintedLines(view));
    }

    [Fact]
    public void ScrolledUp_DroppingOldLinesKeepsTheSameLinesInView()
    {
        var view = Make(100, maxLines: 100);
        view.SnapScrollForTest(20 * RowH);
        view.Append(Line(100));
        view.Append(Line(101));
        Assert.Equal(Enumerable.Range(20, 10), PaintedLines(view));
    }

    [Fact]
    public void WheelingUp_StopsFollowing()
    {
        var view = Make(100);
        Assert.True(((IScrollable)view).HandleScroll(120, horizontal: false));
        view.Append(Line(100));
        Assert.True(view.ScrollOffsetForTest < view.MaxScrollForTest, "a view scrolled up must not jump back to the newest line");
    }

    [Fact]
    public void EachLevel_PaintsInItsColorAndTheMonospaceFace()
    {
        var view = Make(0);
        view.Append(Line(0, LogViewLevel.Info));
        view.Append(Line(1, LogViewLevel.Warning));
        view.Append(Line(2, LogViewLevel.Error));

        var texts = Render(view).Texts.Where(t => t.Text.StartsWith("line ", StringComparison.Ordinal)).ToList();

        var tokens = ThemeManager.Current;
        Assert.Equal(
            new[]
            {
                tokens.Foreground,
                ThemeTokens.SubtleForegroundFor(tokens.Warning),
                ThemeTokens.SubtleForegroundFor(tokens.Destructive),
            },
            texts.Select(t => t.Color)
        );
        Assert.All(texts, t => Assert.Equal(ThemeTokens.FontFamilyMono, t.FontFamily));
    }

    [Fact]
    public void HoveringATrimmedLine_ShowsItsWholeTextAsATooltip_AndAShortLineShowsNone()
    {
        var view = Make(0);
        var whole = "Run 1 of 'flow' failed at flow/n2: " + new string('x', 300) + " (line 2)";
        view.Append(new LogViewLine(LogViewLevel.Error, "short", 0));
        view.Append(new LogViewLine(LogViewLevel.Error, whole, 1));
        Render(view);

        view.OnMouseMove(10, RowH / 2);
        Assert.Null(view.LineTooltipForTest?.Target);

        view.OnMouseMove(10, RowH + RowH / 2);
        Assert.Equal(whole, view.LineTooltipForTest!.Text);
        Assert.InRange(view.LineTooltipForTest.MaxWidth, 240, 640);
        Assert.Same(view, view.LineTooltipForTest.Target);
        Assert.True(view.LineTooltipForTest.IsHoverPendingForTest || view.LineTooltipForTest.IsOpen);

        view.OnMouseLeave();
        Assert.Null(view.LineTooltipForTest.Target);
    }

    [Fact]
    public void ClickingALine_ActivatesItWithItsTag()
    {
        var view = Make(3);
        LogViewLine? activated = null;
        view.LineActivated += (_, e) => activated = e.Line;

        view.OnMouseMove(10, RowH + RowH / 2);
        view.OnClick();

        Assert.NotNull(activated);
        Assert.Equal("line 1", activated.Text);
        Assert.Equal(1, activated.Tag);
    }

    [Fact]
    public void Keys_MoveTheSelectionAndEnterActivatesIt()
    {
        var view = Make(5);
        var activated = new List<string>();
        view.LineActivated += (_, e) => activated.Add(e.Line.Text);

        Assert.False(view.OnKeyDown(VkEnter));
        Assert.True(view.OnKeyDown(VkEnd));
        Assert.True(view.OnKeyDown(VkUp));
        Assert.True(view.OnKeyDown(VkEnter));
        Assert.True(view.OnKeyDown(VkHome));
        Assert.True(view.OnKeyDown(VkDown));
        Assert.True(view.OnKeyDown(VkEnter));

        Assert.Equal(new[] { "line 3", "line 1" }, activated);
    }

    [Fact]
    public void PageKeys_MoveTheSelectionByTheRowsInView_AndTheViewFollows()
    {
        var view = Make(100);
        var selected = new List<string>();
        view.LineSelected += (_, e) => selected.Add(e.Line.Text);
        view.OnKeyDown(VkHome);

        Assert.True(view.OnKeyDown(VkPageDown));
        // Line 10 lies just below the ten rows in view, so one more row scrolls in.
        Assert.Equal(Enumerable.Range(1, 10), PaintedLines(view));
        Assert.True(view.OnKeyDown(VkPageDown));
        Assert.Equal(Enumerable.Range(11, 10), PaintedLines(view));
        Assert.True(view.OnKeyDown(VkPageUp));
        Assert.Equal(Enumerable.Range(10, 10), PaintedLines(view));

        Assert.Equal(new[] { "line 0", "line 10", "line 20", "line 10" }, selected);
    }

    [Fact]
    public void PageKeys_StopAtTheFirstAndTheLastLine()
    {
        var view = Make(15);
        var selected = new List<string>();
        view.LineSelected += (_, e) => selected.Add(e.Line.Text);
        view.OnKeyDown(VkHome);

        view.OnKeyDown(VkPageDown);
        view.OnKeyDown(VkPageDown);
        view.OnKeyDown(VkPageUp);
        view.OnKeyDown(VkPageUp);

        Assert.Equal(new[] { "line 0", "line 10", "line 14", "line 4", "line 0" }, selected);
    }

    [Theory]
    [InlineData(VkPageUp)]
    [InlineData(VkPageDown)]
    [InlineData(VkUp)]
    [InlineData(VkDown)]
    public void WithNothingSelected_AKeyTakesTheNewestLine(int key)
    {
        var view = Make(100);
        LogViewLine? selected = null;
        view.LineSelected += (_, e) => selected = e.Line;

        Assert.True(view.OnKeyDown(key));

        Assert.Equal("line 99", selected?.Text);
    }

    [Fact]
    public void PagingUp_StopsFollowing_AndPagingBackDownFollowsAgain()
    {
        var view = Make(100);
        view.OnKeyDown(VkEnd);

        view.OnKeyDown(VkPageUp);
        view.Append(Line(100));
        Assert.Equal(Enumerable.Range(89, 10), PaintedLines(view));

        view.OnKeyDown(VkPageDown);
        view.OnKeyDown(VkPageDown);
        view.Append(Line(101));
        Assert.Equal(Enumerable.Range(92, 10), PaintedLines(view));
    }

    [Fact]
    public void AnEmptyLog_LeavesThePageKeysToItsHost()
    {
        var view = Make(0);

        Assert.False(view.OnKeyDown(VkPageUp));
        Assert.False(view.OnKeyDown(VkPageDown));
    }

    [Fact]
    public void AfterAResize_ThePageKeysGoByTheNewHeight_BeforeThePaint()
    {
        var view = Make(100);
        Render(view);
        LogViewLine? selected = null;
        view.LineSelected += (_, e) => selected = e.Line;
        view.Height = 4 * RowH;
        view.ArrangeOverride(new Rectangle(0, 0, W, 4 * RowH));

        view.OnKeyDown(VkHome);
        view.OnKeyDown(VkPageDown);

        Assert.Equal("line 4", selected?.Text);
        Assert.Equal(RowH, view.ScrollOffsetForTest); // lines 1 to 4 in view
    }

    [Fact]
    public void AfterAKeyScrolls_TheLineNowUnderTheStillPointerIsHoveredAndClicked()
    {
        var view = Make(100);
        LogViewLine? activated = null;
        view.LineActivated += (_, e) => activated = e.Line;
        view.OnMouseMove(10, RowY(5));
        Assert.Equal("line 95", HoveredLine(view));

        view.OnKeyDown(VkHome);

        Assert.Equal("line 5", HoveredLine(view));
        view.OnClick();
        Assert.Equal("line 5", activated?.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // another window or a popup takes the capture, so no release comes
    public void AScrollbarDragThatEndsOverALine_HoversThatLineOnly(bool captureLost)
    {
        var view = Make(100);
        view.SnapScrollForTest(0);
        Render(view);
        view.OnMouseMove(10, RowY(2));
        view.OnMouseMove(W - 2, 20);
        view.OnMouseDown(MouseButton.Left, W - 2, 20);

        view.OnMouseMove(10, RowY(5));
        Assert.True(view.ScrollOffsetForTest > 0, "the drag must really scroll");
        Assert.Null(HoveredLine(view)); // the pointer holds the scrollbar, not the line it passes
        if (captureLost)
            view.OnMouseCaptureLost();
        else
            view.OnMouseUp(MouseButton.Left, 10, RowY(5));

        Assert.Equal($"line {(view.ScrollOffsetForTest + RowY(5)) / RowH}", HoveredLine(view));
    }

    [Theory]
    [InlineData(-40)]
    [InlineData(W + 40)]
    public void AScrollbarDragReleasedBesideTheLog_HoversNoLine(int x)
    {
        var view = Make(100);
        view.SnapScrollForTest(0);
        Render(view);
        view.OnMouseMove(W - 2, 20);
        view.OnMouseDown(MouseButton.Left, W - 2, 20);
        view.OnMouseMove(x, RowY(5));

        view.OnMouseUp(MouseButton.Left, x, RowY(5));

        Assert.True(view.ScrollOffsetForTest > 0, "the drag must really scroll");
        Assert.Null(HoveredLine(view));
    }

    [Fact]
    public void TheSelection_StaysOnItsLineWhenOldLinesDrop()
    {
        var view = Make(5, maxLines: 5);
        LogViewLine? activated = null;
        view.LineActivated += (_, e) => activated = e.Line;

        view.OnKeyDown(VkHome);
        view.OnKeyDown(VkDown);
        view.Append(Line(5));
        view.OnKeyDown(VkEnter);

        Assert.Equal("line 1", activated?.Text);
    }

    [Fact]
    public void ASelectedLineThatDrops_LeavesNothingSelected()
    {
        var view = Make(5, maxLines: 5);
        view.OnKeyDown(VkHome);
        view.Append(Line(5));
        Assert.False(view.OnKeyDown(VkEnter));
    }

    [Fact]
    public void AClickAfterAnAppendActivatesTheLineNowUnderThePointer()
    {
        var view = Make(100);
        LogViewLine? activated = null;
        view.LineActivated += (_, e) => activated = e.Line;

        view.OnMouseMove(10, 5 * RowH + RowH / 2);
        view.Append(Line(100));
        view.OnClick();

        Assert.Equal("line 96", activated?.Text);
        Assert.Equal(96, activated?.Tag);
    }

    [Fact]
    public void WithPadding_TheNewestLinesStayReachable()
    {
        var view = Make(100);
        view.Padding = new Padding(0, RowH, 0, RowH);
        view.ArrangeOverride(new Rectangle(0, 0, W, VisibleRows * RowH));

        Assert.Equal(Enumerable.Range(92, 8), PaintedLines(view));
        Assert.Equal(view.MaxScrollForTest, view.ScrollOffsetForTest);
    }

    [Fact]
    public void WithPadding_AClickHitsTheRowUnderThePointer()
    {
        var view = Make(100);
        view.Padding = new Padding(0, RowH, 0, RowH);
        view.ArrangeOverride(new Rectangle(0, 0, W, VisibleRows * RowH));
        Render(view);
        LogViewLine? activated = null;
        view.LineActivated += (_, e) => activated = e.Line;

        view.OnMouseMove(10, RowH + RowH / 2);
        view.OnClick();

        Assert.Equal("line 92", activated?.Text);
    }

    [Fact]
    public void LosingCaptureMidDrag_EndsTheScrollbarDrag()
    {
        static LogView Dragging()
        {
            var view = Make(100);
            view.SnapScrollForTest(0);
            Render(view);
            view.OnMouseDown(MouseButton.Left, W - 2, 20);
            return view;
        }

        var control = Dragging();
        control.OnMouseMove(W - 2, 60);
        Assert.True(control.ScrollOffsetForTest > 0, "the drag fixture must really be dragging");

        var lost = Dragging();
        lost.OnMouseCaptureLost();
        lost.OnMouseMove(W - 2, 60);
        Assert.Equal(0, lost.ScrollOffsetForTest);
    }

    [Fact]
    public void GrowingTheViewDownToTheBottom_ResumesFollowingTheTail()
    {
        var view = Make(100);
        Render(view);
        view.SnapScrollForTest(80 * RowH);
        view.Height = 20 * RowH;
        view.ArrangeOverride(new Rectangle(0, 0, W, 20 * RowH));
        VisualTreeRenderer.Render(view, new RecordingDrawingContext(), W, 20 * RowH);

        view.Append(Line(100));

        Assert.Equal(view.MaxScrollForTest, view.ScrollOffsetForTest);
    }
}
