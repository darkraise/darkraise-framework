using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.PngQa;
using PixelBuffer = Darkraise.Imaging.Testing.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// WebPCodec over the conformance/webp and conformance/webp-suite corpora, through the default registry and the engine.
[Trait("Category", "Conformance")]
public sealed class WebPConformanceTests
{
    private const string CorruptFrameCode = "webp.corrupt-frame-data";

    private static readonly WebPCodec Codec = new();

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => ConformanceManifest.Load(Corpus("manifest.json")));

    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static byte[] CorpusFile(string id) => File.ReadAllBytes(Corpus($"cases/{id}.webp"));

    public static IEnumerable<TheoryDataRow<string>> DecodeCases() =>
        Manifest.Value.Cases.Where(c => c.Outcome == "decode").Select(c => new TheoryDataRow<string>(c.Id));

    // A1's manifest clause: Task 16 removed every pending mark, and none may come back (gate 3).
    [Fact]
    public void Manifest_has_no_pending_mark() => Assert.All(Manifest.Value.Cases, c => Assert.Null(c.Pending));

    // A3: Identify describes what both decodes report, and builds no VP8, VP8L or ALPH decoder.
    [Theory]
    [MemberData(nameof(DecodeCases))]
    public void Identify_agrees_with_decode(string id)
    {
        using IByteSource source = ByteSource.FromMemory(CorpusFile(id));
        WebPCodec.BitstreamDecodersCreated = 0;
        ImageInfo identified = Codec.Identify(source, DecodeLimits.Default, Ct);
        Assert.Equal(0, WebPCodec.BitstreamDecodersCreated);

        ImageInfo decoded = Codec.Decode(source, new DecodeRequest(), new NullSink(), Ct);
        Assert.True(WebPCodec.BitstreamDecodersCreated > 0);
        ImageInfo frames = Codec.DecodeFrames(source, new DecodeRequest(), new NullFrames(), Ct);

        AssertSameDescription(identified, decoded);
        AssertSameDescription(identified, frames);
    }

    private static void AssertSameDescription(ImageInfo identified, ImageInfo other)
    {
        Assert.Equal(identified.FrameCount, other.FrameCount);
        Assert.Equal(identified.Animation, other.Animation);
        Assert.Equal(identified.PixelFormat, other.PixelFormat);
        Assert.Equal(identified.IccProfile, other.IccProfile);
        Assert.Equal(identified.Exif, other.Exif);
        Assert.Equal(identified.Xmp, other.Xmp);
        Assert.Equal(identified.Orientation, other.Orientation);
        Assert.Equal(
            identified.Warnings.Select(w => $"{w.Code}: {w.Message}"),
            other.Warnings.Where(w => w.Code != CorruptFrameCode).Select(w => $"{w.Code}: {w.Message}")
        );
    }

    // A8's last clause: an unbounded frame limit (the walker's chunk cap then reaches int.MaxValue) opens every case.
    [Fact]
    public void Unbounded_frame_limit_opens_every_case()
    {
        var limits = new DecodeLimits { MaxFrames = int.MaxValue };
        foreach (ConformanceCase row in Manifest.Value.Cases.Where(c => c.Outcome == "decode"))
        {
            using IByteSource source = ByteSource.FromMemory(CorpusFile(row.Id));
            ImageInfo info = Codec.DecodeFrames(source, new DecodeRequest { Limits = limits }, new NullFrames(), Ct);
            Assert.Equal(row.Frames?.Count ?? 1, info.FrameCount);
        }
    }

    // Three 2x2 VP8L frames on a 2x2 canvas: green, red, blue.
    private static byte[] ThreeFrames() =>
        new WebPStreamBuilder()
            .Vp8X(2, 2, animation: true, alpha: true)
            .Chunk("ANIM", [0, 0, 0, 0, 0, 0])
            .Frame(0, 0, 2, 2, (0, 255, 0, 255))
            .Frame(0, 0, 2, 2, (255, 0, 0, 255))
            .Frame(0, 0, 2, 2, (0, 0, 255, 255))
            .Build();

    public static TheoryData<string, int> PastCount() =>
        new()
        {
            { "Decode", 3 },
            { "Decode", 4 },
            { "DecodeToBuffer", 3 },
            { "DecodeToBuffer", 4 },
            { "DecodeRegion", 3 },
            { "DecodeRegion", 4 },
            { "DecodeFrames", 3 },
            { "DecodeFrames", 4 },
            { "WebPCodec.Decode", 3 },
            { "WebPCodec.Decode", 4 },
        };

    // A12.
    [Theory]
    [MemberData(nameof(PastCount))]
    public void Frame_out_of_range(string call, int frame)
    {
        var registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(ThreeFrames());
        var request = new DecodeRequest { Frame = frame };

        Action decode = call switch
        {
            "Decode" => () => registry.Decode(source, request, new NullSink(), cancellationToken: Ct),
            "DecodeToBuffer" => () => registry.DecodeToBuffer(source, frame, cancellationToken: Ct).Dispose(),
            "DecodeRegion" => () => registry.DecodeRegion(source, frame, new RectI(0, 0, 1, 1), cancellationToken: Ct).Dispose(),
            "DecodeFrames" => () => registry.DecodeFrames(source, request, new NullFrames(), cancellationToken: Ct),
            _ => () => Codec.Decode(source, request, new NullSink(), Ct),
        };

        Assert.Throws<ArgumentOutOfRangeException>(decode);
        Assert.Equal(3, registry.Identify(source, cancellationToken: Ct).FrameCount);
        using var last = registry.DecodeToBuffer(source, frame: 2, cancellationToken: Ct);
        Assert.Equal((2, 2), (last.Width, last.Height));
    }

    private static readonly string[] ParallelIds =
    [
        "lossy-q50-m4",
        "lossy-part4",
        "alpha-c1-fgrad",
        "alpha-levels",
        "lossless-predictor",
        "lossless-pal16",
        "anim-blend1-dispose1",
        "anim-edge-corners",
    ];

    // A23: one codec instance decodes eight files at once, each on its own thread, released together.
    [Fact]
    public void Parallel_equals_serial()
    {
        byte[][] files = [.. ParallelIds.Select(CorpusFile)];
        string[] serial = [.. files.Select(Describe)];
        Assert.Contains(serial, s => s.Contains("frame 2", StringComparison.Ordinal));

        var parallel = new string[files.Length];
        var errors = new Exception?[files.Length];
        using var start = new Barrier(files.Length);
        Thread[] threads =
        [
            .. files.Select(
                (file, i) =>
                    new Thread(() =>
                    {
                        try
                        {
                            start.SignalAndWait(Ct);
                            parallel[i] = Describe(file);
                        }
                        catch (Exception ex)
                        {
                            errors[i] = ex;
                        }
                    })
            ),
        ];
        foreach (Thread thread in threads)
            thread.Start();
        foreach (Thread thread in threads)
            thread.Join();

        Assert.All(errors, Assert.Null);
        Assert.Equal(serial, parallel);
    }

    // Every delivered frame as its index, delay and pixels, with the decode's warnings.
    private static string Describe(byte[] file)
    {
        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);
        return string.Join(
            '\n',
            frames
                .Select(f => $"frame {f.Index} {f.Delay.Ticks} {f.Width}x{f.Height} {Convert.ToHexString(f.Pixels)}")
                .Append(string.Join(';', info.Warnings.Select(w => w.Code)))
        );
    }

    // A29: a core-only engine opens frame 0 of an animation, and a cut lossy still as its decoded rows.
    [Fact]
    public async Task DocumentManager_opens_webp()
    {
        // Frame 0 covers columns 2-3 of the 4x2 canvas, so columns 0-1 stay transparent; frames 1 and 2 cover it all.
        byte[] animation = new WebPStreamBuilder()
            .Vp8X(4, 2, animation: true, alpha: true)
            .Chunk("ANIM", [255, 0, 255, 255, 0, 0])
            .Frame(2, 0, 2, 2, (0, 255, 0, 255))
            .Frame(0, 0, 4, 2, (255, 0, 0, 255))
            .Frame(0, 0, 4, 2, (0, 0, 255, 255))
            .Build();
        (ImportWarning[] warnings, byte[] pixels, SizeI size) = await OpenAsync(animation);
        Assert.Equal(ImportWarningKind.FirstFrameOnly, Assert.Single(warnings).Kind);
        Assert.Equal(new SizeI(4, 2), size);
        byte[] clear = [0, 0, 0, 0];
        byte[] green = [0, 255, 0, 255];
        Assert.Equal([.. clear, .. clear, .. green, .. green, .. clear, .. clear, .. green, .. green], pixels);

        (warnings, pixels, size) = await OpenAsync(CorpusFile("warn-truncated-lossy"));
        // The metadata module's read of the same chunk sequence stops at the truncated chunk too (spec §7).
        Assert.Equal(2, warnings.Length);
        Assert.StartsWith(
            "Container at ",
            Assert.Single(warnings, w => w.Kind == ImportWarningKind.MetadataUnreadable).Message,
            StringComparison.Ordinal
        );
        ImportWarning warning = Assert.Single(warnings, w => w.Kind == ImportWarningKind.RecoveredCorruptData);
        Assert.Contains(WebPChunkWalker.TruncatedCode, warning.Message, StringComparison.Ordinal);
        Assert.Equal(ReferenceBgra("warn-truncated-lossy", size), pixels);
        Assert.Contains(pixels, b => b != 0);
        Assert.Equal(0, pixels[^1]);
    }

    // libwebp's frame 0 of a corpus case as 8-bit BGRA, the document's raster format.
    private static byte[] ReferenceBgra(string id, SizeI size)
    {
        PixelBuffer reference = PamFile.Read(Corpus($"references/{id}-0.pam"));
        Assert.Equal(size, new SizeI(reference.Width, reference.Height));
        byte[] bgra = new byte[4 * reference.Width * reference.Height];
        for (int y = 0; y < reference.Height; y++)
        for (int x = 0; x < reference.Width; x++)
        for (int c = 0; c < 4; c++)
        {
            int channel = c == 3 ? 3 : 2 - c;
            bgra[4 * (y * reference.Width + x) + c] = (byte)(reference.SampleAt(x, y, channel) >> 8);
        }
        return bgra;
    }

    private static async Task<(ImportWarning[] Warnings, byte[] Pixels, SizeI Size)> OpenAsync(byte[] file)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-webp-open-{Guid.NewGuid():N}.webp");
        await File.WriteAllBytesAsync(path, file, Ct);
        try
        {
            await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            DocumentRevision revision = result.Document.CurrentRevision;
            return ([.. result.Warnings], ReadPixels(revision), revision.CanvasSize);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The single background raster, packed row by row out of its tiles (BGRA).
    private static byte[] ReadPixels(DocumentRevision revision)
    {
        var surface = Assert.IsType<RasterLayer>(Assert.Single(revision.Root.Children)).Surface;
        const int tile = TileFormat.TileSize;
        int bpp = surface.Format.BytesPerPixel;
        int width = surface.Size.Width;
        int height = surface.Size.Height;
        var pixels = new byte[width * height * bpp];
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            int rows = Math.Min(tile, height - (ty * tile));
            int columns = Math.Min(tile, width - (tx * tile));
            for (int y = 0; y < rows; y++)
            {
                lease
                    .Pixels.Slice(y * tile * bpp, columns * bpp)
                    .CopyTo(pixels.AsSpan(((((ty * tile) + y) * width) + (tx * tile)) * bpp));
            }
        }
        return pixels;
    }

    // A2's local half: every conformance/webp-suite case (the excluded file is not in its manifest) against its
    // references at zero tolerance, once `generate.py webp-suite --materialize` has generated the corpus.
    [Trait("Category", "Corpus")]
    [Fact]
    public void Suite_local_half()
    {
        string directory = VerificationAssets.Path(Path.Combine("conformance", "webp-suite"));
        var manifest = ConformanceManifest.Load(Path.Combine(directory, "manifest.json"));
        if (!manifest.Cases.All(c => File.Exists(Path.Combine(directory, c.Input))))
            Assert.Skip("conformance/webp-suite is not materialized (generate.py webp-suite --materialize)");

        var assets = VerificationAssets.Locate();
        var registry = CodecRegistry.CreateDefault();
        var failures = new List<string>();
        foreach (ConformanceCase row in manifest.Cases)
        {
            ConformanceVerdict verdict = ConformanceRunner.Evaluate(
                registry,
                row,
                directory,
                assets.Tolerances,
                assets.Register.ById("conformance.webp-suite").Gate,
                ConformanceGates.Parse(null)
            );
            if (verdict is not ConformanceVerdict.Pass)
                failures.Add($"{row.Id}: {verdict}");
        }
        Assert.Equal(130, manifest.Cases.Count);
        Assert.Empty(failures);
    }
}
