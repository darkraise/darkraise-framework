using Darkraise.Business.Cqrs;
using Darkraise.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Darkraise.Api.Extensions;

/// <summary>
/// Extension methods for integrating CQRS with DarkraiseApiBuilder.
/// </summary>
public static class CqrsExtensions
{
    /// <summary>
    /// Registers a query handler (scoped), and the CQRS dispatcher when it is not registered yet.
    /// </summary>
    /// <typeparam name="TQuery">The query type.</typeparam>
    /// <typeparam name="TResult">The query's result type.</typeparam>
    /// <typeparam name="THandler">The query handler type.</typeparam>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddQueryHandler<TQuery, TResult, THandler>(this DarkraiseApiBuilder builder)
        where TQuery : IQuery<TResult>
        where THandler : class, IQueryHandler<TQuery, TResult>
    {
        HandlersOf(builder.Services).AddQueryHandler<TQuery, TResult, THandler>();
        builder.Services.TryAddScoped<THandler>();
        builder.Services.TryAddScoped<IQueryHandler<TQuery, TResult>>(sp => sp.GetRequiredService<THandler>());
        return builder;
    }

    /// <summary>
    /// Registers a command handler (scoped), and the CQRS dispatcher when it is not registered yet.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="THandler">The command handler type.</typeparam>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddCommandHandler<TCommand, THandler>(this DarkraiseApiBuilder builder)
        where TCommand : ICommand
        where THandler : class, ICommandHandler<TCommand>
    {
        HandlersOf(builder.Services).AddCommandHandler<TCommand, THandler>();
        builder.Services.TryAddScoped<THandler>();
        builder.Services.TryAddScoped<ICommandHandler<TCommand>>(sp => sp.GetRequiredService<THandler>());
        return builder;
    }

    /// <summary>
    /// Registers a command handler that returns a result (scoped), and the CQRS dispatcher when it is not registered yet.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="TResult">The command's result type.</typeparam>
    /// <typeparam name="THandler">The command handler type.</typeparam>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddCommandHandler<TCommand, TResult, THandler>(this DarkraiseApiBuilder builder)
        where TCommand : ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
    {
        HandlersOf(builder.Services).AddCommandHandler<TCommand, TResult, THandler>();
        builder.Services.TryAddScoped<THandler>();
        builder.Services.TryAddScoped<ICommandHandler<TCommand, TResult>>(sp => sp.GetRequiredService<THandler>());
        return builder;
    }

    private static CqrsHandlerMap HandlersOf(IServiceCollection services)
    {
        var map = services
            .Where(d => d.ServiceType == typeof(CqrsHandlerMap) && !d.IsKeyedService)
            .Select(d => d.ImplementationInstance)
            .OfType<CqrsHandlerMap>()
            .FirstOrDefault();
        if (map is null)
        {
            map = new CqrsHandlerMap();
            services.Add(ServiceDescriptor.Singleton(map));
        }

        services.TryAddScoped<IDispatcher>(sp => new Dispatcher(
            new ApiServiceProviderAdapter(sp),
            sp.GetRequiredService<CqrsHandlerMap>()
        ));
        return map;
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
