using System.Diagnostics;

namespace Darkraise.Benchmarks;

internal sealed record RowResult(double[] PassesMs, string Checksum, long[]? BytesOut, double? AllocBytesPerOp = null)
{
    // The remote rows alone say it: their reference runs in other processes, whose time a pass is as well known.
    public double? CpuSecondsPerPass { get; init; }
}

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

    public static async Task<TimedPasses> TimeAsync(
        int warmup,
        int passes,
        Func<Task>? setup,
        Func<Task> pass,
        TimeSpan warmupFloor = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(warmup);
        ArgumentOutOfRangeException.ThrowIfLessThan(passes, 1);
        ArgumentNullException.ThrowIfNull(pass);
        long warmupStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < warmup || Stopwatch.GetElapsedTime(warmupStart) < warmupFloor; i++)
        {
            if (setup is not null)
                await setup().ConfigureAwait(false);
            await pass().ConfigureAwait(false);
        }

        var times = new double[passes];
        long allocated = 0;
        TimeSpan cpu = TimeSpan.Zero;
        for (int i = 0; i < passes; i++)
        {
            if (setup is not null)
                await setup().ConfigureAwait(false);
            TimeSpan cpuBefore = Environment.CpuUsage.TotalTime;
            long before = GC.GetTotalAllocatedBytes(precise: true);
            long start = Stopwatch.GetTimestamp();
            await pass().ConfigureAwait(false);
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated += GC.GetTotalAllocatedBytes(precise: true) - before;
            cpu += Environment.CpuUsage.TotalTime - cpuBefore;
        }

        return new TimedPasses(times, allocated, cpu);
    }
}

internal sealed record TimedPasses(double[] PassesMs, long AllocatedBytes, TimeSpan CpuTime);
