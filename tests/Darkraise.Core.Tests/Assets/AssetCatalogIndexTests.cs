using Darkraise.Assets;
using Darkraise.IO;

namespace Darkraise.Tests.Assets;

public sealed class AssetCatalogIndexTests : IDisposable
{
    private readonly AssetFolder _folder = new();
    private readonly AssetFolder _cache = new();
    private int _opened;

    public void Dispose()
    {
        _folder.Dispose();
        _cache.Dispose();
    }

    private string IndexPath => Path.Combine(_cache.Root, "nested", "assets.index");

    // Every read of an asset's content goes through this, so it counts the files a scan opens.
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

    [Fact]
    public async Task RefreshAsync_UnchangedProject_OpensNoAssetFile()
    {
        _folder.WriteFile("art/five-by-three.png", AssetFolder.EncodeImage("png", 5, 3));
        _folder.WriteFile("model.bin", [.. "glTF"u8, 2, 0, 0, 0, 20, 0, 0, 0, .. new byte[8]]);
        _folder.WriteText("notes.txt", "text");
        AssetCatalog first = await AssetCatalog.ScanAsync(_folder.Root, Options());
        Assert.Equal(3, TakeOpened());

        AssetCatalog reopened = await AssetCatalog.OpenAsync(_folder.Root, Options());
        Assert.Equal(first.Entries, reopened.Entries);
        Assert.Equal(
            [
                ("art/five-by-three.png", AssetKind.Image, 5, 3),
                ("model.bin", AssetKind.Model, 0, 0),
                ("notes.txt", AssetKind.Other, 0, 0),
            ],
            reopened.Entries.Select(e => (e.RelativePath, e.Kind, e.Width, e.Height))
        );

        await reopened.RefreshAsync();

        Assert.Equal(0, TakeOpened());
        Assert.Equal(first.Entries, reopened.Entries);
    }

    [Fact]
    public async Task RefreshAsync_ChangedAndNewFiles_AreTheOnlyOnesOpened()
    {
        _folder.WriteText("a.txt", "one");
        string changed = _folder.WriteText("b.txt", "two");
        await AssetCatalog.ScanAsync(_folder.Root, Options());
        TakeOpened();
        DateTime later = File.GetLastWriteTimeUtc(changed).AddMinutes(1);
        _folder.WriteText("b.txt", "2wo");
        File.SetLastWriteTimeUtc(changed, later);
        _folder.WriteText("c.txt", "three");

        AssetCatalog second = await AssetCatalog.OpenAsync(_folder.Root, Options());
        await second.RefreshAsync();

        Assert.Equal(2, TakeOpened());
        Assert.Equal(["a.txt", "b.txt", "c.txt"], second.Entries.Select(e => e.RelativePath));
        Assert.Equal(later, second.Entries[1].LastWriteTimeUtc);

        AssetCatalog third = await AssetCatalog.OpenAsync(_folder.Root, Options());
        await third.RefreshAsync();

        Assert.Equal(0, TakeOpened());
        Assert.Equal(second.Entries, third.Entries);
    }

    [Fact]
    public async Task OpenAsync_ListsWhatTheIndexHolds_WithoutScanning()
    {
        _folder.WriteText("kept.txt", "kept");
        string deleted = _folder.WriteText("deleted.txt", "deleted");
        await AssetCatalog.ScanAsync(_folder.Root, Options());
        File.Delete(deleted);

        AssetCatalog reopened = await AssetCatalog.OpenAsync(_folder.Root, Options());
        Assert.Equal(["deleted.txt", "kept.txt"], reopened.Entries.Select(e => e.RelativePath));

        await reopened.RefreshAsync();
        Assert.Equal(["kept.txt"], reopened.Entries.Select(e => e.RelativePath));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("garbage")]
    [InlineData("truncated")]
    [InlineData("newer-version")]
    [InlineData("other-root")]
    [InlineData("path-outside-the-root")]
    [InlineData("rooted-path")]
    [InlineData("out-of-order")]
    [InlineData("unknown-kind")]
    [InlineData("negative-length")]
    public async Task OpenAsync_IndexThatCannotBeUsed_IsIgnoredAndReplaced(string fault)
    {
        string png = _folder.WriteText("a.png", "a");
        _folder.WriteText("b.png", "b");
        await AssetCatalog.ScanAsync(_folder.Root, Options());
        Spoil(fault, png);
        TakeOpened();

        AssetCatalog catalog = await AssetCatalog.OpenAsync(_folder.Root, Options());
        Assert.Empty(catalog.Entries);

        await catalog.RefreshAsync();
        Assert.Equal(2, TakeOpened());
        Assert.Equal(["a.png", "b.png"], catalog.Entries.Select(e => e.RelativePath));

        AssetCatalog reopened = await AssetCatalog.OpenAsync(_folder.Root, Options());
        Assert.Equal(catalog.Entries, reopened.Entries);
    }

    private void Spoil(string fault, string png)
    {
        string root = Path.GetFullPath(_folder.Root);
        byte[] valid = File.ReadAllBytes(IndexPath);
        AssetEntry entry = new(png, "a.png", AssetKind.Image, 1, File.GetLastWriteTimeUtc(png));
        switch (fault)
        {
            case "empty":
                File.WriteAllBytes(IndexPath, []);
                break;
            case "garbage":
                File.WriteAllBytes(IndexPath, [.. Enumerable.Range(0, 300).Select(i => (byte)(i * 37))]);
                break;
            case "truncated":
                File.WriteAllBytes(IndexPath, valid[..^5]);
                break;
            case "newer-version":
                valid[4]++;
                File.WriteAllBytes(IndexPath, valid);
                break;
            case "other-root":
                AssetIndex.Write(IndexPath, _cache.Root, [entry]);
                break;
            case "path-outside-the-root":
                AssetIndex.Write(IndexPath, root, [entry with { RelativePath = "../a.png" }]);
                break;
            case "rooted-path":
                AssetIndex.Write(IndexPath, root, [entry with { RelativePath = png.Replace('\\', '/') }]);
                break;
            case "out-of-order":
                AssetIndex.Write(IndexPath, root, [entry with { RelativePath = "b.png" }, entry]);
                break;
            case "unknown-kind":
                AssetIndex.Write(IndexPath, root, [entry with { Kind = (AssetKind)200 }]);
                break;
            case "negative-length":
                AssetIndex.Write(IndexPath, root, [entry with { Length = -1 }]);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(fault));
        }
    }
}
