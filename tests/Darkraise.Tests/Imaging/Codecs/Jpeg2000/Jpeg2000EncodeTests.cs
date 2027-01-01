using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class Jpeg2000EncodeTests
{
    private static readonly Jpeg2000Codec Codec = new();

    private static readonly byte[] Exif = [.. "II*\0"u8, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] Xmp = [.. "<x:xmpmeta/>"u8];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The hash is of the file that opj_decompress 2.5.4 decoded to the samples Picture makes.
    [Theory]
    [InlineData("Gray8", "ac1dfc33d7b595e9bc0dff617ba01e0d1d6015819137348d63e74507e8bf3dcb")]
    [InlineData("Gray16", "eb4f677e03f4b5e7b6272e8e4be211c276a943755e59cb5ca2b304022eb74f65")]
    [InlineData("GrayAlpha8", "4b21fb424c7d1683a2d02139ae98ca42af2bd14dc564a94f0e40ae9734fdc393")]
    [InlineData("GrayAlpha16", "8f119ac464210bce019873f199e7ec6e75851ff944e1f3f513ff599bb13e3d3f")]
    [InlineData("Rgb8", "05da16abc8c82bd5549103ef6587134713b15e9104fd796b840c2a709718ae9a")]
    [InlineData("Rgb16", "5ddc5f1e171887e00299c459b8b0e5e1f066af575361cb9f6358f6bbc6b053a7")]
    [InlineData("Rgba8", "54a8f14cb332c102c897916eee9900943a207d5741cf259740304272c82e84d4")]
    [InlineData("Rgba16", "9d7720fb224c600c9ff4b3961a9d3c5fc483a057e5cd1390eafbc400fcc5cb69")]
    [InlineData("Bgra8", "d0a85ad36c784cf2f9c5ea96713eb69630bab56a65f6709c24ed4c821d07daa7")]
    [InlineData("Bgra16", "b6f7783155b7830105eb86c394a0c5fd309ca69e9ed2ea788b132b4f3e4f41a0")]
    public void Every_format_comes_back_exactly(string name, string sha256)
    {
        PixelFormat format = Format(name);
        using PixelBuffer picture = Picture(61, 47, format);

        byte[] file = Encode(picture);

        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(file)));
        using PixelBuffer back = Decode(file, format);
        AssertSame(picture, back);
    }

    [Theory]
    [InlineData(Jpeg2000Progression.LayerResolution, 0, 5)]
    [InlineData(Jpeg2000Progression.ResolutionLayer, 64, 5)]
    [InlineData(Jpeg2000Progression.ResolutionPosition, 65, 3)]
    [InlineData(Jpeg2000Progression.PositionComponent, 100, 32)]
    [InlineData(Jpeg2000Progression.ComponentPosition, 200, 0)]
    public void Tiles_levels_and_orders_come_back_exactly(Jpeg2000Progression progression, int tile, int levels)
    {
        using PixelBuffer picture = Picture(150, 131, PixelFormat.Rgb8);
        var options = new Jpeg2000EncoderOptions
        {
            Container = Jpeg2000Container.Codestream,
            Progression = progression,
            TileSize = tile,
            Levels = levels,
        };

        byte[] file = Encode(picture, options);

        Assert.Equal([0xFF, 0x4F, 0xFF, 0x51], file[..4]);
        using PixelBuffer back = Decode(file, picture.Format);
        AssertSame(picture, back);
        CodestreamIndex index = Index(file);
        Assert.Equal(tile == 0 ? 1 : ((150 + tile - 1) / tile) * ((131 + tile - 1) / tile), index.Tiles.Count);
        Assert.Equal(progression, index.MainCoding.Progression);
        Assert.Equal(Math.Min(levels, tile is 0 or 200 ? 7 : 6), index.MainCoding.Components[0].Levels);
    }

    // Full colours side by side need more bit-planes than opj_compress gives a lossless RGB picture.
    [Fact]
    public void Hard_edges_between_full_colours_come_back_exactly()
    {
        using PixelBuffer picture = PixelBuffer.Allocate(32, 32, PixelFormat.Rgb8);
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
            picture.GetRow(0, y)[3 * x + ((x / 8 + y / 8) % 2 == 0 ? 1 : 2)] = 255;

        using PixelBuffer back = Decode(Encode(picture), PixelFormat.Rgb8);

        AssertSame(picture, back);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 40)]
    [InlineData(3, 2)]
    [InlineData(65, 5)]
    public void A_small_picture_is_halved_as_often_as_its_shorter_side_allows(int width, int height)
    {
        using PixelBuffer picture = Picture(width, height, PixelFormat.Rgb8);

        byte[] file = Encode(picture, new Jpeg2000EncoderOptions { Container = Jpeg2000Container.Codestream });

        Assert.Equal((int)Math.Log2(Math.Min(width, height)), Index(file).LeastLevels);
        using PixelBuffer back = Decode(file, PixelFormat.Rgb8);
        AssertSame(picture, back);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_ratio_bounds_the_size_of_the_file(bool reversible)
    {
        using PixelBuffer picture = Picture(512, 384, PixelFormat.Rgb8);

        byte[] ten = Encode(picture, new Jpeg2000EncoderOptions { CompressionRatios = [10], Reversible = reversible });
        byte[] forty = Encode(picture, new Jpeg2000EncoderOptions { CompressionRatios = [40], Reversible = reversible });

        const int Raw = 512 * 384 * 3;
        // The tile's header and the end marker are outside the ratio, and its bytes are rounded up.
        const int Outside = 14 + 2 + 1;
        Assert.InRange(ten.Length, Raw / 11, Raw / 10 + Outside);
        Assert.InRange(forty.Length, Raw / 44, Raw / 40 + Outside);
        using PixelBuffer better = Decode(ten, picture.Format);
        using PixelBuffer worse = Decode(forty, picture.Format);
        Assert.True(Decibels(picture, better) > Decibels(picture, worse) + 1);
    }

    // 20 to 1 leaves this picture 3,000 bytes, a tenth of the EXIF block.
    [Fact]
    public void A_ratio_leaves_out_the_profile_and_the_metadata()
    {
        using PixelBuffer picture = Picture(200, 100, PixelFormat.Rgb8);
        var options = new Jpeg2000EncoderOptions { CompressionRatios = [40, 20] };
        byte[] exif = [.. Exif, .. new byte[30_000]];
        ReadOnlySpan<byte> plain = Codestream(Encode(picture, options));

        Assert.InRange(plain.Length, 2_800, 3_000);
        foreach (
            ImageMetadata metadata in new[]
            {
                new ImageMetadata(Exif: exif),
                new ImageMetadata(Xmp: exif),
                new ImageMetadata(IccProfile: Profile("RGB ")),
                new ImageMetadata(Profile("RGB "), exif, exif),
            }
        )
            Assert.Equal(plain, Codestream(Encode(picture, options with { Metadata = metadata })));

        static ReadOnlySpan<byte> Codestream(byte[] file)
        {
            Jp2File boxes = Jp2Boxes.Read(ByteSource.FromMemory(file), DecodeLimits.Default, [], Ct);
            return file.AsSpan((int)boxes.CodestreamOffset);
        }
    }

    // The default limits read at most 65,535 pixels a side.
    [Fact]
    public void A_longer_side_is_written_and_read_under_raised_limits()
    {
        using PixelBuffer picture = Picture(70_000, 1, PixelFormat.Gray8);

        byte[] file = Encode(picture);

        Assert.Throws<ImageLimitExceededException>(() => Decode(file, PixelFormat.Gray8));
        using var sink = new BufferSink();
        Codec.Decode(
            ByteSource.FromMemory(file),
            new DecodeRequest { Limits = new DecodeLimits { MaxWidth = 70_000 } },
            sink,
            Ct
        );
        using PixelBuffer back = sink.TakeBuffer();
        AssertSame(picture, back);
    }

    // 65,536 tiles of 64 pixels.
    [Fact]
    public void Tiles_that_a_codestream_cannot_number_are_refused()
    {
        using PixelBuffer picture = PixelBuffer.Allocate(65_536 * 64, 1, PixelFormat.Gray8);

        Assert.Throws<ArgumentException>(() => Encode(picture, new Jpeg2000EncoderOptions { TileSize = 64 }));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(40)]
    public void A_quality_in_decibels_is_reached(int decibels)
    {
        using PixelBuffer picture = Picture(256, 200, PixelFormat.Rgb8);

        byte[] file = Encode(picture, new Jpeg2000EncoderOptions { PeakSignalToNoise = [20, decibels] });

        using PixelBuffer back = Decode(file, picture.Format);
        Assert.InRange(Decibels(picture, back), decibels - 0.5, decibels + 3);
        Assert.Equal(2, Layers(file));
    }

    [Fact]
    public void Layers_that_end_at_a_ratio_of_one_come_back_exactly()
    {
        using PixelBuffer picture = Picture(61, 47, PixelFormat.Rgb8);

        byte[] file = Encode(picture, new Jpeg2000EncoderOptions { CompressionRatios = [20, 5, 1], Reversible = true });

        using PixelBuffer back = Decode(file, picture.Format);
        AssertSame(picture, back);
        Assert.Equal(3, Layers(file));
    }

    public static TheoryData<string, Jpeg2000EncoderOptions> BadOptions =>
        new()
        {
            {
                "a ratio below 1",
                new() { CompressionRatios = [0.5] }
            },
            {
                "a ratio that is no number",
                new() { CompressionRatios = [double.NaN] }
            },
            {
                "rising ratios",
                new() { CompressionRatios = [5, 10] }
            },
            {
                "equal ratios",
                new() { CompressionRatios = [5, 5] }
            },
            {
                "a ratio of 1 with the 9/7 wavelet",
                new() { CompressionRatios = [5, 1] }
            },
            {
                "101 ratios",
                new() { CompressionRatios = [.. Enumerable.Range(0, 101).Select(i => 200.0 - i)] }
            },
            {
                "no decibels",
                new() { PeakSignalToNoise = [0] }
            },
            {
                "endless decibels",
                new() { PeakSignalToNoise = [double.PositiveInfinity] }
            },
            {
                "falling decibels",
                new() { PeakSignalToNoise = [40, 30] }
            },
            {
                "both",
                new() { CompressionRatios = [5], PeakSignalToNoise = [40] }
            },
            {
                "a tiny tile",
                new() { TileSize = 63 }
            },
            {
                "a negative tile",
                new() { TileSize = -1 }
            },
            {
                "33 levels",
                new() { Levels = 33 }
            },
            {
                "negative levels",
                new() { Levels = -1 }
            },
            {
                "no such progression",
                new() { Progression = (Jpeg2000Progression)5 }
            },
            {
                "no such container",
                new() { Container = (Jpeg2000Container)2 }
            },
        };

    [Theory]
    [MemberData(nameof(BadOptions))]
    public void Options_out_of_their_range_are_refused_before_a_byte_is_written(string what, Jpeg2000EncoderOptions options)
    {
        using PixelBuffer picture = Picture(16, 16, PixelFormat.Rgb8);
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() => Codec.Encode([new EncodeFrame(picture)], output, options, Ct));
        Assert.True(output.Length == 0, what);
    }

    // One component's samples must fit one array.
    [Theory]
    [InlineData(23170, 23170, 23170)]
    [InlineData(23171, 23171, 4096)]
    public void A_picture_too_large_for_one_tile_gets_tiles(int width, int height, int tile) =>
        Assert.Equal(
            new SizeI(tile, tile),
            Jpeg2000Codec.Parameters(new SizeI(width, height), new Jpeg2000EncoderOptions()).TileSize
        );

    [Fact]
    public void Metadata_and_the_orientation_come_back()
    {
        using PixelBuffer picture = Picture(20, 10, PixelFormat.Rgba8);
        picture.Orientation = 6;
        byte[] profile = Profile("RGB ");
        var metadata = new ImageMetadata(profile, Exif, Xmp, [1, 2, 3]);

        ImageInfo info = Codec.Identify(
            ByteSource.FromMemory(Encode(picture, new Jpeg2000EncoderOptions { Metadata = metadata })),
            DecodeLimits.Default,
            Ct
        );

        Assert.Equal(6, info.Orientation);
        Assert.Equal(6, ExifOrientation.Read(info.Exif));
        Assert.Equal(profile, info.IccProfile);
        Assert.Equal(Xmp, info.Xmp);
        Assert.Null(info.Iptc);
    }

    [Fact]
    public void Options_of_the_base_type_write_a_lossless_file_with_their_metadata()
    {
        using PixelBuffer picture = Picture(20, 10, PixelFormat.Gray8);

        byte[] file = Encode(picture, new EncoderOptions { Metadata = new ImageMetadata(Xmp: Xmp) });

        using PixelBuffer back = Decode(file, PixelFormat.Gray8);
        AssertSame(picture, back);
        Assert.Equal(Xmp, Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct).Xmp);
    }

    // T.800 I.5.3.3: the profile of a JP2 file describes its channels. A gray one over three channels would leave two out.
    [Theory]
    [InlineData("GRAY", "Rgb8")]
    [InlineData("CMYK", "Rgb8")]
    [InlineData("RGB ", "Gray8")]
    public void A_profile_of_another_colour_model_is_refused(string space, string format)
    {
        using PixelBuffer picture = Picture(8, 8, Format(format));

        Assert.Throws<ArgumentException>(() =>
            Encode(picture, new EncoderOptions { Metadata = new ImageMetadata(Profile(space)) })
        );
    }

    [Theory]
    [InlineData("alpha")]
    [InlineData("profile")]
    [InlineData("exif")]
    [InlineData("xmp")]
    [InlineData("orientation")]
    public void A_bare_codestream_refuses_what_it_would_lose(string what)
    {
        using PixelBuffer picture = Picture(8, 8, what == "alpha" ? PixelFormat.Rgba8 : PixelFormat.Rgb8);
        picture.Orientation = what == "orientation" ? 3 : 1;
        var options = new Jpeg2000EncoderOptions
        {
            Container = Jpeg2000Container.Codestream,
            Metadata = what switch
            {
                "profile" => new ImageMetadata(Profile("RGB ")),
                "exif" => new ImageMetadata(Exif: Exif),
                "xmp" => new ImageMetadata(Xmp: Xmp),
                _ => null,
            },
        };

        Assert.Throws<ArgumentException>(() => Encode(picture, options));
        Assert.NotEmpty(Encode(picture, options with { Container = Jpeg2000Container.Jp2 }));
    }

    [Fact]
    public void One_frame_of_a_known_format_is_encoded()
    {
        using PixelBuffer picture = Picture(8, 8, PixelFormat.Rgb8);
        using PixelBuffer cmyk = PixelBuffer.Allocate(8, 8, PixelFormat.Cmyk8);
        using var output = new MemoryStream();
        var options = new Jpeg2000EncoderOptions();

        Assert.Throws<ArgumentException>(() => Codec.Encode([], output, options, Ct));
        Assert.Throws<ArgumentException>(() => Codec.Encode([new EncodeFrame(cmyk)], output, options, Ct));
        Assert.Throws<ArgumentException>(() =>
            Codec.Encode([new EncodeFrame(picture), new EncodeFrame(picture)], output, options, Ct)
        );
        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData(nameof(Jpeg2000Checkpoint.Tile))]
    [InlineData(nameof(Jpeg2000Checkpoint.Packet))]
    [InlineData(nameof(Jpeg2000Checkpoint.Block))]
    [InlineData(nameof(Jpeg2000Checkpoint.Wavelet))]
    [InlineData(nameof(Jpeg2000Checkpoint.Rows))]
    [InlineData(nameof(Jpeg2000Checkpoint.RateTrial))]
    public void An_encode_is_cancelled_at_every_kind_of_checkpoint(string checkpoint)
    {
        using PixelBuffer picture = Picture(300, 200, PixelFormat.Rgb8);
        // Fifteen layers of three components in six resolutions are 270 packets, and a check comes once in 256.
        double[] ratios = [.. Enumerable.Range(0, 15).Select(layer => 160.0 - 10 * layer)];
        using var output = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        Jpeg2000Checkpoints.Hook = (reached, _) =>
        {
            if (reached.ToString() == checkpoint)
                cancellation.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                Codec.Encode(
                    [new EncodeFrame(picture)],
                    output,
                    new Jpeg2000EncoderOptions { CompressionRatios = ratios },
                    cancellation.Token
                )
            );
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }

        Assert.Equal(0, output.Length);
    }

    internal static byte[] Encode(PixelBuffer picture, EncoderOptions? options = null)
    {
        using var output = new MemoryStream();
        Codec.Encode([new EncodeFrame(picture)], output, options ?? new Jpeg2000EncoderOptions(), Ct);
        return output.ToArray();
    }

    // A slope with a coarse pattern over it, and noise in the last bits: every channel is different and uses its range.
    internal static PixelBuffer Picture(int width, int height, PixelFormat format)
    {
        PixelBuffer picture = PixelBuffer.Allocate(width, height, format);
        int channels = format.ChannelCount;
        bool wide = format.BytesPerPixel(0) > channels;
        uint noise = 1;
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            for (int i = 0; i < width * channels; i++)
            {
                (int x, int c) = Math.DivRem(i, channels);
                noise = noise * 1103515245 + 12345;
                int value =
                    (x * (c + 2) * 80 + y * (4 - c) * 110 + ((x / 16 + y / 12 + c) % 2) * 9000 + (int)(noise >> 22)) & 0xFFFF;
                if (wide)
                    MemoryMarshal.Cast<byte, ushort>(row)[i] = (ushort)value;
                else
                    row[i] = (byte)(value >> 8);
            }
        }
        return picture;
    }

    internal static byte[] Profile(string space)
    {
        var profile = new byte[200];
        System.Text.Encoding.ASCII.GetBytes(space).CopyTo(profile, 16);
        return profile;
    }

    private static PixelFormat Format(string name) =>
        Codec.EncodeFormats.Single(format => ConformancePixelFormats.Name(format) == name);

    private static PixelBuffer Decode(byte[] file, PixelFormat format)
    {
        using var sink = new BufferSink();
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new ConvertingSink(sink, format), Ct);
        return sink.TakeBuffer();
    }

    private static CodestreamIndex Index(byte[] file)
    {
        Jp2File boxes = Jp2Boxes.Read(ByteSource.FromMemory(file), DecodeLimits.Default, [], Ct);
        return CodestreamReader.Read(
            ByteSource.FromMemory(file),
            boxes.CodestreamOffset,
            boxes.CodestreamLength,
            DecodeLimits.Default,
            [],
            Ct
        );
    }

    private static int Layers(byte[] file) => Index(file).MainCoding.Layers;

    private static void AssertSame(PixelBuffer expected, PixelBuffer actual)
    {
        Assert.Equal((expected.Width, expected.Height, expected.Format), (actual.Width, actual.Height, actual.Format));
        int bytes = expected.Width * expected.Format.BytesPerPixel(0);
        for (int y = 0; y < expected.Height; y++)
            Assert.Equal(expected.GetRow(0, y)[..bytes], actual.GetRow(0, y)[..bytes]);
    }

    private static double Decibels(PixelBuffer expected, PixelBuffer actual)
    {
        double squares = 0;
        int bytes = expected.Width * expected.Format.BytesPerPixel(0);
        for (int y = 0; y < expected.Height; y++)
        {
            ReadOnlySpan<byte> a = expected.GetRow(0, y),
                b = actual.GetRow(0, y);
            for (int i = 0; i < bytes; i++)
                squares += (a[i] - b[i]) * (a[i] - b[i]);
        }
        return 10 * Math.Log10(255.0 * 255.0 * bytes * expected.Height / squares);
    }

    [Theory]
    [InlineData(700_000_000)]
    [InlineData(1 << 30)]
    [InlineData(int.MaxValue)]
    public void A_tile_far_larger_than_the_picture_codes_as_one_tile_does(int tile)
    {
        using PixelBuffer picture = Picture(300, 200, PixelFormat.Rgb8);
        var options = new Jpeg2000EncoderOptions { CompressionRatios = [10] };

        byte[] whole = Encode(picture, options);
        byte[] tiled = Encode(picture, options with { TileSize = tile });
        byte[] lossless = Encode(picture, new Jpeg2000EncoderOptions { TileSize = tile });

        Assert.Equal(whole.Length, tiled.Length);
        using PixelBuffer decoded = Decode(lossless, PixelFormat.Rgb8);
        AssertSame(picture, decoded);
    }

    [Fact]
    public void A_codestream_too_long_to_hold_is_an_argument_error()
    {
        using var held = new Jpeg2000Codec.HeldCodestream(10);

        held.Write([1, 2, 3, 4], 0, 4);
        held.Write([5, 6, 7, 8, 9]);
        held.WriteByte(10);

        Assert.Throws<ArgumentException>(() => held.WriteByte(11));
        Assert.Throws<ArgumentException>(() => held.Write([11]));
        Assert.Throws<ArgumentException>(() => held.Write([11], 0, 1));
        Assert.Equal(10, held.Length);
    }
}
