using Darkraise.Assets;
using Darkraise.DependencyInjection;
using Darkraise.Imaging.Codecs;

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
}
