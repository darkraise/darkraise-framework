using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UIDemo;

public class App : DarkraiseApplication
{
    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Win32UI Demo";
        config.Theme = AppTheme.Dark;
        config.Accent = AccentPreset.Blue;
        config.Surface = SurfacePalette.Neutral;
        config.Assemblies = [typeof(App).Assembly];
    }

    protected override void ConfigureServices(IServiceRegistry services) { }
}
