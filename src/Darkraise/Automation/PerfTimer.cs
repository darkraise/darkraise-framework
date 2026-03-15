using System.Diagnostics;

namespace Darkraise.Automation;

/// <summary>
/// Simple performance timer for measuring code execution time.
/// Wraps <see cref="Stopwatch"/> with a convenient display-string API and
/// supports the using-statement pattern for automatic completion reporting.
/// </summary>
public sealed class PerfTimer : IDisposable
{
    readonly Stopwatch _sw = Stopwatch.StartNew();
    readonly string? _label;
    readonly Action<string>? _onComplete;

    /// <summary>
    /// Creates and immediately starts a new timer.
    /// </summary>
    /// <param name="label">
    /// Optional label prepended to the elapsed-time string when
    /// <paramref name="onComplete"/> is invoked on disposal.
    /// </param>
    /// <param name="onComplete">
    /// Optional callback invoked on <see cref="Dispose"/>.
    /// Receives a formatted string like "MyLabel: 123.4ms".
    /// </param>
    public PerfTimer(string? label = null, Action<string>? onComplete = null)
    {
        _label = label;
        _onComplete = onComplete;
    }

    /// <summary>Gets the total elapsed time.</summary>
    public TimeSpan Elapsed => _sw.Elapsed;

    /// <summary>Gets the elapsed time in whole milliseconds.</summary>
    public long ElapsedMs => _sw.ElapsedMilliseconds;

    /// <summary>Restarts the timer from zero.</summary>
    public void Restart() => _sw.Restart();

    /// <summary>Stops the timer. Call <see cref="Restart"/> to resume measuring.</summary>
    public void Stop() => _sw.Stop();

    /// <summary>
    /// Returns a human-readable elapsed-time string.
    /// Shows seconds (e.g., "1.234s") when elapsed is one second or more,
    /// otherwise shows milliseconds (e.g., "56.7ms").
    /// </summary>
    public string ElapsedText => _sw.Elapsed.TotalSeconds >= 1
        ? $"{_sw.Elapsed.TotalSeconds:F3}s"
        : $"{_sw.Elapsed.TotalMilliseconds:F1}ms";

    /// <summary>
    /// Measures the execution time of a synchronous action.
    /// </summary>
    /// <param name="action">The delegate to execute and measure.</param>
    /// <returns>The elapsed time after the action completes.</returns>
    public static TimeSpan Measure(Action action)
    {
        var sw = Stopwatch.StartNew();
        action();
        return sw.Elapsed;
    }

    /// <summary>
    /// Measures the execution time of an asynchronous action.
    /// </summary>
    /// <param name="action">The async delegate to execute and measure.</param>
    /// <returns>The elapsed time after the task completes.</returns>
    public static async Task<TimeSpan> MeasureAsync(Func<Task> action)
    {
        var sw = Stopwatch.StartNew();
        await action().ConfigureAwait(false);
        return sw.Elapsed;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _sw.Stop();
        if (_label != null)
            _onComplete?.Invoke($"{_label}: {ElapsedText}");
    }

    /// <summary>Returns the current elapsed time as a formatted string.</summary>
    public override string ToString() => ElapsedText;
}
