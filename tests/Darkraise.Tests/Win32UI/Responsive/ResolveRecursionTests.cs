namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ResolveRecursionTests
{
    public ResolveRecursionTests() => ThemeManager.Initialize();

    /// <summary>A wrapper that is NOT a query container — the Card shape.</summary>
    private sealed class PassThroughWrapper : ContainerControl
    {
        protected internal override bool IsQueryContainer => false;
    }

    /// <summary>A container that owns its own subtree — the nested-Panel shape.</summary>
    private sealed class OwnQueryContainer : ContainerControl
    {
        protected internal override bool IsQueryContainer => true;
    }

    private sealed class Host : ContainerControl
    {
        public void Resolve(int width) => ResolveResponsive(width);
    }

    private static Panel RuledPanel()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void DirectChildResolves()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(900);

        Assert.True(child.Visible);
    }

    [Fact]
    public void ResolutionDescendsThroughNonQueryWrapper()
    {
        var host = new Host { IsVisualNode = true };
        var wrapper = new PassThroughWrapper();
        var grandchild = RuledPanel();
        wrapper.Add(grandchild);
        host.Add(wrapper);

        host.Resolve(900);

        Assert.True(grandchild.Visible);
    }

    [Fact]
    public void ResolutionDescendsThroughTwoNestedWrappers()
    {
        var host = new Host { IsVisualNode = true };
        var outer = new PassThroughWrapper();
        var inner = new PassThroughWrapper();
        var leaf = RuledPanel();
        inner.Add(leaf);
        outer.Add(inner);
        host.Add(outer);

        host.Resolve(900);

        Assert.True(leaf.Visible);
    }

    [Fact]
    public void ResolutionStopsAtNestedQueryContainer()
    {
        var host = new Host { IsVisualNode = true };
        var owned = new OwnQueryContainer();
        var leaf = RuledPanel();
        owned.Add(leaf);
        host.Add(owned);

        host.Resolve(900);

        // The nested query container owns its subtree and has not run yet.
        Assert.False(leaf.Visible);
    }

    [Fact]
    public void InvisibleChildrenAreStillResolved()
    {
        var host = new Host { IsVisualNode = true };
        var hidden = new Panel { IsVisualNode = true, Visible = true };
        hidden.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        hidden.Visible = false;
        host.Add(hidden);

        host.Resolve(900);

        Assert.True(hidden.Visible);
    }

    [Fact]
    public void ResolutionUnwindsTheSuppressionScope()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(900);

        Assert.True(child.Visible);
        Assert.False(Control.IsResolvingResponsive);
    }

    [Fact]
    public void ZeroWidthDoesNotResolve()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(0);

        Assert.False(child.Visible);
    }
}
