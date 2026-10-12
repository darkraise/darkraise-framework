using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Tests;

// Swapping the process-global Trace.Listeners (below) would misattribute a concurrent genuine
// Debug.Assert fired by any other test running at the same time. Isolating this single test in its
// own serially-executed collection guarantees nothing else runs during the swap window, while still
// letting it run in parallel with every other (unrelated) collection in the assembly.
[CollectionDefinition("TraceListeners", DisableParallelization = true)]
public class TraceListenersCollectionDefinition;

[Collection("TraceListeners")]
public class StackLayoutTraceListenerTests
{
    /// <summary>
    /// Minimal control subclass for layout testing. No HWND needed —
    /// only MeasureOverride and ArrangeOverride are exercised.
    /// </summary>
    private sealed class TestControl : Control
    {
        private readonly int _desiredWidth;
        private readonly int _desiredHeight;

        public TestControl(int desiredWidth, int desiredHeight)
        {
            _desiredWidth = desiredWidth;
            _desiredHeight = desiredHeight;
        }

        public override Size MeasureOverride(Size available) => new(_desiredWidth, _desiredHeight);

        public override void ArrangeOverride(Rectangle bounds)
        {
            ArrangedBounds = bounds;
        }

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "TestControl";
    }

    // The consumer-side tripwire StackLayout carries at :52 (a Debug.Assert, so it only fires in Debug
    // builds): a child that reports back a main-axis size >= int.MaxValue/2 must trip it, catching a
    // future fill-type Measure that skips the guard idiom before it reaches production.
#if DEBUG
    [Fact]
#else
    [Fact(Skip = "Debug.Assert is compiled out in Release builds, so the tripwire cannot fire.")]
#endif
    public void Measure_ChildReportsUnboundedMainAxis_TripsDebugAssert()
    {
        var originalListeners = new System.Diagnostics.TraceListener[System.Diagnostics.Trace.Listeners.Count];
        System.Diagnostics.Trace.Listeners.CopyTo(originalListeners, 0);
        System.Diagnostics.Trace.Listeners.Clear();
        System.Diagnostics.Trace.Listeners.Add(new ThrowingTraceListener());
        try
        {
            var layout = new StackLayout(Orientation.Vertical);
            var offender = new TestControl(100, int.MaxValue); // simulates a not-yet-guarded fill child
            Control[] children = [offender];

            Assert.Throws<InvalidOperationException>(() => layout.Measure(children, new Size(200, 500), Padding.Zero));
        }
        finally
        {
            System.Diagnostics.Trace.Listeners.Clear();
            System.Diagnostics.Trace.Listeners.AddRange(originalListeners);
        }
    }

    private sealed class ThrowingTraceListener : System.Diagnostics.TraceListener
    {
        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }

        public override void Fail(string? message) => throw new InvalidOperationException(message);

        public override void Fail(string? message, string? detailMessage) => throw new InvalidOperationException(message);
    }
}
