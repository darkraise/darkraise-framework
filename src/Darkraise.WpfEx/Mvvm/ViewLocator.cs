using System.Collections.Concurrent;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace Darkraise.WpfEx;

/// <summary>
/// Convention-based View locator that resolves View types for ViewModel instances.
/// Convention: <c>FooViewModel</c> → <c>FooView</c>, namespace <c>.ViewModels.</c> → <c>.Views.</c>.
/// </summary>
public static class ViewLocator
{
    private static readonly List<Assembly> _assemblies = [];
    private static readonly ConcurrentDictionary<Type, Type?> _cache = new();
    private static readonly Dictionary<Type, Type> _overrides = [];
    private static readonly object _lock = new();

    /// <summary>
    /// Registers an assembly to search for View types.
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
    /// Registers multiple assemblies to search for View types.
    /// </summary>
    public static void AddAssemblies(IEnumerable<Assembly> assemblies)
    {
        lock (_lock)
        {
            foreach (var assembly in assemblies)
            {
                if (!_assemblies.Contains(assembly))
                    _assemblies.Add(assembly);
            }
        }
        _cache.Clear();
    }

    /// <summary>
    /// Registers an explicit View type for a ViewModel type, bypassing convention.
    /// </summary>
    public static void Register<TViewModel, TView>()
        where TView : UIElement
    {
        lock (_lock)
        {
            _overrides[typeof(TViewModel)] = typeof(TView);
        }
        _cache.TryRemove(typeof(TViewModel), out _);
    }

    /// <summary>
    /// Resolves the View type for a ViewModel type using naming conventions.
    /// Returns null if no matching View is found.
    /// </summary>
    public static Type? LocateViewType(Type viewModelType)
    {
        return _cache.GetOrAdd(viewModelType, ResolveCore);
    }

    /// <summary>
    /// Creates and returns a View instance for the given ViewModel.
    /// Falls back to a TextBlock with an error message if no View is found.
    /// </summary>
    public static UIElement LocateForModel(object viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        var viewType = LocateViewType(viewModel.GetType());
        if (viewType is null)
            return new TextBlock
            {
                Text = $"Cannot find view for {viewModel.GetType().FullName}.",
                Margin = new Thickness(8),
                TextWrapping = TextWrapping.Wrap,
            };

        try
        {
            return (UIElement)Activator.CreateInstance(viewType)!;
        }
        catch (Exception ex)
        {
            return new TextBlock
            {
                Text = $"Error creating view {viewType.FullName}: {ex.Message}",
                Margin = new Thickness(8),
                TextWrapping = TextWrapping.Wrap,
            };
        }
    }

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

        foreach (var assembly in assemblies)
        {
            var viewType = assembly.GetType(viewTypeName);
            if (viewType is not null && typeof(UIElement).IsAssignableFrom(viewType))
                return viewType;
        }

        // Fallback: check the ViewModel's own assembly
        if (!assemblies.Contains(viewModelType.Assembly))
        {
            var viewType = viewModelType.Assembly.GetType(viewTypeName);
            if (viewType is not null && typeof(UIElement).IsAssignableFrom(viewType))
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
