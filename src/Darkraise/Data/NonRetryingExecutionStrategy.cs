using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>The strategy of a context without <c>EnableRetryOnFailure</c>: every delegate runs once.</summary>
[Experimental("DRDATA001")]
internal sealed class NonRetryingExecutionStrategy : IExecutionStrategy
{
    public static NonRetryingExecutionStrategy Instance { get; } = new();

    private NonRetryingExecutionStrategy() { }

    public Task ExecuteAsync(Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation();
    }

    public Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation(cancellationToken);
    }

    public Task<TResult> ExecuteAsync<TResult>(Func<Task<TResult>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation();
    }

    public Task<TResult> ExecuteAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation(cancellationToken);
    }
}
