using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Windows;

/// <summary>
/// Posts a change to a window and waits until the window shows it. <c>ShowWindow</c> and <c>SetWindowPos</c> return only
/// once the window's own thread has carried them out, so on a window that hangs they never do.
/// </summary>
/// <remarks>
/// Tests replace <see cref="Current"/> to script the calls that would show or activate a window. The instance is
/// process-wide, so a test that replaces it must run with parallelization disabled.
/// </remarks>
internal sealed class WindowRequest
{
    const int PollMilliseconds = 10;

    // Posted requests can wait behind a busy window's other messages while it answers sent ones at once.
    const int SettleMilliseconds = 1000;

    // The most that one pause between two answers counts: a window that was busy for long has not had that time for the
    // request, and one that is slow all the time still uses its second up.
    const int LongestPauseMilliseconds = 200;

    // Windows rounds a scaled window's place to the window's own pixels, by half of one at most: 2 of the monitor's at 400 %.
    const int ScaledSlack = 2;

    internal static WindowRequest Current { get; set; } = new();

    public Func<nint, int, bool> ShowAsync { get; init; } = NativeMethods.ShowWindowAsync;

    public Func<nint, bool> IsVisible { get; init; } = NativeMethods.IsWindowVisible;

    public Func<nint, bool> IsMinimized { get; init; } = NativeMethods.IsIconic;

    public Func<nint, bool> IsMaximized { get; init; } = NativeMethods.IsZoomed;

    public Func<nint, bool> SetForeground { get; init; } = NativeMethods.SetForegroundWindow;

    public Func<nint> Foreground { get; init; } = NativeMethods.GetForegroundWindow;

    /// <summary>Shows the window with an <c>SW_</c> command that minimizes, maximizes or restores it.</summary>
    public WindowActionResult Show(nint window, int command, CancellationToken cancellationToken)
    {
        var wasMinimized = IsMinimized(window);
        return Run(window, () => ShowAsync(window, command), IsShown, cancellationToken);

        bool IsShown() =>
            IsVisible(window)
            && command switch
            {
                NativeConstants.SW_MINIMIZE or NativeConstants.SW_SHOWMINNOACTIVE => IsMinimized(window),
                NativeConstants.SW_SHOWMAXIMIZED => IsMaximized(window),
                // A window that was maximized before it was minimized is restored to maximized.
                _ => !IsMinimized(window) && (wasMinimized || !IsMaximized(window)),
            };
    }

    public WindowActionResult Activate(nint window, CancellationToken cancellationToken)
    {
        if (IsMinimized(window))
        {
            var restored = Show(window, NativeConstants.SW_RESTORE, cancellationToken);
            if (restored != WindowActionResult.Done)
                return restored;
        }
        // Not posted: Windows changes the foreground at once and tells the window's thread afterwards.
        // It says no for a window that is gone, and also where it only keeps another one in front.
        return Run(
            window,
            () => SetForeground(window) || NativeMethods.IsWindow(window),
            () => Foreground() == window,
            cancellationToken
        );
    }

    public static WindowActionResult MoveResize(nint window, AutoRect place, CancellationToken cancellationToken)
    {
        const uint flags = NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_ASYNCWINDOWPOS;
        var handle = new WindowHandle(window);
        return Run(
            window,
            () => NativeMethods.SetWindowPos(window, 0, place.Left, place.Top, place.Width, place.Height, flags),
            () => IsAt(handle.Rect, place, handle.IsDpiScaled),
            cancellationToken
        );
    }

    internal static bool IsAt(AutoRect at, AutoRect asked, bool scaled)
    {
        var slack = scaled ? ScaledSlack : 0;
        return Math.Abs(at.Left - asked.Left) <= slack
            && Math.Abs(at.Top - asked.Top) <= slack
            && Math.Abs(at.Width - asked.Width) <= slack
            && Math.Abs(at.Height - asked.Height) <= slack;
    }

    static WindowActionResult Run(nint window, Func<bool> ask, Func<bool> isReached, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (NativeMethods.IsHungAppWindow(window))
            return WindowActionResult.NotResponding;
        if (!ask())
            return WindowActionResult.Refused;

        long? lastAnswer = null;
        var settled = 0L;
        while (true)
        {
            // In this order: Windows calls a window maximized while the window is still at work on the change, and an answer
            // after that says it has finished.
            var reached = isReached();
            var answers = Answers(window);
            if (reached && answers)
                return WindowActionResult.Done;
            if (!NativeMethods.IsWindow(window))
                return WindowActionResult.Refused;
            if (NativeMethods.IsHungAppWindow(window))
                return WindowActionResult.NotResponding;
            if (!answers)
            {
                // The wait for the answer was the pause. Another would miss a slow window that looks just then, each time.
                cancellationToken.ThrowIfCancellationRequested();
                continue;
            }
            var now = Environment.TickCount64;
            settled += Math.Min(now - (lastAnswer ?? now), LongestPauseMilliseconds);
            if (settled >= SettleMilliseconds)
                return WindowActionResult.NotReached;
            lastAnswer = now;
            AutomationWait.Ms(PollMilliseconds, cancellationToken);
        }
    }

    static bool Answers(nint window) =>
        NativeMethods.SendMessageTimeoutW(
            window,
            NativeConstants.WM_NULL,
            0,
            0,
            NativeConstants.SMTO_ABORTIFHUNG,
            WindowInput.RoundTripSliceMilliseconds,
            out _
        ) != 0;
}
