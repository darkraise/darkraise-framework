namespace Darkraise.Win32UI.Application;

using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

public abstract class DarkraiseApplication
{
    public static DarkraiseApplication? Current { get; private set; }
    public ServiceContainer Container { get; private set; } = null!;

    [RequiresUnreferencedCode("Application bootstrapping uses reflection for ViewModel/View scanning.")]
    public void Run()
    {
        Current = this;

        // Enable dark mode for common controls (scrollbars, menus, etc.)
        // Must be called before any window creation
        Core.NativeMethods.SetPreferredAppMode(1); // 1 = AllowDark

        // Initialize message loop (includes DPI awareness)
        MessageLoop.Initialize();

        // Create DI container
        Container = new ServiceContainer();
        Container.AddLogging(b => b.MinimumLevel(LogLevel.Debug).AddDebugSink());

        // User services
        ConfigureServices(Container);

        // Configuration
        var config = new ApplicationConfiguration();
        Configure(config);

        // Initialize Direct2D factories
        D2DFactoryManager.Initialize();

        // Initialize theming
        ThemeManager.Initialize(
            config.Theme,
            config.Accent,
            config.Surface,
            config.Radius,
            config.BackgroundStyle,
            windowBorderSize: config.WindowBorderSize,
            windowBorderIntensity: config.WindowBorderIntensity,
            accentTitleBar: config.AccentTitleBar
        );

        // Set dark/light mode for common controls based on initial theme
        Core.NativeMethods.SetPreferredAppMode(config.Theme == AppTheme.Dark ? 2 : 3); // 2=ForceDark, 3=ForceLight
        Core.NativeMethods.FlushMenuThemes();

        // Set up application context for DarkraiseScreen.Resolve<T>()
        var appContext = new Win32UIApplicationContext(Container);
        DarkraiseScreen.SetApplicationContext(appContext);

        // Bootstrap (scan VMs, register views)
        var bootstrapper = new ApplicationBootstrapper();
        bootstrapper.Configure(config, Container);

        // Show root view
        var rootWindow = bootstrapper.ShowRootView();

        // Post-show hook (capture harnesses, automation, etc.)
        OnStarted(rootWindow);

        // Run message loop (blocks until WM_QUIT)
        MessageLoop.Run();

        // Cleanup
        OnExit();
        Container.Dispose();

        D2DFactoryManager.Shutdown();
    }

    protected abstract void ConfigureServices(IServiceRegistry services);

    protected virtual void Configure(ApplicationConfiguration config) { }

    /// <summary>
    /// Called on the UI thread immediately after the root window is shown and
    /// before the message loop begins pumping. Override to attach automation,
    /// screenshot harnesses, or other post-startup behaviour.
    /// </summary>
    protected virtual void OnStarted(Controls.Window rootWindow) { }

    protected virtual void OnExit() { }
}
