using System.Reflection;
using Darkraise.Business;
using Darkraise.Business.Actions;
using Darkraise.DataProvider;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Darkraise.Api.Extensions;

/// <summary>
/// Extension methods for integrating Business services with DarkraiseApiBuilder.
/// </summary>
public static class BusinessExtensions
{
    /// <summary>
    /// Registers all business actions from the specified assembly.
    /// </summary>
    /// <typeparam name="TContext">The bounded context type.</typeparam>
    /// <param name="builder">The API builder.</param>
    /// <param name="assembly">The assembly to scan for business actions.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddBusinessActions<TContext>(this DarkraiseApiBuilder builder, Assembly assembly)
        where TContext : IBoundedContext
    {
        builder.Services.AddCoreBusinessActions<TContext>(assembly);
        return builder;
    }

    /// <summary>
    /// Registers all business actions from the calling assembly.
    /// </summary>
    /// <typeparam name="TContext">The bounded context type.</typeparam>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddBusinessActions<TContext>(this DarkraiseApiBuilder builder)
        where TContext : IBoundedContext
    {
        builder.Services.AddCoreBusinessActions<TContext>(Assembly.GetCallingAssembly());
        return builder;
    }

    /// <summary>
    /// Registers a specific business action type.
    /// </summary>
    /// <typeparam name="TAction">The business action type.</typeparam>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddBusinessAction<TAction>(this DarkraiseApiBuilder builder)
        where TAction : class, IBusinessAction
    {
        builder.Services.TryAddScoped<TAction>();
        return builder;
    }

    /// <summary>
    /// Registers business actions with MS DI using the core registration logic.
    /// </summary>
    private static IServiceCollection AddCoreBusinessActions<TContext>(this IServiceCollection services, Assembly assembly)
        where TContext : IBoundedContext
    {
        var businessBaseType = typeof(Business<TContext>);

        var actionTypes = assembly
            .GetTypes()
            .Where(t => t is { IsAbstract: false, IsClass: true })
            .Where(t => IsSubclassOfGeneric(t, businessBaseType));

        foreach (var actionType in actionTypes)
        {
            services.TryAddScoped(actionType);

            foreach (
                var iface in actionType
                    .GetInterfaces()
                    .Where(i => typeof(IBusinessAction).IsAssignableFrom(i) && i != typeof(IBusinessAction))
            )
            {
                services.TryAdd(new ServiceDescriptor(iface, sp => sp.GetRequiredService(actionType), ServiceLifetime.Scoped));
            }
        }

        return services;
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
