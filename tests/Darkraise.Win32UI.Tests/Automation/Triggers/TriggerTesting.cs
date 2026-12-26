using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Win32UI.Automation;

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

/// <summary>Takes the process-wide <see cref="AutomationFaults.Handler"/>: only for tests that run alone.</summary>
internal sealed class RecordedFaults : IDisposable
{
    readonly Action<string, Exception>? _previous = AutomationFaults.Handler;
    readonly ConcurrentQueue<(string Source, Exception Fault)> _reports = new();

    public RecordedFaults() => AutomationFaults.Handler = (source, fault) => _reports.Enqueue((source, fault));

    public (string Source, Exception Fault)[] Reports => [.. _reports];

    public void Dispose() => AutomationFaults.Handler = _previous;
}
