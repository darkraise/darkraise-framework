using Darkraise.Data;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Logging;

namespace Darkraise.Tests.Data.Saving;

public sealed class OptionsTests
{
    private const string ConnectionString = "Host=localhost;Username=u;Password=p";

    public sealed class OptionsContext(DbContextOptions options) : DbContext(options);

    public static TheoryData<int> Orders => [0, 1, 2, 3, 4, 5];

    [Theory]
    [MemberData(nameof(Orders))]
    public void Settings_survive_UsePostgres_in_any_order(int order)
    {
        using var factory = new SimpleLoggerFactory();
        ISimpleLogger logger = factory.CreateLogger("test");
        Action<DbContextOptionsBuilder<OptionsContext>>[] settings =
        [
            b => b.UseLogger(logger),
            b => b.EnableSensitiveDataLogging(),
            b => b.EnableRetryOnFailure(3, TimeSpan.FromSeconds(5)),
        ];
        int[][] permutations =
        [
            [0, 1, 2],
            [0, 2, 1],
            [1, 0, 2],
            [1, 2, 0],
            [2, 0, 1],
            [2, 1, 0],
        ];
        int[] sequence = permutations[order];
        var builder = new DbContextOptionsBuilder<OptionsContext>();

        settings[sequence[0]](builder);
        builder.UsePostgres(ConnectionString);
        settings[sequence[1]](builder);
        settings[sequence[2]](builder);

        DbContextOptions<OptionsContext> options = builder.Options;
        Assert.Same(logger, options.Logger);
        Assert.True(options.SensitiveDataLogging);
        Assert.Equal(new RetrySettings(3, TimeSpan.FromSeconds(5)), options.Retry);
        Assert.IsType<PostgresProvider>(options.Provider);
    }

    [Fact]
    public void Chained_saves_option()
    {
        DbContextOptions<OptionsContext> Build(Action<PostgresContextOptionsBuilder>? configure) =>
            new DbContextOptionsBuilder<OptionsContext>().UsePostgres(ConnectionString, configure).Options;

        DbContextOptions<OptionsContext> unset = Build(null);
        DbContextOptions<OptionsContext> on = Build(postgres => postgres.UseChainedSaves());
        DbContextOptions<OptionsContext> off = Build(postgres => postgres.UseChainedSaves(false));

        Assert.True(unset.ChainedSaves);
        Assert.True(on.ChainedSaves);
        Assert.False(off.ChainedSaves);
        Assert.Equal(unset.Provider!.ModelKey, off.Provider!.ModelKey);
        Assert.Equal(on.Provider!.ModelKey, off.Provider!.ModelKey);
    }

    [Fact]
    public void Retry_defaults()
    {
        var builder = new DbContextOptionsBuilder<OptionsContext>();

        Assert.Equal(new RetrySettings(6, TimeSpan.FromSeconds(30)), builder.EnableRetryOnFailure().Options.Retry);
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.EnableRetryOnFailure(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => builder.EnableRetryOnFailure(1, TimeSpan.FromSeconds(-1)));
        Assert.False(builder.EnableSensitiveDataLogging().EnableSensitiveDataLogging(false).Options.SensitiveDataLogging);

        Func<double> random = () => 0.5;
        Func<TimeSpan, CancellationToken, Task> delay = (_, _) => Task.CompletedTask;
        builder.UseRetryClock(random, delay);
        builder.UsePostgres(ConnectionString);
        Assert.Same(random, builder.Options.RetryRandom);
        Assert.Same(delay, builder.Options.RetryDelay);
    }
}
