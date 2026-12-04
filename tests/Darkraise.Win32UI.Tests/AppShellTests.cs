namespace Darkraise.Win32UI.Tests;

using System.Linq;
using System.Threading.Tasks;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AppShellTests
{
    public AppShellTests()
    {
        ThemeManager.Initialize();
        // ForControl pages are wrapped in ShellContentPage; its view is registered by the bootstrapper at
        // runtime (Task 8), so register it here too — without it CreateViewWithInstance can't resolve a view
        // for the Control page (the name doesn't fit the *ViewModel convention). Register is idempotent.
        DataTemplateBinder.Register<ShellContentPage, ShellContentPageView>();
    }

    private sealed class Conductor : OneActiveConductor<Darkraise.Mvvm.DarkraiseScreen> { }

    private static (AppShell shell, Conductor c) Build()
    {
        var pages = new[]
        {
            ShellPage.ForControl("home", "Home", IconKind.House, () => new Panel(), "Main"),
            ShellPage.ForControl("about", "About", IconKind.Info, () => new Label(), "Main"),
        };
        var c = new Conductor();
        var shell = new AppShell();
        shell.Bind(c, pages);
        return (shell, c);
    }

    [Fact]
    public async Task NavigateAsync_SetsCurrentKey_RaisesNavigated_AndChangesActiveItem()
    {
        var (shell, c) = Build();
        string? raised = null;
        shell.Navigated += k => raised = k;

        await shell.NavigateAsync("about");

        Assert.Equal("about", shell.CurrentPageKey);
        Assert.Equal("about", raised);
        Assert.IsType<ShellContentPage>(c.ActiveItem);
    }

    private sealed class GuardedShell : AppShellViewModel
    {
        public bool Allow { get; set; }
        public List<(string? From, string To)> Asked { get; } = [];

        public override Task<bool> CanNavigateAsync(string? fromKey, string toKey)
        {
            Asked.Add((fromKey, toKey));
            return Task.FromResult(Allow);
        }
    }

    [Fact]
    public async Task NavigateAsync_RefusedByTheShellViewModel_StaysOnThePage()
    {
        var pages = new[]
        {
            ShellPage.ForControl("home", "Home", IconKind.House, () => new Panel(), "Main"),
            ShellPage.ForControl("about", "About", IconKind.Info, () => new Label(), "Main"),
        };
        var vm = new GuardedShell { Allow = true };
        var shell = new AppShell();
        shell.Bind(vm, pages);
        await shell.NavigateAsync("home");
        var home = vm.ActiveItem;
        vm.Allow = false;
        string? raised = null;
        shell.Navigated += k => raised = k;

        await shell.NavigateAsync("about");

        Assert.Equal(("home", "about"), vm.Asked[^1]);
        Assert.Equal("home", shell.CurrentPageKey);
        Assert.Same(home, vm.ActiveItem);
        Assert.Null(raised);
        Assert.Equal("Home", shell.Sidebar.AllItems.Single(i => i.IsActive).Label);
    }

    [Fact]
    public async Task NavigateAsync_UnknownKey_IsNoOp()
    {
        var (shell, _) = Build();
        await shell.NavigateAsync("home");
        await shell.NavigateAsync("does-not-exist");
        Assert.Equal("home", shell.CurrentPageKey);
    }

    [Fact]
    public async Task Sidebar_ReflectsExactlyOneActiveItem()
    {
        var (shell, _) = Build();
        await shell.NavigateAsync("home");
        await shell.NavigateAsync("about");
        Assert.Single(shell.Sidebar.AllItems, i => i.IsActive);
    }

    [Fact]
    public async Task FirstPage_SeededWhenConductorActivates()
    {
        var (shell, c) = Build();
        await c.ActivateAsync(); // bootstrapper equivalent
        Assert.Equal("home", shell.CurrentPageKey);
    }

    [Fact]
    public void TopBar_DocksAboveContent_SpanningContentWidth_SidebarStaysFullHeight()
    {
        var pages = new[] { ShellPage.ForControl("home", "Home", IconKind.House, () => new Panel(), "Main") };
        var shell = new AppShell();
        var topBar = new AppBar { Title = "Bar" };
        shell.TopBar = topBar; // set before Bind — post-Bind sets rebuild the layout (§M #10)
        shell.Bind(new Conductor(), pages);

        shell.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(shell);
        shell.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));

        Assert.Equal(600, shell.Sidebar.Height); // sidebar spans the full height on the left
        Assert.Equal(0, topBar.Y); // bar sits at the very top
        Assert.Equal(shell.Sidebar.Width, topBar.X); // starts right of the sidebar
        Assert.Equal(800 - shell.Sidebar.Width, topBar.Width); // spans the remaining content width
        Assert.Equal(48, topBar.Height);
    }

    [Fact]
    public void StatusBar_IsTheOutermostBottomStrip_SpanningTheContentWidth()
    {
        var pages = new[] { ShellPage.ForControl("home", "Home", IconKind.House, () => new Panel(), "Main") };
        var shell = new AppShell();
        var statusBar = new StatusBar();
        var bottomPanel = new Panel { Height = 80 };
        shell.StatusBar = statusBar;
        shell.BottomPanel = bottomPanel;
        shell.Bind(new Conductor(), pages);

        shell.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(shell);
        shell.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));

        int barHeight = ThemeManager.Current.CellSm;
        // Deliberately content-width, not window-width: the rail keeps the full height (the shell's
        // established geometry), so the strip starts to its right.
        Assert.Equal(600, shell.Sidebar.Height);
        Assert.Equal(shell.Sidebar.Width, statusBar.X);
        Assert.Equal(800 - shell.Sidebar.Width, statusBar.Width);
        Assert.Equal(600 - barHeight, statusBar.Y);
        Assert.Equal(barHeight, statusBar.Height);
        // Outermost: the bottom panel is pushed up to sit ON TOP of the strip, never below it.
        Assert.Equal(600 - barHeight - 80, bottomPanel.Y);
        Assert.Equal(statusBar.Y, bottomPanel.Y + bottomPanel.Height);
    }

    [Fact]
    public void StatusBar_SetAfterBind_IsDockedIntoTheLayout()
    {
        var (shell, _) = Build();
        var statusBar = new StatusBar();

        shell.StatusBar = statusBar;

        Assert.Contains(statusBar, shell.Children);
    }

    [Fact]
    public void StatusBar_SwappedAfterBind_DetachesOldWithoutDisposingIt()
    {
        var (shell, _) = Build();
        var first = new StatusBar();
        first.AddCell(StatusBar.TextCell("UTF-8"));
        shell.StatusBar = first;
        Assert.Contains(first, shell.Children); // precondition: it really was docked before the swap

        shell.StatusBar = new StatusBar();

        Assert.DoesNotContain(first, shell.Children);
        // Detached, not disposed: the consumer still owns the old bar. Children survive a Remove()
        // (DisposeTree never clears the list), so only the disposal flag distinguishes the two paths.
        Assert.False(first.IsDisposed);
        Assert.NotEmpty(first.Cells);
    }

    // ── §M #10 / ON-35: region properties must take effect after Bind (they were silent no-ops) ──

    [Fact]
    public void ShowSidebar_ToggledAfterBind_RemovesAndRestoresTheRail()
    {
        var (shell, _) = Build();
        Assert.Contains(shell.Sidebar, shell.Children);

        shell.ShowSidebar = false;
        Assert.DoesNotContain(shell.Sidebar, shell.Children);

        shell.ShowSidebar = true;
        Assert.Contains(shell.Sidebar, shell.Children);
    }

    [Fact]
    public void ShowSidebar_ToggleAfterBind_DoesNotDisposeTheSidebar()
    {
        var (shell, _) = Build();
        shell.ShowSidebar = false;
        shell.ShowSidebar = true;
        // The rail must survive a hide/show round-trip with its built sections intact —
        // a Remove()-based rebuild would have disposed it.
        Assert.NotEmpty(shell.Sidebar.AllItems);
    }

    [Fact]
    public void RegionPanels_SetAfterBind_AreDockedIntoTheLayout()
    {
        var (shell, _) = Build();
        var right = new Panel { Width = 120 };
        var bottom = new Panel { Height = 80 };
        var top = new AppBar { Title = "Bar" };

        shell.RightPanel = right;
        shell.BottomPanel = bottom;
        shell.TopBar = top;

        Assert.Contains(right, shell.Children);
        Assert.Contains(bottom, shell.Children);
        Assert.Contains(top, shell.Children);
    }

    [Fact]
    public void RegionPanel_SwappedAfterBind_DetachesOldWithoutDisposingIt()
    {
        var (shell, _) = Build();
        var first = new Panel { Width = 120 };
        var firstChild = new Label();
        first.Add(firstChild);
        shell.RightPanel = first;

        var second = new Panel { Width = 160 };
        shell.RightPanel = second;

        Assert.DoesNotContain(first, shell.Children);
        Assert.Contains(second, shell.Children);
        // Detached, not disposed: the consumer still owns the old panel and its subtree.
        Assert.Contains(firstChild, first.Children);
    }

    [Fact]
    public void RegionProperty_SameValue_DoesNotRebuild()
    {
        var (shell, _) = Build();
        int before = shell.Children.Count;
        shell.ShowSidebar = true; // same value — guarded setter must not rebuild
        Assert.Equal(before, shell.Children.Count);
        Assert.Contains(shell.Sidebar, shell.Children);
    }

    // ── ShellPage badge forwarding (FW-2 extension) ──

    [Fact]
    public void PageBadge_ForwardsToTheSidebarItemAsATrailingBadge()
    {
        var pages = new[]
        {
            ShellPage.ForControl("home", "Home", IconKind.House, () => new Panel(), "Main"),
            ShellPage.ForControl("jobs", "Jobs", IconKind.Briefcase, () => new Panel(), "Main", badge: "3"),
        };
        var shell = new AppShell();
        shell.Bind(new Conductor(), pages);

        var items = shell.Sidebar.AllItems.ToList();
        Assert.Null(items[0].Trailing);
        var badge = Assert.IsType<Badge>(items[1].Trailing);
        Assert.Equal("3", badge.Text);
        Assert.Equal(Badge.BadgeSize.Sm, badge.Size);
    }

    [Fact]
    public void PageBadge_IsCarriedByBothFactories()
    {
        var control = ShellPage.ForControl("a", "A", IconKind.House, () => new Panel(), badge: "7");
        var screen = ShellPage.ForScreen("b", "B", IconKind.Info, () => new ShellContentPage(new Panel(), "B"), badge: "12");

        Assert.Equal("7", control.Badge);
        Assert.Equal("12", screen.Badge);
        Assert.Null(ShellPage.ForControl("c", "C", IconKind.House, () => new Panel()).Badge);
    }
}
