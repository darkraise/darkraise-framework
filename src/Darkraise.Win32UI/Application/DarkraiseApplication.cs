namespace Darkraise.Win32UI.Application;

using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Mvvm;
using Darkraise.Settings;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

public abstract class DarkraiseApplication
{
    public static DarkraiseApplication? Current { get; private set; }
    public ServiceContainer Container { get; private set; } = null!;

    private SettingsStore? _settingsStore;
    private IApplicationSettings<ThemeState>? _themeSection;
    private DebounceDispatcher? _themeSaveDebounce;
    private CancellationTokenSource? _themeSaveCts;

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
        Container.Dispose();

        D2DFactoryManager.Shutdown();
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
