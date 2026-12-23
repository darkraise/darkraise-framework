using Darkraise.Assets;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets;

public sealed class RawThumbnailTests : IDisposable
{
    private readonly AssetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task GetThumbnailAsync_CameraRaw_DrawsThePreviewInTheFile()
    {
        _folder.WriteFile("a.dng", AssetFolder.Dng(preview: (10, 20, 30)));
        AssetEntry entry = Assert.Single((await AssetCatalog.ScanAsync(_folder.Root)).Entries);
        var service = new ThumbnailService([new ImagePreviewProvider(CodecRegistry.CreateDefault())]);

        ThumbnailResult result = await service.GetThumbnailAsync(entry, 8);

        Assert.Null(result.FailureReason);
        using PixelBuffer pixels = result.Pixels!;
        Assert.Equal((8, 6), (pixels.Width, pixels.Height));
        byte[] pixel = pixels.Format == PixelFormat.Rgba8 ? [10, 20, 30, 255] : [30, 20, 10, 255];
        for (int y = 0; y < 6; y++)
        {
            for (int x = 0; x < 8; x++)
                Assert.Equal(pixel, pixels.GetRow(0, y).Slice(x * 4, 4).ToArray());
        }
    }

    // The sRGB numbers of that Adobe RGB colour, from the matrices and curves of the two specifications.
    [Fact]
    public async Task GetThumbnailAsync_CameraRawWithAnAdobeRgbPreview_IsInSRgb()
    {
        _folder.WriteFile("a.dng", AssetFolder.Dng(preview: (150, 100, 50), previewColorSpace: 3));
        AssetEntry entry = Assert.Single((await AssetCatalog.ScanAsync(_folder.Root)).Entries);

        ThumbnailResult result = await new ThumbnailService([
            new ImagePreviewProvider(CodecRegistry.CreateDefault()),
        ]).GetThumbnailAsync(entry, 8);

        Assert.Null(result.FailureReason);
        using PixelBuffer pixels = result.Pixels!;
        Assert.Equal(AssetPreview.Format, pixels.Format);
        Assert.Null(pixels.IccProfile);
        Assert.Equal(new byte[] { 42, 100, 167, 255 }, pixels.GetRow(0, 3).Slice(4 * 4, 4).ToArray());
    }

    // Without NewSubFileType the first picture is no preview to the raw decoder; the TIFF codec still reads it.
    [Fact]
    public async Task GetThumbnailAsync_CameraRawWithAnotherFirstPicture_DrawsWhatACodecReads()
    {
        byte[] dng = AssetFolder.Dng(preview: (10, 20, 30));
        dng[8 + 2]--;
        _folder.WriteFile("a.dng", dng);
        AssetEntry entry = Assert.Single((await AssetCatalog.ScanAsync(_folder.Root)).Entries);

        ThumbnailResult result = await new ThumbnailService([
            new ImagePreviewProvider(CodecRegistry.CreateDefault()),
        ]).GetThumbnailAsync(entry, 8);

        Assert.Null(result.FailureReason);
        using PixelBuffer pixels = result.Pixels!;
        Assert.Equal((8, 6), (pixels.Width, pixels.Height));
        Assert.Equal(
            pixels.Format == PixelFormat.Rgba8 ? [10, 20, 30, 255] : new byte[] { 30, 20, 10, 255 },
            pixels.GetRow(0, 3).Slice(4 * 4, 4).ToArray()
        );
    }

    // A raw is not developed for a thumbnail.
    [Fact]
    public async Task GetThumbnailAsync_CameraRawWithoutAPreview_Fails()
    {
        _folder.WriteFile("a.dng", AssetFolder.Dng());
        AssetEntry entry = Assert.Single((await AssetCatalog.ScanAsync(_folder.Root)).Entries);
        var provider = new ImagePreviewProvider(CodecRegistry.CreateDefault());

        ThumbnailResult result = await new ThumbnailService([provider]).GetThumbnailAsync(entry, 8);

        Assert.False(result.Success);
        Assert.Equal("The camera raw file has no preview.", result.FailureReason);
        Assert.Throws<UnsupportedFormatException>(() => provider.CreatePreview(entry, 8, CancellationToken.None));
    }
}
