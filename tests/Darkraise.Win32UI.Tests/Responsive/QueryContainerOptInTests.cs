namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class QueryContainerOptInTests
{
    public QueryContainerOptInTests() => ThemeManager.Initialize();

    private sealed class Wrapper : ContainerControl { }

    private static Panel RuledChild()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void PlainWrapperIsNotAQueryContainer()
    {
        Assert.False(new Wrapper().IsQueryContainerForTest());
    }

    [Fact]
    public void OptingInMakesAWrapperResolveItsOwnSubtree()
    {
        var wrapper = new Wrapper
        {
            IsVisualNode = true,
            IsExplicitQueryContainer = true,
            Width = 900,
            Height = 200,
        };
        var leaf = RuledChild();
        wrapper.Add(leaf);

        wrapper.ArrangeOverride(new Rectangle(0, 0, 900, 200));

        Assert.True(leaf.Visible);
        Assert.True(wrapper.IsQueryContainerForTest());
    }

    [Fact]
    public void AnOptedInWrapperUsesItsOwnWidthNotTheAncestors()
    {
        // Outer is wide; the opted-in inner box is narrow. The leaf must follow the INNER width.
        var outer = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        var inner = new Wrapper
        {
            IsVisualNode = true,
            IsExplicitQueryContainer = true,
            Width = 300,
            Height = 100,
        };
        var leaf = RuledChild();
        inner.Add(leaf);
        outer.Add(inner);

        outer.ArrangeOverride(new Rectangle(0, 0, 1200, 400));

        Assert.False(leaf.Visible);
    }

    [Fact]
    public void BuilderAsQueryContainerSetsTheFlag()
    {
        var panel = View.Panel().AsQueryContainer().Build();

        Assert.True(panel.IsExplicitQueryContainer);
    }

    /// <summary>
    /// A Resizable partitions its panels by drag, so a panel's width has no relationship to the page
    /// containing it. The panel content earns the query-container flag on its own arrange, so it
    /// resolves against the dragged width — no special case on Resizable itself is needed, and one
    /// would be wrong, since Resizable's own width is the full splitter, not any single panel's.
    /// </summary>
    [Fact]
    public void ResizablePanelContentResolvesAgainstThePanelWidth()
    {
        var page = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        // An explicit height is required: Resizable.PerformLayout early-returns when its cross axis
        // is zero, and then it never arranges its panels at all.
        var split = new Resizable
        {
            IsVisualNode = true,
            Orientation = Orientation.Horizontal,
            Height = 400,
        };

        var narrowContent = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        var leaf = RuledChild();
        narrowContent.Add(leaf);

        split.AddPanel(narrowContent, 25);
        split.AddPanel(new Panel { IsVisualNode = true }, 75);
        page.Add(split);

        // The page is wide (1200) but the first panel is only ~25% of it — under the 768 threshold.
        page.ArrangeOverride(new Rectangle(0, 0, 1200, 400));

        Assert.False(leaf.Visible);
    }
}
