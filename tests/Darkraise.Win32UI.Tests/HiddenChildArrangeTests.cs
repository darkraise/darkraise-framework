namespace Darkraise.Win32UI.Tests;

using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A no-layout host (a <see cref="Panel"/>, a bare <see cref="ContainerControl"/>, a <see cref="Window"/>) arranges only
/// its visible children. A hidden child keeps its last bounds until shown; its <see cref="Control.Visible"/> setter
/// requests the host layout that arranges it at the fill bounds of that moment.
/// </summary>
[Collection("ThemeManager")]
public sealed class HiddenChildArrangeTests : IDisposable
{
    public HiddenChildArrangeTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private sealed class Probe : Control
    {
        public int Measures;
        public int Arranges;

        public override Size MeasureOverride(Size available)
        {
            Measures++;
            return new Size(10, 10);
        }

        public override void ArrangeOverride(Rectangle bounds)
        {
            Arranges++;
            base.ArrangeOverride(bounds);
        }

        protected override string GetWindowClassName() => "HiddenChildArrangeProbe";
    }

    private sealed class BareHost : ContainerControl { }

    /// <summary>
    /// A window with no HWND: its layout pass runs at the client size a shown window's <c>GetClientRect</c> would
    /// report, through the host-test seam that arranges the title bar and body exactly as a shown window's resize does.
    /// </summary>
    private sealed class TestWindow : Window
    {
        public int ClientWidth = 800;
        public int ClientHeight = 600;

        public override void PerformLayout() => ArrangeForHostTest(ClientWidth, ClientHeight);

        public void Resize(int width, int height)
        {
            ClientWidth = width;
            ClientHeight = height;
            PerformLayout();
        }
    }

    private sealed record Rig(TestWindow Window, ContainerControl Host, Probe Shown, Probe Hidden);

    /// <summary>A window holding the host (or being it), the host holding one visible and one hidden probe, laid
    /// out once at 800 by 600 with the probes' counters then cleared.</summary>
    private static Rig Build(string kind)
    {
        var window = new TestWindow();
        ContainerControl host = kind switch
        {
            "panel" => new Panel(),
            "container" => new BareHost(),
            _ => window,
        };
        if (host != window)
            window.Add(host);

        var shown = new Probe();
        var hidden = new Probe { Visible = false };
        host.Add(shown);
        host.Add(hidden);

        window.PerformLayout();
        shown.Measures = shown.Arranges = hidden.Measures = hidden.Arranges = 0;
        return new Rig(window, host, shown, hidden);
    }

    private static (int X, int Y, int W, int H) Rect(Control c) => (c.X, c.Y, c.Width, c.Height);

    [Theory]
    [InlineData("panel")]
    [InlineData("container")]
    [InlineData("window")]
    public void A_layout_pass_measures_and_arranges_the_visible_child_and_skips_the_hidden_one(string kind)
    {
        var rig = Build(kind);

        rig.Host.Measure(new Size(800, 600));
        rig.Window.PerformLayout();

        Assert.True(rig.Shown.Measures > 0, "the visible child was not measured");
        Assert.True(rig.Shown.Arranges > 0, "the visible child was not arranged");
        Assert.Equal(0, rig.Hidden.Measures);
        Assert.Equal(0, rig.Hidden.Arranges);
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("container")]
    [InlineData("window")]
    public void Showing_a_hidden_child_gives_it_the_fill_bounds_in_the_pass_its_flip_requests(string kind)
    {
        var rig = Build(kind);

        rig.Hidden.Visible = true;

        Assert.True(rig.Hidden.Arranges > 0, "the flip's pass did not arrange the child");
        Assert.Equal((0, 0, 800, 600), Rect(rig.Hidden));
        Assert.Equal(Rect(rig.Shown), Rect(rig.Hidden));
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("container")]
    [InlineData("window")]
    public void A_child_shown_after_the_host_resized_while_it_was_hidden_gets_the_new_fill_bounds(string kind)
    {
        var rig = Build(kind);
        rig.Hidden.Visible = true;
        rig.Hidden.Visible = false;

        rig.Window.Resize(1000, 700);
        rig.Hidden.Visible = true;

        Assert.Equal((0, 0, 1000, 700), Rect(rig.Hidden));
        Assert.Equal(Rect(rig.Shown), Rect(rig.Hidden));
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("container")]
    [InlineData("window")]
    public void A_child_shown_inside_a_batch_after_a_resize_gets_the_new_fill_bounds_when_the_batch_ends(string kind)
    {
        var rig = Build(kind);
        rig.Hidden.Visible = true;
        rig.Hidden.Visible = false;

        rig.Window.Resize(1000, 700);
        Control.BatchHostLayouts(() =>
        {
            rig.Hidden.Visible = true;
            // The hidden child kept its last bounds through the resize, and the flip's pass waits for the batch.
            Assert.Equal((0, 0, 800, 600), Rect(rig.Hidden));
        });

        Assert.Equal((0, 0, 1000, 700), Rect(rig.Hidden));
    }

