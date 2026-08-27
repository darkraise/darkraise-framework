namespace Darkraise.Tests.Win32UI;

using System.Linq;
using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ResponsiveCoverageTests
{
    public ResponsiveCoverageTests() => ThemeManager.Initialize();

    private static Panel RuledChild()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    private static Panel StackHost() => new() { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };

    [Fact]
    public void WidePanelResolvesItsChild()
    {
        var panel = StackHost();
        var child = RuledChild();
        panel.Add(child);

        panel.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        Assert.True(child.Visible);
    }

    [Fact]
    public void NarrowPanelKeepsChildHidden()
    {
        var panel = StackHost();
        var child = RuledChild();
        panel.Add(child);

        panel.ArrangeOverride(new Rectangle(0, 0, 500, 600));

        Assert.False(child.Visible);
    }

    [Fact]
    public void WideningAfterNarrowRevealsTheChild()
    {
        var panel = StackHost();
        var child = RuledChild();
        panel.Add(child);

        panel.ArrangeOverride(new Rectangle(0, 0, 500, 600));
        Assert.False(child.Visible);

        panel.ArrangeOverride(new Rectangle(0, 0, 900, 600));
        Assert.True(child.Visible);
    }

    /// <summary>
    /// Card re-implements PerformLayout without calling base. If it inherited Panel's query-container
    /// flag without resolving for itself, it would stop an ancestor's recursion on a promise it never
    /// keeps and every rule beneath a Card would silently die.
    /// </summary>
    [Fact]
    public void RulesInsideACardStillResolve()
    {
        var panel = StackHost();
        var card = new Card();
        var child = RuledChild();
        card.Add(child);
        panel.Add(card);

        panel.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        Assert.True(child.Visible);
    }

    [Fact]
    public void RulesInsideAGridStillResolve()
    {
        var panel = StackHost();
        var grid = new Grid { Cols = Grid.GridCols.Cols2 };
        var child = RuledChild();
        grid.Add(child);
        panel.Add(grid);

        panel.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        Assert.True(child.Visible);
    }

    /// <summary>
    /// The query-container flag must be EARNED by resolving, never declared. Around a dozen Panel
    /// subclasses re-implement PerformLayout without calling base; if the flag were declared on Panel
    /// each would inherit a promise it never keeps and silently disable every rule beneath it.
    /// A fresh container claims nothing.
    /// </summary>
    [Fact]
    public void AFreshContainerIsNotYetAQueryContainer()
    {
        Assert.False(new Panel().IsQueryContainerForTest());
        Assert.False(new Card().IsQueryContainerForTest());
    }

    [Fact]
    public void AContainerBecomesAQueryContainerByResolving()
    {
        var panel = StackHost();
        panel.Add(RuledChild());

        panel.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        Assert.True(panel.IsQueryContainerForTest());
    }

    /// <summary>
    /// A container refused by the containment rule must NOT claim the flag, so its ancestor keeps
    /// resolving the subtree — a usable answer from the ancestor's width beats no answer at all.
    /// </summary>
    [Fact]
    public void AContainmentRefusedContainerDoesNotClaimTheFlag()
    {
        var hug = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Horizontal, 0) };
        hug.Add(RuledChild());

        hug.Measure(new Size(int.MaxValue, int.MaxValue));

        Assert.False(hug.IsQueryContainerForTest());
    }
}
