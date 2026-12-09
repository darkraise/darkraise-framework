using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Formats;

// A document's working profile is a matrix RGB profile, so a file whose profile is anything else is converted
// through that profile into sRGB while it is decoded, by Open and by Place alike.
public sealed class OpenColourConversionTests
{
    private const string CmykJpeg = "cmyk-jpeg";
    private const string GrayPng = "gray-png";
    private const string Gray16Png = "gray16-png";
    private const string TableRgbPng = "table-rgb-png";
    private const string TableRgbJpeg = "table-rgb-jpeg";

    private static readonly SizeI Size = new(40, 300);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> NonMatrixFiles => [GrayPng, Gray16Png, TableRgbPng, TableRgbJpeg, CmykJpeg];

    private static EngineRuntime NewEngine() => TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    [Theory]
    [MemberData(nameof(NonMatrixFiles))]
    public async Task A_non_matrix_profile_is_converted_on_open(string kind)
    {
        var (file, extension, icc) = FileOf(kind);
        byte[] expected = ConvertedBySink(file, out PixelFormat format);
        Assert.Equal(kind == Gray16Png ? PixelFormat.Bgra16 : PixelFormat.Bgra8, format);
        // The hand-built table profile samples sRGB itself, so converting through it may leave every pixel as stored.
        if (kind is not (TableRgbPng or TableRgbJpeg))
            Assert.NotEqual(PlainDecode(file, format), expected);
        await using var engine = NewEngine();
        string path = await WriteTempAsync(extension, file);
        try
        {
            var opened = await engine.Documents.OpenAsync(path, ct: Ct);

            var revision = opened.Document.CurrentRevision;
            Assert.Equal(ColorProfileId.SRgb, revision.Profile);
            var layer = Assert.IsType<RasterLayer>(Assert.Single(revision.Root.Children));
            Assert.Equal(format == PixelFormat.Bgra16 ? TileFormat.Bgra16 : TileFormat.Bgra8, layer.Surface.Format);
            Assert.Equal(expected, Read(layer.Surface));
            AssertOneConversionWarning(opened.Warnings, path, icc);
            Assert.False(engine.Color.TryGetProfile(ColorProfile.Parse(icc).Id, out _));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [MemberData(nameof(NonMatrixFiles))]
    public async Task Place_converts_the_same_way(string kind)
    {
        var (file, extension, icc) = FileOf(kind);
        byte[] expected = ConvertedBySink(file, out _);
        await using var engine = NewEngine();
        string path = await WriteTempAsync(extension, file);
        try
        {
            using var placed = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);

            Assert.Equal(expected, Read(placed.Surface));
            AssertOneConversionWarning(placed.Warnings, path, icc);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_matrix_profile_is_kept()
    {
        using PixelBuffer pixels = Rgb(PixelFormat.Rgb8);
        byte[] file = PngIccFixture.WithProfile(pixels, ColorProfile.DisplayP3.ToIcc().Span);
        byte[] stored = PlainDecode(file);
        await using var engine = NewEngine();
        string path = await WriteTempAsync(".png", file);
        try
        {
            var opened = await engine.Documents.OpenAsync(path, ct: Ct);

            var revision = opened.Document.CurrentRevision;
            Assert.Equal(ColorProfile.DisplayP3.Id, revision.Profile);
            var layer = Assert.IsType<RasterLayer>(Assert.Single(revision.Root.Children));
            Assert.Equal(stored, Read(layer.Surface));
            Assert.Empty(opened.Warnings);

            using var placed = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
            Assert.Equal(stored, Read(placed.Surface));
            Assert.Empty(placed.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // A profile that does not parse, one for another colour model than the pixels' and one that cannot be a source
    // are set aside as before this conversion existed: the stored pixels through PixelConverter, tagged sRGB.
    [Fact]
    public async Task Ignored_profiles_keep_todays_result()
    {
        byte[] srgb = ColorProfile.SRgb.ToIcc().ToArray();
        byte[][] profiles =
        [
            srgb[..(srgb.Length / 2)],
            IccProfileBuilder.CmykTable(withB2A: true).Build(),
            IccProfileBuilder.Gray(2.2).Build(),
            IccProfileBuilder.RgbTable(4).WithoutTag("A2B0").Build(),
        ];
        await using var engine = NewEngine();
        using PixelBuffer pixels = Rgb(PixelFormat.Rgb8);
        foreach (byte[] icc in profiles)
        {
            byte[] file = PngIccFixture.WithProfile(pixels, icc);
            byte[] stored = PlainDecode(file);
            string path = await WriteTempAsync(".png", file);
            try
            {
                var opened = await engine.Documents.OpenAsync(path, ct: Ct);

                var revision = opened.Document.CurrentRevision;
                Assert.Equal(ColorProfileId.SRgb, revision.Profile);
                var layer = Assert.IsType<RasterLayer>(Assert.Single(revision.Root.Children));
                Assert.Equal(stored, Read(layer.Surface));
                Assert.Empty(opened.Warnings);

                using var placed = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
                Assert.Equal(stored, Read(placed.Surface));
                Assert.Empty(placed.Warnings);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    private static void AssertOneConversionWarning(IEnumerable<ImportWarning> warnings, string path, byte[] icc)
    {
        ImportWarning warning = Assert.Single(warnings);
        Assert.Equal(ImportWarningKind.ProfileConverted, warning.Kind);
        string description = ColorProfile.Parse(icc).Description;
        Assert.NotEqual("", description);
        Assert.Contains(description, warning.Message, StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(path), warning.Message, StringComparison.Ordinal);
        Assert.Contains("sRGB", warning.Message, StringComparison.Ordinal);
    }

    private static (byte[] File, string Extension, byte[] Icc) FileOf(string kind)
    {
        switch (kind)
        {
            case CmykJpeg:
            {
                ConformanceCase cmyk = ConformanceManifest
                    .Load(VerificationAssets.Path("conformance/jpeg/manifest.json"))
                    .Cases.First(c => c.Id.Contains("cmyk", StringComparison.Ordinal));
                byte[] jpeg = File.ReadAllBytes(VerificationAssets.Path("conformance/jpeg/" + cmyk.Input));
                byte[] table = IccCorpus.ReadFile("cases/profiles/cmyk-lut16.icc");
                Assert.SkipWhen(IsLfsPointer(jpeg) || IsLfsPointer(table), "the conformance LFS objects are not fetched");
                return (JpegIccFixture.WithProfile(jpeg, table), ".jpg", table);
            }
            case GrayPng:
            case Gray16Png:
            {
                byte[] gamma = IccProfileBuilder.Gray(2.2).Build();
                using PixelBuffer gray = Gray(kind == Gray16Png ? PixelFormat.Gray16 : PixelFormat.Gray8);
                return (PngIccFixture.WithProfile(gray, gamma), ".png", gamma);
            }
            case TableRgbJpeg:
            {
                byte[] table = IccProfileBuilder.RgbTable(4).Build();
                using PixelBuffer rgb = Rgb(PixelFormat.Rgb8);
                using var output = new MemoryStream();
                CodecRegistry.CreateDefault().Encode("jpeg", [new EncodeFrame(rgb)], output, new JpegEncoderOptions(), Ct);
                return (JpegIccFixture.WithProfile(output.ToArray(), table), ".jpg", table);
            }
            default:
            {
                byte[] table = IccProfileBuilder.RgbTable(2).Build();
                using PixelBuffer rgb = Rgb(PixelFormat.Rgb8);
                return (PngIccFixture.WithProfile(rgb, table), ".png", table);
            }
        }
    }

    private static PixelBuffer Gray(PixelFormat format)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(Size.Width, Size.Height, format);
        for (int y = 0; y < Size.Height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < Size.Width; x++)
            {
                int value = ((y * 211) + (x * 1543)) % 65536;
                if (format.SampleType == SampleType.UInt16)
                    MemoryMarshal.Cast<byte, ushort>(row)[x] = (ushort)value;
                else
                    row[x] = (byte)(value >> 8);
            }
        }
        return buffer;
    }

    private static PixelBuffer Rgb(PixelFormat format)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(Size.Width, Size.Height, format);
        for (int y = 0; y < Size.Height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < Size.Width; x++)
            {
                row[x * 3] = (byte)((x * 255) / (Size.Width - 1));
                row[(x * 3) + 1] = (byte)((y * 255) / (Size.Height - 1));
                row[(x * 3) + 2] = (byte)((x * 7) + (y * 3));
            }
        }
        return buffer;
    }

    // What the colour-converting sink delivers for the file: the reference the engine's own decode must equal.
    private static byte[] ConvertedBySink(byte[] file, out PixelFormat format)
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        var info = registry.Identify(ByteSource.FromMemory(file), cancellationToken: Ct);
        format = info.PixelFormat.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        using PixelBuffer converted = registry.DecodeToProfile(
            ByteSource.FromMemory(file),
            ColorProfile.SRgb,
            out ColorConversionOutcome outcome,
            options: new ColorConversionOptions { TargetFormat = format },
            cancellationToken: Ct
        );
        Assert.Equal(ColorConversionOutcome.Converted, outcome);
        return Rows(converted);
    }

    // The stored pixels as the engine has always taken them: through PixelConverter, with no profile applied.
    private static byte[] PlainDecode(byte[] file, PixelFormat? format = null)
    {
        using PixelBuffer plain = CodecRegistry
            .CreateDefault()
            .DecodeToBuffer(ByteSource.FromMemory(file), target: format ?? PixelFormat.Bgra8, cancellationToken: Ct);
        return Rows(plain);
    }

    private static byte[] Rows(PixelBuffer buffer)
    {
        int row = buffer.Format.MinStride(0, buffer.Width);
        var bytes = new byte[row * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..row].CopyTo(bytes.AsSpan(y * row));
        return bytes;
    }

    private static byte[] Read(TileSurface surface)
    {
        const int T = TileFormat.TileSize;
        int bpp = surface.Format.BytesPerPixel;
        var size = surface.Size;
        var data = new byte[size.Width * size.Height * bpp];
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            for (int py = 0; py < T && (ty * T) + py < size.Height; py++)
            {
                int width = Math.Min(T, size.Width - (tx * T));
                lease
                    .Pixels.Slice(py * T * bpp, width * bpp)
                    .CopyTo(data.AsSpan(((((ty * T) + py) * size.Width) + (tx * T)) * bpp));
            }
        }
        return data;
    }

    private static async Task<string> WriteTempAsync(string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    private static bool IsLfsPointer(byte[] file) => file.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8);
}
