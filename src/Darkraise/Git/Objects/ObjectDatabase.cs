using Darkraise.Git.Layout;

namespace Darkraise.Git.Objects;

public sealed class ObjectDatabase
{
    private readonly Lock _indexLock = new();
    private readonly Dictionary<string, (long Length, DateTime Written, PackIndex Index)> _indexes = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly Dictionary<string, (FileStamp Stamp, MultiPackIndex Index)> _multiPackIndexes = new(
        StringComparer.OrdinalIgnoreCase
    );
    private (FileStamp[] Files, CommitGraph Graph)? _commitGraph;
    private readonly string _objectsDirectory;
    private readonly Lock _directoriesLock = new();
    private FileStamp _alternates;
    private volatile IReadOnlyList<string> _directories;
    private int _indexParses;
    private int _multiPackIndexParses;
    private int _commitGraphParses;
    private int _sessionsOpened;
    private int _runRents;

    private ObjectDatabase(string objectsDirectory)
    {
        _objectsDirectory = objectsDirectory;
        _alternates = FileStamp.Of(AlternatesPath);
        _directories = ObjectDirectories.Resolve(objectsDirectory);
    }

    // The repository's own objects directory first, then its alternates in git's discovery order. Replaced whole
    // when the alternates file changes, never mutated, so a reader always sees one complete list.
    internal IReadOnlyList<string> Directories => _directories;

    private string AlternatesPath => Path.Combine(_objectsDirectory, "info", "alternates");

    public static ObjectDatabase Open(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.ObjectFormat != ObjectFormat.Sha1)
            throw new NotSupportedException("The managed object reader supports SHA-1 repositories only.");

