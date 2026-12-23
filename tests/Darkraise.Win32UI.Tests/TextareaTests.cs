namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class TextareaTests
{
    public TextareaTests() => ThemeManager.Initialize();

    private const float Lh = 20f; // deterministic line height for sizing math (bypasses DirectWrite)

    private static Textarea Make() => new() { LineHeightOverrideForTest = Lh };

    [Fact]
    public void Default_is_three_rows()
    {
        int chrome = GetChrome();
        var three = Make().MeasureOverride(new Size(400, 1000));
        Assert.Equal(chrome + 3 * (int)Lh, three.Height);
    }

    private static int GetChrome()
    {
        // 1-row height minus one line height isolates the fixed chrome (border + padding).
        var one = new Textarea { LineHeightOverrideForTest = Lh, Rows = 1 }.MeasureOverride(new Size(400, 1000));
        return one.Height - (int)Lh;
    }

    [Fact]
    public void Explicit_height_wins_over_rows()
    {
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Height = 222,
            Rows = 10,
        };
        Assert.Equal(222, ta.MeasureOverride(new Size(400, 1000)).Height);
    }

    [Fact]
    public void AutoGrow_clamps_between_min_and_max_rows()
    {
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            AutoGrow = true,
            MinRows = 2,
            MaxRows = 4,
        };
        ta.SetTextForTest("a\nb\nc\nd\ne\nf\ng"); // 7 logical lines
        var tall = ta.MeasureOverride(new Size(400, 10000)).Height;
        var four = new Textarea { LineHeightOverrideForTest = Lh, Rows = 4 }
            .MeasureOverride(new Size(400, 10000))
            .Height;
        Assert.Equal(four, tall); // clamped to MaxRows = 4
    }

    [Fact]
    public void AutoGrow_respects_min_rows_for_short_content()
    {
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            AutoGrow = true,
            MinRows = 3,
            MaxRows = 8,
        };
        ta.SetTextForTest("only one line");
        var grown = ta.MeasureOverride(new Size(400, 10000)).Height;
        var three = new Textarea { LineHeightOverrideForTest = Lh, Rows = 3 }
            .MeasureOverride(new Size(400, 10000))
            .Height;
        Assert.Equal(three, grown);
    }

    [Fact]
    public void Row_properties_clamp_to_sane_values()
    {
        var ta = new Textarea
        {
            Rows = 0,
            MinRows = 0,
            MaxRows = -3,
        };
        Assert.True(ta.Rows >= 1);
        Assert.True(ta.MinRows >= 1);
        Assert.True(ta.MaxRows >= ta.MinRows);
    }

    [Fact]
    public void Resize_is_ignored_when_autogrow()
    {
        var ta = new Textarea { AutoGrow = true, Resize = TextareaResize.Vertical };
        Assert.False(ta.EffectiveResizeEnabledForTest);

        var resizable = new Textarea { Resize = TextareaResize.Vertical };
        Assert.True(resizable.EffectiveResizeEnabledForTest);
    }

    [Fact]
    public void Counter_strip_adds_height()
    {
        var plain = new Textarea { LineHeightOverrideForTest = Lh, Rows = 3 }.MeasureOverride(new Size(400, 1000));
        var withCounter = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Rows = 3,
            ShowCounter = true,
        }.MeasureOverride(new Size(400, 1000));
        Assert.True(withCounter.Height > plain.Height);
    }

    [Theory]
    [InlineData(5, 0, "5")]
    [InlineData(5, 200, "5 / 200")]
    [InlineData(200, 200, "200 / 200")]
    public void Counter_formats(int len, int max, string expected) => Assert.Equal(expected, Textarea.FormatCounter(len, max));

    [Fact]
    public void Is_scrollable_for_wheel_routing() => Assert.IsAssignableFrom<Darkraise.Win32UI.Controls.IScrollable>(Make());

    private sealed class RelayoutSpyHost : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout() => LayoutCount++;
    }

    [Fact]
    public void Resize_drag_without_movement_does_not_relayout()
    {
        // Smoothness regression: while dragging the resize grip, a mouse-move that resolves to the
        // SAME clamped height (sub-pixel, horizontal jitter, or sitting at the min clamp) must do no
        // work. Before the equality guard every such move forced a full host relayout, which made the
        // drag stutter. With no cursor displacement between OnMouseDown and OnMouseMove the height is
        // unchanged, so the host must not be relaid out.
        var spy = new RelayoutSpyHost { IsVisualNode = false };
        var ta = new Textarea
        {
            LineHeightOverrideForTest = 20f,
            Width = 200,
            Height = 120,
            Resize = TextareaResize.Vertical,
        };
        spy.Add(ta);
        ta.IsVisualNode = true;
        // Pin the screen cursor via the seam — the resize delta reads GetCursorPos live, so a
        // physical mouse move mid-test would otherwise fake a drag displacement.
        ta.CursorScreenYForTests = 500;

        // Begin the resize on the bottom-right grip.
        ta.OnMouseDown(MouseButton.Left, ta.Width - 4, ta.Height - 4);
        int before = spy.LayoutCount;

        ta.OnMouseMove(ta.Width - 4, ta.Height - 4); // no cursor displacement → height unchanged

        Assert.Equal(before, spy.LayoutCount);
    }

    [Fact]
    public void Well_FillsSurfaceSunken_ViaInheritedTextBoxChrome()
    {
        // Textarea doesn't override ComputeBoxStyle — it inherits TextBox's well chrome as-is.
        var ta = new Textarea();
        Assert.Equal(ThemeManager.Current.SurfaceSunken, ta.CurrentBoxStyle.Background);
    }

    // ── TI-5: PaintLineSelection paints TextSelectionFill only — the caller draws the line's text once ──

    // Text selection is TextSelectionFill's job, as in TextBox; SelectionFill is the row token, which an app can
    // tint neutral (ThemeManager.SetSelectionTint) without greying out selected text.
    [Fact]
    public void PaintLineSelection_PaintsTextSelectionFill_NotTheRowToken()
    {
        var ctx = new RecordingDrawingContext();

        Textarea.PaintLineSelection(
            ctx,
            "Hello World",
            lineStart: 0,
            lineLen: 11,
            lo: 2,
            hi: 5,
            tx: 10f,
            ly: 10f,
            lineH: 20f,
            fontSize: 13f
        );

        var tokens = ThemeManager.Current;
        var fill = Assert.Single(ctx.Rects);
        Assert.Equal("FillRectangle", fill.Op);
        Assert.Equal(tokens.TextSelectionFill, fill.Color);
        Assert.NotEqual(tokens.SelectionFill, fill.Color);
        Assert.NotEqual(tokens.Primary.Base, fill.Color);
    }

    [Fact]
    public void PaintLineSelection_DrawsNoText_NoSubstringRedraw()
    {
        // The line's text is drawn exactly once, by the caller (OnPaintContent's loop), before or
        // after this fill — never a second, recolored draw of the selected substring here.
        var ctx = new RecordingDrawingContext();

        Textarea.PaintLineSelection(
            ctx,
            "Hello World",
            lineStart: 0,
            lineLen: 11,
            lo: 2,
            hi: 5,
            tx: 10f,
            ly: 10f,
            lineH: 20f,
            fontSize: 13f
        );

        Assert.Empty(ctx.Texts);
    }

    // ── Padding: the content box drives hit-testing and measure (spec 5.2) ──

    [Fact]
    public void Padding_grows_the_measure()
    {
        var plain = Make().MeasureOverride(new Size(400, 1000));
        var padded = new Textarea { LineHeightOverrideForTest = Lh, Padding = new Padding(10, 6, 14, 8) }.MeasureOverride(
            new Size(400, 1000)
        );

        Assert.Equal((24, 14), (padded.Width - plain.Width, padded.Height - plain.Height));
    }

    [Fact]
    public void Resize_grip_press_lands_on_the_painted_grip_with_padding()
    {
        var spy = new RelayoutSpyHost { IsVisualNode = false };
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Width = 200,
            Height = 120,
            Resize = TextareaResize.Vertical,
            Padding = new Padding(0, 0, 24, 24),
        };
        spy.Add(ta);
        ta.IsVisualNode = true;
        ta.CursorScreenYForTests = 500;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(ta, ctx, ta.Width, ta.Height);
        var grip = ctx.Rects.Where(r => r.Op == "DrawLine" && r.Thickness == 1.5f).ToList();
        Assert.Equal(3, grip.Count);
        int right = (int)grip.Max(r => r.X + r.W);
        int bottom = (int)grip.Max(r => r.Y + r.H);

        ta.OnMouseDown(MouseButton.Left, right - 2, bottom - 2);
        ta.CursorScreenYForTests = 540;
        ta.OnMouseMove(right - 2, bottom + 38);
        ta.OnMouseUp(MouseButton.Left, right - 2, bottom + 38);

        Assert.Equal(160, ta.Height);
    }

    [Fact]
    public void HwndModePaint_PutsTheResizeGripInsideThePadding_WherePressesFindIt()
    {
        var spy = new RelayoutSpyHost { IsVisualNode = false };
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Width = 200,
            Height = 120,
            Resize = TextareaResize.Vertical,
            Padding = new Padding(0, 0, 24, 24),
        };
        spy.Add(ta); // stays an HWND-mode control: IsVisualNode is left false
        ta.CursorScreenYForTests = 500;

        var ctx = new RecordingDrawingContext();
        ta.OnPaint(new PaintEventArgs(ctx, new Rectangle(0, 0, ta.Width, ta.Height)));
        var grip = ctx.Rects.Where(r => r.Op == "DrawLine" && r.Thickness == 1.5f).ToList();
        Assert.Equal(3, grip.Count);
        int right = (int)grip.Max(r => r.X + r.W);
        int bottom = (int)grip.Max(r => r.Y + r.H);
        Assert.True(right <= 200 - 1 - 24 && bottom <= 120 - 1 - 24, $"the grip ends at ({right}, {bottom})");

        ta.OnMouseDown(MouseButton.Left, right - 2, bottom - 2);
        ta.CursorScreenYForTests = 540;
        ta.OnMouseMove(right - 2, bottom + 38);
        ta.OnMouseUp(MouseButton.Left, right - 2, bottom + 38);

        Assert.Equal(160, ta.Height);
    }

    // The release then goes to what took the mouse, and the pointer moves on without a button down.
    [Fact]
    public void A_resize_drag_ends_with_the_mouse_capture()
    {
        var spy = new RelayoutSpyHost { IsVisualNode = false };
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Width = 200,
            Height = 120,
            Resize = TextareaResize.Vertical,
        };
        spy.Add(ta);
        ta.IsVisualNode = true;
        ta.CursorScreenYForTests = 500;
        ta.OnMouseDown(MouseButton.Left, 196, 116);
        ta.CursorScreenYForTests = 510;
        ta.OnMouseMove(196, 126);
        Assert.Equal(130, ta.Height);

        ta.OnMouseCaptureLost();
        ta.CursorScreenYForTests = 540;
        ta.OnMouseMove(196, 156);

        Assert.Equal(130, ta.Height);
    }

    private static Textarea FourLines(Padding padding)
    {
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Width = 200,
            Height = 120,
            Padding = padding,
        };
        ta.SetTextForTest("a\nb\nc\nd"); // four lines, 80 px at Lh 20
        return ta;
    }

    [Fact]
    public void Padding_shrinks_the_text_region_so_the_text_overflows_sooner()
    {
        // 120 tall: the bare text region is about 100 px (80 fits); 40 px of vertical Padding leaves about 60.
        Assert.False(FourLines(Padding.Zero).ContentOverflowsForTest);
        Assert.True(FourLines(new Padding(0, 20, 0, 20)).ContentOverflowsForTest);
    }

    [Fact]
    public void The_scrollbar_track_sits_inside_the_right_padding()
    {
        var ta = FourLines(new Padding(0, 20, 24, 20));

        var track = ta.ScrollbarTrackForTest;

        Assert.Equal(ta.LocalContentBox().Right, track.Right);
        Assert.Equal(ScrollbarPainter.StripWidth, track.Width);
    }

    [Theory]
    [InlineData(5, 5, 9, 5)]
    [InlineData(9, 5, 9, 9)]
    [InlineData(7, 5, 9, 9)]
    [InlineData(4464, 100, 70000, 70000)]
    [InlineData(4464, 4464, 70000, 70000)]
    [InlineData(4464, 70000, 80000, 70000)]
    public void The_moving_selection_end_is_matched_by_its_low_sixteen_bits(int charLow16, int selStart, int selEnd, int expected)
    {
        Assert.Equal(expected, Textarea.PickMovingEnd(charLow16, selStart, selEnd));
    }

    // The caret goes first: a selection the keys have made since does not start where the field's last one did.
    [Theory]
    [InlineData(-1, 9, 5)]
    [InlineData(-1, 5, 9)]
    [InlineData(-1, 7, 9)]
    [InlineData(9, 9, 9)]
    public void Without_a_caret_the_moving_selection_end_is_opposite_the_anchor(int charLow16, int anchor, int expected)
    {
        Assert.Equal(expected, Textarea.PickMovingEnd(charLow16, 5, 9, anchor));
    }
}
