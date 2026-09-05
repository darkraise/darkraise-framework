namespace Darkraise.Win32UI.Application;

using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Mvvm;
using Darkraise.Settings;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Registration;
using Darkraise.Win32UI.Theming;

public abstract class DarkraiseApplication
{
    public static DarkraiseApplication? Current { get; private set; }
    public ServiceContainer Container { get; private set; } = null!;

    private SettingsStore? _settingsStore;
    private IApplicationSettings<ThemeState>? _themeSection;
    private DebounceDispatcher? _themeSaveDebounce;
    private CancellationTokenSource? _themeSaveCts;
    private EventHandler<DispatchExceptionEventArgs>? _dispatchExceptionHandler;

    [RequiresUnreferencedCode("Application bootstrapping uses reflection for ViewModel/View scanning.")]
    [RequiresDynamicCode("Convention-based application bootstrapping can create runtime generic view types.")]
    public void Run() => RunCore(useReflectionBootstrap: true);

    /// <summary>
    /// Starts an application that has supplied an explicit root factory and explicit
    /// <c>DataTemplateBinder.RegisterAot</c> mappings. This avoids the assembly scanning that
    /// <see cref="Run"/> retains for convention-based applications.
    /// </summary>
    public void RunAot() => RunCore(useReflectionBootstrap: false);

