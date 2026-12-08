using System.Threading.Channels;
using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

public sealed class AssetCatalogWatchTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly AssetFolder _folder = new();
    private readonly AssetFolder _outside = new();
    private readonly List<AssetCatalog> _catalogs = [];

    public void Dispose()
    {
        foreach (AssetCatalog catalog in _catalogs)
            catalog.Dispose();
        _folder.Dispose();
        _outside.Dispose();
    }

    private sealed class Changes
    {
        private readonly Channel<bool> _raised = Channel.CreateUnbounded<bool>();
        private int _count;

        public Changes(AssetCatalog catalog) =>
            catalog.Changed += (_, _) =>
            {
                Interlocked.Increment(ref _count);
                _raised.Writer.TryWrite(true);
            };

        public int Count => Volatile.Read(ref _count);

        // Looks again after each Changed; false when the patience ran out before the condition held.
        public async Task<bool> WaitUntilAsync(Func<bool> condition)
        {
            using var patience = new CancellationTokenSource(Patience);
            try
            {
                while (!condition())
                    await _raised.Reader.ReadAsync(patience.Token);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }

    private async Task<(AssetCatalog Catalog, Changes Changes)> ScanAsync(string? root = null, string? indexPath = null)
    {
        var options = new AssetCatalogOptions { WatchDebounce = TimeSpan.FromMilliseconds(50), IndexPath = indexPath };
        AssetCatalog catalog = await AssetCatalog.ScanAsync(root ?? _folder.Root, options);
        _catalogs.Add(catalog);
        return (catalog, new Changes(catalog));
    }

    private static async Task AssertBecomesAsync<T>(Changes changes, Func<IEnumerable<T>> actual, params T[] expected)
    {
        bool told = await changes.WaitUntilAsync(() => actual().SequenceEqual(expected));
        Assert.Equal(expected, actual());
        Assert.True(told, "The entries changed, but Changed was not raised.");
    }

    private static Func<IEnumerable<string>> Names(AssetCatalog catalog) => () => catalog.Entries.Select(e => e.RelativePath);

    // A watcher that reports nothing more, as after an error or for changes its buffer lost.
    private static FileSystemWatcher Silenced(AssetCatalog catalog)
    {
        FileSystemWatcher? watcher = catalog.WatcherForTest;
        Assert.NotNull(watcher);
        watcher.EnableRaisingEvents = false;
        return watcher;
    }

    [Fact]
    public async Task StartWatching_FileAddedChangedAndRemoved_IsReflected()
    {
        string first = _folder.WriteFile("a.png", 1);
        (AssetCatalog catalog, Changes changes) = await ScanAsync();
        Func<IEnumerable<(string, long)>> sizes = () => catalog.Entries.Select(e => (e.RelativePath, e.Length));
        catalog.StartWatching();

        _folder.WriteFile("sub/b.png", 2);
        await AssertBecomesAsync(changes, sizes, ("a.png", 1L), ("sub/b.png", 2L));

        _folder.WriteFile("sub/b.png", 9);
        await AssertBecomesAsync(changes, sizes, ("a.png", 1L), ("sub/b.png", 9L));

        File.Delete(first);
        await AssertBecomesAsync(changes, sizes, ("sub/b.png", 9L));
    }

    [Fact]
    public async Task StartWatching_FolderMovedIn_ListsItsFiles()
    {
        _folder.WriteFile("a.png", 1);
        _outside.WriteFile("moved/b.png", 1);
        _outside.WriteFile("moved/deep/c.png", 1);
        (AssetCatalog catalog, Changes changes) = await ScanAsync();
        catalog.StartWatching();

        Directory.Move(_outside.PathOf("moved"), _folder.PathOf("moved"));

        await AssertBecomesAsync(changes, Names(catalog), "a.png", "moved/b.png", "moved/deep/c.png");
    }

    [Fact]
    public async Task StartWatching_Twice_KeepsTheFirstWatcher()
    {
        (AssetCatalog catalog, _) = await ScanAsync();

        catalog.StartWatching();
        FileSystemWatcher? first = catalog.WatcherForTest;
        catalog.StartWatching();

        Assert.NotNull(first);
        Assert.Same(first, catalog.WatcherForTest);
    }

    [Fact]
    public async Task OnFileEvent_FoldersOwnChangeNotice_DoesNotListTheFolderAgain()
    {
        _folder.WriteFile("sub/a.png", 1);
        (AssetCatalog catalog, Changes changes) = await ScanAsync();
        _folder.WriteFile("sub/unreported.png", 1);
        string reported = _folder.WriteFile("c.png", 1);

        catalog.OnFileEvent(WatcherChangeTypes.Changed, _folder.PathOf("sub"));
        catalog.OnFileEvent(WatcherChangeTypes.Created, reported);

        await AssertBecomesAsync(changes, Names(catalog), "sub/a.png", "c.png");
    }

    [Fact]
    public async Task OnWatcherError_BufferOverflow_ScansEverythingAndKeepsTheWatcher()
    {
        _folder.WriteFile("a.png", 1);
        (AssetCatalog catalog, Changes changes) = await ScanAsync();
        catalog.StartWatching();
        FileSystemWatcher watcher = Silenced(catalog);
        _folder.WriteFile("lost/b.png", 1);

        catalog.OnWatcherError(watcher, new InternalBufferOverflowException());

        await AssertBecomesAsync(changes, Names(catalog), "a.png", "lost/b.png");
        Assert.Same(watcher, catalog.WatcherForTest);
    }

    [Fact]
    public async Task OnWatcherError_AnyOtherError_ScansEverythingAndWatchesAgain()
    {
        _folder.WriteFile("a.png", 1);
        (AssetCatalog catalog, Changes changes) = await ScanAsync();
        catalog.StartWatching();
        FileSystemWatcher failed = Silenced(catalog);
        _folder.WriteFile("b.png", 1);

        catalog.OnWatcherError(failed, new IOException("simulated watcher error"));
        await AssertBecomesAsync(changes, Names(catalog), "a.png", "b.png");

        _folder.WriteFile("c.png", 1);
        await AssertBecomesAsync(changes, Names(catalog), "a.png", "b.png", "c.png");
        Assert.NotSame(failed, catalog.WatcherForTest);
    }

    [Fact]
    public async Task OnWatcherError_RootThatIsGone_EndsTheWatching()
    {
        string root = Path.GetDirectoryName(_folder.WriteFile("project/a.png", 1))!;
        (AssetCatalog catalog, _) = await ScanAsync(root);
        catalog.StartWatching();
        FileSystemWatcher failed = Silenced(catalog);
        failed.Dispose();
        Directory.Delete(root, recursive: true);

        catalog.OnWatcherError(failed, new IOException("simulated watcher error"));

        Assert.True(SpinWait.SpinUntil(() => catalog.WatcherForTest is null, Patience), "The watcher was kept.");
        Assert.Equal(["a.png"], Names(catalog)());
    }

    [Fact]
    public async Task OnWatcherError_IndexThatCannotBeSaved_StillBringsTheEntriesUpToDate()
    {
        string indexPath = Path.Combine(_outside.Root, "assets.index");
        _folder.WriteFile("a.png", 1);
        (AssetCatalog catalog, Changes changes) = await ScanAsync(indexPath: indexPath);
        catalog.StartWatching();
        FileSystemWatcher watcher = Silenced(catalog);
        File.Delete(indexPath);
        Directory.CreateDirectory(indexPath);
        _folder.WriteFile("b.png", 1);

        catalog.OnWatcherError(watcher, new InternalBufferOverflowException());

        await AssertBecomesAsync(changes, Names(catalog), "a.png", "b.png");
        catalog.Dispose();
    }

    [Fact]
    public async Task Dispose_StopsTheWatching()
    {
        _folder.WriteFile("a.png", 1);
        (AssetCatalog catalog, Changes changes) = await ScanAsync();
        catalog.StartWatching();

        catalog.Dispose();
        catalog.Dispose();
        _folder.WriteFile("b.png", 1);
        catalog.OnFileEvent(WatcherChangeTypes.Created, _folder.PathOf("b.png"));
        await Task.Delay(500);

        Assert.Equal(0, changes.Count);
        Assert.Equal(["a.png"], Names(catalog)());
        Assert.Null(catalog.WatcherForTest);
        Assert.Throws<ObjectDisposedException>(catalog.StartWatching);
    }

    [Fact]
    public async Task StartWatching_RootThatIsGone_Throws()
    {
        string root = Path.GetDirectoryName(_folder.WriteFile("project/a.png", 1))!;
        (AssetCatalog catalog, _) = await ScanAsync(root);
        Directory.Delete(root, recursive: true);

        Assert.Throws<DirectoryNotFoundException>(catalog.StartWatching);
        Assert.Null(catalog.WatcherForTest);
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(int.MaxValue + 1.0)]
    public async Task OpenAsync_WatchDebounceATimerCannotTake_Throws(double milliseconds)
    {
        var options = new AssetCatalogOptions { WatchDebounce = TimeSpan.FromMilliseconds(milliseconds) };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => AssetCatalog.OpenAsync(_folder.Root, options));
    }
}
