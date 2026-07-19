using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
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
        // The reused ViewModels live in .Core (typeof(SettingsViewModel).Assembly), so scan it too —
        // that registers them for DI and lets the ViewLocator resolve the app's shim views.
        config.Assemblies = [typeof(App).Assembly, typeof(SettingsViewModel).Assembly];
    }

    protected override void ConfigureServices(IServiceRegistry services)
    {
        // App-local draml elements wrap the .Core bespoke controls so the markup can name them.
        // Registered once here, before any screen window loads its .draml body.
        CustomElements.Register();
    }

    protected override void OnStarted(Window rootWindow) { }
}
