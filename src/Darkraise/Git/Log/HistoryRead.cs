using Darkraise.Git.Config;
using Darkraise.Git.Objects;

namespace Darkraise.Git.Log;

public sealed record HistoryReadOptions
{
    public LogSource Preferred { get; init; } = LogSource.Managed;

    public GitConfigCache? Config { get; init; }

    public ObjectDatabase? Objects { get; init; }

    public bool ForceManagedWalk { get; init; }
}

public sealed class HistoryRead : IAsyncEnumerable<CommitInfo>
{
    private const int NoReader = -1;

    private readonly IAsyncEnumerable<CommitInfo> _source;
    private int _enumerated;
    private int _reader = NoReader;
    private TopoWalk? _walk;
    private HistoryState? _state;

    internal HistoryRead(Func<HistoryRead, IAsyncEnumerable<CommitInfo>> source) => _source = source(this);

    // Final once the enumeration has ended: a managed read that falls back mid-stream reports Git from then on.
    public LogSource Reader =>
        Volatile.Read(ref _reader) is var reader and not NoReader
            ? (LogSource)reader
            : throw new InvalidOperationException("The read has not started.");

    internal void SetReader(LogSource reader) => Volatile.Write(ref _reader, (int)reader);

    // Set when a complete, unfiltered read has ended; null before that, and for a read that cannot be updated.
    public HistoryState? State => Volatile.Read(ref _state);

    internal void SetState(HistoryState state) => Volatile.Write(ref _state, state);

    // The managed history's incremental walk; null for a git log read, a full walk and before the enumeration started.
    internal TopoWalk? WalkForTest
    {
        get => Volatile.Read(ref _walk);
        set => Volatile.Write(ref _walk, value);
    }

    public IAsyncEnumerator<CommitInfo> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _enumerated, 1) != 0)
            throw new InvalidOperationException("A history read can be enumerated once.");
        return _source.GetAsyncEnumerator(cancellationToken);
    }
}
