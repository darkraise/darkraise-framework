using System.Diagnostics;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Diagnostics;

internal sealed class FrameTimer
{
    private static int _subscribedWindows;

    [ThreadStatic]
    private static int _layoutDepth;

    [ThreadStatic]
    private static FrameTimer? _timedLayout;

    private bool _retired;
    private long _frameNumber;
    private TimeSpan _layout;
    private int _layoutPasses;
    private long _paintStart;
    private long _paintEnd;
    private long _presentEnd;

    internal static int SubscribedWindows => Volatile.Read(ref _subscribedWindows);

    internal Func<long> Clock { get; set; } = Stopwatch.GetTimestamp;

    internal bool IsOn { get; private set; }

    internal void TurnOn()
    {
        if (IsOn || _retired)
            return;
        IsOn = true;
        Interlocked.Increment(ref _subscribedWindows);
        _layout = TimeSpan.Zero;
        _layoutPasses = 0;
    }

    internal void TurnOff()
    {
        if (!IsOn)
            return;
        IsOn = false;
        Interlocked.Decrement(ref _subscribedWindows);
    }

    internal void Retire()
    {
        TurnOff();
        _retired = true;
    }

    internal void Revive() => _retired = false;

    internal static LayoutScope EnterLayout(FrameTimer? timer)
    {
        if (_layoutDepth++ != 0 || timer is not { IsOn: true })
            return new LayoutScope(0);
        _timedLayout = timer;
        return new LayoutScope(timer.Clock());
    }

    internal static LayoutScope EnterLayout(ContainerControl host)
    {
        if (Volatile.Read(ref _subscribedWindows) == 0)
            return default;
        var window = _layoutDepth == 0 ? host as Window ?? host.OwnerWindow ?? host.FindOwnerWindow() : null;
        return EnterLayout(window?.FrameTimer);
    }

    internal void BeginPaint()
    {
        if (IsOn)
            _paintStart = Clock();
    }

    internal void EndPaint()
    {
        if (IsOn)
            _paintEnd = Clock();
    }

    internal void EndPresent()
    {
        if (IsOn)
            _presentEnd = Clock();
    }

    internal FrameTimings CompleteFrame(bool isPartial)
    {
        var timings = new FrameTimings(
            ++_frameNumber,
            _layout,
            _layoutPasses,
            TimeSpan.Zero,
            Stopwatch.GetElapsedTime(_paintStart, _paintEnd),
            Stopwatch.GetElapsedTime(_paintEnd, _presentEnd),
            isPartial
        );
        _layout = TimeSpan.Zero;
        _layoutPasses = 0;
        return timings;
    }

    internal readonly struct LayoutScope : IDisposable
    {
        private readonly bool _raisedDepth;
        private readonly long _start;

        internal LayoutScope(long start)
        {
            _raisedDepth = true;
            _start = start;
        }

        public void Dispose()
        {
            if (!_raisedDepth || --_layoutDepth != 0)
                return;
            var timer = _timedLayout;
            if (timer is null)
                return;
            _timedLayout = null;
            if (!timer.IsOn)
                return;
            timer._layout += Stopwatch.GetElapsedTime(_start, timer.Clock());
            timer._layoutPasses++;
        }
    }
}
