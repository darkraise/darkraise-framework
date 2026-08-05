namespace Darkraise.Win32UIDemo.Demos;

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
        yield return new Entry(
            "NodeGraph",
            IconKind.Waypoints,
            () => Page("NodeGraph", "Pan, zoom, connect and edit nodes on a canvas.", BuildNodeGraph())
        );
    }

    private static readonly string[] AssigneeOptions = ["Ada", "Alan", "Grace", "Linus"];

    private static readonly string[] PriorityOptions = ["Low", "Medium", "High"];

    // The one custom node type: a real TextBox + ComboBox hosted inside a graph node, proving
    // that interactive controls — not just painted labels — work at any zoom level.
    private static Control BuildTaskNodeContent(GraphNode node)
    {
        var title = new Label { Text = node.Label ?? "Task", FontWeight = 600 };

        var nameBox = new TextBox { Placeholder = "Task name", Width = 190 };

        var assignee = new ComboBox { Placeholder = "Assignee", Width = 190 };
        assignee.Items.AddRange(AssigneeOptions);

        var priority = new ComboBox { Placeholder = "Priority", Width = 190 };
        priority.Items.AddRange(PriorityOptions);
        priority.SelectedIndex = 1;

        var stack = new LPC.Stack { Gap = LPC.StackGap.Sm };
        stack.Add(title);
        stack.Add(nameBox);
        stack.Add(assignee);
        stack.Add(priority);

        var box = new LPC.Box { Spacing = LPC.Box.BoxPadding.Sm };
        box.Add(stack);
        return box;
    }

    private static NodeGraph BuildGraph()
    {
        var graph = View.NodeGraph()
            .Width(900)
            .Height(560)
            .Background(GraphBackground.Dots)
            .NodeType(
                "task",
                BuildTaskNodeContent,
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
            .FitOnLoad()
            .Build();

        return graph;
    }

    private static Control BuildNodeGraph()
    {
        var graph = BuildGraph();

        var zoomStatus = new Label { Text = FormatZoom(graph.Viewport.Zoom), TextColor = ThemeColor.Muted };

        void RefreshZoomStatus() => zoomStatus.Text = FormatZoom(graph.Viewport.Zoom);

        var zoomIn = new Button
        {
            Icon = IconKind.ZoomIn,
            Variant = ButtonVariant.Outline,
            Width = 36,
            Height = 32,
        };
        zoomIn.Click += () =>
        {
            graph.ZoomIn();
            RefreshZoomStatus();
        };

        var zoomOut = new Button
        {
            Icon = IconKind.ZoomOut,
            Variant = ButtonVariant.Outline,
            Width = 36,
            Height = 32,
        };
        zoomOut.Click += () =>
        {
            graph.ZoomOut();
            RefreshZoomStatus();
        };

        var fitView = new Button
        {
            Icon = IconKind.Maximize,
            Variant = ButtonVariant.Outline,
            Width = 36,
            Height = 32,
        };
        fitView.Click += () =>
        {
            graph.FitView();
            RefreshZoomStatus();
        };
        View.Tooltip(zoomIn, "Zoom in");
        View.Tooltip(zoomOut, "Zoom out");
        View.Tooltip(fitView, "Fit view");

        var snap = new CheckBox { Text = "Snap to grid" };
        snap.CheckedChanged += on => graph.SnapToGrid = on;

        var toolbar = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        toolbar.Add(zoomIn);
        toolbar.Add(zoomOut);
        toolbar.Add(fitView);
        toolbar.Add(snap);
        toolbar.Add(zoomStatus);

        var note = new Label
        {
            Text =
                "The \"Prepare release\" node hosts a real TextBox and two ComboBoxes — try zooming to 4x and typing "
                + "in the text field, or opening a dropdown. Drag from a node's edge dot to draw a new connection; "
                + "Shift-drag an empty area for marquee selection; Delete removes the current selection.",
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };

        var column = new LPC.Stack { Gap = LPC.StackGap.Sm };
        column.Add(toolbar);
        column.Add(note);
        column.Add(graph);

        return column;
    }

    private static string FormatZoom(float zoom) => $"Zoom: {zoom * 100f:0}%";
}
