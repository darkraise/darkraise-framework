using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Bmp;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using PointI = Darkraise.Imaging.Primitives.PointI;

namespace Darkraise.Imaging.Tests.Codecs.Ico;

// Encoding icons and cursors: one entry per frame in the order given, PNG entries from PngThreshold up and bitmap
// entries with their AND mask below it, the cursor hotspots, and the refusals. Pixels are B, G, R, A.
public sealed class IcoEncoderTests
{
    private const int HeaderBytes = IcoFiles.HeaderBytes;
    private const int EntryBytes = IcoFiles.EntryBytes;
    private const int BitmapHeaderBytes = IcoFiles.BitmapHeaderBytes;
    private const int Width = 33;
    private const int Height = 17;

    private static readonly IcoCodec Ico = new();
    private static readonly CurCodec Cur = new();
    private static readonly int[] SetSides = [16, 32, 48, 256];

    // Multiplying by an odd number permutes 24 bits, so every k gives another colour.
    private static uint Colour(int k) => (uint)(k * 0x3B5F17) & 0xFFFFFF;

    private static uint Many(int x, int y) =>
        ((uint)((x * 7) + (y * 3)) & 0xFF) << 16 | ((uint)((x * 5) ^ (y * 11)) & 0xFF) << 8 | ((uint)(x + (y * 13)) & 0xFF);

    // Both sides of each rule the masks follow: 0 and 1 for a 32-bit entry, 127 and 128 for the others.
    private static uint Alpha(int x, int y) =>
        ((x + y) % 6) switch
        {
            0 => 0u,
            1 => 1u,
            2 => 127u,
            3 => 128u,
            4 => 254u,
            _ => 255u,
        };

    private static uint WithAlpha(int x, int y) => Many(x, y) | Alpha(x, y) << 24;

