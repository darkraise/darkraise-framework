using Darkraise.DataProvider;
using Darkraise.DataProvider.EFCore;
using Darkraise.DataProvider.EFCore.Providers;
using Darkraise.DataProvider.EFCore.Repository;
using Darkraise.DataProvider.Interceptor;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MsServiceLifetime = Microsoft.Extensions.DependencyInjection.ServiceLifetime;

namespace Darkraise.Api.Extensions;

/// <summary>
/// Extension methods for integrating DataProvider with DarkraiseApiBuilder.
/// </summary>
public static class DataProviderExtensions
{
    /// <summary>
    /// Adds a bounded context with explicit configuration.
    /// </summary>
    /// <typeparam name="TContext">The bounded context type.</typeparam>
    /// <param name="builder">The API builder.</param>
    /// <param name="configure">Configuration action for the bounded context builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddBoundedContext<TContext>(
        this DarkraiseApiBuilder builder,
        Action<ApiBoundedContextBuilder<TContext>> configure)
        where TContext : class, IBoundedContext
    {
        var contextBuilder = new ApiBoundedContextBuilder<TContext>(builder.Services, builder.Configuration);
        configure(contextBuilder);
        contextBuilder.Build();
        return builder;
    }

    /// <summary>
    /// Configures multiple data providers in a single fluent chain.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <param name="configure">Configuration action for multiple data providers.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddDataProviders(
        this DarkraiseApiBuilder builder,
        Action<DataProviderConfigurator> configure)
    {
        var configurator = new DataProviderConfigurator(builder);
        configure(configurator);
        return builder;
    }

    /// <summary>
    /// Registers a database provider for auto-detection from configuration.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <param name="provider">The database provider to register.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder AddDatabaseProvider(this DarkraiseApiBuilder builder, IDatabaseProvider provider)
    {
        DatabaseProviderRegistry.Register(provider);
        return builder;
    }
}

/// <summary>
/// Fluent builder for configuring BoundedContext in ASP.NET Core applications.
/// </summary>
/// <typeparam name="TContext">The bounded context type.</typeparam>
public sealed class ApiBoundedContextBuilder<TContext>
    where TContext : class, IBoundedContext
{
    private readonly IServiceCollection _services;
    private readonly IConfiguration _configuration;
    private string? _connectionString;
    private IDatabaseProvider? _provider;
    private MsServiceLifetime _lifetime = MsServiceLifetime.Scoped;
    private Action<ModelBuilder>? _modelConfiguration;
    private readonly List<Type> _interceptorTypes = [];

    internal ApiBoundedContextBuilder(IServiceCollection services, IConfiguration configuration)
    {
        _services = services;
        _configuration = configuration;
    }

    /// <summary>
    /// Sets the database connection string directly.
    /// </summary>
    public ApiBoundedContextBuilder<TContext> UseConnection(string connectionString)
    {
        _connectionString = connectionString;
        return this;
    }

    /// <summary>
    /// Reads connection configuration from IConfiguration.
    /// </summary>
    public ApiBoundedContextBuilder<TContext> UseConnection(IConfiguration configuration, string? section = null)
    {
        var sectionName = string.IsNullOrEmpty(section) ? "DataProvider" : $"DataProvider:{section}";
        var configSection = configuration.GetSection(sectionName);

        if (!configSection.Exists())
        {
            throw new InvalidOperationException($"Configuration section '{sectionName}' not found.");
        }

        _connectionString = configSection["Connection"];

        if (_provider is null && configSection["Dbms"] is { } dbms)
        {
            _provider = DatabaseProviderRegistry.GetProvider(dbms);
        }

        return this;
    }

    /// <summary>
    /// Uses a specific database provider.
    /// </summary>
    public ApiBoundedContextBuilder<TContext> UseProvider(IDatabaseProvider provider)
    {
        _provider = provider;
        return this;
    }

    /// <summary>
    /// Configures the service lifetime for the bounded context.
    /// </summary>
    public ApiBoundedContextBuilder<TContext> WithLifetime(MsServiceLifetime lifetime)
    {
        _lifetime = lifetime;
        return this;
    }

    /// <summary>
    /// Adds model configuration to be applied when creating the DbContext.
    /// </summary>
    public ApiBoundedContextBuilder<TContext> ConfigureModel(Action<ModelBuilder> configure)
    {
        var existing = _modelConfiguration;
        _modelConfiguration = existing is null
            ? configure
            : mb =>
            {
                existing(mb);
                configure(mb);
            };
        return this;
    }

    /// <summary>
    /// Adds an interceptor to be registered with the bounded context.
    /// </summary>
    public ApiBoundedContextBuilder<TContext> AddInterceptor<TInterceptor>()
        where TInterceptor : class, IInterceptor
    {
        _interceptorTypes.Add(typeof(TInterceptor));
        return this;
    }

    /// <summary>
    /// Builds and registers the bounded context with the service collection.
    /// </summary>
    public IServiceCollection Build()
    {
        if (string.IsNullOrEmpty(_connectionString))
        {
            throw new InvalidOperationException("Connection string is required. Call UseConnection() before Build().");
        }

        if (_provider is null)
        {
            throw new InvalidOperationException("Database provider is required. Call UseProvider() or specify Dbms in configuration.");
        }

        // Register interceptor types
        foreach (var interceptorType in _interceptorTypes)
        {
            _services.TryAddTransient(interceptorType);
        }

        var connectionString = _connectionString;
        var provider = _provider;
        var modelConfig = _modelConfiguration;
        var interceptorTypes = _interceptorTypes.ToArray();

        _services.Add(new ServiceDescriptor(
            typeof(TContext),
            sp =>
            {
                var interceptors = interceptorTypes
                    .Select(t => (IInterceptor)sp.GetRequiredService(t))
                    .ToArray();

                return CreateBoundedContext(provider, connectionString, modelConfig, interceptors);
            },
            _lifetime
        ));

        // Also register as IBoundedContext
        if (typeof(TContext) != typeof(IBoundedContext) && typeof(IBoundedContext).IsAssignableFrom(typeof(TContext)))
        {
            _services.Add(new ServiceDescriptor(
                typeof(IBoundedContext),
                sp => sp.GetRequiredService<TContext>(),
                _lifetime
            ));
        }

        return _services;
    }

    private static TContext CreateBoundedContext(
        IDatabaseProvider provider,
        string connectionString,
        Action<ModelBuilder>? modelConfig,
        IInterceptor[] interceptors)
    {
        var optionsBuilder = new DbContextOptionsBuilder<DataContext>();
        provider.Configure(optionsBuilder, connectionString);

        var contextType = typeof(TContext);

        var ctor = contextType.GetConstructor([
            typeof(DbContextOptions),
            typeof(Action<ModelBuilder>),
            typeof(IInterceptor[])
        ]);

        if (ctor is not null)
        {
            return (TContext)ctor.Invoke([optionsBuilder.Options, modelConfig, interceptors]);
        }

        ctor = contextType.GetConstructor([]);
        if (ctor is not null)
        {
            return (TContext)ctor.Invoke([]);
        }

        throw new InvalidOperationException(
            $"Type {contextType.Name} must have a constructor that accepts " +
            "(DbContextOptions options, Action<ModelBuilder>? modelConfiguration, params IInterceptor[] interceptors) " +
            "or a parameterless constructor.");
    }
}

