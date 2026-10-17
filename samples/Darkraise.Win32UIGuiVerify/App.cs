namespace Darkraise.Win32UIGuiVerify;

using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Standard <c>DarkraiseApplication</c> bootstrap — the same one the demo uses, and the only public
/// way to stand up the message loop (<c>MessageLoop.Initialize</c> is internal). <c>OnStarted</c>
/// hands over the real root window, which is the host every check mounts into.
/// </summary>
public sealed class App : DarkraiseApplication
{
    /// <summary>Set by <see cref="Program"/> before <c>Run</c>; the check-name filter, if any.</summary>
    internal string? Filter { get; init; }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Win32UI — GUI verification";
        config.Theme = AppTheme.Dark;
        config.Surface = SurfacePalette.Neutral;
        // Never persist: a harness that switches themes mid-check must not write the last one it
        // happened to leave behind into the user's settings.
        config.PersistTheme = false;
        config.WindowWidth = 900;
        config.WindowHeight = 620;
        config.ShutdownMode = ShutdownMode.OnMainWindowClose;
        config.Assemblies = [typeof(App).Assembly];
    }

    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void OnStarted(Window rootWindow)
    {
        // Topmost: every check reads the COMPOSITED desktop, so anything overlapping the host would
        // be sampled instead of the control under test. Keeping the host in the topmost band is what
        // makes the pixel reads mean what they say.
        Native.SetWindowPos(
            rootWindow.Handle,
            Native.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE
        );
        Native.SetForegroundWindow(rootWindow.Handle);

        // Queued, not run inline: OnStarted fires BEFORE MessageLoop.Run, so this drains on the
        // first pump — with the loop actually running, as a real app's first frame would be.
        MessageLoop.BeginInvoke(() =>
        {
            if (Filter == "lifetime-close")
            {
                Checks.ApplicationLifetimeCheck.CloseRoot(rootWindow);
                return;
            }

            int failures;
            try
            {
                failures = CheckRunner.RunAll(rootWindow, Filter);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"HARNESS ERROR: {ex}");
                failures = Program.ExitHarnessError;
            }

            // Exit straight through the loop rather than closing the window: with
            // ShutdownMode.OnMainWindowClose a Close() would post its own WM_QUIT(0) and race this
            // exit code to zero. Teardown after Run() destroys the window either way.
            MessageLoop.Exit(failures);
        });
    }
}
