namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// The configuration the modder's script canvas uses, shown on its own so the framework
/// demonstrates it: 36-px square nodes carrying only an icon, a label painted below them outside
/// the node, four ports (in on the left and top, out on the right and bottom), smooth-step edges
/// with an 8-px corner, and the three dash styles that distinguish link classes.
/// </summary>
internal static class ScriptCanvasDemo
{
    private const float Square = 36f;
    private const float Corner = 8f;

    /// <summary>A square node whose content is the icon; the label is painted below the box, outside
    /// it. Painted explicitly: a shaped node's host draws no chrome and clips nothing, and node
    /// content paints its own surface, exactly as the modder's card does.</summary>
    private sealed class SquareIconContent : ContainerControl
    {
        private readonly Icon _icon;
        private readonly string _label;
        private readonly GraphNode _node;

        public SquareIconContent(GraphNode node, IconKind kind, string label)
        {
            _node = node;
            _icon = new Icon
            {
                Kind = kind,
                IconSize = 16,
                StrokeThickness = 1.6f,
                IsHitTestVisible = false,
            };
            _label = label;
            Add(_icon);
            IsHitTestVisible = false;
        }

        protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

        public override Size MeasureOverride(Size available) => new((int)Square, (int)Square);

        public override void PerformLayout()
        {
            if (Width <= 0 || Height <= 0)
                return;
            _icon.ArrangeOverride(new Rectangle((Width - 16) / 2, (Height - 16) / 2, 16, 16));
        }

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle area)
        {
            // Icon-only follows the same rule as the framework's own templates: no surface, and an
            // outline only while the node is hovered or selected.
            if (_node.ShowBackground)
            {
                ctx.FillRoundedRect(area.X, area.Y, area.Width, area.Height, Tokens.RadiusMd, Tokens.SurfaceRaised);
                ctx.DrawRoundedRect(area.X, area.Y, area.Width, area.Height, Tokens.RadiusMd, Tokens.Primary.Base, 1.5f);
            }
            else if (_node.Selected || _node.Hovered)
                ctx.DrawRoundedRect(
                    area.X,
                    area.Y,
                    area.Width,
                    area.Height,
                    Tokens.RadiusMd,
                    _node.Selected ? Tokens.Primary.Base : Tokens.BorderHover,
                    1.5f
                );
            var (w, h) = ctx.MeasureText(_label, Tokens.FontFamily, Tokens.FontSizeCaption, 0);
            ctx.DrawText(
                _label,
                Tokens.FontFamily,
                Tokens.FontSizeCaption,
                0,
                Tokens.Foreground,
                area.X + ((area.Width - w) / 2f),
                area.Y + area.Height + 4f,
                w + 1,
                h + 1
            );
        }
    }

    public static Control Build()
    {
        // Populated BEFORE the graph is constructed, not after: assigning an options instance
        // replaces the whole configuration, so anything set on the graph first would be discarded by
        // the preset rather than refined by it. Everything the preset deliberately leaves to the app
        // — the backdrop, the link style — is set here, on top of it.
        var options = GraphOptions.RScript();
        options.Chrome.Background = GraphBackground.Dots;
        options.Chrome.ShowMinimap = false;
        options.Chrome.ShowZoomControls = true;
        options.Edges.Routing = GraphEdgeRouting.SmoothStep;
        options.Edges.SpreadStepEdges = true;
        options.Viewport.FitViewOnLoad = true;

        var graph = new NodeGraph { Options = options };
        graph.RegisterNodeType("script", node => new SquareIconContent(node, (IconKind)node.Tag!, node.Label ?? node.Id));

        (string Id, string Label, IconKind Icon, float X, float Y)[] nodes =
        [
            ("op", "Operation", IconKind.Terminal, 40f, 120f),
            ("if", "If", IconKind.GitBranch, 160f, 120f),
            ("dialog", "Dialog", IconKind.MessagesSquare, 280f, 40f),
            ("state", "State", IconKind.Flag, 280f, 200f),
            ("msg", "Message", IconKind.MessageSquare, 400f, 40f),
            ("var", "Var", IconKind.Variable, 160f, 260f),
            ("ether", "Ether", IconKind.Flag, 40f, 200f),
            ("op2", "Operation", IconKind.Terminal, 40f, 40f),
        ];
        foreach (var (id, label, icon, x, y) in nodes)
        {
            var node = new GraphNode
            {
                Id = id,
                Type = "script",
                Label = label,
                Shape = GraphShape.RoundedRectangle,
                X = x,
                Y = y,
                Width = Square,
                Height = Square,
                Tag = icon,
            };
            node.Handles.Add(
                new GraphHandle
                {
                    Id = "in-left",
                    Kind = HandleKind.Target,
                    Side = HandleSide.Left,
                }
            );
            node.Handles.Add(
                new GraphHandle
                {
                    Id = "in-top",
                    Kind = HandleKind.Target,
                    Side = HandleSide.Top,
                }
            );
            node.Handles.Add(
                new GraphHandle
                {
                    Id = "out-right",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Right,
                }
            );
            node.Handles.Add(
                new GraphHandle
                {
                    Id = "out-bottom",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Bottom,
                }
            );
            graph.Nodes.Add(node);
        }

        // Code flow solid, dialogue dashed, a state transition dotted — the modder's link classes.
        graph.Edges.Add(Edge("e1", "op", "if", "out-right", "in-left", GraphDash.Solid));
        graph.Edges.Add(Edge("e2", "if", "dialog", "out-right", "in-left", GraphDash.Dashed));
        graph.Edges.Add(Edge("e3", "if", "state", "out-bottom", "in-top", GraphDash.Dotted));
        graph.Edges.Add(Edge("e4", "dialog", "msg", "out-right", "in-left", GraphDash.Dashed));
        graph.Edges.Add(Edge("e5", "var", "if", "out-right", "in-top", GraphDash.Solid));
        graph.Edges.Add(Edge("e6", "ether", "if", "out-right", "in-left", GraphDash.Solid));
        graph.Edges.Add(Edge("e7", "op2", "if", "out-right", "in-left", GraphDash.Solid));

        var background = new CheckBox { Text = "Background", IsChecked = true };
        background.CheckedChanged += on =>
        {
            foreach (var node in graph.Nodes)
                node.ShowBackground = on;
        };

        var ports = new CheckBox { Text = "Ports always" };
        ports.CheckedChanged += on =>
            graph.Options.Nodes.HandleVisibility = on ? GraphHandleVisibility.Always : GraphHandleVisibility.OnHover;

        var spread = new CheckBox { Text = "Spread steps", IsChecked = true };
        spread.CheckedChanged += on => graph.Options.Edges.SpreadStepEdges = on;

        var header = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        header.Add(
            new Label
            {
                Text = "Script canvas",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        header.Add(new Divider { Orientation = Orientation.Vertical });
        header.Add(background);
        header.Add(ports);
        header.Add(spread);

        // Inside a Box, as the layout page does: a bare Inline docked at the top takes the whole
        // height in this shell and the canvas gets none.
        var top = new LPC.Box { Spacing = LPC.Box.BoxPadding.Sm };
        top.Add(header);

        return View.DockPanel().Dock(top, DockPosition.Top).Fill(graph).Build();
    }

    private static GraphEdge Edge(string id, string source, string target, string from, string to, GraphDash dash) =>
        new()
        {
            Id = id,
            SourceId = source,
            TargetId = target,
            SourceHandleId = from,
            TargetHandleId = to,
            Routing = GraphEdgeRouting.SmoothStep,
            CornerRadius = Corner,
            Dash = dash,
            MarkerEnd = GraphMarker.Arrow,
        };
}
