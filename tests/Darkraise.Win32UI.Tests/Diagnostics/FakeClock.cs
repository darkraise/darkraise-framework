using System.Diagnostics;

namespace Darkraise.Win32UI.Tests.Diagnostics;

/// <summary>
/// A clock for <c>FrameTimer.Clock</c> that counts in milliseconds. One stopwatch tick is a nanosecond on Linux, so
/// a test that advanced raw ticks would see every duration truncate to <see cref="TimeSpan.Zero"/>.
/// </summary>
internal sealed class FakeClock
{
    internal static readonly long TicksPerMillisecond = Stopwatch.Frequency / 1000;

    public long Now { get; set; }

    public long Step { get; set; }

    public int Reads { get; private set; }

    public void Advance(long milliseconds) => Now += milliseconds;

    public long Read()
    {
        var timestamp = Now * TicksPerMillisecond;
        Reads++;
        Now += Step;
        return timestamp;
    }

    public static TimeSpan Elapsed(long from, long to) =>
        Stopwatch.GetElapsedTime(from * TicksPerMillisecond, to * TicksPerMillisecond);
}
