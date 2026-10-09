namespace Darkraise.Win32UI.Automation;

/// <summary>
/// Wait utilities for automation scripts.
/// </summary>
/// <remarks>
/// Every wait accepts a <see cref="CancellationToken"/>. A cancelled token ends the wait promptly with an
/// <see cref="OperationCanceledException"/> instead of letting it run to its timeout.
/// </remarks>
public static class AutomationWait
{
    /// <summary>
    /// Waits until a condition becomes true or times out.
    /// </summary>
    /// <param name="timeoutSeconds">Timeout in seconds. 0 = use default from AutomationSettings.Wait.</param>
    /// <param name="condition">Condition to check.</param>
    /// <param name="cancellationToken">Ends the wait early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>True if condition was met, false if timed out.</returns>
    public static bool WaitFor(double timeoutSeconds, Func<bool> condition, CancellationToken cancellationToken = default)
    {
        var pollInterval = AutomationSettings.Wait.PollInterval;
        var deadline = Deadline(timeoutSeconds);

        while (Environment.TickCount64 < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (condition())
                return true;
            Pause(pollInterval, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return condition();
    }

    /// <summary>
    /// Waits until a condition becomes true or times out. Throws on timeout.
    /// </summary>
    public static void WaitForOrThrow(
        double timeoutSeconds,
        Func<bool> condition,
        string? message = null,
        CancellationToken cancellationToken = default
    )
    {
        if (!WaitFor(timeoutSeconds, condition, cancellationToken))
            throw new TimeoutException(message ?? $"Wait timed out after {timeoutSeconds}s");
    }

    /// <summary>
    /// Waits until a function returns a non-null result or times out.
    /// </summary>
    public static T? WaitFor<T>(double timeoutSeconds, Func<T?> func, CancellationToken cancellationToken = default)
        where T : class
    {
        var pollInterval = AutomationSettings.Wait.PollInterval;
        var deadline = Deadline(timeoutSeconds);

        while (Environment.TickCount64 < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = func();
            if (result is not null)
                return result;
            Pause(pollInterval, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return func();
    }

    /// <summary>
    /// Waits until a function returns a non-default struct value or times out.
    /// </summary>
    public static T? WaitForValue<T>(double timeoutSeconds, Func<T?> func, CancellationToken cancellationToken = default)
        where T : struct
    {
        var pollInterval = AutomationSettings.Wait.PollInterval;
        var deadline = Deadline(timeoutSeconds);

        while (Environment.TickCount64 < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = func();
            if (result.HasValue)
                return result;
            Pause(pollInterval, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return func();
    }

    /// <summary>Sleeps for the specified milliseconds.</summary>
    /// <param name="milliseconds">
    /// Milliseconds to sleep. <see cref="Timeout.Infinite"/> (-1) sleeps until <paramref name="cancellationToken"/> is
    /// cancelled, or forever without one; any other negative value throws <see cref="ArgumentOutOfRangeException"/>.
    /// </param>
    /// <param name="cancellationToken">Ends the sleep early with an <see cref="OperationCanceledException"/>.</param>
    public static void Ms(int milliseconds, CancellationToken cancellationToken = default) =>
        Pause(milliseconds, cancellationToken);

    /// <summary>Sleeps for the specified seconds.</summary>
    /// <param name="seconds">Seconds to sleep, truncated to whole milliseconds; the same rules as <see cref="Ms"/> apply.</param>
    /// <param name="cancellationToken">Ends the sleep early with an <see cref="OperationCanceledException"/>.</param>
    public static void Seconds(double seconds, CancellationToken cancellationToken = default) =>
        Pause((int)(seconds * 1000), cancellationToken);

    /// <summary>
    /// Computes the tick-count deadline for a timeout.
    /// </summary>
    /// <remarks>
    /// Saturates at <see cref="long.MaxValue"/>: callers pass values such as <c>double.MaxValue / 1000</c> to mean
    /// "wait indefinitely", and a plain addition overflows into the past, ending the wait after one check.
    /// </remarks>
    internal static long Deadline(double timeoutSeconds)
    {
        if (timeoutSeconds <= 0)
            timeoutSeconds = AutomationSettings.Wait.DefaultTimeout;

        var now = Environment.TickCount64;
        var milliseconds = timeoutSeconds * 1000;
        return milliseconds >= long.MaxValue - now ? long.MaxValue : now + (long)milliseconds;
    }

    // Keeps Thread.Sleep's contract: -1 is infinite, below -1 throws, 0 yields the time slice.
    static void Pause(int milliseconds, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(milliseconds, Timeout.Infinite);
        cancellationToken.ThrowIfCancellationRequested();

        if (milliseconds == 0 || !cancellationToken.CanBeCanceled)
        {
            Thread.Sleep(milliseconds);
            return;
        }

        cancellationToken.WaitHandle.WaitOne(milliseconds);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
