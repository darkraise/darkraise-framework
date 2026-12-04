namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AppShellViewTests
{
    public AppShellViewTests() => ThemeManager.Initialize();

    private sealed class MyShell : AppShellViewModel
    {
        public MyShell() => AddControlPage("home", "Home", IconKind.House, () => new Panel());
    }

    private static AppShellView InitializedView(MyShell vm)
    {
        var view = new AppShellView();
        typeof(AppShellView)
            .GetMethod("Initialize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(view, [vm]);
        return view;
    }

    [Fact]
    public void CreateTitleBar_DefaultsToSparklesIcon_WhenNoTitleIcon()
    {
        var bar = ((ITitleBarProvider)InitializedView(new MyShell())).CreateTitleBar();
        var icon = Assert.IsType<Icon>(bar.Icon);
        Assert.Equal(IconKind.Sparkles, icon.Kind);
    }

    [Fact]
    public void CreateTitleBar_UsesCustomTitleIcon_WhenSet()
    {
        var custom = new Icon { Kind = IconKind.House };
        var bar = ((ITitleBarProvider)InitializedView(new MyShell { TitleIcon = custom })).CreateTitleBar();
        Assert.Same(custom, bar.Icon);
    }

    [Fact]
    public void CreateTitleBar_HostsTitleBarTrailing_AlongsideThemeSwitcher_WhenSet()
    {
        var trailing = new Panel();
        var bar = ((ITitleBarProvider)InitializedView(new MyShell { TitleBarTrailing = trailing })).CreateTitleBar();
        var content = Assert.IsType<Panel>(bar.Content);
        Assert.Contains(trailing, content.Children); // the custom control is hosted
        Assert.Contains(content.Children, c => c is ThemeSwitcher); // the built-in switcher remains
    }

    [Fact]
    public void CreateTitleBar_OnlyThemeSwitcher_WhenNoTrailing()
    {
        var bar = ((ITitleBarProvider)InitializedView(new MyShell())).CreateTitleBar();
        var content = Assert.IsType<Panel>(bar.Content);
        var only = Assert.Single(content.Children);
        Assert.IsType<ThemeSwitcher>(only);
    }

    [Fact]
    public void BuildView_ReturnsAppShell_BoundToVm_AndProvidesTitleBar()
    {
        var vm = new MyShell();
        var view = new AppShellView();
        typeof(AppShellView)
            .GetMethod("Initialize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(view, [vm]);

        Assert.IsType<AppShell>(view.Root);
        Assert.NotNull(vm.Navigator); // wired to the shell
        Assert.IsAssignableFrom<ITitleBarProvider>(view);
        Assert.NotNull(((ITitleBarProvider)view).CreateTitleBar());
    }

    private sealed class TwoPageShell : AppShellViewModel
    {
        public TwoPageShell()
        {
            AddControlPage("home", "Home", IconKind.House, () => new Panel());
            AddControlPage("other", "Other", IconKind.Settings, () => new Panel());
        }
    }

    [Fact]
    public async Task Bind_LetsTheViewModelNavigate_WithoutAppShellView()
    {
        DataTemplateBinder.Register<ShellContentPage, ShellContentPageView>();
        var vm = new TwoPageShell();
        var shell = new AppShell();
        shell.Bind(vm, vm.Pages);

        await vm.NavigateAsync("other");

        Assert.Equal("other", shell.CurrentPageKey);
    }

    [Theory]
    [InlineData("App", "Page", ShellTitleMode.AppAndPage, "App — Page")]
    [InlineData("App", "", ShellTitleMode.AppAndPage, "App")]
    [InlineData("App", null, ShellTitleMode.AppAndPage, "App")]
    [InlineData("", "Page", ShellTitleMode.AppAndPage, "Page")] // no app name → page only
    [InlineData("App", "Page", ShellTitleMode.AppOnly, "App")]
    [InlineData("", "Page", ShellTitleMode.AppOnly, "Page")] // AppOnly but no app name → page fallback
    public void ComposeTitle_FormatsPerMode(string? app, string? page, ShellTitleMode mode, string expected)
    {
        Assert.Equal(expected, AppShellView.ComposeTitle(app, page, mode));
    }

    [Fact]
    public void TitleBar_UsesConfigAppIcon_WhenTitleIconNull()
    {
        var vm = new MyShell();
        // Simulate the bootstrapper's pre-build default: TitleIcon is null, so apply config.AppIcon.
        var configIcon = AppIcon.FromKind(IconKind.House);
        if (vm.TitleIcon is null)
            vm.TitleIcon = configIcon.CreateControl();

        var bar = ((ITitleBarProvider)InitializedView(vm)).CreateTitleBar();

        var icon = Assert.IsType<Icon>(bar.Icon);
        Assert.Equal(IconKind.House, icon.Kind); // config-derived, not the default Sparkles
    }

    [Fact]
    public void TitleBar_ExplicitTitleIcon_WinsOverConfig()
    {
        var explicitIcon = new Icon { Kind = IconKind.Rocket };
        var vm = new MyShell { TitleIcon = explicitIcon };
        // Bootstrapper default would skip because TitleIcon is non-null.
        if (vm.TitleIcon is null)
            vm.TitleIcon = AppIcon.FromKind(IconKind.House).CreateControl();

        var bar = ((ITitleBarProvider)InitializedView(vm)).CreateTitleBar();

        Assert.Same(explicitIcon, bar.Icon);
    }

    // ── SidebarFooter slot ──

    [Fact]
    public void BuildView_ForwardsSidebarFooter_ToTheShellRail()
    {
        var footer = new Panel();
        var vm = new MyShell { SidebarFooter = footer };

        var view = InitializedView(vm);

        var shell = Assert.IsType<AppShell>(view.Root);
        Assert.Same(footer, shell.Sidebar.Footer);
    }

    [Fact]
    public void BuildView_LeavesTheRailFooterNull_WhenNoSidebarFooter()
    {
        var view = InitializedView(new MyShell());

        var shell = Assert.IsType<AppShell>(view.Root);
        Assert.Null(shell.Sidebar.Footer);
    }
}
