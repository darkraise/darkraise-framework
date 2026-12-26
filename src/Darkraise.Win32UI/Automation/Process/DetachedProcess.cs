using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Darkraise.Win32UI.Core;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Automation.Process;

/// <summary>
/// Starts a program that keeps running after its starter and the starter's console are gone: no console window,
/// its own process group, and outside the starter's job object when that job allows it.
/// </summary>
[SupportedOSPlatform("windows")]
public static class DetachedProcess
{
    /// <summary>Starts a program detached from this process's console and, when allowed, its job.</summary>
    /// <param name="fileName">The program's full path; <c>PATH</c> is not searched and no extension is added.</param>
    /// <param name="arguments">The arguments, each quoted as needed.</param>
    /// <param name="workingDirectory">The program's working directory; null for this process's.</param>
    /// <returns>The new process id.</returns>
    /// <exception cref="Win32Exception">The program could not be started; the message ends with Windows' reason.</exception>
    public static int Start(string fileName, IReadOnlyList<string> arguments, string? workingDirectory = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(arguments);

        var info = Create(fileName, arguments, workingDirectory, CreationFlags(showWindow: false), ProcessShow.Default);
        NativeMethods.CloseHandle(info.Thread);
        NativeMethods.CloseHandle(info.Process);
        return (int)info.ProcessId;
    }

    /// <summary>
    /// Starts a program the way <see cref="Start"/> does and keeps its process handle, so the caller can wait for its
    /// exit and read its exit code.
    /// </summary>
    /// <param name="fileName">The program's full path; <c>PATH</c> is not searched and no extension is added.</param>
    /// <param name="arguments">The arguments, each quoted as needed.</param>
    /// <param name="workingDirectory">The program's working directory; null for this process's.</param>
    /// <param name="showWindow">
    /// True gives a console program a console window of its own; false starts it with none. A program with its own
    /// windows shows them either way.
    /// </param>
    /// <exception cref="Win32Exception">The program could not be started; the message ends with Windows' reason.</exception>
    public static StartedProcess StartTracked(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory = null,
        bool showWindow = false
    ) => StartTracked(fileName, arguments, workingDirectory, showWindow, ProcessShow.Default);

    /// <summary>
    /// Starts a program the way <see cref="StartTracked(string, IReadOnlyList{string}, string, bool)"/> does, and asks
    /// it to show its first window the way <paramref name="show"/> says.
    /// </summary>
    /// <param name="fileName">The program's full path; <c>PATH</c> is not searched and no extension is added.</param>
    /// <param name="arguments">The arguments, each quoted as needed.</param>
    /// <param name="workingDirectory">The program's working directory; null for this process's.</param>
    /// <param name="showWindow">
    /// True gives a console program a console window of its own; false starts it with none. A program with its own
    /// windows shows them either way.
    /// </param>
    /// <param name="show">
    /// How the program is asked to show its first window. The program reads the request when it first shows a window,
    /// and a program may ignore it.
    /// </param>
    /// <exception cref="Win32Exception">The program could not be started; the message ends with Windows' reason.</exception>
    public static StartedProcess StartTracked(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        bool showWindow,
        ProcessShow show
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(arguments);

        var info = Create(fileName, arguments, workingDirectory, CreationFlags(showWindow), show);
        NativeMethods.CloseHandle(info.Thread);
        return new StartedProcess(info.Process, (int)info.ProcessId);
    }

    internal static STARTUPINFOW StartupInfo(ProcessShow show)
    {
        var startup = new STARTUPINFOW { Cb = (uint)Marshal.SizeOf<STARTUPINFOW>() };
        if (show == ProcessShow.NoActivate)
        {
            startup.Flags = NativeMethods.STARTF_USESHOWWINDOW;
            startup.ShowWindow = NativeConstants.SW_SHOWNOACTIVATE;
        }
        return startup;
    }

    // Without CREATE_NO_WINDOW a console child would share its starter's console, which has no window when the
    // starter itself runs windowless, so a shown program gets a console of its own.
    internal static uint CreationFlags(bool showWindow) =>
        NativeMethods.CREATE_NEW_PROCESS_GROUP | (showWindow ? NativeMethods.CREATE_NEW_CONSOLE : NativeMethods.CREATE_NO_WINDOW);

    /// <summary>Builds a command line that <c>CommandLineToArgvW</c> splits back into exactly these arguments.</summary>
    internal static string CommandLine(string fileName, IReadOnlyList<string> arguments)
    {
        var builder = new StringBuilder();
        AppendQuoted(builder, fileName);
        foreach (var argument in arguments)
        {
            builder.Append(' ');
            AppendQuoted(builder, argument);
        }
        return builder.ToString();
    }

