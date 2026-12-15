namespace Darkraise.Win32UI.Tests.SizeLayout;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Placement sites that arrange a hosted control, an inline editor or the find bar: they size it for the arrange
/// without marking it explicit (Drop), except the DataGrid header host, which keeps today's fit (Preserve).
/// No test creates a window: every window here is never shown.
/// </summary>
[Collection("ThemeManager")]
public class SizeLayoutPlacementTests
{
    public SizeLayoutPlacementTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class Probe : Control
    {
        public Probe() => Focusable = true;
    }

    private sealed class Row
    {
        public string Name { get; set; } = "";
    }

    private sealed class Money
    {
        public double Amount { get; set; }
    }

    private static DataGrid Grid(DataGridColumn col, int rows = 1)
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(col);
        var data = new List<object>();
        for (int i = 0; i < rows; i++)
            data.Add(new Row { Name = $"r{i}" });
        grid.ItemsSource = data;
        return grid;
    }

    private static RecordingDrawingContext Paint(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    private static void AssertSlotClip(RecordingDrawingContext ctx, Control control)
    {
        Assert.True(control.Width > 0 && control.Height > 0);
        Assert.Contains(
            ctx.Clips,
            c => System.Math.Abs(c.W - control.Width) < 0.5f && System.Math.Abs(c.H - control.Height) < 0.5f
        );
    }

    public static TheoryData<string> HostedKinds => ["grid-cell", "tree-row", "inline-textbox"];

    [Theory]
    [MemberData(nameof(HostedKinds))]
    public void A_hosted_control_with_no_explicit_size_stays_unsized_after_paint(string kind)
    {
        Control control;
        switch (kind)
        {
            case "grid-cell":
            {
                Probe? probe = null;
                var col = new DataGridColumn { Header = "P" }.WithCellControl(_ => probe = new Probe());
                var grid = Grid(col);
                var ctx = Paint(grid);
                grid.RouteMouseMoveForTest(20, grid.HeaderHeight + grid.RowHeight / 2);
                control = probe!;
                AssertSlotClip(ctx, control);
                break;
            }
            case "tree-row":
            {
                var probe = new Probe();
                var tree = new TreeView { Width = 200, Height = 200 };
                tree.Nodes.Add(new TreeNode { Text = "n", HostedContent = probe });
                tree.RefreshNodes();
                tree.IsVisualNode = true;
                tree.ArrangeOverride(new Rectangle(0, 0, 200, 200));
                var ctx = new RecordingDrawingContext();
                VisualTreeRenderer.Render(tree, ctx, 200, 200);
                int y = tree.ItemHeight / 2 + 1;
                tree.OnMouseDown(MouseButton.Left, 150, y);
                tree.OnMouseUp(MouseButton.Left, 150, y);
                control = probe;
                AssertSlotClip(ctx, control);
                break;
            }
            default:
            {
                var owner = new Panel { Width = 300, Height = 200 };
                owner.OwnerWindow = new Window(); // never shown: FocusTextEditor's arrange runs, no EDIT is created
                var host = new InlineEditorHost(owner);
                var editor = new TextBox();
                var cell = new Rectangle(10, 20, 120, 30);
                host.Open(editor, cell);
                var ctx = new RecordingDrawingContext();
                host.Paint(ctx);
                _ = host.HitTest(cell.X + 5, cell.Y + 3);
                control = editor;
                Assert.Equal(host.EditorRect.Width, editor.Width);
                Assert.Equal(host.EditorRect.Height, editor.Height);
                break;
            }
        }

        Assert.False(control.HasExplicitWidth);
        Assert.False(control.HasExplicitHeight);
    }

    /// <summary>
    /// An interactive probe (the grid routes presses to focusable hosted controls only) that fills its content in
    /// <see cref="Marker"/>, so the recording shows where it was painted, and records the presses it receives in its
    /// own coordinates.
    /// </summary>
    private sealed class PressProbe : Control
    {
        public static readonly Color Marker = Color.FromArgb(255, 1, 2, 3);

        public PressProbe() => Focusable = true;

        public List<(int X, int Y)> Presses { get; } = [];

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Marker);

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            Presses.Add((x, y));
        }
    }

    public static TheoryData<string> PressedKinds => ["cell", "header"];

    /// <summary>
    /// UX-3: a hosted control hit-tests where it paints. A press at the centre of the slot the grid painted it in
    /// reaches it, at the point of that slot.
    /// </summary>
    [Theory]
    [MemberData(nameof(PressedKinds))]
    public void A_hosted_control_takes_the_press_where_it_is_painted(string kind)
    {
        var probe = kind == "cell" ? null : new PressProbe { Width = 40, Height = 16 };
        PressProbe? cellProbe = null;
        var col = new DataGridColumn
        {
            Header = "P",
            Width = 120,
            HeaderAlignment = DataGridColumnAlignment.Center,
        };
        col = kind == "cell" ? col.WithCellControl(_ => cellProbe = new PressProbe()) : col.WithHeaderControl(probe!);
        var grid = Grid(col);

        var ctx = Paint(grid);
        var target = probe ?? cellProbe!;
        var slot = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == PressProbe.Marker);
        Assert.Equal((target.Width, target.Height), ((int)slot.W, (int)slot.H));
        int x = (int)(slot.X + slot.W / 2);
        int y = (int)(slot.Y + slot.H / 2);
        Assert.Equal(kind == "header", y < grid.HeaderHeight);

        grid.RouteLeftClickForTest(x, y);

        var press = Assert.Single(target.Presses);
        Assert.InRange(press.X, 0, target.Width - 1);
        Assert.InRange(press.Y, 0, target.Height - 1);
        Assert.InRange(press.X, x - (int)slot.X - 1, x - (int)slot.X + 1);
        Assert.InRange(press.Y, y - (int)slot.Y - 1, y - (int)slot.Y + 1);
    }

    [Fact]
    public void A_hosted_control_with_an_explicit_size_keeps_it()
    {
        Probe? probe = null;
        var col = new DataGridColumn { Header = "P", Width = 200 }.WithCellControl(_ =>
            probe = new Probe { Width = 40, Height = 20 }
        );
        var grid = Grid(col);
        var ctx = Paint(grid);

        Assert.Equal(40, probe!.Width);
        Assert.Equal(20, probe.Height);
        Assert.True(probe.HasExplicitWidth);
        Assert.True(probe.HasExplicitHeight);

        // Centred in the slot: the slot clip pushed for the cell is wider and taller than the control, and the
        // probe's paint origin sits half the difference inside it.
        var slot = ctx.Clips.First(c => c.Y >= grid.HeaderHeight && System.Math.Abs(c.H - grid.RowHeight) < 2f);
        Assert.True(slot.W > 40 && slot.H > 20);

        grid.RouteMouseMoveForTest((int)slot.X + 1, (int)slot.Y + 1);
        Assert.Equal(40, probe.Width);
        Assert.Equal(20, probe.Height);
        Assert.True(probe.HasExplicitWidth);
    }

    [Fact]
    public void The_number_editor_and_the_find_bar_are_not_marked_explicit()
    {
        var window = new Window();
        var rows = new List<Money>
        {
            new() { Amount = 10 },
            new() { Amount = 20 },
        };
        var grid = new DataGrid();
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Amount",
                Flex = 1,
                Editor = EditorKind.Number,
                IsReadOnly = false,
                ValueGetter = o => ((Money)o!).Amount.ToString("F2", CultureInfo.InvariantCulture),
                GetEditValue = o => o is Money m ? (object?)m.Amount : null,
                SetValue = (o, v) => ((Money)o!).Amount = (double)v!,
            }
        );
        grid.ItemsSource = rows;
        window.Add(grid);
        window.ArrangeForHostTest(960, 640);

        grid.BeginEditForTest(0, 0);

        var editor = grid.NumberEditorForTest;
        Assert.NotNull(editor);
        var rect = grid.EditorHostForTest!.EditorRect;
        Assert.Equal(rect.Width, editor!.Width);
        Assert.Equal(rect.Height, editor.Height);
        Assert.False(editor.HasExplicitWidth);
        Assert.False(editor.HasExplicitHeight);

        var cd = new CodeDisplay
        {
            Code = "abc",
            Width = 600,
            Height = 400,
        };
        cd.ShowFindBar();
        cd.TickFrameForTest(10_000f);
        cd.LayoutForTest();
        VisualTreeRenderer.Render(cd, new RecordingDrawingContext(), 600, 400);

        var bar = cd.FindBarForTest!;
        var barRect = cd.FindBarRectForTest;
        Assert.True(barRect.Width > 0 && barRect.Height > 0);
        Assert.Equal(barRect.Width, bar.Width);
        Assert.Equal(barRect.Height, bar.Height);
        Assert.False(bar.HasExplicitWidth);
        Assert.False(bar.HasExplicitHeight);
    }

    // Measured at the base (7c7e16a, before this task's edit): a centred CheckBox in a 120px header cell.
    private const int HeaderBoxWidth = 18;
    private const int HeaderBoxHeight = 18;
    private const float HeaderGlyphX = 52f;
    private const float HeaderGlyphY = 10f;

    [Fact]
    public void A_centred_header_control_keeps_todays_fit()
    {
        var box = new CheckBox();
        var col = new DataGridColumn
        {
            Header = "Sel",
            Width = 120,
            HeaderAlignment = DataGridColumnAlignment.Center,
        }.WithHeaderControl(box);
        var grid = Grid(col);

        for (int paint = 0; paint < 2; paint++)
        {
            var ctx = Paint(grid);
            var glyph = ctx.Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y < grid.HeaderHeight);
            Assert.Equal((HeaderBoxWidth, HeaderBoxHeight), (box.Width, box.Height));
            Assert.Equal((HeaderGlyphX, HeaderGlyphY), (glyph.X, glyph.Y));
            Assert.True(box.HasExplicitWidth);
        }

        grid.RouteMouseMoveForTest(60, grid.HeaderHeight / 2);
        Assert.Equal((HeaderBoxWidth, HeaderBoxHeight), (box.Width, box.Height));
        Assert.True(box.HasExplicitWidth);
    }

    private static string Bounds(Control c) => $"{c.X},{c.Y},{c.Width},{c.Height}";

    private static (Window Window, NodeGraph Graph, GraphNode Node, GraphEdge Edge) ChromeGraph()
    {
        var window = new Window();
        var graph = new NodeGraph();
        graph.Options.Chrome.ShowMinimap = true;
        graph.Options.Chrome.ShowZoomControls = true;
        var a = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Width = 80f,
            Height = 40f,
            Label = "Alpha",
            LabelEditable = true,
            Toolbar = [new MenuItem { Text = "Go" }],
        };
        var b = new GraphNode
        {
            Id = "b",
            X = 400f,
            Y = 300f,
            Width = 80f,
            Height = 40f,
        };
        graph.Nodes.Add(a);
        graph.Nodes.Add(b);
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            Toolbar = [new MenuItem { Text = "Cut" }],
        };
        graph.Edges.Add(edge);
        window.Add(graph);
        window.ArrangeForHostTest(960, 640);
        return (window, graph, a, edge);
    }

    // Measured at the base (c91de6e, before this task's edit), "X,Y,W,H" per target.
    private const string ChromeBoundsAtBase =
        "0,0,180,120 | 0,0,960,640 | 108,60,64,32 | 258,180,64,32 | 100,100,80,40 | 0,0,32,32 | 36,0,32,32 | 72,0,32,32 | "
        + "108,0,32,32 | 144,0,32,32 | 180,0,32,32 | 216,0,32,32 | 252,0,32,32 | 288,0,32,32 | 324,0,32,32 | 360,0,32,32";

    [Fact]
    public void NodeGraph_chrome_is_placed_without_being_marked_explicit()
    {
        var (_, graph, node, edge) = ChromeGraph();
        graph.SelectNode(node);
        graph.SelectEdge(edge, additive: true);
        graph.BeginLabelEdit(node);

        var minimap = graph.MinimapForTests!;
        var overlay = graph.OverlayForTests;
        var zoomItems = graph.ZoomControlsForTests!.ItemsForTests;
        var nodeToolbar = graph.ToolbarForTests(node)!;
        var edgeToolbar = graph.EdgeToolbarForTests(edge)!;
        var editor = graph.LabelEditorForTests!;

        var placed = new List<Control> { overlay, nodeToolbar, edgeToolbar, editor };
        Assert.All(placed, c => Assert.False(c.HasExplicitWidth, c.GetType().Name));
        Assert.All(placed, c => Assert.False(c.HasExplicitHeight, c.GetType().Name));
        // The minimap's constructor sizes it (amendment A4); placement no longer overwrites that.
        Assert.True(minimap.HasExplicitWidth);
        Assert.True(minimap.HasExplicitHeight);
        // The zoom grid keeps its cells authored (K2): a Toggle caps its arrange at its natural size unless explicit.
        Assert.All(zoomItems, c => Assert.True(c.HasExplicitWidth && c.HasExplicitHeight, c.GetType().Name));

        var all = new List<Control> { minimap, overlay, nodeToolbar, edgeToolbar, editor };
        all.AddRange(zoomItems);
        Assert.Equal(ChromeBoundsAtBase, string.Join(" | ", all.Select(Bounds)));
    }

    // Measured at the base (c91de6e): the node label editor at zoom 1, at zoom 2, and at zoom 2 panned by (50, 30).
    private const string EditorBoundsAtBase = "100,100,80,40 | 200,200,160,80 | 250,230,160,80";

    [Fact]
    public void The_label_editor_follows_zoom_and_pan()
    {
        var (_, graph, node, _) = ChromeGraph();
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;

        var states = new List<string> { Bounds(editor) };
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));
        states.Add(Bounds(editor));
        graph.SetViewport(new GraphViewport(50f, 30f, 2f));
        states.Add(Bounds(editor));

        Assert.Equal(EditorBoundsAtBase, string.Join(" | ", states));
    }

    /// <summary>
    /// The positive control: one changed <c>Width</c> on an attached sibling records its host. The counters are
    /// zeroed and the set emptied afterwards.
    /// </summary>
    private static void PositiveControl(PendingHostLayout.TestScope scope, Control attachedSibling)
    {
        attachedSibling.Width = attachedSibling.Width == 37 ? 38 : 37;
        Assert.Equal(1, PendingHostLayout.CountersForTest.Recorded);
        PendingHostLayout.ResetCountersForTest();
        scope.Flush();
        PendingHostLayout.ResetCountersForTest();
    }

    private static DataGridColumn EditableText() =>
        new()
        {
            Header = "Name",
            Width = 120,
            Editor = EditorKind.Text,
            IsReadOnly = false,
            ValueGetter = o => ((Row)o!).Name,
            GetEditValue = o => ((Row)o!).Name,
            SetValue = (o, v) => ((Row)o!).Name = (string)v!,
        };

    public static TheoryData<string> PaintedHosts => ["grid", "tree", "code-find-bar"];

    [Theory]
    [MemberData(nameof(PaintedHosts))]
    public void Painting_and_hit_testing_hosts_requests_nothing(string kind)
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        var window = new Window();
        var sibling = new Panel();
        window.Add(sibling);
        Action paint;
        Action<int> hitTest;
        switch (kind)
        {
            case "grid":
            {
                var cell = new DataGridColumn { Header = "P", Width = 120 }.WithCellControl(_ => new Probe());
                var header = new DataGridColumn
                {
                    Header = "Sel",
                    Width = 120,
                    HeaderAlignment = DataGridColumnAlignment.Center,
                }.WithHeaderControl(new CheckBox());
                var grid = new DataGrid();
                grid.Columns.Add(cell);
                grid.Columns.Add(header);
                grid.ItemsSource = new List<object>
                {
                    new Row { Name = "a" },
                    new Row { Name = "b" },
                };
                window.Add(grid);
                window.ArrangeForHostTest(960, 640);
                paint = () => grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, 298, 198));
                hitTest = i =>
                {
                    grid.RouteMouseMoveForTest(20 + i % 200, grid.HeaderHeight + grid.RowHeight / 2);
                    grid.RouteMouseMoveForTest(180, grid.HeaderHeight / 2);
                    _ = HitTestEngine.HitTest(window, 20 + i % 200, grid.HeaderHeight / 2);
                };
                break;
            }
            case "tree":
            {
                var tree = new TreeView();
                for (int i = 0; i < 3; i++)
                    tree.Nodes.Add(new TreeNode { Text = $"n{i}", HostedContent = new Probe() });
                tree.RefreshNodes();
                window.Add(tree);
                window.ArrangeForHostTest(960, 640);
                paint = () => VisualTreeRenderer.Render(tree, new RecordingDrawingContext(), tree.Width, tree.Height);
                hitTest = i =>
                {
                    int y = (i % 3) * tree.ItemHeight + tree.ItemHeight / 2;
                    tree.OnMouseMove(150, y);
                    _ = HitTestEngine.HitTest(window, 150, y);
                };
                break;
            }
            default:
            {
                var cd = new CodeDisplay { Code = "abc\ndef" };
                window.Add(cd);
                window.ArrangeForHostTest(960, 640);
                cd.ShowFindBar();
                cd.TickFrameForTest(10_000f);
                paint = () => VisualTreeRenderer.Render(cd, new RecordingDrawingContext(), cd.Width, cd.Height);
                hitTest = i =>
                {
                    var bar = cd.FindBarRectForTest;
                    cd.RouteMouseMoveForTest(bar.X + 4 + i % 40, bar.Y + bar.Height / 2);
                    _ = HitTestEngine.HitTest(window, bar.X + 4 + i % 40, bar.Y + bar.Height / 2);
                };
                break;
            }
        }

        // The first paint is counted too: it is the one that sizes every hosted control, so a site that went back to
        // the public setter records there (later paints re-assign the same size, which records nothing).
        PositiveControl(scope, sibling);
        using var counter = new PassCounter(window);
        _ = counter.Take();

        for (int i = 0; i < 100; i++)
        {
            paint();
            hitTest(i);
        }

        Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);
        Assert.Equal(0, counter.Take());
    }

    public static TheoryData<string> DropAndPreserveTriggers =>
        [
            "text-edit",
            "number-edit",
            "header-paint",
            "header-hit-test",
            "find-bar-open",
            "zoom-toolbar-layout",
            "graph-resize",
            "node-toolbar-hover",
            "edge-toolbar-select",
            "label-editor-pan-zoom",
        ];

    [Theory]
    [MemberData(nameof(DropAndPreserveTriggers))]
    public void Drop_and_Preserve_methods_request_nothing(string trigger)
    {
        using var scope = PendingHostLayout.InstallTestScheduler();
        Window window;
        Action act;
        switch (trigger)
        {
            case "text-edit":
            case "number-edit":
            {
                window = new Window();
                var grid = new DataGrid();
                if (trigger == "text-edit")
                {
                    grid.Columns.Add(EditableText());
                    grid.ItemsSource = new List<object> { new Row { Name = "a" } };
                }
                else
                {
                    grid.Columns.Add(
                        new DataGridColumn
                        {
                            Header = "Amount",
                            Width = 120,
                            Editor = EditorKind.Number,
                            IsReadOnly = false,
                            ValueGetter = o => ((Money)o!).Amount.ToString("F2", CultureInfo.InvariantCulture),
                            GetEditValue = o => o is Money m ? (object?)m.Amount : null,
                            SetValue = (o, v) => ((Money)o!).Amount = (double)v!,
                        }
                    );
                    grid.ItemsSource = new List<object> { new Money { Amount = 10 } };
                }
                window.Add(grid);
                window.ArrangeForHostTest(960, 640);
                act = () =>
                {
                    grid.BeginEditForTest(0, 0);
                    Assert.True(grid.IsEditingForTest);
                };
                break;
            }
            case "header-paint":
            case "header-hit-test":
            {
                window = new Window();
                var box = new CheckBox();
                var grid = new DataGrid();
                grid.Columns.Add(
                    new DataGridColumn
                    {
                        Header = "Sel",
                        Width = 120,
                        HeaderAlignment = DataGridColumnAlignment.Center,
                    }.WithHeaderControl(box)
                );
                grid.ItemsSource = new List<object> { new Row { Name = "a" } };
                window.Add(grid);
                window.ArrangeForHostTest(960, 640);
                act =
                    trigger == "header-paint"
                        ? () => grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, 298, 198))
                        : () => grid.RouteMouseMoveForTest(60, grid.HeaderHeight / 2);
                break;
            }
            case "find-bar-open":
            {
                window = new Window();
                var cd = new CodeDisplay { Code = "abc" };
                window.Add(cd);
                window.ArrangeForHostTest(960, 640);
                act = () =>
                {
                    cd.ShowFindBar();
                    cd.TickFrameForTest(10_000f);
                    VisualTreeRenderer.Render(cd, new RecordingDrawingContext(), cd.Width, cd.Height);
                    Assert.True(cd.FindBarRectForTest.Width > 0);
                };
                break;
            }
            default:
            {
                var (graphWindow, graph, node, edge) = ChromeGraph();
                window = graphWindow;
                act = trigger switch
                {
                    "zoom-toolbar-layout" => () =>
                    {
                        // A density change gives the cells a new size, so a public-setter assignment would record.
                        int cell = ThemeManager.Current.Cell;
                        ThemeManager.SetDensity(Density.Compact);
                        Assert.NotEqual(cell, ThemeManager.Current.Cell);
                        graph.ZoomControlsForTests!.PerformLayout();
                        Assert.All(
                            graph.ZoomControlsForTests.ItemsForTests,
                            item => Assert.Equal(ThemeManager.Current.Cell, item.Width)
                        );
                    },
                    "graph-resize" => () => window.ArrangeForHostTest(800, 500),
                    "node-toolbar-hover" => () =>
                    {
                        var screen = graph.GraphToScreen(node.X + 10f, node.Y + 10f);
                        graph.UpdateHover((int)screen.X, (int)screen.Y);
                        Assert.NotNull(graph.ToolbarForTests(node));
                    },
                    "edge-toolbar-select" => () =>
                    {
                        graph.SelectEdge(edge);
                        Assert.NotNull(graph.EdgeToolbarForTests(edge));
                    },
                    _ => () =>
                    {
                        graph.BeginLabelEdit(node);
                        graph.SetViewport(new GraphViewport(50f, 30f, 1f));
                        graph.SetViewport(new GraphViewport(50f, 30f, 2f));
                        Assert.NotNull(graph.LabelEditorForTests);
                    },
                };
                break;
            }
        }

        var sibling = new Panel();
        window.Add(sibling);
        window.ArrangeForHostTest(960, 640);
        PositiveControl(scope, sibling);

        act();

        Assert.Equal(0, PendingHostLayout.CountersForTest.Recorded);
    }
}
