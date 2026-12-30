using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.DiffLayoutTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class DiffViewLongLineTests
{
    private const int ViewWidth = 1200;
    private const int RowHeight = 20;

    private static readonly DiffViewColors Colors = new(
        new Color(0, 80, 0),
        new Color(80, 0, 0),
        new Color(0, 160, 0),
        new Color(160, 0, 0),
        new Color(0, 0, 80)
    );

    public DiffViewLongLineTests() => ThemeManager.Initialize();

    private static float CharWidth => ThemeManager.Current.FontSizeSmall * 0.6f;

    private static DiffView View(FileDiff diff, DiffViewMode mode = DiffViewMode.Unified)
    {
        // Two lines of 500,000 characters are over the limit a view lays out at once, so its swap may come from the pool.
        Action? swap = null;
        var view = new DiffView
        {
            MarshalForTest = action => swap = action,
            Mode = mode,
            Palette = () => Colors,
            Diff = diff,
        };
        Assert.True(view.LayoutBuildForTest.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        swap?.Invoke();
        view.ArrangeOverride(new Rectangle(0, 0, ViewWidth, 200));
        return view;
    }

    private static FileDiff Lines(params DiffLine[] lines) => Diff(new DiffHunk(1, 1, 1, 1, "@@ -1 +1 @@", lines));

    private static RecordingDrawingContext Paint(DiffView view)
    {
        var context = new RecordingDrawingContext();
        view.PaintForTest(context);
        return context;
    }

    private static void ScrollTo(DiffView view, int offset)
    {
        var notches = (offset - view.HorizontalOffset) / 48;
        if (notches != 0)
            Assert.True(view.MouseWheelForTest(notches * 120, horizontal: true));
    }

    // The gutter, the marker column and the text inset before a row's text.
    private static float TextLeft(int gutters) =>
        gutters * (3 * CharWidth + DiffLayout.NumberPadding * 2f) + DiffLayout.MarkerWidth + DiffLayout.TextPadding;

    private static IReadOnlyList<RecordingDrawingContext.RecordedText> RowTexts(RecordingDrawingContext context, int row) =>
        [.. context.Texts.Where(text => text.Y == row * RowHeight && text.Text.Length > 5)];

    private static int MaxWindow(float textWidth) => 2 * ((int)(textWidth / CharWidth) + 128);

    [Theory]
    [InlineData(DiffViewMode.Unified)]
    [InlineData(DiffViewMode.SideBySide)]
    public void A_long_line_draws_a_window(DiffViewMode mode)
    {
        var old = string.Concat(Enumerable.Range(0, 62_500).Select(i => i.ToString("D8", CultureInfo.InvariantCulture)));
        Assert.Equal(500_000, old.Length);
        var exact = new string('y', 1000);
        var view = View(Lines(Deleted(1, old), Added(1, "x" + old[1..^1] + "x"), Context(2, 2, exact)), mode);
        Paint(view);
        ScrollTo(view, (int)(250_000 * CharWidth));
        Assert.True(view.HorizontalOffset > 200_000 * CharWidth);

        var context = Paint(view);

        var unified = mode == DiffViewMode.Unified;
        var textLeft = TextLeft(unified ? 2 : 1);
        var clipRight = unified ? ViewWidth : ViewWidth / 2f;
        var limit = MaxWindow(clipRight - textLeft);
        var rows = unified ? new[] { RowTexts(context, 1), RowTexts(context, 2) } : [RowTexts(context, 1)];
        var drawn = rows.SelectMany(row => row).ToArray();
        Assert.Equal(2, drawn.Length);
        foreach (var text in drawn)
        {
            var left = !unified && text.X > ViewWidth / 2f - 64 * CharWidth ? ViewWidth / 2f : 0f;
            Assert.InRange(text.Text.Length, 1, limit);
            Assert.True(text.X <= left + textLeft, $"starts at {text.X}");
            Assert.True(text.X + text.Text.Length * CharWidth >= left + clipRight, $"ends before {left + clipRight}");
            // The digits name the cell they were cut from, so the window sits where the whole line would.
            var first = (int)Math.Round((text.X - left - textLeft + view.HorizontalOffset) / (double)CharWidth);
            Assert.Equal(old.Substring(first, text.Text.Length), text.Text);
        }
        Assert.All(context.MeasuredTexts, text => Assert.InRange(text.Length, 0, limit));
        Assert.Equal(
            unified
                ? [textLeft - view.HorizontalOffset]
                : [textLeft - view.HorizontalOffset, 600 + textLeft - view.HorizontalOffset],
            context.Texts.Where(text => text.Text == exact).Select(text => text.X)
        );
    }

    private static bool IsCombining(Rune rune) =>
        Rune.GetUnicodeCategory(rune)
            is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark;

    [Fact]
    public void Windows_never_split_a_rune()
    {
        const string unit = "界😀e\u0301";
        var line = string.Concat(Enumerable.Repeat(unit, 50_000));
        Assert.Equal(500_000, Encoding.UTF8.GetByteCount(line));
        var view = View(Lines(Deleted(1, "a" + line + "a"), Added(1, "a" + line[..^unit.Length] + "bbba")));
        Paint(view);
        var textLeft = TextLeft(2);
        var limit = MaxWindow(ViewWidth - textLeft);
        var range = (int)(300_002 * CharWidth - (ViewWidth - textLeft));
        var highlighted = false;

        for (var position = 0; position <= 200; position++)
        {
            ScrollTo(view, (int)(range * (long)position / 200) + position);
            var context = Paint(view);
            foreach (var row in new[] { 1, 2 })
            {
                var text = Assert.Single(RowTexts(context, row));
                Assert.InRange(text.Text.Length, 1, limit);
                Assert.False(char.IsLowSurrogate(text.Text[0]));
                Assert.False(char.IsHighSurrogate(text.Text[^1]));
                Assert.False(IsCombining(text.Text.EnumerateRunes().First()));
                // The unit holds one mark, so a window ending on a bare "e" ended just before it.
                Assert.False(text.Text[^1] == 'e');
                var word = row == 1 ? Colors.DeletedWord : Colors.AddedWord;
                foreach (var fill in context.Rects.Where(rect => rect.Color == word))
                {
                    highlighted = true;
                    Assert.True(fill.X >= text.X - 0.01f);
                    Assert.True(fill.X + fill.W <= text.X + text.Text.Length * CharWidth + 0.01f);
                }
            }
            Assert.All(context.MeasuredTexts, text => Assert.InRange(text.Length, 0, limit));
        }
        Assert.True(highlighted);
    }

    [Fact]
    public void The_scroll_range_reaches_the_last_cell()
    {
        var view = View(Lines(Context(1, 1, new string('x', 499_999) + "z")));
        var measured = Paint(view).MeasuredTexts;

        view.MouseWheelForTest(int.MaxValue / 2, horizontal: true);

        Assert.All(measured, text => Assert.InRange(text.Length, 0, MaxWindow(ViewWidth)));
        var expected = 500_000 * (double)CharWidth - (ViewWidth - TextLeft(2));
        Assert.InRange(view.HorizontalOffset, expected - 1, expected + 1);
        var last = Assert.Single(RowTexts(Paint(view), 1));
        Assert.EndsWith("xz", last.Text);
        Assert.InRange(last.X + last.Text.Length * CharWidth, ViewWidth - 1.5f, ViewWidth + 0.5f);
    }

    // Combining marks take no width but count as a cell, so the cells alone would stop the window short.
    [Fact]
    public void A_window_of_decomposed_text_reaches_the_right_edge()
    {
        var view = View(Lines(Context(1, 1, string.Concat(Enumerable.Repeat("e\u0301", 100_000)))));
        static float Width(string text) => 7f * text.EnumerateRunes().Count(rune => !IsCombining(rune));
        Paint(view);
        ScrollTo(view, 500_000);
        var (context, recorder) = CommitGraphRecorder.Create();
        recorder.TextWidth = Width;

        view.PaintForTest(context);

        var call = recorder.Calls.Last(call => call.Method == nameof(IDrawingContext.DrawText));
        Assert.True((float)call.Arguments[5]! + Width((string)call.Arguments[0]!) >= ViewWidth);
    }

    [Fact]
    public void A_run_of_combining_marks_stays_bounded()
    {
        var view = View(Lines(Context(1, 1, "e" + new string('\u0301', 100_000))));
        Paint(view);
        ScrollTo(view, 300_000);

        var context = Paint(view);

        Assert.All(context.MeasuredTexts, text => Assert.InRange(text.Length, 0, MaxWindow(ViewWidth)));
        Assert.All(context.Texts, text => Assert.InRange(text.Text.Length, 0, MaxWindow(ViewWidth)));
    }

    [Fact]
    public void A_wide_character_over_a_stop_keeps_every_cell_in_place()
    {
        // One narrow character first, so every wide one straddles an even cell, the stops included.
        var text = "a" + new string('界', 1000);
        var cell = DiffLayout.Build(Lines(Context(1, 1, text)), DiffViewMode.Unified).Rows[1].Left!;

        Assert.Equal(2001, cell.Cells);
        Assert.NotNull(cell.CellStops);
        foreach (var first in new[] { 0, 255, 256, 257, 511, 512, 1024, 1900, 2000 })
        {
            var window = DiffLayout.TextWindow(
                cell,
                (first + DiffLayout.WindowMarginCells) * 10,
                10f,
                100f,
                value => value.Length
            );
            var start = first == 0 ? 0 : (first + 1) / 2;
            Assert.Equal(start, window.Start);
            Assert.Equal(((start == 0 ? 0 : start * 2 - 1) - first - DiffLayout.WindowMarginCells) * 10.0, window.X);
        }
        Assert.Null(DiffLayout.Build(Lines(Context(1, 1, new string('x', 1000))), DiffViewMode.Unified).Rows[1].Left!.CellStops);
    }
}
