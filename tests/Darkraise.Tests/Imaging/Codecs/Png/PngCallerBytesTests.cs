using System.Collections.Immutable;
using System.Security.Cryptography;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.Tests.Games.DontStarve.Anim;
using Darkraise.Tests.Games.DontStarve.Anim.Scml;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Png;

// A31: the PNG bytes every in-repo caller writes, recorded from the code as it stood before the encoder learned any
// form but RGBA, so a change of default never reaches them unnoticed.
public sealed class PngCallerBytesTests
{
    private static readonly SizeI Size = new(16, 9);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Callers =>
        new()
        {
            { "DfpPreview", "2b98d827021b941a8ed803a477872351f92c719e91ebfc509d34111d9c4f70de" },
            { "ClipboardCodec", "2b98d827021b941a8ed803a477872351f92c719e91ebfc509d34111d9c4f70de" },
            { "SpineExport", "26ffc7ff69701189664e1a6c705dec2d32693d14b42d24da6369fb7ca4a7ff0a" },
            { "ScmlExport", "26ffc7ff69701189664e1a6c705dec2d32693d14b42d24da6369fb7ca4a7ff0a" },
            { "ExportService alpha", "2b98d827021b941a8ed803a477872351f92c719e91ebfc509d34111d9c4f70de" },
            { "ExportService opaque", "5420899cd2cef474a767bfb590c87c3cd8163e100eed10672731c23a2e5569c8" },
            { "TestPng", "72788edf6e2a41cd3d63516e0d78d452728625cb8b63177334aca79d889a246b" },
            { "Bgra8", "72788edf6e2a41cd3d63516e0d78d452728625cb8b63177334aca79d889a246b" },
            { "Bgra16", "b8cd24b786f7724ec9e14d14f08fbfc95c0f0c4f570c1d5eb6b475f1327390ed" },
        };

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task Callers_WriteMastersBytes(string caller, string sha256)
    {
        byte[] png = caller switch
        {
            "DfpPreview" => DfpPreviewBytes(),
            "ClipboardCodec" => await ClipboardBytesAsync(),
            "SpineExport" => SpineBytes(),
            "ScmlExport" => ScmlBytes(),
            "ExportService alpha" => await ExportBytesAsync(alpha: true),
            "ExportService opaque" => await ExportBytesAsync(alpha: false),
            "TestPng" => TestPng.Encode(StraightBgra8(), Size, TileFormat.Bgra8),
            "Bgra8" => EncodeBgra(PixelFormat.Bgra8, StraightBgra8()),
            "Bgra16" => EncodeBgra(PixelFormat.Bgra16, Widen(StraightBgra8())),
            _ => throw new ArgumentOutOfRangeException(nameof(caller)),
        };

        string actual = Convert.ToHexStringLower(SHA256.HashData(png));
        Assert.True(sha256 == actual, $"{caller}: {actual}");
    }

    // Straight BGRA: varied opaque colours, and a last row of partial and zero alpha.
    private static byte[] StraightBgra8()
    {
        var px = new byte[Size.Width * Size.Height * 4];
        for (int y = 0; y < Size.Height; y++)
        for (int x = 0; x < Size.Width; x++)
        {
            int i = ((y * Size.Width) + x) * 4;
            px[i] = (byte)((x * 13) + (y * 5));
            px[i + 1] = (byte)((x * 3) + (y * 29));
            px[i + 2] = (byte)((x ^ y) * 17);
            px[i + 3] = y < Size.Height - 1 ? (byte)255 : (byte)(x * 16);
        }
        return px;
    }

    private static byte[] PremultipliedBgra8()
    {
        byte[] px = StraightBgra8();
        for (int i = 0; i < px.Length; i += 4)
        {
            for (int c = 0; c < 3; c++)
                px[i + c] = (byte)(((px[i + c] * px[i + 3]) + 127) / 255);
        }
        return px;
    }

    private static byte[] Widen(byte[] eight)
    {
        var wide = new byte[eight.Length * 2];
        for (int i = 0; i < eight.Length; i++)
            BitConverter.TryWriteBytes(wide.AsSpan(i * 2), (ushort)((eight[i] * 257) ^ (i % 7)));
        return wide;
    }

