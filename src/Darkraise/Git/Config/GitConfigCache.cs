using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Config;

// One effective-config snapshot per repository, read once and shared until Invalidate (the host calls it on the
// watcher's RepositoryChangeKind.Config). Concurrent callers share the read in flight; a failed read is not kept.
public sealed class GitConfigCache(GitRunner runner, RepositoryLayout layout)
{
    private readonly GitRunner _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    private readonly RepositoryLayout _layout = layout ?? throw new ArgumentNullException(nameof(layout));
    private readonly Lock _gate = new();
    private Task<GitConfigSnapshot>? _current;

    // A caller's token abandons only that caller's wait: the shared read runs on, so other callers still get it.
    public Task<GitConfigSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        Task<GitConfigSnapshot> read;
        lock (_gate)
        {
            if (_current is null || _current.IsFaulted || _current.IsCanceled)
                _current = Task.Run(() => GitConfig.ReadAsync(_runner, _layout, CancellationToken.None));
            read = _current;
        }
        return read.WaitAsync(cancellationToken);
    }

    // A read already in flight still completes for the callers waiting on it; the next GetAsync reads again.
    public void Invalidate()
    {
        lock (_gate)
            _current = null;
    }
}
