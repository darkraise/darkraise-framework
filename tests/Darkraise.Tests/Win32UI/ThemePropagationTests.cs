namespace Darkraise.Tests.Win32UI;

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
}
