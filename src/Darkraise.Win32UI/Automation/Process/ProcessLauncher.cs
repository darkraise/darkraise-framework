using System.ComponentModel;
using System.Text;
using Darkraise.Win32UI.Core;
// Alias required because the 'Darkraise.Win32UI.Automation.System' namespace introduced by
// RegistryHelper/Sound would otherwise cause 'System.Diagnostics' to resolve as
// 'Darkraise.Win32UI.Automation.System.Diagnostics' inside the Darkraise.Win32UI.Automation.Process namespace.
using SysDiagnostics = global::System.Diagnostics;

namespace Darkraise.Win32UI.Automation.Process;

/// <summary>
/// Static helpers for launching processes with various options.
/// All operations use only BCL types (<see cref="SysDiagnostics.Process"/>).
/// </summary>
public static class ProcessLauncher
{
    // -------------------------------------------------------------------------
    // Simple launch
    // -------------------------------------------------------------------------

    /// <summary>
    /// Starts a process and returns the created <see cref="SysDiagnostics.Process"/> instance.
    /// The caller is responsible for disposing the returned process.
    /// Returns <see langword="null"/> if the process could not be started.
    /// </summary>
    /// <param name="fileName">Executable path or file to open.</param>
    /// <param name="arguments">Command-line arguments, or <see langword="null"/>.</param>
    /// <param name="workingDirectory">Working directory, or <see langword="null"/> to inherit the current directory.</param>
    /// <param name="hidden">
    /// When <see langword="true"/> the process window is hidden (no console window or visible UI).
    /// </param>
    public static SysDiagnostics.Process? Run(
        string fileName,
        string? arguments = null,
        string? workingDirectory = null,
        bool hidden = false
    )
    {
        ArgumentNullException.ThrowIfNull(fileName);

        var psi = BuildStartInfo(fileName, arguments, workingDirectory);

        if (hidden)
        {
            psi.WindowStyle = SysDiagnostics.ProcessWindowStyle.Hidden;
            psi.CreateNoWindow = true;
        }

        try
        {
            return SysDiagnostics.Process.Start(psi);
        }
        catch
        {
            return null;
        }
    }

    // -------------------------------------------------------------------------
    // Launch and wait
    // -------------------------------------------------------------------------

    /// <summary>
    /// Starts a process, waits for it to exit, and returns its exit code.
    /// Returns <c>-1</c> if the process could not be started or the timeout elapsed.
    /// </summary>
    /// <param name="fileName">Executable path or file to open.</param>
    /// <param name="arguments">Command-line arguments, or <see langword="null"/>.</param>
    /// <param name="workingDirectory">Working directory, or <see langword="null"/>.</param>
    /// <param name="timeoutMs">
    /// Maximum time to wait in milliseconds. 0 (the default) means wait indefinitely.
    /// </param>
    public static int RunWait(string fileName, string? arguments = null, string? workingDirectory = null, int timeoutMs = 0)
    {
        ArgumentNullException.ThrowIfNull(fileName);

        var psi = BuildStartInfo(fileName, arguments, workingDirectory);
        psi.WindowStyle = SysDiagnostics.ProcessWindowStyle.Hidden;
        psi.CreateNoWindow = true;

        try
        {
            using var proc = SysDiagnostics.Process.Start(psi);
            if (proc is null)
                return -1;

            if (timeoutMs > 0)
            {
                var exited = proc.WaitForExit(timeoutMs);
                return exited ? proc.ExitCode : -1;
            }

            proc.WaitForExit();
            return proc.ExitCode;
        }
        catch
        {
            return -1;
        }
    }

    // -------------------------------------------------------------------------
    // Elevated launch
    // -------------------------------------------------------------------------

    /// <summary>
    /// Starts a process with the "runas" verb, which prompts the UAC elevation dialog.
    /// The caller is responsible for disposing the returned process.
    /// Returns <see langword="null"/> if the user cancels or elevation fails.
    /// </summary>
    /// <param name="fileName">Executable path.</param>
    /// <param name="arguments">Command-line arguments, or <see langword="null"/>.</param>
    public static SysDiagnostics.Process? RunAs(string fileName, string? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(fileName);

        var psi = new SysDiagnostics.ProcessStartInfo(fileName) { Verb = "runas", UseShellExecute = true };

        if (arguments is not null)
            psi.Arguments = arguments;

        try
        {
            return SysDiagnostics.Process.Start(psi);
        }
        catch (Win32Exception)
        {
            // User cancelled the UAC prompt.
            return null;
        }
        catch
        {
            return null;
        }
    }

