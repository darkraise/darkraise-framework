using System.Runtime.InteropServices;
using System.Security.Principal;
using Darkraise.Win32UI.Automation.Windows;
// 'System.Diagnostics' is qualified with global:: throughout this file because the
// compiler would otherwise try to resolve it as 'Darkraise.Win32UI.Automation.System.Diagnostics'
// (a sub-namespace of Darkraise.Win32UI.Automation.Process's parent) when implicit usings are active.
using SysProcess = global::System.Diagnostics.Process;

namespace Darkraise.Win32UI.Automation.Process;

/// <summary>
/// Static utilities for finding, terminating, waiting on, and inspecting processes.
/// All operations use only BCL types (<see cref="global::System.Diagnostics.Process"/>).
/// </summary>
public static class ProcessHelper
{
    // -------------------------------------------------------------------------
    // Finding
    // -------------------------------------------------------------------------

    /// <summary>
    /// Finds the first running process whose name matches <paramref name="name"/>
    /// (case-insensitive, without the .exe extension).
    /// Returns <see langword="null"/> if no match is found.
    /// The caller is responsible for disposing the returned instance.
    /// </summary>
    public static SysProcess? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var procs = SysProcess.GetProcessesByName(name);
        if (procs.Length == 0)
            return null;

        // Dispose all but the first match.
        for (var i = 1; i < procs.Length; i++)
            procs[i].Dispose();

