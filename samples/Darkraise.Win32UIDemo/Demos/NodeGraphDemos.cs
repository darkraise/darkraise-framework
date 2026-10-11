namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class NodeGraphDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry("Graph fractional grid", IconKind.Grid3x3, FractionalGridDemo);
        foreach (string state in new[] { "Unlocked", "Locked", "Read only", "Narrow" })
            yield return new Entry("Graph toolbar " + state, IconKind.Settings, () => ToolbarDemo(state));
        foreach (var (label, width, height) in new[] { ("Small", 140, 94), ("Medium", 180, 120), ("Large", 260, 174) })
            yield return new Entry("Minimap " + label, IconKind.Map, () => MinimapDemo(width, height));
        yield return new Entry(
            "NodeGraph",
            IconKind.Waypoints,
            // Not wrapped in Page(): that scrolls and sizes to content, and an editor wants the
            // whole area. NodeGraphEditor builds its own header instead.
            NodeGraphEditor.Build
        );

        // Each diagram is the canvas itself: like the editor, it wants the whole area rather than a
        // scrolling Page().
        yield return new Entry("Flowchart", IconKind.Waypoints, () => DiagramDemos.Flowchart());
        yield return new Entry("UML class diagram", IconKind.Waypoints, () => DiagramDemos.UmlClasses());
        yield return new Entry("BPMN process", IconKind.Waypoints, () => DiagramDemos.Bpmn());

        // The n8n preset: icon-sized steps with the name beneath the box, ports always showing.
        yield return new Entry("Workflow", IconKind.Workflow, () => WorkflowDemo.Build());

        // The modder's script canvas configuration: square icon nodes, outside labels, four ports,
        // smooth-step edges in three dashes.
        yield return new Entry("Script canvas", IconKind.Waypoints, () => ScriptCanvasDemo.Build());

        // The layout library on the same canvas: samples, styles, packing toggle and metrics.
        yield return new Entry("Graph layout", IconKind.LayoutGrid, () => LayoutDemo.Build());
    }

    private static readonly string[] AssigneeOptions = ["Ada", "Alan", "Grace", "Linus"];

    private static Control FractionalGridDemo()
    {
        var graph = new NodeGraph { Width = 640, Height = 380 };
        graph.Options.Chrome.Background = GraphBackground.Dots;
        graph.Options.Chrome.GridSpacing = new GraphPoint(37.5f, 37.5f);
        graph.SetViewport(new GraphViewport(7, 13, 0.75f));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "grid",
                Label = "37.5-unit grid at 75%",
                X = 150,
                Y = 75,
                Width = 225,
                Height = 150,
            }
        );
        return Page(
            "Fractional grid",
            "The node corners stay on grid points at fractional zoom. Pan and zoom to inspect the repeated pattern.",
            graph
        );
    }

    private static Control ToolbarDemo(string state)
    {
        var graph = new NodeGraph { Width = state == "Narrow" ? 220 : 580, Height = state == "Narrow" ? 180 : 380 };
        graph.Options.Chrome.ShowZoomControls = true;
        graph.Options.Chrome.ShowMinimap = true;
        graph.Options.Toolbar.ReadOnly = state == "Read only";
        if (state == "Locked")
            graph.Options.Interaction.Interactive = false;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "example",
                X = 160,
                Y = 40,
                Width = 160,
                Height = 80,
            }
        );
        graph.Options.Toolbar.Tidy = () => graph.Nodes["example"]!.SetPosition(160, 40);
        var root = new Panel { Layout = new DockLayout() };
        root.Add(
            Page(
                "Graph toolbar",
                "Zoom, selection, layout and view controls. Locked graphs use an accent toggle; short canvases scroll the toolbar.",
                graph
            )
        );
        var minimap = new CheckBox { Text = "Show minimap", IsChecked = true };
        minimap.CheckedChanged += enabled => graph.Options.Chrome.ShowMinimap = enabled;
        var dialog = new ModalDialog { Title = "Graph settings", Content = minimap };
        var close = new Button { Text = "Close" };
        close.Click += () => dialog.IsOpen = false;
        dialog.Footer = close;
        root.Add(dialog);
        graph.Options.Toolbar.OpenSettings = () =>
        {
            minimap.IsChecked = graph.Options.Chrome.ShowMinimap;
            dialog.IsOpen = true;
        };
        return root;
    }

    private static Control MinimapDemo(int width, int height)
    {
        var root = new Panel { Layout = new DockLayout() };
        var graph = new NodeGraph();
        graph.RegisterNodeType("default", _ => new Panel());
        graph.Options.Chrome.ShowMinimap = true;
        graph.Options.Chrome.ShowZoomControls = true;
        graph.Options.Chrome.MinimapWidth = width;
        graph.Options.Chrome.MinimapHeight = height;
        graph.Options.Chrome.MinimapMarkerInset = 1;
        graph.Options.Chrome.MinimapPosition = GraphPanelPosition.BottomRight;
        graph.Options.Chrome.ZoomControlsPosition = GraphPanelPosition.BottomLeft;
        for (int i = 0; i < 9; i++)
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = "sparse" + i,
                    X = 80 + i % 3 * 130,
                    Y = 50 + i / 3 * 70,
                    Width = 80,
                    Height = 40,
                }
            );
        for (int i = 0; i < 18; i++)
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = "adjacent" + i,
                    X = 600 + i % 6 * 40,
                    Y = 50 + i / 6 * 40,
                    Width = 40,
                    Height = 40,
                }
            );
        for (int i = 0; i < 80; i++)
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = "dense" + i,
                    X = 340 + i % 10 * 3,
                    Y = 390 + i / 10 * 3,
                    Width = 40,
                    Height = 40,
                }
            );
        graph.SelectNode(graph.Nodes["dense0"]!);
        var hint = new Label
        {
            Text = "Sparse, adjacent and overlapping nodes. Drag the minimap's upper-left grip to resize; click to navigate.",
            Wrap = true,
        };
        var section = Section(
            "Minimap",
            """
            graph.Options.Chrome.ShowMinimap = true;
            graph.Options.Chrome.MinimapWidth = 180;
            graph.Options.Chrome.MinimapHeight = 120;
            graph.Options.Chrome.MinimapMarkerInset = 1;
            graph.MinimapResizeCompleted += (width, height) => SaveSize(width, height);
            """,
            hint
        );
        ((DockLayout)root.Layout).SetDockPosition(section, DockPosition.Top);
        root.Add(section);
        root.Add(graph);
        return root;
    }

    private static readonly string[] PriorityOptions = ["Low", "Medium", "High"];

    // The one custom node type: a real TextBox + ComboBox hosted inside a graph node, proving
    // that interactive controls — not just painted labels — work at any zoom level.
    private static Control BuildTaskNodeContent(GraphNode node, Dictionary<string, Label> titles)
    {
        var title = new Label { Text = node.Label ?? "Task", FontWeight = 600 };
        titles[node.Id] = title;

        var nameBox = new TextBox { Placeholder = "Task name", Width = 190 };

        var assignee = new ComboBox { Placeholder = "Assignee", Width = 190 };
        assignee.Items.AddRange(AssigneeOptions);

        var priority = new ComboBox { Placeholder = "Priority", Width = 190 };
        priority.Items.AddRange(PriorityOptions);
        priority.SelectedIndex = 1;

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(title);
        stack.Add(nameBox);
        stack.Add(assignee);
        stack.Add(priority);

        var box = new LPC.Box { Spacing = LPC.Box.BoxPadding.Sm };
        box.Add(stack);

        // Everything that is not itself interactive has to let the press through to the host, or it
        // is swallowed where it lands and the node can never be selected or dragged — the node would
        // only be grabbable on the sliver of border its content does not cover. IsHitTestVisible
        // stops each of these claiming the point but still descends into its children, so the text
        // box and the two dropdowns keep receiving their own input. The framework's default node
        // template does exactly this to its label for the same reason.
        box.IsHitTestVisible = false;
        stack.IsHitTestVisible = false;
        title.IsHitTestVisible = false;

        return box;
    }

    internal static NodeGraph BuildGraph()
    {
        // The custom template renders the name itself, so the graph cannot update it — the built-in
        // template is the only one it owns. Keeping each title by node id lets a rename reach it.
        var taskTitles = new Dictionary<string, Label>();

        // No explicit size: the editor docks the canvas into the remaining area and the layout
        // gives it its bounds.
        var graph = View.NodeGraph()
            .Background(GraphBackground.Dots)
            .NodeType(
                "task",
                node => BuildTaskNodeContent(node, taskTitles),
                [
                    new GraphHandle
                    {
                        Id = "in",
                        Kind = HandleKind.Target,
                        Side = HandleSide.Left,
                    },
                    new GraphHandle
                    {
                        Id = "out",
                        Kind = HandleKind.Source,
                        Side = HandleSide.Right,
                    },
                ]
            )
            .Node(
                new GraphNode
                {
                    Id = "start",
                    Type = "input",
                    Label = "Start",
                    X = 20f,
                    Y = 40f,
                    Width = 120f,
                    Height = 56f,
                }
            )
            .Node(
                new GraphNode
                {
                    Id = "task",
                    Type = "task",
                    Label = "Prepare release",
                    X = 300f,
                    Y = 0f,
                    Width = 230f,
                    Height = 190f,
                }
            )
            .Node(
                new GraphNode
                {
                    Id = "decision",
                    Type = "default",
                    Label = "Review passed?",
                    X = 300f,
                    Y = 260f,
                    Width = 160f,
                    Height = 56f,
                }
            )
            .Node(
                new GraphNode
                {
                    Id = "process",
                    Type = "default",
                    Label = "Publish",
                    X = 640f,
                    Y = 40f,
                    Width = 140f,
                    Height = 56f,
                }
            )
            .Node(
                new GraphNode
                {
                    Id = "end",
                    Type = "output",
                    Label = "End",
                    X = 640f,
                    Y = 260f,
                    Width = 120f,
                    Height = 56f,
                }
            )
            // All five routings, each on a different edge, so every router is visible at once.
            .Edge(
                new GraphEdge
                {
                    Id = "start-task",
                    SourceId = "start",
                    TargetId = "task",
                    Routing = GraphEdgeRouting.Bezier,
                    Label = "begin",
                    MarkerEnd = GraphMarker.ArrowClosed,
                }
            )
            .Edge(
                new GraphEdge
                {
                    Id = "start-decision",
                    SourceId = "start",
                    TargetId = "decision",
                    Routing = GraphEdgeRouting.SimpleBezier,
                    MarkerEnd = GraphMarker.Arrow,
                }
            )
            .Edge(
                new GraphEdge
                {
                    Id = "task-process",
                    SourceId = "task",
                    TargetId = "process",
                    Routing = GraphEdgeRouting.Straight,
                }
            )
            .Edge(
                new GraphEdge
                {
                    Id = "decision-process",
                    SourceId = "decision",
                    TargetId = "process",
                    Routing = GraphEdgeRouting.Step,
                }
            )
            .Edge(
                new GraphEdge
                {
                    Id = "process-end",
                    SourceId = "process",
                    TargetId = "end",
                    Routing = GraphEdgeRouting.SmoothStep,
                }
            )
            .ZoomControls()
            .Minimap()
            .FitOnLoad()
            .Build();

        // Wired after Build() rather than through the initializers above: the command handlers close
        // over this graph instance (Delete/Duplicate act through graph.Nodes/graph.Edges, since
        // GraphNode.Owner is internal), so they need a live reference that only exists post-Build.
        var taskNode = graph.Nodes["task"]!;
        taskNode.Resizable = true;
        taskNode.Toolbar = BuildNodeToolbar(graph);

        var startTaskEdge = graph.Edges["start-task"]!;
        startTaskEdge.Toolbar = BuildEdgeToolbar(graph);

        var legend = new Card { Width = 190 };
        legend.Add(new Label { Text = "Release pipeline", FontWeight = 600 });
        legend.Add(
            new Label
            {
                Text = "Select or hover the \"Prepare release\" node and its first edge for their toolbars.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 150,
            }
        );
        graph.AddPanel(GraphPanelPosition.TopRight, legend);

        graph.NodeLabelChanged += (_, e) =>
        {
            if (taskTitles.TryGetValue(e.Node.Id, out var title))
            {
                title.Text = e.Node.Label ?? "Task";
                title.Invalidate();
            }
        };

        return graph;
    }

    /// <summary>
    /// Duplicate/Mark/Delete for a node. The array is shared across every node that opts into it, so
    /// each command reads the node from its RelayCommand&lt;GraphNode&gt; parameter rather than from a
    /// captured local — the graph itself is the only thing safe to capture, since every node shares it.
    /// </summary>
    internal static MenuItem[] BuildNodeToolbar(NodeGraph graph) =>
        [
            new()
            {
                Icon = IconKind.Copy,
                Text = "Duplicate",
                Command = new RelayCommand<GraphNode>(node => DuplicateNode(graph, node)),
            },
            new()
            {
                Icon = IconKind.Flag,
                Text = "Mark",
                Children =
                {
                    new() { Text = "Reviewed", Command = new RelayCommand<GraphNode>(node => SetStatus(node, "Reviewed")) },
                    new() { Text = "Blocked", Command = new RelayCommand<GraphNode>(node => SetStatus(node, "Blocked")) },
                },
            },
            MenuItem.Separator(),
            new()
            {
                Icon = IconKind.Trash,
                Text = "Delete",
                Variant = SemanticVariant.Destructive,
                Command = new RelayCommand<GraphNode>(node => graph.Nodes.Remove(node)),
            },
            MenuItem.Separator(),
            .. graph.ZOrderItems,
        ];

    /// <summary>Duplicate/Delete for an edge, mirroring <see cref="BuildNodeToolbar"/>.</summary>
    private static MenuItem[] BuildEdgeToolbar(NodeGraph graph) =>
        [
            new()
            {
                Icon = IconKind.Copy,
                Text = "Duplicate",
                Command = new RelayCommand<GraphEdge>(edge => DuplicateEdge(graph, edge)),
            },
            MenuItem.Separator(),
            new()
            {
                Icon = IconKind.Trash,
                Text = "Delete",
                Variant = SemanticVariant.Destructive,
                Command = new RelayCommand<GraphEdge>(edge => graph.Edges.Remove(edge)),
            },
        ];

    private static void DuplicateNode(NodeGraph graph, GraphNode node) =>
        graph.Nodes.Add(
            new GraphNode
            {
                Type = node.Type,
                Label = node.Label,
                X = node.X + 24f,
                Y = node.Y + 24f,
                Width = node.Width,
                Height = node.Height,
                Resizable = node.Resizable,
                Toolbar = node.Toolbar,
            }
        );

    private static void DuplicateEdge(NodeGraph graph, GraphEdge edge) =>
        graph.Edges.Add(
            new GraphEdge
            {
                SourceId = edge.SourceId,
                TargetId = edge.TargetId,
                Routing = edge.Routing,
                Label = edge.Label,
                MarkerStart = edge.MarkerStart,
                MarkerEnd = edge.MarkerEnd,
                Toolbar = edge.Toolbar,
            }
        );

    /// <summary>Replaces a previously-applied status suffix rather than appending endlessly on repeat clicks.</summary>
    private static void SetStatus(GraphNode node, string status)
    {
        var baseLabel = node.Label?.Split(" — ", 2)[0] ?? "Node";
        node.Label = $"{baseLabel} — {status}";
    }

    internal static string FormatZoom(float zoom) => $"Zoom: {zoom * 100f:0}%";
}
