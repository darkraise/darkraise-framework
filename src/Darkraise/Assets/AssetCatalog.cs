using System.IO.Enumeration;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Assets;

/// <summary>The files under one root folder.</summary>
public sealed class AssetCatalog
{
    internal const int ProgressInterval = 256;
    private const int MaxReaders = 8;

    private readonly HashSet<string> _ignored;
    private readonly AssetClassifier _classifier;

    // Held by whatever replaces _snapshot, so two scans cannot each build on the same old one.
    private readonly Lock _mutation = new();
    private readonly string? _indexPath;
    private volatile AssetSnapshot _snapshot = AssetSnapshot.Empty;

    // True while the index file does not hold the snapshot's entries.
    private bool _indexIsStale;

    private AssetCatalog(string root, AssetCatalogOptions options)
    {
        Root = root;
        _indexPath = options.IndexPath;
        if (_indexPath is not null)
        {
            AssetEntry[]? indexed = AssetIndex.TryRead(_indexPath, root);
            if (indexed is not null)
                _snapshot = new AssetSnapshot(indexed);
            _indexIsStale = indexed is null;
        }

        _ignored = new HashSet<string>(options.IgnoredFolderNames, StringComparer.OrdinalIgnoreCase);
        _classifier = new AssetClassifier(options.Codecs ?? CodecRegistry.CreateDefault(), options.OpenSource);
    }

    /// <summary>The scanned folder's full path.</summary>
    public string Root { get; }

    /// <summary>
    /// Every file under <see cref="Root"/> outside the ignored folders, ordered by file name and then by
    /// <see cref="AssetEntry.RelativePath"/>, both without case.
    /// </summary>
    public IReadOnlyList<AssetEntry> Entries => _snapshot.Entries;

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
        Task.Run(
            () =>
            {
                lock (_mutation)
                    Refresh(progress, cancellationToken);
            },
            cancellationToken
        );

    /// <summary>Lists the entries that pass <paramref name="query"/>'s filters, in its order. Safe to call on any thread.</summary>
    /// <param name="query">The filters and the order.</param>
    /// <returns>The matching entries as they are now; a later scan does not change the list returned.</returns>
    public IReadOnlyList<AssetEntry> Query(AssetQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _snapshot.Query(query);
    }

    private void Refresh(IProgress<AssetScanProgress>? progress, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(Root))
            throw new DirectoryNotFoundException($"The folder '{Root}' does not exist.");

        AssetEntry[] current = _snapshot.Entries;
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
            _snapshot = new AssetSnapshot(AssetOrder.Merge(current, stale, read));
            _indexIsStale = true;
        }

        SaveIndex();
    }

    private void SaveIndex()
    {
        if (_indexPath is null || !_indexIsStale)
            return;
        AssetIndex.Write(_indexPath, Root, _snapshot.Entries);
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
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !ignored.Contains(entry.FileName),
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
                (AssetKind kind, int width, int height) = _classifier.Classify(file.Path, file.Length, cancellationToken);
                entries[index] = new AssetEntry(file.Path, file.RelativePath, kind, file.Length, file.LastWriteTimeUtc)
                {
                    Width = width,
                    Height = height,
                };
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
