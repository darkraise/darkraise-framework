using System.Diagnostics.CodeAnalysis;
using Darkraise.Business;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Darkraise.Api.Extensions;

/// <summary>
/// Extension methods for integrating Business services with DarkraiseApiBuilder.
/// </summary>
public static class BusinessExtensions
{
    /// <summary>
    /// Registers a specific business action type (scoped), and under each of its <see cref="IBusinessAction"/> sub-interfaces.
    /// </summary>
    /// <typeparam name="TAction">The business action type.</typeparam>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddBusinessAction<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            TAction
    >(this DarkraiseApiBuilder builder)
        where TAction : class, IBusinessAction
    {
        builder.Services.TryAddScoped<TAction>();

        foreach (
            var iface in typeof(TAction)
                .GetInterfaces()
                .Where(i => typeof(IBusinessAction).IsAssignableFrom(i) && i != typeof(IBusinessAction))
        )
        {
            builder.Services.TryAdd(ServiceDescriptor.Scoped(iface, sp => sp.GetRequiredService<TAction>()));
        }

        return builder;
    }
}