        return new ObjectDatabase(Path.Combine(layout.CommonDir, "objects"));
    }

    internal const long DefaultDeltaBaseCacheLimit = 32L * 1024 * 1024;

    /// <summary>Opens a read session over the store, with the default delta base cache.</summary>
    public ObjectReadSession OpenSession() => new(Opening(), DefaultDeltaBaseCacheLimit);

    internal ObjectReadSession OpenSession(long deltaBaseCacheLimit) => new(Opening(), deltaBaseCacheLimit);

    internal ObjectReadSession OpenSession(DeltaBaseCache cache) => new(Opening(), cache);

    /// <summary>
    /// The summed byte lengths of every cached .idx, multi-pack-index and commit-graph file.
    /// </summary>
    public long CachedBytes
    {
        get
        {
            lock (_indexLock)
            {
                var total = 0L;
                foreach (var entry in _indexes.Values)
                    total += entry.Length;
                foreach (var entry in _multiPackIndexes.Values)
                    total += entry.Stamp.Length;
                if (_commitGraph is { } graph)
                {
                    foreach (var file in graph.Files)
                        total += file.Exists ? file.Length : 0;
                }
                return total;
            }
        }
    }

    internal readonly record struct ParseCounts(int Indexes, int MultiPackIndexes, int CommitGraphs);

    internal ParseCounts ParseCountsForTest =>
        new(Volatile.Read(ref _indexParses), Volatile.Read(ref _multiPackIndexParses), Volatile.Read(ref _commitGraphParses));

    internal int SessionsOpenedForTest => Volatile.Read(ref _sessionsOpened);

    internal int RunRentsForTest => Volatile.Read(ref _runRents);

    internal void CountRunRent() => Interlocked.Increment(ref _runRents);

    // A session resolves the directories again when the alternates file changed since they were resolved.
    private ObjectDatabase Opening()
    {
        Interlocked.Increment(ref _sessionsOpened);
        var alternates = FileStamp.Of(AlternatesPath);
        lock (_directoriesLock)
        {
            if (alternates != _alternates)
            {
                _alternates = alternates;
                _directories = ObjectDirectories.Resolve(_objectsDirectory);
            }
        }
        return this;
    }

    // Parsing an index hashes and checks the whole .idx, and every batch session would parse it again. Only the
    // parsed bytes are kept, never a file handle; a file whose length or write time changed is parsed again, and
    // an index that fails to parse is not kept, so it fails again on the next open.
    internal PackIndex ReadPackIndex(string indexPath)
    {
        var file = new FileInfo(indexPath);
        if (!file.Exists)
            throw new FileNotFoundException("The pack index no longer exists.", indexPath);
        var (length, written) = (file.Length, file.LastWriteTimeUtc);
        lock (_indexLock)
        {
            if (_indexes.TryGetValue(indexPath, out var cached) && cached.Length == length && cached.Written == written)
                return cached.Index;
        }

        var index = PackIndex.Read(indexPath);
        Interlocked.Increment(ref _indexParses);
        lock (_indexLock)
            _indexes[indexPath] = (length, written, index);
        return index;
    }

    // The pack directory's multi-pack-index, parsed once per version of the file; null when there is none or it
    // is not usable, and such a file is not kept.
    internal MultiPackIndex? ReadMultiPackIndex(string packDirectory)
    {
        var stamp = FileStamp.Of(Path.Combine(packDirectory, "multi-pack-index"));
        lock (_indexLock)
        {
            if (_multiPackIndexes.TryGetValue(packDirectory, out var cached))
            {
                if (cached.Stamp == stamp)
                    return cached.Index;
                _multiPackIndexes.Remove(packDirectory);
            }
        }
        if (!stamp.Exists)
            return null;

        var index = MultiPackIndex.TryRead(packDirectory);
        Interlocked.Increment(ref _multiPackIndexParses);
        if (index is not null)
        {
            lock (_indexLock)
                _multiPackIndexes[packDirectory] = (stamp, index);
        }
        return index;
    }

    // The commit-graph CommitGraph.Load finds, parsed again when any file its search consulted changed: a layer,
    // the chain file, or a file that would now win the search.
    internal CommitGraph? ReadCommitGraph()
    {
        lock (_indexLock)
        {
            if (_commitGraph is { } cached)
            {
                if (Unchanged(cached.Files))
                    return cached.Graph;
                _commitGraph = null;
            }
        }

        // Each file is stamped before it is read, as the pack indexes are: a file replaced after its stamp is seen as
        // changed on the next call.
        var stamps = new List<FileStamp>();
        var graph = CommitGraph.Load(Directories, path => stamps.Add(FileStamp.Of(path)));
        Interlocked.Increment(ref _commitGraphParses);
        if (graph is not null)
        {
            lock (_indexLock)
                _commitGraph = ([.. stamps], graph);
        }
        return graph;
    }

    // Called by a session that has just listed a pack directory: entries whose file is gone or changed are dropped.
    internal void Prune(string packDirectory, IReadOnlyCollection<string> indexPaths)
    {
        var present = new HashSet<string>(indexPaths, StringComparer.OrdinalIgnoreCase);
        var multiPackIndex = FileStamp.Of(Path.Combine(packDirectory, "multi-pack-index"));
        lock (_indexLock)
        {
            foreach (var path in _indexes.Keys.ToArray())
            {
                if (
                    !present.Contains(path)
                    && string.Equals(Path.GetDirectoryName(path), packDirectory, StringComparison.OrdinalIgnoreCase)
                )
                    _indexes.Remove(path);
            }
            if (_multiPackIndexes.TryGetValue(packDirectory, out var cached) && cached.Stamp != multiPackIndex)
                _multiPackIndexes.Remove(packDirectory);
            if (_commitGraph is { } graph && !Unchanged(graph.Files))
                _commitGraph = null;
        }
    }

    private static bool Unchanged(FileStamp[] files)
    {
        foreach (var file in files)
        {
            if (FileStamp.Of(file.Path) != file)
                return false;
        }
        return true;
    }

    private readonly record struct FileStamp(string Path, bool Exists, long Length, DateTime Written)
    {
        public static FileStamp Of(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? new(path, true, file.Length, file.LastWriteTimeUtc) : new(path, false, 0, default);
        }
    }
}