    // Backslashes are literal except before a quote: there each pair becomes one backslash and an odd one escapes
    // the quote, so a closing quote needs every trailing backslash doubled.
    static void AppendQuoted(StringBuilder builder, string argument)
    {
        if (argument.Length > 0 && argument.AsSpan().IndexOfAny(" \t\n\v\"") < 0)
        {
            builder.Append(argument);
            return;
        }

        builder.Append('"');
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            if (c == '"')
                builder.Append('\\', backslashes * 2 + 1);
            else
                builder.Append('\\', backslashes);
            builder.Append(c);
            backslashes = 0;
        }
        builder.Append('\\', backslashes * 2);
        builder.Append('"');
    }

    static PROCESS_INFORMATION Create(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        uint flags,
        ProcessShow show
    ) => Create(fileName, arguments, workingDirectory, flags, new STARTUPINFOEXW { StartupInfo = StartupInfo(show) });

    /// <summary>
    /// Starts a program outside the caller's job, or inside it when the job does not let it leave. The program inherits
    /// the handles its startup's attribute list names, and none without a list.
    /// </summary>
    /// <exception cref="Win32Exception">The program could not be started; the message ends with Windows' reason.</exception>
    internal static PROCESS_INFORMATION Create(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        uint flags,
        STARTUPINFOEXW startup
    )
    {
        var commandLine = CommandLine(fileName, arguments);
        if (
            TryCreate(
                fileName,
                commandLine,
                workingDirectory,
                flags | NativeMethods.CREATE_BREAKAWAY_FROM_JOB,
                startup,
                out var info,
                out var error
            )
        )
            return info;
        // A job without breakaway permission refuses the flag; the child then stays in the caller's job.
        if (
            error == NativeMethods.ERROR_ACCESS_DENIED
            && TryCreate(fileName, commandLine, workingDirectory, flags, startup, out info, out error)
        )
            return info;
        throw new Win32Exception(error, $"Could not start '{fileName}'. {new Win32Exception(error).Message}");
    }

    static bool TryCreate(
        string fileName,
        string commandLine,
        string? workingDirectory,
        uint flags,
        STARTUPINFOEXW startup,
        out PROCESS_INFORMATION info,
        out int error
    )
    {
        var inherits = startup.AttributeList != 0;
        if (inherits)
            flags |= NativeMethods.EXTENDED_STARTUPINFO_PRESENT;
        // CreateProcessW may write into the command-line buffer, so it must be a fresh, terminated array.
        var buffer = (commandLine + '\0').ToCharArray();
        if (NativeMethods.CreateProcessW(fileName, buffer, 0, 0, inherits, flags, 0, workingDirectory, ref startup, out info))
        {
            error = 0;
            return true;
        }

        error = Marshal.GetLastPInvokeError();
        return false;
    }
}

/// <summary>How a started program is asked to show its first window.</summary>
public enum ProcessShow
{
    /// <summary>The program shows its window as it chooses; a new window usually comes to the front.</summary>
    Default,

    /// <summary>Asks the program to show its first window without activating it; the foreground stays where it is.</summary>
    NoActivate,
}

/// <summary>
/// A program started by <c>DetachedProcess.StartTracked</c>. It holds the process handle, so no other process
/// can take the id while this object lives, and the exit code stays readable after the program exits. Disposing it
/// closes the handle and leaves the program running.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class StartedProcess : IDisposable
{
    readonly SafeProcessHandle _handle;

    internal StartedProcess(nint processHandle, int id)
    {
        _handle = new SafeProcessHandle(processHandle, ownsHandle: true);
        Id = id;
    }

    /// <summary>The process id.</summary>
    public int Id { get; }

    /// <summary>Whether the program has exited.</summary>
    /// <exception cref="ObjectDisposedException">This object was disposed.</exception>
    public bool HasExited
    {
        get
        {
            ObjectDisposedException.ThrowIf(_handle.IsClosed, this);
            var added = false;
            _handle.DangerousAddRef(ref added);
            try
            {
                return NativeMethods.WaitForSingleObject(_handle.DangerousGetHandle(), 0) == NativeMethods.WAIT_OBJECT_0;
            }
            finally
            {
                if (added)
                    _handle.DangerousRelease();
            }
        }
    }

    /// <summary>Waits for the program to exit and returns its exit code. Cancelling the wait leaves the program running.</summary>
    /// <exception cref="ObjectDisposedException">This object was disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled first.</exception>
    public Task<int> WaitForExitAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_handle.IsClosed, this);
        // A dedicated thread blocks on the process and the token together: a program that runs for hours holds no
        // pool thread, and a cancellation wakes the wait at once.
        return Task.Factory.StartNew(
            () => WaitForExit(cancellationToken),
            cancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );
    }

    /// <summary>Ends this program and none it started; does nothing when it has already ended.</summary>
    internal void Kill() => _ = NativeMethods.TerminateProcess(_handle.DangerousGetHandle(), 1);

    /// <summary>Closes the process handle. The program keeps running.</summary>
    public void Dispose() => _handle.Dispose();

    int WaitForExit(CancellationToken cancellationToken)
    {
        var added = false;
        // Keeps Dispose from closing the handle while this thread waits on it.
        _handle.DangerousAddRef(ref added);
        try
        {
            var raw = _handle.DangerousGetHandle();
            using var exited = new ProcessExitWaitHandle(raw);
            if (WaitHandle.WaitAny([exited, cancellationToken.WaitHandle]) != 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (!NativeMethods.GetExitCodeProcess(raw, out var exitCode))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), $"The exit code of process {Id} is unknown.");
            return (int)exitCode;
        }
        finally
        {
            if (added)
                _handle.DangerousRelease();
        }
    }

    sealed class ProcessExitWaitHandle : WaitHandle
    {
        public ProcessExitWaitHandle(nint processHandle) => SafeWaitHandle = new SafeWaitHandle(processHandle, ownsHandle: false);
    }
}