    [Fact]
    public void A_hidden_drawer_opened_after_a_window_resize_covers_the_new_size()
    {
        var window = new TestWindow();
        window.Add(new Panel());
        var drawer = new Drawer();
        window.Add(drawer);
        window.PerformLayout();
        var before = Rect(drawer);

        window.Resize(1000, 700);
        Assert.Equal(before, Rect(drawer));

        drawer.IsOpen = true;

        Assert.Equal((0, 0, 1000, 700), Rect(drawer));
    }

    [Fact]
    public void A_hidden_modal_dialog_opened_after_a_window_resize_covers_the_new_size()
    {
        var window = new TestWindow();
        window.Add(new Panel());
        var dialog = new ModalDialog();
        window.Add(dialog);
        window.PerformLayout();
        var before = Rect(dialog);

        window.Resize(1000, 700);
        Assert.Equal(before, Rect(dialog));

        dialog.IsOpen = true;

        Assert.Equal((0, 0, 1000, 700), Rect(dialog));
    }

    // A page holding one control in a window laid out at 800 by 600; the page is what a host hides and shows.
    private static (TestWindow Window, Panel Page) Page(Control content)
    {
        var window = new TestWindow();
        var page = new Panel();
        window.Add(page);
        page.Add(content);
        window.PerformLayout();
        return (window, page);
    }

    private static CommitGraphRow CommitRow(int index) =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"commit {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: false
        );

    [Fact]
    public void A_commit_graph_told_to_reveal_a_row_while_hidden_reveals_it_in_the_viewport_it_is_shown_with()
    {
        var graph = new CommitGraph { Rows = Enumerable.Range(0, 100).Select(CommitRow).ToArray() };
        var (window, page) = Page(graph);
        var tall = graph.Height;

        page.Visible = false;
        window.Resize(800, 300);
        graph.ScrollToIndex(50);
        page.Visible = true;

        Assert.True(graph.Height < tall, "the graph was not shown at the smaller height");
        var (context, recorder) = CommitGraphRecorder.Create();
        graph.PaintForTest(context);
        Assert.Contains(CommitRow(50).ShortSha, recorder.Texts);
    }

    private static DataGrid NamesGrid()
    {
        var grid = new DataGrid();
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => (string)o!,
            }
        );
        grid.ItemsSource = Enumerable.Range(0, 100).Select(i => $"N{i}").ToList();
        return grid;
    }

    private static void Render(DataGrid grid) =>
        VisualTreeRenderer.Render(grid, new RecordingDrawingContext(), grid.Width, grid.Height);

    [Fact]
    public void A_data_grid_told_to_scroll_a_row_into_view_while_hidden_shows_it_in_the_data_area_it_is_shown_with()
    {
        var grid = NamesGrid();
        var (window, page) = Page(grid);
        var tall = grid.DataAreaHeightForTest;

        page.Visible = false;
        window.Resize(800, 300);
        grid.ScrollIntoView(40);
        page.Visible = true;
        Render(grid);

        var area = grid.DataAreaHeightForTest;
        Assert.True(area < tall, "the grid was not shown at the smaller height");
        Assert.InRange(40 * grid.RowHeight, grid.ScrollOffsetForTest, grid.ScrollOffsetForTest + area - grid.RowHeight);
    }

    [Fact]
    public void A_data_grid_given_an_offset_while_hidden_clamps_it_to_the_scroll_range_it_is_shown_with()
    {
        var grid = NamesGrid();
        var (window, page) = Page(grid);

        page.Visible = false;
        window.Resize(800, 300);
        grid.VerticalOffset = 100 * grid.RowHeight;
        page.Visible = true;
        Render(grid);

        // The last row ends at the bottom of the smaller data area: the offset is the new range's end.
        Assert.Equal(100 * grid.RowHeight - grid.DataAreaHeightForTest, grid.VerticalOffset);
    }
}
