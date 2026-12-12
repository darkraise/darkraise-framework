using System.ComponentModel;

namespace Darkraise.Testing.Running;

/// <summary>Bridges asynchronous data providers to the synchronous generated registry.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class TheoryRows
{
    /// <summary>Run async discovery away from a caller's synchronization context.</summary>
    public static IReadOnlyList<T> Collect<T>(Func<IAsyncEnumerable<T>> provider, Func<T, T> snapshot)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(snapshot);
        return Task.Run(async () =>
            {
                List<T> rows = [];
                await foreach (T row in provider().ConfigureAwait(false))
                    rows.Add(snapshot(row));
                return rows;
            })
            .GetAwaiter()
            .GetResult();
    }

    /// <summary>Wait for a task-returning provider away from a caller's synchronization context.</summary>
    public static T Await<T>(Func<Task<T>> provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return Task.Run(provider).GetAwaiter().GetResult();
    }
}
