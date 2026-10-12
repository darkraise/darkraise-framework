using Darkraise.Extensions;

namespace Darkraise.Win32UI.Application;

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Mvvm;

internal class ApplicationBootstrapper
{
    private ServiceContainer _container = null!;
    private ApplicationConfiguration _config = null!;
    private Type? _rootViewModelType;
    private Func<IServiceResolver, DarkraiseScreen>? _rootViewModelFactory;

    [RequiresUnreferencedCode("Scans assemblies for ViewModels and Views via reflection.")]
    public void Configure(ApplicationConfiguration config, ServiceContainer container)
    {
        _container = container;
        _config = config;

        // Scan assemblies for ViewModels
        var assemblies =
            config.Assemblies.Length > 0 ? config.Assemblies : [Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly()];

        ViewLocator.SetAssemblies(assemblies);

        foreach (var assembly in assemblies)
        {
            ScanViewModels(assembly);
        }

        // Register DataTemplate bindings
        DataTemplateBinder.ScanAndRegister(assemblies);
        AppShellRegistration.RegisterFrameworkShellViews(assemblies);
    }

    /// <summary>Configures an explicit NativeAOT bootstrap. No assembly or attribute scanning occurs.</summary>
    public void ConfigureAot(ApplicationConfiguration config, ServiceContainer container)
    {
        _container = container;
        _config = config;
        _rootViewModelFactory =
            config.RootViewModelFactory
            ?? throw new InvalidOperationException("NativeAOT bootstrap requires ApplicationConfiguration.RootViewModelFactory.");

        // The shell's content pages are a framework view no application registers itself.
        DataTemplateBinder.RegisterAot<ShellContentPage, ShellContentPageView>();
    }

    [RequiresUnreferencedCode("Scans assembly types via reflection.")]
    private void ScanViewModels(Assembly assembly)
    {
        foreach (var type in assembly.GetLoadableTypes())
        {
            var attr = type.GetCustomAttribute<ViewModelAttribute>();
            if (attr is null)
                continue;

            // Register in DI — but never overwrite an app-supplied registration. The scan runs
            // AFTER the app's ConfigureServices and the container's registration map is last-wins,
            // so registering unconditionally would silently replace an AOT-safe factory delegate
            // with a type registration that resolves via reflective constructor injection —
            // which NativeAOT trimming breaks for view models whose constructor metadata was
            // never rooted ("No public constructor found" at startup).
            if (!_container.IsRegistered(type))
                _container.Register(type, type, attr.Lifetime);

            // Track root
            if (attr is RootViewModelAttribute || attr.IsRoot)
                _rootViewModelType = type;
        }
    }

    [RequiresUnreferencedCode("Creates Views via reflection.")]
    [RequiresDynamicCode("Convention-based View creation can close generic View types at runtime.")]
    public Window ShowRootView()
    {
        if (_rootViewModelType is null)
            throw new InvalidOperationException("No [RootViewModel] found. Mark one ViewModel with [RootViewModel].");

        var rootVm = (DarkraiseScreen)_container.GetRequiredService(_rootViewModelType);
        return ShowRootViewCore(rootVm, () => DataTemplateBinder.CreateViewWithInstance(rootVm));
    }

    /// <summary>Creates the explicitly configured root and its explicitly registered view without reflection.</summary>
    public Window ShowRootViewAot()
    {
        var rootVm =
            _rootViewModelFactory?.Invoke(_container)
            ?? throw new InvalidOperationException("NativeAOT bootstrap did not produce a root ViewModel.");
        BindAotShell(rootVm);
        return ShowRootViewCore(rootVm, () => DataTemplateBinder.CreateRegisteredViewWithInstance(rootVm));
    }

    // A root AppShellViewModel subclass shows the framework's AppShellView unless the application registered its
    // own view for it.
    internal static void BindAotShell(DarkraiseScreen rootVm)
    {
        if (rootVm is AppShellViewModel && !DataTemplateBinder.HasAotFactory(rootVm.GetType()))
            DataTemplateBinder.RegisterAppShellAot(rootVm.GetType());
    }

    private Window ShowRootViewCore(DarkraiseScreen rootVm, Func<(Control? Root, object? View)> createRootView)
    {
        // The shell's DisplayName is the app title (used for the window caption + title bar). Default it
        // from the configured ApplicationName so apps set the name once, in ApplicationConfiguration.
        if (rootVm.DisplayName.Length == 0 && _config.ApplicationName.Length > 0)
            rootVm.DisplayName = _config.ApplicationName;

        // Apply the configured AppIcon to the title-bar brand BEFORE the title bar is built
        // (CreateTitleBar reads TitleIcon once, with no change notification). Explicit TitleIcon wins.
        if (rootVm is AppShellViewModel shell && shell.TitleIcon is null && _config.AppIcon is not null)
            shell.TitleIcon = _config.AppIcon.CreateControl();

        var window = new Window
        {
            Title = rootVm.DisplayName.Length > 0 ? rootVm.DisplayName : "Darkraise Win32UI",
            Width = _config.WindowWidth,
            Height = _config.WindowHeight,
            ShowMode = _config.RootWindowShowMode,
        };

        Control? rootControl = null;
        object? viewInstance = null;
        try
        {
            (rootControl, viewInstance) = createRootView();
        }
        catch (Exception ex)
        {
            window.Add(
                new Label
                {
                    Text = $"View creation error: {ex.GetType().Name}: {ex.Message}",
                    X = 20,
                    Y = 20,
                    Width = 1100,
                    Height = 60,
                }
            );
        }

        // The root view or ViewModel may opt into a custom titlebar + chrome
        // by implementing ITitleBarProvider. Chrome is configured first so the
        // titlebar reads the active colors during layout.
        if (FindTitleBarProvider(viewInstance, rootVm) is { } provider)
        {
            provider.ConfigureChrome(window.Chrome);
            window.TitleBar = provider.CreateTitleBar();
            if (string.IsNullOrEmpty(window.TitleBar.Title) && window.Title.Length > 0)
                window.TitleBar.Title = window.Title;
        }

        if (rootControl is not null)
            window.Add(rootControl);

        window.Show();
        window.SetAppIcon(_config.AppIcon);
        rootVm.CloseAction = _ => window.Close();
        _ = ObserveActivation(rootVm.ActivateAsync());
        return window;
    }

    /// <summary>
    /// Routes a fire-and-forget activation's failure to the UI thread's dispatch-exception
    /// boundary instead of silently discarding it.
    /// </summary>
    internal static Task ObserveActivation(Task activation) =>
        activation.ContinueWith(
            t =>
            {
                if (t.Exception?.GetBaseException() is { } ex)
                    MessageLoop.BeginInvoke(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw());
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

    private static ITitleBarProvider? FindTitleBarProvider(object? viewInstance, DarkraiseScreen viewModel)
    {
        if (viewInstance is ITitleBarProvider vp)
            return vp;
        if (viewModel is ITitleBarProvider mp)
            return mp;
        return null;
    }
}
