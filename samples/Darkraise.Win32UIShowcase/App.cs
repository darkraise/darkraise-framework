using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.Dashboard.Views;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.DataManager.Views;
using Darkraise.Win32UIShowcase.Launcher;
using Darkraise.Win32UIShowcase.Settings.ViewModels;
using Darkraise.Win32UIShowcase.Settings.Views;

namespace Darkraise.Win32UIShowcase;

public class App : DarkraiseApplication
{
    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Showcase";
        config.AppIcon = AppIcon.FromKind(IconKind.LayoutGrid);
        config.Theme = AppTheme.Dark;
        config.Surface = SurfacePalette.Neutral;
        // Capture reproducibility: every run boots in a known theme (shared doc §1.2).
        config.PersistTheme = false;
        config.ShutdownMode = ShutdownMode.OnLastWindowClose;
        config.WindowWidth = 1020;
        config.WindowHeight = 640;
        config.UseReflectionBootstrap = false;
        config.RootViewModelFactory = resolver => resolver.GetRequiredService<LauncherViewModel>();
        DataTemplateBinder.RegisterAot<LauncherViewModel, LauncherView>();
        DataTemplateBinder.RegisterAot<SettingsViewModel, SettingsView>();
        DataTemplateBinder.RegisterAot<OverviewViewModel, OverviewView>();
        DataTemplateBinder.RegisterAot<DataManagerViewModel, DataManagerView>();
        // The dashboard is an app shell in a second window, not the root.
        DataTemplateBinder.RegisterAppShellAot<DashboardShellViewModel>();
    }

    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.AddSingleton(_ => new LauncherViewModel());
        services.AddSingleton(_ => new SettingsViewModel());
        services.AddTransient(_ => new DashboardShellViewModel());
        services.AddTransient(_ => new OverviewViewModel());
        services.AddTransient(_ => new DataManagerViewModel());
    }

    protected override void OnStarted(Window rootWindow)
    {
        ShowcaseCaptureHarness.TryStart(rootWindow);
    }
}
