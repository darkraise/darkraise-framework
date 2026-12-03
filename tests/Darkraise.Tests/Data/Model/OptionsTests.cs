using Darkraise.Data;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Providers.Postgres;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class OptionsTests
{
    private const int Threads = 16;

    public sealed class TestContext(DbContextOptions options) : DbContext(options);

    [Fact]
    public void UsePostgres_string_shares_one_source()
    {
        string connectionString = UniqueConnectionString();
        DbContextOptions<TestContext>[] options = Race(() =>
            new DbContextOptionsBuilder<TestContext>().UsePostgres(connectionString).Options
        );

        PostgresSource source = Assert.IsType<PostgresSource>(options[0].Provider?.Source);
        Assert.All(options, option => Assert.Same(source, option.Provider?.Source));
        Assert.NotSame(
            source,
            new DbContextOptionsBuilder<TestContext>().UsePostgres(UniqueConnectionString()).Options.Provider?.Source
        );
    }

    [Fact]
    public void Concurrent_first_calls_create_one_source()
    {
        string connectionString = UniqueConnectionString();
        int created = 0;
        PostgresSource[] sources = Race(() =>
            PostgresSources.GetOrCreate(
                connectionString,
                text =>
                {
                    Interlocked.Increment(ref created);
                    // Holds the first creation open so that every other thread arrives while it runs.
                    Thread.Sleep(50);
                    return new PostgresSource(text);
                }
            )
        );

        Assert.Equal(1, created);
        Assert.All(sources, source => Assert.Same(sources[0], source));
        Assert.Same(sources[0], PostgresSources.GetOrCreate(connectionString));
    }

    [Fact]
    public void A_failed_creation_is_not_kept()
    {
        string connectionString = UniqueConnectionString();
        int attempts = 0;
        PostgresSource Fail(string text)
        {
            attempts++;
            throw new ArgumentException("refused");
        }

        Assert.Throws<ArgumentException>(() => PostgresSources.GetOrCreate(connectionString, Fail));
        Assert.Throws<ArgumentException>(() => PostgresSources.GetOrCreate(connectionString, Fail));
        Assert.Equal(2, attempts);
        Assert.IsType<PostgresSource>(PostgresSources.GetOrCreate(connectionString));
    }

    [Fact]
    public void UsePostgres_source_uses_the_given_one()
    {
        PostgresSource source = new(UniqueConnectionString());
        DbContextOptionsBuilder<TestContext> builder = new();

        Assert.Same(builder, builder.UsePostgres(source));
        PostgresProvider given = Assert.IsType<PostgresProvider>(builder.Options.Provider);
        Assert.Same(source, given.Source);

        PostgresProvider shared = Assert.IsType<PostgresProvider>(
            new DbContextOptionsBuilder<TestContext>().UsePostgres(UniqueConnectionString()).Options.Provider
        );
        foreach (PostgresProvider provider in new[] { given, shared })
        {
            Assert.Same(PostgresStoreTypeMapping.Instance, provider.Mapping);
            Assert.Equal(typeof(PostgresProvider), provider.ModelKey);
        }

        Assert.Throws<ArgumentNullException>(() => new DbContextOptionsBuilder<TestContext>().UsePostgres((string)null!));
        Assert.Throws<ArgumentNullException>(() => new DbContextOptionsBuilder<TestContext>().UsePostgres((PostgresSource)null!));
    }

    [Fact]
    public void Options_carry_their_context()
    {
        DbContextOptions<TestContext> options = new DbContextOptionsBuilder<TestContext>().Options;

        Assert.Equal(typeof(TestContext), options.ContextType);
        Assert.Null(options.Provider);
        Assert.Empty(typeof(DbContextOptions).GetConstructors());
        Assert.Empty(typeof(DbContextOptions<TestContext>).GetConstructors());
        Assert.Same(options, new TestContext(options).Options);
        Assert.Throws<ArgumentNullException>(() => new TestContext(null!));
    }

    private static string UniqueConnectionString() => $"Host=localhost;Username=none;Database=options_{Guid.NewGuid():N}";

    // Runs the call on 16 threads released together and returns each thread's result.
    private static T[] Race<T>(Func<T> call)
    {
        T[] results = new T[Threads];
        using Barrier barrier = new(Threads);
        Thread[] threads =
        [
            .. Enumerable
                .Range(0, Threads)
                .Select(index => new Thread(() =>
                {
                    barrier.SignalAndWait();
                    results[index] = call();
                })),
        ];
        foreach (Thread thread in threads)
            thread.Start();
        foreach (Thread thread in threads)
            thread.Join();
        return results;
    }
}
