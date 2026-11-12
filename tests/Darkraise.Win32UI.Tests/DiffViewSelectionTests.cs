using Darkraise.Git.Diff;
using Darkraise.Git.Staging;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.DiffLayoutTests;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class DiffViewSelectionTests
{
    private const int VkEscape = 0x1B;

    private static readonly Color Tint = new(1, 2, 3);

    private static readonly DiffViewColors Colors = new(
        new Color(0, 80, 0),
        new Color(80, 0, 0),
        new Color(0, 160, 0),
        new Color(160, 0, 0),
        new Color(0, 0, 80)
    )
    {
        Selection = Tint,
    };

    public DiffViewSelectionTests() => ThemeManager.Initialize();

    // Rows are 20 px: the Sample() header is row 0 (y 0-19); its deleted "int count = 1;" is row 2 (y 40-59).
    private static DiffView Selectable(FileDiff? diff = null, int height = 200)
    {
        var view = new DiffView
        {
            Diff = diff ?? Sample(),
            Palette = () => Colors,
            AllowLineSelection = true,
            ShiftDown = () => false,
        };
        view.ArrangeOverride(new Rectangle(0, 0, 800, height));
        return view;
    }

    private static DiffLineRef L(int line) => new(0, line);

    private static IEnumerable<DiffLineRef> Sorted(IEnumerable<DiffLineRef> lines) =>
        lines.OrderBy(line => line.Hunk).ThenBy(line => line.Line);

    private static CommitGraphRecorder Paint(DiffView view)
    {
        var (context, recorder) = CommitGraphRecorder.Create();
        view.PaintForTest(context);
        return recorder;
    }

    [Fact]
    public void Selection_is_off_until_a_host_allows_it()
    {
        var view = new DiffView { Diff = Sample() };
        view.ArrangeOverride(new Rectangle(0, 0, 800, 200));

        view.MouseDownForTest(MouseButton.Left, 100, 45);

        Assert.False(view.AllowLineSelection);
        Assert.Empty(view.SelectedLines);
    }

    [Fact]
    public void A_click_selects_a_line_and_a_drag_extends_it()
    {
        var view = Selectable();
        var changes = 0;
        view.SelectionChanged += (_, _) => changes++;

        view.MouseDownForTest(MouseButton.Left, 100, 45);
        var clicked = view.SelectedLines.ToArray();
        view.MouseMoveForTest(100, 125);
        view.MouseUpForTest(MouseButton.Left, 100, 125);
        view.MouseMoveForTest(100, 65);

        Assert.Equal([L(1)], clicked);
        Assert.Equal([L(1), L(2), L(4), L(5)], Sorted(view.SelectedLines));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Shift_click_extends_from_the_last_click()
    {
        var view = Selectable();
        view.MouseDownForTest(MouseButton.Left, 100, 125);
        view.MouseUpForTest(MouseButton.Left, 100, 125);

        view.ShiftDown = () => true;
        view.MouseDownForTest(MouseButton.Left, 100, 65);

        Assert.Equal([L(2), L(4), L(5)], Sorted(view.SelectedLines));
    }

    [Fact]
    public void Selected_lines_paint_a_tint_and_a_bar()
    {
        var view = Selectable();
        view.MouseDownForTest(MouseButton.Left, 100, 45);

        var recorder = Paint(view);

        Assert.Contains(recorder.Rectangles, r => r == (0f, 40f, 800f, 20f, Tint));
        Assert.Contains(recorder.Rectangles, r => r.X == 0f && r.Y == 40f && r.W == 3f);
        Assert.DoesNotContain(recorder.Rectangles, r => r == (0f, 60f, 800f, 20f, Tint));
    }

    [Fact]
    public void Side_by_side_tints_only_the_selected_side()
    {
        var view = Selectable();
        view.Mode = DiffViewMode.SideBySide;
        view.MouseDownForTest(MouseButton.Left, 100, 45);
        view.MouseUpForTest(MouseButton.Left, 100, 45);
        view.ShiftDown = () => true;
        view.MouseDownForTest(MouseButton.Left, 100, 45);

        var recorder = Paint(view);

        Assert.Equal([L(1), L(2)], Sorted(view.SelectedLines));
        Assert.Contains(recorder.Rectangles, r => r == (0f, 40f, 400f, 20f, Tint));
        Assert.Contains(recorder.Rectangles, r => r == (400f, 40f, 400f, 20f, Tint));
    }

    [Fact]
    public void Hunk_buttons_name_the_selection_and_clicking_one_keeps_it()
    {
        var view = Selectable();
        view.ShowHunkActions = true;
        view.HunkActions = [DiffHunkAction.Stage, DiffHunkAction.Discard];
        var requested = new List<(int, DiffHunkAction)>();
        view.HunkActionRequested += (_, e) => requested.Add((e.HunkIndex, e.Action));
        view.MouseDownForTest(MouseButton.Left, 100, 45);
        view.MouseMoveForTest(100, 65);
        view.MouseUpForTest(MouseButton.Left, 100, 65);

        var texts = Paint(view).Texts;
        view.MouseDownForTest(MouseButton.Left, 500, 10);

        Assert.Contains("Stage 2 selected lines", texts);
        Assert.Contains("Discard 2 selected lines", texts);
        Assert.Equal([(0, DiffHunkAction.Stage)], requested);
        Assert.Equal(2, view.SelectedLines.Count);
    }

    [Fact]
    public void A_new_diff_disallowing_selection_and_escape_clear_it()
    {
        var view = Selectable();
        var changes = 0;
        view.SelectionChanged += (_, _) => changes++;

        view.MouseDownForTest(MouseButton.Left, 100, 45);
        view.Diff = Sample();
        view.MouseDownForTest(MouseButton.Left, 100, 45);
        view.AllowLineSelection = false;
        view.AllowLineSelection = true;
        view.MouseDownForTest(MouseButton.Left, 100, 45);
        var escaped = view.KeyDownForTest(VkEscape);
        view.ClearSelection();

        Assert.True(escaped);
        Assert.Empty(view.SelectedLines);
        Assert.Equal(6, changes);
    }

    [Fact]
    public void Switching_the_layout_keeps_the_lines()
    {
        var view = Selectable();
        view.MouseDownForTest(MouseButton.Left, 100, 65);

        view.Mode = DiffViewMode.SideBySide;

        Assert.Equal([L(2)], view.SelectedLines);
    }

    [Fact]
    public void Dragging_past_the_bottom_scrolls_and_keeps_selecting()
    {
        var lines = Enumerable.Range(1, 100).Select(i => Added(i, $"line {i}")).ToArray();
        var view = Selectable(Diff(new DiffHunk(0, 0, 1, 100, "@@ -0,0 +1,100 @@", lines)));

        view.MouseDownForTest(MouseButton.Left, 100, 25);
        view.MouseMoveForTest(100, 250);

        Assert.Equal(20, view.ScrollOffset);
        Assert.Equal(Enumerable.Range(0, 10).Select(L), Sorted(view.SelectedLines));
    }

    [Fact]
    public void Turning_selection_off_mid_drag_stops_the_drag()
    {
        var view = Selectable();
        view.MouseDownForTest(MouseButton.Left, 100, 45);
        view.AllowLineSelection = false;
        var changes = 0;
        view.SelectionChanged += (_, _) => changes++;

        view.MouseMoveForTest(100, 125);
        view.MouseUpForTest(MouseButton.Left, 100, 125);

        Assert.Empty(view.SelectedLines);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Replacing_the_diff_mid_drag_stops_the_drag()
    {
        var view = Selectable();
        view.MouseDownForTest(MouseButton.Left, 100, 45);
        view.Diff = Sample();

        view.MouseMoveForTest(100, 125);
        view.MouseUpForTest(MouseButton.Left, 100, 125);

        Assert.Empty(view.SelectedLines);
    }

    [Fact]
    public void SelectedLines_is_a_snapshot()
    {
        var view = Selectable();
        view.MouseDownForTest(MouseButton.Left, 100, 45);
        view.MouseUpForTest(MouseButton.Left, 100, 45);
        var held = view.SelectedLines;
        view.MouseDownForTest(MouseButton.Left, 100, 125);
        view.MouseUpForTest(MouseButton.Left, 100, 125);

        view.ClearSelection();

        Assert.Equal([L(1)], held);
        Assert.Empty(view.SelectedLines);
    }

    [Fact]
    public void A_right_button_release_does_not_end_a_selection_drag()
    {
        var view = Selectable();

        view.MouseDownForTest(MouseButton.Left, 100, 45);
        view.MouseUpForTest(MouseButton.Right, 100, 45);
        view.MouseMoveForTest(100, 125);

        Assert.Equal([L(1), L(2), L(4), L(5)], Sorted(view.SelectedLines));
    }
}
