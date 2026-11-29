using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Benchmarks;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using PngFixture = Darkraise.Imaging.Testing.PngFixture;

namespace Darkraise.Tests.Benchmarks;

public sealed class BenchRowsTests
{
    [Theory]
    [InlineData("1x1", "3f01269eb95c3d4d")]
    [InlineData("2x1", "9bfaa312fda5b0ac")]
    [InlineData("1x2", "ebd620e313523dbc")]
    [InlineData("1x1+2x1", "599ea55aef04d894")]
    public void Checksum_matches_the_known_answers(string images, string expected)
    {
        List<PixelBuffer> buffers = [.. images.Split('+').Select(Image)];
        try
        {
            Assert.Equal(expected, Checksum.Of(buffers));
        }
        finally
        {
            foreach (PixelBuffer buffer in buffers)
                buffer.Dispose();
        }
    }

    [Fact]
    public void Checksum_refuses_a_format_other_than_rgba8()
    {
        using var buffer = PixelBuffer.Allocate(1, 1, PixelFormat.Rgb8);

        var error = Assert.Throws<InvalidDataException>(() => Checksum.Of([buffer]));

        Assert.StartsWith("checksum needs RGBA 8-bit", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Time_runs_warmup_untimed_then_returns_one_positive_time_per_pass()
    {
        int count = 0;
        void Pass()
        {
            count++;
            long start = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(start).TotalMilliseconds <= 1) { }
        }

        double[] times = BenchProtocol.Time(2, 3, Pass);

        Assert.Equal(3, times.Length);
        Assert.All(times, time => Assert.True(time > 1, $"pass took {time} ms"));
        Assert.Equal(5, count);
        Assert.Throws<ArgumentOutOfRangeException>(() => BenchProtocol.Time(0, 0, Pass));
        Assert.Throws<ArgumentOutOfRangeException>(() => BenchProtocol.Time(-1, 1, Pass));
    }

    [Fact]
    public void Decode_row_times_every_pass_and_checksums_the_rgba8_decode()
    {
        var registry = CodecRegistry.CreateDefault();
        List<byte[]> inputs = Inputs(registry);

        RowResult result = PngDecodeRow.Run(registry, inputs, 1, 3);

        Assert.Equal(3, result.PassesMs.Length);
        Assert.All(result.PassesMs, time => Assert.True(time > 0, $"pass took {time} ms"));
        Assert.Null(result.BytesOut);
        Assert.Equal(DecodedChecksum(registry, inputs), result.Checksum);
    }

    [Fact]
    public void Encode_row_checksum_equals_the_decode_checksum()
    {
        var registry = CodecRegistry.CreateDefault();
        List<byte[]> inputs = Inputs(registry);

        RowResult result = PngEncodeRow.Run(registry, inputs, 1, 3);

        Assert.Equal(3, result.PassesMs.Length);
        Assert.All(result.PassesMs, time => Assert.True(time > 0, $"pass took {time} ms"));
        Assert.NotNull(result.BytesOut);
        Assert.Equal(2, result.BytesOut.Length);
        Assert.All(result.BytesOut, size => Assert.True(size > 0));
        Assert.Equal(PngDecodeRow.Run(registry, inputs, 0, 1).Checksum, result.Checksum);
    }

    [Fact]
    public void Rows_refuse_a_16_bit_input()
    {
        var registry = CodecRegistry.CreateDefault();
        List<byte[]> inputs = [Encode(registry, PixelBuffer.Allocate(2, 2, PixelFormat.Rgba16))];

        var decode = Assert.Throws<InvalidDataException>(() => PngDecodeRow.Run(registry, inputs, 1, 1));
        var encode = Assert.Throws<InvalidDataException>(() => PngEncodeRow.Run(registry, inputs, 1, 1));

        Assert.Equal("input 0: only 8-bit samples are supported", decode.Message);
        Assert.Equal("input 0: only 8-bit samples are supported", encode.Message);
    }

    [Fact]
    public void Encode_DifferentEncoder_GivesDifferentChecksum()
    {
        var registry = CodecRegistry.CreateDefault();
        byte[] rgb = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160, 170, 180];
        byte[] grey = [5, 200, 77, 255];
        List<byte[]> inputs = [Fixture(3, 2, colorType: 2, rgb), Fixture(2, 2, colorType: 0, grey)];
        byte[] rgbAsRgba = [.. rgb.Chunk(3).SelectMany(p => new byte[] { p[0], p[1], p[2], 255 })];
        byte[] greyAsRgba = [.. grey.SelectMany(g => new byte[] { g, g, g, 255 })];

        RowResult plain = PngEncodeRow.Run(registry, inputs, 0, 1);
        RowResult altered = PngEncodeRow.Run(
            registry,
            inputs,
            0,
            1,
            (buffer, stream) =>
            {
                using PixelBuffer copy = Copy(buffer);
                copy.GetRow(0, 0)[0] ^= 0xFF;
                registry.Encode("png", [new EncodeFrame(copy)], stream, new PngEncoderOptions());
            }
        );

        Assert.Equal(Fnv1a((3, 2, rgbAsRgba), (2, 2, greyAsRgba)), plain.Checksum);
        Assert.Equal(Fnv1a((3, 2, Flipped(rgbAsRgba)), (2, 2, Flipped(greyAsRgba))), altered.Checksum);
        Assert.NotEqual(plain.Checksum, altered.Checksum);
        Assert.NotNull(plain.BytesOut);
        Assert.Equal([.. inputs.Select(input => IndependentEncodeLength(registry, input))], plain.BytesOut);
    }

