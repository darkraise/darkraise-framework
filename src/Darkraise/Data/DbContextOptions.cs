using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Providers;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>
/// The options of a context: the provider it uses, the context type they were built for, its logger and its retry
/// settings. Only <see cref="DbContextOptionsBuilder{TContext}"/> creates them.
/// </summary>
[Experimental("DRDATA001")]
public abstract class DbContextOptions
{
    private protected DbContextOptions(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type contextType,
        DatabaseProvider? provider,
        ISimpleLogger? logger,
        bool sensitiveDataLogging,
        RetrySettings? retry,
        Func<double>? retryRandom,
        Func<TimeSpan, CancellationToken, Task>? retryDelay
    )
    {
        ContextType = contextType;
        Provider = provider;
        Logger = logger;
        SensitiveDataLogging = sensitiveDataLogging;
        Retry = retry;
        RetryRandom = retryRandom;
        RetryDelay = retryDelay;
    }

    /// <summary>The <c>TContext</c> the options were built for; its sets make the model.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
    internal Type ContextType { get; }

    /// <summary>The provider, or null when the builder was given none.</summary>
    internal DatabaseProvider? Provider { get; }

    /// <summary>The logger of executed commands, or null for none.</summary>
    internal ISimpleLogger? Logger { get; }

    /// <summary>Whether log lines and messages may carry parameter, row and key values.</summary>
    internal bool SensitiveDataLogging { get; }

    /// <summary>The retry settings, or null when failures are not retried.</summary>
    internal RetrySettings? Retry { get; }

    /// <summary>The retry jitter's source; null means <see cref="Random.Shared"/>.</summary>
    internal Func<double>? RetryRandom { get; }

    /// <summary>The wait before a retry; null means <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.</summary>
    internal Func<TimeSpan, CancellationToken, Task>? RetryDelay { get; }

    /// <summary>The database the ensure operations connect to while they create or drop the context's own; null when not opted in.</summary>
    internal string? MaintenanceDatabase => Provider?.MaintenanceDatabase;

    /// <summary>
    /// Whether a save chains statements connected by read-back values where the dialect can (spec §3.5); true unless
    /// <c>UseChainedSaves(false)</c>. Not part of the model key.
    /// </summary>
    internal bool ChainedSaves => Provider?.ChainedSaves ?? true;

    /// <summary>
    /// How a query that writes neither <c>AsSplitQuery</c> nor <c>AsSingleQuery</c> loads its collection includes;
    /// <see cref="QuerySplittingBehavior.SingleQuery"/> unless <c>UseQuerySplittingBehavior</c> says otherwise. Not part of
    /// the model key.
    /// </summary>
    internal QuerySplittingBehavior QuerySplitting =>
        Provider?.SplitQuery == true ? QuerySplittingBehavior.SplitQuery : QuerySplittingBehavior.SingleQuery;
}
