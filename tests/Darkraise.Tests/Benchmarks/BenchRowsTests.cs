using System.Diagnostics;
using Darkraise.Benchmarks;
using Darkraise.Imaging.Pixels;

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
