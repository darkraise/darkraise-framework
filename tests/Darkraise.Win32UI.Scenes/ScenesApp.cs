using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Scenes;

internal sealed class ScenesApp(RunnerArguments arguments, ReportHeader header) : DarkraiseApplication
{
    // A GitHub Actions job: nobody is at the desktop.
    private static bool Unattended => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "win32ui-scenes";
        config.Theme = AppTheme.Dark;
        config.Surface = SurfacePalette.Neutral;
        config.PersistTheme = false;
        config.WindowWidth = SceneRunner.ClientWidth;
        config.WindowHeight = SceneRunner.ClientHeight;
        // An attended run is shown without activation, so it never takes the keyboard; the hosted runner's run keeps
        // the activated window its budgets were kept from.
        config.RootWindowShowMode = Unattended ? WindowShowMode.Activated : WindowShowMode.Inactive;
        config.RootViewModelFactory = _ => new RootScreen();
        DataTemplateBinder.RegisterAot<RootScreen, RootView>();
    }

    protected override void OnStarted(Window rootWindow) =>
        MessageLoop.BeginInvoke(() => MessageLoop.Exit(RunScenes(rootWindow)));

    private int RunScenes(Window window)
    {
        try
        {
            var host = new WindowSceneHost(window, Unattended);
            var (width, height) = host.ClientPixels;
            var completed = header with
            {
                ClientWidth = width,
                ClientHeight = height,
                Scale = Math.Round(window.MonitorScale, 3),
            };
            SceneDefinition[] scenes = [.. arguments.Scenes.Select(id => SceneCatalog.All.First(scene => scene.Id == id))];
            var options = new RunOptions(arguments.Frames, arguments.Warmup, arguments.JsonPath, SceneRunner.DefaultSceneLimit);
            return SceneRunner.Run(host, scenes, options, completed, Console.Out);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }
}

internal sealed class RootScreen : DarkraiseScreen;

internal sealed class RootView : ViewBase<RootScreen>
{
    protected override Control BuildView(RootScreen vm) => new Panel();
}
