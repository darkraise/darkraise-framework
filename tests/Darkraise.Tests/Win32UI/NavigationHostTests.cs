namespace Darkraise.Tests.Win32UI;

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

    private sealed class PageScreenView : ViewBase<PageScreen>
    {
        public static int Cleanups;
        private readonly Panel _root = new();

        protected override Control BuildView(PageScreen vm) => _root;

        internal override void OnCleanup() => Cleanups++;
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
}
