using Darkraise.Assets;
using Darkraise.IO;

namespace Darkraise.Tests.Assets;

public sealed class AssetCatalogChangeTests : IDisposable
{
    private readonly AssetFolder _folder = new();
    private readonly AssetFolder _cache = new();
    private readonly List<AssetCatalog> _catalogs = [];
    private int _opened;

    public void Dispose()
    {
        foreach (AssetCatalog catalog in _catalogs)
            catalog.Dispose();
        _folder.Dispose();
        _cache.Dispose();
    }

    private string IndexPath => Path.Combine(_cache.Root, "assets.index");

    // Every read of an asset's content goes through this, so it counts the files a change opens.
    private AssetCatalogOptions Options() =>
        new()
        {
            IndexPath = IndexPath,
            OpenSource = path =>
            {
                Interlocked.Increment(ref _opened);
                return ByteSource.FromFile(path);
            },
        };

    private int TakeOpened() => Interlocked.Exchange(ref _opened, 0);

    private async Task<AssetCatalog> ScanAsync()
    {
        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root, Options());
        _catalogs.Add(catalog);
        TakeOpened();
        return catalog;
    }

    private static IEnumerable<string> Names(AssetCatalog catalog) => catalog.Entries.Select(e => e.RelativePath);

    [Fact]
    public async Task ApplyChanges_NewFile_IsListed()
    {
        _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        string added = _folder.WriteFile("sub/b.png", AssetFolder.EncodeImage("png", 5, 3));

        catalog.ApplyChanges([added]);

        Assert.Equal(
            [("a.png", AssetKind.Image, 0, 0), ("sub/b.png", AssetKind.Image, 5, 3)],
            catalog.Entries.Select(e => (e.RelativePath, e.Kind, e.Width, e.Height))
        );
        Assert.Equal(added, catalog.Entries[1].Path);
    }

    [Fact]
    public async Task ApplyChanges_ChangedFile_IsTheOnlyOneReadAgain()
    {
        string changed = _folder.WriteFile("a.png", AssetFolder.EncodeImage("png", 5, 3));
        _folder.WriteFile("b.png", AssetFolder.EncodeImage("png", 4, 4));
        AssetCatalog catalog = await ScanAsync();
        DateTime later = File.GetLastWriteTimeUtc(changed).AddMinutes(1);
        _folder.WriteFile("a.png", AssetFolder.EncodeImage("png", 7, 2));
        File.SetLastWriteTimeUtc(changed, later);

        catalog.ApplyChanges([changed]);

        Assert.Equal(1, TakeOpened());
        Assert.Equal([("a.png", 7, 2), ("b.png", 4, 4)], catalog.Entries.Select(e => (e.RelativePath, e.Width, e.Height)));
        Assert.Equal(later, catalog.Entries[0].LastWriteTimeUtc);
    }

    [Fact]
    public async Task ApplyChanges_FileThatIsAsItWas_ChangesNothing()
    {
        string unchanged = _folder.WriteFile("a.png", AssetFolder.EncodeImage("png", 5, 3));
        AssetCatalog catalog = await ScanAsync();
        IReadOnlyList<AssetEntry> before = catalog.Entries;

        catalog.ApplyChanges([unchanged]);

        Assert.Equal(0, TakeOpened());
        Assert.Same(before, catalog.Entries);
    }

    [Fact]
    public async Task ApplyChanges_MissingFile_IsDropped()
    {
        string deleted = _folder.WriteFile("sub/a.png", 1);
        _folder.WriteFile("sub/b.png", 1);
        AssetCatalog catalog = await ScanAsync();
        File.Delete(deleted);

        catalog.ApplyChanges([deleted]);

        Assert.Equal(["sub/b.png"], Names(catalog));
    }

    [Fact]
    public async Task ApplyChanges_MissingFolder_DropsEverythingBelowIt()
    {
        _folder.WriteFile("a.png", 1);
        _folder.WriteFile("sub/b.png", 1);
        _folder.WriteFile("sub/deep/c.png", 1);
        _folder.WriteFile("subway/d.png", 1);
        AssetCatalog catalog = await ScanAsync();
        Directory.Delete(_folder.PathOf("sub"), recursive: true);

        catalog.ApplyChanges([_folder.PathOf("sub")]);

        Assert.Equal(["a.png", "subway/d.png"], Names(catalog));
    }

    [Fact]
    public async Task ApplyChanges_NewFolder_ListsEverythingBelowItOnce()
    {
        _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        string file = _folder.WriteFile("moved/b.png", 1);
        string deepFile = _folder.WriteFile("moved/deep/c.png", 1);
        _folder.WriteFile("moved/obj/d.png", 1);

        catalog.ApplyChanges([_folder.PathOf("moved"), _folder.PathOf("moved/deep"), deepFile, file]);

        Assert.Equal(["a.png", "moved/b.png", "moved/deep/c.png"], Names(catalog));
    }

    [Fact]
    public async Task ApplyChanges_PathInsideAnIgnoredFolder_IsSkipped()
    {
        _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        string inIgnored = _folder.WriteFile("bin/b.png", 1);
        string deepInIgnored = _folder.WriteFile("sub/Obj/deep/c.png", 1);
        string fileNamedLikeOne = _folder.WriteFile("keep/obj", 1);

        catalog.ApplyChanges([
            inIgnored,
            deepInIgnored,
            _folder.PathOf("bin"),
            _folder.PathOf("sub/Obj"),
            _folder.PathOf("sub/Obj/deep"),
            fileNamedLikeOne,
        ]);

        Assert.Equal(["a.png", "keep/obj"], Names(catalog));
    }

    [Fact]
    public async Task ApplyChanges_FileRenamedInCaseOnly_IsListedUnderItsNewName()
    {
        string old = _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        string renamed = _folder.PathOf("A.png");
        File.Move(old, renamed);

        catalog.ApplyChanges([old, renamed]);

        Assert.Equal(["A.png"], Names(catalog));
    }

    [Fact]
    public async Task ApplyChanges_FolderRenamedInCaseOnly_ListsItsFilesUnderTheNewName()
    {
        _folder.WriteFile("sub/a.png", 1);
        _folder.WriteFile("sub/deep/b.png", 1);
        AssetCatalog catalog = await ScanAsync();
        string old = _folder.PathOf("sub");
        string renamed = _folder.PathOf("Sub");
        Directory.Move(old, _folder.PathOf("between"));
        Directory.Move(_folder.PathOf("between"), renamed);

        catalog.ApplyChanges([old, renamed]);

        Assert.Equal(["Sub/a.png", "Sub/deep/b.png"], Names(catalog));
    }

    [Fact]
    public async Task ApplyChanges_FolderAndFileSwappingPlaces_FollowsTheDisk()
    {
        _folder.WriteFile("x/a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        string swapped = _folder.PathOf("x");

        Directory.Delete(swapped, recursive: true);
        _folder.WriteFile("x", 1);
        catalog.ApplyChanges([swapped]);
        Assert.Equal(["x"], Names(catalog));

        File.Delete(swapped);
        _folder.WriteFile("x/b.png", 1);
        catalog.ApplyChanges([swapped]);
        Assert.Equal(["x/b.png"], Names(catalog));
    }

    [Fact]
    public async Task ApplyChanges_PathOutsideTheRoot_ChangesNothing()
    {
        _folder.WriteFile("a.png", 1);
        _folder.WriteFile("sub/a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        IReadOnlyList<AssetEntry> before = catalog.Entries;
        string outside = _cache.WriteFile("a.png", 1);
        string missingOutside = _cache.PathOf("sub/a.png");

        catalog.ApplyChanges([outside, missingOutside, _cache.Root]);

        Assert.Same(before, catalog.Entries);
    }

    [Fact]
    public async Task Changed_IsRaisedOnlyWhenTheEntriesChange()
    {
        string file = _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        List<int> counts = [];
        catalog.Changed += (sender, _) => counts.Add(((AssetCatalog)sender!).Entries.Count);

        await catalog.RefreshAsync();
        catalog.ApplyChanges([file]);
        Assert.Empty(counts);

        _folder.WriteFile("b.png", 1);
        await catalog.RefreshAsync();
        Assert.Equal([2], counts);

        catalog.ApplyChanges([_folder.WriteFile("c.png", 1)]);
        Assert.Equal([2, 3], counts);
    }

    [Fact]
    public async Task Changed_HandlerThatThrows_StopsNeitherTheRefreshNorTheOtherHandlers()
    {
        _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        int reached = 0;
        catalog.Changed += (_, _) => throw new InvalidOperationException("handler failure");
        catalog.Changed += (_, _) => reached++;
        _folder.WriteFile("b.png", 1);

        await catalog.RefreshAsync();

        Assert.Equal(1, reached);
        Assert.Equal(["a.png", "b.png"], Names(catalog));
    }

    [Fact]
    public async Task Dispose_SavesTheChangesAppliedSinceTheLastScan()
    {
        _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await ScanAsync();
        catalog.ApplyChanges([_folder.WriteFile("b.png", 1)]);

        AssetCatalog beforeDispose = await AssetCatalog.OpenAsync(_folder.Root, Options());
        catalog.Dispose();
        AssetCatalog afterDispose = await AssetCatalog.OpenAsync(_folder.Root, Options());

        Assert.Equal(["a.png"], Names(beforeDispose));
        Assert.Equal(["a.png", "b.png"], Names(afterDispose));
    }
}
