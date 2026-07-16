namespace Darkraise.Win32UIGuiVerify;

/// <summary>
/// GUI verification harness. Opens ONE real window on a real message pump, runs the registered
/// on-screen checks against it, and exits with the failure count.
///
/// This exists because the xUnit suite is enforced HWND-free: <c>NativeWindow.DisallowHandleCreation</c>
/// is armed for the whole test assembly, so anything that can only be proven against a real HWND, a
/// real DWM frame, or real composited pixels lives here instead.
///
/// Usage: <c>dotnet run --project samples/Darkraise.Win32UIGuiVerify [-- &lt;name-filter&gt;]</c>
/// Exit code: the number of failed checks (0 = all passed).
/// </summary>
public static class Program
{
    /// <summary>Hard cap on the whole run — the harness must never hang unattended.</summary>
    private const int WatchdogMs = 120_000;

    private const int ExitWatchdog = 99;
    internal const int ExitHarnessError = 98;

    [STAThread]
    public static int Main(string[] args)
    {
        // The pump, a check, or DWM can all block; nothing here is allowed to hang a machine that
        // no one is watching. Environment.Exit is deliberate — it does not need the UI thread.
        using var watchdog = new Timer(
            _ =>
            {
                Console.Error.WriteLine($"WATCHDOG: run exceeded {WatchdogMs / 1000}s — force-exiting.");
                Console.Error.Flush();
                Console.Out.Flush();
                Environment.Exit(ExitWatchdog);
            },
            null,
            WatchdogMs,
            Timeout.Infinite
        );

        new App { Filter = args.Length > 0 ? args[0] : null }.Run();

        // DarkraiseApplication.Run sets Environment.ExitCode from the message loop's exit code,
        // which App.OnStarted set to the failure count.
        return Environment.ExitCode;
    }
}
