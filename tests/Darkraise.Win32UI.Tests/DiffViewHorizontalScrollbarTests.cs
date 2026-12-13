using Darkraise.Git.Diff;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.DiffLayoutTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class DiffViewHorizontalScrollbarTests
{
    private const int VkEnd = 0x23;
    private const int RowHeight = 20;
    private const int Strip = ScrollbarPainter.StripWidth;

    private static readonly DiffViewColors Colors = new(
        new Color(0, 80, 0),
        new Color(80, 0, 0),
        new Color(0, 160, 0),
        new Color(160, 0, 0),
        new Color(0, 0, 80)
    );

    public DiffViewHorizontalScrollbarTests() => ThemeManager.Initialize();

    private static DiffView Arranged(FileDiff diff, int width, int height)
    {
        var view = new DiffView
        {
            Diff = diff,
            Palette = () => Colors,
            AllowLineSelection = true,
            ShiftDown = () => false,
        };
        view.ArrangeOverride(new Rectangle(0, 0, width, height));
        view.PaintForTest(new RecordingDrawingContext());
        return view;
    }

    private static FileDiff OneLine(string text) => Diff(new DiffHunk(0, 0, 1, 1, "@@ -0,0 +1 @@", [Added(1, text)]));

    private static FileDiff ShortLinesThenLong(int shortLines) =>
        Diff(
            new DiffHunk(
                1,
                shortLines + 1,
                1,
                shortLines + 1,
                "@@ -1 +1 @@",
                [
                    .. Enumerable.Range(1, shortLines).Select(i => Context(i, i, $"line {i}")),
                    Context(shortLines + 1, shortLines + 1, new string('x', 200)),
                ]
            )
        );

    [Fact]
    public void A_line_wider_than_the_view_adds_the_strip_to_the_content_height()
    {
        var wide = Arranged(OneLine(new string('x', 200)), 400, 200);
        var narrow = Arranged(OneLine("short"), 400, 200);

        Assert.Equal(2 * RowHeight + Strip, wide.ContentHeight);
        Assert.Equal(2 * RowHeight, narrow.ContentHeight);
        Assert.Equal(2 * RowHeight + Strip, wide.MeasureOverride(new Size(400, int.MaxValue)).Height);
    }

    [Fact]
    public void A_view_not_yet_given_a_width_measures_the_strip_at_the_offered_width()
    {
        var view = new DiffView { Diff = OneLine(new string('x', 200)) };

        Assert.Equal(2 * RowHeight, view.ContentHeight);
        Assert.Equal(2 * RowHeight + Strip, view.MeasureOverride(new Size(400, int.MaxValue)).Height);
        Assert.Equal(2 * RowHeight, view.MeasureOverride(new Size(5000, int.MaxValue)).Height);
    }

    [Fact]
    public void Dragging_the_horizontal_thumb_reaches_the_line_end()
    {
        var view = Arranged(OneLine(new string('x', 200)), 400, 200);

        // The middle of the track, clear of the arrow buttons at its ends: the thumb centres there and drags.
        view.MouseDownForTest(MouseButton.Left, 200, 200 - Strip / 2);
        Assert.True(view.HorizontalOffset > 0);
        view.MouseMoveForTest(2000, 200 - Strip / 2);
        view.MouseUpForTest(MouseButton.Left, 2000, 200 - Strip / 2);

        var end = view.HorizontalOffset;
        Assert.False(view.MouseWheelForTest(120, horizontal: true));
        Assert.Equal(end, view.HorizontalOffset);
        Assert.Empty(view.SelectedLines);
    }

    [Fact]
    public void A_view_without_a_wide_line_has_no_strip_to_press()
    {
        var view = Arranged(OneLine("short"), 400, 200);

        view.MouseDownForTest(MouseButton.Left, 395, 200 - Strip / 2);
        view.MouseUpForTest(MouseButton.Left, 395, 200 - Strip / 2);

        Assert.Equal(0, view.HorizontalOffset);
    }

    [Fact]
    public void A_press_on_the_strip_over_a_row_scrolls_and_selects_nothing()
    {
        var view = Arranged(OneLine(new string('x', 200)), 400, 50);

        view.MouseDownForTest(MouseButton.Left, 300, 50 - Strip / 2);
        view.MouseUpForTest(MouseButton.Left, 300, 50 - Strip / 2);

        Assert.True(view.HorizontalOffset > 0);
        Assert.Empty(view.SelectedLines);
    }

    [Fact]
    public void The_last_row_scrolls_clear_of_the_strip()
    {
        var view = Arranged(ShortLinesThenLong(99), 400, 220);

        view.KeyDownForTest(VkEnd);

        Assert.Equal(101 * RowHeight + Strip - 220, view.ScrollOffset);
    }
}
