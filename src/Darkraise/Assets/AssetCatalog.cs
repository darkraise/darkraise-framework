using System.Diagnostics;
using System.IO.Enumeration;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Assets;

/// <summary>The files under one root folder.</summary>
public sealed class AssetCatalog : IDisposable
{
    internal const int ProgressInterval = 256;
    private const int MaxReaders = 8;
    private const int WatchBufferSize = 64 * 1024;

    // Timer.Change refuses due times past about 49.7 days; int.MaxValue milliseconds stays inside that.
    private static readonly TimeSpan MaxWatchDebounce = TimeSpan.FromMilliseconds(int.MaxValue);

    private readonly HashSet<string> _ignored;
    private readonly HashSet<string> _unityIgnored;
    private readonly Func<string, IByteSource> _open;
    private readonly AssetClassifier _classifier;

    // Held by whatever replaces _snapshot, so two scans cannot each build on the same old one.
    private readonly Lock _mutation = new();
    private readonly string? _indexPath;
    private readonly TimeSpan _watchDebounce;

    // Guards the watching state below it. Held only briefly, and never while _mutation is waited for.
    private readonly Lock _watching = new();
    private readonly HashSet<string> _changedPaths = new(StringComparer.Ordinal);
    private volatile AssetSnapshot _snapshot = AssetSnapshot.Empty;

    // True while the index file does not hold the snapshot's entries.
    private bool _indexIsStale;
    private FileSystemWatcher? _watcher;
    private Timer? _batchTimer;
    private bool _batchScheduled;
    private bool _scanEverything;
    private bool _disposed;

    private AssetCatalog(string root, AssetCatalogOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.WatchDebounce, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.WatchDebounce, MaxWatchDebounce, nameof(options));
        _watchDebounce = options.WatchDebounce;
        Root = root;
        _indexPath = options.IndexPath;
        if (_indexPath is not null)
        {
            AssetEntry[]? indexed = AssetIndex.TryRead(_indexPath, root);
            if (indexed is not null)
                _snapshot = Snapshot(indexed);
            _indexIsStale = indexed is null;
        }

