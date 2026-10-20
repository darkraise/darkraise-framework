using System.Diagnostics;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

internal static class TriggerTesting
{
    public static void Until(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10))
                Assert.Fail($"Timed out waiting for {what}.");
            Thread.Sleep(5);
        }
    }
}

internal sealed class FakeClock
{
    long _now;

    public long Now
    {
        get => Interlocked.Read(ref _now);
        set => Interlocked.Exchange(ref _now, value);
    }
}
