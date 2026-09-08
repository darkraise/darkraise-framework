using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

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
        config.Assemblies = [typeof(App).Assembly];
        if (Environment.GetEnvironmentVariable("DRUI_CAPTURE_DIR") is not null)
            config.RootWindowShowMode = WindowShowMode.Hidden;
    }

    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void OnStarted(Window rootWindow)
    {
        var shell = Container.GetRequiredService<ShellViewModel>();
        CaptureHarness.TryStart(rootWindow, shell);
    }
}
