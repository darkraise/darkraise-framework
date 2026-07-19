using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UIDramlDemo;

public class App : DarkraiseApplication
{
    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Win32UI Draml Demo";
        config.AppIcon = AppIcon.FromKind(IconKind.Sparkles);
        config.Theme = AppTheme.Dark;
        config.Surface = SurfacePalette.Neutral;
        config.PersistTheme = true;
        config.Assemblies = [typeof(App).Assembly];
    }

    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void OnStarted(Window rootWindow) { }
}
