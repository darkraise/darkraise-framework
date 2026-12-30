using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Imaging.Codecs;
using Xunit;
using ChromaSubsampling = Darkraise.Imaging.Pixels.ChromaSubsampling;
using CodecRegistry = Darkraise.Imaging.Codecs.CodecRegistry;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs;

// The Windows half of the codec-architecture acceptance tests: A1, A4 and A10 (the WIC codecs), A13 (the Windows public
// API), A14 (the editor with the WIC codecs) and A19 (a TIFF renamed .nef opens flat). The portable half is in
// Darkraise.Tests; every test here skips off Windows.
[Collection("VerificationHooks")]
public sealed class CodecArchitectureAcceptanceTests
{
    private const int W = 37;
    private const int H = 29;
    private const string SkipReason = "WIC exists only on Windows";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CodecRegistry WindowsRegistry() => CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs().Build();

    private static PixelBuffer Gradient(int width, int height, PixelFormat format, int orientation = 1, int seed = 3)
    {
        var buffer = PixelBuffer.Allocate(width, height, format);
        var random = new Random(seed);
        int bytesPerPixel = format.BytesPerPixel(0);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < bytesPerPixel; c++)
                    row[(x * bytesPerPixel) + c] = (byte)(((x * 6) + (y * 5) + (c * 40) + random.Next(0, 3)) & 0xFF);
                if (format == PixelFormat.Bgra8)
                    row[(x * 4) + 3] = 255;
            }
        }
        buffer.Orientation = orientation;
        return buffer;
    }

    private static byte[] EncodeWith(
        CodecRegistry registry,
        string formatId,
        PixelFormat format,
        EncoderOptions options,
        int orientation = 1
    )
    {
        using PixelBuffer frame = Gradient(W, H, format, orientation);
        using var output = new MemoryStream();
        registry.Encode(formatId, [new EncodeFrame(frame)], output, options, Ct);
        return output.ToArray();
    }

    private static byte[] Jpeg(int orientation = 1) =>
        EncodeWith(WindowsRegistry(), "jpeg", PixelFormat.Bgra8, new JpegEncoderOptions(), orientation);

    private static byte[] Tiff(bool deep = false) =>
        EncodeWith(WindowsRegistry(), "tiff", deep ? PixelFormat.Bgra16 : PixelFormat.Bgra8, new TiffEncoderOptions());

    private static byte[] Png() => EncodeWith(CodecRegistry.CreateDefault(), "png", PixelFormat.Bgra8, new EncoderOptions());

    private static byte[] Gif()
    {
        using PixelBuffer frame = Gradient(W, H, PixelFormat.Bgra8);
        using var output = new MemoryStream();
        new GifCodec().Encode([new EncodeFrame(frame)], output, new GifEncoderOptions(), Ct);
        return output.ToArray();
    }

    private static byte[] Rows(PixelBuffer buffer)
    {
        int row = buffer.Format.MinStride(0, buffer.Width);
        var all = new byte[row * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..row].CopyTo(all.AsSpan(y * row));
        return all;
    }

    // ---------------------------------------------------------------- A1

    [Fact]
    public void a1_detect_names_jpeg_tiff_and_gif_from_content_alone()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), SkipReason);
        CodecRegistry registry = WindowsRegistry();
        (byte[] File, string Id)[] cases =
        [
            (Jpeg(), "jpeg"),
            (Tiff(), "tiff"),
            (Tiff(deep: true), "tiff"),
            (Gif(), "gif"),
            (Png(), "png"),
        ];
        foreach (var (file, id) in cases)
        {
            using IByteSource source = ByteSource.FromMemory(file);
            Assert.Equal(id, registry.Detect(source)?.Id);
            Assert.Equal(id, registry.Detect(source, ".txt")?.Id);
            Assert.Equal(id, registry.Detect(source, ".png")?.Id);
        }

        // A PNG renamed .jpg is still a PNG.
        Assert.Equal("png", registry.Detect(ByteSource.FromMemory(Png()), ".jpg")?.Id);

        // Bytes nothing claims are null, and decoding them is unsupported rather than unavailable.
        using IByteSource unknown = ByteSource.FromMemory(Encoding.ASCII.GetBytes("not an image, only prose of some length"));
        Assert.Null(registry.Detect(unknown));
        Assert.Throws<UnsupportedFormatException>(() => registry.DecodeToBuffer(unknown));

        // The same JPEG decodes, through the managed codec that outranks WIC's.
        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(Jpeg()), cancellationToken: Ct);
        Assert.Equal(new SizeI(W, H), new SizeI(decoded.Width, decoded.Height));
    }

    // ---------------------------------------------------------------- A4

    private static IEnumerable<RectI> Regions()
    {
        yield return new RectI(0, 0, W, H);
        yield return new RectI(0, 0, 3, 2);
        yield return new RectI(W - 3, 0, 3, 2);
        yield return new RectI(0, H - 2, 3, 2);
        yield return new RectI(W - 3, H - 2, 3, 2);
        yield return new RectI(0, 0, 1, 1);
        yield return new RectI(W - 1, 0, 1, 1);
        yield return new RectI(0, H - 1, 1, 1);
        yield return new RectI(W - 1, H - 1, 1, 1);
        yield return new RectI(W / 2, H / 2, 1, 1);
        yield return new RectI(5, 7, 13, 11);
        yield return new RectI(0, H / 2, W, 1);
        yield return new RectI(W / 2, 0, 1, H);
    }

    public static TheoryData<string> WicImages() => ["jpeg", "tiff8", "tiff16", "gif", "jpeg-orientation6"];

    [Theory]
    [MemberData(nameof(WicImages))]
    public void a4_decode_region_is_the_same_rectangle_of_a_full_decode(string image)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), SkipReason);
        CodecRegistry registry = WindowsRegistry();
        byte[] file = image switch
        {
            "jpeg" => Jpeg(),
            "tiff8" => Tiff(),
            "tiff16" => Tiff(deep: true),
            "gif" => Gif(),
            _ => Jpeg(orientation: 6),
        };
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = registry.Identify(source, cancellationToken: Ct);
        if (image == "jpeg-orientation6")
            Assert.Equal(6, info.Orientation);
        IImageCodec codec = registry.Find(info.FormatId, CodecCapabilities.Decode)!;
        using PixelBuffer full = registry.DecodeToBuffer(source, cancellationToken: Ct);
        Assert.Equal(new SizeI(W, H), new SizeI(full.Width, full.Height));
        int bpp = full.Format.BytesPerPixel(0);

        foreach (RectI region in Regions())
        {
            var expected = new byte[region.Width * region.Height * bpp];
            for (int y = 0; y < region.Height; y++)
                full.GetRow(0, region.Y + y)
                    .Slice(region.X * bpp, region.Width * bpp)
                    .CopyTo(expected.AsSpan(y * region.Width * bpp));

            using PixelBuffer viaCodec = codec.DecodeRegion(source, 0, region, DecodeLimits.Default, Ct);
            using PixelBuffer viaRegistry = registry.DecodeRegion(source, 0, region, cancellationToken: Ct);
            Assert.Equal(new SizeI(region.Width, region.Height), new SizeI(viaCodec.Width, viaCodec.Height));
            Assert.Equal(expected, Rows(viaCodec));
            Assert.Equal(expected, Rows(viaRegistry));
        }
    }

    // ---------------------------------------------------------------- A10

    private sealed class PortableCodec(string id) : IImageCodec
    {
        private static readonly byte[] Magic = [0xFF, 0xD8, 0xFF];

        public ImageFormatInfo Format { get; } = new(id, "PORTABLE", [], [$".{id}"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 3;

        public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith(Magic);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            new()
            {
                FormatId = id,
                Width = 1,
                Height = 1,
                PixelFormat = PixelFormat.Bgra8,
                BitsPerSample = 8,
            };

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            sink.Begin(new ImageHeader(new SizeI(1, 1), PixelFormat.Bgra8, 1, null, new RectI(0, 0, 1, 1)));
            sink.WriteRows(0, 0, 1, [7, 7, 7, 255], 4);
            return Identify(source, request.Limits, cancellationToken);
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            foreach (EncodeFrame frame in frames)
                _ = frame;
            output.WriteByte(0xCC);
        }
    }

    [Fact]
    public void a10_the_windows_codecs_lose_to_a_portable_codec_registered_at_the_default_priority()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), SkipReason);
        byte[] jpeg = Jpeg();
        var portable = new PortableCodec("jpeg");

        // The built-in registry already holds the managed JPEG codec, so the stand-in meets WIC's JPEG codec on a
        // builder without it.
        CodecRegistry windowsOnly = new CodecRegistryBuilder().AddWindowsCodecs().Build();
        Assert.IsType<WicJpegCodec>(windowsOnly.Find("jpeg", CodecCapabilities.Decode));
        Assert.IsType<WicJpegCodec>(windowsOnly.Find("jpeg", CodecCapabilities.Encode));

        foreach (
            CodecRegistry registry in new[]
            {
                new CodecRegistryBuilder().AddWindowsCodecs().Add(portable).Build(),
                new CodecRegistryBuilder().Add(portable).AddWindowsCodecs().Build(),
            }
        )
        {
            Assert.Equal("PORTABLE", registry.Detect(ByteSource.FromMemory(jpeg))?.DisplayName);
            Assert.Same(portable, registry.Find("jpeg", CodecCapabilities.Decode));
            Assert.Same(portable, registry.Find("jpeg", CodecCapabilities.Encode));
            using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(jpeg), cancellationToken: Ct);
            Assert.Equal(new byte[] { 7, 7, 7, 255 }, Rows(decoded));
            using var output = new MemoryStream();
            using PixelBuffer frame = Gradient(4, 4, PixelFormat.Bgra8);
            registry.Encode("jpeg", [new EncodeFrame(frame)], output, new EncoderOptions(), Ct);
            Assert.Equal(new byte[] { 0xCC }, output.ToArray());
        }

        // The portable JPEG, GIF and TIFF codecs decode and encode, so AddWindowsCodecs adds no WIC codec to the built-in
        // registry; one it adds, as WicTiffCodec on a builder without the portable TIFF codec, ranks after the built-in ones.
        CodecRegistry ranked = WindowsRegistry();
        Assert.DoesNotContain(ranked.Codecs, codec => codec is WicCodec);
        bool[] isWindows = [.. TiffWindowsRegistryTests.WithoutPortableTiff().Codecs.Select(codec => codec is WicCodec)];
        Assert.Contains(true, isWindows);
        Assert.Equal(isWindows.Order().ToArray(), isWindows);
        Assert.Same(ranked.Codecs.OfType<PngCodec>().Single().Format, ranked.Detect(ByteSource.FromMemory(Png())));
        byte[] bmp = BmpFixture.Build(40, 1, 1, 24, 0, new byte[4]);
        Assert.Same(ranked.Codecs.OfType<BmpCodec>().Single().Format, ranked.Detect(ByteSource.FromMemory(bmp)));
        Assert.DoesNotContain(ranked.Codecs, codec => codec is WicGifCodec);
        Assert.Same(ranked.Codecs.OfType<GifCodec>().Single().Format, ranked.Detect(ByteSource.FromMemory(Gif())));
        Assert.IsType<GifCodec>(ranked.Find("gif", CodecCapabilities.Decode));
        Assert.IsType<GifCodec>(ranked.Find("gif", CodecCapabilities.Encode));
    }

    // ---------------------------------------------------------------- A13

    [Fact]
    public void a13_the_windows_assembly_exposes_none_of_the_old_seam_and_holds_the_store_status_query()
    {
        Assembly windows = typeof(WindowsCodecStore).Assembly;
        string[] removed =
        [
            "IImageCodecPlugin",
            "IImageCodecBackend",
            "IRasterSink",
            "SystemDecodeResult",
            "MetadataCarry",
            "FileFormat",
            "CodecSource",
            "ProbeResult",
            "CodecDescriptor",
            "StoreCodecStatus",
            "PngImage",
            "Rgba8Image",
            "CodecRegistry",
            "GifAnimationWriter",
            "GifLoop",
            "IWebPEncoder",
        ];
        Assert.DoesNotContain(
            windows.GetExportedTypes(),
            type =>
                removed.Contains(type.Name)
                && type.Namespace?.StartsWith("Darkraise.Imaging.Formats", StringComparison.Ordinal) == true
        );
        Assert.NotNull(typeof(WindowsCodecStore).GetMethod("Query", BindingFlags.Public | BindingFlags.Static));
    }

    // ---------------------------------------------------------------- A14

    private static EngineRuntime WindowsEngine(out FixtureWebPCodec host)
    {
        host = new FixtureWebPCodec();
        return TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = WindowsRegistry().ToBuilder().Add(host, CodecPriority.Default + 1).Build(),
            }
        );
    }

    private static byte[] ReadSurface(DocumentRevision revision)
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
                lease
                    .Pixels.Slice(y * tile * bpp, columns * bpp)
                    .CopyTo(pixels.AsSpan(((((ty * tile) + y) * width) + (tx * tile)) * bpp));
        }
        return pixels;
    }

    private static async Task<(Document Document, string Path)> OpenAsync(EngineRuntime engine, string extension, byte[] file)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-a14w-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, file, Ct);
        try
        {
            return ((await engine.Documents.OpenAsync(path, ct: Ct)).Document, path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task a14_the_editor_opens_every_registry_format()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), SkipReason);
        await using var engine = WindowsEngine(out _);
        byte[] bgra = new byte[W * H * 4];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = (byte)(i / 4 % 251);
            bgra[i + 1] = (byte)(i / 4 % 241);
            bgra[i + 2] = (byte)(i / 4 % 239);
            bgra[i + 3] = 255;
        }
        (string Extension, byte[] File)[] files =
        [
            (".png", Png()),
            (".jpg", Jpeg()),
            (".tif", Tiff()),
            (".tif", Tiff(deep: true)),
            (".gif", Gif()),
            (".jpg", WicDecodeCodecTests.CmykJpeg()),
            (".webp", FixtureWebP.Encode(bgra, new SizeI(W, H))),
        ];
        foreach (var (extension, file) in files)
        {
            var (document, _) = await OpenAsync(engine, extension, file);
            using IByteSource source = ByteSource.FromMemory(file);
            ImageInfo info = engine.Codecs.Identify(source, cancellationToken: Ct);
            Assert.Equal(new SizeI(info.Width, info.Height), document.CurrentRevision.CanvasSize);
            PixelFormat target = document.CurrentRevision.Depth == ColorDepth.Bpc16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
            using PixelBuffer expected = engine.Codecs.DecodeToBuffer(source, target: target, cancellationToken: Ct);
            Assert.Equal(Rows(expected), ReadSurface(document.CurrentRevision));
        }
    }

    private static ExportSettings Settings(string format, FormatOptions options, MetadataPolicy metadata) =>
        new(format, options, Resize: null, metadata, ExportColorMode.KeepWorkingProfile);

    [Fact]
    public async Task a14_the_editor_exports_png_gif_jpeg_tiff_and_a_host_webp_through_the_registry()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), SkipReason);
        await using var engine = WindowsEngine(out FixtureWebPCodec host);
        var (document, _) = await OpenAsync(engine, ".png", Png());
        using var pin = document.PinForComposite();

        (string Id, string Extension, FormatOptions Options)[] targets =
        [
            ("png", ".png", new PngOptions(PixelDepthOption.Bpc8, Alpha: true)),
            ("gif", ".gif", new GifOptions(Dither: false)),
            ("jpeg", ".jpg", new JpegOptions(90, ChromaSubsampling.Y444)),
            ("tiff", ".tif", new TiffOptions(TiffCompression.None, PixelDepthOption.Bpc8)),
            ("webp", ".webp", new WebPOptions(Lossless: true, Quality: 70)),
        ];
        foreach (var (id, extension, options) in targets)
        {
            string path = Path.Combine(Path.GetTempPath(), $"darkraise-a14w-{Guid.NewGuid():N}{extension}");
            try
            {
                await engine.Export.ExportAsync(pin.Revision, path, Settings(id, options, MetadataPolicy.StripAll), null, Ct);
                using IByteSource source = ByteSource.FromFile(path);
                Assert.Equal(id, engine.Codecs.Detect(source)?.Id);
                ImageInfo info = engine.Codecs.Identify(source, cancellationToken: Ct);
                Assert.Equal(new SizeI(W, H), new SizeI(info.Width, info.Height));
            }
            finally
            {
                File.Delete(path);
            }
        }
        Assert.Contains((true, 70), host.Calls);
    }

    [Theory]
    [InlineData("jpeg", ".jpg")]
    [InlineData("tiff", ".tif")]
    public async Task a14_a_jpeg_or_tiff_export_keeps_exif_xmp_and_iptc(string id, string extension)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), SkipReason);
        await using var engine = WindowsEngine(out _);
        byte[] withBlocks = WicDecodeCodecTests.WithBlocks(Jpeg());
        var (document, _) = await OpenAsync(engine, ".jpg", withBlocks);
        using var pin = document.PinForComposite();
        FormatOptions options =
            id == "jpeg"
                ? new JpegOptions(90, ChromaSubsampling.Y444)
                : new TiffOptions(TiffCompression.None, PixelDepthOption.Bpc8);

        string path = Path.Combine(Path.GetTempPath(), $"darkraise-a14w-{Guid.NewGuid():N}{extension}");
        try
        {
            await engine.Export.ExportAsync(pin.Revision, path, Settings(id, options, MetadataPolicy.Preserve), null, Ct);
            using IByteSource source = ByteSource.FromFile(path);
            ImageInfo info = engine.Codecs.Identify(source, cancellationToken: Ct);
            // The source's EXIF holds only orientation 1, which a TIFF keeps in its own directory and writes no tag for,
            // so only the JPEG has an EXIF block to show.
            if (id == "jpeg")
                Assert.NotNull(info.Exif);
            else
            {
                Assert.Null(info.Exif);
                Assert.Equal(1, info.Orientation);
            }
            Assert.NotNull(info.Xmp);
            Assert.Contains("darkraise-wic-codec-test", Encoding.UTF8.GetString(info.Xmp), StringComparison.Ordinal);
            Assert.NotNull(info.Iptc);
            Assert.Contains("darkraise caption", Encoding.ASCII.GetString(info.Iptc), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---------------------------------------------------------------- A19

    // A little-endian baseline TIFF, 4x3, 8-bit gray, uncompressed, with IFD0 entries in tag order.
    private static byte[] BaselineTiff(string? make, bool dngVersion)
    {
        var entries = new List<(ushort Tag, ushort Type, uint Count, uint Value)>
        {
            (256, 4, 1, 4),
            (257, 4, 1, 3),
            (258, 3, 1, 8),
            (259, 3, 1, 1),
            (262, 3, 1, 1),
            (273, 4, 1, 0),
            (277, 3, 1, 1),
            (278, 4, 1, 3),
            (279, 4, 1, 12),
        };
        byte[] makeBytes = make is null ? [] : [.. Encoding.ASCII.GetBytes(make), 0];
        if (make is not null)
            entries.Add((271, 2, (uint)makeBytes.Length, 0));
        if (dngVersion)
            entries.Add((50706, 1, 4, BitConverter.ToUInt32([1, 4, 0, 0])));
        entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));

        uint makeOffset = (uint)(8 + 2 + (entries.Count * 12) + 4);
        uint pixelOffset = makeOffset + (uint)makeBytes.Length;
        var file = new byte[pixelOffset + 12];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), (ushort)entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var (tag, type, count, value) = entries[i];
            if (tag == 273)
                value = pixelOffset;
            if (tag == 271)
                value = makeOffset;
            Span<byte> entry = file.AsSpan(10 + (i * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], count);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], value);
        }
        makeBytes.CopyTo(file, (int)makeOffset);
        for (int i = 0; i < 12; i++)
            file[pixelOffset + i] = (byte)(i * 20);
        return file;
    }

    [Fact]
    public async Task a19_a_tiff_without_a_make_tag_renamed_nef_opens_as_a_flat_image()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), SkipReason);
        await using var engine = WindowsEngine(out _);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-a19w-{Guid.NewGuid():N}.nef");
        await File.WriteAllBytesAsync(path, BaselineTiff(make: null, dngVersion: false), Ct);
        try
        {
            var opened = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Equal(new SizeI(4, 3), opened.Document.CurrentRevision.CanvasSize);
            Assert.IsType<RasterLayer>(Assert.Single(opened.Document.CurrentRevision.Root.Children));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(".cr2", "Canon", false)]
    [InlineData(".nef", "NIKON CORPORATION", false)]
    [InlineData(".dng", "Adobe", true)]
    public async Task a19_camera_raw_files_still_raise_needs_develop_with_the_windows_codecs(
        string extension,
        string make,
        bool dng
    )
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), SkipReason);
        await using var engine = WindowsEngine(out _);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-a19w-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, BaselineTiff(make, dng), Ct);
        try
        {
            await Assert.ThrowsAsync<NeedsDevelopException>(() => engine.Documents.OpenAsync(path, ct: Ct));
            await Assert.ThrowsAsync<NeedsDevelopException>(() => engine.Documents.PlacedSources.LoadAsync(path, null, Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
