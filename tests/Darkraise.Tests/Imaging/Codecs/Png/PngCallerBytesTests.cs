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
using Darkraise.IO;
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
            { "ExportService opaque", "53027af30e5b0a7d45774a8198bab06b3a60df9558693c8f2310bbe453ab8a40" },
            { "TestPng", "72788edf6e2a41cd3d63516e0d78d452728625cb8b63177334aca79d889a246b" },
            { "Bgra8", "72788edf6e2a41cd3d63516e0d78d452728625cb8b63177334aca79d889a246b" },
            { "Bgra16", "b8cd24b786f7724ec9e14d14f08fbfc95c0f0c4f570c1d5eb6b475f1327390ed" },
            { "Registry", "72788edf6e2a41cd3d63516e0d78d452728625cb8b63177334aca79d889a246b" },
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
            "Registry" => EncodeRegistry(StraightBgra8()),
            _ => throw new ArgumentOutOfRangeException(nameof(caller)),
        };

        string actual = Convert.ToHexStringLower(SHA256.HashData(png));
        Assert.True(sha256 == actual, $"{caller}: {actual}");
    }

    // A31 no-copy: no caller's encode asks for a buffer as large as the frame. ExportService encodes on a pool thread,
    // so its hook is installed inside the encode of a registry codec that wraps PngCodec. The encoder's fixed IDAT
    // gather buffer (spec §5, 1 MiB) is the one request excluded; the frame is smaller, so a copy cannot hide in it.
    [Theory]
    [MemberData(nameof(Callers))]
    public async Task Callers_CopyNoFrame(string caller, string sha256)
    {
        _ = sha256;
        long frameBytes = (long)Size.Width * Size.Height * (caller == "Bgra16" ? 8 : 4);
        Assert.True(frameBytes < IdatGatherBytes, $"the {caller} frame must be smaller than the IDAT gather buffer");
        var requests = new Requests();
        if (caller.StartsWith("ExportService", StringComparison.Ordinal))
        {
            var wrapper = new HookedPngCodec(requests);
            await ExportBytesAsync(caller.EndsWith("alpha", StringComparison.Ordinal), wrapper);
            Assert.Equal(1, wrapper.Count);
        }
        else
        {
            AllocationHook.Requested = requests.Add;
            try
            {
                await Callers_WriteMastersBytes(caller, sha256);
            }
            catch (Xunit.Sdk.XunitException) { }
            finally
            {
                AllocationHook.Requested = null;
            }
        }

        Assert.True(requests.SawGather, $"{caller}: the hook saw no IDAT gather request, so it was not on the encoding thread");
        Assert.True(requests.Largest < frameBytes, $"{caller} asked for {requests.Largest} bytes; the frame is {frameBytes}");
    }

    private const long IdatGatherBytes = 1024 * 1024;

    // A22 Linux half: no alpha writes an RGB file with no tRNS, whose pixels are opaque.
    [Fact]
    public async Task Export_AlphaFalse_WritesRgb()
    {
        byte[] png = await ExportBytesAsync(alpha: false);

        Assert.Equal((byte)PngColorType.Rgb, png[25]);
        Assert.True(png.AsSpan().IndexOf("tRNS"u8) < 0, "a tRNS chunk was written");
        var sink = new MemoryPixelSink();
        new PngCodec().Decode(ByteSource.FromMemory(png), new DecodeRequest(), TestPng.ToBgra(sink), Ct);
        for (int i = 3; i < sink.Pixels.Length; i += 4)
            Assert.Equal(255, sink.Pixels[i]);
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

    private static byte[] EncodeRegistry(byte[] pixels)
    {
        using var buffer = PixelBuffer.Wrap(pixels, Size.Width, Size.Height, PixelFormat.Bgra8, Size.Width * 4);
        using var output = new MemoryStream();
        var options = new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = 8 };
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], output, options, Ct);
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

    private static async Task<byte[]> ExportBytesAsync(bool alpha, IImageCodec? png = null)
    {
        var (_, revision) = Document();
        CodecRegistry registry = png is null ? CodecRegistry.CreateDefault() : new CodecRegistryBuilder().Add(png).Build();
        var service = new ExportService(registry, new ColorEngine(), TestEngines.Text);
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

    // The encoder's buffer requests: the largest apart from the IDAT gather buffer, and whether that one was seen.
    private sealed class Requests
    {
        public long Largest { get; private set; }

        public bool SawGather { get; private set; }

        public void Add(long bytes)
        {
            if (bytes == IdatGatherBytes)
                SawGather = true;
            else
                Largest = Math.Max(Largest, bytes);
        }
    }

    private sealed class HookedPngCodec(Requests requests) : IImageCodec
    {
        private readonly PngCodec _png = new();

        public int? Count { get; private set; }

        public ImageFormatInfo Format => _png.Format;

        public CodecCapabilities Capabilities => _png.Capabilities;

        public IReadOnlyList<Darkraise.Imaging.Pixels.PixelFormat> EncodeFormats => _png.EncodeFormats;

        public MetadataSupport MetadataSupport => _png.MetadataSupport;

        public int SniffLength => _png.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _png.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _png.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => _png.Decode(source, request, sink, cancellationToken);

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            Count = (frames as IReadOnlyCollection<EncodeFrame>)?.Count;
            AllocationHook.Requested = requests.Add;
            try
            {
                _png.Encode(frames, output, options, cancellationToken);
            }
            finally
            {
                AllocationHook.Requested = null;
            }
        }
    }
}
