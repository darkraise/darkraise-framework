using System.Diagnostics;
using Darkraise.Benchmarks;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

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
