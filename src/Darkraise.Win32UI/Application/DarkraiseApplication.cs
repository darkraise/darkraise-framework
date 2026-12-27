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

public abstract class DarkraiseApplication : IDisposable
{
    public static DarkraiseApplication? Current { get; private set; }
    public ServiceContainer Container { get; private set; } = null!;

    private SettingsStore? _settingsStore;
    private IApplicationSettings<ThemeState>? _themeSection;
    private DebounceDispatcher? _settingsSaveDebounce;
    private CancellationTokenSource? _settingsSaveCts;
    private Action? _detachZoomPersistence;
    private int _themePersistenceSuspensions;
    private EventHandler<DispatchExceptionEventArgs>? _dispatchExceptionHandler;
    private readonly Queue<IReadOnlyList<string>> _heldForwards = new();
    private bool _forwardsReleased;
    private bool _drainingForwards;
    private Controls.Window? _forwardTarget;
    private Controls.WindowShowMode _forwardTargetShowMode;
    private CancellationTokenSource? _forwardListenerCts;
    private Task? _forwardListener;
    private SessionEndWindow? _sessionEndWindow;
    private bool _sessionEnded;

    /// <summary>
    /// Windows is ending the session (sign-out, restart or shutdown) and will end the process. Raised at most once, on
    /// the UI thread, before the process may be ended; a cancelled end of session raises nothing.
    /// </summary>
    public event Action? SessionEnding;

