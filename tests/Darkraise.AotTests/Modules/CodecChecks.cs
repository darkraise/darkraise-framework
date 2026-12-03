using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Bits;
using Darkraise.IO.Compression;

namespace Darkraise.AotTests.Modules;

internal static class CodecChecks
{
    private const int Width = 37;
    private const int Height = 23;
    private static readonly RectI Region = new(5, 3, 17, 11);

    internal static IReadOnlyList<Type> Codecs { get; } =
    [typeof(PngCodec), typeof(BmpCodec), typeof(GifCodec), typeof(JpegCodec)];

    private static readonly (string Name, PixelFormat Format)[] PngFormats =
    [
        ("Gray8", PixelFormat.Gray8),
        ("Gray16", PixelFormat.Gray16),
        ("GrayAlpha8", PixelFormat.GrayAlpha8),
        ("GrayAlpha16", PixelFormat.GrayAlpha16),
        ("Rgb8", PixelFormat.Rgb8),
        ("Rgb16", PixelFormat.Rgb16),
        ("Rgba8", PixelFormat.Rgba8),
        ("Rgba16", PixelFormat.Rgba16),
        ("Bgra8", PixelFormat.Bgra8),
        ("Bgra16", PixelFormat.Bgra16),
    ];

    internal static void Register(List<Check> checks)
    {
        foreach ((string name, PixelFormat format) in PngFormats)
        {
            checks.Add(
                new(
                    "Imaging/Codecs/Png",
                    $"{name} round-trips",
                    c =>
                    {
                        using PixelBuffer source = SeededBuffer(c, format, seed: 10);
                        RoundTrip(c, source, _ => { });
                    }
                )
            );
        }

        checks.Add(new("Imaging/Codecs/Png", "APNG frames decode composited", ApngFrames));
        checks.Add(new("Imaging/Codecs/Png", "automatic encode writes a palette", AutomaticPalette));
        checks.Add(new("Imaging/Codecs/Png", "PNG encode hashes match the corpus", EncodeHashes));
        checks.Add(new("Imaging/Codecs/Bmp", "24-bit file decodes", c => Bmp(c, bitsPerPixel: 24)));
        checks.Add(new("Imaging/Codecs/Bmp", "32-bit BI_BITFIELDS file decodes", c => Bmp(c, bitsPerPixel: 32)));
        checks.Add(new("Imaging/Codecs/Gif", "opaque palette image encodes", Gif));
        checks.Add(new("Imaging/Codecs/Jpeg", "baseline header identifies", JpegIdentify));
        checks.Add(
            new(
                "Imaging/Codecs/Jpeg",
                "baseline decode matches its checksum",
                c => JpegDecode(c, JpegEncoded(false), 0x05A2FDCBu)
            )
        );
        checks.Add(
            new(
                "Imaging/Codecs/Jpeg",
                "progressive decode matches its checksum",
                c => JpegDecode(c, JpegEncoded(true), 0x05A2FDCBu)
            )
        );
        checks.Add(
            new(
                "Imaging/Codecs/Jpeg",
                "arithmetic decode matches its checksum",
                c => JpegDecode(c, Convert.FromBase64String(ArithmeticJpeg), 0x2E30E28Cu)
            )
        );
        checks.Add(
            new(
                "Imaging/Codecs/Jpeg",
                "lossless decode matches its checksum",
                c => JpegDecode(c, Convert.FromBase64String(LosslessJpeg), 0x15422246u)
            )
        );
        checks.Add(
            new(
                "Imaging/Codecs/Jpeg",
                "12-bit decode matches its checksum",
                c => JpegDecode(c, Convert.FromBase64String(TwelveBitJpeg), 0x92455E01u)
            )
        );
        checks.Add(new("Imaging/Codecs/Jpeg", "baseline encode matches its checksum", c => JpegEncode(c, false, 0x6279CD69u)));
        checks.Add(new("Imaging/Codecs/Jpeg", "progressive encode matches its checksum", c => JpegEncode(c, true, 0x06F9A6F1u)));
        checks.Add(new("Imaging/Codecs", "the default registry holds the built-in codecs", Registry));
    }

