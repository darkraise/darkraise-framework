namespace Darkraise.Win32UI.Tests;

using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Input;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
// Core has an internal COM IDropTarget for Explorer drops; the drag session's is the public one in Input.
using IDropTarget = Darkraise.Win32UI.Input.IDropTarget;

[Collection("ThemeManager")]
public class CommitGraphDragDropTests : IDisposable
{
    public CommitGraphDragDropTests() => ThemeManager.Initialize();

    private static CommitGraphRow Row(int index) =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"feat(graph): commit {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.FromHours(7)),
            new GraphRow(0, 0, [], 1),
            index == 1 ? [new RefBadge("main", RefBadgeKind.LocalBranch, 0), new RefBadge("v1.0", RefBadgeKind.Tag, -1)] : [],
            IsHead: index == 0
        );

    private static CommitGraphRow[] Rows(int count) => Enumerable.Range(0, count).Select(Row).ToArray();

    // 800x220 at 22 px rows: ten rows are visible; 50 rows overflow, so the right 14 px are the scrollbar.
    private static CommitGraph Arranged(int count)
    {
        var graph = new CommitGraph { Rows = Rows(count) };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        return graph;
    }

    private static (float X, float Y, float W, float H)[] PaintChips(CommitGraph graph)
    {
        var (ctx, recorder) = CommitGraphRecorder.Create();
        graph.PaintForTest(ctx);
        return recorder
            .Calls.Where(call => call.Method == "FillRoundedRectWithBorder")
            .Select(call =>
                ((float)call.Arguments[0]!, (float)call.Arguments[1]!, (float)call.Arguments[2]!, (float)call.Arguments[3]!)
            )
            .ToArray();
    }

    private static List<(float X, float Y, float W, float H, Color Color, float Thickness)> Outlines(CommitGraph graph)
    {
        var (ctx, recorder) = CommitGraphRecorder.Create();
        graph.PaintForTest(ctx);
        return recorder
            .Calls.Where(call => call.Method == "DrawRoundedRect")
            .Select(call =>
                (
                    (float)call.Arguments[0]!,
                    (float)call.Arguments[1]!,
                    (float)call.Arguments[2]!,
                    (float)call.Arguments[3]!,
                    (Color)call.Arguments[5]!,
                    (float)call.Arguments[6]!
                )
            )
            .ToList();
    }

    // A sealed graph takes drops through an ancestor; the graph fills the host, so their coordinates agree.
    private sealed class GraphHost(CommitGraph graph) : Panel, IDropTarget
    {
        public List<string> Drops { get; } = [];

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
        {
            graph.DropHighlightRow = graph.RowIndexAt(position.X, position.Y);
            return graph.DropHighlightRow < 0 ? DragEffects.None : DragEffects.Move;
        }

        public void OnDragLeave() => graph.DropHighlightRow = -1;

        public void OnDrop(DragData data, Point position, DragEffects effect)
        {
            Drops.Add($"{data.Payload} -> row {graph.RowIndexAt(position.X, position.Y)} {effect}");
            graph.DropHighlightRow = -1;
        }
    }

    // DragSessionTests' window plus a host at (400,300,400,220) holding a five-row graph that fills it.
    private static (DragSessionTests.Scene Scene, CommitGraph Graph, GraphHost Host) ArrangeScene()
    {
        var scene = DragSessionTests.Arrange();
        var graph = new CommitGraph { Rows = Rows(5) };
        graph.SetDragThresholdForTest(4, 4);
        var host = new GraphHost(graph);
        scene.Window.Add(host);
        host.Add(graph);
        host.IsVisualNode = true;
        graph.IsVisualNode = true;
        host.ArrangeOverride(new Rectangle(400, 300, 400, 220));
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 220));
        return (scene, graph, host);
    }

    [Fact]
    public void Row_index_at_finds_the_row_under_a_point()
    {
        var graph = Arranged(50);

        Assert.Equal(0, graph.RowIndexAt(10f, 5f));
        Assert.Equal(1, graph.RowIndexAt(10f, 43.9f));
        Assert.Equal(2, graph.RowIndexAt(10f, 44f));
        Assert.Equal(-1, graph.RowIndexAt(-1f, 5f));
        Assert.Equal(-1, graph.RowIndexAt(800f, 5f));
        Assert.Equal(-1, graph.RowIndexAt(10f, 220f));
        Assert.Equal(-1, graph.RowIndexAt(float.NaN, 5f));
        Assert.Equal(-1, graph.RowIndexAt(800f - ScrollbarPainter.StripWidth, 5f));
        Assert.Equal(-1, Arranged(3).RowIndexAt(10f, 100f));

        graph.MouseWheelForTest(-120);

        Assert.Equal(3, graph.RowIndexAt(10f, 0f));
    }

    [Fact]
    public void Ref_badge_at_finds_a_painted_chip()
    {
        var graph = Arranged(5);
        var before = graph.RefBadgeAt(40f, 33f);

        var chips = PaintChips(graph);

        Assert.Equal((-1, -1), before);
        Assert.Equal(2, chips.Length);
        for (var i = 0; i < chips.Length; i++)
        {
            var (x, y, w, h) = chips[i];
            Assert.Equal((1, i), graph.RefBadgeAt(x + w / 2f, y + h / 2f));
        }
        Assert.Equal((1, 0), graph.RefBadgeAt(chips[0].X, chips[0].Y));
        Assert.Equal((-1, -1), graph.RefBadgeAt(chips[1].X + chips[1].W + 1f, chips[1].Y + 4f));
        Assert.Equal((-1, -1), graph.RefBadgeAt(chips[0].X + 2f, chips[0].Y - 1f));
        Assert.Equal((-1, -1), graph.RefBadgeAt(chips[0].X + 2f, chips[0].Y + 2f - 22f));
    }

    [Fact]
    public void Replacing_rows_forgets_the_chips_and_the_highlight()
    {
        var graph = Arranged(5);
        var chip = PaintChips(graph)[0];
        graph.DropHighlightRow = 3;

        graph.Rows = Rows(5);

        Assert.Equal((-1, -1), graph.RefBadgeAt(chip.X + 2f, chip.Y + 2f));
        Assert.Equal(-1, graph.DropHighlightRow);
    }

    [Fact]
    public void A_chip_that_no_longer_fits_cannot_be_hit()
    {
        var graph = Arranged(5);
        var chip = PaintChips(graph)[0];
        graph.ArrangeOverride(new Rectangle(0, 0, 50, 220));

        var after = PaintChips(graph);

        Assert.Empty(after);
        Assert.Equal((-1, -1), graph.RefBadgeAt(chip.X + 2f, chip.Y + 2f));
    }

    [Fact]
    public void The_drop_highlight_outlines_its_row()
    {
        var graph = Arranged(50);
        var plain = Outlines(graph);
        graph.DropHighlightRow = 2;

        var highlighted = Outlines(graph);

        Assert.Empty(plain);
        var outline = Assert.Single(highlighted);
        Assert.Equal((1f, 45f, 800f - ScrollbarPainter.StripWidth - 2f, 20f, ThemeManager.Current.Primary.Base, 2f), outline);
    }

    [Fact]
    public void A_drop_highlight_out_of_view_or_below_minus_one_draws_nothing()
    {
        var graph = Arranged(50);

        graph.DropHighlightRow = 40;
        var hidden = Outlines(graph);
        graph.DropHighlightRow = -5;

        Assert.Empty(hidden);
        Assert.Equal(-1, graph.DropHighlightRow);
        Assert.Empty(Outlines(graph));
    }

    [Fact]
    public void Drag_started_is_raised_once_past_the_threshold()
    {
        var graph = Arranged(50);
        graph.SetDragThresholdForTest(4, 4);
        var raised = new List<CommitGraphDragEventArgs>();
        graph.DragStarted += (_, e) => raised.Add(e);

        graph.MouseDownForTest(MouseButton.Left, 300, 50);
        graph.MouseMoveForTest(304, 54);
        var within = raised.Count;
        graph.MouseMoveForTest(305, 50);
        graph.MouseMoveForTest(340, 90);

        Assert.Equal(0, within);
        var args = Assert.Single(raised);
        Assert.Equal((2, -1, new Point(300, 50)), (args.Row, args.Badge, args.Position));
        Assert.Equal(2, graph.SelectedIndex);
    }

    [Fact]
    public void Drag_started_names_the_pressed_ref_chip()
    {
        var graph = Arranged(5);
        graph.SetDragThresholdForTest(4, 4);
        var chip = PaintChips(graph)[1];
        var raised = new List<CommitGraphDragEventArgs>();
        graph.DragStarted += (_, e) => raised.Add(e);
        var (x, y) = ((int)(chip.X + chip.W / 2f), (int)(chip.Y + chip.H / 2f));

        graph.MouseDownForTest(MouseButton.Left, x, y);
        graph.MouseMoveForTest(x + 20, y);

        var args = Assert.Single(raised);
        Assert.Equal((1, 1), (args.Row, args.Badge));
    }

    [Fact]
    public void Drag_started_names_a_ref_chip_pressed_on_a_partly_visible_row()
    {
        var graph = new CommitGraph { Rows = Rows(5) };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 38));
        graph.SetDragThresholdForTest(4, 4);
        var chip = PaintChips(graph)[0];
        var raised = new List<CommitGraphDragEventArgs>();
        graph.DragStarted += (_, e) => raised.Add(e);
        var x = (int)(chip.X + chip.W / 2f);

        // Row 1 starts at y 22 and the viewport ends at 38, so selecting it scrolls it fully into view.
        graph.MouseDownForTest(MouseButton.Left, x, 36);
        graph.MouseMoveForTest(x + 20, 36);

        var args = Assert.Single(raised);
        Assert.Equal((1, 0), (args.Row, args.Badge));
        Assert.Equal(1, graph.SelectedIndex);
    }

    [Fact]
    public void No_drag_starts_after_release_a_second_button_or_below_the_rows()
    {
        var graph = Arranged(3);
        graph.SetDragThresholdForTest(4, 4);
        var raised = 0;
        graph.DragStarted += (_, _) => raised++;

        graph.MouseDownForTest(MouseButton.Left, 300, 30);
        graph.MouseUpForTest(MouseButton.Left, 300, 30);
        graph.MouseMoveForTest(400, 60);
        graph.MouseDownForTest(MouseButton.Left, 300, 30);
        graph.MouseDownForTest(MouseButton.Right, 300, 30);
        graph.MouseMoveForTest(400, 60);
        graph.MouseDownForTest(MouseButton.Left, 300, 100);
        graph.MouseMoveForTest(400, 160);

        Assert.Equal(0, raised);
    }

    [Fact]
    public void A_row_dragged_through_a_session_drops_on_another_control()
    {
        var (scene, graph, _) = ArrangeScene();
        var started = 0;
        graph.DragStarted += (_, e) =>
        {
            started++;
            DragSession.Begin(graph, new DragData("test/commit", graph.Rows[e.Row].ShortSha), DragEffects.Move);
        };

        scene.Router.HandleMouseDown(MouseButton.Left, 410, 335);
        scene.Router.HandleMouseMove(440, 360);
        var active = DragSession.IsActive;
        // The graph losing a capture mid-session (a scrollbar drag it held, say) must not end or restart the drag.
        graph.OnMouseCaptureLost();
        scene.Router.HandleMouseMove(450, 370);
        scene.Router.HandleMouseMove(250, 50);
        scene.Router.HandleMouseUp(MouseButton.Left, 250, 50);

        Assert.True(active);
        Assert.Equal(1, started);
        Assert.Equal(1, graph.SelectedIndex);
        Assert.Equal("drop 50,50 Move 00000001", scene.Target.Log[^1]);
        Assert.False(DragSession.IsActive);
    }

    [Fact]
    public void A_drag_from_outside_highlights_and_drops_on_a_row()
    {
        var (scene, graph, host) = ArrangeScene();
        DragSessionTests.StartDrag(scene);

        scene.Router.HandleMouseMove(450, 333);
        var hovered = graph.DropHighlightRow;
        scene.Router.HandleMouseMove(450, 450);
        var below = (graph.DropHighlightRow, DragSession.Current!.Effect);
        scene.Router.HandleMouseMove(450, 380);
        var moved = graph.DropHighlightRow;
        scene.Router.HandleMouseUp(MouseButton.Left, 450, 380);

        Assert.Equal(1, hovered);
        Assert.Equal((-1, DragEffects.None), below);
        Assert.Equal(3, moved);
        Assert.Equal(new[] { "payload -> row 3 Move" }, host.Drops);
        Assert.Equal(-1, graph.DropHighlightRow);
    }

    [Fact]
    public void A_capture_lost_before_the_threshold_cancels_the_press()
    {
        var (scene, graph, _) = ArrangeScene();
        var started = 0;
        graph.DragStarted += (_, _) => started++;

        scene.Router.HandleMouseDown(MouseButton.Left, 410, 335);
        scene.Router.HandleMouseMove(411, 336);
        scene.Router.HandleCaptureLost();
        scene.Router.HandleMouseMove(440, 360);

        Assert.Equal(0, started);
        Assert.False(DragSession.IsActive);
    }

    [Fact]
    public void A_hover_after_a_lost_press_does_not_start_a_drag()
    {
        var (scene, graph, _) = ArrangeScene();
        var started = 0;
        graph.DragStarted += (_, _) => started++;

        scene.Router.HandleMouseDown(MouseButton.Left, 410, 335);
        scene.Router.HandleCaptureLost();
        scene.Router.HandleMouseMove(450, 380);
        scene.Router.HandleMouseMove(500, 420);
        var afterHover = started;
        scene.Router.HandleMouseDown(MouseButton.Left, 410, 335);
        scene.Router.HandleMouseMove(440, 360);
        scene.Router.HandleMouseUp(MouseButton.Left, 440, 360);

        Assert.Equal(0, afterHover);
        Assert.Equal(1, started);
    }

    [Fact]
    public void A_press_handed_to_a_popup_does_not_start_a_drag()
    {
        var (scene, graph, _) = ArrangeScene();
        var started = 0;
        graph.DragStarted += (_, _) => started++;

        scene.Router.HandleMouseDown(MouseButton.Left, 410, 335);
        scene.Router.NotifyCaptureHandedOff();
        scene.Router.HandleMouseMove(450, 380);

        Assert.Equal(0, started);
    }

    public void Dispose()
    {
        DragSession.Cancel();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Padding_moves_the_chip_hit_test_with_the_painted_chips()
    {
        var graph = Arranged(5);
        graph.Padding = new Padding(10);

        var chip = PaintChips(graph)[0];

        Assert.Equal((1, 0), graph.RefBadgeAt(chip.X + chip.W / 2f, chip.Y + chip.H / 2f));
        Assert.Equal((-1, -1), graph.RefBadgeAt(chip.X + chip.W / 2f, chip.Y + chip.H / 2f - 10f));
    }
}
