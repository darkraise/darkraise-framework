namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ThemePropagationTests
{
    public ThemePropagationTests() => ThemeManager.Initialize();

    // A theme-dependent visual-node control. Like the controls rendered inside a
    // Popover/overlay, it never creates its own HWND, so it does NOT subscribe to
    // TokensChanged — it depends on its host window walking the tree and calling
    // OnThemeChanged on it.
    private sealed class ThemedControl : Control
    {
        public ThemedControl()
        {
            UsesBoxModel = true;
        }

        protected override BoxStyle ComputeBoxStyle() => new() { Background = ThemeManager.Current.SurfaceOverlay };
    }

    // Same theming as ThemedControl but a ContainerControl, so a nested parent+child
    // subtree can be built (mirrors a NavigationHost cache entry with a nested tree).
    private sealed class ThemedContainer : ContainerControl
    {
        public ThemedContainer()
        {
            UsesBoxModel = true;
        }

        protected override BoxStyle ComputeBoxStyle() => new() { Background = ThemeManager.Current.SurfaceOverlay };
    }

    [Fact]
    public void UnsubscribedVisualNode_BoxStyle_GoesStale_AfterThemeChange()
    {
        ThemeManager.SetTheme(AppTheme.Dark);
        var child = new ThemedControl();
        var darkBg = child.CurrentBoxStyle.Background; // compute + cache dark

        ThemeManager.SetTheme(AppTheme.Light);

        // The control never subscribed to TokensChanged, and nothing refreshed
        // it — so its cached box style is still the dark overlay. This is the
        // mechanism behind "the popover still shows a dark background".
        Assert.Equal(darkBg, child.CurrentBoxStyle.Background);

        ThemeManager.Initialize();
    }

    [Fact]
    public void RefreshThemeTree_RefreshesNestedSubtree_AfterThemeChange()
    {
        ThemeManager.SetTheme(AppTheme.Dark);

        // Build a 3-level tree (host -> panel -> leaf), mirroring a Popover's
        // Content -> ThemeSettings -> row -> control nesting.
        var host = new ContainerControl();
        var panel = new ContainerControl();
        var leaf = new ThemedControl();
        panel.Add(leaf);
        host.Add(panel);

        var darkBg = leaf.CurrentBoxStyle.Background;

        ThemeManager.SetTheme(AppTheme.Light);
        ContainerControl.RefreshThemeTree(host);

        var lightBg = leaf.CurrentBoxStyle.Background;
        Assert.NotEqual(darkBg, lightBg);
        Assert.Equal(ThemeManager.Current.SurfaceOverlay, lightBg);

        ThemeManager.Initialize();
    }

    // Reproduces the diagnosed bug: NavigationHost detaches a cached screen's tree on
    // navigate-away (Detach, not Remove/Dispose) and reattaches it on a cache hit (Add).
    // A control's cached BoxStyle must resync to the live theme at that reattach point.
    [Fact]
    public void DetachedControl_ReattachedAfterThemeSwitch_ResyncsBoxStyle()
    {
        try
        {
            ThemeManager.SetTheme(AppTheme.Dark);

            var window = new Window();
            var root = new ContainerControl { OwnerWindow = window };
            var child = new ThemedControl();
            root.Add(child);

            var darkBg = child.CurrentBoxStyle.Background;

            root.Detach(child); // NavigationHost.ShowActive() does exactly this on navigate-away
            ThemeManager.SetTheme(AppTheme.Light); // real TokensChanged; the detached child never sees it

            root.Add(child); // reattach — NavigationHost's cache-hit path

            Assert.NotEqual(darkBg, child.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.SurfaceOverlay, child.CurrentBoxStyle.Background);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    // Covers a nested subtree (parent + child both stale): reattaching the subtree root
    // must resync every descendant, not just the root itself.
    [Fact]
    public void DetachedSubtree_ReattachedAfterThemeSwitch_ParentAndChildBothResync()
    {
        try
        {
            ThemeManager.SetTheme(AppTheme.Dark);

            var window = new Window();
            var root = new ContainerControl { OwnerWindow = window };
            var mid = new ThemedContainer();
            var leaf = new ThemedControl();
            mid.Add(leaf);
            root.Add(mid);

            var midDark = mid.CurrentBoxStyle.Background;
            var leafDark = leaf.CurrentBoxStyle.Background;

            root.Detach(mid);
            ThemeManager.SetTheme(AppTheme.Light);

            root.Add(mid);

            Assert.NotEqual(midDark, mid.CurrentBoxStyle.Background);
            Assert.NotEqual(leafDark, leaf.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.SurfaceOverlay, mid.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.SurfaceOverlay, leaf.CurrentBoxStyle.Background);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
}
