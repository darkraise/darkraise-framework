namespace Darkraise.Win32UI.Graphics;

using System.Diagnostics;

/// <summary>The stages of one window paint, in the order they run.</summary>
public enum PaintStage
{
    /// <summary>Opening the paint and reading the client rectangle.</summary>
    BeginPaint,

    /// <summary>Starting the Direct2D frame and clearing it to the background colour.</summary>
    Clear,

    /// <summary>Rendering the visual tree.</summary>
    Render,

    /// <summary>Ending the Direct2D frame, which flushes and presents it.</summary>
    EndDraw,

    /// <summary>Closing the paint, including recovery after a lost device.</summary>
    EndPaint,
}

/// <summary>How long each stage of one window paint took. A stage that did not run reports zero.</summary>
/// <param name="BeginPaint">Time spent in <see cref="PaintStage.BeginPaint"/>.</param>
/// <param name="Clear">Time spent in <see cref="PaintStage.Clear"/>.</param>
/// <param name="Render">Time spent in <see cref="PaintStage.Render"/>.</param>
/// <param name="EndDraw">Time spent in <see cref="PaintStage.EndDraw"/>.</param>
/// <param name="EndPaint">Time spent in <see cref="PaintStage.EndPaint"/>.</param>
/// <param name="Total">Time from the start of the paint to its last stage.</param>
public readonly record struct PaintTiming(
    TimeSpan BeginPaint,
    TimeSpan Clear,
    TimeSpan Render,
    TimeSpan EndDraw,
    TimeSpan EndPaint,
    TimeSpan Total
);

/// <summary>
/// Opt-in stage timing for a window's Direct2D paint. While <see cref="Enabled"/> is <c>false</c> a paint
/// costs one branch per stage and never reads the clock.
/// </summary>
public sealed class PaintTimingSource
{
    private readonly Func<long> _clock;
    private readonly long _frequency;
    private readonly long[] _stages = new long[5];
    private long _started;
    private long _last;
    private bool _enabled;
    private bool _active;

    /// <summary>Creates a source that reads the high-resolution system timer.</summary>
    public PaintTimingSource()
        : this(Stopwatch.GetTimestamp, Stopwatch.Frequency) { }

    internal PaintTimingSource(Func<long> clock, long frequency)
    {
        _clock = clock;
        _frequency = frequency;
    }

    /// <summary>
    /// Whether paints are timed. Defaults to <c>false</c>. Changing it during a paint drops that paint's record.
    /// </summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            // A paint that straddles a change would report the time the source spent switched off as a stage.
            _active = false;
        }
    }

    /// <summary>
    /// Raised on the UI thread after each paint that drew through Direct2D, only while <see cref="Enabled"/>
    /// is <c>true</c>. An exception thrown by a subscriber propagates out of the paint.
    /// </summary>
    public event Action<PaintTiming>? Completed;

    internal void Begin()
    {
        if (!_enabled)
            return;
        Array.Clear(_stages);
        _started = _last = _clock();
        _active = true;
    }

    internal void Mark(PaintStage stage)
    {
        if (!_enabled || !_active)
            return;
        long now = _clock();
        // Added, not set: a paint of two separated regions clears twice.
        _stages[(int)stage] += now - _last;
        _last = now;
    }

    internal void Complete()
    {
        if (!_enabled || !_active)
            return;
        _active = false;
        Completed?.Invoke(
            new PaintTiming(
                Span(_stages[(int)PaintStage.BeginPaint]),
                Span(_stages[(int)PaintStage.Clear]),
                Span(_stages[(int)PaintStage.Render]),
                Span(_stages[(int)PaintStage.EndDraw]),
                Span(_stages[(int)PaintStage.EndPaint]),
                Span(_last - _started)
            )
        );
    }

    private TimeSpan Span(long clockTicks) => TimeSpan.FromTicks(clockTicks * TimeSpan.TicksPerSecond / _frequency);
}
