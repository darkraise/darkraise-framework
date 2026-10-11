namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// The layout library on one canvas: a sample chooser, a style chooser, an edge-style chooser
/// that also sets the canvas's edge routing, a component-packing toggle, the router's two
/// toggles, an Apply button and the result's metrics with the router's own numbers after them.
/// Samples load scattered (deterministically) so the effect of a layout is visible; every sample
/// uses the default label card so the page exercises measured sizes.
/// </summary>
internal static class LayoutDemo
{
    private static readonly string[] SampleNames =
    [
        "Flow with long edges",
        "Tree",
        "Cycles and fans",
        "Many components",
        "Attachments",
    ];

    private static readonly string[] StyleNames =
    [
        "Hierarchical (left to right)",
        "Hierarchical (top to bottom)",
        "Tree (layered)",
        "Tree (compact)",
        "Organic",
    ];

    private static readonly string[] EdgeStyleNames = ["Orthogonal", "Straight", "Curved"];

    private static readonly Action<NodeGraph>[] Samples = [Flow, Tree, CyclesAndFans, Components, Attachments];

    public static Control Build()
    {
        var graph = new NodeGraph
        {
            Options =
            {
                Chrome =
                {
                    Background = GraphBackground.Dots,
                    ShowMinimap = false,
                    ShowZoomControls = true,
                },
                Viewport = { FitViewOnLoad = true },
                Edges = { SpreadStepEdges = true, RouteAroundObstacles = true },
            },
        };

        var sample = new ComboBox { Width = 200 };
        sample.Items.AddRange(SampleNames);
        sample.SelectedIndex = 0;

        var style = new ComboBox { Width = 220 };
        style.Items.AddRange(StyleNames);
        style.SelectedIndex = 0;

        var edgeStyle = new ComboBox { Width = 140 };
        edgeStyle.Items.AddRange(EdgeStyleNames);
        edgeStyle.SelectedIndex = 0;

        var pack = new CheckBox { Text = "Pack components", IsChecked = true };
        var route = new CheckBox { Text = "Route around obstacles", IsChecked = true };
        var bundle = new CheckBox { Text = "Bundle fan-in", IsChecked = false };
        var metrics = new Label { Text = "", FontSizeKind = FontSize.Sm };
        var apply = new Button
        {
            Text = "Apply layout",
            Icon = IconKind.LayoutGrid,
            Size = ButtonSize.Sm,
            Variant = ButtonVariant.Secondary,
        };

        LayoutEdgeStyle EdgeStyle() =>
            edgeStyle.SelectedIndex switch
            {
                1 => LayoutEdgeStyle.Straight,
                2 => LayoutEdgeStyle.Curved,
                _ => LayoutEdgeStyle.Orthogonal,
            };

        GraphEdgeRouting Routing() =>
            EdgeStyle() switch
            {
                LayoutEdgeStyle.Straight => GraphEdgeRouting.Straight,
                LayoutEdgeStyle.Curved => GraphEdgeRouting.Bezier,
                _ => GraphEdgeRouting.SmoothStep,
            };

        void Restyle()
        {
            var routing = Routing();
            foreach (var edge in graph.Edges)
                edge.Routing = routing;
        }

        void ShowMetrics(LayoutResult? result)
        {
            string text =
                result is null ? ""
                : result.Applied
                    ? $"{result.Metrics.Crossings} crossings · {result.Metrics.StraightCrossings} straight · {result.Metrics.Occlusions} under cards · {result.Metrics.Width:0} × {result.Metrics.Height:0} · edges {result.Metrics.EdgeLength:0} · repaired {result.Metrics.Repaired}"
                : result.Refusal!;
            graph.EnsureEdgesRouted();
            if (graph.LastRoutingMetrics is { } routed)
                text +=
                    $"{(text.Length > 0 ? " · " : "")}drawn: {routed.Searched} searched · {routed.Occluded} occluded · {routed.Crossings} crossings · {routed.Bends} bends · {routed.ElapsedMs} ms";
            metrics.Text = text;
        }

        void Load(int index)
        {
            graph.Edges.Clear();
            graph.Nodes.Clear();
            Samples[Math.Clamp(index, 0, Samples.Length - 1)](graph);
            Restyle();
            ShowMetrics(null);
            graph.FitView();
        }

        void Apply()
        {
            var edges = EdgeStyle();
            IGraphLayout inner = style.SelectedIndex switch
            {
                1 => new HierarchicalLayout
                {
                    Options = new() { Orientation = LayoutOrientation.TopToBottom, EdgeStyle = edges },
                },
                2 => new TreeLayout { Options = new() { EdgeStyle = edges } },
                3 => new TreeLayout
                {
                    Options = new() { Placer = TreePlacer.Compact, EdgeStyle = edges },
                },
                4 => new OrganicLayout { Options = new() { EdgeStyle = edges } },
                _ => new HierarchicalLayout { Options = new() { EdgeStyle = edges } },
            };
            IGraphLayout layout = pack.IsChecked ? new ComponentLayout { Inner = inner } : inner;
            var result = graph.ApplyLayout(layout);
            ShowMetrics(result);
            graph.FitView();
        }

        sample.SelectionChanged += Load;
        edgeStyle.SelectionChanged += _ =>
        {
            Restyle();
            ShowMetrics(null);
        };
        route.CheckedChanged += on =>
        {
            graph.Options.Edges.RouteAroundObstacles = on;
            ShowMetrics(null);
        };
        bundle.CheckedChanged += on =>
        {
            graph.Options.Edges.BundleFanIn = on;
            ShowMetrics(null);
        };
        apply.Click += Apply;
        Load(0);

        // Two rows inside a Box, as the editor page does: a bare Inline docked at the top takes the
        // whole height in this shell, and one row does not fit the width the shell leaves.
        var choosers = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        choosers.Add(
            new Label
            {
                Text = "Graph layout",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        choosers.Add(new Divider { Orientation = Orientation.Vertical });
        choosers.Add(sample);
        choosers.Add(style);
        choosers.Add(edgeStyle);

        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        actions.Add(pack);
        actions.Add(route);
        actions.Add(bundle);
        actions.Add(apply);
        actions.Add(metrics);

        var rows = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        rows.Add(choosers);
        rows.Add(actions);

        var header = new LPC.Box { Spacing = LPC.Box.BoxPadding.Sm };
        header.Add(rows);

        return View.DockPanel().Dock(header, DockPosition.Top).Fill(graph).Build();
    }

    private static void Add(NodeGraph graph, string id, string label, string? parent = null)
    {
        // Deterministic scatter: the layout has something visible to undo.
        int n = graph.Nodes.Count;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = id,
                Label = label,
                X = (n * 173) % 700,
                Y = (n * 97) % 400,
                ParentId = parent,
            }
        );
    }

