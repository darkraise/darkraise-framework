using System.Diagnostics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class SliceTimingTests(ITestOutputHelper output)
{
    private const int Width = 6000;
    private const int Height = 4000;
    private const int Runs = 10;

    [Fact]
    public void PngOpen_ThroughTheCodec_IsWithinTenPercent()
    {
        // The owner ruled (2026-11-24) that a Linux run stands in for the Windows job while CI is unavailable.
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsLinux(), "The slice is timed on Windows and Linux.");
        byte[] file = PngEncoder.Encode(Image(), new SizeI(Width, Height), TileFormat.Bgra8);
        var store = TileStore.CreateForTests(1024L * 1024 * 1024);
        var codec = new PngCodec();
        TimeSpan bestOld = TimeSpan.MaxValue;
        TimeSpan bestNew = TimeSpan.MaxValue;

        for (int run = 0; run < Runs; run++)
        {
            bestOld = Min(bestOld, Time(store, sink => PngDecoder.Decode(file, sink, CancellationToken.None)));
            bestNew = Min(
                bestNew,
                Time(store, sink => codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink.AsCodecSink(), CancellationToken.None))
            );
        }

        output.WriteLine($"best old {bestOld.TotalMilliseconds:F1} ms, best new {bestNew.TotalMilliseconds:F1} ms");
        Assert.True(
            bestNew.Ticks <= bestOld.Ticks * 1.10,
            $"The codec path took {bestNew.TotalMilliseconds:F1} ms against {bestOld.TotalMilliseconds:F1} ms."
        );
    }

    private static TimeSpan Time(TileStore store, Action<TileRasterSink> decode)
    {
        var clock = Stopwatch.StartNew();
        using var sink = new TileRasterSink(store);
        decode(sink);
        sink.Complete(out var delta);
        clock.Stop();
        delta.ReleaseAfters();
        return clock.Elapsed;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static byte[] Image()
    {
        var pixels = new byte[Width * Height * 4];
        var random = new Random(20261124);
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int o = ((y * Width) + x) * 4;
                int noise = random.Next(16);
                pixels[o] = (byte)((x * 255 / Width) + noise);
                pixels[o + 1] = (byte)((y * 255 / Height) + noise);
                pixels[o + 2] = (byte)((x + y) & 0xFF);
                pixels[o + 3] = 255;
            }
        }
        return pixels;
    }
}
