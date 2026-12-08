using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Tga;

// TGA decoding on hand-built files. Expected bytes are worked out by hand: Bgra8 for true colour and colour maps,
// Gray8 and GrayAlpha8 for gray. A 5-bit channel v widens to v * 255 / 31, truncating.
public sealed class TgaDecodeTests
{
    private const string Truncated = "tga.truncated";
    private const string CorruptRle = "tga.corrupt-rle";

    private static readonly TgaCodec Codec = new();

    private static readonly byte[] X = [0x11, 0x12, 0x13];
    private static readonly byte[] Y = [0x21, 0x22, 0x23];
    private static readonly byte[] Z = [0x31, 0x32, 0x33];

    private static readonly TgaFiles.Map TwoEntries = new(0, 24, [0x01, 0x02, 0x03, 0x0A, 0x0B, 0x0C]);

    private static (ImageInfo Info, MemoryPixelSink Sink) Decode(
        byte[] file,
        DecodeLimits? limits = null,
        CancellationToken ct = default
    )
    {
        var sink = new MemoryPixelSink();
        var request = new DecodeRequest { Limits = limits ?? DecodeLimits.Default };
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), request, sink, ct);
        return (info, sink);
    }

    private static ImageInfo Identify(byte[] file) => Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);

    // The positions the hook receives for one checkpoint id. With cancelAtCall above 0 the token is cancelled inside
    // that call, and the decode must then end with OperationCanceledException.
    private static List<long> Positions(string id, byte[] file, int cancelAtCall = 0)
    {
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != id)
                return;
            seen.Add(position);
            if (seen.Count == cancelAtCall)
                cts.Cancel();
        };
        try
        {
            if (cancelAtCall == 0)
                Decode(file, ct: cts.Token);
            else
                Assert.Throws<OperationCanceledException>(() => Decode(file, ct: cts.Token));
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        return seen;
    }

    private sealed record Variant(byte[] First, byte[] Second, byte[] Expected, PixelFormat Format, TgaFiles.Map? Map = null);

    // Two stored pixels of each type and depth, and the delivered bytes. The word 0xFC00 is red 31 under a top bit
    // that is ignored, 0x03E0 is green 31, and 0x4000 is red 16, which widens to 16 * 255 / 31 = 131 (bit replication
    // would give 132). A colour-mapped file stores the indices 1 and 0.
    private static Variant VariantOf(int type, int bits, int mapBits) =>
        (type, bits, mapBits) switch
        {
            (2, 24, _) => new(
                [0x10, 0x20, 0x30],
                [0x40, 0x50, 0x60],
                [0x10, 0x20, 0x30, 0xFF, 0x40, 0x50, 0x60, 0xFF],
                PixelFormat.Bgra8
            ),
            (2, 32, _) => new(
                [0x10, 0x20, 0x30, 0x80],
                [0x40, 0x50, 0x60, 0x00],
                [0x10, 0x20, 0x30, 0x80, 0x40, 0x50, 0x60, 0x00],
                PixelFormat.Bgra8
            ),
            (2, 16, _) => new([0x00, 0xFC], [0x00, 0x40], [0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0x83, 0xFF], PixelFormat.Bgra8),
            (2, 15, _) => new([0x00, 0xFC], [0xE0, 0x03], [0x00, 0x00, 0xFF, 0xFF, 0x00, 0xFF, 0x00, 0xFF], PixelFormat.Bgra8),
            (3, 8, _) => new([0x7F], [0x01], [0x7F, 0x01], PixelFormat.Gray8),
            (3, 16, _) => new([0x7F, 0x80], [0x01, 0xFF], [0x7F, 0x80, 0x01, 0xFF], PixelFormat.GrayAlpha8),
            (1, 8, 15) => new(
                [1],
                [0],
                [0x00, 0xFF, 0x00, 0xFF, 0x00, 0x00, 0xFF, 0xFF],
                PixelFormat.Bgra8,
                new(0, 15, [0x00, 0xFC, 0xE0, 0x03])
            ),
            (1, 8, 16) => new(
                [1],
                [0],
                [0x00, 0x00, 0x83, 0xFF, 0x00, 0x00, 0xFF, 0xFF],
                PixelFormat.Bgra8,
                new(0, 16, [0x00, 0xFC, 0x00, 0x40])
            ),
            (1, 8, 24) => new([1], [0], [0x0A, 0x0B, 0x0C, 0xFF, 0x01, 0x02, 0x03, 0xFF], PixelFormat.Bgra8, TwoEntries),
            (1, 8, 32) => new(
                [1],
                [0],
                [0x0A, 0x0B, 0x0C, 0x40, 0x01, 0x02, 0x03, 0x80],
                PixelFormat.Bgra8,
                new(0, 32, [0x01, 0x02, 0x03, 0x80, 0x0A, 0x0B, 0x0C, 0x40])
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

    [Theory]
    [InlineData(2, 24, 0)]
    [InlineData(2, 32, 0)]
    [InlineData(2, 16, 0)]
    [InlineData(2, 15, 0)]
    [InlineData(3, 8, 0)]
    [InlineData(3, 16, 0)]
    [InlineData(1, 8, 15)]
    [InlineData(1, 8, 16)]
    [InlineData(1, 8, 24)]
    [InlineData(1, 8, 32)]
    public void Types_and_depths_decode_to_their_formats(int type, int bits, int mapBits)
    {
        Variant v = VariantOf(type, bits, mapBits);
        byte[] raw = TgaFiles.Build(type, 2, 1, bits, [.. v.First, .. v.Second], map: v.Map);
        // The run-length twin: a run of one pixel, then a raw packet of one.
        byte[] packets = [.. TgaFiles.Run(1, v.First), .. TgaFiles.Raw(1, v.Second)];
        byte[] packed = TgaFiles.Build(type + 8, 2, 1, bits, packets, map: v.Map);

        foreach (byte[] file in new[] { raw, packed })
        {
            var (info, sink) = Decode(file);
            ImageInfo identified = Identify(file);

            Assert.Equal(v.Expected, sink.Pixels);
            Assert.Equal(v.Format, sink.Header!.Format);
            Assert.Equal(v.Format, info.PixelFormat);
            Assert.Equal(("tga", 2, 1), (info.FormatId, info.Width, info.Height));
            Assert.Equal(1, info.FrameCount);
            Assert.Empty(info.Warnings);
            Assert.Equal(
                (info.FormatId, info.Width, info.Height, info.PixelFormat, info.BitsPerSample, info.FrameCount),
                (
                    identified.FormatId,
                    identified.Width,
                    identified.Height,
                    identified.PixelFormat,
                    identified.BitsPerSample,
                    identified.FrameCount
                )
            );
            Assert.Empty(identified.Warnings);
        }
    }

    // List T (c). The stored pixels are 1, 2, 3, 4; a run-length file holds them in one raw packet that crosses the
    // row end.
    [Theory]
    [InlineData(TgaFiles.BottomLeft, false, new byte[] { 3, 4, 1, 2 })]
    [InlineData(TgaFiles.BottomRight, false, new byte[] { 4, 3, 2, 1 })]
    [InlineData(TgaFiles.TopLeft, false, new byte[] { 1, 2, 3, 4 })]
    [InlineData(TgaFiles.TopRight, false, new byte[] { 2, 1, 4, 3 })]
    [InlineData(TgaFiles.BottomLeft, true, new byte[] { 3, 4, 1, 2 })]
    [InlineData(TgaFiles.BottomRight, true, new byte[] { 4, 3, 2, 1 })]
    [InlineData(TgaFiles.TopLeft, true, new byte[] { 1, 2, 3, 4 })]
    [InlineData(TgaFiles.TopRight, true, new byte[] { 2, 1, 4, 3 })]
    public void The_four_origins_are_honoured(int origin, bool runLength, byte[] expected)
    {
        byte[] stored = [1, 2, 3, 4];
        byte[] file = runLength
            ? TgaFiles.Build(11, 2, 2, 8, TgaFiles.Raw(4, stored), origin)
            : TgaFiles.Build(3, 2, 2, 8, stored, origin);

        var (info, sink) = Decode(file);

        Assert.Equal(expected, sink.Pixels);
        Assert.Empty(info.Warnings);
    }

    // List T (c) at more than one byte per pixel: a mirrored row keeps each pixel's bytes in order.
    [Fact]
    public void A_right_to_left_row_mirrors_whole_pixels()
    {
        byte[] colour = TgaFiles.Build(2, 3, 1, 24, [.. X, .. Y, .. Z], TgaFiles.TopRight);
        byte[] grayAlpha = TgaFiles.Build(3, 2, 1, 16, [0x01, 0x02, 0x03, 0x04], TgaFiles.TopRight);

        Assert.Equal<byte>([.. Z, 0xFF, .. Y, 0xFF, .. X, 0xFF], Decode(colour).Sink.Pixels);
        Assert.Equal<byte>([0x03, 0x04, 0x01, 0x02], Decode(grayAlpha).Sink.Pixels);
    }

    // List T (e).
    [Fact]
    public void A_packet_crosses_a_row_end()
    {
        byte[] file = TgaFiles.Build(10, 3, 2, 24, [.. TgaFiles.Run(4, X), .. TgaFiles.Raw(2, [.. Y, .. Z])]);

        var (info, sink) = Decode(file);

        Assert.Equal<byte>([.. X, 0xFF, .. X, 0xFF, .. X, 0xFF, .. X, 0xFF, .. Y, 0xFF, .. Z, 0xFF], sink.Pixels);
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void A_bottom_up_RLE_file_decodes_band_by_band()
    {
        var packets = new List<byte>();
        for (int r = 0; r < 600; r++)
            packets.AddRange(TgaFiles.Run(2, (byte)(r % 251)));
        byte[] file = TgaFiles.Build(11, 2, 600, 8, [.. packets], TgaFiles.BottomLeft);

        var (info, sink) = Decode(file);

        var expected = new byte[2 * 600];
        for (int y = 0; y < 600; y++)
            expected.AsSpan(y * 2, 2).Fill((byte)((599 - y) % 251));
        Assert.Equal(expected, sink.Pixels);
        Assert.Equal(600, sink.RowsWritten);
        Assert.Equal(256, sink.LargestWrite);
        Assert.Empty(info.Warnings);
    }

    // The stored row r holds r % 251 and (r + 1) % 251; the display row y is the stored row 599 - y, mirrored.
    [Fact]
    public void A_bottom_up_raw_file_decodes_band_by_band()
    {
        var stored = new byte[2 * 600];
        for (int r = 0; r < 600; r++)
        {
            stored[r * 2] = (byte)(r % 251);
            stored[(r * 2) + 1] = (byte)((r + 1) % 251);
        }
        byte[] file = TgaFiles.Build(3, 2, 600, 8, stored, TgaFiles.BottomRight);

        var (info, sink) = Decode(file);

        var expected = new byte[2 * 600];
        for (int y = 0; y < 600; y++)
        {
            expected[y * 2] = (byte)((600 - y) % 251);
            expected[(y * 2) + 1] = (byte)((599 - y) % 251);
        }
        Assert.Equal(expected, sink.Pixels);
        Assert.Equal(256, sink.LargestWrite);
        Assert.Empty(info.Warnings);
    }

    // 30,000 pixels in raw packets of 128, three bytes each: the packets pass the end of the 65,536-byte input buffer
    // inside a pixel. The stored pixel k holds k, k / 256 and 7k.
    [Theory]
    [InlineData(TgaFiles.TopLeft)]
    [InlineData(TgaFiles.BottomLeft)]
    public void Packets_longer_than_the_input_buffer_decode(int origin)
    {
        const int Width = 300;
        const int Height = 100;
        var packets = new List<byte>();
        for (int k = 0; k < Width * Height; k++)
        {
            if (k % 128 == 0)
                packets.Add((byte)(Math.Min(128, (Width * Height) - k) - 1));
            packets.AddRange([(byte)k, (byte)(k >> 8), (byte)(k * 7)]);
        }
        byte[] file = TgaFiles.Build(10, Width, Height, 24, [.. packets], origin);

        var (info, sink) = Decode(file);

        Assert.True(packets.Count > 65_536);
        var expected = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        {
            int storedRow = origin == TgaFiles.TopLeft ? y : Height - 1 - y;
            for (int x = 0; x < Width; x++)
            {
                int k = (storedRow * Width) + x;
                byte[] pixel = [(byte)k, (byte)(k >> 8), (byte)(k * 7), 0xFF];
                pixel.CopyTo(expected, ((y * Width) + x) * 4);
            }
        }
        Assert.Equal(expected, sink.Pixels);
        Assert.Empty(info.Warnings);
    }

    // List T (d): the index i reads the entry i - first, and an index outside the map is opaque black.
    [Fact]
    public void A_colour_map_may_start_past_zero()
    {
        var map = new TgaFiles.Map(2, 24, [0x01, 0x02, 0x03, 0x0A, 0x0B, 0x0C]);
        byte[] raw = TgaFiles.Build(1, 4, 1, 8, [2, 3, 1, 4], map: map);
        byte[] packed = TgaFiles.Build(9, 4, 1, 8, TgaFiles.Raw(4, 2, 3, 1, 4), map: map);

        byte[] expected = [0x01, 0x02, 0x03, 0xFF, 0x0A, 0x0B, 0x0C, 0xFF, 0x00, 0x00, 0x00, 0xFF, 0x00, 0x00, 0x00, 0xFF];
        Assert.Equal(expected, Decode(raw).Sink.Pixels);
        Assert.Equal(expected, Decode(packed).Sink.Pixels);
    }

    // A map of 300 entries from index 200 on: an 8-bit index reaches its first 56 entries, and no entry at all once
    // the first index passes 255.
    [Fact]
    public void A_colour_map_longer_than_the_indices_reach_decodes()
    {
        var entries = new byte[300 * 3];
        for (int e = 0; e < 300; e++)
            entries[e * 3] = (byte)(e + 1);
        byte[] reached = TgaFiles.Build(1, 3, 1, 8, [199, 200, 255], map: new(200, 24, entries));
        byte[] unreached = TgaFiles.Build(1, 2, 1, 8, [0, 255], map: new(256, 24, entries));

        Assert.Equal<byte>([0, 0, 0, 0xFF, 1, 0, 0, 0xFF, 56, 0, 0, 0xFF], Decode(reached).Sink.Pixels);
        Assert.Equal<byte>([0, 0, 0, 0xFF, 0, 0, 0, 0xFF], Decode(unreached).Sink.Pixels);
    }

    // List T (b): the attributes types 0, 1 and 2 say the alpha holds nothing, 3 and 4 that it does; type 4's colour
    // samples are delivered as stored. A file with no extension area keeps its alpha.
    [Theory]
    [InlineData(0, 0xFF)]
    [InlineData(1, 0xFF)]
    [InlineData(2, 0xFF)]
    [InlineData(3, 0x80)]
    [InlineData(4, 0x80)]
    [InlineData(null, 0x80)]
    public void The_attributes_type_decides_alpha(int? attributes, byte alpha)
    {
        byte[] image = TgaFiles.Build(2, 1, 1, 32, [0x10, 0x20, 0x30, 0x80]);
        byte[] file = attributes is null ? image : TgaFiles.WithFooter(image, attributes);

        var (info, sink) = Decode(file);

        Assert.Equal<byte>([0x10, 0x20, 0x30, alpha], sink.Pixels);
        Assert.Equal(PixelFormat.Bgra8, info.PixelFormat);
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void A_footer_without_an_extension_area_keeps_alpha()
    {
        byte[] file = TgaFiles.WithFooter(TgaFiles.Build(10, 1, 1, 32, TgaFiles.Run(1, 0x10, 0x20, 0x30, 0x80)));

        Assert.Equal<byte>([0x10, 0x20, 0x30, 0x80], Decode(file).Sink.Pixels);
    }

    // The attributes type speaks for every alpha a file stores: a 16-bit gray pixel's and a 32-bit map entry's too.
    [Fact]
    public void The_attributes_type_covers_gray_alpha_and_map_entries()
    {
        byte[] gray = TgaFiles.Build(3, 1, 1, 16, [0x7F, 0x80]);
        var map = new TgaFiles.Map(0, 32, [0x01, 0x02, 0x03, 0x80]);
        byte[] mapped = TgaFiles.Build(9, 1, 1, 8, TgaFiles.Run(1, 0), map: map);

        Assert.Equal<byte>([0x7F, 0xFF], Decode(TgaFiles.WithFooter(gray, 0)).Sink.Pixels);
        Assert.Equal<byte>([0x7F, 0x80], Decode(TgaFiles.WithFooter(gray, 3)).Sink.Pixels);
        Assert.Equal<byte>([0x01, 0x02, 0x03, 0xFF], Decode(TgaFiles.WithFooter(mapped, 2)).Sink.Pixels);
        Assert.Equal<byte>([0x01, 0x02, 0x03, 0x80], Decode(TgaFiles.WithFooter(mapped, 3)).Sink.Pixels);
    }

    private static byte[] Refused(string name)
    {
        byte[] four = [1, 2, 3, 4];
        var map = new TgaFiles.Map(0, 24, new byte[12]);
        return name switch
        {
            "type-32" => TgaFiles.Build(32, 2, 2, 8, four, map: map),
            "type-33" => TgaFiles.Build(33, 2, 2, 8, four, map: map),
            "interleave-two-way" => TgaFiles.Build(3, 2, 2, 8, four, TgaFiles.TopLeft | 0x40),
            "interleave-four-way" => TgaFiles.Build(3, 2, 2, 8, four, TgaFiles.BottomLeft | 0x80),
            "type-0" => TgaFiles.Build(0, 2, 2, 8, four),
            "type-4" => TgaFiles.Build(4, 2, 2, 8, four),
            "type-12" => TgaFiles.Build(12, 2, 2, 8, four),
            "mapped-without-a-map" => TgaFiles.Build(1, 2, 2, 8, four),
            "mapped-with-an-empty-map" => TgaFiles.Build(9, 2, 2, 8, four, map: new(0, 24, [])),
            "map-entry-of-8-bits" => TgaFiles.Build(1, 2, 2, 8, four, map: new(0, 8, [1, 2, 3, 4])),
            "map-type-2" => TgaFiles.Build(3, 2, 2, 8, four, map: map with { Type = 2 }),
            "depth-12" => TgaFiles.Build(2, 2, 2, 12, new byte[8]),
            "colour-at-8-bits" => TgaFiles.Build(2, 2, 2, 8, four),
            "gray-at-24-bits" => TgaFiles.Build(3, 2, 2, 24, new byte[12]),
            // Valid files the codec does not read: the indices of a colour-mapped image in two bytes.
            "index-of-15-bits" => TgaFiles.Build(1, 2, 2, 15, new byte[8], map: map),
            "index-of-16-bits" => TgaFiles.Build(1, 2, 2, 16, new byte[8], map: map),
            "packed-index-of-16-bits" => TgaFiles.Build(9, 2, 2, 16, new byte[8], map: map),
            "zero-width" => TgaFiles.Build(3, 0, 2, 8, four),
            "zero-height" => TgaFiles.Build(3, 2, 0, 8, four),
            "ten-bytes" => TgaFiles.Build(3, 2, 2, 8, four)[..10],
            "empty" => [],
            // The file ends inside the second of the map's four entries.
            "cut-map" => TgaFiles.Build(1, 2, 2, 8, [], map: map)[..(TgaFiles.HeaderBytes + 4)],
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }

    // List T (f) and (g).
    [Theory]
    [InlineData("type-32", true)]
    [InlineData("type-33", true)]
    [InlineData("interleave-two-way", true)]
    [InlineData("interleave-four-way", true)]
    [InlineData("index-of-15-bits", true)]
    [InlineData("index-of-16-bits", true)]
    [InlineData("packed-index-of-16-bits", true)]
    [InlineData("type-0", false)]
    [InlineData("type-4", false)]
    [InlineData("type-12", false)]
    [InlineData("mapped-without-a-map", false)]
    [InlineData("mapped-with-an-empty-map", false)]
    [InlineData("map-entry-of-8-bits", false)]
    [InlineData("map-type-2", false)]
    [InlineData("depth-12", false)]
    [InlineData("colour-at-8-bits", false)]
    [InlineData("gray-at-24-bits", false)]
    [InlineData("zero-width", false)]
    [InlineData("zero-height", false)]
    [InlineData("ten-bytes", false)]
    [InlineData("empty", false)]
    [InlineData("cut-map", false)]
    public void Refusals_are_typed(string name, bool unsupported)
    {
        byte[] file = Refused(name);
        var sink = new MemoryPixelSink();
        Type expected = unsupported ? typeof(UnsupportedFormatException) : typeof(MalformedFileException);

        Assert.Throws(expected, () => Identify(file));
        Assert.Throws(expected, () => Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default));
        Assert.Null(sink.Header);
    }

    private sealed record Damaged(byte[] File, byte[] Pixels, string? Code, int At = 0, bool Structural = false);

    private static Damaged DamagedCase(string name)
    {
        // Sixteen 24-bit pixels: pixel k holds 3k + 1, 3k + 2 and 3k + 3.
        byte[] sixteen = [.. Enumerable.Range(1, 48).Select(v => (byte)v)];
        var ten = new byte[64];
        for (int k = 0; k < 10; k++)
            ((byte[])[(byte)((3 * k) + 1), (byte)((3 * k) + 2), (byte)((3 * k) + 3), 0xFF]).CopyTo(ten, k * 4);
        byte[] x = [.. X, 0xFF];
        byte[] y = [.. Y, 0xFF];
        byte[] z = [.. Z, 0xFF];
        return name switch
        {
            // A raw 4x4 file cut 30 bytes into its pixels: ten whole pixels.
            "raw-cut" => new(TgaFiles.Build(2, 4, 4, 24, sixteen[..30]), ten, Truncated, 48, Structural: true),
            // One byte more is no further pixel.
            "raw-cut-in-a-pixel" => new(TgaFiles.Build(2, 4, 4, 24, sixteen[..31]), ten, Truncated, 49, Structural: true),
            // Stored order decides what is kept: 1 and 2 are the bottom row, 3 starts the top row, both mirrored.
            "raw-cut-bottom-right" => new(
                TgaFiles.Build(3, 2, 2, 8, [1, 2, 3], TgaFiles.BottomRight),
                [0, 3, 2, 1],
                Truncated,
                21,
                Structural: true
            ),
            // A colour-mapped row cut after three indices: the fourth pixel is zero, not the colour of index 0.
            "raw-mapped-cut" => new(
                TgaFiles.Build(1, 2, 2, 8, [1, 0, 1], map: TwoEntries),
                [0x0A, 0x0B, 0x0C, 0xFF, 0x01, 0x02, 0x03, 0xFF, 0x0A, 0x0B, 0x0C, 0xFF, 0, 0, 0, 0],
                Truncated,
                27,
                Structural: true
            ),
            "raw-without-pixels" => new(TgaFiles.Build(2, 2, 2, 32, []), new byte[16], Truncated, 18, Structural: true),
            // A run of three, then a raw packet of five that the file holds two pixels and one byte of.
            "packet-cut" => new(
                TgaFiles.Build(10, 4, 2, 24, [.. TgaFiles.Run(3, X), 4, .. Y, .. Z, 0x41]),
                [.. x, .. x, .. x, .. y, .. z, .. new byte[12]],
                Truncated,
                30
            ),
            // A raw packet of two 16-bit pixels that the file holds one pixel and one byte of.
            "packet-cut-at-16-bits" => new(
                TgaFiles.Build(10, 2, 1, 16, [0x01, 0x00, 0xFC, 0x00]),
                [0x00, 0x00, 0xFF, 0xFF, 0, 0, 0, 0],
                Truncated,
                22
            ),
            // A run whose pixel is cut paints nothing.
            "run-cut" => new(TgaFiles.Build(10, 2, 1, 24, [0x81, 0x11, 0x12]), new byte[8], Truncated, 21),
            "data-ends-between-packets" => new(TgaFiles.Build(11, 3, 1, 8, TgaFiles.Run(2, 7)), [7, 7, 0], Truncated, 20),
            // Bottom-up, so the first pass finds the damage: 1 and 2 are the bottom row and 3 starts the top row.
            "bottom-up-packet-cut" => new(
                TgaFiles.Build(11, 2, 2, 8, [3, 1, 2, 3], TgaFiles.BottomLeft),
                [3, 0, 1, 2],
                Truncated,
                22
            ),
            // A 2x1 file whose run holds five pixels keeps two.
            "run-too-long" => new(TgaFiles.Build(10, 2, 1, 24, TgaFiles.Run(5, X)), [.. x, .. x], CorruptRle, 18),
            // The raw packet at byte 20 holds four pixels where two are left.
            "raw-too-long" => new(
                TgaFiles.Build(11, 3, 1, 8, [.. TgaFiles.Run(1, 9), .. TgaFiles.Raw(4, 1, 2, 3, 4)]),
                [9, 1, 2],
                CorruptRle,
                20
            ),
            "bottom-up-run-too-long" => new(
                TgaFiles.Build(11, 2, 2, 8, TgaFiles.Run(5, 7), TgaFiles.BottomLeft),
                [7, 7, 7, 7],
                CorruptRle,
                18
            ),
            // Complete up to the last pixel, with no footer.
            "whole-raw" => new(TgaFiles.Build(3, 2, 1, 8, [5, 6]), [5, 6], null),
            "whole-run-length" => new(TgaFiles.Build(11, 2, 1, 8, TgaFiles.Run(2, 5)), [5, 5], null),
            // What follows the last pixel is not read as a packet.
            "whole-run-length-with-more-bytes" => new(
                TgaFiles.Build(11, 2, 1, 8, [.. TgaFiles.Run(2, 5), 0x85, 1]),
                [5, 5],
                null
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }

    [Theory]
    [InlineData("raw-cut")]
    [InlineData("raw-cut-in-a-pixel")]
    [InlineData("raw-cut-bottom-right")]
    [InlineData("raw-mapped-cut")]
    [InlineData("raw-without-pixels")]
    [InlineData("packet-cut")]
    [InlineData("packet-cut-at-16-bits")]
    [InlineData("run-cut")]
    [InlineData("data-ends-between-packets")]
    [InlineData("bottom-up-packet-cut")]
    [InlineData("run-too-long")]
    [InlineData("raw-too-long")]
    [InlineData("bottom-up-run-too-long")]
    [InlineData("whole-raw")]
    [InlineData("whole-run-length")]
    [InlineData("whole-run-length-with-more-bytes")]
    public void Cut_and_corrupt_pixel_data_recover(string name)
    {
        Damaged damaged = DamagedCase(name);

        var (info, sink) = Decode(damaged.File);
        ImageInfo identified = Identify(damaged.File);

        Assert.Equal(damaged.Pixels, sink.Pixels);
        if (damaged.Code is null)
        {
            Assert.Empty(info.Warnings);
            Assert.Empty(identified.Warnings);
            return;
        }
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(damaged.Code, warning.Code);
        if (damaged.Code == Truncated)
            Assert.EndsWith($" at byte {damaged.At}", warning.Message, StringComparison.Ordinal);
        else
            Assert.Contains($" at byte {damaged.At} ", warning.Message, StringComparison.Ordinal);
        if (damaged.Structural)
            Assert.Equal(warning, Assert.Single(identified.Warnings));
        else
            Assert.Empty(identified.Warnings);
    }

    [Theory]
    [InlineData(".tga", 2, 24, 1, 1, 0, true)]
    [InlineData(".icb", 10, 32, 1, 1, 0, true)]
    [InlineData(".vda", 3, 8, 1, 1, 0, true)]
    [InlineData(".vst", 11, 16, 1, 1, 0, true)]
    [InlineData(".TGA", 2, 15, 1, 1, 0, true)]
    [InlineData(".tga", 1, 8, 1, 1, 1, true)]
    [InlineData(".png", 2, 24, 1, 1, 0, false)]
    [InlineData(".tga", 2, 12, 1, 1, 0, false)]
    [InlineData(".tga", 0, 24, 1, 1, 0, false)]
    [InlineData(".tga", 32, 8, 1, 1, 1, false)]
    [InlineData(".tga", 2, 24, 0, 1, 0, false)]
    [InlineData(".tga", 2, 24, 1, 0, 0, false)]
    [InlineData(".tga", 2, 24, 1, 1, 2, false)]
    public void Sniffing_needs_the_extension(
        string extension,
        int type,
        int bits,
        int width,
        int height,
        int mapType,
        bool expected
    )
    {
        var map = new TgaFiles.Map(0, 24, new byte[3]) { Type = mapType };
        byte[] file = TgaFiles.Build(type, width, height, bits, new byte[4], map: mapType == 0 ? null : map);
        ReadOnlySpan<byte> head = file.AsSpan(0, Codec.SniffLength);

        Assert.Equal(TgaFiles.HeaderBytes, Codec.SniffLength);
        Assert.False(Codec.Sniff(head));
        Assert.False(Codec.Sniff(file));
        Assert.Equal(expected, Codec.SniffWithHint(head, extension));
        Assert.False(Codec.SniffWithHint(head[..^1], extension));
    }

    // The size fields are 16 bits, so a side passes its limit alone only under a lowered limit.
    [Theory]
    [InlineData(65_535, 65_535, 2_147_483_648, true)]
    [InlineData(101, 1, 2_147_483_648, true, 100, 65_535)]
    [InlineData(1, 101, 2_147_483_648, true, 65_535, 100)]
    [InlineData(100, 100, 39_999, false)]
    public void Limits_are_checked_before_allocation(
        int width,
        int height,
        long maxDecompressedBytes,
        bool identifyRefuses,
        int maxWidth = 65_535,
        int maxHeight = 65_535
    )
    {
        byte[] file = TgaFiles.Build(2, width, height, 32, identifyRefuses ? [] : new byte[width * height * 4]);
        var limits = DecodeLimits.Default with
        {
            MaxDecompressedBytes = maxDecompressedBytes,
            MaxWidth = maxWidth,
            MaxHeight = maxHeight,
        };
        var sink = new MemoryPixelSink();
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            if (identifyRefuses)
                Assert.Throws<ImageLimitExceededException>(() => Codec.Identify(ByteSource.FromMemory(file), limits, default));
            else
                Assert.Equal(width, Codec.Identify(ByteSource.FromMemory(file), limits, default).Width);
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, sink, default)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Null(sink.Header);
        Assert.True(largest <= 65_536, $"A buffer of {largest} bytes was acquired.");
    }

    // The charge is the bytes delivered: four for a colour pixel, two for gray with alpha, one for gray.
    [Theory]
    [InlineData(2, 32, 40_000)]
    [InlineData(10, 24, 40_000)]
    [InlineData(3, 16, 20_000)]
    [InlineData(11, 8, 10_000)]
    public void Delivered_bytes_are_charged_by_the_pixel_format(int type, int bits, long delivered)
    {
        byte[] file = TgaFiles.Build(type, 100, 100, bits, []);

        Assert.Equal(100, Decode(file, DecodeLimits.Default with { MaxDecompressedBytes = delivered }).Sink.RowsWritten);
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode(file, DecodeLimits.Default with { MaxDecompressedBytes = delivered - 1 })
        );
    }

    [Fact]
    public void Cancellation_is_checked_per_band_and_per_megabyte()
    {
        byte[] raw = TgaFiles.Build(3, 1, 600, 8, new byte[600]);
        // 4,096 x 1,100 gray pixels in raw packets of 128: 35,200 packets of 129 bytes, 4,540,800 bytes. The first
        // pass checks at the first packet end 1,048,576 bytes or more past its last check: 8,129 packets each time.
        var packets = new byte[35_200 * 129];
        for (int at = 0; at < packets.Length; at += 129)
            packets[at] = 127;
        byte[] bottomUp = TgaFiles.Build(11, 4096, 1100, 8, packets, TgaFiles.BottomLeft);
        byte[] topDown = TgaFiles.Build(11, 4096, 1100, 8, packets, TgaFiles.TopLeft);

        Assert.Equal([0, 256, 512], Positions(CodecCheckpoints.TgaBand, raw));
        Assert.Equal([0, 256, 512, 768, 1024], Positions(CodecCheckpoints.TgaBand, bottomUp));
        Assert.Equal([1_048_641, 2_097_282, 3_145_923, 4_194_564], Positions(CodecCheckpoints.TgaRleScan, bottomUp));
        Assert.Equal(2, Positions(CodecCheckpoints.TgaRleScan, bottomUp, cancelAtCall: 2).Count);
        Assert.Equal(3, Positions(CodecCheckpoints.TgaBand, bottomUp, cancelAtCall: 3).Count);
        // A top-down file needs no first pass.
        Assert.Empty(Positions(CodecCheckpoints.TgaRleScan, topDown));
        Assert.Equal(2, Positions(CodecCheckpoints.TgaBand, topDown, cancelAtCall: 2).Count);
    }

    // Spec section 3: Identify reads the header with its colour-map specification, and may read the footer. The
    // image id is never read, and the extension area only by a decode whose pixels hold alpha.
    [Fact]
    public void Identify_reads_the_header_the_map_size_and_the_footer()
    {
        byte[] id = [.. "conformance"u8];
        byte[] file = TgaFiles.WithFooter(TgaFiles.Build(2, 100, 100, 32, new byte[40_000], imageId: id), attributes: 3);
        long footer = file.Length - TgaFiles.FooterBytes;
        long attributes = footer - 1;
        using var identified = new RecordingByteSource(ByteSource.FromMemory(file));
        using var decoded = new RecordingByteSource(ByteSource.FromMemory(file));

        ImageInfo info = Codec.Identify(identified, DecodeLimits.Default, default);
        Codec.Decode(decoded, new DecodeRequest(), new MemoryPixelSink(), default);

        Assert.Equal((100, 100), (info.Width, info.Height));
        Assert.NotEmpty(identified.Reads);
        Assert.All(
            identified.Reads,
            read =>
                Assert.True(read.Offset + read.Count <= TgaFiles.HeaderBytes || read.Offset >= footer, $"read at {read.Offset}")
        );
        Assert.Contains(decoded.Reads, read => read.Offset <= attributes && attributes < read.Offset + read.Count);
        Assert.DoesNotContain(
            decoded.Reads,
            read => read.Offset < TgaFiles.HeaderBytes + id.Length && read.Offset + read.Count > TgaFiles.HeaderBytes
        );
    }

    // An image with no alpha has no use for the attributes type, so its decode reads nothing past the pixel data.
    [Fact]
    public void A_decode_without_alpha_leaves_the_footer_unread()
    {
        byte[] image = TgaFiles.Build(2, 2, 2, 24, new byte[12]);
        using var source = new RecordingByteSource(ByteSource.FromMemory(TgaFiles.WithFooter(image, attributes: 0)));

        Codec.Decode(source, new DecodeRequest(), new MemoryPixelSink(), default);

        Assert.All(source.Reads, read => Assert.True(read.Offset + read.Count <= image.Length, $"read at {read.Offset}"));
    }

    [Fact]
    public void The_codec_describes_itself()
    {
        Assert.Equal("tga", Codec.Format.Id);
        Assert.Equal([".tga", ".icb", ".vda", ".vst"], Codec.Format.Extensions);
        Assert.Equal(["image/x-tga", "image/x-targa"], Codec.Format.MimeTypes);
        Assert.True(Codec.Capabilities.HasFlag(CodecCapabilities.Decode));
        Assert.False(Codec.Capabilities.HasFlag(CodecCapabilities.MultiFrameDecode));
        Assert.Equal(MetadataSupport.None, Codec.MetadataSupport);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.Decode(
                ByteSource.FromMemory(Array.Empty<byte>()),
                new DecodeRequest { Frame = 1 },
                new MemoryPixelSink(),
                default
            )
        );
    }
}