    // RunCore contains both modes so lifecycle setup and teardown cannot drift. The reflective calls
    // are reachable only from Run(), which is itself annotated; RunAot() takes the other branch and
    // requires ConfigureAot's explicit root/view registrations.
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The reflective bootstrap branch is exposed only through the annotated Run() method."
    )]
    [UnconditionalSuppressMessage(
        "AOT",
        "IL3050",
        Justification = "The convention bootstrap branch is exposed only through the annotated Run() method."
    )]
    private void RunCore(bool useReflectionBootstrap)
    {
        Current = this;

        // Enable dark mode for common controls (scrollbars, menus, etc.)
        // Must be called before any window creation
        Core.NativeMethods.SetPreferredAppMode(1); // 1 = AllowDark

        // Initialize message loop (includes DPI awareness)
        MessageLoop.Initialize();
        // Everything from here to Run() below is the pre-pump window. Blocking cross-thread
        // marshalers must wait it out rather than abort: work queued during startup (a debounced
        // settings save, an async load's Send) drains as soon as Run() begins.
        MessageLoop.NotifyPumpPending();
        WireExceptionHandling();

        // Create DI container
        Container = new ServiceContainer();
        Container.AddLogging(b => b.MinimumLevel(LogLevel.Debug).AddDebugSink());

        // User services first, so AddWin32UI's idempotent registrations respect consumer overrides.
        ConfigureServices(Container);
        Container.AddWin32UI();

        // Configuration
        var config = new ApplicationConfiguration();
        Configure(config);
        Controls.Window.ShutdownMode = config.ShutdownMode;

        SingleInstanceGuard? instanceGuard = null;
        if (config.SingleInstance)
        {
            instanceGuard = SingleInstanceGuard.TryAcquire($"Darkraise:{config.ApplicationName}");
            if (instanceGuard is null)
            {
                UnwireExceptionHandling();
                MessageLoop.NotifyPumpAbandoned(); // no pump will run — stop blocking marshalers waiting for one
                return; // another instance is already running
            }
        }

        // Initialize Direct2D factories
        D2DFactoryManager.Initialize();

        // Initialize theming — persisted if the app opted in, else seeded from configuration.
        if (config.PersistTheme)
        {
            if (!Container.IsRegistered(typeof(SettingsStore)))
            {
                Container.AddSettings(o =>
                {
                    if (config.SettingsFilePath is not null)
                        o.FilePath = config.SettingsFilePath;
                    o.Marshal = MessageLoop.Invoke;
                    o.TypeInfoResolver = ThemeStateJsonContext.Default; // NativeAOT-safe metadata for the theme section
                });
            }
            else
            {
                var opts = Container.GetRequiredService<SettingsOptions>();
                if (config.SettingsFilePath is not null)
                    opts.FilePath = config.SettingsFilePath;
                opts.Marshal ??= MessageLoop.Invoke;
                // Always make the theme section resolvable AOT-safely, combining with any consumer-supplied context.
                opts.TypeInfoResolver = opts.TypeInfoResolver is null
                    ? ThemeStateJsonContext.Default
                    : JsonTypeInfoResolver.Combine(ThemeStateJsonContext.Default, opts.TypeInfoResolver);
            }

            _settingsStore = Container.GetRequiredService<SettingsStore>();
            _themeSection = _settingsStore.Section<ThemeState>("theme");
            ThemeBootstrap.ApplyStartupTheme(_settingsStore, _themeSection, config);

            _themeSaveDebounce = new DebounceDispatcher(300);
            _themeSaveCts = new CancellationTokenSource();
            ThemeManager.TokensChanged += OnThemeChanged;
        }
        else
        {
            ThemeManager.Initialize(
                config.Theme,
                config.Accent,
                config.Surface,
                config.Radius,
                config.BackgroundStyle,
                windowBorderIntensity: config.WindowBorderIntensity,
                accentTitleBar: config.AccentTitleBar,
                density: config.Density
            );
        }

        // Set dark/light mode for common controls based on the EFFECTIVE theme (not config.Theme,
        // which can differ from a persisted or System-resolved theme).
        Core.NativeMethods.SetPreferredAppMode(ThemeManager.Theme == AppTheme.Dark ? 2 : 3); // 2=ForceDark, 3=ForceLight
        Core.NativeMethods.FlushMenuThemes();

        // Set up application context for DarkraiseScreen.Resolve<T>()
        DarkraiseScreen.SetApplicationContext(Container.GetRequiredService<IApplicationContext>());

        // Bootstrap (scan VMs, register views)
        var bootstrapper = new ApplicationBootstrapper();
        if (useReflectionBootstrap)
            bootstrapper.Configure(config, Container);
        else
            bootstrapper.ConfigureAot(config, Container);

        // Show root view
        var rootWindow = useReflectionBootstrap ? bootstrapper.ShowRootView() : bootstrapper.ShowRootViewAot();

        // Post-show hook (capture harnesses, automation, etc.)
        OnStarted(rootWindow);

        // Run message loop (blocks until WM_QUIT). An unhandled dispatch exception rethrows out
        // of Run() — the finally still tears the application down cleanly before it propagates.
        try
        {
            Environment.ExitCode = MessageLoop.Run();
        }
        finally
        {
            // Persistence teardown — framework-controlled (NOT in the overridable OnExit, which a
            // subclass could override without calling base).
            if (_settingsStore is not null)
            {
                ThemeManager.TokensChanged -= OnThemeChanged;
                _themeSaveCts?.Cancel();
                _settingsStore.Save();
            }

            // Cleanup
            OnExit();
            UnwireExceptionHandling();
            Container.Dispose();

            D2DFactoryManager.Shutdown();
            instanceGuard?.Dispose();
        }
    }

    private void OnThemeChanged()
    {
        if (_themeSection is null || _themeSaveDebounce is null || _settingsStore is null)
            return;

        // (1) Keep the cached section current, synchronously on the UI thread.
        ThemeBootstrap.CaptureInto(_themeSection);

        // (2) Debounced save. The store self-marshals serialize+write onto the UI thread.
        _themeSaveDebounce.Debounce(() => _settingsStore.Save(), _themeSaveCts!.Token);
    }

    internal void WireExceptionHandling()
    {
        _dispatchExceptionHandler = (_, e) => e.Handled = OnUnhandledException(e.Exception);
        MessageLoop.UnhandledDispatchException += _dispatchExceptionHandler;
    }

    internal void UnwireExceptionHandling()
    {
        if (_dispatchExceptionHandler is null)
            return;
        MessageLoop.UnhandledDispatchException -= _dispatchExceptionHandler;
        _dispatchExceptionHandler = null;
    }

    /// <summary>
    /// Called when an exception escapes an event handler, paint, layout, or marshaled callback
    /// on the UI thread. Return true to swallow the exception and keep running; the default
    /// (false) shuts the application down and rethrows the exception out of <see cref="Run"/>.
    /// </summary>
    protected virtual bool OnUnhandledException(Exception exception) => false;

    /// <summary>
    /// Requests an orderly application shutdown: the message loop exits with
    /// <paramref name="exitCode"/> and <see cref="Run"/> completes its teardown.
    /// </summary>
    public static void Shutdown(int exitCode = 0) => MessageLoop.Exit(exitCode);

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
