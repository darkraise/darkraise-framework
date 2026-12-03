using Darkraise.Data;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class RegistrationTests
{
    private static ScriptedProvider Provider() => new(new ScriptedSource());

    [Fact]
    public void Registers_scoped_by_default()
    {
        using var container = new ServiceContainer();
        container.AddDbContext<SavingContext>(o => o.UseProvider(Provider()));

        SavingContext first;
        using (IServiceScope scope = container.CreateScope())
        {
            first = scope.Resolver.GetRequiredService<SavingContext>();
            Assert.Same(first, scope.Resolver.GetRequiredService<SavingContext>());
            Assert.NotNull(scope.Resolver.GetRequiredService<DbContextOptions<SavingContext>>());
        }
        using (IServiceScope scope = container.CreateScope())
            Assert.NotSame(first, scope.Resolver.GetRequiredService<SavingContext>());

        using var transient = new ServiceContainer();
        transient.AddDbContext<SavingContext>(o => o.UseProvider(Provider()), ServiceLifetime.Transient);
        using IServiceScope other = transient.CreateScope();
        Assert.NotSame(other.Resolver.GetRequiredService<SavingContext>(), other.Resolver.GetRequiredService<SavingContext>());
    }

    [Fact]
    public void Resolver_overload_reads_services()
    {
        var logger = new NamedLogger("app");
        using var container = new ServiceContainer();
        container.AddSingleton<ISimpleLogger>(logger);
        container.AddDbContext<SavingContext>(
            (resolver, o) => o.UseProvider(Provider()).UseLogger(resolver.GetRequiredService<ISimpleLogger>())
        );

        using IServiceScope scope = container.CreateScope();

        Assert.Same(logger, scope.Resolver.GetRequiredService<DbContextOptions<SavingContext>>().Logger);
    }

    [Fact]
    public void Logger_factory_supplies_the_logger()
    {
        using var container = new ServiceContainer();
        container.AddSingleton<ISimpleLoggerFactory>(new NamingFactory());
        container.AddDbContext<SavingContext>(o => o.UseProvider(Provider()));

        using IServiceScope scope = container.CreateScope();

        ISimpleLogger? logger = scope.Resolver.GetRequiredService<DbContextOptions<SavingContext>>().Logger;
        Assert.Equal("Darkraise.Data.DbContext", Assert.IsType<NamedLogger>(logger).CategoryName);
    }

    [Fact]
    public void Constructor_injection()
    {
        var clock = new FixedClock();
        using var container = new ServiceContainer();
        container.AddSingleton<IClock>(clock);
        container.AddDbContext<ClockedContext>(o => o.UseProvider(Provider()));

        using IServiceScope scope = container.CreateScope();

        Assert.Same(clock, scope.Resolver.GetRequiredService<ClockedContext>().Clock);
    }

    [Fact]
    public void Second_registration_throws()
    {
        using var container = new ServiceContainer();
        container.AddDbContext<SavingContext>(o => o.UseProvider(Provider()));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            container.AddDbContext<SavingContext>(o => o.UseProvider(Provider()))
        );

        Assert.Equal(
            $"DbContext {typeof(SavingContext).FullName} is already registered; AddDbContext registers a context type once.",
            error.Message
        );
    }

    [Fact]
    public async Task Scope_disposal_disposes_the_context()
    {
        using var container = new ServiceContainer();
        container.AddDbContext<SavingContext>(o => o.UseProvider(Provider()));

        IServiceScope scope = container.CreateScope();
        SavingContext context = scope.Resolver.GetRequiredService<SavingContext>();
        await Assert.IsAssignableFrom<IAsyncDisposable>(scope).DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => context.Stamp.Add(new Stamp { Id = 1 }));
    }

    public interface IClock;

    private sealed class FixedClock : IClock;

    public sealed class ClockedContext(DbContextOptions<ClockedContext> options, IClock clock) : DbContext(options)
    {
        public IClock Clock { get; } = clock;

        public DbSet<Stamp> Stamp => Set<Stamp>();
    }

    private sealed class NamingFactory : ISimpleLoggerFactory
    {
        public ISimpleLogger CreateLogger(string categoryName) => new NamedLogger(categoryName);

        public ISimpleLogger<T> CreateLogger<T>() => throw new NotSupportedException();
    }

    private sealed class NamedLogger(string category) : ISimpleLogger
    {
        public string CategoryName => category;

        public bool IsEnabled(LogLevel level) => false;

        public void Log(LogLevel level, string message, Exception? exception = null) { }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) { }

        public void Log(LogEvent logEvent) { }
    }
}
