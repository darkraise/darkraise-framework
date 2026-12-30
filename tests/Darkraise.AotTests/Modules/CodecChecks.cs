using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Codecs.WebP;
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
    [
        typeof(PngCodec),
        typeof(BmpCodec),
        typeof(GifCodec),
        typeof(JpegCodec),
        typeof(JpegXlCodec),
        typeof(WebPCodec),
        typeof(IcoCodec),
        typeof(CurCodec),
        typeof(TgaCodec),
        typeof(PnmCodec),
        typeof(QoiCodec),
        typeof(DdsCodec),
        typeof(AvifCodec),
        typeof(HeicCodec),
        typeof(TiffCodec),
        typeof(Jbig2Codec),
        typeof(Jpeg2000Codec),
    ];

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
        checks.Add(new("Imaging/Codecs/Bmp", "BMP variants decode and round-trip", BmpVariants));
        checks.Add(new("Imaging/Codecs/Ico", "icons decode and round-trip", Icons));
        checks.Add(new("Imaging/Codecs/Tga", "TGA variants decode and round-trip", TgaVariants));
        checks.Add(new("Imaging/Codecs/Pnm", "PNM variants decode and round-trip", PnmVariants));
        checks.Add(new("Imaging/Codecs/Qoi", "QOI decodes and round-trips", Qoi));
        checks.Add(new("Imaging/Codecs/Gif", "opaque palette image encodes", Gif));
        checks.Add(new("Imaging/Codecs/Gif", "GIF frames decode composited", GifFrames));
        checks.Add(new("Imaging/Codecs/Gif", "GIF encode round-trips every option", GifEncodeOptions));
        checks.Add(new("Imaging/Codecs/Jpeg", "baseline header identifies", JpegIdentify));
        checks.Add(new("Imaging/Codecs/WebP", "WebP identify reads a still and an animation", WebPIdentify));
        checks.Add(new("Imaging/Codecs/WebP", "WebP lossy, alpha, lossless and animated decode", WebPDecode));
        checks.Add(new("Imaging/Codecs/WebP", "WebP encodes give pinned hashes", WebPEncode));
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
        checks.Add(new("Imaging/Codecs/Dds", "BC1, BC6H and BC7 blocks decode", DdsBlocks));
        checks.Add(new("Imaging/Codecs/Dds", "a cube array's sub-images decode as frames", DdsSubImages));
        checks.Add(new("Imaging/Codecs", "the default registry holds the built-in codecs", Registry));
    }

    // A DDS file with a DX10 header: resource 3 (2D, a cube with misc 4), the given DXGI format and payload.
    private static byte[] Dds(uint dxgi, int size, byte[] payload, uint misc = 0, uint items = 1, int mips = 1)
    {
        byte[] file = new byte[148 + payload.Length];
        "DDS "u8.CopyTo(file);
        Span<uint> header = MemoryMarshal.Cast<byte, uint>(file.AsSpan(4, 144));
        header[0] = 124;
        header[1] = 0x1007 | 0x20000;
        header[2] = (uint)size;
        header[3] = (uint)size;
        header[6] = (uint)mips;
        header[18] = 32;
        header[19] = 0x4;
        header[20] = BinaryPrimitives.ReadUInt32LittleEndian("DX10"u8);
        header[26] = 0x1000;
        header[31] = dxgi;
        header[32] = 3;
        header[33] = misc;
        header[34] = items;
        payload.CopyTo(file, 148);
        return file;
    }

    private static PixelBuffer DecodeDds(byte[] file, DecodeRequest? request = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using BufferSink sink = new();
        CodecRegistry.CreateDefault().Decode(source, request ?? new DecodeRequest(), sink);
        return sink.TakeBuffer();
    }

    private static void DdsBlocks(CheckContext context)
    {
        // BC1: colour 0 pure red, every index 0.
        using (PixelBuffer bc1 = DecodeDds(Dds(71, 4, [0x00, 0xF8, 0x1F, 0x00, 0, 0, 0, 0])))
        {
            context.Require(bc1.Format == PixelFormat.Rgba8, $"BC1 decodes as {bc1.Format}");
            context.Require(
                bc1.GetRow(0, 3).Slice(12, 4).SequenceEqual(new byte[] { 255, 0, 0, 255 }),
                "BC1 pixel (3,3) is not red"
            );
        }

        // BC7 mode 6 with every endpoint bit and both p-bits set: opaque white whatever the indices.
        byte[] bc7 = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bc7, ~0UL << 6);
        bc7[8] = 0x01;
        using (PixelBuffer white = DecodeDds(Dds(98, 4, bc7)))
        {
            for (int y = 0; y < 4; y++)
                context.Require(white.GetRow(0, y)[..16].IndexOfAnyExcept((byte)255) < 0, $"BC7 row {y} is not white");
        }
        using (PixelBuffer reserved = DecodeDds(Dds(98, 4, new byte[16])))
            context.Require(reserved.GetRow(0, 0)[..16].IndexOfAnyExcept((byte)0) < 0, "BC7 mode 8 is not transparent black");

        // BC6H SF16 mode 11 with endpoints 1, -1 and 511: halves 0x005D, 0x805D and 0x7BFF, alpha 1.
        UInt128 bits = 0b00011;
        int position = 5;
        foreach (int endpoint in new[] { 1, -1, 511, 1, -1, 511 })
        {
            bits |= (UInt128)(uint)(endpoint & 0x3FF) << position;
            position += 10;
        }
        byte[] bc6 = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bc6, (ulong)bits);
        BinaryPrimitives.WriteUInt64LittleEndian(bc6.AsSpan(8), (ulong)(bits >> 64));
        using PixelBuffer hdr = DecodeDds(Dds(96, 4, bc6));
        context.Require(hdr.Format == PixelFormat.RgbaHalf, $"BC6H decodes as {hdr.Format}");
        ReadOnlySpan<ushort> halves = MemoryMarshal.Cast<byte, ushort>(hdr.GetRow(0, 2)[8..16]);
        context.Require(
            halves.SequenceEqual(new ushort[] { 0x005D, 0x805D, 0x7BFF, 0x3C00 }),
            $"BC6H pixel (1,2) is {string.Join(",", halves.ToArray().Select(h => h.ToString("X4", null)))}"
        );
    }

    // Two items of a 4x4 R8 cube with three mips (36 sub-images), each filled with its frame index.
    private static void DdsSubImages(CheckContext context)
    {
        List<byte> payload = [];
        for (int frame = 0; frame < 36; frame++)
        {
            int size = 4 >> (frame % 3);
            payload.AddRange(Enumerable.Repeat((byte)frame, size * size));
        }
        byte[] file = Dds(61, 4, [.. payload], misc: 4, items: 2, mips: 3);
        using IByteSource source = ByteSource.FromMemory(file);

        DdsTextureInfo texture = DdsCodec.Describe(source, DecodeLimits.Default, CancellationToken.None);
        context.Require(
            texture is { Dimension: DdsDimension.Cube, FaceCount: 6, ArraySize: 2, MipCount: 3, SubImages.Count: 36 },
            $"the texture reads as {texture.Dimension}, {texture.FaceCount} faces, {texture.ArraySize} items, {texture.MipCount} mips"
        );
        context.Require(texture.Find(1, 3, 2, 0)?.Frame == 29, "item 1, face 3, mip 2 is not frame 29");

        using FrameCollector frames = new();
        ImageInfo info = CodecRegistry.CreateDefault().DecodeFrames(source, new DecodeRequest(), frames);
        context.Require(info.FrameCount == 36 && frames.Sinks.Count == 36, $"{frames.Sinks.Count} frames of {info.FrameCount}");
        context.Require(frames.Delays.All(d => d == TimeSpan.Zero), "a sub-image has a delay");
        for (int frame = 0; frame < 36; frame++)
        {
            using PixelBuffer buffer = frames.Sinks[frame].TakeBuffer();
            int size = 4 >> (frame % 3);
            context.Require(buffer.Width == size && buffer.Height == size, $"frame {frame} is {buffer.Width}x{buffer.Height}");
            context.Require(buffer.GetRow(0, size - 1)[size - 1] == frame, $"frame {frame} holds another sub-image");
        }

        using PixelBuffer picked = DecodeDds(file, new DecodeRequest { Frame = 27, TargetSize = new SizeI(2, 2) });
        context.Require(picked.Width == 2 && picked.GetRow(0, 0)[0] == 28, "TargetSize 2x2 did not pick item 1, face 3, mip 1");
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

    private static void BmpVariants(CheckContext context)
    {
        BmpCodec codec = new();

        // 4x2 at 8 bits, run-length: the bottom row is one run of index 1, the top row three literal indices, their
        // padding byte and a run of one.
        byte[] palette = [10, 20, 30, 0, 40, 50, 60, 0, 70, 80, 90, 0, 100, 110, 120, 0];
        byte[] runs = BmpFile(40, 4, 2, 8, compression: 1, colours: 4, palette, [4, 1, 0, 0, 0, 3, 0, 1, 2, 0, 1, 3, 0, 1]);
        using (PixelBuffer decoded = Decoded(context, "the RLE8 file", codec, runs, 4, 2, PixelFormat.Bgra8))
        {
            RequireRows(
                context,
                "the RLE8 file",
                decoded,
                [10, 20, 30, 255, 40, 50, 60, 255, 70, 80, 90, 255, 100, 110, 120, 255],
                [40, 50, 60, 255, 40, 50, 60, 255, 40, 50, 60, 255, 40, 50, 60, 255]
            );
        }

        // 2x1 at 5-6-5: full red, then red 17, green 33 and blue 5, which widen by bit replication to 140, 134 and 41.
        byte[] masks = [0x00, 0xF8, 0, 0, 0xE0, 0x07, 0, 0, 0x1F, 0, 0, 0];
        byte[] packed = BmpFile(40, 2, 1, 16, compression: 3, colours: 0, masks, [0x00, 0xF8, 0x25, 0x8C]);
        using (PixelBuffer decoded = Decoded(context, "the 5-6-5 file", codec, packed, 2, 1, PixelFormat.Bgra8))
            RequireRows(context, "the 5-6-5 file", decoded, [0, 0, 255, 255, 41, 134, 140, 255]);

        // 1x2 at 32 bits without masks, the top row first: the fourth byte is not alpha.
        byte[] topDown = BmpFile(40, 1, -2, 32, compression: 0, colours: 0, [], [1, 2, 3, 0x77, 4, 5, 6, 0]);
        using (PixelBuffer decoded = Decoded(context, "the top-down file", codec, topDown, 1, 2, PixelFormat.Bgra8))
            RequireRows(context, "the top-down file", decoded, [1, 2, 3, 255], [4, 5, 6, 255]);

        // 2x1 under a 124-byte header whose masks name the fourth byte as alpha.
        byte[] v5 = BmpFile(124, 2, 1, 32, compression: 3, colours: 0, [], [9, 8, 7, 6, 200, 150, 100, 50]);
        Span<byte> info = v5.AsSpan(14);
        BinaryPrimitives.WriteUInt32LittleEndian(info[40..], 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(info[44..], 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(info[48..], 0x000000FF);
        BinaryPrimitives.WriteUInt32LittleEndian(info[52..], 0xFF000000);
        BinaryPrimitives.WriteUInt32LittleEndian(info[56..], 0x73524742);
        using (PixelBuffer decoded = Decoded(context, "the 124-byte header file", codec, v5, 2, 1, PixelFormat.Bgra8))
            RequireRows(context, "the 124-byte header file", decoded, [9, 8, 7, 6, 200, 150, 100, 50]);

        using PixelBuffer translucent = RunsImage(opaque: false);
        RoundTrips(context, "the Argb32 encode", codec, translucent, new BmpEncoderOptions { Depth = BmpDepth.Argb32 });
        using PixelBuffer opaque = RunsImage(opaque: true);
        BmpEncoderOptions indexed = new() { Depth = BmpDepth.Indexed8, Rle = true };
        byte[] file = RoundTrips(context, "the run-length Indexed8 encode", codec, opaque, indexed);
        context.Require(file[28] == 8 && file[30] == 1, "the Indexed8 encode is not 8-bit BI_RLE8");
    }

    private static void TgaVariants(CheckContext context)
    {
        TgaCodec codec = new();

        // Type 1, 2x1 from the top left: a map of two 24-bit colours, then the indices 1 and 0.
        byte[] mapped = [0, 1, 1, 0, 0, 2, 0, 24, 0, 0, 0, 0, 2, 0, 1, 0, 8, 0x20, 1, 2, 3, 4, 5, 6, 1, 0];
        using (PixelBuffer decoded = Decoded(context, "the type 1 file", codec, mapped, 2, 1, PixelFormat.Bgra8))
            RequireRows(context, "the type 1 file", decoded, [4, 5, 6, 255, 1, 2, 3, 255]);

        // Type 2, 2x2 at 24 bits: the same four pixels stored from the bottom left, then from the top right.
        byte[] pixels = [10, 11, 12, 20, 21, 22, 30, 31, 32, 40, 41, 42];
        byte[] bottomLeft = [0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 24, 0x00, .. pixels];
        using (PixelBuffer decoded = Decoded(context, "the bottom-left file", codec, bottomLeft, 2, 2, PixelFormat.Bgra8))
        {
            RequireRows(
                context,
                "the bottom-left file",
                decoded,
                [30, 31, 32, 255, 40, 41, 42, 255],
                [10, 11, 12, 255, 20, 21, 22, 255]
            );
        }

        byte[] topRight = [0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 24, 0x30, .. pixels];
        using (PixelBuffer decoded = Decoded(context, "the top-right file", codec, topRight, 2, 2, PixelFormat.Bgra8))
        {
            RequireRows(
                context,
                "the top-right file",
                decoded,
                [20, 21, 22, 255, 10, 11, 12, 255],
                [40, 41, 42, 255, 30, 31, 32, 255]
            );
        }

        // Type 3, 3x1 of 8-bit gray.
        byte[] gray = [0, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0, 1, 0, 8, 0x20, 7, 128, 255];
        using (PixelBuffer decoded = Decoded(context, "the type 3 file", codec, gray, 3, 1, PixelFormat.Gray8))
            RequireRows(context, "the type 3 file", decoded, [7, 128, 255]);

        // Type 10, 2x2 stored bottom-up: a run of three pixels that crosses the row end, then one raw pixel, which is
        // the top row's second.
        byte[] packets = [0, 0, 10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 24, 0, 0x82, 1, 2, 3, 0x00, 4, 5, 6];
        using (PixelBuffer decoded = Decoded(context, "the type 10 file", codec, packets, 2, 2, PixelFormat.Bgra8))
            RequireRows(context, "the type 10 file", decoded, [1, 2, 3, 255, 4, 5, 6, 255], [1, 2, 3, 255, 1, 2, 3, 255]);

        using PixelBuffer source = RunsImage(opaque: false);
        TgaEncoderOptions options = new() { Kind = TgaKind.TrueColor32, Rle = true };
        byte[] file = RoundTrips(context, "the run-length TrueColor32 encode", codec, source, options);
        context.Require(file[2] == 10 && file[16] == 32, "the TrueColor32 encode is not type 10 at 32 bits");
    }

    private static void PnmVariants(CheckContext context)
    {
        PnmCodec codec = new();

        // A plain 3x2 PBM, where 1 is black.
        byte[] bits = [.. "P1\n3 2\n1 0 1\n0 1 0\n"u8];
        using (PixelBuffer decoded = Decoded(context, "the plain PBM", codec, bits, 3, 2, PixelFormat.Gray8))
            RequireRows(context, "the plain PBM", decoded, [0, 255, 0], [255, 0, 255]);

        // A 2x1 PGM of 16-bit samples, stored high byte first.
        byte[] wide = [.. "P5\n2 1\n65535\n"u8, 0x12, 0x34, 0xAB, 0xCD];
        using (PixelBuffer decoded = Decoded(context, "the 16-bit PGM", codec, wide, 2, 1, PixelFormat.Gray16))
        {
            ReadOnlySpan<ushort> samples = MemoryMarshal.Cast<byte, ushort>(decoded.GetRow(0, 0))[..2];
            context.Require(samples.SequenceEqual<ushort>([0x1234, 0xABCD]), $"the 16-bit PGM is {samples[0]}, {samples[1]}");
        }

        // A 2x1 PPM at maxval 15, whose samples scale by 17.
        byte[] ppm = [.. "P6\n2 1\n15\n"u8, 0, 1, 2, 13, 14, 15];
        using (PixelBuffer decoded = Decoded(context, "the PPM", codec, ppm, 2, 1, PixelFormat.Rgb8))
            RequireRows(context, "the PPM", decoded, [0, 17, 34, 221, 238, 255]);

        // A 1x2 PAM of depth 4.
        byte[] pam =
        [
            .. "P7\nWIDTH 1\nHEIGHT 2\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n"u8,
            .. new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
        ];
        using (PixelBuffer decoded = Decoded(context, "the PAM", codec, pam, 1, 2, PixelFormat.Rgba8))
            RequireRows(context, "the PAM", decoded, [1, 2, 3, 4], [5, 6, 7, 8]);

        // A 1x2 gray PFM, whose first stored float is the bottom row.
        byte[] floats = new byte[8];
        BinaryPrimitives.WriteSingleLittleEndian(floats, 0.25f);
        BinaryPrimitives.WriteSingleLittleEndian(floats.AsSpan(4), 0.75f);
        byte[] pfm = [.. "Pf\n1 2\n-1.0\n"u8, .. floats];
        PixelFormat grayFloat = new(ColorModel.Gray, SampleType.Float32);
        using (PixelBuffer decoded = Decoded(context, "the PFM", codec, pfm, 1, 2, grayFloat))
        {
            float top = MemoryMarshal.Read<float>(decoded.GetRow(0, 0));
            float bottom = MemoryMarshal.Read<float>(decoded.GetRow(0, 1));
            context.Require(top == 0.75f && bottom == 0.25f, $"the PFM's rows are {top} and {bottom}");
        }

        using PixelBuffer colour = PixelBuffer.Allocate(5, 3, PixelFormat.Rgb8);
        for (int y = 0; y < 3; y++)
        for (int i = 0; i < 15; i++)
            colour.GetRow(0, y)[i] = (byte)((y * 75) + (i * 13));
        PnmEncoderOptions plain = new() { Format = PnmFormat.Ppm, Plain = true };
        byte[] plainFile = RoundTrips(context, "the plain PPM encode", codec, colour, plain);
        context.Require(plainFile.AsSpan(0, 3).SequenceEqual("P3\n"u8), "the plain PPM encode is not a P3 file");

        PixelFormat rgbFloat = new(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb);
        using PixelBuffer linear = PixelBuffer.Allocate(2, 2, rgbFloat);
        for (int y = 0; y < 2; y++)
        {
            Span<float> row = MemoryMarshal.Cast<byte, float>(linear.GetRow(0, y))[..6];
            for (int i = 0; i < 6; i++)
                row[i] = (((y * 6) + i) * 0.375f) - 1f;
        }

        byte[] floatFile = RoundTrips(context, "the PFM encode", codec, linear, new PnmEncoderOptions { Format = PnmFormat.Pfm });
        context.Require(floatFile.AsSpan(0, 3).SequenceEqual("PF\n"u8), "the PFM encode is not a PF file");
    }

    private static void Qoi(CheckContext context)
    {
        QoiCodec codec = new();

        // Every chunk type on one row of eight pixels: a colour, a colour with alpha, a difference, a luma
        // difference, a run of two and the two index entries the colours were stored at.
        byte[] qoi =
        [
            .. "qoif"u8,
            .. new byte[] { 0, 0, 0, 8, 0, 0, 0, 1, 4, 0 },
            .. new byte[] { 0xFE, 0x10, 0x20, 0x30, 0xFF, 0x01, 0x02, 0x03, 0x80, 0x79, 0xA5, 0x7A, 0xC1, 0x15, 0x22 },
            .. new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 },
        ];
        using (PixelBuffer decoded = Decoded(context, "the QOI", codec, qoi, 8, 1, PixelFormat.Rgba8))
        {
            RequireRows(
                context,
                "the QOI",
                decoded,
                [
                    .. new byte[] { 16, 32, 48, 255, 1, 2, 3, 128, 2, 2, 2, 128, 6, 7, 9, 128 },
                    .. new byte[] { 6, 7, 9, 128, 6, 7, 9, 128, 16, 32, 48, 255, 1, 2, 3, 128 },
                ]
            );
        }

        // Four pixels that encode as a colour, a run of one, a difference of one in each channel and a colour with
        // alpha.
        byte[] pixels = [16, 32, 48, 255, 16, 32, 48, 255, 17, 33, 49, 255, 1, 2, 3, 128];
        byte[] expected =
        [
            .. "qoif"u8,
            .. new byte[] { 0, 0, 0, 4, 0, 0, 0, 1, 4, 0 },
            .. new byte[] { 0xFE, 0x10, 0x20, 0x30, 0xC0, 0x7F, 0xFF, 0x01, 0x02, 0x03, 0x80 },
            .. new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 },
        ];
        using PixelBuffer source = PixelBuffer.Wrap(pixels, 4, 1, PixelFormat.Rgba8, 16);
        byte[] file = RoundTrips(context, "the QOI encode", codec, source, new QoiEncoderOptions());
        context.Require(file.AsSpan().SequenceEqual(expected), $"the QOI encode is {Convert.ToHexString(file)}");
    }

    private static void Icons(CheckContext context)
    {
        // A 4x4 32-bit bitmap entry, then an 8x8 PNG entry: the larger one is frame 0.
        using PixelBuffer larger = IconPixels(8);
        using MemoryStream png = new();
        new PngCodec().Encode([new EncodeFrame(larger)], png, new PngEncoderOptions(), CancellationToken.None);
        byte[] icon = IconFileOf(cursor: false, default, (4, IconBitmap(4)), (8, png.ToArray()));
        using IByteSource bytes = ByteSource.FromMemory(icon);
        ImageInfo info = new IcoCodec().Identify(bytes, DecodeLimits.Default, CancellationToken.None);
        context.Require(
            info is { FormatId: "ico", FrameCount: 2, Width: 8, Height: 8 } && info.Warnings.Count == 0,
            $"the icon identifies as {info.FrameCount} frames, the first {info.Width}x{info.Height}"
        );

        IconDirectory directory = IconDirectory.Read(bytes, DecodeLimits.Default, CancellationToken.None);
        context.Require(
            directory
                is { IsCursor: false, Entries: [{ Width: 4, IsPng: false, Frame: 1 }, { Width: 8, IsPng: true, Frame: 0 }] },
            "the directory lists other entries than the file holds"
        );

        using (FrameCollector frames = new())
        {
            ImageInfo decoded = new IcoCodec().DecodeFrames(bytes, new DecodeRequest(), frames, CancellationToken.None);
            context.Require(
                decoded.FrameCount == 2 && frames.Sinks.Count == 2,
                $"{frames.Sinks.Count} frames of {decoded.FrameCount}"
            );
            context.Require(frames.Delays.All(delay => delay == TimeSpan.Zero), "an icon frame has a delay");
            int[] sizes = [8, 4];
            for (int i = 0; i < 2; i++)
            {
                using PixelBuffer frame = frames.Sinks[i].TakeBuffer();
                using PixelBuffer want = IconPixels(sizes[i]);
                RequireSameRows(context, $"frame {i}", want, frame, new RectI(0, 0, sizes[i], sizes[i]));
            }
        }

        // A cursor of one bitmap entry, whose directory fields are its hotspot.
        byte[] cursor = IconFileOf(cursor: true, new PointI(2, 3), (8, IconBitmap(8)));
        using IByteSource cursorBytes = ByteSource.FromMemory(cursor);
        ImageInfo identified = new CurCodec().Identify(cursorBytes, DecodeLimits.Default, CancellationToken.None);
        context.Require(identified is { FormatId: "cur", FrameCount: 1, Width: 8 }, "the cursor identifies as another image");
        IconDirectory cursorDirectory = IconDirectory.Read(cursorBytes, DecodeLimits.Default, CancellationToken.None);
        context.Require(
            cursorDirectory is { IsCursor: true, Entries: [{ Width: 8, Hotspot: { X: 2, Y: 3 }, Frame: 0 }] },
            "the cursor's directory does not give its hotspot"
        );
        using (FrameCollector cursorFrames = new())
        {
            new CurCodec().DecodeFrames(cursorBytes, new DecodeRequest(), cursorFrames, CancellationToken.None);
            context.Require(cursorFrames.Sinks.Count == 1, $"the cursor decodes to {cursorFrames.Sinks.Count} frames");
            using PixelBuffer frame = cursorFrames.Sinks[0].TakeBuffer();
            using PixelBuffer want = IconPixels(8);
            RequireSameRows(context, "cursor", want, frame, new RectI(0, 0, 8, 8));
        }

        // Two frames encoded with a PNG threshold of 32: the 16x16 one is a bitmap entry and the 32x32 one a PNG.
        int[] encodedSizes = [16, 32];
        using PixelBuffer small = SeededSquare(context, 16, seed: 21);
        using PixelBuffer large = SeededSquare(context, 32, seed: 22);
        PixelBuffer[] sources = [small, large];
        using MemoryStream stream = new();
        IcoEncoderOptions options = new() { PngThreshold = 32 };
        new IcoCodec().Encode(sources.Select(s => new EncodeFrame(s)), stream, options, CancellationToken.None);
        using IByteSource written = ByteSource.FromMemory(stream.ToArray());
        IconDirectory entries = IconDirectory.Read(written, DecodeLimits.Default, CancellationToken.None);
        context.Require(
            entries is { IsCursor: false, Entries: [{ Width: 16, IsPng: false }, { Width: 32, IsPng: true }] },
            "the encode wrote other entries than its frames"
        );
        using FrameCollector collected = new();
        new IcoCodec().DecodeFrames(written, new DecodeRequest(), collected, CancellationToken.None);
        context.Require(collected.Sinks.Count == 2, $"the encode decodes to {collected.Sinks.Count} frames");
        for (int i = 0; i < 2; i++)
        {
            using PixelBuffer frame = collected.Sinks[entries.Entries[i].Frame].TakeBuffer();
            RequireSameRows(context, $"entry {i}", sources[i], frame, new RectI(0, 0, encodedSizes[i], encodedSizes[i]));
        }
    }

    // A square Bgra8 image whose pixel (x, y) holds the bytes 16x, 16y, the size and 255 - x.
    private static PixelBuffer IconPixels(int size)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(size, size, PixelFormat.Bgra8);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Span<byte> pixel = buffer.GetRow(0, y).Slice(x * 4, 4);
            pixel[0] = (byte)(x * 16);
            pixel[1] = (byte)(y * 16);
            pixel[2] = (byte)size;
            pixel[3] = (byte)(255 - x);
        }

        return buffer;
    }

    // IconPixels as a 32-bit bitmap entry: a 40-byte header whose height counts the colour rows and the mask rows,
    // the colour rows, stored bottom-up, and the 1-bit mask rows.
    private static byte[] IconBitmap(int size)
    {
        using PixelBuffer pixels = IconPixels(size);
        byte[] payload = new byte[40 + (size * size * 4) + (size * 4)];
        BinaryPrimitives.WriteInt32LittleEndian(payload, 40);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), size);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), size * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(14), 32);
        for (int y = 0; y < size; y++)
            pixels.GetRow(0, y)[..(size * 4)].CopyTo(payload.AsSpan(40 + ((size - 1 - y) * size * 4)));
        return payload;
    }

    // An icon or cursor of square entries: the directory, then each payload. The two 16-bit fields after an entry's
    // reserved byte are the hotspot in a cursor, and the plane count and the bit depth in an icon.
    private static byte[] IconFileOf(bool cursor, PointI hotspot, params (int Size, byte[] Payload)[] images)
    {
        using MemoryStream file = new();
        using MemoryStream payloads = new();
        Span<byte> entry = stackalloc byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], (ushort)(cursor ? 2 : 1));
        BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], (ushort)images.Length);
        file.Write(entry[..6]);
        foreach ((int size, byte[] payload) in images)
        {
            entry.Clear();
            entry[0] = (byte)size;
            entry[1] = (byte)size;
            BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], (ushort)(cursor ? hotspot.X : 1));
            BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], (ushort)(cursor ? hotspot.Y : 32));
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], (uint)payload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], (uint)(6 + (16 * images.Length) + payloads.Length));
            file.Write(entry);
            payloads.Write(payload);
        }
        payloads.WriteTo(file);
        return file.ToArray();
    }

    // Decodes a file with one codec and requires its size, its format and no warning.
    private static PixelBuffer Decoded(
        CheckContext context,
        string what,
        IImageCodec codec,
        byte[] file,
        int width,
        int height,
        PixelFormat format
    )
    {
        using IByteSource bytes = ByteSource.FromMemory(file);
        using BufferSink sink = new();
        ImageInfo info = codec.Decode(bytes, new DecodeRequest(), sink, CancellationToken.None);
        context.Require(
            info.FormatId == codec.Format.Id && info.Width == width && info.Height == height && info.FrameCount == 1,
            $"{what} decodes as {info.FormatId}, {info.Width}x{info.Height}, {info.FrameCount} frames"
        );
        context.Require(info.Warnings.Count == 0, $"{what} decodes with {info.Warnings.Count} warnings");
        PixelBuffer decoded = sink.TakeBuffer();
        context.Require(decoded.Format == format, $"{what} decodes as {decoded.Format}");
        return decoded;
    }

    private static void RequireRows(CheckContext context, string what, PixelBuffer decoded, params byte[][] rows)
    {
        context.Require(decoded.Height == rows.Length, $"{what} has {decoded.Height} rows");
        for (int y = 0; y < rows.Length; y++)
        {
            ReadOnlySpan<byte> row = decoded.GetRow(0, y)[..rows[y].Length];
            context.Require(row.SequenceEqual(rows[y]), $"{what}: row {y} is {string.Join(",", row.ToArray())}");
        }
    }

    // Encodes one frame, decodes the file with the same codec and requires the frame's rows; returns the file.
    private static byte[] RoundTrips(
        CheckContext context,
        string what,
        IImageCodec codec,
        PixelBuffer source,
        EncoderOptions options
    )
    {
        using MemoryStream stream = new();
        codec.Encode([new EncodeFrame(source)], stream, options, CancellationToken.None);
        byte[] file = stream.ToArray();
        using PixelBuffer decoded = Decoded(context, what, codec, file, source.Width, source.Height, source.Format);
        RequireSameRows(context, what, source, decoded, new RectI(0, 0, source.Width, source.Height));
        return file;
    }

    // A 5x3 Bgra8 image whose rows each start with a run of three equal pixels.
    private static PixelBuffer RunsImage(bool opaque)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(5, 3, PixelFormat.Bgra8);
        for (int y = 0; y < 3; y++)
        for (int x = 0; x < 5; x++)
        {
            int step = (40 * y) + (x < 3 ? 0 : 9 * x);
            Span<byte> pixel = buffer.GetRow(0, y).Slice(x * 4, 4);
            pixel[0] = (byte)step;
            pixel[1] = (byte)(step ^ 0x5A);
            pixel[2] = (byte)(255 - step);
            pixel[3] = opaque ? (byte)255 : (byte)(64 + step);
        }

        return buffer;
    }

    private static PixelBuffer SeededSquare(CheckContext context, int size, int seed)
    {
        Random random = context.Random(seed);
        PixelBuffer buffer = PixelBuffer.Allocate(size, size, PixelFormat.Bgra8);
        for (int y = 0; y < size; y++)
            random.NextBytes(buffer.GetRow(0, y));
        return buffer;
    }

    // A BMP file: the file header, an info header of headerSize bytes, what follows it (masks or a palette) and the
    // pixel data. A negative height stores the top row first.
    private static byte[] BmpFile(
        int headerSize,
        int width,
        int height,
        int bits,
        int compression,
        int colours,
        ReadOnlySpan<byte> afterHeader,
        ReadOnlySpan<byte> pixels
    )
    {
        int offset = 14 + headerSize + afterHeader.Length;
        byte[] file = new byte[offset + pixels.Length];
        FileHeader(file, offset);
        Span<byte> info = file.AsSpan(14);
        BinaryPrimitives.WriteInt32LittleEndian(info, headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(info[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(info[8..], height);
        BinaryPrimitives.WriteUInt16LittleEndian(info[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(info[14..], (ushort)bits);
        BinaryPrimitives.WriteInt32LittleEndian(info[16..], compression);
        BinaryPrimitives.WriteInt32LittleEndian(info[20..], pixels.Length);
        BinaryPrimitives.WriteInt32LittleEndian(info[32..], colours);
        afterHeader.CopyTo(info[headerSize..]);
        pixels.CopyTo(file.AsSpan(offset));
        return file;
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
        CodecRegistry.CreateDefault().Encode("gif", [new EncodeFrame(source)], stream, new GifEncoderOptions());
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
        // Every default codec has its checks, and the built-ins are there; a codec can have checks before it joins.
        Type[] builtIn =
        [
            typeof(PngCodec),
            typeof(BmpCodec),
            typeof(GifCodec),
            typeof(JpegCodec),
            typeof(JpegXlCodec),
            typeof(WebPCodec),
            typeof(IcoCodec),
            typeof(CurCodec),
            typeof(TgaCodec),
            typeof(PnmCodec),
            typeof(QoiCodec),
            typeof(AvifCodec),
            typeof(HeicCodec),
            typeof(TiffCodec),
            typeof(Jbig2Codec),
            typeof(Jpeg2000Codec),
        ];
        context.Require(
            types.All(Codecs.Contains) && builtIn.All(types.Contains),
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
        context.Require(registry.Find("dds", CodecCapabilities.Decode) is DdsCodec, "dds does not resolve to DdsCodec");
        using IByteSource dds = ByteSource.FromMemory(Dds(61, 1, [7]));
        context.Require(registry.Detect(dds)?.Id == "dds", "a dds file was not detected");
        context.Require(registry.Find("webp", CodecCapabilities.Encode) is WebPCodec, "webp does not resolve to WebPCodec");
        context.Require(registry.Find("ico", CodecCapabilities.Decode) is IcoCodec, "ico does not resolve to IcoCodec");
        context.Require(registry.Find("cur", CodecCapabilities.Decode) is CurCodec, "cur does not resolve to CurCodec");
        context.Require(registry.Find("tga", CodecCapabilities.Decode) is TgaCodec, "tga does not resolve to TgaCodec");
        context.Require(registry.Find("pnm", CodecCapabilities.Decode) is PnmCodec, "pnm does not resolve to PnmCodec");
        context.Require(registry.Find("qoi", CodecCapabilities.Decode) is QoiCodec, "qoi does not resolve to QoiCodec");
    }

    // A 4x4 GIF of four frames over the global table D (10,20,30), R (200,0,0), G (0,200,0), B (0,0,200), loop field 2 and
    // delays 10, 20, 30 and 40 cs: frame 0 (disposal 0) fills the canvas with D, frame 1 (disposal 1) puts R at (1,1) 2x2,
    // frame 2 (disposal 2) puts G at (0,0) 2x2 with (0,0) transparent, and frame 3 (disposal 3) puts B at (2,2) 2x2 on the
    // canvas frame 2's disposal cleared to transparent.
    private const string FourFrameGif =
        "R0lGODlhBAAEAJEAAAoUHsgAAADIAAAAyCH/C05FVFNDQVBFMi4wAwECAAAh+QQACgAAACwAAAAABAAEAAACBISPCQUAIfkEBBQAAAAsAQABAAIAAgAAAgKMUwAh+QQJHgADACwAAAAAAgACAAACApxeACH5BAwoAAAALAIAAgACAAIAAAICnFcAOw==";

    private static readonly string[] FourFrameRows =
    [
        "DDDD DDDD DDDD DDDD",
        "DDDD DRRD DRRD DDDD",
        "DGDD GGRD DRRD DDDD",
        "TTDD TTRD DRBB DDBB",
    ];

    private static readonly int[] FourFrameDelaysMs = [100, 200, 300, 400];

    // A 5x3 VP8 key frame header (version 0, shown, a 1-byte first partition) and filler: the walk reads no further.
    private static readonly byte[] Vp8KeyFrame = [0x30, 0x00, 0x00, 0x9d, 0x01, 0x2a, 5, 0, 3, 0, 0, 0, 0, 0, 0, 0];

    private static void WebPIdentify(CheckContext context)
    {
        byte[] still = WebPFile(WebPChunk("VP8 ", Vp8KeyFrame));
        byte[] animation = WebPFile(
            WebPChunk("VP8X", [0x02, 0, 0, 0, 4, 0, 0, 2, 0, 0]),
            WebPChunk("ANIM", [0, 0, 0, 0, 2, 0]),
            WebPChunk("ANMF", [0, 0, 0, 0, 0, 0, 4, 0, 0, 2, 0, 0, 100, 0, 0, 0, .. WebPChunk("VP8 ", Vp8KeyFrame)]),
            WebPChunk("ANMF", [0, 0, 0, 0, 0, 0, 4, 0, 0, 2, 0, 0, 200, 0, 0, 0, .. WebPChunk("VP8 ", Vp8KeyFrame)])
        );
        var codec = new WebPCodec();

        using (IByteSource source = ByteSource.FromMemory(still))
        {
            ImageInfo info = codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
            context.Require(info is { FrameCount: 1, Animation: null, Width: 5, Height: 3 }, "the still identifies wrongly");
        }

        using (IByteSource source = ByteSource.FromMemory(animation))
        {
            ImageInfo info = codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
            TimeSpan[] delays = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)];
            context.Require(info is { FrameCount: 2, Width: 5, Height: 3 }, $"the animation has {info.FrameCount} frames");
            context.Require(
                info.Animation is { LoopCount: 2 } a && a.FrameDelays.SequenceEqual(delays),
                "the animation's loop count or delays differ"
            );
        }
    }

    private static byte[] WebPChunk(string fourCc, byte[] payload)
    {
        var chunk = new byte[8 + payload.Length + (payload.Length & 1)];
        Encoding.ASCII.GetBytes(fourCc).CopyTo(chunk, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)payload.Length);
        payload.CopyTo(chunk, 8);
        return chunk;
    }

    private static byte[] WebPFile(params byte[][] chunks)
    {
        byte[] body = [.. "WEBP"u8, .. chunks.SelectMany(c => c)];
        var file = new byte[8 + body.Length];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)body.Length);
        body.CopyTo(file, 8);
        return file;
    }

    private static readonly WebPEncoderOptions WebPLossy = new();
    private static readonly WebPEncoderOptions WebPLossless = new() { Lossless = true };
    private static readonly WebPEncoderOptions WebPAnimated = new() { LoopCount = 3 };
    private static readonly int[] WebPDelaysMs = [50, 120, 70];

    // SHA-256 of WebPCodec's lossy, lossless and 3-frame lossy animated encodes of WebPSource, recorded under the JIT and
    // equal to webp_encode_reference's (libwebp 1.6.0) encodes of the same pixels.
    private static readonly string[] WebPEncodeHashes =
    [
        "aee50b622daeb145228aaf64fa83bd76b2d804c1e078bde7bb20415bfdfacfb4",
        "b13cf515d6a9c5cae4bb240069ac43e9a5e2d3edd43130652538b2572c2a38b5",
        "aa48fbd5578b1e0d9761ed0de48be0edd95a29d4a26b48cb42d40f5ac7603cbc",
    ];

    // SHA-256 of the decoded Rgba8 rows of the lossy, lossy-with-alpha and lossless stills, then of each animation frame;
    // libwebp 1.6.0's decoder gives the same rows for libwebp's encodes of the same pixels. The animation's first frame
    // decodes to the lossy still's rows.
    private static readonly string[] WebPDecodeHashes =
    [
        "32b25cdf7c3cfc9c96c246442762c81174a5930bb1e470620cb73b164a6c3697",
        "884db20d516a3fabb9457add1e28527d4ae125329c19cb31137f5a133e1340ac",
        "95bc4d4d30a1778d5d936078ead6b20832667f52954442fd4753950739222cdb",
        "32b25cdf7c3cfc9c96c246442762c81174a5930bb1e470620cb73b164a6c3697",
        "2a2c33f4642d0a1d06009afab028aa04ef82b9b219953246daa44de7c7ab535f",
        "7600d9fa684b3ccff09443bbeb45b0555c40fa627b1fd5b82692a16cfc080f90",
    ];

    // A 37x23 Rgba8 frame of gradients and an XOR pattern; frames 1 and 2 shift the red ramp and move a yellow block, and
    // the alpha variant ramps alpha from 0 at the top left corner to 255.
    private static PixelBuffer WebPSource(int frame, bool alpha)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            Span<byte> pixel = buffer.GetRow(0, y).Slice(x * 4, 4);
            bool block = frame > 0 && x >= 4 + frame * 5 && x < 12 + frame * 5 && y >= 6 && y < 14;
            pixel[0] = block ? (byte)250 : (byte)(x * 6 + frame * 16);
            pixel[1] = block ? (byte)250 : (byte)(y * 11 + x);
            pixel[2] = block ? (byte)20 : (byte)((x ^ y) * 9);
            pixel[3] = alpha ? (byte)Math.Min(255, (x + y) * 8) : (byte)255;
        }
        return buffer;
    }

    private static byte[] WebPEncodeOf(bool alpha, int frames, WebPEncoderOptions options)
    {
        List<EncodeFrame> list = [];
        try
        {
            for (int i = 0; i < frames; i++)
            {
                TimeSpan delay = frames > 1 ? TimeSpan.FromMilliseconds(WebPDelaysMs[i]) : TimeSpan.Zero;
                list.Add(new EncodeFrame(WebPSource(i, alpha), delay));
            }
            using MemoryStream output = new();
            new WebPCodec().Encode(list, output, options, CancellationToken.None);
            return output.ToArray();
        }
        finally
        {
            foreach (EncodeFrame frame in list)
                frame.Buffer.Dispose();
        }
    }

    private static string RowsHash(PixelBuffer buffer)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < buffer.Height; y++)
            hash.AppendData(buffer.GetRow(0, y));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // Decodes every frame of file, checks its header against the frame count and delays, and returns each frame's hash.
    private static List<string> WebPFrames(CheckContext context, string label, byte[] file, int frameCount, int loopCount)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using FrameCollector frames = new();
        ImageInfo info = new WebPCodec().DecodeFrames(source, new DecodeRequest(), frames, CancellationToken.None);
        context.Require(
            info.FrameCount == frameCount && frames.Sinks.Count == frameCount,
            $"{label}: {frames.Sinks.Count} frames"
        );
        if (frameCount > 1)
        {
            TimeSpan[] delays = [.. WebPDelaysMs.Select(ms => TimeSpan.FromMilliseconds(ms))];
            context.Require(
                info.Animation is { } a && a.LoopCount == loopCount && a.FrameDelays.SequenceEqual(delays),
                $"{label}: the animation differs"
            );
        }
        List<string> hashes = [];
        foreach (BufferSink sink in frames.Sinks)
        {
            using PixelBuffer frame = sink.TakeBuffer();
            context.Require(
                frame.Format == PixelFormat.Rgba8 && frame.Width == Width && frame.Height == Height,
                $"{label}: frame {hashes.Count} is {frame.Format} {frame.Width}x{frame.Height}"
            );
            hashes.Add(RowsHash(frame));
        }
        return hashes;
    }

    private static void WebPDecode(CheckContext context)
    {
        List<string> hashes =
        [
            .. WebPFrames(context, "lossy", WebPEncodeOf(false, 1, WebPLossy), 1, 0),
            .. WebPFrames(context, "alpha", WebPEncodeOf(true, 1, WebPLossy), 1, 0),
            .. WebPFrames(context, "lossless", WebPEncodeOf(false, 1, WebPLossless), 1, 0),
            .. WebPFrames(context, "animation", WebPEncodeOf(false, 3, WebPAnimated), 3, 3),
        ];
        context.Require(hashes.SequenceEqual(WebPDecodeHashes), $"the decodes hash {string.Join(", ", hashes)}");
    }

    private static void WebPEncode(CheckContext context)
    {
        byte[] lossy = WebPEncodeOf(false, 1, WebPLossy);
        byte[] lossless = WebPEncodeOf(false, 1, WebPLossless);
        byte[] animation = WebPEncodeOf(false, 3, WebPAnimated);
        string[] hashes = [.. new[] { lossy, lossless, animation }.Select(f => Convert.ToHexStringLower(SHA256.HashData(f)))];
        context.Require(hashes.SequenceEqual(WebPEncodeHashes), $"the encodes hash {string.Join(", ", hashes)}");

        WebPFrames(context, "lossy", lossy, 1, 0);
        WebPFrames(context, "animation", animation, 3, 3);
        using PixelBuffer source = WebPSource(0, alpha: false);
        using IByteSource stream = ByteSource.FromMemory(lossless);
        using PixelBuffer decoded = CodecRegistry.CreateDefault().DecodeToBuffer(stream, target: PixelFormat.Rgba8);
        RequireSameRows(context, "the lossless round trip", source, decoded, new RectI(0, 0, Width, Height));
    }

    private static void GifFrames(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(Convert.FromBase64String(FourFrameGif));
        using FrameCollector frames = new();

        ImageInfo info = CodecRegistry.CreateDefault().DecodeFrames(source, new DecodeRequest(), frames);

        TimeSpan[] delays = [.. FourFrameDelaysMs.Select(ms => TimeSpan.FromMilliseconds(ms))];
        context.Require(info.FrameCount == 4 && frames.Sinks.Count == 4, $"{frames.Sinks.Count} frames of {info.FrameCount}");
        context.Require(info.Animation is { LoopCount: 3 } a && a.FrameDelays.SequenceEqual(delays), "the animation differs");
        context.Require(frames.Delays.SequenceEqual(delays), "the frame delays differ");
        for (int i = 0; i < 4; i++)
        {
            using PixelBuffer frame = frames.Sinks[i].TakeBuffer();
            context.Require(frame.Format == PixelFormat.Rgba8 && frame.Width == 4 && frame.Height == 4, $"frame {i} header");
            string[] rows = FourFrameRows[i].Split(' ');
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                byte[] want = rows[y][x] switch
                {
                    'D' => [10, 20, 30, 255],
                    'R' => [200, 0, 0, 255],
                    'G' => [0, 200, 0, 255],
                    'B' => [0, 0, 200, 255],
                    _ => [0, 0, 0, 0],
                };
                ReadOnlySpan<byte> pixel = frame.GetRow(0, y).Slice(x * 4, 4);
                context.Require(pixel.SequenceEqual(want), $"frame {i} pixel ({x},{y}) is {string.Join(",", pixel.ToArray())}");
            }
        }
    }

    // SHA-256 of the 300-colour frame encoded with each quantizer, dither and palette mode, in GifEncodeOptions' order,
    // recorded under the JIT.
    private static readonly string[] GifOptionHashes =
    [
        "a6e31bfa95adc07b6ba4131d596809246e1869fa7592c0399cf88dc632f2ddf6",
        "4cdf9e356b5cbf886b009fb1f4ce500e3ed5c0e7b7d6496f9f5760c368e2d1cb",
        "d23236b6940fe33c119bd0901c70262f21de0d02a96f52f382a51846a081bab2",
        "11a6becef27e9b59e8dbfb7db38f4d1b861fb76b0b6bb94892a0475c0ce2e69f",
        "b65e5d7696a30e009469ceb5b78f3050dfa7a19b8036abfc61871b92baaf946d",
        "5c62d5d13668a981286e91062c5667e949b60c174400e561e965d4b1e2632af4",
        "fa69f7975f030209f14188cd2ff69e1540197467e549414b0417e73fc84fbc2d",
        "6b4859b1e824838d1fec0944b23739bff1dbf7276072e500a771d9c6f220160f",
        "4771e137249a2b43f2234c3d91b302f863f25179f3ed82b859ad9dcfd5d7ca22",
        "f5ef54f99657938159eca608ad96c19c29417dd4f8b816fc50f1b1593519c9c2",
        "9e7e81b1e8a3935eee6e08f25662f88f2a3439ebe9c6458c66be62af6f859710",
        "162286d5c57f1b736389cd5c4e5ed6030a7541d6e7b6c0ec6ffaac3574a7804f",
    ];

    private static readonly PaletteQuantizer[] Quantizers = [PaletteQuantizer.MedianCut, PaletteQuantizer.Wu];
    private static readonly PaletteDither[] Dithers = [PaletteDither.None, PaletteDither.FloydSteinberg, PaletteDither.Ordered];
    private static readonly GifPaletteMode[] PaletteModes = [GifPaletteMode.Local, GifPaletteMode.Global];
    private static readonly int[] ExactDelaysMs = [50, 120, 70];

    private static void GifEncodeOptions(CheckContext context)
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        int[] delaysMs = ExactDelaysMs;
        List<string> hashes = [];
        foreach (PaletteQuantizer quantizer in Quantizers)
        foreach (PaletteDither dither in Dithers)
        foreach (GifPaletteMode palette in PaletteModes)
        {
            string label = $"{quantizer}/{dither}/{palette}";
            var options = new GifEncoderOptions
            {
                Quantizer = quantizer,
                Dither = dither,
                Palette = palette,
                LoopCount = 3,
            };

            List<EncodeFrame> frames = [];
            try
            {
                for (int i = 0; i < 3; i++)
                    frames.Add(new EncodeFrame(ExactFrame(i), TimeSpan.FromMilliseconds(delaysMs[i])));
                using MemoryStream gif = new();
                registry.Encode("gif", frames, gif, options);

                using IByteSource source = ByteSource.FromMemory(gif.ToArray());
                using FrameCollector decoded = new();
                ImageInfo info = registry.DecodeFrames(source, new DecodeRequest(), decoded);
                TimeSpan[] delays = [.. delaysMs.Select(ms => TimeSpan.FromMilliseconds(ms))];
                context.Require(info.FrameCount == 3 && decoded.Sinks.Count == 3, $"{label}: {decoded.Sinks.Count} frames");
                context.Require(
                    info.Animation is { LoopCount: 3 } a && a.FrameDelays.SequenceEqual(delays),
                    $"{label}: the animation differs"
                );
                for (int i = 0; i < 3; i++)
                {
                    using PixelBuffer frame = decoded.Sinks[i].TakeBuffer();
                    context.Require(frame.Format == PixelFormat.Rgba8, $"{label}: frame {i} is {frame.Format}");
                    for (int y = 0; y < frame.Height; y++)
                    {
                        context.Require(
                            frame.GetRow(0, y).SequenceEqual(frames[i].Buffer.GetRow(0, y)),
                            $"{label}: frame {i} row {y} differs"
                        );
                    }
                }
            }
            finally
            {
                foreach (EncodeFrame frame in frames)
                    frame.Buffer.Dispose();
            }

            using PixelBuffer photo = ManyColours();
            using MemoryStream quantized = new();
            registry.Encode("gif", [new EncodeFrame(photo)], quantized, options);
            hashes.Add(Convert.ToHexStringLower(SHA256.HashData(quantized.ToArray())));
        }
        context.Require(hashes.SequenceEqual(GifOptionHashes), $"the encodes hash {string.Join(", ", hashes)}");
    }

    // Three 6x5 frames of the colours in Three: frame 1 adds a yellow 2x2 block and a transparent pixel at (0,0), and
    // frame 2 makes (0,0) opaque again and (5,4) black, so the encoder optimises frames and clears a pixel.
    private static PixelBuffer ExactFrame(int index)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(6, 5, PixelFormat.Rgba8);
        for (int y = 0; y < 5; y++)
        for (int x = 0; x < 6; x++)
        {
            (int r, int g, int b) = Three[(x + y) % 3];
            int a = 255;
            if (index > 0 && x is 2 or 3 && y is 1 or 2)
                (r, g, b) = (255, 255, 0);
            if (index == 1 && x == 0 && y == 0)
                (r, g, b, a) = (0, 0, 0, 0);
            if (index == 2 && x == 5 && y == 4)
                (r, g, b) = (0, 0, 0);
            Span<byte> pixel = buffer.GetRow(0, y).Slice(x * 4, 4);
            pixel[0] = (byte)r;
            pixel[1] = (byte)g;
            pixel[2] = (byte)b;
            pixel[3] = (byte)a;
        }
        return buffer;
    }

    // A 20x15 frame of 300 distinct opaque colours, more than a GIF palette holds.
    private static PixelBuffer ManyColours()
    {
        PixelBuffer buffer = PixelBuffer.Allocate(20, 15, PixelFormat.Rgba8);
        for (int i = 0; i < 300; i++)
        {
            Span<byte> pixel = buffer.GetRow(0, i / 20).Slice((i % 20) * 4, 4);
            pixel[0] = (byte)i;
            pixel[1] = (byte)(((i >> 8) * 128) + ((i * 3) & 63));
            pixel[2] = (byte)(i * 53);
            pixel[3] = 255;
        }
        return buffer;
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
