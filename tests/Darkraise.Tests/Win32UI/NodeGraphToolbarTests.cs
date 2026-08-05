namespace Darkraise.Tests.Win32UI;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphToolbarTests
{
    public NodeGraphToolbarTests() => ThemeManager.Initialize();

    private static void Click(Button button) => button.Command!.Execute(button.CommandParameter);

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
}
