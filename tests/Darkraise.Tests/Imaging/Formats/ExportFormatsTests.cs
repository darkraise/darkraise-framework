using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Formats;

// The nine formats the engine's portable codecs added to Export: each is written, identified, compared with the
// document's pixels and opened again as a document.
public sealed class ExportFormatsTests
{
    private const int Width = 61;
    private const int Height = 47;
    private const PixelDepthOption Eight = PixelDepthOption.Bpc8;
    private const PixelDepthOption Sixteen = PixelDepthOption.Bpc16;

    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Name, options, coded bits a sample, and the largest difference a sample may show, in 8-bit steps.
    private static readonly (string Name, FormatOptions Options, int Bits, double Tolerance)[] Cases =
    [
        ("bmp", new BmpOptions(Alpha: true), 8, 0),
        ("tga", new TgaOptions(Alpha: true, Rle: false), 8, 0),
        ("tga-rle", new TgaOptions(Alpha: true, Rle: true), 8, 0),
        ("pnm-8", new PnmOptions(Eight, Alpha: true), 8, 0),
        ("pnm-16", new PnmOptions(Sixteen, Alpha: true), 16, 0),
        ("qoi", new QoiOptions(Alpha: true), 8, 0),
        ("avif-8", new AvifOptions(Lossless: false, 90, Eight), 8, 24),
        ("avif-10", new AvifOptions(Lossless: false, 90, Sixteen), 10, 24),
        ("avif-lossless-8", new AvifOptions(Lossless: true, 0, Eight), 8, 0),
        ("avif-lossless-10", new AvifOptions(Lossless: true, 0, Sixteen), 10, 0.25),
        ("heic-8", new HeicOptions(90, Eight), 8, 24),
        ("heic-10", new HeicOptions(90, Sixteen), 10, 24),
        ("jxl-8", new JpegXlOptions(Lossless: false, 0.5, Eight), 8, 24),
        ("jxl-16", new JpegXlOptions(Lossless: false, 0.5, Sixteen), 16, 24),
        ("jxl-lossless-8", new JpegXlOptions(Lossless: true, 0, Eight), 8, 0),
        ("jxl-lossless-16", new JpegXlOptions(Lossless: true, 0, Sixteen), 16, 0),
        ("jp2-8", new Jpeg2000Options(Lossless: false, 4, Eight), 8, 24),
        ("jp2-16", new Jpeg2000Options(Lossless: false, 4, Sixteen), 16, 24),
        ("jp2-ratio-1", new Jpeg2000Options(Lossless: false, 1, Eight), 8, 0),
        ("jp2-lossless-8", new Jpeg2000Options(Lossless: true, 0, Eight), 8, 0),
        ("jp2-lossless-16", new Jpeg2000Options(Lossless: true, 0, Sixteen), 16, 0),
    ];

    public static TheoryData<string, bool> Exports()
    {
        var data = new TheoryData<string, bool>();
        foreach (var row in Cases)
        {
            data.Add(row.Name, false);
            data.Add(row.Name, true);
        }
        return data;
    }

    private static ExportSettings Settings(FormatOptions options) =>
        new(
            ExportSettings.FormatIdOf(options),
            options,
            Resize: null,
            MetadataPolicy.Preserve,
            ExportColorMode.KeepWorkingProfile
        );

    // A smooth picture, so that a lossy encoder has little to lose: 16 bits a channel, blue first.
    private static ushort[] Picture(bool transparent, int width = Width, int height = Height)
    {
        var samples = new ushort[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            Span<ushort> pixel = samples.AsSpan(((y * width) + x) * 4, 4);
            pixel[0] = (ushort)(8_000 + (x * 700));
            pixel[1] = (ushort)(12_000 + (y * 800));
            pixel[2] = (ushort)(50_000 - (x * 300) - (y * 250));
            pixel[3] = transparent ? (ushort)(30_000 + (x * 400)) : ushort.MaxValue;
        }
        return samples;
    }

