using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using CodecRegistry = Darkraise.Imaging.Codecs.CodecRegistry;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class ExportServiceGifWebPTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ExportSettings Settings(string format, FormatOptions options) =>
        new(format, options, Resize: null, MetadataPolicy.StripAll, ExportColorMode.KeepWorkingProfile);

    private static string TempPath(string extension) =>
        Path.Combine(Path.GetTempPath(), $"darkraise-export-{Guid.NewGuid():N}{extension}");

    private static EngineRuntime Engine(EngineExtras? holder = null) =>
        TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = holder switch
                {
                    { Codec: { } codec } => CodecRegistry
                        .CreateDefault()
                        .ToBuilder()
                        .Add(codec, CodecPriority.Default + 1)
                        .Build(),
                    { WithoutWebP: true } => WithoutWebP().Build(),
                    _ => null,
                },
                WebPUnavailableNote = holder?.Note,
            }
        );

    private sealed record EngineExtras(FixtureWebPCodec? Codec, string? Note, bool WithoutWebP = false);

    // The default registry without its WebP codec: a host with no WebP encoder.
    private static CodecRegistryBuilder WithoutWebP()
    {
        var builder = new CodecRegistryBuilder();
        foreach (IImageCodec codec in CodecRegistry.CreateDefault().Codecs)
        {
            if (codec.Format.Id != "webp")
                builder.Add(codec);
        }
        return builder;
    }

    private static async Task<string> ExportAsync(
        EngineRuntime engine,
        BackgroundFill fill,
        SizeI size,
        ExportSettings settings,
        string extension
    )
    {
        var document = await engine.Documents.CreateAsync(size, 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, fill, Ct);
        using var pin = document.PinForComposite();
        string path = TempPath(extension);
        await engine.Export.ExportAsync(pin.Revision, path, settings, null, Ct);
        return path;
    }

    [Fact]
    public async Task Gif_OfAnOpaqueDocument_IsAOneFrameStillOfTheCanvasSize()
    {
        await using var engine = Engine();
        string path = await ExportAsync(
            engine,
            BackgroundFill.White,
            new SizeI(8, 6),
            Settings("gif", new GifOptions(Dither: false)),
            ".gif"
        );
        try
        {
            var image = GifTestReader.Read(File.ReadAllBytes(path));

            Assert.Equal(new SizeI(8, 6), image.Size);
            Assert.Null(image.LoopCount);
            var frame = Assert.Single(image.Frames);
            Assert.Equal(0, frame.DelayCs);
            Assert.All(frame.BgraStraight.Chunk(4), p => Assert.Equal(new byte[] { 255, 255, 255, 255 }, p));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Gif_OfATransparentDocument_WritesTransparentPixels()
    {
        await using var engine = Engine();
        string path = await ExportAsync(
            engine,
            BackgroundFill.Transparent,
            new SizeI(5, 5),
            Settings("gif", new GifOptions(true)),
            ".gif"
        );
        try
        {
            var frame = Assert.Single(GifTestReader.Read(File.ReadAllBytes(path)).Frames);

            Assert.All(frame.BgraStraight.Chunk(4), p => Assert.Equal(new byte[] { 0, 0, 0, 0 }, p));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Gif_SizeEstimate_EqualsTheFileLength()
    {
        await using var engine = Engine();
        var document = await engine.Documents.CreateAsync(
            new SizeI(16, 16),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var pin = document.PinForComposite();
        var settings = Settings("gif", new GifOptions(false));
        string path = TempPath(".gif");
        try
        {
            long estimate = await engine.Export.EstimateSizeAsync(pin.Revision, settings, Ct);
            await engine.Export.ExportAsync(pin.Revision, path, settings, null, Ct);

            Assert.Equal(new FileInfo(path).Length, estimate);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WebP_HandsStraightBgraAndTheOptionsToTheEncoder_AndWritesItsBytes()
    {
        var codec = new FixtureWebPCodec();
        await using var engine = Engine(new EngineExtras(codec, null));
        string path = await ExportAsync(
            engine,
            BackgroundFill.White,
            new SizeI(8, 6),
            Settings("webp", new WebPOptions(Lossless: false, Quality: 73)),
            ".webp"
        );
        try
        {
            Assert.Equal([(false, 73)], codec.Calls.ToArray());
            using var source = ByteSource.FromMemory(File.ReadAllBytes(path));
            using var decoded = engine.Codecs.DecodeToBuffer(source, cancellationToken: Ct);
            Assert.Equal(new SizeI(8, 6), new SizeI(decoded.Width, decoded.Height));
            Assert.Equal(Enumerable.Repeat((byte)255, 8 * 6 * 4).ToArray(), decoded.GetPlane(0).ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WebP_WithoutAnEncoder_IsRefusedWithTheDefaultNote()
    {
        await using var engine = Engine(new EngineExtras(null, null, WithoutWebP: true));
        var document = await engine.Documents.CreateAsync(
            new SizeI(4, 4),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var pin = document.PinForComposite();
        string path = TempPath(".webp");

        var ex = await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            engine.Export.ExportAsync(pin.Revision, path, Settings("webp", new WebPOptions(true, 90)), null, Ct)
        );

        Assert.Equal("WebP export needs a codec that encodes webp (EngineOptions.Codecs).", ex.Message);
        Assert.Equal(ExportService.NoWebPEncoderNote, ex.Message);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task WebP_WithoutAnEncoder_IsRefusedWithTheHostsNoteWhenItGaveOne()
    {
        await using var engine = Engine(
            new EngineExtras(null, "WebP needs libwebp.dll, which did not load: gone.", WithoutWebP: true)
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(4, 4),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var pin = document.PinForComposite();

        var ex = await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            engine.Export.ExportAsync(pin.Revision, TempPath(".webp"), Settings("webp", new WebPOptions(true, 90)), null, Ct)
        );

        Assert.Equal("WebP needs libwebp.dll, which did not load: gone.", ex.Message);
    }

    [Fact]
    public async Task TheRegistrysWebPRow_EncodesOnlyWhenTheEngineHasAnEncoder_WhateverThePluginAdvertises()
    {
        await using var with = TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = WithoutWebP().Add(new FixtureWebPCodec()).Build(),
            }
        );
        await using var without = TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = WithoutWebP().Add(new FixtureWebPCodec { EncodeEnabled = false }).Build(),
            }
        );

        Assert.NotNull(
            with.Documents.Codecs.Find(
                "webp",
                global::Darkraise.Imaging.Codecs.CodecCapabilities.Decode
                    | global::Darkraise.Imaging.Codecs.CodecCapabilities.Encode
            )
        );
        Assert.NotNull(without.Documents.Codecs.Find("webp", global::Darkraise.Imaging.Codecs.CodecCapabilities.Decode));
        Assert.Null(without.Documents.Codecs.Find("webp", global::Darkraise.Imaging.Codecs.CodecCapabilities.Encode)); // export follows the codec's Encode capability
    }

    // A31: the editor's GIF export of a 64x48 still of 200 colours, from a document with no XMP, keeps the bytes it wrote
    // before the GIF codec epic changed the encoder (the hash was recorded against that tree).
    [Fact]
    public async Task Gif_single_frame_export_writes_todays_bytes()
    {
        byte[] png = PngQa.Still(
            64,
            48,
            8,
            6,
            PngQa.Raw(
                64,
                48,
                4,
                (x, y) =>
                {
                    int i = ((y * 64) + x) % 200;
                    return [(byte)i, (byte)(i * 7), (byte)(255 - i), 255];
                }
            )
        );
        string source = TempPath(".png");
        await File.WriteAllBytesAsync(source, png, Ct);
        string? path = null;
        try
        {
            await using var engine = Engine();
            var opened = await engine.Documents.OpenAsync(source, ct: Ct);
            Assert.True(opened.Document.CurrentRevision.Metadata.XmpBlock.IsEmpty);
            using var pin = opened.Document.PinForComposite();
            path = TempPath(".gif");
            await engine.Export.ExportAsync(pin.Revision, path, Settings("gif", new GifOptions(Dither: false)), null, Ct);

            Assert.Equal(
                "9FCCDF5BECF0465AA5ED6FFF3D9CF2A79CF97C297D573DF1244141F1BAEB73CA",
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(path, Ct)))
            );
        }
        finally
        {
            File.Delete(source);
            if (path is not null)
                File.Delete(path);
        }
    }

    private static async Task<(ExportResult Result, ImageInfo Info)> ExportPreservedAsync(byte[] exif, byte[] xmp)
    {
        var size = new SizeI(8, 8);
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size),
            new DocumentMetadata { ExifBlock = exif, XmpBlock = xmp }
        );
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), TestEngines.Text);
        string path = TempPath(".gif");
        try
        {
            var settings = new ExportSettings(
                "gif",
                new GifOptions(Dither: false),
                Resize: null,
                MetadataPolicy.Preserve,
                ExportColorMode.KeepWorkingProfile
            );
            ExportResult result = await service.ExportAsync(revision, path, settings, null, Ct);
            byte[] file = await File.ReadAllBytesAsync(path, Ct);
            return (result, new GifCodec().Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static readonly byte[] SomeExif = [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 0];

    [Fact]
    public async Task Gif_preserve_writes_xmp_and_warns_for_exif()
    {
        byte[] xmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF/></x:xmpmeta>"u8.ToArray();

        var (result, info) = await ExportPreservedAsync(SomeExif, xmp);

        Assert.Equal(xmp, info.Xmp);
        var warning = Assert.Single(result.Warnings, w => w.Code != "export.metadata-unreadable");
        Assert.Contains(
            "Xmp",
            Assert.Single(result.Warnings, w => w.Code == "export.metadata-unreadable").Message,
            StringComparison.Ordinal
        );
        Assert.Equal("export.metadata-not-carried", warning.Code);
        Assert.Contains("EXIF", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("XMP", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gif_preserve_drops_xmp_with_a_zero_byte()
    {
        byte[] xmp = "<x:xmpmeta>\0</x:xmpmeta>"u8.ToArray();

        var (result, info) = await ExportPreservedAsync([], xmp);

        Assert.Null(info.Xmp);
        var warning = Assert.Single(result.Warnings, w => w.Code != "export.metadata-unreadable");
        Assert.Contains(
            "Xmp",
            Assert.Single(result.Warnings, w => w.Code == "export.metadata-unreadable").Message,
            StringComparison.Ordinal
        );
        Assert.Equal("export.metadata-not-carried", warning.Code);
        Assert.Contains("XMP", warning.Message, StringComparison.Ordinal);
    }

    // Contracts: GifOptions reaches the encoder as GifEncoderOptions { Dither = FloydSteinberg or None, LoopCount = 1 }.
    [Theory]
    [InlineData(true, PaletteDither.FloydSteinberg)]
    [InlineData(false, PaletteDither.None)]
    public async Task Gif_options_map_to_the_encoder(bool dither, PaletteDither expected)
    {
        var codec = new CapturingGifCodec();
        await using var engine = TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = CodecRegistry.CreateDefault().ToBuilder().Add(codec, CodecPriority.Default + 1).Build(),
            }
        );
        string path = await ExportAsync(
            engine,
            BackgroundFill.White,
            new SizeI(4, 3),
            Settings("gif", new GifOptions(Dither: dither)),
            ".gif"
        );
        try
        {
            GifEncoderOptions options = Assert.IsType<GifEncoderOptions>(Assert.Single(codec.Options));
            Assert.Equal(expected, options.Dither);
            Assert.Equal(1, options.LoopCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The portable GIF codec, recording the options of every encode.
    private sealed class CapturingGifCodec : IImageCodec
    {
        private readonly GifCodec _inner = new();

        public List<EncoderOptions> Options { get; } = [];

        public ImageFormatInfo Format => _inner.Format;

        public CodecCapabilities Capabilities => _inner.Capabilities;

        public IReadOnlyList<PixelFormat> EncodeFormats => _inner.EncodeFormats;

        public MetadataSupport MetadataSupport => _inner.MetadataSupport;

        public int SniffLength => _inner.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _inner.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => _inner.Decode(source, request, sink, cancellationToken);

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        ) => _inner.DecodeFrames(source, request, sink, cancellationToken);

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            Options.Add(options);
            _inner.Encode(frames, output, options, cancellationToken);
        }
    }
}
