namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="GraphOptions.N8n"/> on a workflow: every step is a square carrying one icon, its name
/// reads beneath the box rather than inside it, the ports stay visible so the next link is always
/// one drag away, and the links curve. The name is painted by the GRAPH, not by the node content —
/// that is what the preset's Below placement buys, and it is why the boxes stay square whatever
/// their names are.
/// </summary>
internal static class WorkflowDemo
{
    private const int IconBox = 40;

    /// <summary>The square a step's icon sits in. The name is the graph's business, not this control's.</summary>
    private sealed class StepIcon : ContainerControl
    {
        private readonly Icon _icon;

        public StepIcon(IconKind kind)
        {
            _icon = new Icon
            {
                Kind = kind,
                IconSize = 20,
                StrokeThickness = 1.6f,
                IsHitTestVisible = false,
            };
            Add(_icon);

            // Display-only content must let the press through, or the node is grabbable only on the
            // sliver of box its content does not cover.
            IsHitTestVisible = false;
        }

        public override Size MeasureOverride(Size available) => new(IconBox, IconBox);

        public override void PerformLayout()
        {
            if (Width <= 0 || Height <= 0)
                return;
            _icon.ArrangeOverride(new Rectangle((Width - 20) / 2, (Height - 20) / 2, 20, 20));
        }
    }

    private static readonly (string Id, string Label, IconKind Icon, float X, float Y)[] Steps =
    [
        ("trigger", "Schedule", IconKind.Clock, 48f, 176f),
        ("fetch", "HTTP Request", IconKind.Globe, 208f, 176f),
        ("filter", "Filter", IconKind.Filter, 368f, 176f),
        ("transform", "Edit Fields", IconKind.Braces, 528f, 96f),
        ("notify", "Send Email", IconKind.Mail, 528f, 256f),
        ("store", "Postgres", IconKind.Database, 688f, 176f),
    ];

    private static readonly (string Id, string From, string To)[] Links =
    [
        ("l1", "trigger", "fetch"),
        ("l2", "fetch", "filter"),
        ("l3", "filter", "transform"),
        ("l4", "filter", "notify"),
        ("l5", "transform", "store"),
        ("l6", "notify", "store"),
    ];

    public static Control Build()
    {
        var builder = View.NodeGraph(GraphOptions.N8n())
            .Background(GraphBackground.Dots)
            .FitOnLoad()
            .Minimap(false)
            .ZoomControls();

        // A fixed left-in/right-out pair, not left to the preset: GraphPresets deliberately never
        // sets edge attachment or handles, since that is a per-node-type decision the app owns. A
        // step with no registered handle has nothing for a Fixed-attachment edge to resolve, so
        // without this the graph would carry links with no endpoints and paint neither a port nor a
        // line — the exact two things this sample exists to show off.
        builder.NodeType(
            "step",
            node => new StepIcon((IconKind)node.Tag!),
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
        );

        foreach (var (id, label, icon, x, y) in Steps)
            builder.Node(
                new GraphNode
                {
                    Id = id,
                    Type = "step",
                    Label = label,
                    Tag = icon,
                    X = x,
                    Y = y,
                    LabelEditable = true,
                }
            );

        foreach (var (id, from, to) in Links)
            builder.Edge(
                new GraphEdge
                {
                    Id = id,
                    SourceId = from,
                    TargetId = to,
                }.Markers(GraphMarker.None, GraphMarker.ArrowClosed)
            );

        return builder.Build();
    }
}
