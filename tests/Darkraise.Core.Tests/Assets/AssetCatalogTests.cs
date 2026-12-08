using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

public sealed class AssetCatalogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("darkraise-assets-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task ScanAsync_ListsEveryFileUnderTheRoot_SortedByRelativePath()
    {
        Write("b.png", 3);
        Write("a.txt", 5);
        Write("sub/C.PNG", 7);

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_root);

        Assert.Equal(Path.GetFullPath(_root), catalog.Root);
        Assert.Equal(["a.txt", "b.png", "sub/C.PNG"], catalog.Entries.Select(e => e.RelativePath));
        Assert.Equal([AssetKind.Other, AssetKind.Image, AssetKind.Image], catalog.Entries.Select(e => e.Kind));
        Assert.Equal([5L, 3L, 7L], catalog.Entries.Select(e => e.Length));
        AssetEntry nested = catalog.Entries[2];
        Assert.Equal(Path.Combine(catalog.Root, "sub", "C.PNG"), nested.Path);
        Assert.Equal(File.GetLastWriteTimeUtc(nested.Path), nested.LastWriteTimeUtc);
    }

    [Theory]
    [InlineData("a.png", AssetKind.Image)]
    [InlineData("a.JPG", AssetKind.Image)]
    [InlineData("a.jpeg", AssetKind.Image)]
    [InlineData("a.gif", AssetKind.Image)]
    [InlineData("a.bmp", AssetKind.Image)]
    [InlineData("a.png.txt", AssetKind.Other)]
    [InlineData("png", AssetKind.Other)]
    public async Task ScanAsync_ClassifiesByExtension(string name, AssetKind kind)
    {
        Write(name, 1);

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_root);

        Assert.Equal(kind, Assert.Single(catalog.Entries).Kind);
    }

    [Fact]
    public async Task ScanAsync_CancelledToken_Throws()
    {
        Write("a.png", 1);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AssetCatalog.ScanAsync(_root, cancelled.Token));
    }

    private void Write(string relativePath, int length)
    {
        string path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
    }
}
