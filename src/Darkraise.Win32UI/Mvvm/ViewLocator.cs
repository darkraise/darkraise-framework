namespace Darkraise.Win32UI.Mvvm;

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Convention-based view resolver: <c>FooViewModel</c> → <c>FooView</c>,
/// namespace <c>.ViewModels.</c> → <c>.Views.</c>.
/// </summary>
public static class ViewLocator
{
    private static readonly List<Assembly> _assemblies = [];
    private static readonly ConcurrentDictionary<Type, Type?> _cache = new();
    private static readonly Dictionary<Type, Type> _overrides = [];
    private static readonly object _lock = new();

    /// <summary>
    /// Registers assemblies to search for View types.
    /// </summary>
    public static void SetAssemblies(params Assembly[] assemblies)
    {
        lock (_lock)
        {
            _assemblies.Clear();
            foreach (var a in assemblies)
            {
                if (!_assemblies.Contains(a))
                    _assemblies.Add(a);
            }
        }
        _cache.Clear();
    }

    /// <summary>
    /// Adds an assembly to the search list without replacing existing entries.
    /// </summary>
    public static void AddAssembly(Assembly assembly)
    {
        lock (_lock)
        {
            if (!_assemblies.Contains(assembly))
                _assemblies.Add(assembly);
        }
        _cache.Clear();
    }

    /// <summary>
    /// Registers an explicit override: <typeparamref name="TViewModel"/> → <typeparamref name="TView"/>.
    /// </summary>
    public static void Register<
        TViewModel,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView
    >()
        where TViewModel : DarkraiseScreen
        where TView : ViewBase<TViewModel>
    {
        lock (_lock)
        {
            _overrides[typeof(TViewModel)] = typeof(TView);
        }
        _cache.TryRemove(typeof(TViewModel), out _);
    }

    /// <summary>
    /// Resolves the View type for a ViewModel type.
    /// Returns null if no matching View is found.
    /// </summary>
    [RequiresUnreferencedCode(
        "View resolution uses reflection to scan assemblies. Use Register<TViewModel, TView>() for NativeAOT compatibility."
    )]
    public static Type? ResolveViewType(Type viewModelType) => _cache.GetOrAdd(viewModelType, ResolveCore);

    /// <summary>
    /// Creates and initializes a View for a given ViewModel instance.
    /// Returns null if no matching View is found.
    /// </summary>
    [RequiresUnreferencedCode("View creation uses reflection. Use Register<TViewModel, TView>() for NativeAOT compatibility.")]
    public static Control? CreateView(DarkraiseScreen viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        var viewType = ResolveViewType(viewModel.GetType());
        if (viewType is null)
            return null;

        var view = Activator.CreateInstance(viewType);
        if (view is null)
            return null;

        var initMethod = viewType.GetMethod("Initialize", BindingFlags.Instance | BindingFlags.NonPublic);
        initMethod?.Invoke(view, [viewModel]);

        var rootProp = viewType.GetProperty("Root");
        return rootProp?.GetValue(view) as Control;
    }

    [RequiresUnreferencedCode("Scans assembly types via reflection.")]
    private static Type? ResolveCore(Type viewModelType)
    {
        lock (_lock)
        {
            if (_overrides.TryGetValue(viewModelType, out var overrideType))
                return overrideType;
        }

        var viewTypeName = TransformName(viewModelType);

        Assembly[] assemblies;
        lock (_lock)
        {
            assemblies = [.. _assemblies];
        }

        // Try exact qualified name first (fast path)
        foreach (var assembly in assemblies)
        {
            var viewType = assembly.GetType(viewTypeName);
            if (viewType is not null)
                return viewType;
        }

        // Fallback: search by simple name across all types
        var viewSimpleName = viewTypeName.Contains('.') ? viewTypeName[(viewTypeName.LastIndexOf('.') + 1)..] : viewTypeName;
        foreach (var assembly in assemblies)
        {
            var viewType = Array.Find(assembly.GetTypes(), t => t.Name == viewSimpleName);
            if (viewType is not null)
                return viewType;
        }

        // Also check the ViewModel's own assembly if not already scanned
        if (!assemblies.Contains(viewModelType.Assembly))
        {
            var viewType =
                viewModelType.Assembly.GetType(viewTypeName)
                ?? Array.Find(viewModelType.Assembly.GetTypes(), t => t.Name == viewSimpleName);
            if (viewType is not null)
                return viewType;
        }

        return null;
    }

    private static string TransformName(Type viewModelType)
    {
        var fullName = viewModelType.FullName!;
        var viewName = fullName.Replace(".ViewModels.", ".Views.");

        if (viewName.EndsWith("ViewModel", StringComparison.Ordinal))
            viewName = viewName[..^"Model".Length]; // FooViewModel → FooView

        return viewName;
    }
}
