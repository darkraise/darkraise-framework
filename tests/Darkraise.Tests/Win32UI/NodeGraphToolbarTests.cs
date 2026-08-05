namespace Darkraise.Tests.Win32UI;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphToolbarTests
{
    public NodeGraphToolbarTests() => ThemeManager.Initialize();

    private static void Click(Button button) => button.Command!.Execute(button.CommandParameter);

    private static NodeGraph TwoNodes()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 400f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    [Fact]
    public void SelectingANodeWithAToolbarMaterialisesIt()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];

        graph.SelectNode(node);

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    [Fact]
    public void DeselectingTearsTheToolbarDown()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.SelectNode(node);

        graph.ClearSelection();

        Assert.Null(graph.ToolbarForTests(node));
    }

    /// <summary>
    /// The trap: tearing down when the pointer leaves the node would destroy the toolbar as the user
    /// reaches for it, and the button would never see its mouse-up. Hovering the toolbar itself keeps
    /// it alive.
    /// </summary>
    [Fact]
    public void HoveringTheToolbarKeepsItAliveAfterLeavingTheNode()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.UpdateHover(140, 120); // over the node
        var toolbar = graph.ToolbarForTests(node)!;

        graph.UpdateHover(toolbar.X + 2, toolbar.Y + 2);

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    [Fact]
    public void ASelectedNodeKeepsItsToolbarRegardlessOfHover()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.SelectNode(node);

        graph.UpdateHover(700, 500); // blank canvas

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    [Fact]
    public void EachItemBecomesAButtonCarryingTheGraphObjectAsItsParameter()
    {
        var node = new GraphNode { Id = "a" };
        GraphNode? received = null;
        var items = new MenuItem[]
        {
            new() { Text = "Go", Command = new RelayCommand<GraphNode>(n => received = n) },
        };

        var toolbar = new GraphObjectToolbar(items, node);
        var button = Assert.IsType<Button>(Assert.Single(toolbar.Children));
        Click(button);

        Assert.Same(node, received);
    }

    [Fact]
    public void SeparatorsBecomeDividers()
    {
        var items = new MenuItem[]
        {
            new() { Text = "A" },
            MenuItem.Separator(),
            new() { Text = "B" },
        };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.Equal(3, toolbar.Children.Count);
        Assert.IsType<Divider>(toolbar.Children[1]);
    }

    [Fact]
    public void DestructiveItemsGetTheDestructiveButtonVariant()
    {
        var items = new MenuItem[]
        {
            new() { Text = "Delete", Variant = SemanticVariant.Destructive },
        };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.Equal(ButtonVariant.Destructive, ((Button)toolbar.Children[0]).Variant);
    }

    [Fact]
    public void DisabledItemsProduceDisabledButtons()
    {
        var items = new MenuItem[]
        {
            new() { Text = "Nope", IsEnabled = false },
        };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.False(((Button)toolbar.Children[0]).Enabled);
    }

    /// <summary>
    /// SemanticVariant.Success has no ButtonVariant equivalent — a future editor might "helpfully"
    /// invent one, but the mapping deliberately falls back to Ghost rather than borrowing a colour
    /// (e.g. Primary) that means something else on a button.
    /// </summary>
    [Fact]
    public void SuccessItemsFallBackToGhostButtonVariant()
    {
        var items = new MenuItem[]
        {
            new() { Text = "Done", Variant = SemanticVariant.Success },
        };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.Equal(ButtonVariant.Ghost, ((Button)toolbar.Children[0]).Variant);
    }

    /// <summary>
    /// A child-bearing item's own Command is typically null (spec 7.4: it opens its Children in a
    /// ContextMenu instead of acting itself), so the button must not be built from item.Command
    /// directly — otherwise a submenu-parent item becomes an inert button with no way to reach its
    /// children.
    /// </summary>
    [Fact]
    public void ChildBearingItemsProduceANonInertButton()
    {
        var parent = new MenuItem { Text = "Parent" };
        parent.Children.Add(new MenuItem { Text = "Child" });
        var items = new MenuItem[] { parent };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.NotNull(((Button)toolbar.Children[0]).Command);
    }

    /// <summary>
    /// The invariant that matters most: the children living on a shared MenuItem[] must never be
    /// mutated to carry a per-node CommandParameter, or one node's identity leaks into every other
    /// node's menu. Exercising the same shared children through two different toolbars (two
    /// different graph objects) and asserting the originals are still untouched afterward is what
    /// actually proves the array stays shared-safe, not just that invoking it once doesn't throw.
    /// </summary>
    [Fact]
    public void ExecutingAChildMenuButtonDoesNotMutateTheSharedChildren()
    {
        var child = new MenuItem { Text = "Child", Command = new RelayCommand<GraphNode>(_ => { }) };
        var parent = new MenuItem { Text = "Parent" };
        parent.Children.Add(child);
        var items = new MenuItem[] { parent };

        var toolbarA = new GraphObjectToolbar(items, new GraphNode { Id = "a" });
        var exceptionA = Record.Exception(() => Click((Button)toolbarA.Children[0]));

        var toolbarB = new GraphObjectToolbar(items, new GraphNode { Id = "b" });
        var exceptionB = Record.Exception(() => Click((Button)toolbarB.Children[0]));

        Assert.Null(exceptionA);
        Assert.Null(exceptionB);
        Assert.Null(child.CommandParameter);
    }

    /// <summary>Regression guard: an item with no Children must still take the plain path — its own
    /// Command and the shared graph object as CommandParameter — exactly as before this fix.</summary>
    [Fact]
    public void ItemsWithoutChildrenStillGetTheSharedCommandAndParameter()
    {
        var command = new RelayCommand<GraphNode>(_ => { });
        var items = new MenuItem[]
        {
            new() { Text = "Solo", Command = command },
        };
        var node = new GraphNode { Id = "a" };

        var toolbar = new GraphObjectToolbar(items, node);
        var button = (Button)toolbar.Children[0];

        Assert.Same(command, button.Command);
        Assert.Same(node, button.CommandParameter);
    }
}
