namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphVisualBoundsTests
{
    public NodeGraphVisualBoundsTests() => ThemeManager.Initialize();

    [Fact]
    public void ACaptionIsOutsideTheFootprintAndInsideTheVisualBounds()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        var visual = graph.VisualBounds(node);
        var caption = graph.CaptionRect(node);

        Assert.True(caption.Y > node.EffectiveHeight);
        Assert.True(visual.Bottom >= node.Y + caption.Y + caption.Height - 0.01f);
        Assert.True(visual.Height > node.EffectiveHeight);
    }

    [Fact]
    public void AReservedCaptionAddsNothingBecauseTheFootprintAlreadyHoldsIt()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        graph.Options.Nodes.LabelInFootprint = true;

        var visual = graph.VisualBounds(node);

        Assert.Equal(node.EffectiveHeight, visual.Height, 3);
        Assert.Equal(node.EffectiveWidth, visual.Width, 3);
    }

    [Fact]
    public void ANodeWithItsNameInsideHasNoSecondRectangleAtAll()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (node, _) = NodeGraphPaddingTests.Card(graph);
        var visual = graph.VisualBounds(node);

        Assert.Equal(node.X, visual.X, 3);
        Assert.Equal(node.Y, visual.Y, 3);
        Assert.Equal(node.EffectiveWidth, visual.Width, 3);
        Assert.Equal(node.EffectiveHeight, visual.Height, 3);
    }

    [Fact]
    public void FitViewFramesTheCaptionRatherThanClippingIt()
    {
        // BelowCard's default node collapses to a footprint of a few padding-units square (its
        // label is displaced outside), so an un-sized fixture zooms to MaxZoom regardless of the
        // caption and leaves hundreds of pixels of slack either way — the fit has to be genuinely
        // content-limited, not clamp-limited, for the caption to be the thing that decides it.
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        node.Width = 300f;
        node.Height = 300f;

        graph.FitView();

        var visual = graph.VisualBounds(node);

        // The caption is a fixed 22 graph units (ShapeMath.LabelStripGap + LabelStripHeight) below
        // the box regardless of the box's own height, so at this width the taller, caption-inclusive
        // bounds bind a DIFFERENT zoom than the footprint alone would: 480 / 300 = 1.6 versus
        // 480 / 322 ~= 1.49. A fit that dropped the caption would land on the wrong one.
        float padding = new FitViewOptions().Padding;
        float expectedZoom = MathF.Min(
            graph.Width * (1f - 2f * padding) / visual.Width,
            graph.Height * (1f - 2f * padding) / visual.Height
        );
        Assert.Equal(expectedZoom, graph.Viewport.Zoom, 3);

        // FitView always centres whatever rectangle it fit on the canvas centre, so this only holds
        // if the rectangle it fit was the visual bounds: a fit centred on the (higher, since the
        // caption is dropped) footprint instead would leave the visual centre off-centre here.
        var centre = graph.GraphToScreen(visual.X + visual.Width / 2f, visual.Y + visual.Height / 2f);
        Assert.Equal(graph.Width / 2f, centre.X, 1);
        Assert.Equal(graph.Height / 2f, centre.Y, 1);
    }

    [Fact]
    public void HoverAndTheContextMenuFindANodeByItsCaption()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        var caption = graph.CaptionRect(node);
        var point = graph.GraphToScreen(node.X + caption.X + caption.Width / 2f, node.Y + caption.Y + caption.Height / 2f);

        Assert.Same(node, graph.NodeAtForTests(point.X, point.Y));
    }

    [Fact]
    public void AMarqueeThatOnlyTouchesTheCaptionStillSelectsTheNode()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        var caption = graph.CaptionRect(node);
        float y = node.Y + caption.Y + caption.Height / 2f;

        var topLeft = graph.GraphToScreen(node.X - 10f, y - 2f);
        var bottomRight = graph.GraphToScreen(node.X - 10f + node.EffectiveWidth + 20f, y - 2f + 4f);

        graph.BeginMarqueeForTests((int)topLeft.X, (int)topLeft.Y);
        graph.OnMouseMove((int)bottomRight.X, (int)bottomRight.Y);
        graph.OnMouseUp(MouseButton.Left, (int)bottomRight.X, (int)bottomRight.Y);

        Assert.Contains(node, graph.SelectedNodes);
    }

    [Fact]
    public void TheMinimapDrawsTheCaptionedNodeAtItsVisibleSize()
    {
        // Explicit box chosen so the caption's fixed 22-unit strip flips WHICH AXIS binds the
        // minimap's fit — width for the 310x200 footprint, height once the caption widens it to
        // 310x222 — rather than merely changing the scale on an axis that already binds. Picking a
        // size where both bind on height (as the FitView fixture above does) would make the drawn
        // height equal the minimap's available height by construction regardless of which
        // rectangle produced it, since height*[.] = available height whenever height is the
        // binding axis; the axis has to flip for the drawn size to actually reveal which rectangle
        // the fit used.
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        node.Width = 310f;
        node.Height = 200f;
        graph.Options.Chrome.ShowMinimap = true;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var minimap = graph.MinimapForTests!;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        // The minimap's own X/Y are always (0, 0): GraphPanel.PerformLayout arranges its content at
        // the panel's local origin and carries the actual on-screen offset itself, so isolating the
        // minimap's screen region means reading its wrapping panel, not the minimap control.
        var panel = graph.Panels.Single(p => ReferenceEquals(p.Content, minimap));
        bool Inside(RecordingDrawingContext.RecordedRect r) =>
            r.X >= panel.X && r.Y >= panel.Y && r.X + r.W <= panel.X + panel.Width && r.Y + r.H <= panel.Y + panel.Height;
        // The resize grip's dots share the marker's muted colour, so the marker is the muted fill
        // that is NOT one of them; excluding the grip's own rectangle keeps the search on geometry
        // rather than on a colour the theme is free to reuse.
        var grip = minimap.ResizeGripForTests;
        bool InGrip(RecordingDrawingContext.RecordedRect r) =>
            r.X >= panel.X + grip.X
            && r.Y >= panel.Y + grip.Y
            && r.X + r.W <= panel.X + grip.X + grip.Width
            && r.Y + r.H <= panel.Y + grip.Y + grip.Height;
        var drawn = Assert.Single(
            ctx.Rects,
            r => Inside(r) && !InGrip(r) && r.Op == "FillRectangle" && r.Color == ThemeManager.Current.ForegroundMuted
        );

        // Re-derives RecomputeScale's own formula from the graph's actual visual bounds rather than
        // calling back into the minimap: GraphToMinimap would recompute the scale through the very
        // code under test, so a wrong fit would grade its own drawn rectangle as correct.
        var bounds = graph.VisualBounds(node);
        // Read from GraphMinimap rather than restated here: a mirrored constant is a test that
        // silently stops testing what it names the day the original moves.
        const float contentInset = GraphMinimap.ContentInset;
        const float fitPadding = GraphMinimap.FitPadding;
        float availableW = (minimap.Width - 2f * contentInset) * (1f - 2f * fitPadding);
        float availableH = (minimap.Height - 2f * contentInset) * (1f - 2f * fitPadding);
        float expectedScale = MathF.Min(availableW / bounds.Width, availableH / bounds.Height);

        // The marker keeps its centre but loses the separation inset on each side, so the drawn
        // height is the fitted height minus both insets.
        float inset = graph.Options.Chrome.MinimapMarkerInset;
        Assert.Equal(bounds.Height * expectedScale - 2f * inset, drawn.H, 1);
    }

    [Fact]
    public void ANodeToolbarClearsAnAboveCaptionInsteadOfLandingOnIt()
    {
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        node.Style.LabelPlacement = LabelPlacement.Above;
        node.Toolbar = [new MenuItem { Text = "Open" }];
        graph.SelectNode(node);

        var toolbar = graph.ToolbarForTests(node)!;
        var captionTop = graph.GraphToScreen(node.X, node.Y + graph.CaptionRect(node).Y);

        Assert.True(
            toolbar.Y + toolbar.Height <= captionTop.Y,
            $"toolbar bottom {toolbar.Y + toolbar.Height} should clear the caption top {captionTop.Y}"
        );
    }
}
