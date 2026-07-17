using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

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
        config.Assemblies = [typeof(App).Assembly];
    }

    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void OnStarted(Window rootWindow)
    {
        ShowcaseCaptureHarness.TryStart(rootWindow);
    }
}
