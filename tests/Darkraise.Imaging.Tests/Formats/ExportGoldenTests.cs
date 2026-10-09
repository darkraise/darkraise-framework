using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Pins the bytes every export format writes for three fixed documents, so a change meant to leave Encode
// alone (modder-adoption spec §3.2) is caught by a hash rather than by eye. WIC's encoders ship with
// Windows, so the hashes are recorded per Windows build: on another build the fact skips rather than
// fails, and DARKRAISE_IMAGING_EXPORT_GOLDENS=record rewrites Formats/ExportGoldens.json in the source tree.
public sealed class ExportGoldenTests
{
    private const string RecordVariable = "DARKRAISE_IMAGING_EXPORT_GOLDENS";
    private const string FileName = "ExportGoldens.json";

    private enum GoldenDoc
    {
        Rgb8,
        Rgb16,
        AdobeRgb8,
    }

    private static readonly PngOptions Png8Alpha = new(PixelDepthOption.Bpc8, Alpha: true);

    private static ExportSettings Settings(
        FileFormat format,
        FormatOptions options,
        ResizeOnExport? resize = null,
        MetadataPolicy metadata = MetadataPolicy.StripAll,
        ExportColorMode color = ExportColorMode.KeepWorkingProfile
    ) => new(format, options, resize, metadata, color);