    private static byte[] EncodeBgra(PixelFormat format, byte[] pixels)
    {
        int stride = Size.Width * format.BytesPerPixel(0);
        using var buffer = PixelBuffer.Wrap(pixels, Size.Width, Size.Height, format, stride);
        using var output = new MemoryStream();
        // Forced, so the row keeps today's RGBA bytes once the default form becomes automatic.
        var options = new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = format == PixelFormat.Bgra16 ? 16 : 8 };
        new PngCodec().Encode([new EncodeFrame(buffer)], output, options, Ct);
        return output.ToArray();
    }

    private static (TileStore Store, DocumentRevision Revision) Document()
    {
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var blank = TileSurface.CreateUniform(Size, TileFormat.Bgra8, 0ul, store);
        TileSurface surface;
        TileDeltaSet delta;
        using (var writer = new SurfaceWriter(blank, store))
        {
            Span<byte> tile = writer.GetTileSpan(new TileIndex(0, 0));
            byte[] px = PremultipliedBgra8();
            for (int y = 0; y < Size.Height; y++)
                px.AsSpan(y * Size.Width * 4, Size.Width * 4).CopyTo(tile[(y * TileFormat.TileSize * 4)..]);
            surface = writer.Complete(out delta);
        }
        var layer = new RasterLayer(TestDocs.Common(1, "Layer"), surface, new PointI(0, 0));
        var root = GroupLayer.NewRoot(Size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), Size, 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, root);
        delta.ReleaseAfters();
        delta.Dispose();
        return (store, revision);
    }

    private static byte[] DfpPreviewBytes()
    {
        var (store, revision) = Document();
        using var compositor = new Compositor(new LayerTreeCompositeProvider(TestEngines.Text), store);
        var sampler = new CompositeSampler(compositor, TestEngines.Text);
        return DfpPreview.RenderPng(revision, 256, sampler, Ct);
    }

    private static async Task<byte[]> ClipboardBytesAsync()
    {
        var (store, revision) = Document();
        var payload = await new ClipboardCodec(store, TestEngines.Text).EncodeAsync(
            revision,
            ClipboardScope.MergedInSelection,
            null,
            Ct
        );
        return payload.Png.ToArray();
    }

    private static async Task<byte[]> ExportBytesAsync(bool alpha)
    {
        var (_, revision) = Document();
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), TestEngines.Text);
        var settings = new ExportSettings(
            "png",
            new PngOptions(PixelDepthOption.Bpc8, alpha),
            Resize: null,
            MetadataPolicy.StripAll,
            ExportColorMode.KeepWorkingProfile
        );
        string path = Path.Combine(Path.GetTempPath(), $"png-caller-{Guid.NewGuid():N}.png");
        try
        {
            await service.ExportAsync(revision, path, settings, null, Ct);
            return await File.ReadAllBytesAsync(path, Ct);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // One 16 x 9 symbol frame of opaque pattern pixels, shown by one element of a one-frame animation.
    private static (BuildFile Build, AnimExportScene Scene, Animation Variant) Sprite()
    {
        var build = new BuildFile { Name = "fx" };
        List<BuildPagePixels> pages = [BuildEditKit.BlankPage(32, 16)];
        BuildEditKit.PutFrame(build, pages, BuildEditKit.NewSymbol(build, "pic"), 0, 0, 0, 0, Size.Width, Size.Height, 7);
        uint pic = KleiHash.Of("pic");
        var scene = new AnimExportScene(
            MapSource.Of(build, new PageSet(pages), "fx"),
            new HashSet<uint>(),
            new HashSet<uint>(),
            null,
            h => h == pic ? "pic" : null
        );
        var variant = ScmlExportKit.Variant("idle", AnimFacing.Down, 30, ScmlExportKit.Frame(ScmlExportKit.El("pic", "pic", 0)));
        return (build, scene, variant);
    }

    private static byte[] SpineBytes()
    {
        var (_, scene, variant) = Sprite();
        var sink = new MemoryExportSink();
        SpineExport.Write(scene, [variant], "out.json", sink, Ct);
        return Assert.Single(sink.Files, f => f.Key.EndsWith(".png", StringComparison.Ordinal)).Value;
    }

    private static byte[] ScmlBytes()
    {
        var (build, scene, variant) = Sprite();
        var source = new AnimFile();
        source.Names.Add("ent");
        source.Animations.Add(variant);
        var plan = ScmlExport.Plan(scene, build, [variant], source, "sprite");
        var sink = new MemoryExportSink();
        ScmlExport.Write(plan, sink, Ct);
        return Assert.Single(sink.Files, f => f.Key.EndsWith(".png", StringComparison.Ordinal)).Value;
    }
}
