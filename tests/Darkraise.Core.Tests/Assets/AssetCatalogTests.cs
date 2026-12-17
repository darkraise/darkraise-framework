using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

public sealed class AssetCatalogTests : IDisposable
{
    private readonly AssetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task ScanAsync_ListsEveryFileUnderTheRoot_SortedByFileNameThenPath()
    {
        _folder.WriteFile("b.png", 3);
        _folder.WriteFile("a.txt", 5);
        _folder.WriteFile("sub/C.PNG", 7);
        _folder.WriteFile("z/a.png", 1);
        _folder.WriteFile("y/a.png", 2);

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(Path.GetFullPath(_folder.Root), catalog.Root);
        Assert.Equal(["y/a.png", "z/a.png", "a.txt", "b.png", "sub/C.PNG"], catalog.Entries.Select(e => e.RelativePath));
        Assert.Equal([2L, 1L, 5L, 3L, 7L], catalog.Entries.Select(e => e.Length));
        AssetEntry nested = catalog.Entries[4];
        Assert.Equal(Path.Combine(catalog.Root, "sub", "C.PNG"), nested.Path);
        Assert.Equal(File.GetLastWriteTimeUtc(nested.Path), nested.LastWriteTimeUtc);
    }

    [Fact]
    public async Task ScanAsync_SkipsTheDefaultIgnoredFolders_AtAnyDepth()
    {
        _folder.WriteFile(".git/a.png", 1);
        _folder.WriteFile("sub/Node_Modules/b.png", 1);
        _folder.WriteFile("bin/c.png", 1);
        _folder.WriteFile("sub/deep/obj/d.png", 1);
        _folder.WriteFile("keep/e.png", 1);
        _folder.WriteFile("bin.png", 1);
        _folder.WriteFile("keep/obj", 1);

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(["bin.png", "keep/e.png", "keep/obj"], catalog.Entries.Select(e => e.RelativePath));
    }

    [Fact]
    public async Task ScanAsync_IgnoredFolderNames_ReplaceTheDefaults()
    {
        _folder.WriteFile(".git/a.png", 1);
        _folder.WriteFile("Library/b.png", 1);
        _folder.WriteFile("c.png", 1);

        AssetCatalog none = await AssetCatalog.ScanAsync(_folder.Root, new AssetCatalogOptions { IgnoredFolderNames = [] });
        AssetCatalog more = await AssetCatalog.ScanAsync(
            _folder.Root,
            new AssetCatalogOptions { IgnoredFolderNames = [.. AssetCatalogOptions.DefaultIgnoredFolderNames, "library"] }
        );

        Assert.Equal([".git/a.png", "Library/b.png", "c.png"], none.Entries.Select(e => e.RelativePath));
        Assert.Equal(["c.png"], more.Entries.Select(e => e.RelativePath));
    }

    [Fact]
    public async Task ScanAsync_MissingRoot_Throws()
    {
        string missing = Path.Combine(_folder.Root, "missing");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => AssetCatalog.ScanAsync(missing));
    }

    [Fact]
    public async Task ScanAsync_CancelledToken_Throws()
    {
        _folder.WriteFile("a.png", 1);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AssetCatalog.ScanAsync(_folder.Root, cancelled.Token));
    }
}
