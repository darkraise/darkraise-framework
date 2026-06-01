namespace Darkraise.Automation;

/// <summary>
/// Wait utilities for automation scripts.
/// </summary>
public static class AutomationWait
{
    /// <summary>
    /// Waits until a condition becomes true or times out.
    /// </summary>
    /// <param name="timeoutSeconds">Timeout in seconds. 0 = use default from AutomationSettings.Wait.</param>
    /// <param name="condition">Condition to check.</param>
    /// <returns>True if condition was met, false if timed out.</returns>
    public static bool WaitFor(double timeoutSeconds, Func<bool> condition)
    {
        if (timeoutSeconds <= 0)
            timeoutSeconds = AutomationSettings.Wait.DefaultTimeout;

        var pollInterval = AutomationSettings.Wait.PollInterval;
        var deadline = Environment.TickCount64 + (long)(timeoutSeconds * 1000);

        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(pollInterval);
        }

        return condition();
    }

    /// <summary>
    /// Waits until a condition becomes true or times out. Throws on timeout.
    /// </summary>
    public static void WaitForOrThrow(double timeoutSeconds, Func<bool> condition, string? message = null)
    {
        if (!WaitFor(timeoutSeconds, condition))
            throw new TimeoutException(message ?? $"Wait timed out after {timeoutSeconds}s");
    }

    /// <summary>
    /// Waits until a function returns a non-null result or times out.
    /// </summary>
    public static T? WaitFor<T>(double timeoutSeconds, Func<T?> func)
        where T : class
    {
        if (timeoutSeconds <= 0)
            timeoutSeconds = AutomationSettings.Wait.DefaultTimeout;

        var pollInterval = AutomationSettings.Wait.PollInterval;
        var deadline = Environment.TickCount64 + (long)(timeoutSeconds * 1000);

        while (Environment.TickCount64 < deadline)
        {
            var result = func();
            if (result is not null)
                return result;
            Thread.Sleep(pollInterval);
        }

        return func();
    }

    /// <summary>
    /// Waits until a function returns a non-default struct value or times out.
    /// </summary>
    public static T? WaitForValue<T>(double timeoutSeconds, Func<T?> func)
        where T : struct
    {
        if (timeoutSeconds <= 0)
            timeoutSeconds = AutomationSettings.Wait.DefaultTimeout;

        var pollInterval = AutomationSettings.Wait.PollInterval;
        var deadline = Environment.TickCount64 + (long)(timeoutSeconds * 1000);

        while (Environment.TickCount64 < deadline)
        {
            var result = func();
            if (result.HasValue)
                return result;
            Thread.Sleep(pollInterval);
        }

        return func();
    }

    /// <summary>Sleeps for the specified milliseconds.</summary>
    public static void Ms(int milliseconds) => Thread.Sleep(milliseconds);

    /// <summary>Sleeps for the specified seconds.</summary>
    public static void Seconds(double seconds) => Thread.Sleep((int)(seconds * 1000));
}
