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

        // Create the view for the root ViewModel
        var rootControl = DataTemplateBinder.CreateViewForModel(rootVm);

        // Create the main window
        var window = new Window
        {
            Title = rootVm.DisplayName,
            Width = 1200,
            Height = 800,
        };

        if (rootControl is not null)
            window.Add(rootControl);

        window.Show();

        // Activate the ViewModel
        _ = rootVm.ActivateAsync();

        return window;
    }
}
