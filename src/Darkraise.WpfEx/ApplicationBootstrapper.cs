using System.Reflection;
using System.Windows;
using Darkraise.DependencyInjection;
using Darkraise.Dialogs;
using Darkraise.Logging;
using Darkraise.Mvvm;

namespace Darkraise.WpfEx;

/// <summary>
/// Application bootstrapper that sets up DI, scans ViewModels,
/// registers DataTemplates, and shows the root view.
/// </summary>
internal class ApplicationBootstrapper
{
    private Type? _rootViewModelType;
    private ServiceContainer? _container;
    private ISimpleLogger? _logger;
    private Assembly[] _assemblies = [];

    /// <summary>
    /// Gets the service container.
    /// </summary>
    public ServiceContainer? Container => _container;

    /// <summary>
    /// Gets or sets the function to select assemblies for ViewModel scanning.
    /// </summary>
    public Func<IEnumerable<Assembly>>? AssemblySourceSelector;

    /// <summary>
    /// Configures the bootstrapper with the specified configuration and services.
    /// </summary>
    public void Configure(ApplicationConfiguration config, Action<IServiceRegistry> configureServices)
    {
        _container = new ServiceContainer();

        // Add core services
        _container.RegisterInstance(typeof(IWindowManager), new WindowManager());
        if (config.UseOverlayDialogs)
        {
            _container.AddSingleton<IWpfDialogService, OverlayDialogService>();
            _container.Register(
                typeof(IDialogService),
                r => r.GetRequiredService<IWpfDialogService>(),
                ServiceLifetime.Singleton
            );
        }
        else
        {
            _container.AddSingleton<IWpfDialogService, WindowDialogService>();
            _container.Register(
                typeof(IDialogService),
                r => r.GetRequiredService<IWpfDialogService>(),
                ServiceLifetime.Singleton
            );
        }

        if (config.UseSoftwareRendering)
        {
            // Opt out of GPU compositing — useful over remote desktop and on drivers whose
            // hardware path misrenders. Previously this setting was documented but ignored.
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }

        if (config.UseDefaultLogConfiguration)
        {
            _container.AddLogging(builder => builder.MinimumLevel(LogLevel.Debug).AddDebugSink());
        }

        _logger = _container.GetService<ISimpleLoggerFactory>()?.CreateLogger<ApplicationBootstrapper>();

        // An explicit assembly list wins; the selector and then the defaults fill in. Before
        // this, Configuration.Assemblies was documented as the way to control scanning and had
        // no effect at all.
        if (config.Assemblies.Length > 0)
            _assemblies = config.Assemblies;
        else
        {
            AssemblySourceSelector ??= () => [GetType().Assembly, Assembly.GetExecutingAssembly()];
            _assemblies = AssemblySourceSelector().ToArray();
        }

        // Register assemblies with ViewLocator
        ViewLocator.AddAssemblies(_assemblies);

        try
        {
            var viewModelRegistrations = ViewModelDetector.ScanViewModels(_assemblies);
            var rootRegistrations = viewModelRegistrations.Where(r => r.IsRoot).ToList();

            if (rootRegistrations.Count == 0)
            {
                HandleViewModelException(
                    "There is no view model with RootViewModelAttribute. Check your ViewModel registrations."
                );
                return;
            }

            if (rootRegistrations.Count > 1)
            {
                HandleViewModelException(
                    "There is more than one view model with RootViewModelAttribute. Only one root ViewModel is allowed."
                );
                return;
            }

            _rootViewModelType =
                rootRegistrations[0].ViewModelType ?? throw new InvalidOperationException("Root ViewModel type is null.");
            _container.Register(_rootViewModelType, _rootViewModelType, ServiceLifetime.Singleton);

            if (config.AutoRegisterDefaultViewModels)
            {
                foreach (var registration in viewModelRegistrations.Where(r => !r.IsRoot))
                {
                    _container.Register(registration.ViewModelType, registration.ViewModelType, registration.ServiceLifetime);
                }
            }
        }
        catch (Exception ex)
        {
            HandleViewModelException($"Unexpected error while scanning ViewModels: {ex.Message}");
            return;
        }

        configureServices(_container);

        DarkraiseScreen.SetApplicationContext(new WpfApplicationContext(_container));
    }

    /// <summary>
    /// Generates DataTemplates and shows the root view.
    /// Must be called after <see cref="Configure"/>.
    /// </summary>
    public void ShowRootView()
    {
        if (_rootViewModelType is null || _container is null)
            return;

        // Generate DataTemplates for all ViewModel-View pairs
        DataTemplateBinder.GenerateDataTemplates(_assemblies);

        // Resolve the root ViewModel and show it via WindowManager
        var rootModel = _container.GetRequiredService(_rootViewModelType);
        var windowManager = _container.GetRequiredService<IWindowManager>();
        windowManager.ShowWindowAsync(rootModel);

        // Activate the root ViewModel
        if (rootModel is DarkraiseScreen screen)
            screen
                .ActivateAsync()
                .ContinueWith(
                    t =>
                        System.Diagnostics.Debug.WriteLine(
                            $"Root ViewModel activation failed: {t.Exception?.GetBaseException()}"
                        ),
                    System.Threading.CancellationToken.None,
                    System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted,
                    System.Threading.Tasks.TaskScheduler.Default
                );
    }

    private void HandleViewModelException(string error)
    {
        _logger?.Error(error);
        DarkraiseApplication.Current?.Shutdown(ApplicationExitCodes.ViewModelError);
    }
}