        return procs[0];
    }

    /// <summary>
    /// Finds the process with the specified <paramref name="processId"/>.
    /// Returns <see langword="null"/> if no such process exists.
    /// The caller is responsible for disposing the returned instance.
    /// </summary>
    public static SysProcess? Find(int processId)
    {
        try
        {
            // GetProcessById throws ArgumentException when the process is not running.
            return SysProcess.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Returns all running processes whose name matches <paramref name="name"/>
    /// (case-insensitive, without the .exe extension).
    /// The caller is responsible for disposing each returned instance.
    /// </summary>
    public static SysProcess[] FindAll(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return SysProcess.GetProcessesByName(name);
    }

    /// <summary>
    /// Returns <see langword="true"/> if at least one process with the given
    /// <paramref name="name"/> is currently running.
    /// </summary>
    public static bool Exists(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var procs = SysProcess.GetProcessesByName(name);
        foreach (var p in procs)
            p.Dispose();
        return procs.Length > 0;
    }

    /// <summary>
    /// Returns <see langword="true"/> if a process with the given
    /// <paramref name="processId"/> is currently running.
    /// </summary>
    public static bool Exists(int processId)
    {
        try
        {
            using var proc = SysProcess.GetProcessById(processId);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // Terminating
    // -------------------------------------------------------------------------

    /// <summary>
    /// Terminates all processes whose name matches <paramref name="name"/>.
    /// Returns <see langword="true"/> if at least one process was found and killed
    /// (or had already exited by the time the kill was attempted).
    /// </summary>
    /// <param name="name">Process name without .exe extension.</param>
    /// <param name="waitForExit">Whether to wait for the process to fully exit.</param>
    /// <param name="timeoutMs">Maximum milliseconds to wait per process. 0 = do not wait.</param>
    public static bool Terminate(string name, bool waitForExit = true, int timeoutMs = 5000)
    {
        ArgumentNullException.ThrowIfNull(name);

        var procs = SysProcess.GetProcessesByName(name);
        if (procs.Length == 0)
            return false;

        var anyKilled = false;
        foreach (var proc in procs)
        {
            using (proc)
                anyKilled |= TerminateProcess(proc, waitForExit, timeoutMs);
        }

        return anyKilled;
    }

    /// <summary>
    /// Terminates the process with the specified <paramref name="processId"/>.
    /// Returns <see langword="true"/> if the process was found and killed successfully.
    /// </summary>
    /// <param name="processId">The PID of the target process.</param>
    /// <param name="waitForExit">Whether to wait for the process to fully exit.</param>
    /// <param name="timeoutMs">Maximum milliseconds to wait. 0 = do not wait.</param>
    public static bool Terminate(int processId, bool waitForExit = true, int timeoutMs = 5000)
    {
        try
        {
            using var proc = SysProcess.GetProcessById(processId);
            return TerminateProcess(proc, waitForExit, timeoutMs);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // Waiting
    // -------------------------------------------------------------------------

    /// <summary>
    /// Waits until a process named <paramref name="name"/> appears, or the timeout elapses.
    /// </summary>
    /// <param name="name">Process name without .exe extension.</param>
    /// <param name="timeoutSeconds">Maximum seconds to wait. 0 uses the default automation timeout.</param>
    /// <param name="cancellationToken">Ends the wait early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns><see langword="true"/> if the process started within the timeout.</returns>
    public static bool WaitForStart(string name, double timeoutSeconds = 30, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        return AutomationWait.WaitFor(timeoutSeconds, () => Exists(name), cancellationToken);
    }

    /// <summary>
    /// Waits until all processes named <paramref name="name"/> have exited.
    /// </summary>
    /// <param name="name">Process name without .exe extension.</param>
    /// <param name="timeoutSeconds">Maximum seconds to wait. 0 = wait indefinitely.</param>
    /// <param name="cancellationToken">Ends the wait early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns><see langword="true"/> if all matching processes exited within the timeout.</returns>
    public static bool WaitForExit(string name, double timeoutSeconds = 0, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);

        // 0 means indefinite — use a very large but finite value so AutomationWait can compute a deadline.
        if (timeoutSeconds <= 0)
            timeoutSeconds = double.MaxValue / 1000.0;

        return AutomationWait.WaitFor(timeoutSeconds, () => !Exists(name), cancellationToken);
    }

    /// <summary>
    /// Waits until the process with the given <paramref name="processId"/> has exited.
    /// </summary>
    /// <param name="processId">The PID of the process to wait for.</param>
    /// <param name="timeoutSeconds">Maximum seconds to wait. 0 = wait indefinitely.</param>
    /// <param name="cancellationToken">Ends the wait early with an <see cref="OperationCanceledException"/>.</param>
    /// <returns><see langword="true"/> if the process exited within the timeout.</returns>
    public static bool WaitForExit(int processId, double timeoutSeconds = 0, CancellationToken cancellationToken = default)
    {
        if (timeoutSeconds <= 0)
            timeoutSeconds = double.MaxValue / 1000.0;

        return AutomationWait.WaitFor(timeoutSeconds, () => !Exists(processId), cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Info
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the main window handle of the first process named <paramref name="name"/>.
    /// Returns <see cref="WindowHandle.Null"/> if no process or window is found.
    /// </summary>
    public static WindowHandle GetMainWindow(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        using var proc = Find(name);
        return proc is null ? WindowHandle.Null : GetMainWindowHandle(proc);
    }

    /// <summary>
    /// Gets the main window handle of the process with the given <paramref name="processId"/>.
    /// Returns <see cref="WindowHandle.Null"/> if the process or its window is not found.
    /// </summary>
    public static WindowHandle GetMainWindow(int processId)
    {
        using var proc = Find(processId);
        return proc is null ? WindowHandle.Null : GetMainWindowHandle(proc);
    }

    /// <summary>Gets the PID of the current process.</summary>
    public static int CurrentProcessId => Environment.ProcessId;

    /// <summary>
    /// Returns <see langword="true"/> if the current process is running with elevated
    /// (administrator) privileges on Windows.
    /// </summary>
    public static bool IsElevated
    {
        get
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return false;

            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>
    /// Lets another process bring a window to the foreground, passing on this process's own right to do so. Returns
    /// false when this process has no such right to pass on, or the process does not exist.
    /// </summary>
    public static bool AllowSetForeground(int processId) =>
        processId > 0 && Interop.NativeMethods.AllowSetForegroundWindow((uint)processId);

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    static bool TerminateProcess(SysProcess proc, bool waitForExit, int timeoutMs)
    {
        try
        {
            if (proc.HasExited)
                return true;

            proc.Kill(entireProcessTree: true);

            if (waitForExit && timeoutMs > 0)
                return proc.WaitForExit(timeoutMs);

            return true;
        }
        catch (InvalidOperationException)
        {
            // Process already exited between HasExited check and Kill.
            return true;
        }
        catch
        {
            return false;
        }
    }

    static WindowHandle GetMainWindowHandle(SysProcess proc)
    {
        try
        {
            var hwnd = proc.MainWindowHandle;
            return hwnd == nint.Zero ? WindowHandle.Null : new WindowHandle(hwnd);
        }
        catch
        {
            return WindowHandle.Null;
        }
    }
}
