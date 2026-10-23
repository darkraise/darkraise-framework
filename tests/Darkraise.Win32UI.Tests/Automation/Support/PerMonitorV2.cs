using System.Runtime.ExceptionServices;
using Darkraise.Win32UI.Automation.Capture;

namespace Darkraise.Win32UI.Tests.Automation.Support;

/// <summary>
/// Runs code on a new thread that is per-monitor v2 DPI aware, as the capture overlay and its workers are, so window
/// rects, MSAA locations and cursor positions are the physical pixels the pickers see. The test executable has no
/// manifest, so its own threads are not per-monitor aware.
/// </summary>
internal static class PerMonitorV2
{
    public static void Run(Action action) =>
        Run(() =>
        {
            action();
            return 0;
        });

    public static T Run<T>(Func<T> action)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            CaptureNative.UsePerMonitorV2();
            try
            {
                result = action();
            }
            catch (Exception exception)
            {
                error = ExceptionDispatchInfo.Capture(exception);
            }
        })
        {
            IsBackground = true,
            Name = nameof(PerMonitorV2),
        };
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60)))
            throw new TimeoutException("The per-monitor v2 thread did not finish within 60 s.");
        error?.Throw();
        return result;
    }
}
