using System.Reflection;
using Darkraise.Business.Cqrs;
using Darkraise.DependencyInjection;
using Darkraise.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MsServiceLifetime = Microsoft.Extensions.DependencyInjection.ServiceLifetime;

namespace Darkraise.Api.Extensions;

/// <summary>
/// Extension methods for integrating CQRS with DarkraiseApiBuilder.
/// </summary>
public static class CqrsExtensions
{
    /// <summary>
    /// Registers CQRS dispatcher and all query/command handlers from the specified assembly.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <param name="assembly">The assembly to scan for handlers.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddCqrs(this DarkraiseApiBuilder builder, Assembly assembly)
    {
        builder.Services.AddCoreCqrs(assembly);
        return builder;
    }

    /// <summary>
    /// Registers CQRS dispatcher and all query/command handlers from the calling assembly.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddCqrs(this DarkraiseApiBuilder builder)
    {
        builder.Services.AddCoreCqrs(Assembly.GetCallingAssembly());
        return builder;
    }

    /// <summary>
    /// Registers CQRS dispatcher and handlers with MS DI using the core registration logic.
    /// </summary>
    private static IServiceCollection AddCoreCqrs(this IServiceCollection services, Assembly assembly)
    {
        // Register dispatcher with adapter
        services.TryAddScoped<IDispatcher>(sp => new Dispatcher(new ApiServiceProviderAdapter(sp)));

        // Register handlers
        var handlerInterfaces = new[] { typeof(IQueryHandler<,>), typeof(ICommandHandler<>), typeof(ICommandHandler<,>) };

        foreach (var type in assembly.GetLoadableTypes().Where(t => t is { IsAbstract: false, IsClass: true }))
        {
            foreach (var handlerInterface in handlerInterfaces)
            {
                foreach (
                    var iface in type.GetInterfaces()
                        .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == handlerInterface)
                )
                {
                    services.TryAddScoped(type);
                    services.TryAdd(new ServiceDescriptor(iface, sp => sp.GetRequiredService(type), MsServiceLifetime.Scoped));
                }
            }
        }

        return services;
    }
}

/// <summary>
/// Adapter to use MS IServiceProvider with core IServiceResolver.
/// </summary>
internal sealed class ApiServiceProviderAdapter(IServiceProvider serviceProvider) : IServiceResolver
{
    public object? GetService(Type serviceType) => serviceProvider.GetService(serviceType);

    public object GetRequiredService(Type serviceType) => serviceProvider.GetRequiredService(serviceType);
}
