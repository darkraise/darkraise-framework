using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class CommitGraphRevealTests
{
    private const int VkDown = 0x28;
    private const int VkUp = 0x26;

    public CommitGraphRevealTests() => ThemeManager.Initialize();

    private static CommitGraphRow Row(int index) =>
        new(
            $"sha-{index:000}",
            $"{index:x8}",
            $"subject {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: false
        );

    private static CommitGraphRow[] Rows(int count) => [.. Enumerable.Range(0, count).Select(Row)];

    private static void Arrange(CommitGraph graph, int height) => graph.ArrangeOverride(new Rectangle(0, 0, 800, height));

    // 800x220 at 22 px rows: ten rows are visible.
    private static CommitGraph Arranged(int margin = 2, int height = 220)
    {
        var graph = new CommitGraph
        {
            Rows = Rows(100),
            RowHeight = 22,
            RevealMargin = margin,
        };
        Arrange(graph, height);
        return graph;
    }

    [Theory]
    [InlineData(50, (50 + 3) * 22 - 220)]
    [InlineData(99, 100 * 22 - 220)]
    [InlineData(1, 0)]
    public void A_row_selected_by_code_keeps_the_margin_below_it(int index, int offset)
    {
        var graph = Arranged();

        graph.SelectedIndex = index;

        Assert.Equal(offset, graph.ScrollOffset);
    }

    [Fact]
    public void Navigation_keys_keep_the_margin_on_both_sides()
    {
        var graph = Arranged();
        graph.SelectedIndex = 50;

        graph.KeyDownForTest(VkDown);
        var down = graph.ScrollOffset;
        for (var i = 0; i < 6; i++)
            graph.KeyDownForTest(VkUp);

        Assert.Equal((51 + 3) * 22 - 220, down);
        Assert.Equal((45 - 2) * 22, graph.ScrollOffset);
    }

    [Theory]
    [InlineData(66, 21 * 22 - 66 + 22)] // three rows: one fits on each side
    [InlineData(44, 21 * 22 - 44)] // two rows: none does
    public void A_short_viewport_takes_the_margin_it_has_room_for(int height, int offset)
    {
        var graph = Arranged(height: height);

        graph.SelectedIndex = 20;

        Assert.Equal(offset, graph.ScrollOffset);
    }

    [Fact]
    public void A_click_near_the_edge_does_not_scroll()
    {
        var graph = Arranged();

        graph.MouseDownForTest(MouseButton.Left, 100, 215);

        Assert.Equal(9, graph.SelectedIndex);
        Assert.Equal(0, graph.ScrollOffset);
        Arrange(graph, 110);
        Assert.Equal(0, graph.ScrollOffset);
    }

    [Fact]
    public void A_viewport_that_shrinks_reveals_the_row_again_until_the_user_scrolls()
    {
        var graph = Arranged();
        graph.SelectedIndex = 50;

        Arrange(graph, 176);
        var shrunk = graph.ScrollOffset;
        Arrange(graph, 220);
        var grown = graph.ScrollOffset;
        graph.MouseWheelForTest(120);
        var scrolled = graph.ScrollOffset;
        Arrange(graph, 110);

        Assert.Equal((50 + 3) * 22 - 176, shrunk);
        Assert.Equal(shrunk, grown);
        Assert.Equal(scrolled, graph.ScrollOffset);
    }

    [Fact]
    public void A_shrink_after_another_selection_without_a_reveal_leaves_the_scroll()
    {
        var graph = Arranged();
        graph.SelectedIndex = 50;
        var offset = graph.ScrollOffset;

        graph.Select(52, reveal: false);
        Arrange(graph, 110);

        Assert.Equal(offset, graph.ScrollOffset);
    }

    [Fact]
    public void Replaced_rows_keep_the_revealed_row_revealed_and_another_selection_does_not()
    {
        var kept = Arranged();
        kept.SelectedIndex = 50;
        var moved = Arranged();
        moved.SelectedIndex = 50;
        var offset = moved.ScrollOffset;

        kept.ReplaceRows([Row(900), .. Rows(100)], 51);
        Arrange(kept, 110);
        moved.ReplaceRows(Rows(100), 49);
        Arrange(moved, 110);

        Assert.Equal((51 + 3) * 22 - 110, kept.ScrollOffset);
        Assert.Equal(offset, moved.ScrollOffset);
    }

    [Fact]
    public void A_negative_margin_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommitGraph().RevealMargin = -1);

    [Fact]
    public void A_stash_row_has_a_hollow_square_node_and_a_muted_subject()
    {
        var graph = new CommitGraph
        {
            Rows = [Row(0) with { Subject = "fix: half done", IsStash = true }, Row(1)],
            RowHeight = 22,
        };
        Arrange(graph, 220);
        var (context, recorder) = CommitGraphRecorder.Create();

        graph.PaintForTest(context);

        Assert.Equal(1, recorder.Count(nameof(IDrawingContext.DrawRectangle)));
        Assert.Equal(1, recorder.Count(nameof(IDrawingContext.FillEllipse)));
        var muted = ThemeManager.Current.ForegroundMuted;
        Assert.Equal(muted, ColorOf(recorder, "fix:"));
        Assert.Equal(muted, ColorOf(recorder, " half done"));
        Assert.Equal(ThemeManager.Current.Foreground, ColorOf(recorder, "subject 1"));
    }

    private static Color ColorOf(CommitGraphRecorder recorder, string text) =>
        (Color)
            recorder
                .Calls.First(call => call.Method == nameof(IDrawingContext.DrawText) && (string)call.Arguments[0]! == text)
                .Arguments[4]!;
}