    /// <summary>
    /// Releases what the application owns. <see cref="Run()"/> and <see cref="RunAot()"/> call it when the run ends,
    /// so a later call is harmless; an override of <see cref="Dispose(bool)"/> must tolerate a second call.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the application owns when <paramref name="disposing"/> is true.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
            return;
        _settingsSaveCts?.Dispose();
        _settingsSaveCts = null;
    }

    /// <summary>
    /// The command-line arguments the application was started with: empty for <see cref="Run()"/> and
    /// <see cref="RunAot()"/>, and before a run starts.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; private set; } = [];

    [RequiresUnreferencedCode("Application bootstrapping uses reflection for ViewModel/View scanning.")]
    [RequiresDynamicCode("Convention-based application bootstrapping can create runtime generic view types.")]
    public void Run() => Run([]);

    /// <summary>Starts the application as <see cref="Run()"/> does, with <paramref name="args"/> as its
    /// <see cref="Arguments"/>.</summary>
    [RequiresUnreferencedCode("Application bootstrapping uses reflection for ViewModel/View scanning.")]
    [RequiresDynamicCode("Convention-based application bootstrapping can create runtime generic view types.")]
    public void Run(string[] args) => RunCore(useReflectionBootstrap: true, args);

    /// <summary>
    /// Starts an application that has supplied an explicit root factory and explicit
    /// <c>DataTemplateBinder.RegisterAot</c> mappings. This avoids the assembly scanning that
    /// <see cref="Run()"/> retains for convention-based applications. A root <c>AppShellViewModel</c> binds to the
    /// framework's <c>AppShellView</c> by itself; register any other shell with
    /// <c>DataTemplateBinder.RegisterAppShellAot</c>.
    /// </summary>
    public void RunAot() => RunAot([]);

    /// <summary>Starts the application as <see cref="RunAot()"/> does, with <paramref name="args"/> as its
    /// <see cref="Arguments"/>.</summary>
    public void RunAot(string[] args) => RunCore(useReflectionBootstrap: false, args);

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
    private void RunCore(bool useReflectionBootstrap, string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (CrashFolder is { } crashes)
            CrashLog.Install(crashes);
        Current = this;
        Arguments = [.. args];

        // Enable dark mode for common controls (scrollbars, menus, etc.)
        // Must be called before any window creation
        _ = Core.NativeMethods.SetPreferredAppMode(1); // 1 = AllowDark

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
                if (config.ForwardArguments)
                    ForwardToPrimary(config.ApplicationName, Arguments);
                UnwireExceptionHandling();
                Container.Dispose();
                MessageLoop.NotifyPumpAbandoned(); // no pump will run — stop blocking marshalers waiting for one
                Dispose();
                return; // another instance is already running
            }

            // Before the slower startup below, so a second launch made while this one is still coming up
            // finds a listener; what arrives is held until OnStarted has returned.
            if (config.ForwardArguments)
                StartForwardListener(config.ApplicationName);
        }

        // Initialize Direct2D factories
        D2DFactoryManager.Initialize();

        // One store and one save debouncer serve everything the framework persists: every save writes the
        // whole file, so a theme change and a zoom change landing together coalesce into one write.
        bool persistZoom = config.EnableZoom && config.PersistZoom;
        if (config.PersistTheme || persistZoom)
        {
            var resolvers = new List<IJsonTypeInfoResolver>(2);
            if (config.PersistTheme)
                resolvers.Add(ThemeStateJsonContext.Default);
            if (persistZoom)
                resolvers.Add(ZoomStateJsonContext.Default);
            _settingsStore = SettingsBootstrap.EnsureStore(Container, config, [.. resolvers]);
            _settingsSaveDebounce = new DebounceDispatcher(300);
            _settingsSaveCts = new CancellationTokenSource();
        }

        // Initialize theming — persisted if the app opted in, else seeded from configuration.
        if (config.PersistTheme)
        {
            _themeSection = _settingsStore!.Section<ThemeState>("theme");
            ThemeBootstrap.ApplyStartupTheme(_settingsStore, _themeSection, config);
            ThemeManager.TokensChanged += OnThemeChanged;
        }
        else
        {
            ThemeBootstrap.InitializeFromConfiguration(config);
        }

        // Before the root view exists, so every window is created at the start level.
        _detachZoomPersistence = ZoomBootstrap.ApplyStartup(
            config,
            persistZoom ? _settingsStore!.Section<ZoomState>("zoom") : null,
            persistZoom ? RequestSettingsSave : null
        );

        // Set dark/light mode for common controls based on the EFFECTIVE theme (not config.Theme,
        // which can differ from a persisted or System-resolved theme).
        _ = Core.NativeMethods.SetPreferredAppMode(ThemeManager.Theme == AppTheme.Dark ? 2 : 3); // 2=ForceDark, 3=ForceLight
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

        _forwardTarget = rootWindow;
        _forwardTargetShowMode = config.RootWindowShowMode;

        // Post-show hook (capture harnesses, automation, etc.)
        OnStarted(rootWindow);
        ReleaseHeldForwards();

        // Run message loop (blocks until WM_QUIT). An unhandled dispatch exception rethrows out
        // of Run() — the finally still tears the application down cleanly before it propagates.
        try
        {
            _sessionEndWindow = new SessionEndWindow(OnEndSession);
            _sessionEndWindow.Create();
            Environment.ExitCode = MessageLoop.Run();
        }
        finally
        {
            ReleaseApplication(instanceGuard);
            D2DFactoryManager.Shutdown();
        }
    }

    // Everything the application owns, released in teardown order. The process-wide Direct2D shutdown stays in
    // RunCore, after this, so a test can run it without releasing factories other tests are drawing with.
    internal void ReleaseApplication(SingleInstanceGuard? instanceGuard)
    {
        // Persistence teardown — framework-controlled (NOT in the overridable OnExit, which a
        // subclass could override without calling base).
        if (_settingsStore is not null)
        {
            ThemeManager.TokensChanged -= OnThemeChanged;
            _detachZoomPersistence?.Invoke();
            _settingsSaveCts?.Cancel();
            _settingsStore.Save();
        }

        _sessionEndWindow?.Dispose();
        _sessionEndWindow = null;
        OnExit();
        UnwireExceptionHandling();
        // Null until RunCore has created it.
        Container?.Dispose();

        // Before the guard is released, so a new primary never finds a pipe a dying one still owns.
        StopForwardListener();
        instanceGuard?.Dispose();
        Dispose();
    }

    internal void EndSessionForTest(bool ending) => OnEndSession(ending);

    private void OnEndSession(bool ending)
    {
        if (!ending || _sessionEnded)
            return;
        _sessionEnded = true;
        SessionEnding?.Invoke();
    }

    private void OnThemeChanged()
    {
        // Suspended: the cached section is left as it is too, so the save at exit writes the theme from before.
        if (_themeSection is null || _themePersistenceSuspensions > 0)
            return;

        // (1) Keep the cached section current, synchronously on the UI thread.
        ThemeBootstrap.CaptureInto(_themeSection);

        // (2) Debounced save. The store self-marshals serialize+write onto the UI thread.
        RequestSettingsSave();
    }

    /// <summary>
    /// Stops the theme from being saved while the returned scope is open: a theme change made then neither updates
    /// the saved theme nor schedules a save, and the save at exit writes the theme as it was before the scope opened.
    /// For a run that changes the theme for its own purposes and may be killed before it can put it back, such as a
    /// capture harness. Scopes nest, and disposing one twice is harmless. A change made inside a scope is not saved
    /// when the last scope closes; the next change after that is. Call it on the UI thread. Has no effect unless
    /// <see cref="ApplicationConfiguration.PersistTheme"/> is set.
    /// </summary>
    public IDisposable SuspendThemePersistence()
    {
        _themePersistenceSuspensions++;
        return new ThemePersistenceScope(this);
    }

    /// <summary>Test seam: the theme section <see cref="OnThemeChanged"/> writes into, as a persisting run sets it.</summary>
    internal void UseThemeSectionForTest(IApplicationSettings<ThemeState> section) => _themeSection = section;

    /// <summary>Test seam: runs the handler a persisting run attaches to <see cref="ThemeManager.TokensChanged"/>.</summary>
    internal void ThemeChangedForTest() => OnThemeChanged();

    private sealed class ThemePersistenceScope(DarkraiseApplication application) : IDisposable
    {
        private DarkraiseApplication? _application = application;

        public void Dispose()
        {
            if (_application is null)
                return;
            _application._themePersistenceSuspensions--;
            _application = null;
        }
    }

    private void RequestSettingsSave()
    {
        if (_settingsStore is not { } store || _settingsSaveDebounce is null || _settingsSaveCts is null)
            return;
        _settingsSaveDebounce.Debounce(() => store.Save(), _settingsSaveCts.Token);
    }

    private static void ForwardToPrimary(string applicationName, IReadOnlyList<string> args)
    {
        // Lets the primary take the foreground when it raises its window; without it Windows' foreground
        // lock leaves that window behind whatever the person launched from.
        Core.NativeMethods.AllowSetForegroundWindow(Core.NativeMethods.ASFW_ANY);
        ArgumentChannel.TrySend(ArgumentChannel.PipeNameForCurrentSession(applicationName), args, ArgumentChannel.ConnectTimeout);
    }

    private void StartForwardListener(string applicationName)
    {
        var cts = new CancellationTokenSource();
        string pipeName = ArgumentChannel.PipeNameForCurrentSession(applicationName);
        // Task.Run keeps the listener off the Win32UI synchronization context entirely; its one way back to the
        // UI thread is the BeginInvoke.
        _forwardListener = Task.Run(
            () =>
                ArgumentChannel.ListenAsync(
                    pipeName,
                    args => MessageLoop.BeginInvoke(() => ReceiveForwardedArguments(args)),
                    cts.Token
                ),
            CancellationToken.None
        );
        _forwardListenerCts = cts;
    }

    private void StopForwardListener()
    {
        if (_forwardListenerCts is not { } cts)
            return;
        cts.Cancel();
        bool stopped;
        try
        {
            stopped = _forwardListener?.Wait(TimeSpan.FromSeconds(2)) ?? true;
        }
        catch (AggregateException ex)
        {
            // The listener's own failure must not take the rest of the shutdown down with it.
            System.Diagnostics.Debug.WriteLine($"DarkraiseApplication: the forward listener failed: {ex.InnerException ?? ex}");
            stopped = true;
        }
        // A listener still unwinding keeps reading its token; disposing the source under it could throw there.
        if (stopped)
            cts.Dispose();
        _forwardListenerCts = null;
        _forwardListener = null;
    }

    internal void WireExceptionHandling()
    {
        _dispatchExceptionHandler = (_, e) =>
        {
            try
            {
                e.Handled = OnUnhandledException(e.Exception);
            }
            finally
            {
                // Now, not when it leaves Run(): the teardown before that could fail too and take its place.
                if (!e.Handled)
                    CrashLog.Write(e.Exception);
            }
        };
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
    /// (false) writes it into <see cref="CrashFolder"/>, shuts the application down and rethrows the exception out of
    /// <see cref="Run()"/>, where the process ends with <see cref="CrashLog.ExitCode"/> unless the caller catches it.
    /// </summary>
    protected virtual bool OnUnhandledException(Exception exception) => false;

    /// <summary>
    /// Where an error that ends the application is written; no window is shown for it. See <see cref="CrashLog"/>. Null
    /// leaves such errors to the runtime, as without this class.
    /// </summary>
    protected virtual string? CrashFolder => CrashLog.DefaultFolder;

    /// <summary>
    /// Requests an orderly application shutdown: the message loop exits with
    /// <paramref name="exitCode"/> and <see cref="Run()"/> completes its teardown.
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

    /// <summary>
    /// Called on the UI thread with the arguments a second launch forwarded
    /// (<see cref="ApplicationConfiguration.ForwardArguments"/>), after <see cref="OnStarted"/> has returned and
    /// after the root window has been brought to the front. Never called with an empty list.
    /// </summary>
    protected virtual void OnArgumentsForwarded(IReadOnlyList<string> args) { }

    // On the UI thread. Holds what arrives before OnStarted has returned, so a host never sees a forward
    // before its own startup is done.
    internal void ReceiveForwardedArguments(IReadOnlyList<string> args)
    {
        _heldForwards.Enqueue(args);
        if (_forwardsReleased)
            DrainHeldForwards();
    }

    internal void ReleaseHeldForwards()
    {
        _forwardsReleased = true;
        DrainHeldForwards();
    }

    internal void DispatchForwardedArguments(IReadOnlyList<string> args)
    {
        if (_forwardTarget is { } window && _forwardTargetShowMode != Controls.WindowShowMode.Hidden)
            window.Activate();
        if (args.Count > 0)
            OnArgumentsForwarded(args);
    }

    private void DrainHeldForwards()
    {
        // A forward that arrives while one is being handled (a nested pump inside the handler) waits its turn,
        // so forwards are handled in the order they arrived.
        if (_drainingForwards)
            return;
        _drainingForwards = true;
        try
        {
            while (_heldForwards.TryDequeue(out var next))
                DispatchForwardedArguments(next);
        }
        finally
        {
            _drainingForwards = false;
        }
    }

    protected virtual void OnExit() { }
}