/// <summary>
/// Configurator for setting up multiple bounded contexts with different databases.
/// </summary>
public sealed class DataProviderConfigurator
{
    private readonly DarkraiseApiBuilder _builder;

    internal DataProviderConfigurator(DarkraiseApiBuilder builder)
    {
        _builder = builder;
    }

    /// <summary>
    /// Gets the configuration.
    /// </summary>
    public IConfiguration Configuration => _builder.Configuration;

    /// <summary>
    /// Adds a bounded context using a named configuration section.
    /// </summary>
    public DataProviderConfigurator AddContext<TContext>(
        string section,
        Action<ApiBoundedContextBuilder<TContext>>? configure = null)
        where TContext : class, IBoundedContext
    {
        var contextBuilder = new ApiBoundedContextBuilder<TContext>(_builder.Services, _builder.Configuration);
        contextBuilder.UseConnection(_builder.Configuration, section);
        configure?.Invoke(contextBuilder);
        contextBuilder.Build();
        return this;
    }

    /// <summary>
    /// Adds a bounded context with explicit configuration (no config section).
    /// </summary>
    public DataProviderConfigurator AddContext<TContext>(Action<ApiBoundedContextBuilder<TContext>> configure)
        where TContext : class, IBoundedContext
    {
        var contextBuilder = new ApiBoundedContextBuilder<TContext>(_builder.Services, _builder.Configuration);
        configure(contextBuilder);
        contextBuilder.Build();
        return this;
    }

    /// <summary>
    /// Adds a bounded context with explicit provider and connection string.
    /// </summary>
    public DataProviderConfigurator AddContext<TContext>(IDatabaseProvider provider, string connectionString)
        where TContext : class, IBoundedContext
    {
        var contextBuilder = new ApiBoundedContextBuilder<TContext>(_builder.Services, _builder.Configuration);
        contextBuilder.UseProvider(provider);
        contextBuilder.UseConnection(connectionString);
        contextBuilder.Build();
        return this;
    }

    /// <summary>
    /// Registers a database provider for auto-detection.
    /// </summary>
    public DataProviderConfigurator RegisterProvider(IDatabaseProvider provider)
    {
        DatabaseProviderRegistry.Register(provider);
        return this;
    }
}
