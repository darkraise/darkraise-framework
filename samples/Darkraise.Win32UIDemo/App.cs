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
        else
        {
            // tools/drive.ps1 opens pages, themes and capture states over the argument channel, so a live check never
            // has to find a sidebar row by its pixels. A capture run stays a process of its own beside a live demo.
            config.SingleInstance = true;
            config.ForwardArguments = true;
        }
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

    protected override void OnArgumentsForwarded(IReadOnlyList<string> args)
    {
        var shell = Container.GetRequiredService<ShellViewModel>();
        for (int i = 0; i + 1 < args.Count; i += 2)
        {
            string value = args[i + 1];
            switch (args[i])
            {
                case "--page" when CaptureHarness.ParsePages(value, [.. shell.Pages.Select(p => p.Label)]) is [int page, ..]:
                    _ = shell.NavigateAsync(shell.Pages[page].Key);
                    break;
                case "--theme" when value.Equals("light", StringComparison.OrdinalIgnoreCase):
                    ThemeManager.SetTheme(AppTheme.Light);
                    break;
                case "--theme" when value.Equals("dark", StringComparison.OrdinalIgnoreCase):
                    ThemeManager.SetTheme(AppTheme.Dark);
                    break;
                case "--state"
                    when Window.MainWindow is { } window && CaptureHarness.FindPart<ICaptureStates>(window) is { } states:
                    _ = states.EnterAsync(value);
                    break;
            }
        }
    }
}