    private static async Task<(ExportResult Result, byte[] File)> ExportAsync(
        EngineRuntime engine,
        byte[] png,
        ExportSettings settings
    )
    {
        string folder = Directory.CreateTempSubdirectory("darkraise-export-").FullName;
        try
        {
            string source = Path.Combine(folder, "source.png");
            string target = Path.Combine(folder, "export.bin");
            await File.WriteAllBytesAsync(source, png, Ct);
            Document document = (await engine.Documents.OpenAsync(source, ct: Ct)).Document;
            using var pin = document.PinForComposite();
            ExportResult result = await engine.Export.ExportAsync(pin.Revision, target, settings, null, Ct);
            return (result, await File.ReadAllBytesAsync(target, Ct));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static byte[] Png(ushort[] picture, int width = Width, int height = Height, bool deep = true)
    {
        PixelFormat format = deep ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        byte[] pixels = deep ? MemoryMarshal.AsBytes(picture.AsSpan()).ToArray() : [.. picture.Select(v => (byte)(v >> 8))];
        using PixelBuffer buffer = PixelBuffer.Wrap(pixels, width, height, format, format.MinStride(0, width));
        using var output = new MemoryStream();
        var options = new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = deep ? 16 : 8 };
        Registry.Encode("png", [new EncodeFrame(buffer)], output, options, Ct);
        return output.ToArray();
    }

    private static string? Hint(FormatOptions options) => options is TgaOptions ? ".tga" : null;

    private static ImageInfo Identify(byte[] file, FormatOptions options) =>
        Registry.Identify(ByteSource.FromMemory(file), extensionHint: Hint(options), cancellationToken: Ct);

    // A BMP and a colour TGA always decode to four channels, so their headers' bits a pixel say what they store.
    private static bool StoresAlpha(byte[] file, ImageInfo info) =>
        info.FormatId switch
        {
            "bmp" => file[28] == 32,
            "tga" => file[16] == 32,
            _ => info.PixelFormat.AlphaMode != AlphaMode.None,
        };

    private static EngineRuntime NewEngine() => TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    [Theory]
    [MemberData(nameof(Exports))]
    public async Task A_picture_comes_back_from_each_format(string name, bool transparent)
    {
        var (_, options, bits, tolerance) = Cases.Single(c => c.Name == name);
        await using EngineRuntime engine = NewEngine();
        ushort[] picture = Picture(transparent);

        var (_, file) = await ExportAsync(engine, Png(picture), Settings(options));

        ImageInfo info = Identify(file, options);
        Assert.Equal(ExportSettings.FormatIdOf(options), info.FormatId);
        Assert.Equal((Width, Height), (info.Width, info.Height));
        Assert.Equal(bits, info.BitsPerSample);
        // PNM and QOI store the channel because the options ask for it; the others only when a pixel needs it.
        Assert.Equal(transparent || options is PnmOptions or QoiOptions, StoresAlpha(file, info));

        using PixelBuffer decoded = Registry.DecodeToBuffer(
            ByteSource.FromMemory(file),
            target: PixelFormat.Bgra16,
            extensionHint: Hint(options),
            cancellationToken: Ct
        );
        double worst = 0;
        for (int y = 0; y < Height; y++)
        {
            ReadOnlySpan<ushort> row = MemoryMarshal.Cast<byte, ushort>(decoded.GetRow(0, y));
            for (int i = 0; i < Width * 4; i++)
            {
                double wanted = picture[(y * Width * 4) + i];
                if (bits == 8)
                    wanted = Math.Floor(((wanted * 255) + 32_767) / 65_535) * 257;
                worst = Math.Max(worst, Math.Abs(row[i] - wanted) / 257);
            }
        }
        Assert.True(
            worst <= tolerance,
            string.Create(CultureInfo.InvariantCulture, $"The worst sample is {worst:F2} steps off.")
        );

        // TGA has no signature: it is known by its extension.
        string extension = Hint(options) ?? ".bin";
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-export-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, file, Ct);
        try
        {
            OpenResult opened = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Empty(opened.Warnings);
            Assert.Equal(new SizeI(Width, Height), opened.Document.CurrentRevision.CanvasSize);
            Assert.Equal(bits == 8 ? ColorDepth.Bpc8 : ColorDepth.Bpc16, opened.Document.CurrentRevision.Depth);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("bmp")]
    [InlineData("tga")]
    [InlineData("pnm")]
    [InlineData("pnm-16")]
    [InlineData("qoi")]
    public async Task Alpha_is_dropped_on_request(string name)
    {
        FormatOptions options = name switch
        {
            "bmp" => new BmpOptions(Alpha: false),
            "tga" => new TgaOptions(Alpha: false, Rle: false),
            "pnm" => new PnmOptions(Eight, Alpha: false),
            "pnm-16" => new PnmOptions(Sixteen, Alpha: false),
            _ => new QoiOptions(Alpha: false),
        };
        await using EngineRuntime engine = NewEngine();

        var (_, file) = await ExportAsync(engine, Png(Picture(transparent: true)), Settings(options));

        ImageInfo info = Identify(file, options);
        Assert.False(StoresAlpha(file, info));
        Assert.Equal(name == "pnm-16" ? 16 : 8, info.BitsPerSample);
    }

    [Theory]
    [InlineData(IcoSizes.S16 | IcoSizes.S32 | IcoSizes.S256, new[] { 16, 32 })]
    [InlineData(IcoSizes.S24 | IcoSizes.S48 | IcoSizes.S64 | IcoSizes.S128, new[] { 24, 48, 64 })]
    [InlineData(IcoSizes.S128 | IcoSizes.S256, new[] { 100 })]
    public async Task An_icon_holds_the_chosen_sizes_up_to_the_pictures(IcoSizes sizes, int[] sides)
    {
        await using EngineRuntime engine = NewEngine();

        var (_, file) = await ExportAsync(
            engine,
            Png(Picture(transparent: false, 100, 50), 100, 50),
            Settings(new IcoOptions(sizes))
        );

        int count = Registry.Identify(ByteSource.FromMemory(file), cancellationToken: Ct).FrameCount ?? 0;
        var found = new List<int>();
        for (int i = 0; i < count; i++)
        {
            using PixelBuffer image = Registry.DecodeToBuffer(ByteSource.FromMemory(file), i, cancellationToken: Ct);
            Assert.Equal(image.Width, image.Height);
            found.Add(image.Width);
            // Twice as wide as high: the picture is in the middle, with transparent bands over and under it.
            Assert.Equal(0, image.GetRow(0, 0)[3]);
            Assert.Equal(255, image.GetRow(0, image.Height / 2)[3]);
            Assert.Equal(0, image.GetRow(0, image.Height - 1)[3]);
        }
        Assert.Equal(sides, found.Order());
    }

    [Fact]
    public async Task An_icon_without_a_size_is_refused()
    {
        await using EngineRuntime engine = NewEngine();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ExportAsync(engine, Png(Picture(transparent: false)), Settings(new IcoOptions(IcoSizes.None)))
        );
    }

    // Export used to count the pixels beyond the picture as transparent ones.
    [Theory]
    [InlineData(ResampleFilter.Bilinear, 23)]
    [InlineData(ResampleFilter.Bilinear, 150)]
    [InlineData(ResampleFilter.Bicubic, 23)]
    [InlineData(ResampleFilter.Bicubic, 150)]
    [InlineData(ResampleFilter.Lanczos3, 23)]
    [InlineData(ResampleFilter.Lanczos3, 150)]
    public async Task An_opaque_picture_stays_opaque_when_it_is_resized(ResampleFilter filter, int width)
    {
        await using EngineRuntime engine = NewEngine();
        ExportSettings settings = Settings(new PngOptions(Sixteen, Alpha: true)) with
        {
            Resize = new ResizeOnExport(ResizeAxis.Width, width, filter),
        };

        var (_, file) = await ExportAsync(engine, Png(Picture(transparent: false)), settings);

        using PixelBuffer decoded = Registry.DecodeToBuffer(
            ByteSource.FromMemory(file),
            target: PixelFormat.Bgra16,
            cancellationToken: Ct
        );
        Assert.Equal(width, decoded.Width);
        Assert.True(ExportPixels.IsOpaque(decoded.GetPlane(0).Span, wide: true));
    }
}
