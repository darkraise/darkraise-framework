using Darkraise.Git.Layout;

namespace Darkraise.Git.Writing;

// One queue per common dir: worktrees of one repository share refs, packs and config, so their writes run one at
// a time even though each has its own index.lock (spec 6.2). Operations start in the order they were queued.
// Not reentrant: an operation that queues another on the same repository and awaits it never finishes.
// The map holds each queue weakly: an entry lives as long as its queue is referenced by a session, a caller or a
// running or waiting RunAsync, and a dead entry is dropped the next time a queue is added.
public sealed class GitWriteQueue
{
    // Windows paths ignore case; elsewhere two spellings of a path can be two repositories.
    private static readonly Dictionary<string, WeakReference<GitWriteQueue>> Queues = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
    );
    private static readonly object QueuesSync = new();

    // Each caller takes a turn task and waits for the turn queued before it; the turn tasks only ever complete
    // successfully. A SemaphoreSlim would do the same, but the strict analysis level rejects a class that owns one
    // without being disposable, and a process-lifetime shared queue must not be.
    private readonly object _sync = new();
    private Task _tail = Task.CompletedTask;

    private GitWriteQueue() { }

    public static GitWriteQueue For(RepositoryLayout layout)
    {
        var key = KeyOf(layout);
        lock (QueuesSync)
        {
            if (Queues.TryGetValue(key, out var entry) && entry.TryGetTarget(out var live))
                return live;

            // Dictionary allows Remove while it is enumerated.
            foreach (var (existing, reference) in Queues)
            {
                if (!reference.TryGetTarget(out _))
                    Queues.Remove(existing);
            }

            var queue = new GitWriteQueue();
            Queues[key] = new WeakReference<GitWriteQueue>(queue);
            return queue;
        }
    }

    internal static bool HasEntry(RepositoryLayout layout)
    {
        var key = KeyOf(layout);
        lock (QueuesSync)
            return Queues.ContainsKey(key);
    }

    private static string KeyOf(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(layout.CommonDir));
    }

    // False while an operation runs or waits for its turn: the last turn queued ends only after every earlier one.
    public bool IsIdle
    {
        get
        {
            lock (_sync)
                return _tail.IsCompleted;
        }
    }

    // A token cancelled while the operation waits removes it from the queue without running it; once running,
    // the operation receives the token and the next one starts when it finishes, whatever its outcome.
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();

        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (_sync)
        {
            previous = _tail;
            _tail = turn.Task;
        }

        try
        {
            await previous.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // The caller leaves without the slot: its own turn still ends only when the one before it does, or the
            // operation queued after it could start while the running one has not finished.
            _ = previous.ContinueWith(
                static (_, state) => ((TaskCompletionSource)state!).TrySetResult(),
                turn,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
            throw;
        }

        try
        {
            return await operation(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            turn.SetResult();
        }
    }
}
