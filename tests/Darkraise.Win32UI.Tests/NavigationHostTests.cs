namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NavigationHostTests
{
    public NavigationHostTests() => ThemeManager.Initialize();

    private sealed class PageScreen : Darkraise.Mvvm.DarkraiseScreen { }

    private sealed class PageScreenView : ViewBase<PageScreen>, IDisposable
    {
        public static int Cleanups;
        private readonly Panel _root = new();

        protected override Control BuildView(PageScreen vm) => _root;

        public void Dispose() => _root.Dispose();

        protected internal override void OnCleanup() => Cleanups++;
    }

    // A screen whose root has a theme-dependent background, so a stale cached BoxStyle
    // (the bug: NavigationHost.Detach()s a cached screen, misses TokensChanged, then Add()s
    // it back on a cache hit) is directly observable.
    private sealed class ThemedPageScreen : Darkraise.Mvvm.DarkraiseScreen { }

    private sealed class ThemedPageScreenView : ViewBase<ThemedPageScreen>, IDisposable
    {
        private readonly Panel _root = new() { Surface = SurfaceLevel.Overlay };

        protected override Control BuildView(ThemedPageScreen vm) => _root;

        public void Dispose() => _root.Dispose();
    }

    private static OneActiveConductor<Darkraise.Mvvm.DarkraiseScreen> NewConductor()
    {
        DataTemplateBinder.Register<PageScreen, PageScreenView>();
        return new TestConductor();
    }

    private sealed class TestConductor : OneActiveConductor<Darkraise.Mvvm.DarkraiseScreen> { }

    [Fact]
    public void SetContent_SwapsChild()
    {
        var host = new NavigationHost();
        var a = new Panel();
        host.SetContent(a);
        Assert.Same(a, host.Current);
        var b = new Label();
        host.SetContent(b);
        Assert.Same(b, host.Current);
        Assert.Single(host.Children);
    }

    [Fact]
    public void Bind_RendersActiveItem_AndReusesSameControlOnReturn()
    {
        var conductor = NewConductor();
        var host = new NavigationHost();
        host.Bind(conductor);

        var p1 = new PageScreen();
        var p2 = new PageScreen();
        conductor.ActiveItem = p1;
        var firstRoot = host.Current;
        Assert.NotNull(firstRoot);

        conductor.ActiveItem = p2; // p1 detached, not disposed
        conductor.ActiveItem = p1; // returns the SAME cached control
        Assert.Same(firstRoot, host.Current);
    }

    [Fact]
    public void RemovingScreenFromItems_CleansUpAndDisposesItsView()
    {
        PageScreenView.Cleanups = 0;
        var conductor = NewConductor();
        var host = new NavigationHost();
        host.Bind(conductor);

        var p = new PageScreen();
        conductor.ActiveItem = p;
        conductor.Items.Remove(p); // page closed
        Assert.Equal(1, PageScreenView.Cleanups);
    }

    [Fact]
    public void Dispose_CleansUpAllCachedViews()
    {
        PageScreenView.Cleanups = 0;
        var conductor = NewConductor();
        var host = new NavigationHost();
        host.Bind(conductor);

        var p1 = new PageScreen();
        var p2 = new PageScreen();
        conductor.ActiveItem = p1; // cached + active
        conductor.ActiveItem = p2; // p1 detached + cached, p2 active

        host.Dispose();
        Assert.Equal(2, PageScreenView.Cleanups); // both cached views cleaned up
    }

    [Fact]
    public void ClearingItems_CleansUpAndDisposesAllCachedViews()
    {
        PageScreenView.Cleanups = 0;
        var conductor = NewConductor();
        var host = new NavigationHost();
        host.Bind(conductor);

        var p1 = new PageScreen();
        var p2 = new PageScreen();
        conductor.ActiveItem = p1;
        conductor.ActiveItem = p2;

        conductor.Items.Clear(); // Reset action — must evict every cached entry
        Assert.Equal(2, PageScreenView.Cleanups);
    }

    // Reproduces the diagnosed bug end-to-end: activate A, navigate to B (A detaches but
    // stays cached), switch theme (A misses TokensChanged while detached), navigate back to
    // A (cache hit reattaches the SAME control) — A's tree must render the new theme's
    // surfaces, not the stale one it was detached under.
    [Fact]
    public void CacheHit_AfterThemeSwitchWhileDetached_RendersNewThemeSurfaces()
    {
        try
        {
            ThemeManager.SetTheme(AppTheme.Dark);
            DataTemplateBinder.Register<ThemedPageScreen, ThemedPageScreenView>();

            var conductor = NewConductor();
            var host = new NavigationHost();
            var window = new Window();
            host.OwnerWindow = window; // NavigationHost is itself part of a live visual tree
            host.Bind(conductor);

            var screenA = new ThemedPageScreen();
            var screenB = new PageScreen();

            conductor.ActiveItem = screenA;
            var rootA = host.Current!;
            var darkBg = rootA.CurrentBoxStyle.Background;

            conductor.ActiveItem = screenB; // A detaches, stays cached
            ThemeManager.SetTheme(AppTheme.Light); // real TokensChanged; A never sees it while detached

            conductor.ActiveItem = screenA; // cache hit — reattaches the SAME rootA

            Assert.Same(rootA, host.Current);
            Assert.NotEqual(darkBg, rootA.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.SurfaceOverlay, rootA.CurrentBoxStyle.Background);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
}
