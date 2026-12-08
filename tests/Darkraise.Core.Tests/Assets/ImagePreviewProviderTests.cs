using Darkraise.Assets;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets;

public sealed class ImagePreviewProviderTests : IDisposable
{
    private readonly AssetFolder _folder = new();
    private readonly ImagePreviewProvider _provider = new(CodecRegistry.CreateDefault());

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(AssetKind.Image, true)]
    [InlineData(AssetKind.Other, false)]
    public void CanPreview_OnlyImages(AssetKind kind, bool expected)
    {
        var entry = new AssetEntry("a", "a", kind, 0, default);

        Assert.Equal(expected, _provider.CanPreview(entry));
    }

    [Theory]
    [InlineData(8, 4, 4, 4, 2)]
    [InlineData(4, 8, 4, 2, 4)]
    [InlineData(5, 3, 2, 2, 1)]
    [InlineData(100, 1, 10, 10, 1)]
    [InlineData(2, 2, 64, 2, 2)]
    public void CreatePreview_FitsTheLongerSide_KeepingAspect_NeverUpscaling(
        int width,
        int height,
        int maxDimension,
        int expectedWidth,
        int expectedHeight
    )
    {
        AssetEntry entry = _folder.WritePng("a.png", width, height, (_, _) => (10, 20, 30, 255));

        using PixelBuffer preview = _provider.CreatePreview(entry, maxDimension);

        Assert.Equal((expectedWidth, expectedHeight), (preview.Width, preview.Height));
        Assert.Equal(AssetPreview.Format, preview.Format);
        Assert.Equal<byte>([30, 20, 10, 255], preview.GetRow(0, expectedHeight - 1)[^4..].ToArray());
    }

    [Fact]
    public void CreatePreview_ImageThatFits_KeepsEveryPixel_Premultiplied()
    {
        AssetEntry entry = _folder.WritePng(
            "a.png",
            2,
            1,
            (x, _) => x == 0 ? ((byte)255, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)255, (byte)0, (byte)128)
        );

        using PixelBuffer preview = _provider.CreatePreview(entry, 64);

        Assert.Equal<byte>([0, 0, 255, 255, 0, 128, 0, 128], preview.GetRow(0, 0).ToArray());
    }

    [Fact]
    public void CreatePreview_Downscaled_AveragesPremultipliedColour()
    {
        // Straight-alpha averaging would bleed the transparent pixels' green into the result.
        AssetEntry entry = _folder.WritePng(
            "a.png",
            2,
            2,
            (x, _) => x == 0 ? ((byte)255, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)255, (byte)0, (byte)0)
        );

        using PixelBuffer preview = _provider.CreatePreview(entry, 1);

        Assert.Equal<byte>([0, 0, 128, 128], preview.GetRow(0, 0).ToArray());
    }

    [Fact]
    public void CreatePreview_CancelledToken_Throws()
    {
        AssetEntry entry = _folder.WritePng("a.png", 4, 4, (_, _) => (1, 2, 3, 255));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => _provider.CreatePreview(entry, 2, cancelled.Token));
    }
}