    // Straight Bgra8 rows from 0xAARRGGBB values; y = 0 is the top row.
    private static byte[] Pixels(int width, int height, Func<int, int, uint> argb)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            BinaryPrimitives.WriteUInt32LittleEndian(pixels.AsSpan(((y * width) + x) * 4), argb(x, y));
        return pixels;
    }

    private static byte[] SwapRedAndBlue(byte[] pixels)
    {
        byte[] copy = [.. pixels];
        for (int i = 0; i < copy.Length; i += 4)
            (copy[i], copy[i + 2]) = (copy[i + 2], copy[i]);
        return copy;
    }

    private static EncodeFrame Frame(byte[] pixels, int width, int height, PixelFormat? format = null) =>
        new(PixelBuffer.Wrap(pixels, width, height, format ?? PixelFormat.Bgra8, width * 4));

    private static EncodeFrame Square(int side) => Frame(Pixels(side, side, WithAlpha), side, side);

    private static byte[] Encode(
        IImageCodec codec,
        IEnumerable<EncodeFrame> frames,
        EncoderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        using var output = new MemoryStream();
        codec.Encode(frames, output, options, cancellationToken);
        return output.ToArray();
    }

    private static IconDirectory Directory(byte[] file) =>
        IconDirectory.Read(ByteSource.FromMemory(file), DecodeLimits.Default, default);

    // The Bgra8 pixels of the frame that decodes directory entry `entry`, which must decode without a warning.
    private static byte[] DecodedEntry(IImageCodec codec, byte[] file, int entry, int width, int height)
    {
        IconEntry listed = Directory(file).Entries[entry];
        var sink = new MemoryPixelSink();
        ImageInfo info = codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Frame = listed.Frame }, sink, default);
        Assert.Empty(info.Warnings);
        Assert.Equal((width, height), (sink.Size.Width, sink.Size.Height));
        return sink.Pixels;
    }

    private static uint U32(byte[] file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset));

    private static int U16(byte[] file, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset));

    private static int EntryAt(int index) => HeaderBytes + (EntryBytes * index);

    private static byte[] Payload(byte[] file, int index)
    {
        int entry = EntryAt(index);
        return file.AsSpan((int)U32(file, entry + 12), (int)U32(file, entry + 8)).ToArray();
    }

    private static byte[] PngOf(EncodeFrame frame)
    {
        using var output = new MemoryStream();
        new PngCodec().Encode([frame], output, new PngEncoderOptions(), default);
        return output.ToArray();
    }

    private static void AssertSameBytes(byte[] expected, byte[] actual) => Assert.True(expected.AsSpan().SequenceEqual(actual));

    [Fact]
    public void Frames_are_written_in_the_order_given()
    {
        EncodeFrame[] frames = [.. SetSides.Select(Square)];

        byte[] file = Encode(Ico, frames, new IcoEncoderOptions());

        Assert.Equal(0, U16(file, 0));
        Assert.Equal(1, U16(file, 2));
        Assert.Equal(4, U16(file, 4));
        IconDirectory directory = Directory(file);
        Assert.False(directory.IsCursor);
        Assert.Equal(SetSides, directory.Entries.Select(e => e.Width).ToArray());
        Assert.Equal(SetSides, directory.Entries.Select(e => e.Height).ToArray());
        Assert.Equal(new[] { false, false, false, true }, directory.Entries.Select(e => e.IsPng).ToArray());
        Assert.Equal(new[] { 3, 2, 1, 0 }, directory.Entries.Select(e => e.Frame).ToArray());
        int end = EntryAt(4);
        for (int k = 0; k < 4; k++)
        {
            int entry = EntryAt(k);
            int side = SetSides[k];
            Assert.Equal((byte)side, file[entry]);
            Assert.Equal((byte)side, file[entry + 1]);
            Assert.Equal(0, file[entry + 2]);
            Assert.Equal(0, file[entry + 3]);
            Assert.Equal(1, U16(file, entry + 4));
            Assert.Equal(32, U16(file, entry + 6));
            // The payloads follow the directory in the same order, with no byte between them.
            Assert.Equal((uint)end, U32(file, entry + 12));
            end += (int)U32(file, entry + 8);
            AssertSameBytes(Pixels(side, side, WithAlpha), DecodedEntry(Ico, file, k, side, side));
        }
        Assert.Equal(file.Length, end);
    }

    [Theory]
    [InlineData(256, new[] { false, false, false, true })]
    [InlineData(48, new[] { false, false, true, true })]
    [InlineData(17, new[] { false, true, true, true })]
    [InlineData(1, new[] { true, true, true, true })]
    [InlineData(null, new[] { false, false, false, false })]
    public void PngThreshold_chooses_the_entry_kind(int? threshold, bool[] png)
    {
        EncodeFrame[] frames = [.. SetSides.Select(Square)];

        byte[] file = Encode(Ico, frames, new IcoEncoderOptions { PngThreshold = threshold });

        IconDirectory directory = Directory(file);
        Assert.Equal(png, directory.Entries.Select(e => e.IsPng).ToArray());
        Assert.Equal(SetSides, directory.Entries.Select(e => e.Width).ToArray());
        for (int k = 0; k < 4; k++)
        {
            int side = SetSides[k];
            Assert.Equal((byte)side, file[EntryAt(k)]);
            Assert.Equal((byte)side, file[EntryAt(k) + 1]);
            if (png[k])
                AssertSameBytes(PngOf(frames[k]), Payload(file, k));
            else
                Assert.Equal(BitmapHeaderBytes, (int)U32(Payload(file, k), 0));
            AssertSameBytes(Pixels(side, side, WithAlpha), DecodedEntry(Ico, file, k, side, side));
        }
        // 256 does not fit the directory's size bytes: it is stored as 0.
        Assert.Equal((0, 0), ((int)file[EntryAt(3)], (int)file[EntryAt(3) + 1]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(257)]
    [InlineData(-1)]
    public void A_PngThreshold_outside_1_to_256_is_refused(int threshold)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new IcoEncoderOptions { PngThreshold = threshold });
        Assert.Throws<ArgumentOutOfRangeException>(() => new CurEncoderOptions { PngThreshold = threshold });
    }

    // Either side reaching the threshold makes the entry a PNG.
    [Theory]
    [InlineData(20, 60, true)]
    [InlineData(60, 20, true)]
    [InlineData(47, 47, false)]
    public void The_longer_side_is_held_to_the_threshold(int width, int height, bool png)
    {
        byte[] pixels = Pixels(width, height, WithAlpha);

        byte[] file = Encode(Ico, [Frame(pixels, width, height)], new IcoEncoderOptions { PngThreshold = 48 });

        Assert.Equal(png, Directory(file).Entries[0].IsPng);
        AssertSameBytes(pixels, DecodedEntry(Ico, file, 0, width, height));
    }

    [Fact]
    public void The_default_options_are_Argb32_with_PNG_entries_from_256()
    {
        var options = new CurEncoderOptions();

        Assert.Equal(IconDepth.Argb32, options.Depth);
        Assert.Equal(0, (int)IconDepth.Argb32);
        Assert.Equal(256, options.PngThreshold);
        Assert.Equal(PaletteQuantizer.MedianCut, options.Quantizer);
        Assert.Equal(PaletteDither.None, options.Dither);
        Assert.Empty(options.Hotspots);
        Assert.Equal(
            new[] { "Argb32", "Rgb24", "Indexed8", "Indexed4", "Indexed1" },
            Enum.GetValues<IconDepth>().Select(d => d.ToString()).ToArray()
        );
    }

    private static (
        IconDepth Depth,
        Func<int, int, uint> Argb,
        int Colours,
        PaletteQuantizer Quantizer,
        PaletteDither Dither
    ) Case(string name) =>
        name switch
        {
            "argb32" => (IconDepth.Argb32, WithAlpha, 0, default, default),
            "argb32-transparent" => (IconDepth.Argb32, Many, 0, default, default),
            "rgb24" => (IconDepth.Rgb24, WithAlpha, 0, default, default),
            "indexed8-256" => (
                IconDepth.Indexed8,
                (x, y) => Colour(((y * Width) + x) % 256) | Alpha(x, y) << 24,
                256,
                default,
                default
            ),
            "indexed4-16" => (IconDepth.Indexed4, (x, y) => Colour((x + (y * 5)) % 16) | Alpha(x, y) << 24, 16, default, default),
            "indexed1-2" => (IconDepth.Indexed1, (x, y) => Colour((x + y) % 2) | Alpha(x, y) << 24, 2, default, default),
            "indexed8-many" => (IconDepth.Indexed8, WithAlpha, 256, default, default),
            "indexed4-many" => (IconDepth.Indexed4, WithAlpha, 16, default, default),
            "indexed1-many" => (IconDepth.Indexed1, WithAlpha, 2, default, default),
            "indexed4-wu-diffused" => (IconDepth.Indexed4, WithAlpha, 16, PaletteQuantizer.Wu, PaletteDither.FloydSteinberg),
            "indexed8-ordered" => (IconDepth.Indexed8, WithAlpha, 256, PaletteQuantizer.MedianCut, PaletteDither.Ordered),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    [Theory]
    [InlineData("argb32")]
    [InlineData("argb32-transparent")]
    [InlineData("rgb24")]
    [InlineData("indexed8-256")]
    [InlineData("indexed4-16")]
    [InlineData("indexed1-2")]
    [InlineData("indexed8-many")]
    [InlineData("indexed4-many")]
    [InlineData("indexed1-many")]
    [InlineData("indexed4-wu-diffused")]
    [InlineData("indexed8-ordered")]
    public void Depths_write_their_masks(string name)
    {
        (IconDepth depth, Func<int, int, uint> argb, int colours, PaletteQuantizer quantizer, PaletteDither dither) = Case(name);
        byte[] pixels = Pixels(Width, Height, argb);
        int bits = depth switch
        {
            IconDepth.Argb32 => 32,
            IconDepth.Rgb24 => 24,
            IconDepth.Indexed8 => 8,
            IconDepth.Indexed4 => 4,
            _ => 1,
        };
        var options = new IcoEncoderOptions
        {
            Depth = depth,
            Quantizer = quantizer,
            Dither = dither,
        };

        byte[] file = Encode(Ico, [Frame(pixels, Width, Height)], options);

        // The directory entry and the 40-byte header, whose height counts the colour rows and the mask rows.
        int entry = EntryAt(0);
        Assert.Equal((Width, Height), ((int)file[entry], (int)file[entry + 1]));
        Assert.Equal(bits < 8 ? 1 << bits : 0, file[entry + 2]);
        Assert.Equal((1, bits), (U16(file, entry + 4), U16(file, entry + 6)));
        byte[] payload = Payload(file, 0);
        int stride = ((Width * bits) + 31) / 32 * 4;
        int maskStride = (Width + 31) / 32 * 4;
        int palette = bits <= 8 ? 4 << bits : 0;
        Assert.Equal(BitmapHeaderBytes + palette + ((stride + maskStride) * Height), payload.Length);
        Assert.Equal(BitmapHeaderBytes, (int)U32(payload, 0));
        Assert.Equal((Width, 2 * Height), ((int)U32(payload, 4), (int)U32(payload, 8)));
        Assert.Equal((1, bits), (U16(payload, 12), U16(payload, 14)));
        Assert.Equal(0u, U32(payload, 16));
        Assert.Equal((uint)((stride + maskStride) * Height), U32(payload, 20));
        Assert.All(payload[24..BitmapHeaderBytes], b => Assert.Equal(0, b));

        // Below 32 bits the mask hides a pixel of alpha under 128; at 32 bits it mirrors alpha 0.
        int maskOffset = BitmapHeaderBytes + palette + (stride * Height);
        byte[] expected = bits >= 24 ? [.. pixels] : BmpEncoderTests.Reduced(pixels, Width, Height, colours, quantizer, dither);
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            byte alpha = pixels[(((y * Width) + x) * 4) + 3];
            bool hidden = bits == 32 ? alpha == 0 : alpha < 128;
            int at = maskOffset + ((Height - 1 - y) * maskStride) + (x >> 3);
            Assert.Equal(hidden, (payload[at] & (0x80 >> (x & 7))) != 0);
            if (bits < 32)
                expected[(((y * Width) + x) * 4) + 3] = hidden ? (byte)0 : (byte)255;
        }
        AssertSameBytes(expected, DecodedEntry(Ico, file, 0, Width, Height));

        // An image whose colours fit the palette keeps them all.
        if (name is "indexed8-256" or "indexed4-16" or "indexed1-2")
        {
            byte[] exact = [.. pixels];
            for (int i = 3; i < exact.Length; i += 4)
                exact[i] = exact[i] < 128 ? (byte)0 : (byte)255;
            AssertSameBytes(exact, expected);
        }
    }

    [Theory]
    [InlineData(IconDepth.Argb32)]
    [InlineData(IconDepth.Rgb24)]
    [InlineData(IconDepth.Indexed8)]
    [InlineData(IconDepth.Indexed1)]
    public void An_Rgba8_frame_or_a_wider_stride_gives_the_same_bytes(IconDepth depth)
    {
        byte[] bgra = Pixels(Width, Height, WithAlpha);
        var options = new IcoEncoderOptions { Depth = depth };
        byte[] file = Encode(Ico, [Frame(bgra, Width, Height)], options);

        byte[] rgba = Encode(Ico, [Frame(SwapRedAndBlue(bgra), Width, Height, PixelFormat.Rgba8)], options);

        int wide = (Width * 4) + 12;
        var padded = new byte[wide * Height];
        Array.Fill(padded, (byte)0xEE);
        for (int y = 0; y < Height; y++)
            bgra.AsSpan(y * Width * 4, Width * 4).CopyTo(padded.AsSpan(y * wide));
        using PixelBuffer buffer = PixelBuffer.Wrap(padded, Width, Height, PixelFormat.Bgra8, wide);
        byte[] strided = Encode(Ico, [new EncodeFrame(buffer)], options);

        AssertSameBytes(file, rgba);
        AssertSameBytes(file, strided);
    }

    [Fact]
    public void An_Rgba8_frame_gives_the_same_PNG_entry_pixels()
    {
        byte[] bgra = Pixels(Width, Height, WithAlpha);

        byte[] file = Encode(
            Ico,
            [Frame(SwapRedAndBlue(bgra), Width, Height, PixelFormat.Rgba8)],
            new IcoEncoderOptions { PngThreshold = 1 }
        );

        Assert.True(Directory(file).Entries[0].IsPng);
        AssertSameBytes(bgra, DecodedEntry(Ico, file, 0, Width, Height));
    }

    [Fact]
    public void Cursors_carry_their_hotspots()
    {
        EncodeFrame[] frames = [Square(16), Square(32)];
        PointI[] hotspots = [new(1, 2), new(3, 4)];

        byte[] file = Encode(Cur, frames, new CurEncoderOptions { Hotspots = hotspots });

        Assert.Equal(2, U16(file, 2));
        IconDirectory directory = Directory(file);
        Assert.True(directory.IsCursor);
        Assert.Equal(hotspots, directory.Entries.Select(e => e.Hotspot).ToArray());
        Assert.Equal((1, 2), (U16(file, EntryAt(0) + 4), U16(file, EntryAt(0) + 6)));
        Assert.Equal((3, 4), (U16(file, EntryAt(1) + 4), U16(file, EntryAt(1) + 6)));
        AssertSameBytes(Pixels(16, 16, WithAlpha), DecodedEntry(Cur, file, 0, 16, 16));
        AssertSameBytes(Pixels(32, 32, WithAlpha), DecodedEntry(Cur, file, 1, 32, 32));

        // The last pixel of a frame is inside it.
        byte[] corner = Encode(Cur, [Square(16)], new CurEncoderOptions { Hotspots = [new PointI(15, 15)] });
        Assert.Equal(new PointI(15, 15), Directory(corner).Entries[0].Hotspot);
    }

    [Theory]
    [InlineData("empty-list")]
    [InlineData("icon-options")]
    [InlineData("base-options")]
    public void A_cursor_without_hotspots_writes_zero_for_each(string name)
    {
        EncoderOptions options = name switch
        {
            "empty-list" => new CurEncoderOptions(),
            "icon-options" => new IcoEncoderOptions(),
            _ => new EncoderOptions(),
        };

        byte[] file = Encode(Cur, [Square(16), Square(32)], options);

        Assert.Equal(2, U16(file, 2));
        Assert.Equal(new PointI[2], Directory(file).Entries.Select(e => e.Hotspot).ToArray());
        AssertSameBytes(Encode(Cur, [Square(16), Square(32)], new CurEncoderOptions()), file);
    }

    // An icon has no hotspot: the list of cursor options is not read, and the entries hold the planes and bit count.
    [Fact]
    public void An_icon_given_cursor_options_writes_an_icon()
    {
        EncodeFrame[] frames = [Square(16)];

        byte[] file = Encode(Ico, frames, new CurEncoderOptions { Hotspots = [new PointI(3, 4)], Depth = IconDepth.Rgb24 });

        AssertSameBytes(Encode(Ico, frames, new IcoEncoderOptions { Depth = IconDepth.Rgb24 }), file);
        Assert.Equal((1, 24), (U16(file, EntryAt(0) + 4), U16(file, EntryAt(0) + 6)));
    }

    [Fact]
    public void Base_options_encode_as_the_defaults()
    {
        EncodeFrame[] frames = [Square(16), Square(256)];

        AssertSameBytes(Encode(Ico, frames, new IcoEncoderOptions()), Encode(Ico, frames, new EncoderOptions()));
    }

    [Theory]
    [InlineData("depth")]
    [InlineData("quantizer")]
    [InlineData("dither")]
    [InlineData("cursor-depth")]
    public void Options_refuse_undefined_values(string name)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            name switch
            {
                "depth" => new IcoEncoderOptions { Depth = (IconDepth)99 },
                "quantizer" => new IcoEncoderOptions { Quantizer = (PaletteQuantizer)9 },
                "dither" => new IcoEncoderOptions { Dither = (PaletteDither)9 },
                "cursor-depth" => new CurEncoderOptions { Depth = (IconDepth)(-1) },
                _ => throw new InvalidOperationException(name),
            }
        );
    }

    [Fact]
    public void A_null_hotspot_list_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new CurEncoderOptions { Hotspots = null! });
    }

    [Theory]
    [InlineData("wide")]
    [InlineData("tall")]
    [InlineData("gray8")]
    [InlineData("empty")]
    [InlineData("second-frame-gray8")]
    [InlineData("second-frame-wide")]
    [InlineData("hotspots-short")]
    [InlineData("hotspots-long")]
    [InlineData("hotspot-right")]
    [InlineData("hotspot-below")]
    [InlineData("hotspot-negative")]
    [InlineData("hotspot-second-frame")]
    [InlineData("too-many")]
    public void Refused_encodes_write_nothing(string name)
    {
        EncodeFrame frame = Square(16);
        EncodeFrame gray = new(PixelBuffer.Wrap(new byte[256], 16, 16, PixelFormat.Gray8, 16));
        EncodeFrame wide = Frame(Pixels(257, 16, WithAlpha), 257, 16);
        EncodeFrame tall = Frame(Pixels(16, 257, WithAlpha), 16, 257);
        (IImageCodec Codec, IEnumerable<EncodeFrame> Frames, EncoderOptions Options) refused = name switch
        {
            "wide" => (Ico, new[] { wide }, new IcoEncoderOptions()),
            "tall" => (Ico, new[] { tall }, new IcoEncoderOptions { PngThreshold = null }),
            "gray8" => (Ico, new[] { gray }, new IcoEncoderOptions()),
            "empty" => (Cur, Array.Empty<EncodeFrame>(), new CurEncoderOptions()),
            "second-frame-gray8" => (Ico, new[] { frame, gray }, new IcoEncoderOptions()),
            "second-frame-wide" => (Cur, new[] { frame, wide }, new CurEncoderOptions()),
            "hotspots-short" => (Cur, new[] { frame, frame }, new CurEncoderOptions { Hotspots = [new PointI(1, 1)] }),
            "hotspots-long" => (Cur, new[] { frame }, new CurEncoderOptions { Hotspots = [new PointI(1, 1), new PointI(2, 2)] }),
            "hotspot-right" => (Cur, new[] { frame }, new CurEncoderOptions { Hotspots = [new PointI(16, 0)] }),
            "hotspot-below" => (Cur, new[] { frame }, new CurEncoderOptions { Hotspots = [new PointI(0, 16)] }),
            "hotspot-negative" => (Cur, new[] { frame }, new CurEncoderOptions { Hotspots = [new PointI(-1, 0)] }),
            "hotspot-second-frame" => (
                Cur,
                new[] { Square(32), frame },
                new CurEncoderOptions { Hotspots = [new PointI(20, 20), new PointI(20, 20)] }
            ),
            // The directory counts its entries in 16 bits.
            "too-many" => (Ico, Enumerable.Repeat(Frame(new byte[4], 1, 1), 65_536), (EncoderOptions)new IcoEncoderOptions()),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() => refused.Codec.Encode(refused.Frames, output, refused.Options, default));

        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Null_arguments_are_refused()
    {
        using var output = new MemoryStream();
        EncodeFrame[] frames = [Square(16)];
        foreach (IImageCodec codec in new IImageCodec[] { Ico, Cur })
        {
            Assert.Throws<ArgumentNullException>(() => codec.Encode(null!, output, new EncoderOptions(), default));
            Assert.Throws<ArgumentNullException>(() => codec.Encode(frames, null!, new EncoderOptions(), default));
            Assert.Throws<ArgumentNullException>(() => codec.Encode(frames, output, null!, default));
        }
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void The_codecs_report_what_they_encode()
    {
        foreach (IImageCodec codec in new IImageCodec[] { Ico, Cur })
        {
            Assert.Equal(
                CodecCapabilities.Decode
                    | CodecCapabilities.Encode
                    | CodecCapabilities.MultiFrameDecode
                    | CodecCapabilities.MultiFrameEncode,
                codec.Capabilities
            );
            Assert.Equal(new[] { PixelFormat.Bgra8, PixelFormat.Rgba8 }, codec.EncodeFormats);
        }
    }

    // The caller may reuse or release a frame's buffer once the encoder asks for the next frame.
    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public void Each_frame_is_read_before_the_next_one_is_asked_for(int? threshold)
    {
        static IEnumerable<EncodeFrame> Once()
        {
            foreach (int side in SetSides)
            {
                byte[] copy = Pixels(side, side, WithAlpha);
                using (PixelBuffer buffer = PixelBuffer.Wrap(copy, side, side, PixelFormat.Bgra8, side * 4))
                    yield return new EncodeFrame(buffer);
                Array.Clear(copy);
            }
        }

        byte[] file = Encode(Ico, Once(), new IcoEncoderOptions { PngThreshold = threshold });

        for (int k = 0; k < 4; k++)
            AssertSameBytes(Pixels(SetSides[k], SetSides[k], WithAlpha), DecodedEntry(Ico, file, k, SetSides[k], SetSides[k]));
    }

    [Theory]
    [InlineData(IconDepth.Argb32)]
    [InlineData(IconDepth.Rgb24)]
    [InlineData(IconDepth.Indexed8)]
    public void Encoding_checks_cancellation_per_band(IconDepth depth)
    {
        byte[] pixels = Pixels(256, 256, (x, y) => Colour((x + y) % 200) | 0xFF000000u);
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != CodecCheckpoints.IcoEncodeBand)
                return;
            seen.Add(position);
            cts.Cancel();
        };
        try
        {
            var options = new IcoEncoderOptions { Depth = depth, PngThreshold = null };
            using var output = new MemoryStream();
            Assert.ThrowsAny<OperationCanceledException>(() => Ico.Encode([Frame(pixels, 256, 256)], output, options, cts.Token));
            Assert.Equal(0, output.Length);
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L], seen);
    }

    // One band check for each bitmap entry, none for a PNG entry.
    [Fact]
    public void An_uncancelled_encode_checks_each_bitmap_entry()
    {
        var seen = new List<long>();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint == CodecCheckpoints.IcoEncodeBand)
                seen.Add(position);
        };
        try
        {
            Encode(Ico, [.. SetSides.Select(Square)], new IcoEncoderOptions());
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        Assert.Equal([0L, 0L, 0L], seen);
    }

    [Fact]
    public void A_cancelled_token_stops_the_encode_before_a_PNG_entry()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var output = new MemoryStream();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Ico.Encode([Square(16)], output, new IcoEncoderOptions { PngThreshold = 1 }, cts.Token)
        );

        Assert.Equal(0, output.Length);
    }
}
