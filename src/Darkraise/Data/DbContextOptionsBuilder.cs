using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Providers;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>Builds the options of a context of type <typeparamref name="TContext"/>; select a provider with its <c>Use</c> method.</summary>
/// <typeparam name="TContext">The context type the options are for.</typeparam>
/// <remarks>Each call keeps every earlier setting, whatever their order.</remarks>
[Experimental("DRDATA001")]
public sealed class DbContextOptionsBuilder<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
>
    where TContext : DbContext
{
    private static readonly TimeSpan DefaultMaxRetryDelay = TimeSpan.FromSeconds(30);

    private DatabaseProvider? provider;
    private ISimpleLogger? logger;
    private bool sensitiveDataLogging;
    private RetrySettings? retry;
    private Func<double>? retryRandom;
    private Func<TimeSpan, CancellationToken, Task>? retryDelay;

    /// <summary>Creates a builder whose options have no provider yet.</summary>
    public DbContextOptionsBuilder() => Options = new DbContextOptions<TContext>(null);

    /// <summary>The options built so far.</summary>
    public DbContextOptions<TContext> Options { get; private set; }

    /// <summary>Logs the context's executed commands, transactions and failures to <paramref name="logger"/>; EF Core's <c>UseLoggerFactory</c>.</summary>
    /// <param name="logger">The logger.</param>
    /// <returns>This builder.</returns>
    public DbContextOptionsBuilder<TContext> UseLogger(ISimpleLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        this.logger = logger;
        return Rebuild();
    }

    /// <summary>
    /// Lets log lines and exception messages carry parameter, row and key values; EF Core's
    /// <c>EnableSensitiveDataLogging</c>. Off by default.
    /// </summary>
    /// <param name="enabled">Whether values may be shown.</param>
    /// <returns>This builder.</returns>
    public DbContextOptionsBuilder<TContext> EnableSensitiveDataLogging(bool enabled = true)
    {
        sensitiveDataLogging = enabled;
        return Rebuild();
    }

    /// <summary>
    /// Retries an operation whose failure is transient, never one whose outcome is unknown; EF Core's
    /// <c>EnableRetryOnFailure</c>. A user transaction then runs only inside <c>CreateExecutionStrategy().ExecuteAsync</c>.
    /// </summary>
    /// <param name="maxRetryCount">The most retries of one operation.</param>
    /// <param name="maxRetryDelay">The longest wait before a retry; null means 30 seconds.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The count or the delay is negative.</exception>
    public DbContextOptionsBuilder<TContext> EnableRetryOnFailure(int maxRetryCount = 6, TimeSpan? maxRetryDelay = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRetryCount);
        TimeSpan delay = maxRetryDelay ?? DefaultMaxRetryDelay;
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero, nameof(maxRetryDelay));
        retry = new RetrySettings(maxRetryCount, delay);
        return Rebuild();
    }

    internal DbContextOptionsBuilder<TContext> UseProvider(DatabaseProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        this.provider = provider;
        return Rebuild();
    }

    internal DbContextOptionsBuilder<TContext> UseRetryClock(Func<double> random, Func<TimeSpan, CancellationToken, Task> delay)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(delay);
        retryRandom = random;
        retryDelay = delay;
        return Rebuild();
    }

    private DbContextOptionsBuilder<TContext> Rebuild()
    {
        Options = new DbContextOptions<TContext>(provider, logger, sensitiveDataLogging, retry, retryRandom, retryDelay);
        return this;
    }
}
