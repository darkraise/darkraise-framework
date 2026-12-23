using System.Buffers;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.IO.Bits;
using Darkraise.IO.Compression;
using Darkraise.IO.Containers;

namespace Darkraise.AotTests.Modules;

// The TIFF codec under NativeAOT: the directory walk, page tags and metadata of a big-endian file of two pages, the first
// 3x2 RGB at 16 bits with orientation 6, XMP and an Exif directory, the second 1x1 gray; the decode of LZW tiles with
// the predictor, a Group 4 page and a JPEG strip, from files built here; and the encoder's round trip.
internal static class TiffChecks
{
    private const string Module = "Imaging/Codecs/Tiff";

    private static readonly byte[] Sample = Convert.FromHexString(
        "4D4D002A00000008000C01000003000000010003000001010003000000010002000001020003000000030000009E0103000300000001"
            + "000100000106000300000001000200000111000400000001000000F001120003000000010006000001150003000000010003000001"
            + "160003000000010002000001170004000000010000002402BC000100000025000000A48769000400000001000000CA000001140010"
            + "001000103C783A786D706D65746120786D6C6E733A783D2761646F62653A6E733A6D6574612F272F3E0000019003000200000014"
            + "000000DC00000000323032363A31323A32322031303A30303A303000000102030405060708090A0B0C0D0E0F1011121314151617"
            + "18191A1B1C1D1E1F2021222300090100000300000001000100000101000300000001000100000102000300000001000800000103"
            + "000300000001000100000106000300000001000100000111000400000001000001860115000300000001000100000116000300"
            + "000001000100000117000400000001000000010000000080"
    );

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "TIFF identify reads pages, tags and metadata", Identify));
        checks.Add(new(Module, "TIFF decodes LZW tiles, Group 4 and a JPEG strip", Decode));
        checks.Add(new(Module, "TIFF encode round-trips every compression", Encode));
    }

    private static void Identify(CheckContext context)
    {
        var codec = new TiffCodec();
        context.Require(codec.Sniff(Sample), "the sample's header was not sniffed");
        ImageInfo info;
        using (IByteSource source = ByteSource.FromMemory(Sample))
            info = codec.Identify(source, DecodeLimits.Default, CancellationToken.None);

        context.Require(info.Width == 3 && info.Height == 2, $"size {info.Width}x{info.Height}, not 3x2");
        context.Require(info.PixelFormat == PixelFormat.Rgb16, $"format {info.PixelFormat}, not Rgb16");
        context.Require(info.BitsPerSample == 16, $"{info.BitsPerSample} bits a sample, not 16");
        context.Require(info.FrameCount == 2, $"{info.FrameCount} pages, not 2");
        context.Require(info.Orientation == 6, $"orientation {info.Orientation}, not 6");
        context.Require(
            info.Xmp is { } xmp && xmp.AsSpan().SequenceEqual("<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"u8),
            "the XMP packet was not read as stored"
        );
        context.Require(info.Exif is { Length: > 8 } exif && exif.AsSpan().StartsWith("MM\0*"u8), "no big-endian EXIF block");
        context.Require(info.IccProfile is null && info.Iptc is null, "a block the sample does not hold was read");

        byte[] oldJpeg = (byte[])Sample.Clone();
        oldJpeg[0x37] = 6;
        try
        {
            using IByteSource source = ByteSource.FromMemory(oldJpeg);
            codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
            context.Require(false, "old-style JPEG was not refused");
        }
        catch (UnsupportedFormatException e)
        {
            context.Require(e.Message.Contains("Compression 6", StringComparison.Ordinal), e.Message);
        }
    }

    private static void Decode(CheckContext context)
    {
        var codec = new TiffCodec();

        // 20x18 RGB in four 16x16 LZW tiles, each row differenced by the horizontal predictor.
        var tiles = new byte[4][];
        for (int tile = 0; tile < 4; tile++)
        {
            var output = new ArrayBufferWriter<byte>();
            var encoder = new LzwEncoder(LzwOptions.Tiff, output);
            var row = new byte[16 * 3];
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    for (int c = 0; c < 3; c++)
                        row[(x * 3) + c] = TileSample((tile % 2 * 16) + x, (tile / 2 * 16) + y, c);
                }

                for (int i = row.Length - 1; i >= 3; i--)
                    row[i] = (byte)(row[i] - row[i - 3]);
                encoder.Encode(row);
            }

            encoder.Finish();
            tiles[tile] = output.WrittenSpan.ToArray();
        }

        byte[] lzw = Build(
            ifd =>
            {
                ifd.Add(256, 3, [20]);
                ifd.Add(257, 3, [18]);
                ifd.Add(258, 3, [8, 8, 8]);
                ifd.Add(259, 3, [5]);
                ifd.Add(262, 3, [2]);
                ifd.Add(277, 3, [3]);
                ifd.Add(317, 3, [2]);
                ifd.Add(322, 3, [16]);
                ifd.Add(323, 3, [16]);
            },
            324,
            325,
            tiles
        );
        using (PixelBuffer image = Decoded(codec, lzw, PixelFormat.Rgb8, 20, 18, context))
        {
            for (int y = 0; y < 18; y++)
            {
                ReadOnlySpan<byte> row = image.GetRow(0, y);
                for (int x = 0; x < 20; x++)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        if (row[(x * 3) + c] != TileSample(x, y, c))
                        {
                            context.Require(false, $"LZW tiles: sample {c} of ({x}, {y}) is {row[(x * 3) + c]}");
                            return;
                        }
                    }
                }
            }
        }

        // 32x4 Group 4 in WhiteIsZero: the first line a white and a black pixel in turn, in horizontal mode, each later
        // line equal to it, one vertical-mode-0 bit a change, then the end of the block.
        var fax = new ArrayBufferWriter<byte>();
        var bits = new MsbBitWriter(fax);
        for (int pair = 0; pair < 16; pair++)
        {
            bits.Write(0b001, 3);
            bits.Write(0b000111, 6);
            bits.Write(0b010, 3);
        }

        for (int change = 0; change < 3 * 32; change++)
            bits.Write(1, 1);
        bits.Write(1, 12);
        bits.Write(1, 12);
        bits.PadToByte(false);
        bits.Flush();
        byte[] g4 = Build(
            ifd =>
            {
                ifd.Add(256, 3, [32]);
                ifd.Add(257, 3, [4]);
                ifd.Add(258, 3, [1]);
                ifd.Add(259, 3, [4]);
                ifd.Add(262, 3, [0]);
                ifd.Add(278, 3, [4]);
            },
            273,
            279,
            [fax.WrittenSpan.ToArray()]
        );
        using (PixelBuffer image = Decoded(codec, g4, PixelFormat.Gray8, 32, 4, context))
        {
            for (int y = 0; y < 4; y++)
            {
                ReadOnlySpan<byte> row = image.GetRow(0, y);
                for (int x = 0; x < 32; x++)
                {
                    if (row[x] != (x % 2 == 0 ? 255 : 0))
                    {
                        context.Require(false, $"Group 4: pixel ({x}, {y}) is {row[x]}");
                        return;
                    }
                }
            }
        }

        // A 4:2:0 JPEG strip of 16x16 in YCbCr gives the pixels the JPEG codec gives for the same stream.
        using var gradient = PixelBuffer.Allocate(16, 16, PixelFormat.Rgb8);
        for (int y = 0; y < 16; y++)
        {
            Span<byte> row = gradient.GetRow(0, y);
            for (int x = 0; x < 48; x++)
                row[x] = (byte)((x * 5) + (y * 11));
        }

        var jpegCodec = new JpegCodec();
        using var jpeg = new MemoryStream();
        jpegCodec.Encode([new EncodeFrame(gradient)], jpeg, new JpegEncoderOptions(), CancellationToken.None);
        byte[] stream = jpeg.ToArray();
        byte[] strip = Build(
            ifd =>
            {
                ifd.Add(256, 3, [16]);
                ifd.Add(257, 3, [16]);
                ifd.Add(258, 3, [8, 8, 8]);
                ifd.Add(259, 3, [7]);
                ifd.Add(262, 3, [6]);
                ifd.Add(277, 3, [3]);
                ifd.Add(278, 3, [16]);
                ifd.Add(530, 3, [2, 2]);
            },
            273,
            279,
            [stream]
        );
        using PixelBuffer fromTiff = Decoded(codec, strip, PixelFormat.Rgb8, 16, 16, context);
        using var direct = new BufferSink();
        using (IByteSource source = ByteSource.FromMemory(stream))
            jpegCodec.Decode(source, new DecodeRequest(), direct, CancellationToken.None);
        using PixelBuffer expected = direct.TakeBuffer();
        context.Require(expected.Format == PixelFormat.Rgb8, $"the JPEG decoded as {expected.Format}");
        for (int y = 0; y < 16; y++)
        {
            if (!fromTiff.GetRow(0, y)[..48].SequenceEqual(expected.GetRow(0, y)[..48]))
            {
                context.Require(false, $"JPEG strip: row {y} differs from the JPEG codec's");
                return;
            }
        }
    }

    private static void Encode(CheckContext context)
    {
        var codec = new TiffCodec();
        TiffCompression[] compressions =
        [
            TiffCompression.None,
            TiffCompression.PackBits,
            TiffCompression.Lzw,
            TiffCompression.Zip,
        ];
        foreach (PixelFormat format in (PixelFormat[])[PixelFormat.Rgba16, PixelFormat.Gray8])
        {
            using var image = PixelBuffer.Allocate(7, 5, format);
            for (int y = 0; y < 5; y++)
            {
                Span<byte> row = image.GetRow(0, y);
                for (int i = 0; i < row.Length; i++)
                    row[i] = (byte)((i * 37) ^ (y * 101));
            }

            foreach (TiffCompression compression in compressions)
            {
                using var file = new MemoryStream();
                codec.Encode(
                    [new EncodeFrame(image)],
                    file,
                    new TiffEncoderOptions { Compression = compression },
                    CancellationToken.None
                );
                using PixelBuffer decoded = Decoded(codec, file.ToArray(), format, 7, 5, context);
                for (int y = 0; y < 5; y++)
                {
                    if (!decoded.GetRow(0, y).SequenceEqual(image.GetRow(0, y)))
                    {
                        context.Require(false, $"{format} in {compression}: row {y} did not round-trip");
                        return;
                    }
                }
            }
        }
    }

    private static byte TileSample(int x, int y, int c) => (byte)((x * 13) + (y * 7) + (c * 50));

    private static PixelBuffer Decoded(
        TiffCodec codec,
        byte[] file,
        PixelFormat format,
        int width,
        int height,
        CheckContext context
    )
    {
        using var sink = new BufferSink();
        using (IByteSource source = ByteSource.FromMemory(file))
            codec.Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        PixelBuffer image = sink.TakeBuffer();
        context.Require(
            image.Format == format && image.Width == width && image.Height == height,
            $"decoded {image.Width}x{image.Height} {image.Format}, not {width}x{height} {format}"
        );
        return image;
    }

    // A little-endian file of one directory, its segments after it in order.
    internal static byte[] Build(Action<TiffIfdBuilder> tags, ushort offsetsTag, ushort countsTag, byte[][] segments)
    {
        var writer = new TiffIfdWriter(littleEndian: true);
        TiffIfdBuilder ifd = writer.AddIfd();
        tags(ifd);
        ifd.Add(offsetsTag, 4, new ulong[segments.Length]);
        ifd.Add(countsTag, 4, [.. segments.Select(segment => (ulong)segment.Length)]);
        TiffLayout placed = writer.Layout(8);
        var offsets = new ulong[segments.Length];
        long at = placed.TotalSize;
        for (int i = 0; i < segments.Length; i++)
        {
            offsets[i] = (ulong)at;
            at += segments[i].Length;
        }

        writer.SetValues(offsetsTag, offsets);
        var file = new byte[at];
        writer.WriteTo(file, withHeader: true);
        long position = placed.TotalSize;
        foreach (byte[] segment in segments)
        {
            segment.CopyTo(file, position);
            position += segment.Length;
        }

        return file;
    }
}
