using System.Buffers.Binary;
using Darkraise.Assets;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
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

    [Theory]
    [InlineData(64, 2, 4)]
    [InlineData(2, 1, 2)]
    public void CreatePreview_TurnsAPhotographUpright(int maxDimension, int width, int height)
    {
        // Orientation 6 is a quarter turn to the right: the left half of the stored picture is the top of the shown one.
        using PixelBuffer stored = PixelBuffer.Allocate(4, 2, PixelFormat.Rgb8);
        stored.Orientation = 6;
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 4; x++)
            stored.GetRow(0, y).Slice(x * 3, 3).Fill(x < 2 ? (byte)250 : (byte)10);
        using var file = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(stored)], file, new PngEncoderOptions());

        using PixelBuffer preview = _provider.CreatePreview(
            _folder.Write("turned.png", file.ToArray(), AssetKind.Image),
            maxDimension
        );

        Assert.Equal((width, height, 1), (preview.Width, preview.Height, preview.Orientation));
        Assert.Equal(250, preview.GetRow(0, 0)[0]);
        Assert.Equal(10, preview.GetRow(0, height - 1)[0]);
    }

    // TIFF previews through the portable codec: its straight alpha arrives premultiplied.
    [Fact]
    public void CreatePreview_Tiff_KeepsEveryPixel_Premultiplied()
    {
        AssetEntry entry = _folder.WriteImage(
            "a.tif",
            "tiff",
            2,
            1,
            (x, _) => x == 0 ? ((byte)255, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)255, (byte)0, (byte)128)
        );

        using PixelBuffer preview = _provider.CreatePreview(entry, 64);

        Assert.Equal<byte>([0, 0, 255, 255, 0, 128, 0, 128], preview.GetRow(0, 0)[..8].ToArray());
    }

    // JPEG 2000 previews through its codec: a lossless JP2 file's straight alpha arrives premultiplied.
    [Fact]
    public void CreatePreview_Jpeg2000_KeepsEveryPixel_Premultiplied()
    {
        AssetEntry entry = _folder.WriteImage(
            "a.jp2",
            "jpeg2000",
            2,
            1,
            (x, _) => x == 0 ? ((byte)255, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)255, (byte)0, (byte)128)
        );

        using PixelBuffer preview = _provider.CreatePreview(entry, 64);

        Assert.Equal<byte>([0, 0, 255, 255, 0, 128, 0, 128], preview.GetRow(0, 0)[..8].ToArray());
    }

    // A CIELab TIFF reaches the preview through the sRGB the codec offers beside Lab: white, black, and the gray of L* 50.2.
    [Fact]
    public void CreatePreview_LabTiff_IsConvertedToSRgb()
    {
        AssetEntry entry = _folder.Write("lab.tif", AssetFolder.Tiff(1, 8, [255, 0, 0, 0, 0, 0, 128, 0, 0]), AssetKind.Image);

        using PixelBuffer preview = _provider.CreatePreview(entry, 64);

        Assert.Equal((3, 1), (preview.Width, preview.Height));
        Assert.Equal<byte>([255, 255, 255, 255, 0, 0, 0, 255, 119, 119, 119, 255], preview.GetRow(0, 0)[..12].ToArray());
    }

    // Bilevel pages arrive in JBIG2's own polarity, 1 black, and show as gray.
    [Theory]
    [InlineData(false, 255)]
    [InlineData(true, 0)]
    public void CreatePreview_Jbig2_ShowsThePageInItsColour(bool black, byte gray)
    {
        AssetEntry entry = _folder.Write("a.jb2", AssetFolder.Jbig2(3, 1, black), AssetKind.Image);

        using PixelBuffer preview = _provider.CreatePreview(entry, 64);

        Assert.Equal((3, 1), (preview.Width, preview.Height));
        Assert.Equal<byte>([gray, gray, gray, 255], preview.GetRow(0, 0)[..4].ToArray());
    }

    // The same three colours in a JP2 file, whose CIELab stores b* 0 as 96: an sRGB file with its colour space renamed.
    [Fact]
    public void CreatePreview_LabJpeg2000_IsConvertedToSRgb()
    {
        AssetEntry entry = _folder.WriteImage("lab.jp2", "jpeg2000", 3, 1, (x, _) => ((byte)(x * 128 - x / 2), 128, 96, 255));
        byte[] file = File.ReadAllBytes(entry.Path);
        file[file.AsSpan().IndexOf("colr"u8) + 10] = 14;
        File.WriteAllBytes(entry.Path, file);

        using PixelBuffer preview = _provider.CreatePreview(entry, 64);

        Assert.Equal((3, 1), (preview.Width, preview.Height));
        Assert.Equal<byte>([0, 0, 0, 255, 119, 119, 119, 255, 255, 255, 255, 255], preview.GetRow(0, 0)[..12].ToArray());
    }

    [Theory]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("pixels")]
    [InlineData("decompressed bytes")]
    public void CreatePreview_ImagePastAGivenLimit_IsRefused(string limit)
    {
        // An 8x4 PNG has 32 pixels and inflates to 4 rows of at least a filter byte and a byte of pixels, however the
        // encoder packs them.
        DecodeLimits limits = limit switch
        {
            "width" => new DecodeLimits { MaxWidth = 7 },
            "height" => new DecodeLimits { MaxHeight = 3 },
            "pixels" => new DecodeLimits { MaxPixels = 31 },
            _ => new DecodeLimits { MaxDecompressedBytes = 7 },
        };
        var provider = new ImagePreviewProvider(CodecRegistry.CreateDefault(), limits);
        AssetEntry entry = _folder.WritePng("a.png", 8, 4, (_, _) => (10, 20, 30, 255));

        Assert.Throws<ImageLimitExceededException>(() => provider.CreatePreview(entry, 4));
    }

    [Fact]
    public void CreatePreview_ImagePastTheDefaultLimits_IsRefusedInsteadOfDecoded()
    {
        // A 24-bit BMP header that declares 12,000 x 12,000 pixels, which would decode to 576 MB. Without the preview
        // limits the codec accepts the size and fails on the missing rows instead.
        byte[] header = new byte[54];
        "BM"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(18), 12_000);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(22), 12_000);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(28), 24);
        AssetEntry entry = _folder.Write("huge.bmp", header, AssetKind.Image);

        Assert.Throws<ImageLimitExceededException>(() => _provider.CreatePreview(entry, 64));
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