        _ignored = new HashSet<string>(options.IgnoredFolderNames, StringComparer.OrdinalIgnoreCase);
        _unityIgnored = new HashSet<string>(options.UnityIgnoredFolderNames, StringComparer.OrdinalIgnoreCase);
        _open = options.OpenSource;
        _classifier = new AssetClassifier(options.Codecs ?? CodecRegistry.CreateDefault(), options.OpenSource);
    }

    /// <summary>The scanned folder's full path.</summary>
    public string Root { get; }

    /// <summary>
    /// Every file under <see cref="Root"/> outside the ignored folders, but for the <c>.meta</c> files of Unity projects,
    /// ordered by file name and then by <see cref="AssetEntry.RelativePath"/>, both without case.
    /// </summary>
    public IReadOnlyList<AssetEntry> Entries => _snapshot.Entries;

    /// <summary>
    /// The roots of the Unity projects found, as paths below <see cref="Root"/> (empty for <see cref="Root"/> itself), in
    /// ordinal order: each a folder holding <c>Assets</c> and <c>ProjectSettings/ProjectVersion.txt</c>.
    /// </summary>
    public IReadOnlyList<string> UnityProjects => _snapshot.UnityProjects;

    /// <summary>
    /// Raised on a thread-pool thread after <see cref="Entries"/> changed, by <see cref="RefreshAsync"/> or by a change
    /// on disk once <see cref="StartWatching"/> was called. A handler that throws is traced and otherwise ignored. One
    /// that was already being raised can still arrive while <see cref="Dispose"/> runs.
    /// </summary>
    public event EventHandler? Changed;

    internal FileSystemWatcher? WatcherForTest
    {
        get
        {
            lock (_watching)
                return _watcher;
        }
    }

    /// <summary>Lists and classifies every file under <paramref name="root"/>, on a thread-pool thread.</summary>
    /// <param name="root">The folder to scan.</param>
    /// <param name="cancellationToken">Cancels the scan.</param>
    /// <returns>The catalogue.</returns>
    /// <exception cref="DirectoryNotFoundException"><paramref name="root"/> does not exist.</exception>
    public static Task<AssetCatalog> ScanAsync(string root, CancellationToken cancellationToken = default) =>
        ScanAsync(root, new AssetCatalogOptions(), null, cancellationToken);

    /// <summary>Lists and classifies every file under <paramref name="root"/>, on a thread-pool thread.</summary>
    /// <param name="root">The folder to scan.</param>
    /// <param name="options">How to scan.</param>
    /// <param name="progress">Receives the scan's progress, on the scanning threads.</param>
    /// <param name="cancellationToken">Cancels the scan.</param>
    /// <returns>The catalogue.</returns>
    /// <exception cref="DirectoryNotFoundException"><paramref name="root"/> does not exist.</exception>
    public static async Task<AssetCatalog> ScanAsync(
        string root,
        AssetCatalogOptions options,
        IProgress<AssetScanProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        AssetCatalog catalog = await OpenAsync(root, options, cancellationToken).ConfigureAwait(false);
        await catalog.RefreshAsync(progress, cancellationToken).ConfigureAwait(false);
        return catalog;
    }

    /// <summary>
    /// Opens the catalogue of <paramref name="root"/> without scanning it, on a thread-pool thread. It lists what its
    /// index holds, which is what the last scan found, and is empty without a usable index, until
    /// <see cref="RefreshAsync"/> has run.
    /// </summary>
    /// <param name="root">The catalogue's folder.</param>
    /// <param name="options">How to scan; the defaults when null.</param>
    /// <param name="cancellationToken">Cancels the open.</param>
    /// <returns>The catalogue.</returns>
    /// <exception cref="DirectoryNotFoundException"><paramref name="root"/> does not exist.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="AssetCatalogOptions.WatchDebounce"/> is negative or longer than <see cref="int.MaxValue"/> milliseconds.
    /// </exception>
    public static Task<AssetCatalog> OpenAsync(
        string root,
        AssetCatalogOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        return Task.Run(
            () =>
            {
                string fullPath = Path.GetFullPath(root);
                if (!Directory.Exists(fullPath))
                    throw new DirectoryNotFoundException($"The folder '{fullPath}' does not exist.");
                return new AssetCatalog(fullPath, options ?? new AssetCatalogOptions());
            },
            cancellationToken
        );
    }

    /// <summary>
    /// Scans <see cref="Root"/> on a thread-pool thread and brings <see cref="Entries"/> up to date. A file whose size
    /// and modification time are what the last scan saw is not opened again. A cancelled scan changes nothing. The index
    /// is written when the scan changed the entries.
    /// </summary>
    /// <param name="progress">Receives the scan's progress, on the scanning threads and in order.</param>
    /// <param name="cancellationToken">Cancels the scan.</param>
    /// <returns>A task that ends when the catalogue is up to date.</returns>
    /// <exception cref="DirectoryNotFoundException"><see cref="Root"/> no longer exists.</exception>
    /// <exception cref="IOException">The index cannot be written; <see cref="Entries"/> is up to date all the same.</exception>
    /// <exception cref="UnauthorizedAccessException">The index cannot be written; <see cref="Entries"/> is up to date all the same.</exception>
    public Task RefreshAsync(IProgress<AssetScanProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Mutate(() => Refresh(progress, cancellationToken)), cancellationToken);

    /// <summary>
    /// The asset whose <see cref="AssetEntry.UnityGuid"/> is <paramref name="guid"/>, compared without case; of two assets
    /// sharing it, the first by relative path. Null when no asset has it. Safe to call on any thread.
    /// </summary>
    public AssetEntry? FindByGuid(string guid)
    {
        ArgumentNullException.ThrowIfNull(guid);
        return _snapshot.FindByGuid(guid);
    }

    /// <summary>Lists the entries that pass <paramref name="query"/>'s filters, in its order. Safe to call on any thread.</summary>
    /// <param name="query">The filters and the order.</param>
    /// <returns>The matching entries as they are now; a later scan does not change the list returned.</returns>
    public IReadOnlyList<AssetEntry> Query(AssetQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _snapshot.Query(query);
    }

    /// <summary>
    /// Keeps <see cref="Entries"/> up to date with the files under <see cref="Root"/> from now on: a file added, removed,
    /// renamed or changed is listed, dropped or read again within about <see cref="AssetCatalogOptions.WatchDebounce"/>,
    /// and <see cref="Changed"/> is raised. Calling it again does nothing. What changed before the call is found by
    /// <see cref="RefreshAsync"/>.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException"><see cref="Root"/> no longer exists.</exception>
    /// <exception cref="IOException">The system cannot watch the folder, as when it is out of watches.</exception>
    /// <exception cref="ObjectDisposedException">The catalogue is disposed.</exception>
    public void StartWatching()
    {
        lock (_watching)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _watcher ??= CreateWatcher();
        }
    }

    /// <summary>
    /// Stops watching and writes the index when it does not hold the entries. <see cref="Entries"/> and
    /// <see cref="Query"/> keep answering.
    /// </summary>
    public void Dispose()
    {
        FileSystemWatcher? watcher;
        Timer? timer;
        lock (_watching)
        {
            if (_disposed)
                return;
            _disposed = true;
            watcher = _watcher;
            _watcher = null;
            timer = _batchTimer;
            _batchTimer = null;
            _changedPaths.Clear();
        }

        // Outside the lock, which a notice being delivered waits for.
        watcher?.Dispose();
        timer?.Dispose();
        try
        {
            // Waits for a batch that is being applied, so the index holds it too.
            lock (_mutation)
                SaveIndex();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Warn($"AssetCatalog: could not write the index of {Root}: {exception.Message}");
        }
    }

    /// <summary>Brings the entries up to date for the paths a watcher reported, and raises <see cref="Changed"/>.</summary>
    internal void ApplyChanges(IReadOnlyCollection<string> paths) => Mutate(() => Apply(paths));

    internal void OnFileEvent(WatcherChangeTypes kind, string fullPath)
    {
        // A folder's own change notice only echoes a change to one of its entries, which is reported itself.
        if (kind == WatcherChangeTypes.Changed && Directory.Exists(fullPath))
            return;

        lock (_watching)
        {
            if (_disposed)
                return;
            _changedPaths.Add(fullPath);
            ScheduleBatch();
        }
    }

    // A buffer overflow lost notices, so everything is scanned again. Any other error has also stopped the watcher for
    // good, so a new one starts first. That disposes the failed watcher, so it runs on the thread pool and not inside
    // the watcher's own callback.
    internal void OnWatcherError(FileSystemWatcher failed, Exception error)
    {
        if (error is InternalBufferOverflowException)
        {
            ScanEverythingSoon();
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (Restart(failed))
                ScanEverythingSoon();
        });
    }

    private FileSystemWatcher CreateWatcher()
    {
        if (!Directory.Exists(Root))
            throw new DirectoryNotFoundException($"The folder '{Root}' does not exist.");

        var watcher = new FileSystemWatcher(Root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = WatchBufferSize,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        try
        {
            watcher.Changed += (_, e) => OnFileEvent(e.ChangeType, e.FullPath);
            watcher.Created += (_, e) => OnFileEvent(e.ChangeType, e.FullPath);
            watcher.Deleted += (_, e) => OnFileEvent(e.ChangeType, e.FullPath);
            watcher.Renamed += (_, e) =>
            {
                OnFileEvent(WatcherChangeTypes.Deleted, e.OldFullPath);
                OnFileEvent(WatcherChangeTypes.Created, e.FullPath);
            };
            watcher.Error += (_, e) => OnWatcherError(watcher, e.GetException());
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
    }

    private bool Restart(FileSystemWatcher failed)
    {
        lock (_watching)
        {
            if (_disposed || !ReferenceEquals(_watcher, failed))
                return false;
            _watcher = null;
        }

        // Outside the lock, which a notice being delivered waits for.
        failed.Dispose();
        try
        {
            StartWatching();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (Exception exception)
        {
            // A root that cannot be watched again: it was deleted, the share dropped, the system ran out of watches.
            // This is a thread-pool thread, where an escaping exception would end the process.
            Warn($"AssetCatalog: stopped watching {Root}: {exception.Message}");
            return false;
        }
    }

    private void ScanEverythingSoon()
    {
        lock (_watching)
        {
            if (_disposed)
                return;
            _scanEverything = true;
            ScheduleBatch();
        }
    }

    // Called under _watching. The interval runs from the first change of a batch, so changes that never pause are still
    // applied.
    private void ScheduleBatch()
    {
        if (_batchScheduled)
            return;
        _batchScheduled = true;
        _batchTimer ??= new Timer(
            static state => ((AssetCatalog)state!).ApplyBatch(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan
        );
        _batchTimer.Change(_watchDebounce, Timeout.InfiniteTimeSpan);
    }

    private void ApplyBatch()
    {
        string[] paths;
        bool everything;
        lock (_watching)
        {
            if (_disposed)
                return;
            _batchScheduled = false;
            everything = _scanEverything;
            _scanEverything = false;
            paths = [.. _changedPaths];
            _changedPaths.Clear();
        }

        try
        {
            Mutate(() =>
            {
                if (everything)
                    Refresh(null, CancellationToken.None);
                else
                    Apply(paths);
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The root is gone, or the index cannot be written. This is a timer thread, where an escaping exception
            // would end the process.
            Warn($"AssetCatalog: could not bring {Root} up to date: {exception.Message}");
        }
    }

    // Runs one change to the entries at a time. The listeners hear of it once the lock is free, and also when the change
    // failed after it had replaced the entries.
    private void Mutate(Action change)
    {
        bool changed = false;
        try
        {
            lock (_mutation)
            {
                AssetSnapshot before = _snapshot;
                try
                {
                    change();
                }
                finally
                {
                    changed = !ReferenceEquals(before, _snapshot);
                }
            }
        }
        finally
        {
            if (changed)
                RaiseChanged();
        }
    }

    // Each handler is called on its own, so one that throws neither starves the others nor ends the process from a
    // timer thread.
    private void RaiseChanged()
    {
        if (Changed is not { } changed)
            return;
        foreach (Delegate handler in changed.GetInvocationList())
        {
            try
            {
                ((EventHandler)handler)(this, EventArgs.Empty);
            }
            catch (Exception exception)
            {
                Warn($"AssetCatalog: a Changed handler threw: {exception}");
            }
        }
    }

    // A host's trace listener that throws must not escape the catch block or timer callback that traces.
    private static void Warn(string message)
    {
        try
        {
            Trace.TraceWarning(message);
        }
        catch (Exception)
        {
            // Swallowed by design.
        }
    }

    // The disk is listed again around each path instead of trusting what a notice said, and from the root down, so that
    // every name is spelled as the disk spells it now: a file or folder renamed in case only still answers to its old
    // name where the file system ignores case.
    private void Apply(IReadOnlyCollection<string> paths)
    {
        // Relative paths. In question is every entry at or below a path of `replaced`, and every file directly in a
        // folder of `folders`; `routes` are the folders on the way down to those.
        var replaced = new HashSet<string>(StringComparer.Ordinal);
        var folders = new HashSet<string>(StringComparer.Ordinal);
        var routes = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            // A path outside the root needs no check: it matches no entry and no folder that is visited.
            string relative = RelativePathOf(path);
            string folder = ParentOf(relative);
            if (IsIgnored(folder))
                continue;
            replaced.Add(relative);
            folders.Add(folder);
            for (string route = folder; route.Length > 0; )
                routes.Add(route = ParentOf(route));
        }

        if (replaced.Count == 0)
            return;

        AssetEntry[] current = _snapshot.All;
        var known = new Dictionary<string, AssetEntry>(StringComparer.Ordinal);
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> inFolders = folders.GetAlternateLookup<ReadOnlySpan<char>>();
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> inReplaced = replaced.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (AssetEntry entry in current)
        {
            ReadOnlySpan<char> path = entry.RelativePath;
            int slash = path.LastIndexOf('/');
            if (inFolders.Contains(slash < 0 ? [] : path[..slash]) || IsAtOrBelow(path, inReplaced))
                known.Add(entry.RelativePath, entry);
        }

        // What is left in here when the listing ends is gone from the disk, or has changed and is read again.
        var stale = new HashSet<string>(known.Keys, StringComparer.Ordinal);
        var unread = new Dictionary<string, FoundFile>(StringComparer.Ordinal);
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> ignored = _ignored.GetAlternateLookup<ReadOnlySpan<char>>();
        Visit(Root, "");
        if (stale.Count == 0 && unread.Count == 0)
            return;

        AssetEntry[] read = Read([.. unread.Values], 0, null, CancellationToken.None);
        _snapshot = Snapshot(AssetOrder.Merge(current, stale, read));
        _indexIsStale = true;

        void Visit(string folder, string relativeFolder)
        {
            bool listsFiles = folders.Contains(relativeFolder);
            foreach ((string name, bool isFolder, long length, DateTime lastWriteTimeUtc) in ListOne(folder))
            {
                if (isFolder ? ignored.Contains(name) || IsUnityIgnored(folder, name) : !listsFiles)
                    continue;

                string path = Path.Join(folder, name);
                string relative = relativeFolder.Length == 0 ? name : relativeFolder + "/" + name;
                if (!isFolder)
                {
                    Collect(new FoundFile(path, relative, length, lastWriteTimeUtc));
                }
                else if (replaced.Contains(relative))
                {
                    foreach (FoundFile file in ListOrNothing(List(path)))
                        Collect(file);
                }
                else if (folders.Contains(relative) || routes.Contains(relative))
                {
                    Visit(path, relative);
                }
            }
        }

        void Collect(FoundFile file)
        {
            if (known.TryGetValue(file.RelativePath, out AssetEntry? entry) && file.IsUnchanged(entry))
                stale.Remove(file.RelativePath);
            else
                unread[file.RelativePath] = file;
        }
    }

    private static string ParentOf(string relativePath)
    {
        int slash = relativePath.LastIndexOf('/');
        return slash < 0 ? "" : relativePath[..slash];
    }

    private bool IsIgnored(string relativeFolder)
    {
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> ignored = _ignored.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (Range part in relativeFolder.AsSpan().Split('/'))
        {
            ReadOnlySpan<char> name = relativeFolder.AsSpan(part);
            if (ignored.Contains(name))
                return true;
            string parent = Path.Join(Root, relativeFolder.AsSpan(0, Math.Max(part.Start.Value - 1, 0)));
            if (IsUnityIgnored(parent, name))
                return true;
        }

        return false;
    }

    // One of the Unity folders, directly under a Unity project's root.
    private bool IsUnityIgnored(ReadOnlySpan<char> parent, ReadOnlySpan<char> name) =>
        _unityIgnored.GetAlternateLookup<ReadOnlySpan<char>>().Contains(name) && UnityMeta.IsProjectRoot(parent.ToString());

    // The Unity projects are the folders, among those the listing holds a project version for, that still hold Assets.
    private AssetSnapshot Snapshot(AssetEntry[] all)
    {
        const string Marker = "ProjectSettings/ProjectVersion.txt";
        var projects = new List<string>();
        foreach (AssetEntry entry in all)
        {
            string path = entry.RelativePath;
            if (!path.EndsWith(Marker, StringComparison.OrdinalIgnoreCase))
                continue;
            int length = path.Length - Marker.Length;
            if (length > 0 && path[length - 1] != '/')
                continue;
            string project = path[..Math.Max(length - 1, 0)];
            if (Directory.Exists(Path.Join(Root, project, "Assets")))
                projects.Add(project);
        }

        projects.Sort(StringComparer.Ordinal);
        return new AssetSnapshot(all, [.. projects]);
    }

    private static bool IsAtOrBelow(ReadOnlySpan<char> relativePath, HashSet<string>.AlternateLookup<ReadOnlySpan<char>> paths)
    {
        for (int i = 0; i < relativePath.Length; i++)
        {
            if (relativePath[i] == '/' && paths.Contains(relativePath[..i]))
                return true;
        }

        return paths.Contains(relativePath);
    }

    // One folder's own files and folders, without the links and junctions among them.
    private static IEnumerable<(string Name, bool IsFolder, long Length, DateTime LastWriteTimeUtc)> ListOne(string folder) =>
        ListOrNothing(
            new FileSystemEnumerable<(string, bool, long, DateTime)>(
                folder,
                (ref FileSystemEntry entry) =>
                    (entry.FileName.ToString(), entry.IsDirectory, entry.Length, entry.LastWriteTimeUtc.UtcDateTime),
                new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }
            )
        );

    // A folder that went away while it was listed has no more to list; its own notice follows.
    private static IEnumerable<T> ListOrNothing<T>(IEnumerable<T> listing)
    {
        IEnumerator<T> entries;
        try
        {
            entries = listing.GetEnumerator();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        using (entries)
        {
            while (true)
            {
                try
                {
                    if (!entries.MoveNext())
                        yield break;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    yield break;
                }

                yield return entries.Current;
            }
        }
    }

    private void Refresh(IProgress<AssetScanProgress>? progress, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(Root))
            throw new DirectoryNotFoundException($"The folder '{Root}' does not exist.");

        AssetEntry[] current = _snapshot.All;
        var known = new Dictionary<string, AssetEntry>(current.Length, StringComparer.Ordinal);
        foreach (AssetEntry entry in current)
            known[entry.RelativePath] = entry;

        // What is left in here when the listing ends is gone from the disk, or has changed and is read again.
        var stale = new HashSet<string>(known.Keys, StringComparer.Ordinal);
        List<FoundFile> unread = [];
        int found = 0;
        foreach (FoundFile file in List(Root))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (known.TryGetValue(file.RelativePath, out AssetEntry? entry) && file.IsUnchanged(entry))
                stale.Remove(file.RelativePath);
            else
                unread.Add(file);
            if (++found % ProgressInterval == 0)
                progress?.Report(new AssetScanProgress(found, 0, 0));
        }

        progress?.Report(new AssetScanProgress(found, 0, unread.Count));
        AssetEntry[] read = Read(unread, found, progress, cancellationToken);
        if (stale.Count > 0 || read.Length > 0)
        {
            _snapshot = Snapshot(AssetOrder.Merge(current, stale, read));
            _indexIsStale = true;
        }

        SaveIndex();
    }

    private void SaveIndex()
    {
        if (_indexPath is null || !_indexIsStale)
            return;
        AssetIndex.Write(_indexPath, Root, _snapshot.All);
        _indexIsStale = false;
    }

    // A link or junction is not followed: it can point back into the tree, or out of the project.
    private FileSystemEnumerable<FoundFile> List(string folder)
    {
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> ignored = _ignored.GetAlternateLookup<ReadOnlySpan<char>>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        return new FileSystemEnumerable<FoundFile>(
            folder,
            (ref FileSystemEntry entry) =>
            {
                string path = entry.ToFullPath();
                return new FoundFile(path, RelativePathOf(path), entry.Length, entry.LastWriteTimeUtc.UtcDateTime);
            },
            options
        )
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                !ignored.Contains(entry.FileName) && !IsUnityIgnored(entry.Directory, entry.FileName),
        };
    }

    private string RelativePathOf(string path) => Path.GetRelativePath(Root, path).Replace(Path.DirectorySeparatorChar, '/');

    private AssetEntry[] Read(
        List<FoundFile> files,
        int found,
        IProgress<AssetScanProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        var entries = new AssetEntry[files.Count];
        var options = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, MaxReaders),
        };
        int done = 0;
        var reporting = new Lock();
        Parallel.For(
            0,
            files.Count,
            options,
            index =>
            {
                FoundFile file = files[index];
                if (UnityMeta.IsMeta(file.Path))
                {
                    entries[index] = new AssetEntry(
                        file.Path,
                        file.RelativePath,
                        AssetKind.Other,
                        file.Length,
                        file.LastWriteTimeUtc
                    )
                    {
                        MetaGuid = UnityMeta.ReadGuid(_open, file.Path),
                    };
                }
                else
                {
                    (AssetKind kind, int width, int height) = _classifier.Classify(file.Path, file.Length, cancellationToken);
                    entries[index] = new AssetEntry(file.Path, file.RelativePath, kind, file.Length, file.LastWriteTimeUtc)
                    {
                        Width = width,
                        Height = height,
                    };
                }
                if (progress is null)
                    return;

                // Counted and reported under one lock, so the reports arrive in order.
                lock (reporting)
                {
                    done++;
                    if (done % ProgressInterval == 0 || done == files.Count)
                        progress.Report(new AssetScanProgress(found, done, files.Count));
                }
            }
        );
        Array.Sort(entries, AssetOrder.ByName);
        return entries;
    }

    private readonly record struct FoundFile(string Path, string RelativePath, long Length, DateTime LastWriteTimeUtc)
    {
        public bool IsUnchanged(AssetEntry entry) => entry.Length == Length && entry.LastWriteTimeUtc == LastWriteTimeUtc;
    }
}
