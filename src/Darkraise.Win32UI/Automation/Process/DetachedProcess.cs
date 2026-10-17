using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Darkraise.Win32UI.Automation.Interop;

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
    /// <exception cref="Win32Exception">The program could not be started.</exception>
    public static int Start(string fileName, IReadOnlyList<string> arguments, string? workingDirectory = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(arguments);

        var commandLine = CommandLine(fileName, arguments);
        const uint flags = NativeMethods.CREATE_NO_WINDOW | NativeMethods.CREATE_NEW_PROCESS_GROUP;
        if (
            TryCreate(
                fileName,
                commandLine,
                workingDirectory,
                flags | NativeMethods.CREATE_BREAKAWAY_FROM_JOB,
                out var id,
                out var error
            )
        )
            return id;
        // A job without breakaway permission refuses the flag; the child then stays in the caller's job.
        if (
            error == NativeMethods.ERROR_ACCESS_DENIED
            && TryCreate(fileName, commandLine, workingDirectory, flags, out id, out error)
        )
            return id;
        throw new Win32Exception(error, $"Could not start '{fileName}'.");
    }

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

    static bool TryCreate(
        string fileName,
        string commandLine,
        string? workingDirectory,
        uint flags,
        out int processId,
        out int error
    )
    {
        var startup = new STARTUPINFOW { Cb = (uint)Marshal.SizeOf<STARTUPINFOW>() };
        // CreateProcessW may write into the command-line buffer, so it must be a fresh, terminated array.
        var buffer = (commandLine + '\0').ToCharArray();
        if (!NativeMethods.CreateProcessW(fileName, buffer, 0, 0, false, flags, 0, workingDirectory, ref startup, out var info))
        {
            error = Marshal.GetLastPInvokeError();
            processId = 0;
            return false;
        }

        NativeMethods.CloseHandle(info.Thread);
        NativeMethods.CloseHandle(info.Process);
        error = 0;
        processId = (int)info.ProcessId;
        return true;
    }
}
