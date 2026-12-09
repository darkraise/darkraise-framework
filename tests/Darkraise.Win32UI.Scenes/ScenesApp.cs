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
    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "win32ui-scenes";
        config.Theme = AppTheme.Dark;
        config.Surface = SurfacePalette.Neutral;
        config.PersistTheme = false;
        config.WindowWidth = SceneRunner.ClientWidth;
        config.WindowHeight = SceneRunner.ClientHeight;
        config.RootViewModelFactory = _ => new RootScreen();
        DataTemplateBinder.RegisterAot<RootScreen, RootView>();
    }

    protected override void OnStarted(Window rootWindow) =>
        MessageLoop.BeginInvoke(() => MessageLoop.Exit(RunScenes(rootWindow)));

    private int RunScenes(Window window)
    {
        try
        {
            var host = new WindowSceneHost(window);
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
