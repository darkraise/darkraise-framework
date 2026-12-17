using Darkraise.Git.Config;
using Darkraise.Git.Objects;

namespace Darkraise.Git.Log;

/// <summary>How GitHistory reads a history.</summary>
public sealed record HistoryReadOptions
{
    /// <summary>The reader to use where it can read the query; git log otherwise.</summary>
    public LogSource Preferred { get; init; } = LogSource.Managed;

    /// <summary>The caller's configuration cache, read for the mailmap settings; without one they are read from git.</summary>
    public GitConfigCache? Config { get; init; }

    /// <summary>The caller's object store, whose parsed indexes are reused across reads; without one the read opens its own.</summary>
    public ObjectDatabase? Objects { get; init; }

    /// <summary>Walks with the managed reader even where git log would be chosen for speed, such as without a commit-graph.</summary>
    public bool ForceManagedWalk { get; init; }
}

/// <summary>One history read: the commits it streams, the reader that produced them and the state it leaves behind. It can be enumerated once.</summary>
public sealed class HistoryRead : IAsyncEnumerable<CommitInfo>
{
    private const int NoReader = -1;

    private readonly IAsyncEnumerable<CommitInfo> _source;
    private int _enumerated;
    private int _reader = NoReader;
    private TopoWalk? _walk;
    private HistoryState? _state;

    internal HistoryRead(Func<HistoryRead, IAsyncEnumerable<CommitInfo>> source) => _source = source(this);

    /// <summary>
    /// Final once the enumeration has ended: a managed read that falls back mid-stream reports Git from then on.
    /// </summary>
    public LogSource Reader =>
        Volatile.Read(ref _reader) is var reader and not NoReader
            ? (LogSource)reader
            : throw new InvalidOperationException("The read has not started.");

    internal void SetReader(LogSource reader) => Volatile.Write(ref _reader, (int)reader);

    /// <summary>
    /// Set when a complete, unfiltered read has ended; null before that, and for a read that cannot be updated.
    /// </summary>
    public HistoryState? State => Volatile.Read(ref _state);

    internal void SetState(HistoryState state) => Volatile.Write(ref _state, state);

    // The managed history's incremental walk; null for a git log read, a full walk and before the enumeration started.
    internal TopoWalk? WalkForTest
    {
        get => Volatile.Read(ref _walk);
        set => Volatile.Write(ref _walk, value);
    }

    /// <summary>Starts the read; a second enumeration throws.</summary>
    public IAsyncEnumerator<CommitInfo> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _enumerated, 1) != 0)
            throw new InvalidOperationException("A history read can be enumerated once.");
        return _source.GetAsyncEnumerator(cancellationToken);
    }
}
