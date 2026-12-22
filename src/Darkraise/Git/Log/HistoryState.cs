namespace Darkraise.Git.Log;

/// <summary>
/// What a complete, unfiltered history read leaves behind, so a later update can read only what changed: the commits
/// in the order the stream yielded them, the starting objects with the commits they resolved to, and the identities of
/// the files and refs that change what git log would print. Immutable after construction.
/// </summary>
public sealed class HistoryState
{
    private Dictionary<string, int>? _index;

    internal HistoryState(
        IReadOnlyList<CommitInfo> commits,
        LogQuery query,
        IReadOnlyList<HistoryStart> starts,
        IReadOnlyList<(string Name, string Target)> replaceRefs,
        IReadOnlyList<FileIdentity> files
    )
    {
        Commits = commits;
        Query = query;
        Starts = starts;
        ReplaceRefs = replaceRefs;
        Files = files;
    }

    /// <summary>The commits in the order the read yielded them.</summary>
    public IReadOnlyList<CommitInfo> Commits { get; }

    /// <summary>The query the state was read for.</summary>
    public LogQuery Query { get; }

    // Each starting object once, in GitHistory.StartObjects order, with the commit it resolved to or null.
    internal IReadOnlyList<HistoryStart> Starts { get; }

    internal IReadOnlyList<(string Name, string Target)> ReplaceRefs { get; }

    // .mailmap, the resolved mailmap.file when one is set, the shallow file, info/grafts.
    internal IReadOnlyList<FileIdentity> Files { get; }

    /// <summary>
    /// The position of the commit in Commits, or -1. The index is built on the first call, so a read whose state is
    /// never asked for allocates no index.
    /// </summary>
    public int IndexOf(string sha)
    {
        ArgumentNullException.ThrowIfNull(sha);
        var index = Volatile.Read(ref _index) ?? BuildIndex();
        return index.TryGetValue(sha, out var position) ? position : -1;
    }

    internal static HistoryState CreateForTest(
        IReadOnlyList<CommitInfo> commits,
        LogQuery query,
        IReadOnlyList<HistoryStart> starts
    ) => new(commits, query, starts, [], []);

    private Dictionary<string, int> BuildIndex()
    {
        var index = new Dictionary<string, int>(Commits.Count, StringComparer.Ordinal);
        for (var i = 0; i < Commits.Count; i++)
            index.TryAdd(Commits[i].Sha, i);
        return Interlocked.CompareExchange(ref _index, index, null) ?? index;
    }
}

// A starting object of the read and the commit it resolved to: itself, a tag's commit, or null for a tree or blob.
internal readonly record struct HistoryStart(string Id, string? Commit);

internal readonly record struct FileIdentity(string Path, bool Exists, long Length, DateTime WriteTimeUtc)
{
    /// <summary>The identity of the file at path now: whether it exists, its length and its last write time.</summary>
    public static FileIdentity Of(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(path, true, file.Length, file.LastWriteTimeUtc) : new(path, false, 0, default);
    }
}

/// <summary>
/// Why an update could not be applied and the caller reads the history in full.
/// </summary>
public enum FullReadReason
{
    RevisionsChanged,
    QueryFiltered,
    MailmapChanged,
    ShallowChanged,
    GraftsChanged,
    ReplaceRefsChanged,
    StartObjectMissing,
    StartObjectUnresolved,
    NotClosed,
}

/// <summary>
/// State is non-null exactly when Reason is null. Reader is the delta read's reader, null when nothing was read.
/// </summary>
public sealed record HistoryUpdate(HistoryState? State, FullReadReason? Reason, int Read, int Dropped, LogSource? Reader);
