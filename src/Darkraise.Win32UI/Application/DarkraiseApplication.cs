namespace Darkraise.Win32UI.Application;

using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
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

        // Initialize GDI+
        GdiPlusRenderer.Initialize();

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

        // Store renderer type for Window to query
        ApplicationConfiguration.CurrentRendererType = config.Renderer;

        // Initialize Direct2D factories if using retained D2D mode
        if (config.Renderer is RendererType.RetainedDirect2D)
            D2DFactoryManager.Initialize();

        // Initialize theming
        ThemeManager.Initialize(config.Theme, config.Accent, config.Surface);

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
        bootstrapper.ShowRootView();

        // Run message loop (blocks until WM_QUIT)
        MessageLoop.Run();

        // Cleanup
        OnExit();
        Container.Dispose();

        if (ApplicationConfiguration.CurrentRendererType is RendererType.RetainedDirect2D)
            D2DFactoryManager.Shutdown();

        GdiPlusRenderer.Shutdown();
    }

    protected abstract void ConfigureServices(IServiceRegistry services);
    protected virtual void Configure(ApplicationConfiguration config) { }
    protected virtual void OnExit() { }
}
