using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class CommitGraphTests
{
    private const int VkReturn = 0x0D;
    private const int VkEnd = 0x23;
    private const int VkDown = 0x28;
    private const int VkApps = 0x5D;

    public CommitGraphTests() => ThemeManager.Initialize();

    private static CommitGraphRow Row(int index) =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"feat(graph): commit {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.FromHours(7)),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: index == 0
        );

    private static CommitGraphRow[] Rows(int count, int start = 0) => Enumerable.Range(start, count).Select(Row).ToArray();

    // 220 px tall at 22 px rows: ten rows are visible.
    private static CommitGraph Arranged(int count)
    {
        var graph = new CommitGraph { Rows = Rows(count) };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        return graph;
    }

    // Padding 10 on every side of an 800 x 220 graph: a 780 x 200 content box at (10, 10).
    private static CommitGraph Padded(int count)
    {
        var graph = new CommitGraph { Rows = Rows(count), Padding = new Padding(10) };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        return graph;
    }

    [Fact]
    public void Padding_moves_hit_testing_and_scrolling_onto_the_content_box()
    {
        var clicked = Padded(100);
        clicked.MouseDownForTest(MouseButton.Left, 100, 25);
        var revealed = Padded(100);
        revealed.SelectedIndex = 19;

        Assert.Equal(0, clicked.SelectedIndex);
        Assert.Equal(-1, clicked.RowIndexAt(100f, 5f));
        Assert.Equal(240, revealed.ScrollOffset);
    }

    [Fact]
    public void The_scrollbar_sits_inside_the_padding()
    {
        var track = Padded(100);
        track.MouseDownForTest(MouseButton.Left, 783, 110);
        var padding = Padded(100);
        padding.MouseDownForTest(MouseButton.Left, 795, 110);

        Assert.True(track.ScrollOffset > 0);
        Assert.Equal(0, padding.ScrollOffset);
        Assert.Equal(-1, padding.SelectedIndex);
    }

    [Fact]
    public void The_contract_defaults_apply()
    {
        var graph = new CommitGraph();

        Assert.Equal(22f, graph.RowHeight);
        Assert.Equal(14f, graph.LaneWidth);
        Assert.Equal(130f, graph.AuthorColumnWidth);
        Assert.Equal(74f, graph.ShaColumnWidth);
        Assert.Equal(120f, graph.DateColumnWidth);
        Assert.Equal(-1, graph.SelectedIndex);
        Assert.True(graph.Focusable);
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RowHeight = 0f);
    }

    [Fact]
    public void Replacing_rows_clears_the_selection_and_scroll()
    {
        var graph = Arranged(50);
        graph.SelectedIndex = 30;
        var changes = 0;
        graph.SelectionChanged += (_, _) => changes++;

        graph.Rows = Rows(5);

        Assert.Equal(-1, graph.SelectedIndex);
        Assert.Equal(0, graph.ScrollOffset);
        Assert.Equal(5, graph.Rows.Count);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Appending_rows_keeps_the_selection_and_scroll()
    {
        var graph = Arranged(50);
        graph.SelectedIndex = 30;

        graph.AppendRows(Rows(50, start: 50));

        Assert.Equal(100, graph.Rows.Count);
        Assert.Equal(30, graph.SelectedIndex);
        Assert.Equal(462, graph.ScrollOffset);
        Assert.Equal($"{99:x40}", graph.Rows[99].Sha);
    }

    [Fact]
    public void Assigning_the_rows_property_its_own_list_keeps_the_rows()
    {
        var graph = Arranged(3);

        graph.Rows = graph.Rows;

        Assert.Equal(3, graph.Rows.Count);
    }

    [Fact]
    public void A_left_click_selects_the_row_under_the_pointer()
    {
        var graph = Arranged(20);
        var changes = 0;
        graph.SelectionChanged += (_, _) => changes++;

        graph.MouseDownForTest(MouseButton.Left, 100, 50);
        graph.MouseDownForTest(MouseButton.Left, 100, 60);

        Assert.Equal(2, graph.SelectedIndex);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void A_click_below_the_last_row_changes_nothing()
    {
        var graph = Arranged(3);

        graph.MouseDownForTest(MouseButton.Left, 100, 200);

        Assert.Equal(-1, graph.SelectedIndex);
    }

    [Fact]
    public void A_right_click_selects_and_requests_a_context_menu()
    {
        var graph = Arranged(20);
        CommitGraphRowEventArgs? requested = null;
        graph.ContextMenuRequested += (_, e) => requested = e;

        graph.MouseDownForTest(MouseButton.Right, 100, 70);

        Assert.Equal(3, graph.SelectedIndex);
        Assert.Equal(3, requested?.Index);
    }

    [Fact]
    public void Double_click_and_enter_activate_a_row()
    {
        var graph = Arranged(20);
        var activated = new List<int>();
        graph.RowActivated += (_, e) => activated.Add(e.Index);

        graph.MouseDoubleClickForTest(MouseButton.Left, 100, 30);
        graph.SelectedIndex = 4;
        Assert.True(graph.KeyDownForTest(VkReturn));

        Assert.Equal(new[] { 1, 4 }, activated);
    }

    [Fact]
    public void The_menu_key_requests_a_context_menu_for_the_selection()
    {
        var graph = Arranged(20);
        graph.SelectedIndex = 6;
        CommitGraphRowEventArgs? requested = null;
        graph.ContextMenuRequested += (_, e) => requested = e;

        Assert.True(graph.KeyDownForTest(VkApps));

        Assert.Equal(6, requested?.Index);
    }

    [Fact]
    public void Arrow_and_end_keys_move_the_selection_and_reveal_it()
    {
        var graph = Arranged(100);

        Assert.True(graph.KeyDownForTest(VkDown));
        Assert.Equal(0, graph.SelectedIndex);
        Assert.True(graph.KeyDownForTest(VkEnd));

        Assert.Equal(99, graph.SelectedIndex);
        Assert.Equal(1980, graph.ScrollOffset);
        Assert.False(graph.KeyDownForTest(0x41));
    }

    [Fact]
    public void The_wheel_scrolls_three_rows_a_notch_and_stops_at_the_top()
    {
        var graph = Arranged(100);

        Assert.True(graph.MouseWheelForTest(-120));
        Assert.Equal(66, graph.ScrollOffset);
        Assert.True(graph.MouseWheelForTest(120));
        Assert.Equal(0, graph.ScrollOffset);
        Assert.False(graph.MouseWheelForTest(120));
    }

    [Fact]
    public void Rows_that_fit_do_not_scroll()
    {
        var graph = Arranged(5);

        Assert.False(graph.MouseWheelForTest(-120));
        Assert.Equal(0, graph.ScrollOffset);
    }

    [Fact]
    public void Scrolling_to_an_index_reveals_it_at_the_bottom_edge()
    {
        var graph = Arranged(100);

        graph.ScrollToIndex(50);

        Assert.Equal(902, graph.ScrollOffset);
        Assert.Equal(-1, graph.SelectedIndex);
    }

    [Fact]
    public void A_selection_made_before_layout_is_revealed_once_arranged()
    {
        var top = new CommitGraph { Rows = Rows(100) };
        var middle = new CommitGraph { Rows = Rows(100) };

        top.SelectedIndex = 0;
        middle.SelectedIndex = 50;
        top.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        middle.ArrangeOverride(new Rectangle(0, 0, 800, 220));

        Assert.Equal(0, top.ScrollOffset);
        Assert.Equal(902, middle.ScrollOffset);
    }

    [Fact]
    public void Only_visible_rows_are_painted_with_bold_prefixes_and_the_selection()
    {
        var graph = Arranged(100);
        graph.SelectedIndex = 3;
        var (context, recorder) = CommitGraphRecorder.Create();

        graph.PaintForTest(context);

        var texts = recorder.Texts;
        Assert.All(Enumerable.Range(0, 10), i => Assert.Contains(Row(i).ShortSha, texts));
        Assert.DoesNotContain(Row(10).ShortSha, texts);
        Assert.Equal(1, recorder.StyleOf("feat(graph):") & 1);
        Assert.Equal(1, recorder.StyleOf(" commit 0") & 1);
        Assert.Equal(0, recorder.StyleOf(" commit 1") & 1);
        Assert.Contains(recorder.Rectangles, r => r.Y == 66f && r.H == 22f && r.Color == ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void Scrolling_moves_the_painted_window_of_rows()
    {
        var graph = Arranged(100);
        graph.ScrollToIndex(50);
        var (context, recorder) = CommitGraphRecorder.Create();

        graph.PaintForTest(context);

        Assert.Contains(Row(50).ShortSha, recorder.Texts);
        Assert.Contains(Row(41).ShortSha, recorder.Texts);
        Assert.DoesNotContain(Row(40).ShortSha, recorder.Texts);
        Assert.DoesNotContain(Row(51).ShortSha, recorder.Texts);
    }

    [Fact]
    public void Lanes_badges_and_a_hollow_merge_dot_are_painted()
    {
        var lane = new Color(90, 162, 240);
        var graph = MergeGraph(lane);
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 120));
        var (context, recorder) = CommitGraphRecorder.Create();

        graph.PaintForTest(context);

        Assert.Contains("main", recorder.Texts);
        Assert.Contains("origin/main", recorder.Texts);
        Assert.Contains("v1.0", recorder.Texts);
        Assert.Contains("HEAD", recorder.Texts);
        Assert.Equal(1, recorder.Count("DrawEllipse"));
        Assert.Contains((10f, 11f, 10f, 22f), recorder.Lines);
        Assert.Contains((24f, 22f, 24f, 33f), recorder.Lines);

        // Badge icons stroke paths too, so the two lane bends are counted on the same graph without badges.
        var bare = MergeGraph(lane);
        bare.Rows = bare.Rows.Select(row => row with { Refs = [] }).ToArray();
        bare.ArrangeOverride(new Rectangle(0, 0, 800, 120));
        var (bareContext, bareRecorder) = CommitGraphRecorder.Create();
        bare.PaintForTest(bareContext);
        Assert.Equal(2, bareRecorder.Count("StrokePath"));
    }

    private static CommitGraph MergeGraph(Color lane)
    {
        var graphRows = LaneLayoutBuilder.Compute([("m", ["b", "c"]), ("c", ["a"]), ("b", ["a"]), ("a", [])]);
        RefBadge[] badges =
        [
            new("main", RefBadgeKind.CurrentBranch, 0),
            new("origin/main", RefBadgeKind.RemoteBranch, 0),
            new("v1.0", RefBadgeKind.Tag, -1),
            new("HEAD", RefBadgeKind.Head, 0),
        ];
        var graph = new CommitGraph
        {
            Rows = graphRows.Select((graphRow, i) => Row(i) with { Graph = graphRow, Refs = i == 0 ? badges : [] }).ToArray(),
            LaneColor = color => color < 0 ? new Color(128, 128, 128) : lane,
        };
        graph.SelectedIndex = 0;
        return graph;
    }

    [Fact]
    [Trait("Category", "RequiresDesktop")]
    public void A_graph_with_lanes_badges_and_merges_paints_offscreen()
    {
        var graph = MergeGraph(new Color(90, 162, 240));
        using var renderer = new OffscreenRenderer(800, 120);

        graph.Measure(new Size(800, 120));
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 120));
        renderer.Render(graph);

        Assert.True(renderer.LastRenderMilliseconds >= 0);
    }

    [Fact]
    public void End_on_the_selected_last_row_reveals_it_again()
    {
        var graph = Arranged(100);
        graph.SelectedIndex = 99;
        graph.MouseWheelForTest(120 * 100);
        var scrolledAway = graph.ScrollOffset;

        Assert.Equal(0, scrolledAway);
        Assert.True(graph.KeyDownForTest(VkEnd));

        Assert.Equal(1980, graph.ScrollOffset);
    }

    [Fact]
    public void An_explicit_height_waits_for_the_arranged_height_to_reveal()
    {
        var graph = new CommitGraph { Rows = Rows(100), Height = 400 };

        graph.SelectedIndex = 50;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));

        Assert.Equal(902, graph.ScrollOffset);
    }

    [Fact]
    public void Scrolling_moves_the_hover_to_the_row_under_the_pointer()
    {
        var graph = Arranged(100);
        graph.OnMouseMove(100, 30);
        graph.MouseWheelForTest(-120);
        var (context, recorder) = CommitGraphRecorder.Create();

        graph.PaintForTest(context);

        Assert.Contains(recorder.Rectangles, r => r.Y == 22f && r.H == 22f && r.Color == ThemeManager.Current.SubtleHoverFill);
    }

    [Fact]
    public void A_right_button_release_does_not_end_a_left_scrollbar_drag()
    {
        // 100 rows overflow the 220 px graph, so the right 14 px are the track; a press below the thumb jumps and drags.
        var graph = Arranged(100);

        graph.MouseDownForTest(MouseButton.Left, 793, 150);
        var pressed = graph.ScrollOffset;
        graph.MouseUpForTest(MouseButton.Right, 793, 150);
        graph.OnMouseMove(793, 170);

        Assert.True(graph.ScrollOffset > pressed);
    }

    [Fact]
    public void A_second_arrange_keeps_the_scroll_position()
    {
        var graph = Arranged(100);
        graph.ScrollToIndex(50);
        var scrolled = graph.ScrollOffset;

        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));

        Assert.Equal(902, scrolled);
        Assert.Equal(scrolled, graph.ScrollOffset);
    }

    [Fact]
    public void Leaving_the_graph_clears_the_hover()
    {
        var graph = Arranged(100);
        graph.OnMouseMove(100, 30);
        var (hoveredContext, hovered) = CommitGraphRecorder.Create();
        graph.PaintForTest(hoveredContext);

        graph.MouseLeaveForTest();
        var (context, recorder) = CommitGraphRecorder.Create();
        graph.PaintForTest(context);

        Assert.Contains(hovered.Rectangles, r => r.Color == ThemeManager.Current.SubtleHoverFill);
        Assert.DoesNotContain(recorder.Rectangles, r => r.Color == ThemeManager.Current.SubtleHoverFill);
    }

    [Fact]
    public void A_new_row_height_paints_rows_at_that_height()
    {
        var graph = Arranged(5);
        graph.RowHeight = 30f;
        graph.SelectedIndex = 1;
        var (context, recorder) = CommitGraphRecorder.Create();

        graph.PaintForTest(context);

        Assert.Contains(recorder.Rectangles, r => r.Y == 30f && r.H == 30f && r.Color == ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void RowHeight_follows_ListRowHeight_until_it_is_set()
    {
        ThemeManager.Initialize(preset: ThemePreset.Flat, density: Density.Compact);
        try
        {
            var graph = new CommitGraph { Rows = Enumerable.Range(0, 3).Select(Row).ToArray() };
            Assert.Equal(25f, graph.RowHeight);

            ThemeManager.SetDensity(Density.Comfortable);
            Assert.Equal(29f, graph.RowHeight);

            graph.RowHeight = 30f;
            ThemeManager.SetDensity(Density.Compact);
            Assert.Equal(30f, graph.RowHeight);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Focus_gives_the_graph_the_keyboard()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var graph = Arranged(3);
        graph.IsVisualNode = true;
        graph.OwnerWindow = window;

        graph.Focus();

        Assert.Same(graph, router.FocusedControl);
    }
}
