namespace Darkraise.Win32UI.Mvvm;

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Registry mapping ViewModel types to View types for conductor/navigation scenarios.
/// Supports both explicit registration and assembly scanning.
/// For NativeAOT, use explicit <see cref="Register{TViewModel,TView}"/> calls.
/// </summary>
public static class DataTemplateBinder
{
    private static readonly Dictionary<Type, Type> _bindings = [];

    /// <summary>
    /// Scans assemblies and registers all concrete <see cref="ViewBase{T}"/> subtypes.
    /// </summary>
    [RequiresUnreferencedCode(
        "Scans assembly types via reflection. Use Register<TViewModel, TView>() for NativeAOT compatibility."
    )]
    public static void ScanAndRegister(params Assembly[] assemblies)
    {
        foreach (var assembly in assemblies)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t is not null).ToArray()!;
            }

            foreach (var type in types)
            {
                if (type.IsAbstract || type.IsInterface)
                    continue;

                var vmType = FindViewModelTypeArgument(type);
                if (vmType is not null)
                    _bindings[vmType] = type;
            }
        }
    }

    /// <summary>
    /// Registers an explicit ViewModel → View binding.
    /// </summary>
    public static void Register<TViewModel, TView>()
        where TViewModel : DarkraiseScreen
        where TView : ViewBase<TViewModel>
    {
        _bindings[typeof(TViewModel)] = typeof(TView);
    }

    /// <summary>Non-generic registration for runtime-discovered bindings (e.g. AppShellViewModel subclasses).</summary>
    internal static void Register(Type viewModelType, Type viewType)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);
        ArgumentNullException.ThrowIfNull(viewType);
        _bindings[viewModelType] = viewType;
    }

    /// <summary>
    /// Gets the registered View type for a ViewModel type, or null if not registered.
    /// </summary>
    public static Type? GetViewType(Type viewModelType)
    {
        _bindings.TryGetValue(viewModelType, out var viewType);
        return viewType;
    }

    /// <summary>
    /// Creates and initializes a View for a ViewModel, returning the <see cref="Control"/> root.
    /// Falls back to <see cref="ViewLocator"/> convention resolution if no explicit binding exists.
    /// Returns null if no View can be resolved.
    /// </summary>
    [RequiresUnreferencedCode("View creation uses reflection. Use Register<TViewModel, TView>() for NativeAOT compatibility.")]
    public static Control? CreateViewForModel(DarkraiseScreen viewModel) => CreateViewWithInstance(viewModel).Root;

    /// <summary>
    /// Same as <see cref="CreateViewForModel"/> but also returns the view
    /// instance. Used by the bootstrapper to detect view-level interfaces
    /// (e.g. <see cref="Application.ITitleBarProvider"/>) that need to
    /// configure the Window before the body is attached.
    /// </summary>
    [RequiresUnreferencedCode("View creation uses reflection. Use Register<TViewModel, TView>() for NativeAOT compatibility.")]
    public static (Control? Root, object? View) CreateViewWithInstance(DarkraiseScreen viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        var viewType = GetViewType(viewModel.GetType()) ?? ViewLocator.ResolveViewType(viewModel.GetType());

        if (viewType is null)
            return (null, null);

        var view = Activator.CreateInstance(viewType);
        if (view is null)
            return (null, null);

        var initMethod = viewType.GetMethod("Initialize", BindingFlags.Instance | BindingFlags.NonPublic);
        initMethod?.Invoke(view, [viewModel]);

        var rootProp = viewType.GetProperty("Root");
        return (rootProp?.GetValue(view) as Control, view);
    }

    private static Type? FindViewModelTypeArgument(Type type)
    {
        var baseType = type.BaseType;
        while (baseType is not null)
        {
            if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(ViewBase<>))
                return baseType.GetGenericArguments()[0];

            baseType = baseType.BaseType;
        }
        return null;
    }
}
