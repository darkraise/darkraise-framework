namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A tab's content is CACHED for re-activation, so the control detaches pages instead of removing
/// them: every page but the active one has <c>Parent == null</c>, and a page never activated has
/// had it for its whole life. <c>DisposeTree</c> recurses <c>Children</c>, so without the control
/// releasing them itself nothing ever reaches those pages — their <c>OnDisposing</c> never runs,
/// and a page that once created a native child leaves that handle registered on the window.
/// </summary>
[Collection("ThemeManager")]
public class TabControlDisposalTests
{
    public TabControlDisposalTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    private static TabControl ThreePages(out Panel seatedThenDetached, out Label nested, out Panel neverSeated)
    {
        var tabs = new TabControl { ContentAnimation = TabContentAnimation.None };

        // Page A is auto-activated by the first AddTab, then detached when the active tab moves.
        nested = new Label { Text = "under A" };
        var pageA = new Panel();
        pageA.Add(nested);
        seatedThenDetached = pageA;

        // Page B is never activated at all, so it is never once a child.
        neverSeated = new Panel();

        tabs.AddTab(new TabItem("A", pageA));
        tabs.AddTab(new TabItem("B", neverSeated));
        return tabs;
    }

    [Fact]
    public void DisposingTheControl_DisposesDetachedPagesAndTheirDescendants()
    {
        var tabs = ThreePages(out var seatedThenDetached, out var nested, out var neverSeated);
        var host = new Panel();
        host.Add(tabs);

        // Move off A so it is detached rather than removed; B was never seated.
        tabs.ActiveTabIndex = 1;
        Assert.Null(seatedThenDetached.Parent);

        host.Remove(tabs);

        Assert.True(seatedThenDetached.IsDisposed, "a page detached after being seated must still be disposed");
        Assert.True(nested.IsDisposed, "the release has to recurse, or a page's own children keep their handles");
        Assert.True(neverSeated.IsDisposed, "a page never activated is never a child, so only the control can reach it");
    }

    [Fact]
    public void DisposingTheControl_DisposesTheActivePageToo()
    {
        var tabs = ThreePages(out _, out _, out var neverSeated);
        var host = new Panel();
        host.Add(tabs);
        tabs.ActiveTabIndex = 1;

        host.Remove(tabs);

        // The active page is a real child, so the base pass reaches it; this pins that the added
        // release does not somehow skip it, and that a second pass over it is harmless.
        Assert.True(neverSeated.IsDisposed);
    }

    [Fact]
    public void APageReparentedElsewhere_IsNotDisposed()
    {
        var tabs = ThreePages(out var seatedThenDetached, out _, out _);
        var host = new Panel();
        host.Add(tabs);
        tabs.ActiveTabIndex = 1;

        // Someone else took the page over. Ownership went with it.
        var newOwner = new Panel();
        newOwner.Add(seatedThenDetached);

        host.Remove(tabs);

        Assert.False(
            seatedThenDetached.IsDisposed,
            "a page another parent has taken over is no longer this control's to dispose"
        );
    }

    [Fact]
    public void RemovingATab_DisposesFactoryContentAndItsDescendants()
    {
        var deep = new Label { Text = "under the factory page" };
        var made = new Panel();
        made.Add(deep);

        var tabs = new TabControl { ContentAnimation = TabContentAnimation.None };
        var tab = new TabItem("F", () => made);
        tabs.AddTab(tab);
        tabs.ActiveTabIndex = 0;

        tabs.RemoveTab(tab);

        Assert.True(made.IsDisposed);
        Assert.True(deep.IsDisposed, "flat Dispose on a composite page strands every descendant");
    }
}
