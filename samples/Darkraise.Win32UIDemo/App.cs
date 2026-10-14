using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;
using Darkraise.Win32UIDemo.Views;

namespace Darkraise.Win32UIDemo;

public class App : DarkraiseApplication
{
    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Win32UI Demo";
        config.AppIcon = AppIcon.FromKind(IconKind.Sparkles);
        config.Theme = AppTheme.Dark;
        config.Surface = SurfacePalette.Neutral;
        config.PersistTheme = true;
        config.EnableZoom = true;
        config.PersistZoom = true;
        // DRUI_ZOOM_LEVEL=<n>: a capture of a zoomed page that leaves the developer's saved level alone.
        if (int.TryParse(Environment.GetEnvironmentVariable("DRUI_ZOOM_LEVEL"), out int zoomLevel))
            config.StartupZoomLevel = zoomLevel;
        // DRUI_WINDOW_SIZE=<w>x<h>: a capture large enough for a page that needs the room, such as the editor's.
        if (
            Environment.GetEnvironmentVariable("DRUI_WINDOW_SIZE")?.Split('x') is [var w, var h]
            && int.TryParse(w, out int width)
            && int.TryParse(h, out int height)
        )
        {
            config.WindowWidth = width;
            config.WindowHeight = height;
        }
        config.UseReflectionBootstrap = false;
        config.RootViewModelFactory = resolver => resolver.GetRequiredService<ShellViewModel>();
        DataTemplateBinder.RegisterAot<DemoFormViewModel, DemoFormView>();
        if (Environment.GetEnvironmentVariable("DRUI_CAPTURE_DIR") is not null)
            config.RootWindowShowMode = WindowShowMode.Hidden;
    }

    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.AddSingleton(_ => new ShellViewModel());
    }

    protected override void OnStarted(Window rootWindow)
    {
        var shell = Container.GetRequiredService<ShellViewModel>();
        CaptureHarness.TryStart(rootWindow, shell);
    }
}
