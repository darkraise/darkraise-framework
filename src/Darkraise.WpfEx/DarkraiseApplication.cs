using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Settings;

namespace Darkraise.WpfEx;

/// <summary>
/// Base application class for Darkraise WPF applications with built-in
/// DI, logging, single-instance support, and exception handling.
/// </summary>
public class DarkraiseApplication : Application
{
    private ISimpleLogger? _logger;
    private ResourceMutex? _resourceMutex;
    private ApplicationBootstrapper? _bootstrapper;
    private readonly List<Assembly> _assemblySource;
    private const string ConfigFileName = "app_settings.json";

    /// <summary>
    /// Gets the service container.
    /// </summary>
    public ServiceContainer Container =>
        _bootstrapper?.Container ?? throw new InvalidOperationException("Container is not initialized");

#pragma warning disable CS8618
    /// <summary>
    /// Gets the current DarkraiseApplication instance.
    /// </summary>
    public static new DarkraiseApplication Current { get; private set; }
#pragma warning restore CS8618

    /// <summary>
    /// Gets or sets the application configuration.
    /// </summary>
    public ApplicationConfiguration? Configuration { get; set; }

    /// <summary>
    /// Creates a new DarkraiseApplication instance.
    /// </summary>
    public DarkraiseApplication()
    {
        Current = this;
        _assemblySource = [GetType().Assembly, Assembly.GetExecutingAssembly()];

        DispatcherUnhandledException += HandleDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += HandleUnhandledDomainException;
        // After the handler above, which writes to the application's own log: this one ends the process.
        if (CrashFolder is { } crashes)
            CrashLog.Install(crashes, () => Environment.Exit(ApplicationExitCodes.UnhandledException));
        TaskScheduler.UnobservedTaskException += HandleUnobservedTaskException;

        Exit += (s, e) =>
        {
            try
            {
                Container.GetService<SettingsStore>()?.Save();
                SaveConfiguration();
            }
            catch { }

            _logger?.Debug($"Application exits with code {e.ApplicationExitCode}");

            _resourceMutex?.Dispose();

            if (e.ApplicationExitCode == ApplicationExitCodes.Restart)
            {
                var fileName = Process.GetCurrentProcess().MainModule?.FileName;
                if (fileName is null)
                {
                    return;
                }
                _logger?.Debug("Restarting...");
                Process.Start(fileName);
            }
        };
    }

    /// <summary>
    /// Where an error that ends the application is written; no window is shown for it, and the exit code is
    /// <see cref="ApplicationExitCodes.UnhandledException"/>. See <see cref="CrashLog"/>. Null leaves such errors to the
    /// runtime. Read in the constructor.
    /// </summary>
    protected virtual string? CrashFolder => CrashLog.DefaultFolder;

    /// <summary>
    /// Override to configure additional services in the DI container.
    /// </summary>
    /// <param name="services">The service registry to configure.</param>
    protected virtual void ConfigureServices(IServiceRegistry services) { }

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        LoadConfiguration();

        if (Configuration!.SingleInstance)
        {
            _resourceMutex = ResourceMutex.Create(
                Configuration.InstanceId ?? Configuration.ApplicationName,
                Configuration.ApplicationName,
                Configuration.UseGlobalMutex
            );
        }

        if (_resourceMutex is not null && !_resourceMutex.IsLocked)
        {
            Shutdown(ApplicationExitCodes.SingleInstanceDetected);
            return;
        }

        _bootstrapper = new ApplicationBootstrapper { AssemblySourceSelector = () => _assemblySource };
        _bootstrapper.Configure(Configuration, ConfigureServices);

        _logger = Container.GetService<ISimpleLoggerFactory>()?.CreateLogger<DarkraiseApplication>();
        _logger?.Debug("Application is starting...");

        _bootstrapper.ShowRootView();
    }

    private void HandleUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.Error("Exception in Task", e.Exception);
        e.SetObserved();
    }

    private void HandleUnhandledDomainException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.IsTerminating)
        {
            _logger?.Error("An exception in the current AppDomain will terminate your application.");
        }
        _logger?.Error("Exception in AppDomain", (Exception)e.ExceptionObject);
    }

    /// <summary>
    /// Handles unhandled exceptions from the WPF Dispatcher.
    /// Override to customize exception handling. The base implementation logs the error
    /// but does not set <c>e.Handled</c>, allowing derived classes to decide.
    /// </summary>
    protected virtual void HandleDispatcherUnhandledException(
        object sender,
        System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e
    )
    {
        _logger?.Error("Exception in Dispatcher", e.Exception);
    }

    private void LoadConfiguration()
    {
        if (!File.Exists(ConfigFileName))
        {
            Configuration ??= new();
            SaveConfiguration();
        }
        else
        {
            Configuration =
                JsonSerializer.Deserialize<ApplicationConfiguration>(File.ReadAllText(ConfigFileName))
                ?? new ApplicationConfiguration();
        }
    }

    private void SaveConfiguration()
    {
        File.WriteAllText(ConfigFileName, JsonSerializer.Serialize(Configuration));
    }
}
