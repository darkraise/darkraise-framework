using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDramlShowcase.Dashboard;
using Darkraise.Win32UIDramlShowcase.DataManager;
using Darkraise.Win32UIDramlShowcase.Launcher;
using Darkraise.Win32UIDramlShowcase.Settings;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.Settings.ViewModels;

namespace Darkraise.Win32UIDramlShowcase;

/// <summary>
/// The markup twin of <c>Darkraise.Win32UIShowcase</c>: the same Settings, Dashboard, and
/// DataManager screens, but each screen's body is authored in <c>.draml</c> markup (runtime
/// loader) and hosted by a thin <c>ViewBase&lt;TVm&gt;</c> shim. It reuses the shared ViewModels,
/// models, seed data, and bespoke controls from <c>Darkraise.Win32UIShowcase.Core</c> unchanged.
/// </summary>
public class App : DarkraiseApplication
{
    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Draml Showcase";
        config.AppIcon = AppIcon.FromKind(IconKind.LayoutGrid);
        config.Theme = AppTheme.Dark;
        config.Surface = SurfacePalette.Neutral;
        config.PersistTheme = false;
        config.ShutdownMode = ShutdownMode.OnLastWindowClose;
        config.WindowWidth = 1020;
        config.WindowHeight = 640;
        config.UseReflectionBootstrap = false;
        config.RootViewModelFactory = resolver => resolver.GetRequiredService<LauncherViewModel>();
        DataTemplateBinder.RegisterAot<LauncherViewModel, LauncherView>();
        DataTemplateBinder.RegisterAot<SettingsViewModel, SettingsView>();
        DataTemplateBinder.RegisterAot<DashboardShellViewModel, DashboardShellView>();
        DataTemplateBinder.RegisterAot<DataManagerViewModel, DataManagerView>();
    }

    protected override void ConfigureServices(IServiceRegistry services)
    {
        // App-local draml elements wrap the .Core bespoke controls so the markup can name them.
        // Registered once here, before any screen window loads its .draml body.
        CustomElements.Register();
        // The view models in .Core, which RunAot does not scan.
        services.AddSingleton(_ => new LauncherViewModel());
        services.AddSingleton(_ => new SettingsViewModel());
        services.AddTransient(_ => new DashboardShellViewModel());
        services.AddTransient(_ => new OverviewViewModel());
        services.AddTransient(_ => new DataManagerViewModel());
    }

    protected override void OnStarted(Window rootWindow) { }
}