    // SOI, one quantization table, a 37x23 three-component SOF0, two one-code Huffman tables, the first SOS and EOI.
    private static void JpegIdentify(CheckContext context)
    {
        List<byte> file = [0xFF, 0xD8, 0xFF, 0xDB, 0x00, 0x43, 0x00, .. Enumerable.Repeat((byte)1, 64)];
        file.AddRange([0xFF, 0xC0, 0x00, 0x11, 0x08, 0x00, Height, 0x00, Width, 0x03]);
        file.AddRange([0x01, 0x22, 0x00, 0x02, 0x11, 0x00, 0x03, 0x11, 0x00]);
        foreach (byte tableClass in new byte[] { 0x00, 0x10 })
            file.AddRange([0xFF, 0xC4, 0x00, 0x14, tableClass, 0x01, .. new byte[15], 0x00]);
        file.AddRange([0xFF, 0xDA, 0x00, 0x0C, 0x03, 0x01, 0x00, 0x02, 0x00, 0x03, 0x00, 0x00, 0x3F, 0x00, 0x00, 0xFF, 0xD9]);

        using IByteSource source = ByteSource.FromMemory(file.ToArray());
        ImageInfo info = CodecRegistry.CreateDefault().Identify(source);
        context.Require(info.FormatId == "jpeg", $"the file was identified as {info.FormatId}");
        context.Require((info.Width, info.Height) == (Width, Height), $"the size reads {info.Width}x{info.Height}");
        context.Require(info.PixelFormat == PixelFormat.Rgb8, $"the pixel format reads {info.PixelFormat}");
    }

