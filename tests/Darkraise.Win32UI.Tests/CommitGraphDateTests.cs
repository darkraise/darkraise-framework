using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary><see cref="CommitGraph.DateFormatter"/> and <see cref="CommitGraph.DateTooltipFor"/>.</summary>
/// <remarks>
/// 800 px wide with the default columns and no scrollbar, the date column spans 670 to 790 and its text ends at 790.
/// Rows are 22 px high, and a date answers the pointer in the middle 16 px of its row.
/// </remarks>
[Collection("ThemeManager")]
public sealed class CommitGraphDateTests : IDisposable
{
    private const float DateX = 670f;
    private const float DateRight = 790f;
    private const int OverDate = 780;
    private static readonly Color Green = new(46, 160, 67);

    public CommitGraphDateTests()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();
    }

    public void Dispose()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();
    }

    private static CommitGraphRow Row(int index) =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"plain subject {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, index % 60, 0, TimeSpan.FromHours(7)),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: false
        );

    private static CommitGraph Graph(int count = 3, int width = 800)
    {
        var graph = new CommitGraph { Rows = Enumerable.Range(0, count).Select(Row).ToArray(), HwndFreeTooltipForTest = true };
        graph.ArrangeOverride(new Rectangle(0, 0, width, 220));
        return graph;
    }

    // A graph whose dates read "5 min" and whose tips name their row, painted once.
    private static CommitGraph WithTips(int count = 3, int width = 800)
    {
        var graph = Graph(count, width);
        graph.DateFormatter = _ => "5 min";
        graph.DateTooltipFor = row => $"Exact {row.Subject}";
        Paint(graph);
        return graph;
    }

    private static RecordingDrawingContext Paint(CommitGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        graph.PaintForTest(ctx);
        return ctx;
    }

    private static int RowY(int row) => 11 + 22 * row;

    private static float TextWidth(string text) => text.Length * ThemeManager.Current.FontSizeSmall * 0.6f;

    private static void AssertTip(CommitGraph graph, int row)
    {
        Assert.Same(graph, graph.DateTooltipForTest?.Target);
        Assert.Equal($"Exact plain subject {row}", graph.DateTooltipForTest!.Text);
    }

    private static void AssertNoTip(CommitGraph graph)
    {
        Assert.Null(graph.DateTooltipForTest?.Target);
        Assert.False(graph.DateTooltipForTest?.IsOpen ?? false);
        Assert.False(graph.DateTooltipForTest?.IsHoverPendingForTest ?? false);
    }

    private static void Dwell(CommitGraph graph)
    {
        graph.DateTooltipForTest!.AdvanceHoverClockForTest(1000);
        Assert.True(graph.DateTooltipForTest.IsOpen);
        Assert.Equal(IntPtr.Zero, graph.DateTooltipForTest.Handle);
    }

    // ── DateFormatter ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_formatter_gets_the_rows_own_time_and_its_text_is_painted()
    {
        var graph = Graph(1);
        var asked = new List<DateTimeOffset>();
        graph.DateFormatter = when =>
        {
            asked.Add(when);
            return "5 minutes ago";
        };

        var ctx = Paint(graph);

        Assert.Equal(Row(0).When, Assert.Single(asked));
        Assert.Equal(TimeSpan.FromHours(7), asked[0].Offset);
        var date = Assert.Single(ctx.Texts, text => text.Text == "5 minutes ago");
        Assert.Equal((DateX, DateRight - DateX), (date.X, date.W));
        Assert.Equal(2, date.HAlign);
        Assert.DoesNotContain(ctx.Texts, text => text.Text.Contains("2026", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_formatter_or_when_it_throws_todays_text_is_painted()
    {
        var graph = Graph(1);
        var text = CommitGraphGeometry.FormatDate(Row(0).When, TimeZoneInfo.Local);

        Assert.Contains(Paint(graph).Texts, t => t.Text == text);
        graph.DateFormatter = _ => "5 min";
        Assert.DoesNotContain(Paint(graph).Texts, t => t.Text == text);
        graph.DateFormatter = _ => throw new InvalidOperationException("no culture");
        Assert.Contains(Paint(graph).Texts, t => t.Text == text);
        graph.DateFormatter = null;
        Assert.Contains(Paint(graph).Texts, t => t.Text == text);
    }

    [Theory]
    [InlineData("now", "28 Dec 2026 23:58")]
    [InlineData("Monday, 28 December 2026 23:58", "Monday, 28 December 2026 23:58")]
    public void Measured_columns_fit_the_wider_of_the_formatters_text_and_the_default(string formatted, string widest)
    {
        var graph = Graph(1);
        graph.MeasureColumns = true;
        graph.DateFormatter = _ => formatted;

        var date = Assert.Single(Paint(graph).Texts, text => text.Text == formatted);

        Assert.Equal(MathF.Max(120f, TextWidth(widest)), date.W, 0.01);
        Assert.Equal(DateRight, date.X + date.W, 0.01);
    }

    [Fact]
    public void The_set_column_width_holds_without_measured_columns()
    {
        var graph = Graph(1);
        graph.DateFormatter = _ => "Monday, 28 December 2026 23:58";

        Assert.Equal(120f, Assert.Single(Paint(graph).Texts, text => text.Text.StartsWith("Monday", StringComparison.Ordinal)).W);
    }

    [Fact]
    public void Setting_either_date_hook_and_InvalidateDecorations_repaint_the_whole_graph()
    {
        var window = WindowTreeFixture.Create();
        var graph = Graph();
        window.Add(graph);
        (graph.X, graph.Y, graph.Width, graph.Height) = (0, 0, 800, 220);
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        var now = "1 minute ago";

        AssertRepaints(() => graph.DateFormatter = _ => now);
        AssertRepaints(() => graph.DateTooltipFor = _ => "exact");
        Assert.Equal(3, Paint(graph).Texts.Count(text => text.Text == "1 minute ago"));

        now = "2 minutes ago";
        AssertRepaints(graph.InvalidateDecorations);
        Assert.Equal(3, Paint(graph).Texts.Count(text => text.Text == "2 minutes ago"));

        void AssertRepaints(Action change)
        {
            window.TakePendingInvalidation();
            change();
            Assert.True(window.PendingDirtyForTest is { } dirty && dirty.Right >= 800 && dirty.Bottom >= 220);
        }
    }

    // ── DateTooltipFor ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Without_the_hook_the_date_has_no_tip()
    {
        var graph = Graph();
        Paint(graph);

        graph.MouseMoveForTest(OverDate, RowY(1));

        Assert.Null(graph.DateTooltipForTest);
    }

    [Fact]
    public void The_tip_opens_over_the_date_after_the_dwell_and_not_at_once()
    {
        var graph = WithTips();

        graph.MouseMoveForTest(OverDate, RowY(1));

        AssertTip(graph, 1);
        var tip = graph.DateTooltipForTest!;
        Assert.False(tip.IsOpen);
        tip.AdvanceHoverClockForTest((float)tip.OpenDelay.TotalMilliseconds - 1f);
        Assert.False(tip.IsOpen);
        graph.MouseMoveForTest(OverDate + 1, RowY(1)); // still the same date: the dwell goes on
        tip.AdvanceHoverClockForTest(1f);
        Assert.True(tip.IsOpen);
        Assert.Equal(new Tooltip().OpenDelay, tip.OpenDelay);
        var width = TextWidth("5 min");
        Assert.Equal(new Rectangle((int)(DateRight - width), 25, (int)MathF.Ceiling(width), 16), tip.AnchorRect);
    }

    [Fact]
    public void Only_the_date_text_answers_and_not_the_rest_of_its_column_or_row()
    {
        var graph = WithTips();
        var left = DateRight - TextWidth("5 min");

        graph.MouseMoveForTest((int)left + 1, RowY(1));
        AssertTip(graph, 1);
        graph.MouseMoveForTest((int)left - 1, RowY(1)); // in the column, left of the text
        AssertNoTip(graph);
        graph.MouseMoveForTest((int)DateRight, RowY(1));
        AssertNoTip(graph);
        graph.MouseMoveForTest(OverDate, 23); // between two rows' texts
        AssertNoTip(graph);
        graph.MouseMoveForTest(100, RowY(1));
        AssertNoTip(graph);
    }

    [Fact]
    public void A_trimmed_date_answers_over_its_column_only()
    {
        var graph = WithTips();
        graph.DateFormatter = _ => new string('x', 60);
        Paint(graph);

        graph.MouseMoveForTest((int)DateX + 1, RowY(0));
        AssertTip(graph, 0);
        graph.MouseMoveForTest((int)DateX - 2, RowY(0));
        AssertNoTip(graph);
    }

    [Fact]
    public void A_row_with_a_null_or_empty_text_or_a_hook_that_throws_has_no_tip()
    {
        var graph = WithTips();
        graph.DateTooltipFor = row =>
            row.Sha == Row(0).Sha ? null
            : row.Sha == Row(1).Sha ? ""
            : throw new InvalidOperationException("no text");
        Paint(graph);

        for (var row = 0; row < 3; row++)
        {
            graph.MouseMoveForTest(OverDate, RowY(row));
            AssertNoTip(graph);
        }
    }

    [Fact]
    public void From_row_to_row_the_tip_closes_and_the_next_one_names_the_next_row()
    {
        var graph = WithTips();
        graph.MouseMoveForTest(OverDate, RowY(0));
        graph.MouseMoveForTest(OverDate, RowY(1)); // still waiting: the dwell starts again
        AssertTip(graph, 1);
        Assert.False(graph.DateTooltipForTest!.IsOpen);
        Dwell(graph);
        var closed = 0;
        graph.DateTooltipForTest.Closed += () => closed++;

        graph.MouseMoveForTest(OverDate, RowY(2));

        Assert.Equal(1, closed);
        AssertTip(graph, 2);
        Assert.Equal(47, graph.DateTooltipForTest.AnchorRect!.Value.Y);
    }

    [Fact]
    public void Between_a_badge_and_the_date_one_tip_shows_at_a_time()
    {
        var graph = WithTips();
        graph.Badge = _ => new CommitGraphBadge("Verified", Green, "Good signature");
        Paint(graph);
        const int overBadge = 440;
        graph.MouseMoveForTest(overBadge, RowY(0));
        Assert.True(graph.BadgeTooltipForTest!.IsOpen);
        AssertNoTip(graph);

        graph.MouseMoveForTest(OverDate, RowY(0));
        Assert.False(graph.BadgeTooltipForTest.IsOpen);
        AssertTip(graph, 0);
        Assert.False(graph.DateTooltipForTest!.IsOpen);
        Dwell(graph);

        graph.MouseMoveForTest(overBadge, RowY(0));
        AssertNoTip(graph);
        Assert.True(graph.BadgeTooltipForTest.IsOpen);
    }

    public static TheoryData<string> Endings => new("leave", "rows", "replace", "scroll", "disable", "null");

    [Theory]
    [MemberData(nameof(Endings))]
    public void An_open_tip_and_a_waiting_one_end_with_what_they_point_at(string ending)
    {
        foreach (var open in new[] { true, false })
        {
            Tooltip.ResetWarmChainForTest();
            var graph = WithTips(50);
            graph.MouseMoveForTest(OverDate - ScrollbarPainter.StripWidth, RowY(1));
            AssertTip(graph, 1);
            if (open)
                Dwell(graph);

            switch (ending)
            {
                case "leave":
                    graph.MouseLeaveForTest();
                    break;
                case "rows":
                    graph.Rows = [Row(5), Row(6)];
                    break;
                case "replace":
                    graph.ReplaceRows([Row(5), Row(6)], -1);
                    break;
                case "scroll":
                    Assert.True(graph.MouseWheelForTest(-120));
                    break;
                case "disable":
                    graph.Enabled = false;
                    break;
                case "null":
                    graph.DateTooltipFor = null;
                    Paint(graph);
                    break;
            }

            AssertNoTip(graph);
            Paint(graph);
            AssertNoTip(graph); // and a repaint under a resting pointer brings none back
        }
    }

    [Fact]
    public void Replaced_rows_hit_no_date_of_the_old_rows_before_the_next_paint()
    {
        var graph = WithTips();

        graph.Rows = [Row(5)];
        graph.MouseMoveForTest(OverDate, RowY(0));

        AssertNoTip(graph);
    }

    [Fact]
    public void A_press_dismisses_the_tip_until_the_pointer_comes_to_another_date()
    {
        var graph = WithTips();
        graph.MouseMoveForTest(OverDate, RowY(1));

        graph.MouseDownForTest(MouseButton.Right, OverDate, RowY(1)); // a context menu opens over the row
        Assert.False(graph.DateTooltipForTest!.IsHoverPendingForTest);
        graph.MouseMoveForTest(OverDate + 1, RowY(1));
        Paint(graph);
        Assert.False(graph.DateTooltipForTest.IsHoverPendingForTest);
        Assert.False(graph.DateTooltipForTest.IsOpen);

        graph.MouseMoveForTest(OverDate, RowY(2));
        AssertTip(graph, 2);
        Assert.True(graph.DateTooltipForTest.IsHoverPendingForTest);
    }

    [Fact]
    public void A_repaint_shows_the_new_text_of_an_open_tip_and_lets_a_waiting_one_wait_on()
    {
        var graph = WithTips();
        var text = "1 minute ago";
        graph.DateTooltipFor = _ => text;
        Paint(graph);
        graph.MouseMoveForTest(OverDate, RowY(0));
        var tip = graph.DateTooltipForTest!;

        text = "2 minutes ago";
        graph.InvalidateDecorations();
        Paint(graph);
        Assert.Equal("2 minutes ago", tip.Text);
        Assert.True(tip.IsHoverPendingForTest);
        Dwell(graph);
        var (opened, closed) = (0, 0);
        tip.Opened += () => opened++;
        tip.Closed += () => closed++;

        Paint(graph);
        Assert.Equal((0, 0), (opened, closed)); // nothing changed: the tip stays

        text = "3 minutes ago";
        Paint(graph);
        Assert.Equal((1, 1), (opened, closed));
        Assert.True(tip.IsOpen);
        Assert.Equal("3 minutes ago", tip.Text);

        text = "";
        Paint(graph);
        AssertNoTip(graph);
    }

    [Fact]
    public void A_repaint_that_moves_the_date_from_under_the_pointer_closes_its_tip()
    {
        var graph = WithTips();
        graph.DateFormatter = _ => "59 minutes ago";
        Paint(graph);
        graph.MouseMoveForTest((int)(DateRight - TextWidth("59 minutes ago")) + 2, RowY(0));
        Dwell(graph);

        graph.DateFormatter = _ => "1 hour ago";
        Paint(graph);

        AssertNoTip(graph);
    }

    [Fact]
    public void A_list_too_narrow_for_the_date_has_no_tip()
    {
        var graph = WithTips(width: 130);

        for (var x = 0; x < 130; x += 5)
            graph.MouseMoveForTest(x, RowY(0));

        AssertNoTip(graph);
    }

    [Fact]
    public void Padding_moves_the_hit_test_with_the_painted_date()
    {
        var graph = WithTips();
        graph.Padding = new Padding(10);
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        var date = Paint(graph).Texts.First(text => text.Text == "5 min");

        graph.MouseMoveForTest((int)(date.X + date.W) - 2, 12);
        AssertNoTip(graph); // 2 px into the first row: above its text
        graph.MouseMoveForTest((int)(date.X + date.W) - 2, 21);
        AssertTip(graph, 0);
    }

    [Fact]
    public void Without_a_window_or_the_seam_no_tip_attaches()
    {
        var graph = WithTips();
        graph.HwndFreeTooltipForTest = false;

        graph.MouseMoveForTest(OverDate, RowY(0));

        Assert.Null(graph.DateTooltipForTest);
    }

    [Fact]
    public void Disposing_releases_the_tip()
    {
        var graph = WithTips();
        graph.MouseMoveForTest(OverDate, RowY(0));
        Dwell(graph);
        var tip = graph.DateTooltipForTest!;

        graph.Dispose();

        Assert.False(tip.IsOpen);
        Assert.Null(tip.Target);
    }
}
