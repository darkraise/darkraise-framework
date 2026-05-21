namespace Darkraise.Win32UI.Application;

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.DependencyInjection;
using Darkraise.Dialogs;
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

internal class ApplicationBootstrapper
{
    private ServiceContainer _container = null!;
    private Type? _rootViewModelType;

    [RequiresUnreferencedCode("Scans assemblies for ViewModels and Views via reflection.")]
    public void Configure(ApplicationConfiguration config, ServiceContainer container)
    {
        _container = container;

        // Register core Win32UI services
        _container.AddSingleton<IDialogService>(r => new Dialogs.DialogService());

        // Scan assemblies for ViewModels
        var assemblies = config.Assemblies.Length > 0
            ? config.Assemblies
            : [Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly()];

        ViewLocator.SetAssemblies(assemblies);

        foreach (var assembly in assemblies)
        {
            ScanViewModels(assembly);
        }

        // Register DataTemplate bindings
        DataTemplateBinder.ScanAndRegister(assemblies);
    }

    [RequiresUnreferencedCode("Scans assembly types via reflection.")]
    private void ScanViewModels(Assembly assembly)
    {
        foreach (var type in assembly.GetTypes())
        {
            var attr = type.GetCustomAttribute<ViewModelAttribute>();
            if (attr is null) continue;

            // Register in DI
            _container.Register(type, type, attr.Lifetime);

            // Track root
            if (attr is RootViewModelAttribute || attr.IsRoot)
                _rootViewModelType = type;
        }
    }

    [RequiresUnreferencedCode("Creates Views via reflection.")]
    public Window ShowRootView()
    {
        if (_rootViewModelType is null)
            throw new InvalidOperationException("No [RootViewModel] found. Mark one ViewModel with [RootViewModel].");

        var rootVm = (DarkraiseScreen)_container.GetRequiredService(_rootViewModelType);

        // Create the main window
        var window = new Window
        {
            Title = rootVm.DisplayName.Length > 0 ? rootVm.DisplayName : "Darkraise Win32UI",
            Width = 1200,
            Height = 800,
        };

        // Create the view for the root ViewModel
        try
        {
            var (rootControl, viewInstance) = DataTemplateBinder.CreateViewWithInstance(rootVm);
            if (rootControl is not null)
            {
                // Views implementing ITitleBarProvider can opt into the
                // custom-titlebar window mode. The bootstrapper picks up the
                // titlebar from the view object (not the Root control) and
                // assigns it to Window.TitleBar before the body is added.
                if (viewInstance is ITitleBarProvider tbp && tbp.GetTitleBar() is { } tb)
                {
                    window.TitleBar = tb;
                    window.TitleBarHeight = tbp.GetTitleBarHeight();
                }
                window.Add(rootControl);
            }
        }
        catch (Exception ex)
        {
            window.Add(new Label { Text = $"View creation error: {ex.GetType().Name}: {ex.Message}", X = 20, Y = 20, Width = 1100, Height = 60 });
        }

        window.Show();

        // Activate the ViewModel
        _ = rootVm.ActivateAsync();

        return window;
    }
}
