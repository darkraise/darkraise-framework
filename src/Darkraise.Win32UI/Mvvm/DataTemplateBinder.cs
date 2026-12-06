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
    private static readonly Dictionary<Type, Func<DarkraiseScreen, (Control Root, object View)>> _aotFactories = [];

    // Guards both maps together: a registration writes them as a pair. Factories run outside it.
    private static readonly Lock _mapsGate = new();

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
            var types = assembly.GetLoadableTypes();

            foreach (var type in types)
            {
                if (type.IsAbstract || type.IsInterface)
                    continue;

                var vmType = FindViewModelTypeArgument(type);
                if (vmType is not null)
                    BindView(vmType, type);
            }
        }
    }

    /// <summary>
    /// Registers an explicit ViewModel → View binding. This is the NativeAOT-safe path:
    /// the annotation preserves everything <see cref="CreateViewWithInstance"/> reflects on
    /// (parameterless constructor, the non-public Initialize method, and the Root property).
    /// </summary>
    public static void Register<
        TViewModel,
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
                | DynamicallyAccessedMemberTypes.NonPublicMethods
                | DynamicallyAccessedMemberTypes.PublicProperties
        )]
            TView
    >()
        where TViewModel : DarkraiseScreen
        where TView : ViewBase<TViewModel>
    {
        BindView(typeof(TViewModel), typeof(TView));
    }

    /// <summary>
    /// Registers a ViewModel → View mapping with a compile-time factory. Unlike <see cref="Register{TViewModel,TView}"/>,
    /// this path never calls <see cref="Activator"/> or reflects on <c>Initialize</c>/<c>Root</c>, so it is safe for a
    /// trimmed NativeAOT application.
    /// </summary>
    public static void RegisterAot<TViewModel, TView>()
        where TViewModel : DarkraiseScreen
        where TView : ViewBase<TViewModel>, new()
    {
        lock (_mapsGate)
        {
            _bindings[typeof(TViewModel)] = typeof(TView);
            _aotFactories[typeof(TViewModel)] = viewModel =>
            {
                var view = new TView();
                view.Initialize((TViewModel)viewModel);
                return (view.Root, view);
            };
        }
    }

    /// <summary>
    /// Binds an <see cref="AppShellViewModel"/> subclass to the framework's <see cref="AppShellView"/> for a NativeAOT
    /// application. <see cref="RegisterAot{TViewModel,TView}"/> cannot express this, because <see cref="AppShellView"/>
    /// is a view of the base class. <c>RunAot</c> binds the root shell itself; call this for a shell that is not the root.
    /// </summary>
    public static void RegisterAppShellAot<TShell>()
        where TShell : AppShellViewModel => RegisterAppShellAot(typeof(TShell));

    internal static void RegisterAppShellAot(Type shellType)
    {
        lock (_mapsGate)
        {
            _bindings[shellType] = typeof(AppShellView);
            _aotFactories[shellType] = viewModel =>
            {
                var view = new AppShellView();
                view.Initialize((AppShellViewModel)viewModel);
                return (view.Root, view);
            };
        }
    }

    internal static bool HasAotFactory(Type viewModelType)
    {
        lock (_mapsGate)
            return _aotFactories.ContainsKey(viewModelType);
    }

    internal static void SetAotFactoryForTest(Type viewModelType, Func<DarkraiseScreen, (Control Root, object View)> factory)
    {
        lock (_mapsGate)
            _aotFactories[viewModelType] = factory;
    }

    /// <summary>
    /// Non-generic registration for runtime-discovered bindings (e.g. AppShellViewModel subclasses).
    /// The view-type annotation preserves what <see cref="CreateViewWithInstance"/> reflects on, so
    /// framework views passed as <c>typeof(...)</c> literals survive NativeAOT trimming.
    /// </summary>
    internal static void Register(
        Type viewModelType,
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
                | DynamicallyAccessedMemberTypes.NonPublicMethods
                | DynamicallyAccessedMemberTypes.PublicProperties
        )]
            Type viewType
    )
    {
        ArgumentNullException.ThrowIfNull(viewModelType);
        ArgumentNullException.ThrowIfNull(viewType);
        BindView(viewModelType, viewType);
    }

    private static bool TryGetAotFactory(
        Type viewModelType,
        [MaybeNullWhen(false)] out Func<DarkraiseScreen, (Control Root, object View)> factory
    )
    {
        lock (_mapsGate)
            return _aotFactories.TryGetValue(viewModelType, out factory);
    }

    // The last registration wins, so a reflection binding must also retire an earlier compile-time factory:
    // CreateViewWithInstance consults the factories first and would otherwise keep building the older view.
    private static void BindView(Type viewModelType, Type viewType)
    {
        lock (_mapsGate)
        {
            _bindings[viewModelType] = viewType;
            _aotFactories.Remove(viewModelType);
        }
    }

    /// <summary>
    /// Gets the registered View type for a ViewModel type, or null if not registered.
    /// </summary>
    public static Type? GetViewType(Type viewModelType)
    {
        lock (_mapsGate)
            return _bindings.GetValueOrDefault(viewModelType);
    }

    /// <summary>
    /// Creates a view from an explicit <see cref="RegisterAot{TViewModel,TView}"/> mapping. A missing mapping is an
    /// error rather than a convention/reflection fallback: a NativeAOT build must root every reachable view explicitly.
    /// </summary>
    public static Control CreateRegisteredViewForModel(DarkraiseScreen viewModel) =>
        CreateRegisteredViewWithInstance(viewModel).Root;

    /// <summary>NativeAOT-safe counterpart of <see cref="CreateViewWithInstance"/>.</summary>
    public static (Control Root, object View) CreateRegisteredViewWithInstance(DarkraiseScreen viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        if (TryGetAotFactory(viewModel.GetType(), out var factory))
            return factory(viewModel);

        throw new InvalidOperationException(
            $"No NativeAOT View mapping found for ViewModel '{viewModel.GetType().Name}'. "
                + "Call DataTemplateBinder.RegisterAot<TViewModel, TView>() during startup."
        );
    }

    /// <summary>
    /// Creates and initializes a View for a ViewModel, returning the <see cref="Control"/> root.
    /// Falls back to <see cref="ViewLocator"/> convention resolution if no explicit binding exists.
    /// Throws a descriptive <see cref="InvalidOperationException"/> when no View can be resolved —
    /// a silent null here used to surface as an inexplicably blank window.
    /// </summary>
    [RequiresUnreferencedCode("View creation uses reflection. Use Register<TViewModel, TView>() for NativeAOT compatibility.")]
    [RequiresDynamicCode(
        "Convention-based view creation can close generic view types at runtime. Use RegisterAot for NativeAOT compatibility."
    )]
    public static Control? CreateViewForModel(DarkraiseScreen viewModel) => CreateViewWithInstance(viewModel).Root;

    /// <summary>
    /// Same as <see cref="CreateViewForModel"/> but also returns the view
    /// instance. Used by the bootstrapper to detect view-level interfaces
    /// (e.g. <see cref="Application.ITitleBarProvider"/>) that need to
    /// configure the Window before the body is attached.
    /// </summary>
    [RequiresUnreferencedCode("View creation uses reflection. Use Register<TViewModel, TView>() for NativeAOT compatibility.")]
    [RequiresDynamicCode(
        "Convention-based view creation can close generic view types at runtime. Use RegisterAot for NativeAOT compatibility."
    )]
    public static (Control? Root, object? View) CreateViewWithInstance(DarkraiseScreen viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        // A view registered for NativeAOT is created by its factory on every path, so the pages and dialogs of an
        // AOT application never reach the reflection below.
        if (TryGetAotFactory(viewModel.GetType(), out var aotFactory))
            return aotFactory(viewModel);

        var vmType = viewModel.GetType();
        var viewType = GetViewType(vmType) ?? ViewLocator.ResolveViewType(vmType);

        if (viewType is null)
        {
            var expectedName = vmType.Name.EndsWith("ViewModel", StringComparison.Ordinal)
                ? string.Concat(vmType.Name.AsSpan(0, vmType.Name.Length - "ViewModel".Length), "View")
                : vmType.Name + "View";
            throw new InvalidOperationException(
                $"No View found for ViewModel '{vmType.Name}'. Expected a class named '{expectedName}' "
                    + "(convention: FooViewModel in a '.ViewModels' namespace resolves to FooView in the sibling '.Views' namespace) "
                    + $"or an explicit DataTemplateBinder.Register<{vmType.Name}, TView>() call during startup."
            );
        }

        var view =
            Activator.CreateInstance(viewType)
            ?? throw new InvalidOperationException(
                $"Failed to instantiate View '{viewType.Name}' for ViewModel '{vmType.Name}'."
            );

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
