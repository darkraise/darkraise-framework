using System.Diagnostics;

namespace Darkraise.Benchmarks;

internal sealed record RowResult(double[] PassesMs, string Checksum, long[]? BytesOut);

internal static class BenchProtocol
{
    public static double[] Time(int warmup, int passes, Action pass)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(warmup);
        ArgumentOutOfRangeException.ThrowIfLessThan(passes, 1);
        ArgumentNullException.ThrowIfNull(pass);
        for (int i = 0; i < warmup; i++)
        {
            pass();
        }

        var times = new double[passes];
        for (int i = 0; i < passes; i++)
        {
            long start = Stopwatch.GetTimestamp();
            pass();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        return times;
    }
}