    // -------------------------------------------------------------------------
    // Capture output
    // -------------------------------------------------------------------------

    /// <summary>
    /// Starts a process, captures its stdout and stderr, and returns a
    /// <see cref="ProcessOutput"/> containing the exit code and captured output.
    /// </summary>
    /// <param name="fileName">Executable path.</param>
    /// <param name="arguments">Command-line arguments, or <see langword="null"/>.</param>
    /// <param name="workingDirectory">Working directory, or <see langword="null"/>.</param>
    /// <param name="timeoutMs">
    /// Maximum time to wait in milliseconds. Defaults to 60 000 ms (1 minute).
    /// </param>
    /// <returns>
    /// The output; when the process could not be started, <see cref="ProcessOutput.StartError"/> holds the reason.
    /// </returns>
    public static ProcessOutput RunCapture(
        string fileName,
        string? arguments = null,
        string? workingDirectory = null,
        int timeoutMs = 60_000
    )
    {
        ArgumentNullException.ThrowIfNull(fileName);

        var psi = BuildStartInfo(fileName, arguments, workingDirectory);
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WindowStyle = SysDiagnostics.ProcessWindowStyle.Hidden;

        var stdOut = new StringBuilder();
        var stdErr = new StringBuilder();
        var started = false;

        try
        {
            using var proc = new SysDiagnostics.Process { StartInfo = psi };

            proc.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                    stdOut.AppendLine(e.Data);
            };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                    stdErr.AppendLine(e.Data);
            };

            started = proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            var exited = timeoutMs > 0 ? proc.WaitForExit(timeoutMs) : true;
            if (!exited)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                { /* best-effort */
                }
                proc.WaitForExit(5_000);
            }

            // WaitForExit() (no argument) ensures async output readers are flushed.
            proc.WaitForExit();

            return new ProcessOutput
            {
                ExitCode = proc.ExitCode,
                StandardOutput = stdOut.ToString().TrimEnd(),
                StandardError = stdErr.ToString().TrimEnd(),
            };
        }
        catch (Exception ex)
        {
            return new ProcessOutput
            {
                ExitCode = -1,
                StandardOutput = "",
                StandardError = ex.Message,
                StartError = started
                    ? null
                    : ex as Win32Exception ?? new Win32Exception(NativeMethods.ERROR_INVALID_PARAMETER, ex.Message),
            };
        }
    }

    // -------------------------------------------------------------------------
    // Open with default application
    // -------------------------------------------------------------------------

    /// <summary>
    /// Opens a file or URL with the operating system's default application
    /// (equivalent to double-clicking the item in Explorer).
    /// </summary>
    /// <param name="pathOrUrl">A file path, directory path, or URL.</param>
    public static void Open(string pathOrUrl)
    {
        ArgumentNullException.ThrowIfNull(pathOrUrl);

        var psi = new SysDiagnostics.ProcessStartInfo(pathOrUrl) { UseShellExecute = true };

        SysDiagnostics.Process.Start(psi);
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    static SysDiagnostics.ProcessStartInfo BuildStartInfo(string fileName, string? arguments, string? workingDirectory)
    {
        var psi = new SysDiagnostics.ProcessStartInfo(fileName) { UseShellExecute = false };

        if (arguments is not null)
            psi.Arguments = arguments;

        if (workingDirectory is not null)
            psi.WorkingDirectory = workingDirectory;

        return psi;
    }
}

/// <summary>
/// Represents the result of a process execution captured via
/// <see cref="ProcessLauncher.RunCapture"/>.
/// </summary>
public sealed class ProcessOutput
{
    /// <summary>The exit code returned by the process. <c>-1</c> indicates a launch failure or timeout.</summary>
    public int ExitCode { get; init; }

    /// <summary>All text written to the standard output stream.</summary>
    public string StandardOutput { get; init; } = "";

    /// <summary>All text written to the standard error stream.</summary>
    public string StandardError { get; init; } = "";

    /// <summary>
    /// Why the process could not be started, Windows' error code in <see cref="Win32Exception.NativeErrorCode"/>; null when
    /// it was started, whatever its exit code. A start that failed before Windows was asked, as with an empty file name,
    /// has the code of an invalid parameter (87).
    /// </summary>
    public Win32Exception? StartError { get; init; }

    /// <summary>Returns <see langword="true"/> if <see cref="ExitCode"/> is zero.</summary>
    public bool Success => ExitCode == 0;
}
