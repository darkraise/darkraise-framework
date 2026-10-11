namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ContainerControlOrderTests
{
    public ContainerControlOrderTests() => ThemeManager.Initialize();

    private static (StackPanel Parent, Label A, Label B, Label C) Three()
    {
        var parent = new StackPanel { IsVisualNode = true };
        var a = new Label { Text = "a" };
        var b = new Label { Text = "b" };
        var c = new Label { Text = "c" };
        parent.Add(a);
        parent.Add(b);
        parent.Add(c);
        return (parent, a, b, c);
    }

    [Fact]
    public void ReorderChildrenAppliesTheGivenOrder()
    {
        var (parent, a, b, c) = Three();
        parent.ReorderChildren(new Control[] { c, a, b });
        Assert.Equal(new Control[] { c, a, b }, parent.Children);
        Assert.All(parent.Children, child => Assert.Same(parent, child.Parent));
    }

    [Fact]
    public void ReorderChildrenRejectsAMissingChild()
    {
        var (parent, a, b, _) = Three();
        Assert.Throws<ArgumentException>(() => parent.ReorderChildren(new Control[] { a, b }));
    }

    [Fact]
    public void ReorderChildrenRejectsAStranger()
    {
        var (parent, a, b, _) = Three();
        Assert.Throws<ArgumentException>(() => parent.ReorderChildren(new Control[] { a, b, new Label() }));
    }

    [Fact]
    public void ReorderChildrenRejectsADuplicate()
    {
        var (parent, a, b, _) = Three();
        Assert.Throws<ArgumentException>(() => parent.ReorderChildren(new Control[] { a, b, b }));
    }
}
