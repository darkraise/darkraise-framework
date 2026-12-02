using System.Buffers.Binary;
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
