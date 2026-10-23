using System.Collections.Concurrent;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

/// <summary>
/// A capture context over a synthetic 100 × 80 snapshot of a virtual screen with a negative origin, holding one fake
/// window. Posted callbacks queue up until the test drains them, so the test thread plays the overlay thread.
/// </summary>
internal sealed class CaptureGestureFixture
{
    public static readonly AutoRect Screen = new(-50, -20, 50, 60);
    public static readonly AutoRect WindowA = new(-40, -10, 0, 20);
    public const nint HandleA = 0xA0;
    public static readonly WindowFacts FactsA = new(new string('n', 41), "FakeClass", "fake");

    readonly ConcurrentQueue<Action> _posted = new();

    public CaptureGestureFixture()
    {
        Snapshot = TestImages.Noise(100, 80, 7);
        Context = new CaptureContext(
            Snapshot,
            Screen,
            point => WindowA.Contains(point) ? new WindowUnder(HandleA, WindowA) : null,
            window => window == HandleA ? FactsA : new WindowFacts("", "", ""),
            _posted.Enqueue
        );
    }

    public ImageData Snapshot { get; }

    public CaptureContext Context { get; }

    public int Pending => _posted.Count;

    public void Drain()
    {
        while (_posted.TryDequeue(out var action))
            action();
    }

    public async Task DrainUntil(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (true)
        {
            Drain();
            if (condition())
                return;
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException("The condition did not hold within 5 s.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
