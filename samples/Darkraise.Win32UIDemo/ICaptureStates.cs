namespace Darkraise.Win32UIDemo;

/// <summary>
/// A demo page that shows more than one picture. <see cref="CaptureHarness"/> finds it anywhere in the page's
/// tree and captures the page once per state instead of once.
/// </summary>
internal interface ICaptureStates
{
    /// <summary>State names, used in the capture's file name and accepted by <c>tools/capture.sh --state</c>.</summary>
    IReadOnlyList<string> States { get; }

    /// <summary>Puts the page in <paramref name="state"/>; the capture is taken after the task completes and the settle time.</summary>
    Task EnterAsync(string state);

    /// <summary>Called after the page's last state is captured, so a state that covers the window does not reach the next page.</summary>
    Task LeaveAsync() => Task.CompletedTask;
}
