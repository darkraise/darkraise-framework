using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

public sealed class AssetCatalogRefreshTests : IDisposable
{
    private readonly AssetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task OpenAsync_WithoutAnIndex_IsEmptyUntilRefreshed()
    {
        _folder.WriteFile("a.png", 1);

        AssetCatalog catalog = await AssetCatalog.OpenAsync(_folder.Root);
        Assert.Empty(catalog.Entries);

        await catalog.RefreshAsync();
        Assert.Equal(["a.png"], catalog.Entries.Select(e => e.RelativePath));
    }

    [Fact]
    public async Task OpenAsync_MissingRoot_Throws()
    {
        string missing = Path.Combine(_folder.Root, "missing");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => AssetCatalog.OpenAsync(missing));
    }

    [Fact]
    public async Task RefreshAsync_ReportsTheFilesFoundThenTheFilesRead()
    {
        int interval = AssetCatalog.ProgressInterval;
        int count = (interval * 2) + 5;
        for (int i = 0; i < count; i++)
            _folder.WriteFile($"{i}.txt", 0);
        AssetCatalog catalog = await AssetCatalog.OpenAsync(_folder.Root);
        var progress = new RecordingProgress();

        await catalog.RefreshAsync(progress);

        Assert.Equal(
            [
                new AssetScanProgress(interval, 0, 0),
                new AssetScanProgress(interval * 2, 0, 0),
                new AssetScanProgress(count, 0, count),
                new AssetScanProgress(count, interval, count),
                new AssetScanProgress(count, interval * 2, count),
                new AssetScanProgress(count, count, count),
            ],
            progress.Reports
        );
    }

    [Fact]
    public async Task RefreshAsync_SecondScan_ReadsOnlyWhatIsNewOrChanged()
    {
        _folder.WriteFile("a.png", 1);
        _folder.WriteFile("b.png", 1);
        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);
        _folder.WriteFile("b.png", 2);
        _folder.WriteFile("c.png", 1);
        var progress = new RecordingProgress();

        await catalog.RefreshAsync(progress);

        Assert.Equal([new AssetScanProgress(3, 0, 2), new AssetScanProgress(3, 2, 2)], progress.Reports);
        Assert.Equal([("a.png", 1L), ("b.png", 2L), ("c.png", 1L)], catalog.Entries.Select(e => (e.RelativePath, e.Length)));
    }

    [Fact]
    public async Task RefreshAsync_FileGoneFromTheDisk_IsDropped()
    {
        _folder.WriteFile("a.png", 1);
        _folder.WriteFile("sub/b.png", 1);
        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);
        Directory.Delete(_folder.PathOf("sub"), recursive: true);

        await catalog.RefreshAsync();

        Assert.Equal(["a.png"], catalog.Entries.Select(e => e.RelativePath));
    }

    [Fact]
    public async Task RefreshAsync_CancelledWhileScanning_LeavesTheCatalogueAsItWas()
    {
        _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);
        _folder.WriteFile("b.png", 1);
        using var cancellation = new CancellationTokenSource();
        var cancelOnFirstReport = new RecordingProgress(_ => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            catalog.RefreshAsync(cancelOnFirstReport, cancellation.Token)
        );

        Assert.Equal(["a.png"], catalog.Entries.Select(e => e.RelativePath));
    }

    [Fact]
    public async Task RefreshAsync_RunsOffTheCallersThread()
    {
        _folder.WriteFile("a.png", 1);
        AssetCatalog catalog = await AssetCatalog.OpenAsync(_folder.Root);
        int reportingThread = 0;
        using var reported = new ManualResetEventSlim();
        var progress = new RecordingProgress(_ =>
        {
            Interlocked.CompareExchange(ref reportingThread, Environment.CurrentManagedThreadId, 0);
            reported.Set();
        });

        Task refresh = catalog.RefreshAsync(progress);

        // This thread is held until the scan reports, so a scan that reports is running on another one.
        Assert.True(reported.Wait(TimeSpan.FromSeconds(10)), "The scan did not report.");
        Assert.NotEqual(Environment.CurrentManagedThreadId, reportingThread);
        await refresh;
    }

    [Fact]
    public async Task ScanAsync_WithProgress_ReportsToIt()
    {
        _folder.WriteFile("a.png", 1);
        var progress = new RecordingProgress();

        await AssetCatalog.ScanAsync(_folder.Root, new AssetCatalogOptions(), progress);

        Assert.Equal([new AssetScanProgress(1, 0, 1), new AssetScanProgress(1, 1, 1)], progress.Reports);
    }
}
