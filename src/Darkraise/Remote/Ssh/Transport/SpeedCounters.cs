using System.Diagnostics;
using System.Globalization;

namespace Darkraise.Remote.Ssh.Transport;

// Of trial/remote-speed alone: what performance.md section 4 asks of the causes 2, 4 and 5. One connection at a time counts.
internal static class SpeedCounters
{
    public static long Reads;
    public static long ReadsAtOnce;
    public static long ReadBytes;
    public static long MovedBytes;
    public static long Fills;
    public static long FillTicks;
    public static long WriteTicks;
    public static long WrittenBytes;

    public static string Text =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"counters: reads={Reads} atOnce={ReadsAtOnce} readBytes={ReadBytes} movedBytes={MovedBytes} fills={Fills} fillMs={Ms(FillTicks)} writeMs={Ms(WriteTicks)} writtenBytes={WrittenBytes}"
        );

    private static long Ms(long ticks) => ticks * 1000 / Stopwatch.Frequency;
}
