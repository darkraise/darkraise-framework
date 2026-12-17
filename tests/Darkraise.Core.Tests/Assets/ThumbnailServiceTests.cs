using Darkraise.Assets;
using Darkraise.DependencyInjection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets;

public sealed class ThumbnailServiceTests : IDisposable
{
    private readonly AssetFolder _folder = new();
    private readonly ThumbnailService _service = new([new ImagePreviewProvider(CodecRegistry.CreateDefault())]);

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task GetThumbnailAsync_Image_ReturnsItsPreview()
    {
        AssetEntry entry = _folder.WritePng("a.png", 8, 4, (_, _) => (10, 20, 30, 255));

        ThumbnailResult result = await _service.GetThumbnailAsync(entry, 4);

        Assert.True(result.Success);
        using var pixels = result.Pixels!;
        Assert.Equal((4, 2), (pixels.Width, pixels.Height));
        Assert.Null(result.FailureReason);
    }

    [Fact]
    public async Task GetThumbnailAsync_NoProviderForTheEntry_FailsWithAReason()
    {
        AssetEntry entry = _folder.Write("a.txt", [1, 2, 3], AssetKind.Other);

        ThumbnailResult result = await _service.GetThumbnailAsync(entry, 4);

        Assert.False(result.Success);
        Assert.Null(result.Pixels);
        Assert.Equal("No preview is available for this kind of file.", result.FailureReason);
    }

    [Theory]
    [InlineData("undecodable")]
    [InlineData("missing")]
    public async Task GetThumbnailAsync_FileThatCannotBeRead_FailsWithAReason_InsteadOfThrowing(string fault)
    {
        AssetEntry entry = _folder.Write("a.png", [1, 2, 3, 4, 5, 6, 7, 8], AssetKind.Image);
        if (fault == "missing")
            File.Delete(entry.Path);

        ThumbnailResult result = await _service.GetThumbnailAsync(entry, 4);

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.FailureReason));
    }

    [Theory]
    [InlineData("invalid operation")]
    [InlineData("out of memory")]
    [InlineData("a cancellation nobody asked for")]
    [InlineData("thrown by CanPreview")]
    public async Task GetThumbnailAsync_ProviderThrowsAnything_FailsWithItsMessage_AndKeepsServing(string fault)
    {
        var provider = new FaultyPreviewProvider(fault);
        var service = new ThumbnailService([provider], new ThumbnailServiceOptions { MaxConcurrency = 1 });
        AssetEntry entry = _folder.Write("a.png", [1, 2, 3], AssetKind.Image);

        ThumbnailResult first = await service.GetThumbnailAsync(entry, 4).WaitAsync(TimeSpan.FromSeconds(5));
        ThumbnailResult second = await service.GetThumbnailAsync(entry, 4).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(first.Success);
        Assert.Equal("boom", first.FailureReason);
        // The only worker survived the first fault.
        Assert.Equal("boom", second.FailureReason);
    }

    [Fact]
    public async Task GetThumbnailAsync_CancelledToken_Throws()
    {
        AssetEntry entry = _folder.WritePng("a.png", 4, 4, (_, _) => (1, 2, 3, 255));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.GetThumbnailAsync(entry, 2, cancelled.Token));
    }

    [Fact]
    public async Task AddAssets_RegistersAThumbnailServiceThatPreviewsImages()
    {
        var container = new ServiceContainer();
        container.AddAssets();
        AssetEntry entry = _folder.WritePng("a.png", 2, 2, (_, _) => (1, 2, 3, 255));

        var service = container.GetRequiredService<ThumbnailService>();
        ThumbnailResult result = await service.GetThumbnailAsync(entry, 2);

        Assert.Same(service, container.GetRequiredService<ThumbnailService>());
        Assert.True(result.Success);
        result.Pixels!.Dispose();
    }

    [Fact]
    public async Task AddAssets_AlsoPreviewsModels()
    {
        var container = new ServiceContainer();
        container.AddAssets();
        AssetEntry entry = _folder.Write("a.obj", "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n"u8.ToArray(), AssetKind.Model);

        ThumbnailResult result = await container.GetRequiredService<ThumbnailService>().GetThumbnailAsync(entry, 16);

        Assert.True(result.Success, result.FailureReason);
        result.Pixels!.Dispose();
    }

    private sealed class FaultyPreviewProvider(string fault) : IAssetPreviewProvider
    {
        public bool CanPreview(AssetEntry entry) =>
            fault == "thrown by CanPreview" ? throw new InvalidOperationException("boom") : true;

        public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default) =>
            throw fault switch
            {
                "out of memory" => new InsufficientMemoryException("boom"),
                "a cancellation nobody asked for" => new OperationCanceledException("boom"),
                _ => new InvalidOperationException("boom"),
            };
    }
}
