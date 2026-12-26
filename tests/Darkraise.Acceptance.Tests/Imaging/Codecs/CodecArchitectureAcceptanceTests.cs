using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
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
using Xunit;
using ChromaSubsampling = Darkraise.Imaging.Pixels.ChromaSubsampling;
using CodecRegistry = Darkraise.Imaging.Codecs.CodecRegistry;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelLayout = Darkraise.Imaging.Pixels.PixelLayout;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs;

// Acceptance tests for the codec-architecture spec (A1-A22), written from the spec's acceptance statements alone.
// A statement whose behaviour needs Windows (the WIC codecs, the editor) has its Windows half in
// Darkraise.Win32UI.Tests; this class holds the portable half.
[Collection("VerificationHooks")]
public sealed class CodecArchitectureAcceptanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------- fixtures

    private sealed record PngCase(
        string Name,
        int ColorType,
        int Depth,
        bool Interlaced,
        string? Kind,
        int Width,
        int Height,
        int[] Samples,
        byte[]? Palette,
        byte[]? Transparency,
        byte[] File
    );

    private static List<PngCase> PngCases()
    {
        var cases = new List<PngCase>();
        foreach (var (colorType, depth, interlaced) in PngFixture.EveryTypeDepthAndInterlace())
            cases.Add(MakePng(colorType, depth, interlaced, null));
        foreach (var (colorType, depth, interlaced, kind) in PngFixture.TransparencyVariants())
            cases.Add(MakePng(colorType, depth, interlaced, kind));
        return cases;
    }

    private static PngCase MakePng(int colorType, int depth, bool interlaced, string? kind)
    {
        const int width = 11;
        const int height = 9;
        int[] samples = PngFixture.Samples(width, height, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        if (palette is not null)
        {
            int entries = palette.Length / 3;
            for (int i = 0; i < samples.Length; i++)
                samples[i] %= entries;
        }
        byte[]? trns = kind is null ? null : PngFixture.Transparency(colorType, kind, samples, palette);
        byte[] file = PngFixture.Encode(width, height, depth, colorType, interlaced, samples, null, palette, trns);
        string name = $"ct{colorType}-d{depth}-{(interlaced ? "adam7" : "seq")}-{kind ?? "opaque"}";
        return new PngCase(name, colorType, depth, interlaced, kind, width, height, samples, palette, trns, file);
    }

    private static List<(string Name, byte[] File)> BmpCases()
    {
        static byte[] Rows(int w, int h, int bits, bool topDown = false) =>
            BmpFixture.Rows(
                w,
                h,
                bits,
                (x, y) =>
                    bits switch
                    {
                        1 => (uint)((x + y) & 1),
                        4 => (uint)((x + (y * 3)) % 16),
                        8 => (uint)((x + (y * 5)) % 16),
                        16 => (uint)(((x * 997) + (y * 4093)) & 0x7FFF),
                        24 => (uint)(((x * 40) | (y * 50 << 8) | ((x + y) * 11 << 16)) & 0xFFFFFF),
                        _ => (uint)(0xFF000000 | (uint)((x * 40) | (y * 50 << 8) | ((x + y) * 11 << 16))),
                    },
                topDown
            );

        return
        [
            ("bmp24-bottom-up", BmpFixture.Build(40, 7, 5, 24, 0, Rows(7, 5, 24))),
            ("bmp24-top-down", BmpFixture.Build(40, 9, -6, 24, 0, Rows(9, 6, 24, topDown: true))),
            ("bmp8-palette", BmpFixture.Build(40, 10, 6, 8, 0, Rows(10, 6, 8), BmpFixture.Palette(16, 4), colorsUsed: 16)),
            ("bmp4-palette", BmpFixture.Build(40, 11, 7, 4, 0, Rows(11, 7, 4), BmpFixture.Palette(16, 4), colorsUsed: 16)),
            ("bmp1-palette", BmpFixture.Build(40, 13, 5, 1, 0, Rows(13, 5, 1), BmpFixture.Palette(2, 4), colorsUsed: 2)),
            ("bmp16-555", BmpFixture.Build(40, 6, 5, 16, 0, Rows(6, 5, 16))),
            ("bmp32", BmpFixture.Build(40, 5, 4, 32, 0, Rows(5, 4, 32))),
            ("bmp32-bitfields", BmpFixture.Build(40, 5, 4, 32, 3, Rows(5, 4, 32), masks: [0x00FF0000, 0x0000FF00, 0x000000FF])),
        ];
    }

    private static List<(string Name, byte[] File)> AllFixtures() => [.. PngCases().Select(c => (c.Name, c.File)), .. BmpCases()];

    private static byte[] Prng(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // A PNG whose scanlines are written one at a time, so a 256-million-pixel image never exists in memory.
    private static byte[] StreamedPng(
        int width,
        int height,
        int depth,
        int colorType,
        Action<int, Span<byte>> fillRow,
        IEnumerable<byte[]>? beforeIdat = null,
        CompressionLevel level = CompressionLevel.Fastest
    )
    {
        int rowBytes = ((width * PngFixture.Channels(colorType) * depth) + 7) / 8;
        using var idat = new MemoryStream();
        using (var zlib = new ZLibStream(idat, level, leaveOpen: true))
        {
            var line = new byte[rowBytes + 1];
            for (int y = 0; y < height; y++)
            {
                line.AsSpan().Clear();
                fillRow(y, line.AsSpan(1));
                zlib.Write(line);
            }
        }
        var chunks = new List<byte[]> { PngFixture.Ihdr(width, height, depth, colorType) };
        if (beforeIdat is not null)
            chunks.AddRange(beforeIdat);
        chunks.Add(PngFixture.Chunk("IDAT", idat.ToArray()));
        chunks.Add(PngFixture.Iend());
        return PngFixture.File([.. chunks]);
    }

    private static byte[] BlankPng(int width, int height, int depth = 1, int colorType = 0) =>
        StreamedPng(width, height, depth, colorType, (_, _) => { }, level: CompressionLevel.SmallestSize);

    private static PixelBuffer Decode(CodecRegistry registry, byte[] file, PixelFormat? target = null) =>
        registry.DecodeToBuffer(ByteSource.FromMemory(file), target: target, cancellationToken: Ct);

    private static byte[] RowBytes(PixelBuffer buffer)
    {
        int row = buffer.Format.MinStride(0, buffer.Width);
        var all = new byte[row * buffer.Height * buffer.Format.PlaneCount];
        int at = 0;
        for (int plane = 0; plane < buffer.Format.PlaneCount; plane++)
        {
            int height = buffer.Format.PlaneSize(plane, buffer.Width, buffer.Height).Height;
            for (int y = 0; y < height; y++)
            {
                buffer.GetRow(plane, y).CopyTo(all.AsSpan(at));
                at += buffer.GetRow(plane, y).Length;
            }
        }
        return all[..at];
    }

    // ---------------------------------------------------------------- a fake codec

    private sealed class FakeCodec : IImageCodec
    {
        private readonly byte[] _magic;

        public FakeCodec(string id, string tag, byte[]? magic = null)
        {
            Format = new ImageFormatInfo(id, tag, [$"image/x-{id}"], [$".{id}"]);
            Tag = tag;
            _magic = magic ?? [0xFA, 0x4E, 0x01, 0x02];
        }

        public string Tag { get; }
        public Func<string, Exception?>? Fault { get; init; }
        public Func<ReadOnlySpan<byte>, bool>? SniffOverride { get; init; }
        public Func<string, bool>? HintAccepts { get; init; }
        public ImageFormatInfo Format { get; }
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        private void Maybe(string member)
        {
            if (Fault?.Invoke(member) is { } exception)
                throw exception;
        }

        public bool Sniff(ReadOnlySpan<byte> header)
        {
            Maybe("Sniff");
            return SniffOverride is { } custom ? custom(header) : header.StartsWith(_magic);
        }

        public bool SniffWithHint(ReadOnlySpan<byte> header, string extension) => HintAccepts?.Invoke(extension) ?? false;

        private ImageInfo Info() =>
            new()
            {
                FormatId = Format.Id,
                Width = 1,
                Height = 1,
                PixelFormat = PixelFormat.Bgra8,
                BitsPerSample = 8,
                FrameCount = 1,
            };

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
        {
            Maybe("Identify");
            return Info();
        }

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            Maybe("Decode");
            sink.Begin(new ImageHeader(new SizeI(1, 1), PixelFormat.Bgra8, 1, null, new RectI(0, 0, 1, 1)));
            sink.WriteRows(0, 0, 1, [(byte)Tag[0], 0, 0, 255], 4);
            return Info();
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            Maybe("Encode");
            foreach (var frame in frames)
                _ = frame;
            output.WriteByte((byte)Tag[0]);
        }
    }

    private static IByteSource FakeSource() => ByteSource.FromMemory(new byte[] { 0xFA, 0x4E, 0x01, 0x02, 0, 0, 0, 0 });

    // ---------------------------------------------------------------- A1

    [Fact]
    public void a1_detect_names_png_and_bmp_from_content_alone()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        byte[] png = PngFixture.Encode(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6));
        byte[] bmp = BmpCases()[0].File;

        Assert.Equal("png", registry.Detect(ByteSource.FromMemory(png))?.Id);
        Assert.Equal("bmp", registry.Detect(ByteSource.FromMemory(bmp))?.Id);

        // A PNG renamed .jpg, read from disk with the misleading extension as the hint, is still a PNG.
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-a1-{Guid.NewGuid():N}.jpg");
        File.WriteAllBytes(path, png);
        try
        {
            using IByteSource source = ByteSource.FromFile(path);
            Assert.Equal("png", registry.Detect(source, ".jpg")?.Id);
            Assert.Equal("png", registry.Detect(source)?.Id);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void a1_bytes_no_codec_claims_return_null_and_decode_as_unsupported()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        byte[] unknown = Encoding.ASCII.GetBytes("this is plainly not an image of any kind, just prose");

        using IByteSource source = ByteSource.FromMemory(unknown);
        Assert.Null(registry.Detect(source));
        Assert.Null(registry.Detect(source, ".png"));
        Assert.Throws<UnsupportedFormatException>(() => registry.DecodeToBuffer(source));
        Assert.Throws<UnsupportedFormatException>(() => registry.Identify(source));
    }

    public static TheoryData<string, string> KnownButUndecodable() =>
        new()
        {
            { "jpeg", "FFD8FFE000104A464946" },
            { "tiff", "49492A0008000000" },
            { "tiff", "4D4D002A00000008" },
            { "gif", "474946383961010001" },
            { "gif", "474946383761010001" },
            { "webp", "524946460C000000574542505650" },
            { "heif", "000000186674797068656963" },
            { "avif", "0000001C6674797061766966" },
            { "jxl", "FF0A00000000" },
            { "jbig2", "974A42320D0A1A0A" },
            { "jpeg2000", "0000000C6A5020200D0A870A" },
            { "jpeg2000", "FF4FFF51002F" },
            { "psd", "38425053000100000000" },
        };

    [Theory]
    [MemberData(nameof(KnownButUndecodable))]
    public void a1_a_known_format_without_a_codec_decodes_as_codec_unavailable_naming_it(string format, string hex)
    {
        byte[] bytes = Convert.FromHexString(hex);
        CodecRegistry registry = new CodecRegistryBuilder().Add(new PngCodec()).Add(new BmpCodec()).Build();

        using IByteSource source = ByteSource.FromMemory(bytes);
        Assert.Null(registry.Detect(source));
        var thrown = Assert.Throws<CodecUnavailableException>(() => registry.DecodeToBuffer(source));
        Assert.Contains(format, thrown.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<CodecUnavailableException>(() => registry.Identify(source));
    }

    [Fact]
    public void a1_png_and_bmp_without_their_codec_are_still_named_unavailable()
    {
        CodecRegistry empty = new CodecRegistryBuilder().Build();
        byte[] png = PngFixture.Encode(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6));

        var thrown = Assert.Throws<CodecUnavailableException>(() => empty.DecodeToBuffer(ByteSource.FromMemory(png)));
        Assert.Contains("png", thrown.Message, StringComparison.OrdinalIgnoreCase);
        thrown = Assert.Throws<CodecUnavailableException>(() => empty.DecodeToBuffer(ByteSource.FromMemory(BmpCases()[0].File)));
        Assert.Contains("bmp", thrown.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- A2

    private static byte[] ExifWithOrientation(int orientation) =>
        [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0];

    [Fact]
    public void a2_identify_of_a_256_megapixel_png_reports_its_description_and_allocates_under_1_mib()
    {
        byte[] icc = Prng(20_000, 1);
        byte[] exif = ExifWithOrientation(6);
        byte[] xmp = Encoding.UTF8.GetBytes(
            "<?xpacket begin='﻿'?><x:xmpmeta xmlns:x='adobe:ns:meta/'>" + new string('a', 9_000) + "</x:xmpmeta>"
        );
        byte[] file = StreamedPng(
            16_000,
            16_000,
            1,
            0,
            (_, _) => { },
            [PngFixture.Iccp(icc), PngFixture.Chunk("eXIf", exif), PngFixture.ItxtXmp(xmp)]
        );
        Assert.True(icc.Length + exif.Length + xmp.Length < 64 * 1024);

        // Warm the JIT and the pools on a different image, so the measurement sees only Identify's own allocations.
        byte[] warm = PngFixture.Encode(4, 4, 1, 0, false, PngFixture.Samples(4, 4, 1, 0));
        var codec = new PngCodec();
        CodecRegistry registry = CodecRegistry.CreateDefault();
        _ = codec.Identify(ByteSource.FromMemory(warm), DecodeLimits.Default, Ct);
        _ = registry.Identify(ByteSource.FromMemory(warm), cancellationToken: Ct);

        using IByteSource source = ByteSource.FromMemory(file);
        long before = GC.GetAllocatedBytesForCurrentThread();
        ImageInfo direct = codec.Identify(source, DecodeLimits.Default, Ct);
        long directBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        ImageInfo viaRegistry = registry.Identify(source, cancellationToken: Ct);
        long registryBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        foreach (ImageInfo info in new[] { direct, viaRegistry })
        {
            Assert.Equal("png", info.FormatId);
            Assert.Equal(16_000, info.Width);
            Assert.Equal(16_000, info.Height);
            Assert.Equal(PixelFormat.Gray8, info.PixelFormat);
            Assert.Equal(1, info.BitsPerSample);
            Assert.Equal(1, info.FrameCount);
            Assert.Equal(6, info.Orientation);
            Assert.Equal(icc, info.IccProfile);
            Assert.Equal(exif, info.Exif);
            Assert.Equal(xmp, info.Xmp);
        }
        Assert.True(directBytes < 1024 * 1024, $"PngCodec.Identify allocated {directBytes} bytes");
        Assert.True(registryBytes < 1024 * 1024, $"CodecRegistry.Identify allocated {registryBytes} bytes");
    }

    // ---------------------------------------------------------------- A3

    // The expected native sample values of one pixel, from the PNG specification and the spec's section 3.6 table.
    private static (PixelFormat Format, uint[] Channels) ExpectedNative(PngCase c, int x, int y)
    {
        int pixel = (y * c.Width) + x;
        bool wide = c.Depth == 16;
        int channelsPerPixel = PngFixture.Channels(c.ColorType);
        int Sample(int channel) => c.Samples[(pixel * channelsPerPixel) + channel];
        bool keyed = c.Transparency is not null;
        switch (c.ColorType)
        {
            case 0:
            {
                int v = Sample(0);
                uint gray = wide ? (uint)v : (uint)(v * 255 / ((1 << c.Depth) - 1));
                if (!keyed)
                    return (wide ? PixelFormat.Gray16 : PixelFormat.Gray8, [gray]);
                int key = (c.Transparency![0] << 8) | c.Transparency[1];
                bool hit = v == key;
                uint alpha = hit ? 0u : (wide ? 65535u : 255u);
                return (wide ? PixelFormat.GrayAlpha16 : PixelFormat.GrayAlpha8, [gray, alpha]);
            }
            case 2:
            {
                uint r = (uint)Sample(0),
                    g = (uint)Sample(1),
                    b = (uint)Sample(2);
                if (!keyed)
                    return (wide ? PixelFormat.Rgb16 : PixelFormat.Rgb8, [r, g, b]);
                int[] key =
                [
                    (c.Transparency![0] << 8) | c.Transparency[1],
                    (c.Transparency[2] << 8) | c.Transparency[3],
                    (c.Transparency[4] << 8) | c.Transparency[5],
                ];
                bool hit = r == key[0] && g == key[1] && b == key[2];
                return (wide ? PixelFormat.Rgba16 : PixelFormat.Rgba8, [r, g, b, hit ? 0u : (wide ? 65535u : 255u)]);
            }
            case 3:
            {
                int index = Sample(0);
                byte[] palette = c.Palette!;
                uint alpha = 255;
                if (keyed)
                    alpha = index < c.Transparency!.Length ? c.Transparency[index] : 255u;
                uint[] rgb = [palette[index * 3], palette[(index * 3) + 1], palette[(index * 3) + 2]];
                return keyed ? (PixelFormat.Rgba8, [.. rgb, alpha]) : (PixelFormat.Rgb8, rgb);
            }
            case 4:
                return (wide ? PixelFormat.GrayAlpha16 : PixelFormat.GrayAlpha8, [(uint)Sample(0), (uint)Sample(1)]);
            default:
                return (
                    wide ? PixelFormat.Rgba16 : PixelFormat.Rgba8,
                    [(uint)Sample(0), (uint)Sample(1), (uint)Sample(2), (uint)Sample(3)]
                );
        }
    }

    private static uint[] ReadChannels(PixelBuffer buffer, int x, int y)
    {
        PixelFormat format = buffer.Format;
        bool wide = format.SampleType == SampleType.UInt16;
        int channels = format.ChannelCount;
        ReadOnlySpan<byte> row = buffer.GetRow(0, y);
        var values = new uint[channels];
        for (int c = 0; c < channels; c++)
            values[c] = wide
                ? BinaryPrimitives.ReadUInt16LittleEndian(row[(((x * channels) + c) * 2)..])
                : row[(x * channels) + c];
        return values;
    }

    private static uint Scale(uint value, int fromBits, int toBits) =>
        fromBits == toBits ? value
        : fromBits == 8 ? value * 257
        : ((value * 255) + 32767) / 65535;

    // Native (Gray / GrayAlpha / Rgb / Rgba) channels to B, G, R, A at the target depth.
    private static uint[] ExpectedBgra(PixelFormat format, uint[] native, int targetBits)
    {
        int bits = format.SampleType == SampleType.UInt16 ? 16 : 8;
        uint max = bits == 16 ? 65535u : 255u;
        uint r,
            g,
            b,
            a;
        if (format.ColorModel == ColorModel.Gray)
        {
            r = g = b = native[0];
            a = native.Length > 1 ? native[1] : max;
        }
        else
        {
            r = native[0];
            g = native[1];
            b = native[2];
            a = native.Length > 3 ? native[3] : max;
        }
        return [Scale(b, bits, targetBits), Scale(g, bits, targetBits), Scale(r, bits, targetBits), Scale(a, bits, targetBits)];
    }

    [Fact]
    public void a3_png_decode_emits_the_native_format_and_converts_to_bgra_exactly()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        var failures = new List<string>();
        int checkedPixels = 0;
        foreach (PngCase c in PngCases())
        {
            using PixelBuffer native = Decode(registry, c.File);
            using PixelBuffer bgra8 = Decode(registry, c.File, PixelFormat.Bgra8);
            using PixelBuffer bgra16 = Decode(registry, c.File, PixelFormat.Bgra16);
            PixelFormat expectedFormat = ExpectedNative(c, 0, 0).Format;
            if (native.Format != expectedFormat)
                failures.Add($"{c.Name}: native format {native.Format}, expected {expectedFormat}");
            if (bgra8.Format != PixelFormat.Bgra8 || bgra16.Format != PixelFormat.Bgra16)
                failures.Add($"{c.Name}: conversion targets came back as {bgra8.Format}/{bgra16.Format}");
            if (native.Width != c.Width || native.Height != c.Height)
            {
                failures.Add($"{c.Name}: size {native.Width}x{native.Height}");
                continue;
            }
            for (int y = 0; y < c.Height; y++)
            for (int x = 0; x < c.Width; x++)
            {
                var (format, channels) = ExpectedNative(c, x, y);
                checkedPixels++;
                if (native.Format == format && !ReadChannels(native, x, y).SequenceEqual(channels))
                    failures.Add(
                        $"{c.Name} ({x},{y}): native [{string.Join(",", ReadChannels(native, x, y))}], expected [{string.Join(",", channels)}]"
                    );
                if (!ReadChannels(bgra8, x, y).SequenceEqual(ExpectedBgra(format, channels, 8)))
                    failures.Add(
                        $"{c.Name} ({x},{y}): Bgra8 [{string.Join(",", ReadChannels(bgra8, x, y))}], expected [{string.Join(",", ExpectedBgra(format, channels, 8))}]"
                    );
                if (!ReadChannels(bgra16, x, y).SequenceEqual(ExpectedBgra(format, channels, 16)))
                    failures.Add(
                        $"{c.Name} ({x},{y}): Bgra16 [{string.Join(",", ReadChannels(bgra16, x, y))}], expected [{string.Join(",", ExpectedBgra(format, channels, 16))}]"
                    );
            }
        }
        Assert.True(checkedPixels > 5000);
        Assert.True(failures.Count == 0, $"{failures.Count} mismatches:\n{string.Join("\n", failures.Take(25))}");
    }

    [Fact]
    public void a3_identify_reports_the_same_native_format_the_decode_emits()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        var failures = new List<string>();
        foreach (PngCase c in PngCases())
        {
            ImageInfo info = registry.Identify(ByteSource.FromMemory(c.File), cancellationToken: Ct);
            PixelFormat expected = ExpectedNative(c, 0, 0).Format;
            if (info.PixelFormat != expected)
                failures.Add($"{c.Name}: Identify {info.PixelFormat}, expected {expected}");
            if (info.BitsPerSample != c.Depth)
                failures.Add($"{c.Name}: BitsPerSample {info.BitsPerSample}, expected {c.Depth}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(25)));
    }

    // ---------------------------------------------------------------- A4

    private static IEnumerable<RectI> RegionsOf(int width, int height)
    {
        yield return new RectI(0, 0, width, height);
        yield return new RectI(0, 0, Math.Min(3, width), Math.Min(2, height));
        yield return new RectI(width - Math.Min(3, width), 0, Math.Min(3, width), Math.Min(2, height));
        yield return new RectI(0, height - Math.Min(2, height), Math.Min(3, width), Math.Min(2, height));
        yield return new RectI(width - Math.Min(3, width), height - Math.Min(2, height), Math.Min(3, width), Math.Min(2, height));
        yield return new RectI(0, 0, 1, 1);
        yield return new RectI(width - 1, 0, 1, 1);
        yield return new RectI(0, height - 1, 1, 1);
        yield return new RectI(width - 1, height - 1, 1, 1);
        yield return new RectI(width / 2, height / 2, 1, 1);
        yield return new RectI(1, 1, Math.Max(1, width - 2), Math.Max(1, height - 2));
        yield return new RectI(0, height / 2, width, 1);
        yield return new RectI(width / 2, 0, 1, height);
    }

    private static byte[] CutRectangle(PixelBuffer full, RectI region)
    {
        int bpp = full.Format.BytesPerPixel(0);
        var cut = new byte[region.Width * region.Height * bpp];
        for (int y = 0; y < region.Height; y++)
            full.GetRow(0, region.Y + y).Slice(region.X * bpp, region.Width * bpp).CopyTo(cut.AsSpan(y * region.Width * bpp));
        return cut;
    }

    [Fact]
    public void a4_decode_region_is_the_same_rectangle_of_a_full_decode_for_png_and_bmp()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        var failures = new List<string>();
        int regions = 0;
        foreach (var (name, file) in AllFixtures())
        {
            IImageCodec codec = file[0] == (byte)'B' ? new BmpCodec() : new PngCodec();
            using PixelBuffer full = Decode(registry, file);
            foreach (RectI region in RegionsOf(full.Width, full.Height))
            {
                regions++;
                byte[] expected = CutRectangle(full, region);
                using IByteSource source = ByteSource.FromMemory(file);
                using PixelBuffer viaCodec = codec.DecodeRegion(source, 0, region, DecodeLimits.Default, Ct);
                using PixelBuffer viaRegistry = registry.DecodeRegion(source, 0, region, cancellationToken: Ct);
                foreach (var (label, buffer) in new[] { ("codec", viaCodec), ("registry", viaRegistry) })
                {
                    if (buffer.Format != full.Format || buffer.Width != region.Width || buffer.Height != region.Height)
                        failures.Add($"{name} {region} via {label}: {buffer.Width}x{buffer.Height} {buffer.Format}");
                    else if (!RowBytes(buffer).SequenceEqual(expected))
                        failures.Add($"{name} {region} via {label}: pixels differ from the cut full decode");
                }
            }
        }
        Assert.True(regions > 500);
        Assert.True(failures.Count == 0, $"{failures.Count} mismatches:\n{string.Join("\n", failures.Take(25))}");
    }

    // ---------------------------------------------------------------- A5

    [Fact]
    public void a5_a_100x100_region_of_an_8000x8000_png_acquires_bounded_buffers()
    {
        byte Pattern(int y, int i) => (byte)(((i * 13) + (y * 7)) & 0xFF);
        byte[] file = StreamedPng(
            8000,
            8000,
            8,
            6,
            (y, row) =>
            {
                for (int i = 0; i < row.Length; i++)
                    row[i] = Pattern(y, i);
            }
        );
        var region = new RectI(3950, 3950, 100, 100);
        var expected = new byte[100 * 100 * 4];
        for (int y = 0; y < 100; y++)
        for (int i = 0; i < 400; i++)
            expected[(y * 400) + i] = Pattern(3950 + y, (3950 * 4) + i);

        static long Pooled(int requested) => requested <= 16 ? 16 : BitOperations.RoundUpToPowerOf2((uint)requested);

        IImageCodec codec = new PngCodec();
        CodecRegistry registry = CodecRegistry.CreateDefault();
        foreach (string route in new[] { "codec", "registry" })
        {
            var acquired = new List<int>();
            CodecBuffers.AcquiredForTests = acquired.Add;
            PixelBuffer buffer;
            try
            {
                using IByteSource source = ByteSource.FromMemory(file);
                buffer =
                    route == "codec"
                        ? codec.DecodeRegion(source, 0, region, DecodeLimits.Default, Ct)
                        : registry.DecodeRegion(source, 0, region, cancellationToken: Ct);
            }
            finally
            {
                CodecBuffers.AcquiredForTests = null;
            }
            using (buffer)
            {
                Assert.Equal(PixelFormat.Rgba8, buffer.Format);
                Assert.Equal(expected, RowBytes(buffer));
            }

            Assert.NotEmpty(acquired);
            long largest = acquired.Max(Pooled);
            long total = acquired.Sum(Pooled);
            Assert.True(
                largest <= 8_388_608,
                $"{route}: a single buffer of {largest} bytes (pool-rounded); acquisitions {string.Join(",", acquired)}"
            );
            Assert.True(
                total < 16L * 1024 * 1024,
                $"{route}: {total} bytes acquired in total (pool-rounded); acquisitions {string.Join(",", acquired)}"
            );
        }
    }

    // ---------------------------------------------------------------- A6

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 7));

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void a6_every_byte_source_gives_the_same_decode()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-a6-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var failures = new List<string>();
        try
        {
            foreach (var (name, file) in AllFixtures())
            {
                using PixelBuffer reference = Decode(registry, file);
                byte[] expected = RowBytes(reference);

                string path = Path.Combine(dir, name + ".bin");
                File.WriteAllBytes(path, file);
                using IByteSource fromFile = ByteSource.FromFile(path);
                using var seekable = new MemoryStream(file);
                using IByteSource fromSeekable = ByteSource.FromStream(seekable, file.Length);
                using var forward = new NonSeekableStream(new MemoryStream(file));
                using IByteSource fromForward = ByteSource.FromStream(forward, file.Length);
                foreach (
                    var (label, source) in new[]
                    {
                        ("file", fromFile),
                        ("seekable stream", fromSeekable),
                        ("non-seekable stream", fromForward),
                    }
                )
                {
                    if (source.Length != file.Length)
                        failures.Add($"{name} via {label}: Length {source.Length}, expected {file.Length}");
                    using PixelBuffer decoded = registry.DecodeToBuffer(source, cancellationToken: Ct);
                    if (
                        decoded.Format != reference.Format
                        || decoded.Width != reference.Width
                        || decoded.Height != reference.Height
                    )
                        failures.Add($"{name} via {label}: {decoded.Width}x{decoded.Height} {decoded.Format}");
                    else if (!RowBytes(decoded).SequenceEqual(expected))
                        failures.Add($"{name} via {label}: pixels differ from the memory decode");
                }
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
        Assert.True(failures.Count == 0, $"{failures.Count} mismatches:\n{string.Join("\n", failures.Take(25))}");
    }

    [Fact]
    public void a6_a_non_seekable_stream_past_its_cap_fails_with_a_limit_error()
    {
        byte[] file = PngCases()[0].File;
        CodecRegistry registry = CodecRegistry.CreateDefault();

        Assert.Throws<ImageLimitExceededException>(() =>
        {
            using var forward = new NonSeekableStream(new MemoryStream(file));
            using IByteSource source = ByteSource.FromStream(forward, file.Length - 1);
            registry.DecodeToBuffer(source, cancellationToken: Ct);
        });

        using var exact = new NonSeekableStream(new MemoryStream(file));
        using IByteSource atCap = ByteSource.FromStream(exact, file.Length);
        using PixelBuffer decoded = registry.DecodeToBuffer(atCap, cancellationToken: Ct);
        Assert.Equal(11, decoded.Width);
    }

    // ---------------------------------------------------------------- A7

    private static byte[] BmpOneBit(int width, int height, bool topDown = false)
    {
        var pixels = new byte[(long)((width + 31) / 32 * 4) * height];
        return BmpFixture.Build(40, width, topDown ? -height : height, 1, 0, pixels, BmpFixture.Palette(2, 4), colorsUsed: 2);
    }

    public static TheoryData<string> DeclaredOversizeCases() =>
        ["width", "height", "pixels", "custom-width", "custom-height", "custom-pixels", "bmp-top-down-height"];

    [Theory]
    [MemberData(nameof(DeclaredOversizeCases))]
    public void a7_a_declared_size_over_the_limits_fails_before_any_size_derived_allocation(string kind)
    {
        (int w, int h, DecodeLimits limits) = kind switch
        {
            "width" => (65_536, 16, DecodeLimits.Default),
            "height" => (16, 65_536, DecodeLimits.Default),
            "pixels" => (20_000, 20_000, DecodeLimits.Default),
            "custom-width" => (20_000, 10, DecodeLimits.Default with { MaxWidth = 100 }),
            "custom-height" => (10, 20_000, DecodeLimits.Default with { MaxHeight = 100 }),
            "custom-pixels" => (1_000, 1_000, DecodeLimits.Default with { MaxPixels = 1_000 }),
            _ => (16, 65_536, DecodeLimits.Default),
        };
        var files = new List<(string Name, byte[] File)>
        {
            ("png", BlankPng(w, h)),
            ("bmp", BmpOneBit(w, h, topDown: kind == "bmp-top-down-height")),
        };
        IImageCodec[] codecs = [new PngCodec(), new BmpCodec()];
        CodecRegistry registry = CodecRegistry.CreateDefault();
        var failures = new List<string>();

        for (int i = 0; i < files.Count; i++)
        {
            foreach (string operation in new[] { "codec.Identify", "codec.Decode", "registry.Identify", "registry.Decode" })
            {
                var acquired = new List<int>();
                CodecBuffers.AcquiredForTests = acquired.Add;
                Exception? thrown;
                try
                {
                    using IByteSource source = ByteSource.FromMemory(files[i].File);
                    using var sink = new BufferSink();
                    thrown = Record.Exception(() =>
                    {
                        switch (operation)
                        {
                            case "codec.Identify":
                                codecs[i].Identify(source, limits, Ct);
                                break;
                            case "codec.Decode":
                                codecs[i].Decode(source, new DecodeRequest { Limits = limits }, sink, Ct);
                                break;
                            case "registry.Identify":
                                registry.Identify(source, limits, cancellationToken: Ct);
                                break;
                            default:
                                registry.Decode(source, new DecodeRequest { Limits = limits }, sink, cancellationToken: Ct);
                                break;
                        }
                    });
                }
                finally
                {
                    CodecBuffers.AcquiredForTests = null;
                }
                if (thrown is not ImageLimitExceededException)
                    failures.Add(
                        $"{files[i].Name} {operation} {kind}: {thrown?.GetType().Name ?? "no exception"}: {thrown?.Message}"
                    );
                if (acquired.Count > 0 && acquired.Max() >= 128 * 1024)
                    failures.Add($"{files[i].Name} {operation} {kind}: acquired {acquired.Max()} bytes before refusing");
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // ---------------------------------------------------------------- A8

    private static readonly HashSet<Type> AllowedFailures = [typeof(MalformedFileException), typeof(ImageLimitExceededException)];

    // A corrupted depth or compression byte can declare 64 bits per pixel or OS/2 Huffman 1D, which the BMP reader
    // refuses as unsupported.
    private static bool IsAllowedFailure(IImageCodec codec, Exception thrown) =>
        AllowedFailures.Contains(thrown.GetType())
        || (codec is BmpCodec && thrown.GetType() == typeof(UnsupportedFormatException));

    private static string? Probe(IImageCodec codec, byte[] bytes)
    {
        foreach (string operation in new[] { "Identify", "Decode" })
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var watch = Stopwatch.StartNew();
            Exception? thrown = null;
            try
            {
                using IByteSource source = ByteSource.FromMemory(bytes);
                if (operation == "Identify")
                {
                    codec.Identify(source, DecodeLimits.Default, timeout.Token);
                }
                else
                {
                    using var sink = new BufferSink();
                    codec.Decode(source, new DecodeRequest(), sink, timeout.Token);
                }
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
                return $"{operation} took {watch.Elapsed.TotalSeconds:F1} s";
            if (thrown is not null && !IsAllowedFailure(codec, thrown))
                return $"{operation} threw {thrown.GetType().Name}: {thrown.Message}";
        }
        return null;
    }

    [Fact]
    public void a8_every_truncation_decodes_or_fails_as_malformed_or_over_limit()
    {
        var failures = new Dictionary<string, string>();
        int calls = 0;
        foreach (var (name, file) in AllFixtures())
        {
            Assert.True(file.Length <= 64 * 1024);
            IImageCodec codec = file[0] == (byte)'B' ? new BmpCodec() : new PngCodec();
            for (int length = 0; length < file.Length; length++)
            {
                calls++;
                if (Probe(codec, file[..length]) is { } problem)
                    failures.TryAdd($"{name} truncated to {length}", problem);
            }
        }
        Assert.True(calls > 10_000);
        Assert.True(
            failures.Count == 0,
            $"{failures.Count} bad outcomes:\n{string.Join("\n", failures.Take(25).Select(f => $"{f.Key}: {f.Value}"))}"
        );
    }

    [Fact]
    public void a8_every_single_byte_corruption_of_the_header_region_decodes_or_fails_as_malformed_or_over_limit()
    {
        var fixtures = new List<(string Name, byte[] File, IImageCodec Codec)>
        {
            ("png rgba8", PngFixture.Encode(9, 7, 8, 6, false, PngFixture.Samples(9, 7, 8, 6)), new PngCodec()),
            ("png palette4 adam7 trns", MakePng(3, 4, true, "partial").File, new PngCodec()),
            ("bmp24", BmpCases()[0].File, new BmpCodec()),
            ("bmp8 palette", BmpCases()[2].File, new BmpCodec()),
        };
        var failures = new Dictionary<string, string>();
        int calls = 0;
        foreach (var (name, file, codec) in fixtures)
        {
            int span = Math.Min(512, file.Length);
            for (int position = 0; position < span; position++)
            {
                byte original = file[position];
                for (int value = 0; value < 256; value++)
                {
                    if (value == original)
                        continue;
                    byte[] corrupted = [.. file];
                    corrupted[position] = (byte)value;
                    calls++;
                    if (Probe(codec, corrupted) is { } problem)
                        failures.TryAdd($"{name} byte {position} -> 0x{value:X2}", problem);
                }
            }
        }
        Assert.True(calls > 100_000);
        Assert.True(
            failures.Count == 0,
            $"{failures.Count} bad outcomes:\n{string.Join("\n", failures.Take(25).Select(f => $"{f.Key}: {f.Value}"))}"
        );
    }

    // ---------------------------------------------------------------- A9

    private sealed class CancelOnFirstWriteSink(CancellationTokenSource source) : IPixelSink
    {
        public int Begins { get; private set; }
        public int Writes { get; private set; }

        public void Begin(ImageHeader header) => Begins++;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Writes++;
            if (Writes == 1)
                source.Cancel();
        }
    }

    public static TheoryData<string> CancellableImages() => ["png", "png-interlaced", "bmp"];

    [Theory]
    [MemberData(nameof(CancellableImages))]
    public void a9_cancelling_inside_the_first_write_stops_the_decode_with_no_further_sink_call(string kind)
    {
        const int width = 64;
        const int height = 1000;
        byte[] file = kind switch
        {
            "png" => PngFixture.Encode(width, height, 8, 6, false, PngFixture.Samples(width, height, 8, 6)),
            "png-interlaced" => PngFixture.Encode(width, height, 8, 6, true, PngFixture.Samples(width, height, 8, 6)),
            _ => BmpFixture.Build(
                40,
                width,
                height,
                24,
                0,
                BmpFixture.Rows(width, height, 24, (x, y) => (uint)((x * 3) | (y << 8)))
            ),
        };
        IImageCodec codec = kind == "bmp" ? new BmpCodec() : new PngCodec();
        CodecRegistry registry = CodecRegistry.CreateDefault();

        foreach (string route in new[] { "codec", "registry" })
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var sink = new CancelOnFirstWriteSink(cts);
            using IByteSource source = ByteSource.FromMemory(file);
            Assert.ThrowsAny<OperationCanceledException>(() =>
            {
                if (route == "codec")
                    codec.Decode(source, new DecodeRequest(), sink, cts.Token);
                else
                    registry.Decode(source, new DecodeRequest(), sink, cancellationToken: cts.Token);
            });
            Assert.Equal(1, sink.Begins);
            Assert.Equal(1, sink.Writes);
        }
    }

    // ---------------------------------------------------------------- A10 (portable half)

    [Fact]
    public void a10_the_higher_priority_codec_wins_detection_decode_and_encode()
    {
        var low = new FakeCodec("fake", "L");
        var high = new FakeCodec("fake", "H");

        foreach (
            var (first, second, firstPriority, secondPriority, winner) in new[]
            {
                (low, high, 0, 5, high),
                (high, low, 5, 0, high),
                (low, high, -100, 0, high),
                (high, low, 0, CodecPriority.SystemFallback, high),
            }
        )
        {
            CodecRegistry registry = new CodecRegistryBuilder().Add(first, firstPriority).Add(second, secondPriority).Build();
            Assert.Equal(winner.Tag, registry.Detect(FakeSource())?.DisplayName);
            Assert.Same(winner, registry.Find("fake", CodecCapabilities.Decode));
            Assert.Same(winner, registry.Find("fake", CodecCapabilities.Encode));
            using PixelBuffer decoded = registry.DecodeToBuffer(FakeSource(), cancellationToken: Ct);
            Assert.Equal((byte)winner.Tag[0], decoded.GetRow(0, 0)[0]);
            using var output = new MemoryStream();
            using var frame = PixelBuffer.Allocate(1, 1, PixelFormat.Bgra8);
            registry.Encode("fake", [new EncodeFrame(frame)], output, new EncoderOptions(), Ct);
            Assert.Equal(new[] { (byte)winner.Tag[0] }, output.ToArray());
        }

        // Equal priority: the earlier added wins.
        CodecRegistry tied = new CodecRegistryBuilder().Add(low, 3).Add(high, 3).Build();
        Assert.Equal("L", tied.Detect(FakeSource())?.DisplayName);
        Assert.Same(low, tied.Find("fake", CodecCapabilities.Decode));
    }

    [Fact]
    public void a10_a_system_fallback_codec_loses_to_a_default_priority_codec_for_the_same_id()
    {
        var system = new FakeCodec("png", "S", PngFixture.Signature[..4]);
        CodecRegistry registry = new CodecRegistryBuilder().Add(system, CodecPriority.SystemFallback).Add(new PngCodec()).Build();

        Assert.IsType<PngCodec>(registry.Find("png", CodecCapabilities.Decode));
        Assert.IsType<PngCodec>(registry.Find("png", CodecCapabilities.Encode));
        Assert.Equal(-100, CodecPriority.SystemFallback);
        Assert.Equal(0, CodecPriority.Default);
        Assert.NotEqual("S", registry.Detect(ByteSource.FromMemory(PngCases()[0].File))?.DisplayName);
    }

    // ---------------------------------------------------------------- A11

    [Fact]
    public void a11_png_encode_then_decode_round_trips_every_encodable_format_bit_exactly()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        foreach (PixelFormat format in new[] { PixelFormat.Rgba8, PixelFormat.Rgba16, PixelFormat.Bgra8, PixelFormat.Bgra16 })
        {
            const int width = 13;
            const int height = 7;
            using var input = PixelBuffer.Allocate(width, height, format);
            var random = new Random(format.GetHashCode());
            for (int y = 0; y < height; y++)
                random.NextBytes(input.GetRow(0, y));
            // Pixels with zero alpha keep their colour: PNG stores straight alpha.
            input.GetRow(0, 0).Clear();
            input.GetRow(0, 1)[..format.BytesPerPixel(0)].Fill(0xFF);

            using var encoded = new MemoryStream();
            registry.Encode("png", [new EncodeFrame(input)], encoded, new PngEncoderOptions(), Ct);

            PixelFormat rgba = format.SampleType == SampleType.UInt16 ? PixelFormat.Rgba16 : PixelFormat.Rgba8;
            using PixelBuffer decoded = Decode(registry, encoded.ToArray());
            Assert.Equal(rgba, decoded.Format);
            using PixelBuffer back = Decode(registry, encoded.ToArray(), format);
            Assert.Equal(format, back.Format);
            Assert.Equal(RowBytes(input), RowBytes(back));
        }
    }

    [Fact]
    public void a11_gif_encodes_a_three_frame_animation_that_reads_back()
    {
        foreach (bool loop in new[] { true, false })
        {
            CodecRegistry registry = CodecRegistry.CreateDefault();
            uint[] colours = [0xFF0000FF, 0xFF00FF00, 0xFFFF0000];
            int[] delaysMs = [100, 250, 40];
            var frames = new List<PixelBuffer>();
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    var buffer = PixelBuffer.Allocate(6, 4, PixelFormat.Bgra8);
                    for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 6; x++)
                        BinaryPrimitives.WriteUInt32LittleEndian(buffer.GetRow(0, y)[(x * 4)..], colours[i]);
                    frames.Add(buffer);
                }
                using var output = new MemoryStream();
                registry.Encode(
                    "gif",
                    frames.Select((f, i) => new EncodeFrame(f, TimeSpan.FromMilliseconds(delaysMs[i]))),
                    output,
                    new GifEncoderOptions { LoopCount = loop ? 0 : 1 },
                    Ct
                );

                GifTestImage image = GifTestReader.Read(output.ToArray());
                Assert.Equal(new SizeI(6, 4), image.Size);
                Assert.Equal(3, image.Frames.Count);
                Assert.Equal(new[] { 10, 25, 4 }, image.Frames.Select(f => f.DelayCs).ToArray());
                if (loop)
                    Assert.Equal(0, image.LoopCount);
                else
                    Assert.NotEqual(0, image.LoopCount);
            }
            finally
            {
                foreach (PixelBuffer frame in frames)
                    frame.Dispose();
            }
        }
    }

    // ---------------------------------------------------------------- A12

    private static bool InModule(Type type)
    {
        string? ns = type.Namespace;
        return ns is "Darkraise.IO" or "Darkraise.Imaging.Pixels" or "Darkraise.Imaging.Codecs"
            || (ns is not null && ns.StartsWith("Darkraise.Imaging.Codecs.", StringComparison.Ordinal));
    }

    private static bool IsForbiddenReference(Type type)
    {
        string? ns = type.Namespace;
        if (ns is null || (ns != "Darkraise.Imaging" && !ns.StartsWith("Darkraise.Imaging.", StringComparison.Ordinal)))
            return false;
        if (
            ns == "Darkraise.Imaging.Pixels"
            || ns == "Darkraise.Imaging.Codecs"
            || ns.StartsWith("Darkraise.Imaging.Codecs.", StringComparison.Ordinal)
        )
            return false;
        if (type == typeof(SizeI) || type == typeof(RectI) || type == typeof(PointI) || type == typeof(PointD))
            return false;
        return !typeof(FileFormatException).IsAssignableFrom(type);
    }

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(op => op.Value);

    private static HashSet<Type> ReferencedTypes(Type owner)
    {
        var found = new HashSet<Type>();
        var seenParameters = new HashSet<Type>();

        void Add(Type? type)
        {
            if (type is null)
                return;
            if (type.HasElementType)
            {
                Add(type.GetElementType());
                return;
            }
            if (type.IsGenericParameter)
            {
                if (seenParameters.Add(type))
                    foreach (Type constraint in type.GetGenericParameterConstraints())
                        Add(constraint);
                return;
            }
            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                foreach (Type argument in type.GetGenericArguments())
                    Add(argument);
                type = type.GetGenericTypeDefinition();
            }
            found.Add(type);
        }

        void AddAttributes(IEnumerable<CustomAttributeData> attributes)
        {
            foreach (CustomAttributeData attribute in attributes)
            {
                Add(attribute.AttributeType);
                foreach (var argument in attribute.ConstructorArguments)
                    if (argument.Value is Type type)
                        Add(type);
                foreach (var named in attribute.NamedArguments)
                    if (named.TypedValue.Value is Type type)
                        Add(type);
            }
        }

        void AddMember(MemberInfo member)
        {
            switch (member)
            {
                case Type type:
                    Add(type);
                    break;
                case FieldInfo field:
                    Add(field.DeclaringType);
                    Add(field.FieldType);
                    break;
                case MethodBase method:
                    Add(method.DeclaringType);
                    if (method is MethodInfo info)
                        Add(info.ReturnType);
                    foreach (ParameterInfo parameter in method.GetParameters())
                        Add(parameter.ParameterType);
                    if (method.IsGenericMethod)
                        foreach (Type argument in method.GetGenericArguments())
                            Add(argument);
                    break;
            }
        }

        void ScanBody(MethodBase method)
        {
            MethodBody? body;
            try
            {
                body = method.GetMethodBody();
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                return;
            }
            if (body is null)
                return;
            foreach (LocalVariableInfo local in body.LocalVariables)
                Add(local.LocalType);
            foreach (ExceptionHandlingClause clause in body.ExceptionHandlingClauses)
                if (clause.Flags == ExceptionHandlingClauseOptions.Clause)
                    Add(clause.CatchType);

            byte[] il = body.GetILAsByteArray() ?? [];
            Type[]? typeArguments = owner.IsGenericType ? owner.GetGenericArguments() : null;
            Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
            int at = 0;
            while (at < il.Length)
            {
                short value = il[at++];
                if (value == 0xFE)
                    value = (short)(0xFE00 | il[at++]);
                OpCode code = OpCodesByValue[value];
                switch (code.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar:
                        at += 1;
                        break;
                    case OperandType.InlineVar:
                        at += 2;
                        break;
                    case OperandType.InlineI8 or OperandType.InlineR:
                        at += 8;
                        break;
                    case OperandType.InlineSwitch:
                        int count = BitConverter.ToInt32(il, at);
                        at += 4 + (count * 4);
                        break;
                    case OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineType:
                        int token = BitConverter.ToInt32(il, at);
                        at += 4;
                        MemberInfo? resolved = null;
                        try
                        {
                            resolved = method.Module.ResolveMember(token, typeArguments, methodArguments);
                        }
                        catch (Exception ex) when (ex is ArgumentException or BadImageFormatException)
                        {
                            Unresolved++;
                        }
                        if (resolved is not null)
                            AddMember(resolved);
                        break;
                    default:
                        at += 4;
                        break;
                }
            }
        }

        const BindingFlags all =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.DeclaredOnly;
        Add(owner.BaseType);
        foreach (Type implemented in owner.GetInterfaces())
            Add(implemented);
        if (owner.IsGenericTypeDefinition)
            foreach (Type parameter in owner.GetGenericArguments())
                Add(parameter);
        AddAttributes(owner.GetCustomAttributesData());
        foreach (FieldInfo field in owner.GetFields(all))
        {
            Add(field.FieldType);
            AddAttributes(field.GetCustomAttributesData());
        }
        foreach (PropertyInfo property in owner.GetProperties(all))
        {
            Add(property.PropertyType);
            foreach (ParameterInfo parameter in property.GetIndexParameters())
                Add(parameter.ParameterType);
            AddAttributes(property.GetCustomAttributesData());
        }
        foreach (EventInfo @event in owner.GetEvents(all))
            Add(@event.EventHandlerType);
        foreach (MethodBase method in owner.GetConstructors(all).Cast<MethodBase>().Concat(owner.GetMethods(all)))
        {
            if (method is MethodInfo info)
                Add(info.ReturnType);
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                Add(parameter.ParameterType);
                AddAttributes(parameter.GetCustomAttributesData());
            }
            if (method.IsGenericMethodDefinition)
                foreach (Type parameter in method.GetGenericArguments())
                    Add(parameter);
            AddAttributes(method.GetCustomAttributesData());
            ScanBody(method);
        }
        return found;
    }

    private static int Unresolved;

    [Fact]
    public void a12_the_portable_modules_reference_nothing_of_the_editor_or_the_wider_imaging_namespace()
    {
        Assembly core = typeof(IByteSource).Assembly;
        Type[] moduleTypes = [.. core.GetTypes().Where(InModule)];
        Assert.True(moduleTypes.Length > 40, $"only {moduleTypes.Length} module types found");

        var violations = new SortedSet<string>(StringComparer.Ordinal);
        var everything = new HashSet<Type>();
        foreach (Type type in moduleTypes)
        {
            foreach (Type referenced in ReferencedTypes(type))
            {
                everything.Add(referenced);
                if (IsForbiddenReference(referenced))
                    violations.Add($"{type.FullName} -> {referenced.FullName}");
            }
        }

        // Positive controls: the scan sees signatures (SizeI is in PixelFormat.PlaneSize's signature) and method bodies
        // (ImageLimitExceededException is only ever thrown, never part of a signature).
        Assert.Contains(typeof(SizeI), everything);
        Assert.Contains(typeof(ImageLimitExceededException), ReferencedTypes(typeof(DecodeLimits)));
        Assert.True(violations.Count == 0, $"{violations.Count} forbidden references:\n{string.Join("\n", violations.Take(40))}");
        Assert.True(Unresolved == 0, $"{Unresolved} IL tokens could not be resolved, so the scan has a blind spot");
    }

    // ---------------------------------------------------------------- resampling and colour layering

    // The modules that sit above the codec module and below the document model.
    internal static readonly string[] LayeredNamespaces = ["Darkraise.Imaging.Resampling", "Darkraise.Imaging.Color"];

    private static bool Within(string? ns, string root) =>
        ns == root || (ns is not null && ns.StartsWith(root + ".", StringComparison.Ordinal));

    private static string? LayerOf(Type type) => LayeredNamespaces.FirstOrDefault(root => Within(type.Namespace, root));

    // The namespaces a layered module may use whole: its own, Darkraise.IO, the codec module and Primitives. Every
    // other namespace of the framework is refused, the document model and the engine's runtime types with it.
    private static bool LayerMayUseNamespace(string layer, string? ns) =>
        !Within(ns, "Darkraise")
        || Within(ns, layer)
        || ns == "Darkraise.IO"
        || ns == "Darkraise.Imaging.Pixels"
        || Within(ns, "Darkraise.Imaging.Codecs")
        || ns == "Darkraise.Imaging.Primitives";

    private static Type TopLevel(Type type) => type.DeclaringType is { } outer ? TopLevel(outer) : type;

    private static bool LayerMayUse(Type owner, string layer, Type referenced)
    {
        if (LayerMayUseNamespace(layer, referenced.Namespace) || typeof(FileFormatException).IsAssignableFrom(referenced))
            return true;
        if (layer == "Darkraise.Imaging.Resampling")
            return referenced == typeof(Srgb) || referenced == typeof(SrgbTransfer);
        // The import policy of the colour module reports a discarded profile as an import warning.
        return (referenced == typeof(ImportWarning) || referenced == typeof(ImportWarningKind))
            && (TopLevel(owner) == typeof(ColorPolicies) || TopLevel(owner) == typeof(ImportColorDecision));
    }

    [Fact]
    public void The_colour_and_resampling_modules_keep_their_layer()
    {
        Assert.Contains("Darkraise.Imaging.Resampling", LayeredNamespaces);
        Assert.Contains("Darkraise.Imaging.Color", LayeredNamespaces);

        var violations = new SortedSet<string>(StringComparer.Ordinal);
        int colourTypes = 0;
        foreach (Type type in typeof(IByteSource).Assembly.GetTypes())
        {
            if (LayerOf(type) is { } layer)
            {
                if (layer == "Darkraise.Imaging.Color")
                    colourTypes++;
                foreach (Type referenced in ReferencedTypes(type))
                    if (!LayerMayUse(type, layer, referenced))
                        violations.Add($"{type.FullName} -> {referenced.FullName}");
            }
            else if (InModule(type))
            {
                foreach (Type referenced in ReferencedTypes(type))
                    if (LayerOf(referenced) is not null)
                        violations.Add($"{type.FullName} -> {referenced.FullName} (the codec module is below it)");
            }
        }

        // Positive controls: the scan sees the colour module, a reference a method body makes into the codec module
        // and one a signature makes.
        Assert.True(colourTypes > 30, $"only {colourTypes} colour types found");
        Assert.Contains(typeof(PixelConverter), ReferencedTypes(typeof(ColorConvertingSink)));
        Assert.Contains(typeof(DecodeLimits), ReferencedTypes(typeof(ColorProfileLimits)));

        // The rule refuses what the layering forbids.
        foreach (string layer in LayeredNamespaces)
        {
            foreach (
                string forbidden in new[] { "Documents", "Tiles", "Compositing", "History", "Formats", "Transforms", "Develop" }
            )
                Assert.False(LayerMayUseNamespace(layer, "Darkraise.Imaging." + forbidden), $"{layer} may use {forbidden}");
            Assert.False(LayerMayUse(typeof(ColorProfile), layer, typeof(EngineRuntime)));
            Assert.False(LayerMayUse(typeof(ColorProfile), layer, typeof(Document)));
            Assert.False(LayerMayUse(typeof(ColorProfile), layer, typeof(ImportWarning)));
        }
        Assert.False(LayerMayUseNamespace("Darkraise.Imaging.Color", "Darkraise.Imaging.Resampling"));
        Assert.False(LayerMayUseNamespace("Darkraise.Imaging.Resampling", "Darkraise.Imaging.Color"));
        Assert.False(LayerMayUse(typeof(ColorProfile), "Darkraise.Imaging.Resampling", typeof(ColorProfile)));
        Assert.True(LayerMayUse(typeof(ColorProfile), "Darkraise.Imaging.Resampling", typeof(Srgb)));
        Assert.True(LayerMayUse(typeof(ColorProfile), "Darkraise.Imaging.Resampling", typeof(SrgbTransfer)));

        Assert.True(violations.Count == 0, $"{violations.Count} forbidden references:\n{string.Join("\n", violations.Take(40))}");
        Assert.True(Unresolved == 0, $"{Unresolved} IL tokens could not be resolved, so the scan has a blind spot");
    }

    // ---------------------------------------------------------------- A13

    public static TheoryData<string> RemovedPublicNames() =>
        [
            "Darkraise.Imaging.Formats.IImageCodecPlugin",
            "Darkraise.Imaging.Formats.IImageCodecBackend",
            "Darkraise.Imaging.Formats.IRasterSink",
            "Darkraise.Imaging.Formats.SystemDecodeResult",
            "Darkraise.Imaging.Formats.MetadataCarry",
            "Darkraise.Imaging.Formats.FileFormat",
            "Darkraise.Imaging.Formats.CodecSource",
            "Darkraise.Imaging.Formats.ProbeResult",
            "Darkraise.Imaging.Formats.CodecDescriptor",
            "Darkraise.Imaging.Formats.StoreCodecStatus",
            "Darkraise.Imaging.Formats.PngImage",
            "Darkraise.Imaging.Formats.Rgba8Image",
            "Darkraise.Imaging.Formats.CodecRegistry",
            "Darkraise.Imaging.Formats.Gif.GifAnimationWriter",
            "Darkraise.Imaging.Formats.Gif.GifLoop",
            "Darkraise.Imaging.Formats.WebP.IWebPEncoder",
            "Darkraise.Imaging.Documents.DocumentMetadata.MetadataBlocks",
        ];

    [Theory]
    [MemberData(nameof(RemovedPublicNames))]
    public void a13_the_old_seam_type_is_absent_from_the_public_api(string fullName)
    {
        Assembly core = typeof(IByteSource).Assembly;
        var publicNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (Type type in core.GetExportedTypes())
        {
            string typeName = type.FullName!.Replace('+', '.');
            publicNames.Add(typeName);
            foreach (
                MemberInfo member in type.GetMembers(
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly
                )
            )
                publicNames.Add($"{typeName}.{member.Name}");
        }
        // A type of the same name in the old namespace is what must be gone; a type of that simple name elsewhere is not.
        Assert.DoesNotContain(fullName, publicNames);
    }

    [Fact]
    public void a13_the_name_matcher_sees_a_type_and_a_member_that_exist()
    {
        Assembly core = typeof(IByteSource).Assembly;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Type type in core.GetExportedTypes())
        {
            names.Add(type.FullName!.Replace('+', '.'));
            foreach (
                MemberInfo member in type.GetMembers(
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly
                )
            )
                names.Add($"{type.FullName.Replace('+', '.')}.{member.Name}");
        }
        Assert.Contains("Darkraise.Imaging.Codecs.CodecRegistry", names);
        Assert.Contains("Darkraise.Imaging.Documents.DocumentMetadata", names);
        Assert.Contains("Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault", names);
    }

    [Fact]
    public void a13_the_public_api_has_no_type_of_the_old_seam_in_any_namespace_of_that_name_family()
    {
        Assembly core = typeof(IByteSource).Assembly;
        Assert.DoesNotContain(
            core.GetTypes(),
            t =>
                t.Namespace is not null
                && (
                    t.Namespace == "Darkraise.Text.Epub"
                    || t.Namespace.StartsWith("Darkraise.Text.Epub.", StringComparison.Ordinal)
                )
        );
        Assert.DoesNotContain(
            core.GetExportedTypes(),
            t => t.Namespace == "Darkraise.Imaging.Formats" && t.Name is "CodecRegistry" or "FileFormat" or "PngImage"
        );
        Assert.False(
            Directory.Exists(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Text", "Epub")),
            "src/Darkraise/Text/Epub still exists"
        );
    }

    [Fact]
    public void a13_the_epub_types_live_under_documents_epub()
    {
        Assembly core = typeof(IByteSource).Assembly;
        string[] expected =
        [
            "EpubReader",
            "EpubWriter",
            "EpubBook",
            "EpubArchive",
            "EpubPackage",
            "EpubPackageProbe",
            "EpubPackageEditor",
            "EpubException",
        ];
        foreach (string name in expected)
            Assert.NotNull(core.GetType($"Darkraise.Documents.Epub.{name}"));
        Assert.True(Directory.Exists(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Documents", "Epub")));
        Assert.True(Directory.Exists(Path.Combine(RepositoryRoot(), "tests", "Darkraise.Tests", "Documents", "Epub")));
    }

    // ---------------------------------------------------------------- A14 (portable half)

    private static EngineRuntime EngineWithHostCodec(out FixtureWebPCodec host)
    {
        host = new FixtureWebPCodec();
        return TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = CodecRegistry.CreateDefault().ToBuilder().Add(host, CodecPriority.Default + 1).Build(),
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

    private static readonly uint[] Palette4 = [0xFF0000FF, 0xFF00FF00, 0xFFFF0000, 0xFFFFFFFF];

    private static byte[] FourColourBgra(int width, int height)
    {
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            BinaryPrimitives.WriteUInt32LittleEndian(bgra.AsSpan(((y * width) + x) * 4), Palette4[(x + y) % 4]);
        return bgra;
    }

    private static byte[] BgraToRgbaSamples(byte[] bgra) => [.. bgra.Chunk(4).SelectMany(p => new[] { p[2], p[1], p[0], p[3] })];

    private static async Task<DocumentRevision> OpenFileAsync(EngineRuntime engine, string extension, byte[] file)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-a14-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, file, Ct);
        try
        {
            return (await engine.Documents.OpenAsync(path, ct: Ct)).Document.CurrentRevision;
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task a14_the_editor_opens_png_bmp_and_a_host_codecs_format_through_the_registry()
    {
        await using var engine = EngineWithHostCodec(out _);
        const int width = 8;
        const int height = 5;
        byte[] bgra = FourColourBgra(width, height);

        byte[] png = PngFixture.Encode(width, height, 8, 6, false, [.. BgraToRgbaSamples(bgra).Select(b => (int)b)]);
        DocumentRevision fromPng = await OpenFileAsync(engine, ".png", png);
        Assert.Equal(new SizeI(width, height), fromPng.CanvasSize);
        Assert.Equal(bgra, ReadSurface(fromPng));

        byte[] bmp = BmpFixture.Build(
            40,
            width,
            height,
            24,
            0,
            BmpFixture.Rows(width, height, 24, (x, y) => Palette4[(x + y) % 4] & 0xFFFFFF)
        );
        DocumentRevision fromBmp = await OpenFileAsync(engine, ".bmp", bmp);
        Assert.Equal(new SizeI(width, height), fromBmp.CanvasSize);
        Assert.Equal(bgra, ReadSurface(fromBmp));

        byte[] webp = FixtureWebP.Encode(bgra, new SizeI(width, height));
        DocumentRevision fromHost = await OpenFileAsync(engine, ".webp", webp);
        Assert.Equal(new SizeI(width, height), fromHost.CanvasSize);
        Assert.Equal(bgra, ReadSurface(fromHost));
    }

    private static ExportSettings Settings(string format, FormatOptions options) =>
        new(format, options, Resize: null, MetadataPolicy.StripAll, ExportColorMode.KeepWorkingProfile);

    [Fact]
    public async Task a14_the_editor_exports_png_gif_and_a_host_webp_through_the_registry()
    {
        await using var engine = EngineWithHostCodec(out FixtureWebPCodec host);
        const int width = 8;
        const int height = 5;
        byte[] bgra = FourColourBgra(width, height);
        byte[] png = PngFixture.Encode(width, height, 8, 6, false, [.. BgraToRgbaSamples(bgra).Select(b => (int)b)]);
        string source = Path.Combine(Path.GetTempPath(), $"darkraise-a14-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(source, png, Ct);
        var opened = await engine.Documents.OpenAsync(source, ct: Ct);
        File.Delete(source);
        using var pin = opened.Document.PinForComposite();

        string Target(string extension) => Path.Combine(Path.GetTempPath(), $"darkraise-a14-{Guid.NewGuid():N}{extension}");
        string pngPath = Target(".png"),
            gifPath = Target(".gif"),
            webpPath = Target(".webp");
        try
        {
            await engine.Export.ExportAsync(
                pin.Revision,
                pngPath,
                Settings("png", new PngOptions(PixelDepthOption.Bpc8, Alpha: true)),
                null,
                Ct
            );
            await engine.Export.ExportAsync(pin.Revision, gifPath, Settings("gif", new GifOptions(Dither: false)), null, Ct);
            await engine.Export.ExportAsync(
                pin.Revision,
                webpPath,
                Settings("webp", new WebPOptions(Lossless: true, Quality: 77)),
                null,
                Ct
            );

            CodecRegistry registry = engine.Codecs;
            using PixelBuffer fromPng = Decode(registry, await File.ReadAllBytesAsync(pngPath, Ct), PixelFormat.Bgra8);
            Assert.Equal(bgra, RowBytes(fromPng));

            GifTestImage gif = GifTestReader.Read(await File.ReadAllBytesAsync(gifPath, Ct));
            Assert.Equal(new SizeI(width, height), gif.Size);
            Assert.Equal(bgra, Assert.Single(gif.Frames).BgraStraight);

            using PixelBuffer fromWebp = Decode(registry, await File.ReadAllBytesAsync(webpPath, Ct), PixelFormat.Bgra8);
            Assert.Equal(bgra, RowBytes(fromWebp));
            Assert.Contains((true, 77), host.Calls);
        }
        finally
        {
            foreach (string path in new[] { pngPath, gifPath, webpPath })
                File.Delete(path);
        }
    }

    // ---------------------------------------------------------------- A15

    public static TheoryData<string, int, int, int> WellKnownFormats() =>
        new()
        {
            { nameof(PixelFormat.Gray8), 1, 1, 1 },
            { nameof(PixelFormat.Gray16), 1, 2, 1 },
            { nameof(PixelFormat.GrayAlpha8), 2, 1, 1 },
            { nameof(PixelFormat.GrayAlpha16), 2, 2, 1 },
            { nameof(PixelFormat.Rgb8), 3, 1, 1 },
            { nameof(PixelFormat.Rgb16), 3, 2, 1 },
            { nameof(PixelFormat.Rgba8), 4, 1, 1 },
            { nameof(PixelFormat.Rgba16), 4, 2, 1 },
            { nameof(PixelFormat.Bgra8), 4, 1, 1 },
            { nameof(PixelFormat.Bgra16), 4, 2, 1 },
            { nameof(PixelFormat.RgbaHalf), 4, 2, 1 },
            { nameof(PixelFormat.RgbaFloat), 4, 4, 1 },
            { nameof(PixelFormat.Cmyk8), 4, 1, 1 },
            { nameof(PixelFormat.Cmyk16), 4, 2, 1 },
            { nameof(PixelFormat.YCbCr444Planar8), 3, 1, 3 },
            { nameof(PixelFormat.YCbCr422Planar8), 3, 1, 3 },
            { nameof(PixelFormat.YCbCr420Planar8), 3, 1, 3 },
        };

    private static PixelFormat Named(string name) =>
        (PixelFormat)typeof(PixelFormat).GetField(name, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    [Theory]
    [MemberData(nameof(WellKnownFormats))]
    public void a15_well_known_formats_report_channels_planes_sizes_and_strides(
        string name,
        int channels,
        int sampleBytes,
        int planes
    )
    {
        PixelFormat format = Named(name);
        Assert.Equal(channels, format.ChannelCount);
        Assert.Equal(planes, format.PlaneCount);

        foreach (var (w, h) in new[] { (1, 1), (5, 7), (6, 4), (7, 1), (1, 9), (13, 11) })
        {
            for (int plane = 0; plane < planes; plane++)
            {
                int planeWidth = w;
                int planeHeight = h;
                if (plane > 0 && name.Contains("422", StringComparison.Ordinal))
                    planeWidth = (w + 1) / 2;
                if (plane > 0 && name.Contains("420", StringComparison.Ordinal))
                {
                    planeWidth = (w + 1) / 2;
                    planeHeight = (h + 1) / 2;
                }
                int bytesPerPixel = planes == 1 ? channels * sampleBytes : sampleBytes;
                Assert.Equal(new SizeI(planeWidth, planeHeight), format.PlaneSize(plane, w, h));
                Assert.Equal(bytesPerPixel, format.BytesPerPixel(plane));
                Assert.Equal(planeWidth * bytesPerPixel, format.MinStride(plane, w));
            }
        }
    }

    [Fact]
    public void a15_meaningless_or_unsupported_combinations_throw_argument_exception()
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new PixelFormat(ColorModel.Gray, SampleType.UInt8, channelOrder: ChannelOrder.Rgb)
        );
        Assert.ThrowsAny<ArgumentException>(() =>
            new PixelFormat(ColorModel.Gray, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Bgr)
        );
        Assert.ThrowsAny<ArgumentException>(() =>
            new PixelFormat(ColorModel.Cmyk, SampleType.UInt8, channelOrder: ChannelOrder.Rgb)
        );
        Assert.ThrowsAny<ArgumentException>(() =>
            new PixelFormat(ColorModel.Rgb, SampleType.UInt8, subsampling: ChromaSubsampling.Y420, channelOrder: ChannelOrder.Rgb)
        );
        Assert.ThrowsAny<ArgumentException>(() =>
            new PixelFormat(ColorModel.YCbCr, SampleType.UInt8, subsampling: ChromaSubsampling.Y422)
        );
        Assert.ThrowsAny<ArgumentException>(() =>
            new PixelFormat(
                ColorModel.YCbCr,
                SampleType.UInt8,
                AlphaMode.Straight,
                layout: PixelLayout.Planar,
                subsampling: ChromaSubsampling.Y420
            )
        );
        Assert.ThrowsAny<ArgumentException>(() =>
            new PixelFormat(
                ColorModel.YCbCr,
                SampleType.UInt8,
                AlphaMode.Premultiplied,
                layout: PixelLayout.Planar,
                subsampling: ChromaSubsampling.Y444
            )
        );
        Assert.ThrowsAny<ArgumentException>(() => new PixelFormat(ColorModel.Rgb, SampleType.UInt8));
        Assert.ThrowsAny<ArgumentException>(() =>
            new PixelFormat(ColorModel.Gray, SampleType.UInt8, AlphaMode.Straight, alphaFirst: true)
        );

        // The legal neighbours of each refusal still construct.
        _ = new PixelFormat(ColorModel.Rgb, SampleType.UInt16, AlphaMode.Premultiplied, ChannelOrder.Bgr, alphaFirst: true);
        _ = new PixelFormat(ColorModel.Cmyk, SampleType.UInt8, inverted: true);
        _ = new PixelFormat(ColorModel.YCbCr, SampleType.UInt8, layout: PixelLayout.Planar, subsampling: ChromaSubsampling.Y420);
    }

    // ---------------------------------------------------------------- A16

    private static readonly PixelFormat[] ConvertibleSources =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    private static readonly PixelFormat[] ConvertibleTargets =
    [
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
    ];

    private static uint Sample(ReadOnlySpan<byte> row, bool wide, int index) =>
        wide ? BinaryPrimitives.ReadUInt16LittleEndian(row[(index * 2)..]) : row[index];

    private static (uint R, uint G, uint B, uint A) ReadPixelValue(PixelFormat format, ReadOnlySpan<byte> row, int x)
    {
        bool wide = format.SampleType == SampleType.UInt16;
        int channels = format.ChannelCount;
        uint max = wide ? 65535u : 255u;
        if (format.ColorModel == ColorModel.Gray)
        {
            uint g = Sample(row, wide, (x * channels) + 0);
            return (g, g, g, channels == 2 ? Sample(row, wide, (x * channels) + 1) : max);
        }
        bool bgr = format.ChannelOrder == ChannelOrder.Bgr;
        int at = x * channels;
        return (
            Sample(row, wide, at + (bgr ? 2 : 0)),
            Sample(row, wide, at + 1),
            Sample(row, wide, at + (bgr ? 0 : 2)),
            channels == 4 ? Sample(row, wide, at + 3) : max
        );
    }

    [Fact]
    public void a16_every_supported_pair_converts_bit_exactly()
    {
        var failures = new List<string>();
        foreach (PixelFormat from in ConvertibleSources)
        foreach (PixelFormat to in ConvertibleTargets)
        {
            bool wideFrom = from.SampleType == SampleType.UInt16;
            int width = wideFrom ? 65_536 : 256;
            int rows = 2;
            int fromBits = wideFrom ? 16 : 8;
            int toBits = to.SampleType == SampleType.UInt16 ? 16 : 8;
            int fromBytes = from.BytesPerPixel(0);
            int toBytes = to.BytesPerPixel(0);
            int sourceStride = (width * fromBytes) + 3;
            int destinationStride = (width * toBytes) + 5;
            var source = new byte[sourceStride * rows];
            var destination = new byte[destinationStride * rows];
            for (int r = 0; r < rows; r++)
            for (int x = 0; x < width; x++)
            for (int c = 0; c < from.ChannelCount; c++)
            {
                uint value = (uint)((x + (c * (width / 4)) + (r * 7)) % (wideFrom ? 65536 : 256));
                int at = (r * sourceStride) + (((x * from.ChannelCount) + c) * (wideFrom ? 2 : 1));
                if (wideFrom)
                    BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(at), (ushort)value);
                else
                    source[at] = (byte)value;
            }

            PixelConverter.ConvertRows(from, source, sourceStride, to, destination, destinationStride, width, rows);

            for (int r = 0; r < rows && failures.Count < 30; r++)
            for (int x = 0; x < width; x++)
            {
                var (red, green, blue, alpha) = ReadPixelValue(from, source.AsSpan(r * sourceStride, width * fromBytes), x);
                uint[] expected =
                    to.ChannelOrder == ChannelOrder.Bgr
                        ?
                        [
                            Scale(blue, fromBits, toBits),
                            Scale(green, fromBits, toBits),
                            Scale(red, fromBits, toBits),
                            Scale(alpha, fromBits, toBits),
                        ]
                        :
                        [
                            Scale(red, fromBits, toBits),
                            Scale(green, fromBits, toBits),
                            Scale(blue, fromBits, toBits),
                            Scale(alpha, fromBits, toBits),
                        ];
                uint[] actual = ReadChannels(destination.AsSpan(r * destinationStride, width * toBytes), to, x);
                if (!actual.SequenceEqual(expected))
                {
                    failures.Add(
                        $"{from} -> {to} row {r} x {x}: got [{string.Join(",", actual)}], expected [{string.Join(",", expected)}]"
                    );
                    break;
                }
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static uint[] ReadChannels(ReadOnlySpan<byte> row, PixelFormat format, int x)
    {
        bool wide = format.SampleType == SampleType.UInt16;
        int channels = format.ChannelCount;
        var values = new uint[channels];
        for (int c = 0; c < channels; c++)
            values[c] = wide
                ? BinaryPrimitives.ReadUInt16LittleEndian(row[(((x * channels) + c) * 2)..])
                : row[(x * channels) + c];
        return values;
    }

    public static TheoryData<string, string> UnsupportedPairs() =>
        new()
        {
            { nameof(PixelFormat.YCbCr420Planar8), nameof(PixelFormat.Rgba8) },
            { nameof(PixelFormat.Rgba8), nameof(PixelFormat.Cmyk8) },
        };

    [Theory]
    [MemberData(nameof(UnsupportedPairs))]
    public void a16_every_other_pair_throws_not_supported_naming_both_formats(string fromName, string toName)
    {
        PixelFormat from = Named(fromName);
        PixelFormat to = Named(toName);
        var source = new byte[64];
        var destination = new byte[64];

        var thrown = Assert.Throws<NotSupportedException>(() =>
            PixelConverter.ConvertRows(from, source, 32, to, destination, 32, 1, 1)
        );
        Assert.Contains(from.ToString(), thrown.Message, StringComparison.Ordinal);
        Assert.Contains(to.ToString(), thrown.Message, StringComparison.Ordinal);
        Assert.Contains(fromName, thrown.Message, StringComparison.Ordinal);
        Assert.Contains(toName, thrown.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- A17

    [Fact]
    public void a17_the_core_assembly_is_portable_and_its_project_builds_with_the_aot_analyzers_as_errors()
    {
        Assembly core = typeof(IByteSource).Assembly;
        const BindingFlags every =
            BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;
        string[] pinvokes =
        [
            .. core.GetTypes()
                .SelectMany(t => t.GetMethods(every).Select(m => (t, m)))
                .Where(p => (p.m.Attributes & MethodAttributes.PinvokeImpl) != 0)
                .Select(p => $"{p.t.FullName}.{p.m.Name}"),
        ];
        Assert.Empty(pinvokes);

        XDocument project = XDocument.Load(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Darkraise.csproj"));
        string? Property(string name) => project.Descendants(name).Select(e => e.Value.Trim()).FirstOrDefault();
        Assert.Equal("true", Property("IsAotCompatible"));
        Assert.Equal("true", Property("TreatWarningsAsErrors"));
        string noWarn = string.Join(';', project.Descendants("NoWarn").Select(e => e.Value));
        Assert.DoesNotContain("IL2", noWarn, StringComparison.Ordinal);
        Assert.DoesNotContain("IL3", noWarn, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- A18

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static string TypeId(Type type) =>
        type.IsNested ? TypeId(type.DeclaringType!) + "." + type.Name : type.Namespace + "." + type.Name;

    private static string ParameterId(Type type)
    {
        if (type.IsByRef)
            return ParameterId(type.GetElementType()!) + "@";
        if (type.IsPointer)
            return ParameterId(type.GetElementType()!) + "*";
        if (type.IsArray)
        {
            string element = ParameterId(type.GetElementType()!);
            int rank = type.GetArrayRank();
            return rank == 1 ? element + "[]" : $"{element}[{string.Join(",", Enumerable.Repeat("0:", rank))}]";
        }
        if (type.IsGenericParameter)
            return (type.DeclaringMethod is not null ? "``" : "`") + type.GenericParameterPosition;
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            Type definition = type.GetGenericTypeDefinition();
            string id = TypeId(definition);
            int tick = id.LastIndexOf('`');
            int own = int.Parse(id[(tick + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            Type[] arguments = type.GetGenericArguments();
            return $"{id[..tick]}{{{string.Join(",", arguments[^own..].Select(ParameterId))}}}";
        }
        return TypeId(type);
    }

    private static string Parameters(IEnumerable<ParameterInfo> parameters)
    {
        string[] ids = [.. parameters.Select(p => ParameterId(p.ParameterType))];
        return ids.Length == 0 ? "" : $"({string.Join(",", ids)})";
    }

    private static bool Visible(MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

    private static bool Generated(MemberInfo member) =>
        member
            .GetCustomAttributesData()
            .Any(a => a.AttributeType == typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute));

    private static IEnumerable<string> DocumentableIds(Type type)
    {
        const BindingFlags all =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.DeclaredOnly;
        string typeId = TypeId(type);
        yield return "T:" + typeId;
        if (typeof(Delegate).IsAssignableFrom(type))
            yield break;
        var accessors = new HashSet<MethodBase>();
        foreach (PropertyInfo property in type.GetProperties(all))
        {
            MethodInfo[] methods = [.. property.GetAccessors(nonPublic: true)];
            accessors.UnionWith(methods);
            if (!methods.Any(Visible) || Generated(property))
                continue;
            yield return $"P:{typeId}.{property.Name}{Parameters(property.GetIndexParameters())}";
        }
        foreach (EventInfo @event in type.GetEvents(all))
        {
            MethodInfo?[] methods = [@event.AddMethod, @event.RemoveMethod];
            foreach (MethodInfo? method in methods)
                if (method is not null)
                    accessors.Add(method);
            if (methods.Any(m => m is not null && Visible(m)))
                yield return $"E:{typeId}.{@event.Name}";
        }
        foreach (FieldInfo field in type.GetFields(all))
            if ((field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly) && !field.IsSpecialName && !Generated(field))
                yield return $"F:{typeId}.{field.Name}";
        foreach (ConstructorInfo constructor in type.GetConstructors(all))
            if (Visible(constructor) && !constructor.IsStatic && !Generated(constructor))
                yield return $"M:{typeId}.#ctor{Parameters(constructor.GetParameters())}";
        foreach (MethodInfo method in type.GetMethods(all))
        {
            if (!Visible(method) || accessors.Contains(method) || Generated(method))
                continue;
            if (method.IsSpecialName && !method.Name.StartsWith("op_", StringComparison.Ordinal))
                continue;
            string arity = method.IsGenericMethodDefinition ? $"``{method.GetGenericArguments().Length}" : "";
            string suffix = method.Name is "op_Implicit" or "op_Explicit" ? "~" + ParameterId(method.ReturnType) : "";
            yield return $"M:{typeId}.{method.Name}{arity}{Parameters(method.GetParameters())}{suffix}";
        }
    }

    [Fact]
    public void a18_every_public_codec_type_and_member_has_a_summary_or_inheritdoc_in_the_xml()
    {
        Assembly core = typeof(IByteSource).Assembly;
        string? xmlPath = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Darkraise.xml"),
            Path.Combine(RepositoryRoot(), "src", "Darkraise", "bin", "Release", "net10.0", "Darkraise.xml"),
            Path.Combine(RepositoryRoot(), "src", "Darkraise", "bin", "Debug", "net10.0", "Darkraise.xml"),
        }.FirstOrDefault(File.Exists);
        Assert.NotNull(xmlPath);

        var documented = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement member in XDocument.Load(xmlPath).Root!.Element("members")!.Elements("member"))
        {
            bool hasSummary = member.Element("summary") is { } summary && !string.IsNullOrWhiteSpace(summary.Value);
            if (hasSummary || member.Element("inheritdoc") is not null)
                documented.Add((string)member.Attribute("name")!);
        }

        Type[] publicTypes = [.. core.GetExportedTypes().Where(InModule)];
        Assert.True(publicTypes.Length > 30);
        var missing = new List<string>();
        int checkedIds = 0;
        foreach (Type type in publicTypes.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            foreach (string id in DocumentableIds(type))
            {
                checkedIds++;
                if (!documented.Contains(id))
                    missing.Add(id);
            }
        }
        Assert.True(
            missing.Count == 0,
            $"{missing.Count} of {checkedIds} public entries lack a summary or inheritdoc:\n{string.Join("\n", missing.Take(60))}"
        );
        Assert.True(checkedIds > 100, $"only {checkedIds} documentable entries were found");
    }

    [Fact]
    public async Task a18_the_readme_codecs_sample_equals_the_marked_test_region_and_that_method_runs()
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Imaging", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Codecs");
        Assert.True(section >= 0, "the Imaging README has no '## Codecs' section");
        int nextSection = Array.FindIndex(readme, section + 1, line => line.StartsWith("## ", StringComparison.Ordinal));
        if (nextSection < 0)
            nextSection = readme.Length;
        int[] fences =
        [
            .. Enumerable
                .Range(section, nextSection - section)
                .Where(i => readme[i].TrimStart().StartsWith("```", StringComparison.Ordinal)),
        ];
        Assert.True(
            fences.Length == 2,
            $"the Codecs section holds {fences.Length / 2.0} fenced blocks; the spec calls for one sample"
        );
        string[] sample = [.. readme[(fences[0] + 1)..fences[1]].Select(line => line.Trim())];

        string marker = "// README:" + "codecs";
        string endMarker = "// README:" + "end";
        string[] sources =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(root, "tests", "Darkraise.Tests"), "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")),
        ];
        var hits = new List<(string Path, string[] Lines, int Line)>();
        foreach (string path in sources)
        {
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Trim() == marker)
                    hits.Add((path, lines, i));
        }
        Assert.True(hits.Count == 1, $"expected one test method marked '{marker}', found {hits.Count}");
        var (file, source, start) = hits[0];

        // The region runs from the marker to the end marker when there is one, else to the end of the method.
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == endMarker);
        if (end < 0)
        {
            int indent = source[start].Length - source[start].TrimStart().Length;
            end = Array.FindIndex(
                source,
                start + 1,
                line => line.Trim() == "}" && line.Length - line.TrimStart().Length == indent - 4
            );
        }
        Assert.True(end > start);
        string[] region = [.. source[(start + 1)..end].Select(line => line.Trim())];
        Assert.Equal(region, sample);

        // The marked method runs: find its name and class from the source, then invoke it.
        int methodLine = Array.FindLastIndex(
            source,
            start,
            line => System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*public\s+(async\s+)?(void|Task)\s+\w+\(")
        );
        Assert.True(methodLine >= 0);
        string methodName = System.Text.RegularExpressions.Regex.Match(source[methodLine], @"(\w+)\(").Groups[1].Value;
        int classLine = Array.FindLastIndex(
            source,
            methodLine,
            line => System.Text.RegularExpressions.Regex.IsMatch(line, @"\bclass\s+\w+")
        );
        string className = System.Text.RegularExpressions.Regex.Match(source[classLine], @"\bclass\s+(\w+)").Groups[1].Value;
        Type host = typeof(CodecArchitectureAcceptanceTests)
            .Assembly.GetTypes()
            .Concat(typeof(EngineSmokeTests).Assembly.GetTypes())
            .Single(t => t.Name == className);
        MethodInfo method = host.GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance)!;
        Assert.Empty(method.GetParameters());
        object instance = Activator.CreateInstance(host)!;
        object? result = method.Invoke(instance, null);
        if (result is Task task)
            await task;
        Assert.True(File.Exists(file));
    }

    // ---------------------------------------------------------------- A19 (portable half)

    // A little-endian baseline TIFF, 4x3, 8-bit gray, uncompressed; extra IFD entries are inserted in tag order.
    private static byte[] Tiff(string? make, bool dngVersion)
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

        int ifdSize = 2 + (entries.Count * 12) + 4;
        uint makeOffset = (uint)(8 + ifdSize);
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

    public static TheoryData<string, string, bool> RawFiles() =>
        new()
        {
            { ".cr2", "Canon", false },
            { ".nef", "NIKON CORPORATION", false },
            { ".dng", "Adobe", true },
        };

    [Theory]
    [MemberData(nameof(RawFiles))]
    public async Task a19_camera_raw_files_still_raise_needs_develop_on_open_and_place(string extension, string make, bool dng)
    {
        await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-a19-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, Tiff(make, dng), Ct);
        try
        {
            var open = await Assert.ThrowsAsync<NeedsDevelopException>(() => engine.Documents.OpenAsync(path, ct: Ct));
            Assert.Equal(path, open.Path);
            var place = await Assert.ThrowsAsync<NeedsDevelopException>(() =>
                engine.Documents.PlacedSources.LoadAsync(path, null, Ct)
            );
            Assert.Equal(path, place.Path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task a19_a_tiff_without_a_make_tag_renamed_nef_goes_to_the_registry_as_tiff()
    {
        await using var engine = TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = CodecRegistry.CreateDefault(),
            }
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-a19-{Guid.NewGuid():N}.nef");
        await File.WriteAllBytesAsync(path, Tiff(make: null, dngVersion: false), Ct);
        try
        {
            // The registry's TIFF codec reads it.
            var open = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Equal(new SizeI(4, 3), open.Document.CurrentRevision.CanvasSize);
            using var place = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
            Assert.Equal(new SizeI(4, 3), place.Surface.Size);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---------------------------------------------------------------- A20

    private const string LegacyPresets = """
        {"presets":[
          {"name":"Web JPEG","settings":{"format":"Jpeg","options":{"kind":"jpeg","quality":85,"subsampling":"Y420"},
            "resize":{"axis":"LongEdge","value":2048,"filter":"Bicubic"},"metadata":"StripAll","colorMode":"ConvertToSRgb"}},
          {"name":"Archive PNG","settings":{"format":"Png","options":{"kind":"png","depth":"Bpc16","alpha":true},
            "metadata":"Preserve","colorMode":"KeepWorkingProfile"}},
          {"name":"Print TIFF","settings":{"format":"Tiff","options":{"kind":"tiff","compression":"Lzw","depth":"Bpc8"},
            "metadata":"Preserve","colorMode":"KeepWorkingProfile"}},
          {"name":"Modern WebP","settings":{"format":"WebP","options":{"kind":"webp","lossless":false,"quality":80},
            "metadata":"StripAll","colorMode":"ConvertToSRgb"}},
          {"name":"Animated GIF","settings":{"format":"Gif","options":{"kind":"gif","dither":true},
            "metadata":"StripAll","colorMode":"ConvertToSRgb"}}
        ]}
        """;

    [Fact]
    public void a20_a_preset_file_written_with_enum_names_loads_every_preset_and_saves_them_all_back()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-a20-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "export-presets.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, LegacyPresets);
            var store = new ExportPresetStore(path);

            var loaded = store.Load();

            Assert.Equal(
                ["Web JPEG", "Archive PNG", "Print TIFF", "Modern WebP", "Animated GIF"],
                loaded.Select(p => p.Name).ToArray()
            );
            Assert.Equal(["jpeg", "png", "tiff", "webp", "gif"], loaded.Select(p => p.Settings.Format).ToArray());
            Assert.Equal(new JpegOptions(85, ChromaSubsampling.Y420), loaded[0].Settings.Options);
            Assert.Equal(new PngOptions(PixelDepthOption.Bpc16, true), loaded[1].Settings.Options);
            Assert.Equal(new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8), loaded[2].Settings.Options);
            Assert.Equal(new WebPOptions(false, 80), loaded[3].Settings.Options);
            Assert.Equal(new GifOptions(true), loaded[4].Settings.Options);
            Assert.Equal(
                new ResizeOnExport(ResizeAxis.LongEdge, 2048, Darkraise.Imaging.Resampling.ResampleFilter.Bicubic),
                loaded[0].Settings.Resize
            );

            File.Delete(path);
            store.Save(loaded);

            using var written = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.Equal(5, written.RootElement.GetProperty("presets").GetArrayLength());
            var reloaded = new ExportPresetStore(path).Load();
            Assert.Equal(loaded.AsEnumerable(), reloaded.AsEnumerable());
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    // ---------------------------------------------------------------- A21

    public static TheoryData<string> FaultingMembers() => ["Sniff", "Identify", "Decode", "Encode"];

    private static void Invoke(CodecRegistry registry, string member)
    {
        switch (member)
        {
            case "Sniff":
                registry.Detect(FakeSource());
                break;
            case "Identify":
                registry.Identify(FakeSource(), cancellationToken: Ct);
                break;
            case "Decode":
                using (PixelBuffer decoded = registry.DecodeToBuffer(FakeSource(), cancellationToken: Ct))
                    _ = decoded.Width;
                break;
            default:
                using (var frame = PixelBuffer.Allocate(1, 1, PixelFormat.Bgra8))
                    registry.Encode("fake", [new EncodeFrame(frame)], new MemoryStream(), new EncoderOptions(), Ct);
                break;
        }
    }

    private static CodecRegistry Faulting(string member, Exception exception) =>
        new CodecRegistryBuilder().Add(new FakeCodec("fake", "F") { Fault = m => m == member ? exception : null }).Build();

    [Theory]
    [MemberData(nameof(FaultingMembers))]
    public void a21_an_unexpected_exception_reaches_the_caller_as_a_codec_fault_with_the_original_inside(string member)
    {
        Exception[] unexpected =
        [
            new InvalidOperationException("boom"),
#pragma warning disable CA2201
            new NullReferenceException("null"),
#pragma warning restore CA2201
            new ArgumentException("arg"),
            new NotSupportedException("nope"),
            new InvalidCastException("cast"),
            new KeyNotFoundException("key"),
            new FormatException("format"),
            new DivideByZeroException("zero"),
            new InvalidDataException("data"),
            new TimeoutException("slow"),
        ];
        foreach (Exception original in unexpected)
        {
            var fault = Assert.Throws<CodecFaultException>(() => Invoke(Faulting(member, original), member));
            Assert.Equal("fake", fault.FormatId);
            Assert.Contains("fake", fault.Message, StringComparison.Ordinal);
            Assert.Same(original, fault.InnerException);
        }
    }

    [Theory]
    [MemberData(nameof(FaultingMembers))]
    public void a21_the_four_excepted_families_pass_through_unwrapped(string member)
    {
        Exception[] passThrough =
        [
            new OperationCanceledException("cancelled"),
            new TaskCanceledException("task cancelled"),
            new MalformedFileException("malformed"),
            new ImageLimitExceededException("limit"),
            new FileFormatException("format"),
            new UnsupportedFormatVersionException(5, 1),
            new IOException("io"),
            new FileNotFoundException("missing"),
            new EndOfStreamException("end"),
#pragma warning disable CA2201
            new OutOfMemoryException("memory"),
#pragma warning restore CA2201
        ];
        foreach (Exception original in passThrough)
        {
            Exception? caught = Record.Exception(() => Invoke(Faulting(member, original), member));
            Assert.Same(original, caught);
        }
    }

    // ---------------------------------------------------------------- A22

    [Fact]
    public void a22_a_hint_only_codec_is_detected_for_its_extension_and_never_ahead_of_a_content_match()
    {
        byte[] unclaimed = [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07];
        var tga = new FakeCodec("tga", "T") { SniffOverride = _ => false, HintAccepts = extension => extension == ".tga" };
        CodecRegistry registry = new CodecRegistryBuilder().Add(tga).Add(new PngCodec()).Add(new BmpCodec()).Build();

        Assert.Null(registry.Detect(ByteSource.FromMemory(unclaimed)));
        Assert.Equal("tga", registry.Detect(ByteSource.FromMemory(unclaimed), ".tga")?.Id);
        Assert.Null(registry.Detect(ByteSource.FromMemory(unclaimed), ".png"));
        Assert.Null(registry.Detect(ByteSource.FromMemory(unclaimed), ".targa"));
        Assert.Null(registry.Detect(ByteSource.FromMemory(unclaimed), ".jpg"));

        // Bytes another codec's Sniff matches stay that codec's, even at a higher priority and with the .tga hint.
        var eager = new FakeCodec("tga", "T") { SniffOverride = _ => false, HintAccepts = _ => true };
        CodecRegistry eagerRegistry = new CodecRegistryBuilder().Add(eager, 100).Add(new PngCodec()).Add(new BmpCodec()).Build();
        byte[] png = PngCases()[0].File;
        Assert.Equal("png", eagerRegistry.Detect(ByteSource.FromMemory(png), ".tga")?.Id);
        Assert.Equal("bmp", eagerRegistry.Detect(ByteSource.FromMemory(BmpCases()[0].File), ".tga")?.Id);
        Assert.Equal("png", registry.Detect(ByteSource.FromMemory(png), ".tga")?.Id);
    }
}
