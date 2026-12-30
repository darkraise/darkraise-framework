using Darkraise.Browser.Views;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

namespace Darkraise.Browser;

internal sealed class BrowserApp : DarkraiseApplication
{
    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Browser";
        // The browser's own settings hold the theme.
        config.PersistTheme = false;
        config.WindowWidth = 1280;
        config.WindowHeight = 800;
        config.RootViewModelFactory = _ => new BrowserScreen();
        DataTemplateBinder.RegisterAot<BrowserScreen, BrowserRootView>();
    }
}

internal sealed class BrowserScreen : DarkraiseScreen
{
    public BrowserView View { get; } = new();
}

internal sealed class BrowserRootView : ViewBase<BrowserScreen>
{
    protected override Control BuildView(BrowserScreen vm) => vm.View;
}