    private static byte[] Fixture(int width, int height, int colorType, byte[] samples)
    {
        int rowBytes = samples.Length / height;
        byte[] raw = [.. Enumerable.Range(0, height).SelectMany(y => samples.Skip(y * rowBytes).Take(rowBytes).Prepend((byte)0))];
        return PngFixture.File(
            PngFixture.Ihdr(width, height, 8, colorType),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(raw)),
            PngFixture.Iend()
        );
    }

    private static byte[] Flipped(byte[] pixels)
    {
        byte[] copy = [.. pixels];
        copy[0] ^= 0xFF;
        return copy;
    }

    private static PixelBuffer Copy(PixelBuffer source)
    {
        var copy = PixelBuffer.Allocate(source.Width, source.Height, source.Format);
        for (int y = 0; y < source.Height; y++)
            source.GetRow(0, y)[..(source.Width * 4)].CopyTo(copy.GetRow(0, y));
        return copy;
    }

    private static long IndependentEncodeLength(CodecRegistry registry, byte[] input)
    {
        using var source = ByteSource.FromMemory(input);
        using PixelBuffer decoded = registry.DecodeToBuffer(source, target: PixelFormat.Rgba8);
        using var stream = new MemoryStream();
        registry.Encode("png", [new EncodeFrame(decoded)], stream, new PngEncoderOptions());
        return stream.Length;
    }

    private static string Fnv1a(params (int Width, int Height, byte[] Rgba)[] images)
    {
        ulong hash = 0xcbf29ce484222325;
        foreach ((int width, int height, byte[] rgba) in images)
        {
            byte[] header = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(header, width);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
            foreach (byte b in header.Concat(rgba))
                hash = unchecked((hash ^ b) * 0x100000001b3);
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static List<byte[]> Inputs(CodecRegistry registry) =>
        [Encode(registry, Generated(7, 5, varyAlpha: false)), Encode(registry, Generated(16, 16, varyAlpha: true))];

    private static PixelBuffer Generated(int width, int height, bool varyAlpha)
    {
        var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                for (int channel = 0; channel < 3; channel++)
                    row[(x * 4) + channel] = (byte)((x * 31) + (y * 17) + (channel * 7));
                row[(x * 4) + 3] = varyAlpha ? (byte)((x * 13) + y) : (byte)255;
            }
        }

        return buffer;
    }

    private static byte[] Encode(CodecRegistry registry, PixelBuffer buffer)
    {
        using (buffer)
        {
            using var stream = new MemoryStream();
            registry.Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions());
            return stream.ToArray();
        }
    }

    private static string DecodedChecksum(CodecRegistry registry, List<byte[]> inputs)
    {
        List<PixelBuffer> decoded = [];
        try
        {
            foreach (byte[] input in inputs)
            {
                using var source = ByteSource.FromMemory(input);
                decoded.Add(registry.DecodeToBuffer(source, target: PixelFormat.Rgba8));
            }

            return Checksum.Of(decoded);
        }
        finally
        {
            foreach (PixelBuffer buffer in decoded)
                buffer.Dispose();
        }
    }

    private static PixelBuffer Image(string size) =>
        size switch
        {
            "1x1" => Filled(1, 1, [0x01, 0x02, 0x03, 0x04]),
            "2x1" => Filled(2, 1, [0x0a, 0x14, 0x1e, 0x28, 0x32, 0x3c, 0x46, 0x50]),
            "1x2" => Filled(1, 2, [0x0a, 0x14, 0x1e, 0x28, 0x32, 0x3c, 0x46, 0x50]),
            _ => throw new ArgumentOutOfRangeException(nameof(size), size, null),
        };

    private static PixelBuffer Filled(int width, int height, byte[] bytes)
    {
        var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
            bytes.AsSpan(y * width * 4, width * 4).CopyTo(buffer.GetRow(0, y));
        return buffer;
    }
}
