using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Input;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class CommitGraphReplaceRowsTests
{
    private const int VkNext = 0x22;

    public CommitGraphReplaceRowsTests() => ThemeManager.Initialize();

    private static CommitGraphRow Row(string sha) =>
        new(
            sha,
            sha,
            $"subject {sha}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: false
        );

    private static CommitGraphRow[] Rows(int from, int count) =>
        Enumerable.Range(from, count).Select(i => Row($"sha-{i:000}")).ToArray();

    private static CommitGraphRow[] With(string[] before, CommitGraphRow[] rows) => [.. before.Select(Row), .. rows];

    // 800x220 at 22 px rows: ten rows are visible.
    private static CommitGraph Arranged(CommitGraphRow[] rows)
    {
        var graph = new CommitGraph { Rows = rows, RowHeight = 22 };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        return graph;
    }

    private static string? ShaAt(CommitGraph graph, int y) => graph.Rows[(int)((graph.ScrollOffset + y) / graph.RowHeight)].Sha;

    [Fact]
    public void At_the_top_the_offset_stays_zero_and_a_new_first_row_shows()
    {
        var graph = Arranged(Rows(0, 100));

        graph.ReplaceRows(With(["sha-new"], Rows(0, 100)), -1);

        Assert.Equal(0, graph.ScrollOffset);
        Assert.Equal("sha-new", ShaAt(graph, 5));
    }

    [Fact]
    public void A_scrolled_list_keeps_its_top_row_at_the_same_pixel()
    {
        var scrolled = Scrolled(230);
        scrolled.ReplaceRows(With(["sha-a", "sha-b", "sha-c"], Rows(0, 100)), -1);

        Assert.Equal(296, scrolled.ScrollOffset);
        Assert.Equal("sha-010", scrolled.TopRowSha);
    }

    [Fact]
    public void A_top_row_that_is_gone_clamps_the_offset()
    {
        var short_ = Scrolled(230);
        short_.ReplaceRows(Rows(50, 5), -1);
        var tall = Scrolled(230);
        tall.ReplaceRows(Rows(20, 80), -1);

        Assert.Equal(0, short_.ScrollOffset);
        Assert.Equal(230, tall.ScrollOffset);
    }

    [Fact]
    public void The_selection_is_set_without_scrolling_or_an_event()
    {
        var graph = Arranged(Rows(0, 100));
        graph.SelectedIndex = 0;
        var changes = 0;
        graph.SelectionChanged += (_, _) => changes++;

        graph.ReplaceRows(Rows(0, 100), selectedIndex: 80);

        Assert.Equal(80, graph.SelectedIndex);
        Assert.Equal(0, graph.ScrollOffset);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Row_bound_state_is_reset()
    {
        var graph = Arranged(Rows(0, 100));
        graph.HwndFreeTooltipForTest = true;
        graph.Badge = row => row.Sha == "sha-003" ? new CommitGraphBadge("Verified", new Color(46, 160, 67), "tip") : null;
        graph.PaintForTest(new RecordingDrawingContext());
        for (var x = 0; x < 780 && graph.BadgeTooltipForTest?.IsOpen != true; x += 2)
            graph.MouseMoveForTest(x, 77);
        Assert.True(graph.BadgeTooltipForTest?.IsOpen);
        graph.SetDragThresholdForTest(4, 4);
        var drags = 0;
        graph.DragStarted += (_, _) => drags++;
        graph.MouseDownForTest(MouseButton.Left, 300, 55);

        graph.ReplaceRows(With(["sha-x", "sha-y"], Rows(0, 100)), graph.SelectedIndex);

        Assert.False(graph.BadgeTooltipForTest?.IsOpen ?? false);
        var (context, recorder) = CommitGraphRecorder.Create();
        graph.PaintForTest(context);
        Assert.Contains(recorder.Rectangles, r => r.Y == 66f && r.H == 22f && r.Color == ThemeManager.Current.SubtleHoverFill);
        graph.MouseMoveForTest(320, 55);
        Assert.Equal(0, drags);

        var unarranged = new CommitGraph { Rows = Rows(0, 100), RowHeight = 22 };
        unarranged.ScrollToIndex(90);
        unarranged.ReplaceRows(With(["sha-x", "sha-y"], Rows(0, 100)), -1);
        unarranged.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        Assert.Equal(0, unarranged.ScrollOffset);
    }

    [Fact]
    public void Select_without_reveal_does_not_scroll_and_raises_the_event()
    {
        var graph = Arranged(Rows(0, 100));
        var changes = 0;
        graph.SelectionChanged += (_, _) => changes++;

        graph.Select(80, reveal: false);
        var revealed = Arranged(Rows(0, 100));
        revealed.Select(80, reveal: true);

        Assert.Equal(80, graph.SelectedIndex);
        Assert.Equal(0, graph.ScrollOffset);
        Assert.Equal(1, changes);
        Assert.Equal(80, revealed.SelectedIndex);
        var setter = Arranged(Rows(0, 100));
        setter.SelectedIndex = 80;
        Assert.Equal(setter.ScrollOffset, revealed.ScrollOffset);
        Assert.NotEqual(0, revealed.ScrollOffset);
    }

    [Fact]
    public void The_top_row_sha_is_null_at_the_top_and_without_rows()
    {
        var top = Arranged(Rows(0, 100));
        var scrolled = Scrolled(230);

        Assert.Null(top.TopRowSha);
        Assert.Equal("sha-010", scrolled.TopRowSha);
        scrolled.Rows = [];
        Assert.Null(scrolled.TopRowSha);
    }

    [Fact]
    public void A_pending_top_sha_is_applied_when_its_batch_arrives()
    {
        var graph = Arranged([]);
        graph.PendingTopSha = "sha-060";

        graph.AppendRows(Rows(0, 50));
        var afterFirst = (graph.ScrollOffset, graph.PendingTopSha);
        graph.AppendRows(Rows(50, 50));

        Assert.Equal((0, "sha-060"), afterFirst);
        Assert.Equal(1320, graph.ScrollOffset);
        Assert.Null(graph.PendingTopSha);
    }

    [Theory]
    [InlineData("wheel")]
    [InlineData("page-down")]
    [InlineData("click")]
    [InlineData("rows")]
    public void A_user_scroll_or_selection_drops_the_pending_top_sha(string action)
    {
        var graph = Arranged([]);
        graph.PendingTopSha = "sha-060";
        graph.AppendRows(Rows(0, 50));

        switch (action)
        {
            case "wheel":
                graph.MouseWheelForTest(-120);
                break;
            case "page-down":
                graph.KeyDownForTest(VkNext);
                break;
            case "click":
                graph.MouseDownForTest(MouseButton.Left, 300, 30);
                break;
            case "rows":
                graph.Rows = [];
                break;
        }
        var offset = graph.ScrollOffset;
        graph.AppendRows(Rows(50, 50));

        Assert.Null(graph.PendingTopSha);
        Assert.Equal(offset, graph.ScrollOffset);
    }

    // 100 rows scrolled to the given offset by wheel notches of 66 px and fine steps of 22.
    private static CommitGraph Scrolled(int offset)
    {
        var graph = Arranged(Rows(0, 100));
        while (graph.ScrollOffset + 66 <= offset)
            graph.MouseWheelForTest(-120);
        while (graph.ScrollOffset + 22 <= offset)
            graph.MouseWheelForTest(-40);
        while (graph.ScrollOffset < offset)
            graph.MouseWheelForTest(-4);
        Assert.Equal(offset, graph.ScrollOffset);
        return graph;
    }
}
