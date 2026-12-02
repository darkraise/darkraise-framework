using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;

namespace Darkraise.Business.Actions;

/// <summary>
/// Extension methods for registering business actions with Darkraise's ServiceContainer.
/// </summary>
public static class BusinessActionsRegistration
{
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
}
