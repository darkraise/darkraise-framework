namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;

/// <summary>The "Darkraise Jobs" shell declaration (spec §2/§6) — HWND-free composition checks.</summary>
[Collection("ThemeManager")]
public class DashboardShellViewModelTests
{
    public DashboardShellViewModelTests() => ThemeManager.Initialize();

    [Fact]
    public void Shell_DeclaresTheSixPagesInOrder()
    {
        var vm = new DashboardShellViewModel();

        Assert.Equal(["overview", "jobs", "schedules", "storage", "logs", "settings"], vm.Pages.Select(p => p.Key));
        Assert.Equal(["Overview", "Jobs", "Schedules", "Storage", "Logs", "Settings"], vm.Pages.Select(p => p.Label));
    }

    [Fact]
    public void Shell_SplitsPagesIntoMonitoringAndSystem()
    {
        var vm = new DashboardShellViewModel();

        Assert.Equal(["Monitoring", "Monitoring", "Monitoring", "System", "System", "System"], vm.Pages.Select(p => p.Category));
    }

    [Fact]
    public void OnlyOverview_IsScreenBacked_TheRestArePlaceholderControls()
    {
        var vm = new DashboardShellViewModel();

        Assert.NotNull(vm.Pages[0].ScreenFactory);
        Assert.All(vm.Pages.Skip(1), p => Assert.NotNull(p.ControlFactory));
    }

    [Fact]
    public void JobsPage_CarriesTheCountBadge()
    {
        var vm = new DashboardShellViewModel();

        Assert.Equal("3", vm.Pages.Single(p => p.Key == "jobs").Badge);
        Assert.All(vm.Pages.Where(p => p.Key != "jobs"), p => Assert.Null(p.Badge));
    }

    [Fact]
    public void TitleBar_IsAppOnlyWithThePrimaryZapGlyph()
    {
        var vm = new DashboardShellViewModel();

        Assert.Equal("Darkraise Jobs", vm.DisplayName);
        Assert.Equal(ShellTitleMode.AppOnly, vm.TitleMode);
        var icon = Assert.IsType<Icon>(vm.TitleIcon);
        Assert.Equal(IconKind.Zap, icon.Kind);
        Assert.Equal(ThemeColor.Primary, icon.Color);
    }

    [Fact]
    public void AppBar_IsTheFiftySixPixelBarWithAllThreeSlots()
    {
        var vm = new DashboardShellViewModel();

        var bar = Assert.IsType<AppBar>(vm.AppBar);
        Assert.Equal(56, bar.Height);
        Assert.NotNull(bar.Leading);
        Assert.NotNull(bar.Center);
        Assert.NotNull(bar.Trailing);
    }

    [Fact]
    public void StatusBar_UsesTheCanonicalRecipe()
    {
        var vm = new DashboardShellViewModel();

        var bar = Assert.IsAssignableFrom<Panel>(vm.BottomPanel); // StatusBarPanel returns a Panel subclass (re-resolving border)
        Assert.Equal(ThemeManager.Current.CellSm, bar.Height);
        Assert.Equal(SurfaceLevel.Header, bar.Surface);
    }

    [Fact]
    public void SidebarFooter_IsTheJobServerCard()
    {
        var vm = new DashboardShellViewModel();

        Assert.NotNull(vm.SidebarFooter);
    }
}
