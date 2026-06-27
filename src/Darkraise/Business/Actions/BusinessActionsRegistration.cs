using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.DataProvider;
using Darkraise.DependencyInjection;

namespace Darkraise.Business.Actions;

/// <summary>
/// Extension methods for registering business actions with Darkraise's ServiceContainer.
/// </summary>
public static class BusinessActionsRegistration
{
    /// <summary>
    /// Registers all business action types from the specified assembly.
    /// </summary>
    /// <typeparam name="TContext">The bounded context type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="assembly">The assembly to scan for business actions.</param>
    /// <param name="lifetime">The service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    [RequiresUnreferencedCode(
        "Discovers business actions by scanning assembly types via reflection. Register actions explicitly with "
            + "AddBusinessAction for trimming and AOT."
    )]
    public static IServiceRegistry AddBusinessActions<TContext>(
        this IServiceRegistry registry,
        Assembly assembly,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
        where TContext : IBoundedContext
    {
        var businessBaseType = typeof(Business<TContext>);

        var actionTypes = GetLoadableTypes(assembly)
            .Where(t => t is { IsAbstract: false, IsClass: true })
            .Where(t => IsSubclassOfGeneric(t, businessBaseType));

        foreach (var actionType in actionTypes)
        {
            // Register the concrete type
            if (!registry.IsRegistered(actionType))
            {
                registry.Register(actionType, actionType, lifetime);
            }

            // Register by interface if it implements IBusinessAction
            foreach (
                var iface in actionType
                    .GetInterfaces()
                    .Where(i => typeof(IBusinessAction).IsAssignableFrom(i) && i != typeof(IBusinessAction))
            )
            {
                if (!registry.IsRegistered(iface))
                {
                    registry.Register(iface, r => r.GetRequiredService(actionType), lifetime);
                }
            }
        }

        return registry;
    }

    /// <summary>
    /// Registers all business action types from the calling assembly.
    /// </summary>
    /// <typeparam name="TContext">The bounded context type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="lifetime">The service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    [RequiresUnreferencedCode(
        "Discovers business actions by scanning assembly types via reflection. Register actions explicitly with "
            + "AddBusinessAction for trimming and AOT."
    )]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceRegistry AddBusinessActions<TContext>(
        this IServiceRegistry registry,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
        where TContext : IBoundedContext
    {
        return registry.AddBusinessActions<TContext>(Assembly.GetCallingAssembly(), lifetime);
    }

    /// <summary>
    /// Registers a specific business action type.
    /// </summary>
    /// <typeparam name="TAction">The business action type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="lifetime">The service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddBusinessAction<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            TAction
    >(this IServiceRegistry registry, ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TAction : class, IBusinessAction
    {
        if (!registry.IsRegistered(typeof(TAction)))
        {
            registry.Register(typeof(TAction), typeof(TAction), lifetime);
        }

        // Also register by interface
        foreach (
            var iface in typeof(TAction)
                .GetInterfaces()
                .Where(i => typeof(IBusinessAction).IsAssignableFrom(i) && i != typeof(IBusinessAction))
        )
        {
            if (!registry.IsRegistered(iface))
            {
                registry.Register(iface, r => r.GetRequiredService<TAction>(), lifetime);
            }
        }

        return registry;
    }

    [RequiresUnreferencedCode("Scans assemblies via reflection.")]
    private static Type[] GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null).ToArray()!;
        }
    }

    private static bool IsSubclassOfGeneric(Type type, Type genericBase)
    {
        var current = type.BaseType;

        while (current is not null && current != typeof(object))
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == genericBase.GetGenericTypeDefinition())
            {
                return true;
            }

            current = current.BaseType;
        }

        return false;
    }
}
