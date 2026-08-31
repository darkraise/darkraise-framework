namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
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
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        graph.FitView();

        var visual = graph.VisualBounds(node);
        var bottom = graph.GraphToScreen(visual.X, visual.Bottom);

        Assert.True(
            bottom.Y <= graph.Height,
            $"caption bottom at {bottom.Y} should be on screen in a {graph.Height}-high canvas"
        );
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
        var (graph, node) = NodeGraphOutsideLabelTests.BelowCard();
        graph.Options.Chrome.ShowMinimap = true;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        var top = graph.MinimapForTests!.GraphToMinimap(new GraphPoint(node.X, node.Y));
        var bottom = graph.MinimapForTests.GraphToMinimap(new GraphPoint(node.X, graph.VisualBounds(node).Bottom));

        Assert.True(bottom.Y > top.Y);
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