    private static void Link(NodeGraph graph, string source, string target) =>
        graph.Edges.Add(
            new GraphEdge
            {
                Id = $"{source}->{target}",
                SourceId = source,
                TargetId = target,
                Routing = GraphEdgeRouting.SmoothStep,
                MarkerEnd = GraphMarker.Arrow,
            }
        );

    private static void Flow(NodeGraph graph)
    {
        for (int i = 0; i < 12; i++)
            Add(graph, $"n{i}", $"Step {i}");
        for (int i = 0; i + 1 < 12; i++)
            Link(graph, $"n{i}", $"n{i + 1}");
        Link(graph, "n0", "n5");
        Link(graph, "n2", "n9");
        Link(graph, "n1", "n11");
        Link(graph, "n3", "n7");
        Link(graph, "n6", "n10");
        Link(graph, "n4", "n8");
    }

    private static void Tree(NodeGraph graph)
    {
        Add(graph, "root", "Root");
        string[] branches = ["a", "b", "c"];
        int[] leaves = [2, 3, 1];
        for (int b = 0; b < branches.Length; b++)
        {
            Add(graph, branches[b], $"Branch {branches[b]}");
            Link(graph, "root", branches[b]);
            for (int l = 0; l < leaves[b]; l++)
            {
                Add(graph, $"{branches[b]}{l}", $"Leaf {branches[b]}{l}");
                Link(graph, branches[b], $"{branches[b]}{l}");
            }
        }
    }

    private static void CyclesAndFans(NodeGraph graph)
    {
        for (int s = 0; s < 3; s++)
            Add(graph, $"s{s}", $"Source {s}");
        for (int t = 0; t < 6; t++)
            Add(graph, $"t{t}", $"Target {t}");
        for (int s = 0; s < 3; s++)
        for (int t = 0; t < 6; t++)
            Link(graph, $"s{s}", $"t{t}");
        for (int c = 0; c < 3; c++)
            Add(graph, $"c{c}", $"Cycle {c}");
        Link(graph, "t0", "c0");
        Link(graph, "c0", "c1");
        Link(graph, "c1", "c2");
        Link(graph, "c2", "c0");
    }

    private static void Components(NodeGraph graph)
    {
        int[] lengths = [2, 4, 3, 2, 4];
        for (int c = 0; c < lengths.Length; c++)
        {
            for (int i = 0; i < lengths[c]; i++)
            {
                Add(graph, $"k{c}_{i}", $"K{c}.{i}");
                if (i > 0)
                    Link(graph, $"k{c}_{i - 1}", $"k{c}_{i}");
            }
        }

        for (int i = 0; i < 4; i++)
            Add(graph, $"lone{i}", $"Lone {i}");
    }

    private static void Attachments(NodeGraph graph)
    {
        for (int i = 0; i < 4; i++)
        {
            Add(graph, $"h{i}", $"Host {i}");
            Add(graph, $"h{i}_tag", "tag", parent: $"h{i}");
            var tag = graph.Nodes[$"h{i}_tag"]!;
            var host = graph.Nodes[$"h{i}"]!;
            tag.SetPosition(host.X + host.MeasuredWidth + 8f, host.Y - 12f);
            if (i > 0)
                Link(graph, $"h{i - 1}", $"h{i}");
        }

        Link(graph, "h0_tag", "h2");
    }
}