    // A 37x23 gradient at quality 90 with 4:2:0 chroma; the checksums were recorded under the JIT.
    private static byte[] JpegEncoded(bool progressive)
    {
        using PixelBuffer image = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgb8);
        for (int y = 0; y < Height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < Width; x++)
            {
                row[x * 3] = (byte)(x * 255 / (Width - 1));
                row[(x * 3) + 1] = (byte)(y * 255 / (Height - 1));
                row[(x * 3) + 2] = (byte)((x + y) * 4);
            }
        }

        using var stream = new MemoryStream();
        var options = new JpegEncoderOptions
        {
            Quality = 90,
            Subsampling = ChromaSubsampling.Y420,
            Progressive = progressive,
        };
        new JpegCodec().Encode([new EncodeFrame(image)], stream, options, CancellationToken.None);
        return stream.ToArray();
    }

    private static void JpegEncode(CheckContext context, bool progressive, uint expected)
    {
        byte[] file = JpegEncoded(progressive);
        uint crc = Crc32.Compute(file);
        context.Require(crc == expected, $"the {file.Length}-byte file has Crc32 0x{crc:X8}, expected 0x{expected:X8}");
    }

    private static void JpegDecode(CheckContext context, byte[] file, uint expected)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        new JpegCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        using PixelBuffer image = sink.TakeBuffer();
        using var pixels = new MemoryStream();
        for (int y = 0; y < image.Height; y++)
            pixels.Write(image.GetRow(0, y));
        uint crc = Crc32.Compute(pixels.ToArray());
        context.Require(
            crc == expected,
            $"the {image.Width}x{image.Height} {image.Format} pixels have Crc32 0x{crc:X8}, expected 0x{expected:X8}"
        );
    }

    internal static void RoundTrip(CheckContext context, PixelBuffer source, Action<PixelBuffer> afterDecode)
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using MemoryStream stream = new();
        registry.Encode("png", [new EncodeFrame(source)], stream, new PngEncoderOptions());
        byte[] png = stream.ToArray();

        using IByteSource bytes = ByteSource.FromMemory(png);
        using (PixelBuffer decoded = registry.DecodeToBuffer(bytes, target: source.Format))
        {
            afterDecode(decoded);
            RequireSameRows(context, "the decode", source, decoded, new RectI(0, 0, source.Width, source.Height));
        }

        using PixelBuffer full = registry.DecodeToBuffer(bytes);
        using PixelBuffer region = registry.DecodeRegion(bytes, 0, Region);
        RequireRegion(context, full, region);
    }

    private static void Bmp(CheckContext context, int bitsPerPixel)
    {
        Random random = context.Random(11 + bitsPerPixel);
        byte[] bgra = new byte[Width * Height * 4];
        random.NextBytes(bgra);
        if (bitsPerPixel == 24)
        {
            for (int i = 3; i < bgra.Length; i += 4)
                bgra[i] = 255;
        }

        byte[] file = bitsPerPixel == 24 ? Bmp24(bgra) : Bmp32Bitfields(bgra);
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource bytes = ByteSource.FromMemory(file);
        using PixelBuffer decoded = registry.DecodeToBuffer(bytes, target: PixelFormat.Bgra8);
        using PixelBuffer expected = PixelBuffer.Wrap(bgra, Width, Height, PixelFormat.Bgra8, Width * 4);
        RequireSameRows(context, "the decode", expected, decoded, new RectI(0, 0, Width, Height));

        using PixelBuffer full = registry.DecodeToBuffer(bytes);
        using PixelBuffer region = registry.DecodeRegion(bytes, 0, Region);
        RequireRegion(context, full, region);
    }

    private static void Gif(CheckContext context)
    {
        Random random = context.Random(12);
        byte[][] palette = new byte[40][];
        for (int i = 0; i < palette.Length; i++)
            palette[i] = [(byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)];
        byte[] bgra = new byte[Width * Height * 4];
        for (int p = 0; p < Width * Height; p++)
        {
            byte[] colour = palette[random.Next(palette.Length)];
            bgra[(p * 4) + 0] = colour[0];
            bgra[(p * 4) + 1] = colour[1];
            bgra[(p * 4) + 2] = colour[2];
            bgra[(p * 4) + 3] = 255;
        }

        using PixelBuffer source = PixelBuffer.Wrap(bgra, Width, Height, PixelFormat.Bgra8, Width * 4);
        using MemoryStream stream = new();
        CodecRegistry.CreateDefault().Encode("gif", [new EncodeFrame(source)], stream, new GifEncoderOptions { Dither = false });
        byte[] gif = stream.ToArray();

        context.Require(gif.Length > 13 && gif[0] == 'G' && gif[1] == 'I' && gif[2] == 'F', "the output is not a GIF");
        int position = 6;
        byte screenFlags = gif[position + 4];
        position += 7;
        byte[]? globalTable = null;
        if ((screenFlags & 0x80) != 0)
        {
            int size = 3 << ((screenFlags & 7) + 1);
            globalTable = gif[position..(position + size)];
            position += size;
        }

        while (gif[position] == 0x21)
        {
            position += 2;
            position = SkipSubBlocks(gif, position);
        }

        context.Require(gif[position] == 0x2C, $"no image descriptor at byte {position}");
        int left = BinaryPrimitives.ReadUInt16LittleEndian(gif.AsSpan(position + 1));
        int top = BinaryPrimitives.ReadUInt16LittleEndian(gif.AsSpan(position + 3));
        int width = BinaryPrimitives.ReadUInt16LittleEndian(gif.AsSpan(position + 5));
        int height = BinaryPrimitives.ReadUInt16LittleEndian(gif.AsSpan(position + 7));
        byte imageFlags = gif[position + 9];
        position += 10;
        context.Require(left == 0 && top == 0 && width == Width && height == Height, "the frame does not cover the image");
        context.Require((imageFlags & 0x40) == 0, "the frame is interlaced");
        byte[]? table = globalTable;
        if ((imageFlags & 0x80) != 0)
        {
            int size = 3 << ((imageFlags & 7) + 1);
            table = gif[position..(position + size)];
            position += size;
        }

        context.Require(table is not null, "the image has no colour table");
        int minimumCodeSize = gif[position++];
        List<byte> data = [];
        while (gif[position] != 0)
        {
            int length = gif[position];
            data.AddRange(gif.AsSpan(position + 1, length));
            position += length + 1;
        }

        byte[] indices = new byte[Width * Height];
        LzwResult result = new LzwDecoder(LzwOptions.Gif(minimumCodeSize)).Decode([.. data], indices);
        context.Require(result.Written == indices.Length, $"the LZW data decoded to {result.Written} indices ({result.Status})");
        for (int p = 0; p < indices.Length; p++)
        {
            int entry = indices[p] * 3;
            bool same =
                table![entry] == bgra[(p * 4) + 2] && table[entry + 1] == bgra[(p * 4) + 1] && table[entry + 2] == bgra[p * 4];
            context.Require(same, $"pixel {p % Width},{p / Width} looks up a different colour");
        }
    }

    private static void Registry(CheckContext context)
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        Type[] types = [.. registry.Codecs.Select(c => c.GetType())];
        context.Require(
            types.Length == Codecs.Count && Codecs.All(types.Contains),
            "the default codecs are " + string.Join(", ", types.Select(t => t.Name))
        );

        using PixelBuffer image = SeededBuffer(context, PixelFormat.Bgra8, seed: 13);
        using MemoryStream png = new();
        registry.Encode("png", [new EncodeFrame(image)], png, new PngEncoderOptions());
        using MemoryStream gif = new();
        registry.Encode("gif", [new EncodeFrame(image)], gif, new GifEncoderOptions());
        byte[] bgra = new byte[Width * Height * 4];
        byte[] bmp = Bmp24(bgra);

        foreach ((string id, byte[] file) in new[] { ("png", png.ToArray()), ("bmp", bmp) })
        {
            using IByteSource source = ByteSource.FromMemory(file);
            string? found = registry.Detect(source)?.Id;
            context.Require(found == id, $"a {id} file was detected as {found ?? "nothing"}");
        }

        context.Require(gif.Length > 0, "the gif encode wrote nothing");
        context.Require(registry.Find("png", CodecCapabilities.Decode) is PngCodec, "png does not resolve to PngCodec");
        context.Require(registry.Find("bmp", CodecCapabilities.Decode) is BmpCodec, "bmp does not resolve to BmpCodec");
        context.Require(registry.Find("gif", CodecCapabilities.Encode) is GifCodec, "gif does not resolve to GifCodec");
    }

    // A 4x4 RGBA 8 APNG of ApngDecodeTests.DisposeBlend_HandComputed (dispose NONE, blend OVER): frame 0 fills the canvas
    // with D, frame 1 blends S over (1,1) 2x2, frame 2 puts K at (0,0); delays 10/100, 1/0 (den 0 is 100) and 3/4.
    private const string ThreeFrameApng =
        "iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAYAAACp8Z5+AAAACGFjVEwAAAADAAAAAM7tusAAAAAaZmNUTAAAAAAAAAAEAAAABAAAAAAAAAAAAAoAZAAAYuvU2gAAABJJREFUeNpj4BKRO4GMGUgXAAAWwhBBWP8TNwAAABpmY1RMAAAAAQAAAAIAAAACAAAAAQAAAAEAAQAAAAFuTlfgAAAAFWZkQVQAAAACeNpjOJFi1ADCDDAGAEVeB3kU0Zv2AAAAGmZjVEwAAAADAAAAAQAAAAEAAAAAAAAAAAADAAQAAFzEd4cAAAARZmRBVAAAAAR42mNgYGD4DwABBAEAa3U0lAAAAABJRU5ErkJggg==";

    private static void ApngFrames(CheckContext context)
    {
        byte[] d = [10, 20, 30, 200];
        byte[] b = [116, 64, 41, 227];
        byte[] k = [0, 0, 0, 255];
        using IByteSource source = ByteSource.FromMemory(Convert.FromBase64String(ThreeFrameApng));
        using FrameCollector frames = new();

        ImageInfo info = CodecRegistry.CreateDefault().DecodeFrames(source, new DecodeRequest(), frames);

        TimeSpan[] delays = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(750)];
        context.Require(info.FrameCount == 3 && frames.Sinks.Count == 3, $"{frames.Sinks.Count} frames of {info.FrameCount}");
        context.Require(info.Animation is { LoopCount: 0 } a && a.FrameDelays.SequenceEqual(delays), "the animation differs");
        context.Require(frames.Delays.SequenceEqual(delays), "the frame delays differ");
        for (int i = 0; i < 3; i++)
        {
            using PixelBuffer frame = frames.Sinks[i].TakeBuffer();
            context.Require(frame.Format == PixelFormat.Rgba8 && frame.Width == 4 && frame.Height == 4, $"frame {i} header");
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                bool inside = x is 1 or 2 && y is 1 or 2;
                byte[] want =
                    i == 2 && x == 0 && y == 0 ? k
                    : i > 0 && inside ? b
                    : d;
                ReadOnlySpan<byte> pixel = frame.GetRow(0, y).Slice(x * 4, 4);
                context.Require(pixel.SequenceEqual(want), $"frame {i} pixel ({x},{y}) is {string.Join(",", pixel.ToArray())}");
            }
        }
    }

    private sealed class FrameCollector : IFrameSink, IDisposable
    {
        public List<BufferSink> Sinks { get; } = [];

        public List<TimeSpan> Delays { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            BufferSink sink = new();
            Sinks.Add(sink);
            Delays.Add(delay);
            return sink;
        }

        public void Dispose()
        {
            foreach (BufferSink sink in Sinks)
                sink.Dispose();
        }
    }

    private static readonly (int R, int G, int B)[] Three = [(255, 0, 0), (0, 128, 255), (20, 200, 60)];

    private static void AutomaticPalette(CheckContext context)
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using PixelBuffer image = PixelBuffer.Allocate(9, 5, PixelFormat.Rgb8);
        for (int y = 0; y < 5; y++)
        for (int x = 0; x < 9; x++)
        {
            (int r, int g, int b) = Three[(x + y) % 3];
            Span<byte> pixel = image.GetRow(0, y).Slice(x * 3, 3);
            pixel[0] = (byte)r;
            pixel[1] = (byte)g;
            pixel[2] = (byte)b;
        }
        using MemoryStream png = new();

        registry.Encode("png", [new EncodeFrame(image)], png, new PngEncoderOptions());

        byte[] file = png.ToArray();
        context.Require(file[24] == 2 && file[25] == 3, $"IHDR writes depth {file[24]}, colour type {file[25]}");
        using IByteSource source = ByteSource.FromMemory(file);
        using PixelBuffer decoded = registry.DecodeToBuffer(source, target: PixelFormat.Rgb8);
        RequireSameRows(context, "the palette round trip", image, decoded, new RectI(0, 0, 9, 5));
    }

    // Six png-encode cases: each source is built by generate.py's png_encode_sources rule, put in the case's format as
    // PngEncodeCorpus.ReadFrame does (an 8-bit sample widens by 257), encoded with the case's options and hashed as
    // PngEncodeCorpus.Hash does; the literals are encode.json's sha256 values.
    private sealed record EncodeCase(
        string Id,
        int Width,
        int Height,
        PixelFormat Format,
        bool WideSource,
        int Frames,
        bool Interlace,
        Func<int, int, int, (int R, int G, int B, int A)> Pixel,
        string Sha256,
        string HashMode = "file"
    );

    private static readonly EncodeCase[] EncodeCases =
    [
        new(
            "small-rgba8-auto",
            7,
            3,
            PixelFormat.Rgba8,
            false,
            1,
            false,
            (x, y, _) => ((x + (7 * y)) * 37 % 256, (((x + (7 * y)) * 91) + 13) % 256, (((x + (7 * y)) * 53) + 7) % 256, 255),
            "a9ca095d50402adb1760ae8be5a2cb191d49e855c55ffddcaa2b0c6519e51d6a"
        ),
        new(
            "gray16-gray16-auto",
            16,
            8,
            PixelFormat.Gray16,
            false,
            1,
            false,
            (x, y, _) => ((x + (3 * y)) % 16 * 17, (x + (3 * y)) % 16 * 17, (x + (3 * y)) % 16 * 17, 255),
            "b1b72b6c08f8e2dc16a080111d37bf1f2172c0efcaedcc1ca3be0fec2a63141b"
        ),
        new(
            "three-rgb8-auto",
            9,
            5,
            PixelFormat.Rgb8,
            false,
            1,
            false,
            (x, y, _) => (Three[(x + y) % 3].R, Three[(x + y) % 3].G, Three[(x + y) % 3].B, 255),
            "b238bd2df57e2c16f3ff4361820a6e77575406df4f7cacd906e336855cfc971c"
        ),
        new(
            "key8-rgba8-auto",
            32,
            16,
            PixelFormat.Rgba8,
            false,
            1,
            false,
            (x, y, _) => (x + y) % 9 == 0 ? (1, 2, 3, 0) : (x * 7, y * 13, x * y * 3 % 256, 255),
            "722ce871b480256749f4c284acd9dc1775fea2bbc3f58c11a9735db271238467"
        ),
        new(
            "rgb16-rgb16-auto-i",
            32,
            16,
            PixelFormat.Rgb16,
            true,
            1,
            true,
            (x, y, _) => ((x * 2053) + 1, (y * 4099) + 7, ((x * y * 31) + 5) % 65536, 65535),
            "b35a48aeef2abaf5b3e2fe4f80c84031351741a8ddc5577f8a2c15c7ffa8fa76"
        ),
        new(
            "anim-rgba8-auto",
            16,
            12,
            PixelFormat.Rgba8,
            false,
            3,
            false,
            AnimPixel,
            "a88ea630c21dcd56bf0660e86fc28816c81140e8139bced8e4689dbe1c57213b"
        ),
    ];

    private static (int R, int G, int B, int A) AnimPixel(int x, int y, int frame) =>
        frame == 2 && x >= 10 && y >= 8 ? (0, 0, 0, 0)
        : frame >= 1 && x is >= 4 and < 10 && y is >= 3 and < 8 ? (250, 10, 10, 128)
        : (x * 16, y * 20, 100, 255);

    private static void EncodeHashes(CheckContext context)
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        int[] delaysMs = [40, 1500, 70000];
        foreach (EncodeCase row in EncodeCases)
        {
            List<EncodeFrame> frames = [];
            try
            {
                for (int i = 0; i < row.Frames; i++)
                {
                    TimeSpan delay = row.Frames > 1 ? TimeSpan.FromMilliseconds(delaysMs[i]) : TimeSpan.Zero;
                    frames.Add(new EncodeFrame(CaseFrame(row, i), delay));
                }
                var options = new PngEncoderOptions { Interlace = row.Interlace, LoopCount = row.Frames > 1 ? 3 : 0 };
                using MemoryStream png = new();
                registry.Encode("png", frames, png, options);
                string hash = CaseHash(png.ToArray(), row.HashMode);
                context.Require(hash == row.Sha256, $"{row.Id} hashes {hash}, not {row.Sha256}");
            }
            finally
            {
                foreach (EncodeFrame frame in frames)
                    frame.Buffer.Dispose();
            }
        }
    }

    private static PixelBuffer CaseFrame(EncodeCase row, int frame)
    {
        bool wide = row.Format.SampleType == SampleType.UInt16;
        int channels = row.Format.BytesPerPixel(0) / (wide ? 2 : 1);
        PixelBuffer buffer = PixelBuffer.Allocate(row.Width, row.Height, row.Format);
        for (int y = 0; y < row.Height; y++)
        {
            Span<byte> bytes = buffer.GetRow(0, y);
            Span<ushort> samples = wide ? MemoryMarshal.Cast<byte, ushort>(bytes) : default;
            for (int x = 0; x < row.Width; x++)
            {
                (int r, int g, int b, int a) = row.Pixel(x, y, frame);
                ReadOnlySpan<int> pixel = channels switch
                {
                    1 => [r],
                    3 => [r, g, b],
                    _ => [r, g, b, a],
                };
                for (int c = 0; c < channels; c++)
                {
                    if (wide)
                        samples[(x * channels) + c] = (ushort)(row.WideSource ? pixel[c] : pixel[c] * 257);
                    else
                        bytes[(x * channels) + c] = (byte)pixel[c];
                }
            }
        }
        return buffer;
    }

    private static string CaseHash(byte[] png, string mode)
    {
        if (mode == "file")
            return Convert.ToHexStringLower(SHA256.HashData(png));
        using MemoryStream canonical = new();
        canonical.Write(png.AsSpan(0, 8));
        using MemoryStream run = new();
        string? runType = null;
        int at = 8;
        while (at + 12 <= png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            string type = Encoding.ASCII.GetString(png, at + 4, 4);
            if (type != runType && runType is not null)
                FlushRun(canonical, run, ref runType);
            if (type is "IDAT" or "fdAT")
            {
                runType = type;
                run.Write(png.AsSpan(at + 8 + (type == "fdAT" ? 4 : 0), length - (type == "fdAT" ? 4 : 0)));
            }
            else
            {
                canonical.Write(png.AsSpan(at, length + 12));
            }
            at += length + 12;
        }
        if (runType is not null)
            FlushRun(canonical, run, ref runType);
        return Convert.ToHexStringLower(SHA256.HashData(canonical.ToArray()));
    }

    private static void FlushRun(MemoryStream canonical, MemoryStream run, ref string? runType)
    {
        canonical.Write(Encoding.ASCII.GetBytes(runType!));
        run.Position = 0;
        using (ZLibStream zlib = new(run, CompressionMode.Decompress, leaveOpen: true))
            zlib.CopyTo(canonical);
        run.SetLength(0);
        runType = null;
    }

    private static PixelBuffer SeededBuffer(CheckContext context, PixelFormat format, int seed)
    {
        Random random = context.Random(seed);
        PixelBuffer buffer = PixelBuffer.Allocate(Width, Height, format);
        for (int y = 0; y < Height; y++)
            random.NextBytes(buffer.GetRow(0, y));
        return buffer;
    }

    private static void RequireSameRows(CheckContext context, string what, PixelBuffer expected, PixelBuffer actual, RectI rect)
    {
        context.Require(actual.Format == expected.Format, $"{what} has a different format");
        context.Require(actual.Width == rect.Width && actual.Height == rect.Height, $"{what} is {actual.Width}x{actual.Height}");
        int bytesPerPixel = expected.Format.BytesPerPixel(0);
        for (int y = 0; y < rect.Height; y++)
        {
            ReadOnlySpan<byte> want = expected.GetRow(0, rect.Y + y).Slice(rect.X * bytesPerPixel, rect.Width * bytesPerPixel);
            context.Require(actual.GetRow(0, y).SequenceEqual(want), $"{what} differs in row {y}");
        }
    }

    private static void RequireRegion(CheckContext context, PixelBuffer full, PixelBuffer region) =>
        RequireSameRows(context, "the region decode", full, region, Region);

    private static int SkipSubBlocks(byte[] data, int position)
    {
        while (data[position] != 0)
            position += data[position] + 1;
        return position + 1;
    }

    private static byte[] Bmp24(byte[] bgra)
    {
        int rowBytes = ((Width * 3) + 3) & ~3;
        byte[] file = new byte[54 + (rowBytes * Height)];
        FileHeader(file, 54);
        Span<byte> info = file.AsSpan(14);
        BinaryPrimitives.WriteInt32LittleEndian(info, 40);
        BinaryPrimitives.WriteInt32LittleEndian(info[4..], Width);
        BinaryPrimitives.WriteInt32LittleEndian(info[8..], Height);
        BinaryPrimitives.WriteUInt16LittleEndian(info[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(info[14..], 24);
        for (int y = 0; y < Height; y++)
        {
            int row = 54 + ((Height - 1 - y) * rowBytes);
            for (int x = 0; x < Width; x++)
            {
                int p = ((y * Width) + x) * 4;
                file[row + (x * 3)] = bgra[p];
                file[row + (x * 3) + 1] = bgra[p + 1];
                file[row + (x * 3) + 2] = bgra[p + 2];
            }
        }

        return file;
    }

    private static byte[] Bmp32Bitfields(byte[] bgra)
    {
        const int offset = 14 + 108;
        byte[] file = new byte[offset + (Width * Height * 4)];
        FileHeader(file, offset);
        Span<byte> info = file.AsSpan(14);
        BinaryPrimitives.WriteInt32LittleEndian(info, 108);
        BinaryPrimitives.WriteInt32LittleEndian(info[4..], Width);
        BinaryPrimitives.WriteInt32LittleEndian(info[8..], Height);
        BinaryPrimitives.WriteUInt16LittleEndian(info[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(info[14..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(info[16..], 3);
        BinaryPrimitives.WriteInt32LittleEndian(info[20..], Width * Height * 4);
        BinaryPrimitives.WriteUInt32LittleEndian(info[40..], 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(info[44..], 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(info[48..], 0x000000FF);
        BinaryPrimitives.WriteUInt32LittleEndian(info[52..], 0xFF000000);
        BinaryPrimitives.WriteUInt32LittleEndian(info[56..], 0x73524742);
        for (int y = 0; y < Height; y++)
            bgra.AsSpan(y * Width * 4, Width * 4).CopyTo(file.AsSpan(offset + ((Height - 1 - y) * Width * 4)));
        return file;
    }

    private static void FileHeader(byte[] file, int pixelOffset)
    {
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), pixelOffset);
    }

    // conformance/jpeg/cases/synthetic-arith-seq-420-q90.jpg; Darkraise.Tests reads it too, so it runs without LFS.
    internal const string ArithmeticJpeg =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMU"
        + "FRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQU"
        + "FBQUFBQUFBT/yQARCAAgACADASIAAhEBAxEB/8wACgAQEAUBEBEF/9oADAMBAAIRAxEAPwDS318gDuT5cugvcHw1cmjPoUndIplf"
        + "Oza4n007y5dJQxFgOWEZq6A77EPZz2zAEQ65ZScBqbEYRpeLcI0DyGlTcyx+Gzxc4RU1Gy+lu38i25EjQa/IikL+oXu+GM6q5Eu1"
        + "O1trVmryRhWFZPnfZRsIT3SGcuv0KE7Xm3B68ut2nVgtJB9A5mv8TwWYXWp+7UhczTKWZsdi0P/Z";

    // conformance/jpeg/cases/synthetic-lossless-sel1-pt2-8bit.jpg
    private const string LosslessJpeg =
        "/9j/7gAOQWRvYmUAZAAAAAAA/8MAEQgAIAAgA1IRAEcRAEIRAP/EABgAAQEBAQEAAAAAAAAAAAAAAAABBAUG/9oADANSAEcAQgAB"
        + "AALv9/vgAgAIACAAgAIACAAgAM4AIACAAgAIACAAgAIADOACAAgAIACAAgAIACAAzgAgAIACAAgAIACAAgAM4AIACAAgAIACAAgA"
        + "IADOACAAgAIACAAgAIACAAzgAgAIACAAgAIACAAgAM4AIACAAgAIACAAgAIAD3AAQAEABAAQAEABAAQAGcAEABAAQAEABAAQAEAB"
        + "nABAAQAEABAAQAEABAAZwAQAEABAAQAEABAAQAGcAEABAAQAEABAAQAEABnABAAQAEABAAQAEABAAZwAQAEABAAQAEABAAQAGcAE"
        + "ABAAQAEABAAQAEAB7gAIACAAgAIACAAgAIADOACAAgAIACAAgAIACAAzgAgAIACAAgAIACAAgAM4AIACAAgAIACAAgAIADOACAAg"
        + "AIACAAgAIACAAzgAgAIACAAgAIACAAgAM4AIACAAgAIACAAgAIADOACAAgAIACAAgAIACAA9wACSACSACSACSACSACSACSADPnzg"
        + "CSACSACSACSACSACSACSADPnzgCSACSACSACSACSACSACSADPnzgCSACSACSACSACSACSACSADPnzgCSACSACSACSACSACSACSAD"
        + "PnzgCSACSACSACSACSACSACSADPnzgCSACSACSACSACSACSACSADPnzgCSACSACSACSACSACSACSAD//2Q==";

    // conformance/jpeg/cases/synthetic-huff-seq-420-q90-p12.jpg
    private const string TwelveBitJpeg =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMU"
        + "FRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQU"
        + "FBQUFBQUFBT/wQARDAAgACADASIAAhEBAxEB/8QAGgAAAQUBAAAAAAAAAAAAAAAADAYHCAkLDf/EACsQAAABBBMAAAAAAAAAAAAA"
        + "AAAFRlHiBgcICgsMDSYnKCkxMjM0o6Xh4//EABkBAAIDAQAAAAAAAAAAAAAAAAYICQoLDP/EACoRAAACBgoCAwAAAAAAAAAAAAQR"
        + "AAECBgoSAwUICRMnKWfFxwuFY2TE/9oADAMBAAIRAxEAPwDpj5RfC185d/sJgovha+cu/wBgcCbWjV7nVwEnEuIbtrRq9zq4CTiX"
        + "EJ4zxVUX0+56kuDNteOb7HZTT/dqDFvNq2lyTlP7NMvj1ITPFF8LXzl3+wmCi+Fr5y7/AGBb5taNXudXAScS4hs2tGr3OrgJOJcA"
        + "ozw9EX0+56oeDNtMOb7OZRrHagdrzWtpcn5T+WmX+NSb9jLIV4x0xcisGZZZCvGOmLklgFsukpSS9VajpPv1FVTpKUkvVWo6T79R"
        + "eaB21bMgQsjj90wrhk5VV5IYm/LeGbVPwz2yENdkqQ4UZZCvGOmLkVgzLLIV4x0xcksAPl0lKSXqrUdJ9+oqpdJSkl6q1HSffqDo"
        + "Hb8syBCyIP3jCuFRU3khFL8t4ZtWLDPawQ12cpP/2Q==";
}