    private static readonly (string Name, GoldenDoc Doc, ExportSettings Settings)[] Cases =
    [
        ("png8-alpha", GoldenDoc.Rgb8, Settings(FileFormat.Png, Png8Alpha)),
        ("png8-opaque", GoldenDoc.Rgb8, Settings(FileFormat.Png, new PngOptions(PixelDepthOption.Bpc8, Alpha: false))),
        ("png16-from8", GoldenDoc.Rgb8, Settings(FileFormat.Png, new PngOptions(PixelDepthOption.Bpc16, Alpha: true))),
        ("png8-from16", GoldenDoc.Rgb16, Settings(FileFormat.Png, Png8Alpha)),
        ("png16-from16", GoldenDoc.Rgb16, Settings(FileFormat.Png, new PngOptions(PixelDepthOption.Bpc16, Alpha: true))),
        ("jpeg-444", GoldenDoc.Rgb8, Settings(FileFormat.Jpeg, new JpegOptions(90, ChromaSubsampling.Y444))),
        ("jpeg-420-from16", GoldenDoc.Rgb16, Settings(FileFormat.Jpeg, new JpegOptions(75, ChromaSubsampling.Y420))),
        ("tiff8-lzw", GoldenDoc.Rgb8, Settings(FileFormat.Tiff, new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8))),
        (
            "tiff16-none-from16",
            GoldenDoc.Rgb16,
            Settings(FileFormat.Tiff, new TiffOptions(TiffCompression.None, PixelDepthOption.Bpc16))
        ),
        (
            "tiff8-zip-from16",
            GoldenDoc.Rgb16,
            Settings(FileFormat.Tiff, new TiffOptions(TiffCompression.Zip, PixelDepthOption.Bpc8))
        ),
        (
            "png8-lanczos-long-edge-100",
            GoldenDoc.Rgb8,
            Settings(FileFormat.Png, Png8Alpha, new ResizeOnExport(ResizeAxis.LongEdge, 100, ResampleFilter.Lanczos3))
        ),
        (
            "png8-nearest-percent-50",
            GoldenDoc.Rgb8,
            Settings(FileFormat.Png, Png8Alpha, new ResizeOnExport(ResizeAxis.Percent, 50, ResampleFilter.Nearest))
        ),
        (
            "png8-bicubic-width-333-from16",
            GoldenDoc.Rgb16,
            Settings(FileFormat.Png, Png8Alpha, new ResizeOnExport(ResizeAxis.Width, 333, ResampleFilter.Bicubic))
        ),
        ("png8-adobe-converted", GoldenDoc.AdobeRgb8, Settings(FileFormat.Png, Png8Alpha, color: ExportColorMode.ConvertToSRgb)),
        ("png8-adobe-kept", GoldenDoc.AdobeRgb8, Settings(FileFormat.Png, Png8Alpha)),
        (
            "jpeg-adobe-converted-preserve",
            GoldenDoc.AdobeRgb8,
            Settings(
                FileFormat.Jpeg,
                new JpegOptions(85, ChromaSubsampling.Y422),
                metadata: MetadataPolicy.Preserve,
                color: ExportColorMode.ConvertToSRgb
            )
        ),
    ];

    [Fact]
    public async Task EveryExportFormat_WritesTheRecordedBytes()
    {
        var ct = TestContext.Current.CancellationToken;
        var hashes = await HashAllAsync(ct);
        string build = Environment.OSVersion.Version.ToString();

        if (string.Equals(Environment.GetEnvironmentVariable(RecordVariable), "record", StringComparison.OrdinalIgnoreCase))
        {
            string source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Formats", FileName));
            WriteGoldens(source, build, hashes);
            return;
        }

        string recorded = Path.Combine(AppContext.BaseDirectory, "Formats", FileName);
        Assert.True(File.Exists(recorded), $"{FileName} is missing from the test output: run once with {RecordVariable}=record");
        var (recordedBuild, expected) = ReadGoldens(recorded);
        Assert.SkipWhen(
            recordedBuild != build,
            $"the export goldens were recorded on Windows {recordedBuild}; this machine runs {build}"
        );

        var mismatches = new List<string>();
        foreach (var (name, hash) in hashes)
        {
            if (!expected.TryGetValue(name, out var want) || want != hash)
                mismatches.Add($"{name}: recorded {want ?? "nothing"}, got {hash}");
        }
        Assert.Empty(mismatches);
        Assert.Equal(expected.Count, hashes.Count);
    }

    private static async Task<SortedDictionary<string, string>> HashAllAsync(CancellationToken ct)
    {
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var factory = new WicFactory();
        var service = new ExportService(TestEngines.Codecs, new WicEncoder(factory), new ColorEngine(), TestEngines.Text);
        foreach (var (name, doc, settings) in Cases)
        {
            var (_, revision) = Build(doc);
            string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-golden-{Guid.NewGuid():N}.bin");
            try
            {
                await service.ExportAsync(revision, path, settings, null, ct);
                hashes[name] = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path, ct))).ToLowerInvariant();
            }
            finally
            {
                File.Delete(path);
                revision.Release();
            }
        }
        return hashes;
    }

    // A 256x256 gradient raster with a half-opaque Multiply layer over it: one tile, every channel distinct,
    // a real blend, and nothing that depends on a font or a file.
    private static (TileStore Store, DocumentRevision Revision) Build(GoldenDoc kind)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(256, 256);
        bool wide = kind == GoldenDoc.Rgb16;
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        byte[] pixels = wide ? SyntheticImage.Bgra16(256, 256, seed: 7) : SyntheticImage.Gradient(256, 256);

        var baseSurface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        pixels.CopyTo(writer.GetTileSpan(new TileIndex(0, 0)));
        var painted = writer.Complete(out var delta);

        ulong overlayFill = wide ? 0xFFFF_4000_8000_C000ul : 0xFF4080C0ul;
        var overlay = TileSurface.CreateUniform(size, format, overlayFill, store);
        var bottom = new RasterLayer(TestDocs.Common(1, "Picture"), painted, new PointI(0, 0));
        var top = new RasterLayer(TestDocs.Common(2, "Tint", BlendMode.Multiply, opacity: 0.5f), overlay, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(bottom, top));
        var profile = kind == GoldenDoc.AdobeRgb8 ? ColorProfile.AdobeRgbCompatible.Id : ColorProfileId.SRgb;
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72.0,
            wide ? ColorDepth.Bpc16 : ColorDepth.Bpc8,
            profile,
            root
        );
        delta.ReleaseAfters();
        delta.Dispose();
        return (store, revision);
    }

    private static void WriteGoldens(string path, string build, SortedDictionary<string, string> hashes)
    {
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("windowsBuild", build);
        writer.WriteStartObject("hashes");
        foreach (var (name, hash) in hashes)
            writer.WriteString(name, hash);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static (string Build, Dictionary<string, string> Hashes) ReadGoldens(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in root.GetProperty("hashes").EnumerateObject())
            hashes[property.Name] = property.Value.GetString()!;
        return (root.GetProperty("windowsBuild").GetString()!, hashes);
    }
}
