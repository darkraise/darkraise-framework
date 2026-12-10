using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Diagnostics;

/// <summary>How much of the target process a minidump carries.</summary>
public enum DumpKind
{
    /// <summary>Thread stacks, the loaded module list and the exception record: enough for a stack trace.</summary>
    Normal = 0x0,

    /// <summary>Everything <see cref="Normal"/> holds plus the data sections of the loaded modules, so global
    /// and static variables can be read.</summary>
    WithDataSegs = 0x1,
}

/// <summary>
/// Local minidumps of this process or another one. A self-dump launches a helper copy of the executable,
/// which answers <see cref="HelperSwitch"/> through <see cref="TryRunHelper"/> before any other startup work.
/// </summary>
public static partial class CrashDump
{
    /// <summary>The switch the dump helper answers to. A host's <c>Main</c> calls <see cref="TryRunHelper"/>
    /// first, so a helper launch never touches the host's shell, engine or crash handlers.</summary>
    public const string HelperSwitch = "--write-dump";

    // dbghelp suspends every thread of the process it is dumping. When that process is the caller's
    // own, a suspended thread can already hold a process-wide lock dbghelp then needs, and the call
    // never returns -- with every thread suspended there is nothing left running to time it out.
    // Measured: an in-process implementation wedged 6 of 20 runs. A self-dump is therefore delegated
    // to a second copy of this executable, which dumps its parent from outside.
    private static readonly TimeSpan HelperTimeout = TimeSpan.FromSeconds(30);

    private const int ErrorFileNotFound = 2;
    private const int WaitTimeout = 258;

    private static volatile string? _lastHelperDiagnostic;

    /// <summary>
    /// Whatever the dump helper printed when it last failed, or <c>null</c> after a success. The
    /// helper reports the Win32 error behind a failed <c>MiniDumpWriteDump</c>, and the exit code
    /// alone cannot carry it. Diagnostic only — never part of the success contract.
    /// </summary>
    public static string? LastHelperDiagnostic => _lastHelperDiagnostic;

    /// <summary>Writes a local-only minidump of this process through a helper copy of the executable;
    /// never uploaded. <see cref="TryWriteSelf"/> reports why a dump failed.</summary>
    public static bool WriteSelf(string path, DumpKind kind = DumpKind.Normal, string? helperExePath = null) =>
        TryWriteSelf(path, kind, out _, helperExePath);

    /// <summary>Writes a local-only minidump of this process through a helper copy of the executable, as
    /// <see cref="WriteSelf"/> does, and reports why a failed dump failed.</summary>
    /// <param name="path">Where the dump is written; its folder is created if needed.</param>
    /// <param name="kind">How much of the process the dump carries.</param>
    /// <param name="lastError">0 on success; otherwise the Win32 error, the helper's exit code, or 258 when the
    /// helper timed out.</param>
    /// <param name="helperExePath">The executable to run as the dump helper. Defaults to this
    /// process's own executable, which is what a shipped application wants; a host whose entry point
    /// does not answer <see cref="HelperSwitch"/> (a test runner, for one) must name a real helper instead.</param>
    public static bool TryWriteSelf(string path, DumpKind kind, out int lastError, string? helperExePath = null)
    {
        lastError = 0;
        string helper = helperExePath ?? Environment.ProcessPath ?? string.Empty;
        if (helper.Length == 0 || !File.Exists(helper))
        {
            lastError = ErrorFileNotFound;
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var startInfo = new ProcessStartInfo(helper)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // The helper prints the Win32 error behind a failed MiniDumpWriteDump. Without capturing
            // it, a failed dump reports only the helper's exit code, which says "the dump failed" and
            // nothing about why.
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(HelperSwitch);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(path);
        startInfo.ArgumentList.Add(kind.ToString());

        bool ok = false;
        try
        {
            using Process? helperProcess = Process.Start(startInfo);
            if (helperProcess is null)
            {
                lastError = ErrorFileNotFound;
            }
            else
            {
                // Read both pipes before waiting: a helper that filled one and blocked on the write
                // would never exit, and the 30 s bound would look like a hung dump rather than a
                // deadlocked pipe.
                Task<string> stdout = helperProcess.StandardOutput.ReadToEndAsync();
                Task<string> stderr = helperProcess.StandardError.ReadToEndAsync();

                if (!helperProcess.WaitForExit(HelperTimeout))
                {
                    // The bound is enforceable only because the dump runs outside this process:
                    // killing a wedged helper leaves this process running, where an in-process dump
                    // would have taken every thread down with it.
                    helperProcess.Kill(entireProcessTree: true);
                    lastError = WaitTimeout;
                }
                else
                {
                    ok = helperProcess.ExitCode == 0;
                    lastError = ok ? 0 : helperProcess.ExitCode;
                    _lastHelperDiagnostic =
                        ok ? null
                        : ($"{stdout.Result}{stderr.Result}").Trim() is { Length: > 0 } detail ? detail
                        : null;
                }
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            lastError = Marshal.GetLastPInvokeError();
        }

        if (!ok && File.Exists(path))
        {
            File.Delete(path);
        }
        return ok;
    }

    /// <summary>Writes a minidump of another live process. This is the only safe direction: a
    /// process may always be dumped from outside, never from within.</summary>
    public static bool WriteFor(int processId, string path, DumpKind kind = DumpKind.Normal) =>
        TryWriteFor(processId, path, kind, out _);

    /// <summary>
    /// Writes a minidump of another live process. <see cref="FileMode.Create"/> truncates a stub into place
    /// before the native call, so a failed dump would otherwise leave a 0-byte phantom file behind; it is
    /// deleted on failure.
    /// </summary>
    /// <param name="processId">The process to dump.</param>
    /// <param name="path">Where the dump is written; its folder is created if needed.</param>
    /// <param name="kind">How much of the process the dump carries.</param>
    /// <param name="lastError">0 on success; otherwise the Win32 error, so a failed dump is diagnosable
    /// instead of a silent false.</param>
    public static bool TryWriteFor(int processId, string path, DumpKind kind, out int lastError)
    {
        lastError = 0;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        bool ok = false;
        using (
            SafeProcessHandle target = new(
                NativeMethods.OpenProcess(ProcessQueryInformation | ProcessVmRead, bInheritHandle: false, (uint)processId),
                ownsHandle: true
            )
        )
        {
            if (target.IsInvalid)
            {
                lastError = Marshal.GetLastPInvokeError();
            }
            else
            {
                ok = RetryOnPartialCopy(() => WriteOnce(target, processId, path, kind), out lastError);
            }
        }

        if (!ok && File.Exists(path))
            File.Delete(path);
        return ok;
    }

    /// <summary>
    /// Answers a helper launch: when <paramref name="args"/> starts with <see cref="HelperSwitch"/>, parses
    /// <c>&lt;pid&gt; &lt;path&gt; [Normal|WithDataSegs]</c>, writes that process's dump and returns true with
    /// <paramref name="exitCode"/> 2 for unusable arguments, 3 for a failed write and 0 for a written dump.
    /// Returns false, writing nothing, for any other arguments.
    /// </summary>
    public static bool TryRunHelper(string[] args, TextWriter output, out int exitCode)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        exitCode = 0;
        if (args.Length == 0 || args[0] != HelperSwitch)
            return false;

        if (args.Length < 3 || !int.TryParse(args[1], CultureInfo.InvariantCulture, out int pid))
        {
            output.WriteLine($"Usage: <application> {HelperSwitch} <pid> <path> [Normal|WithDataSegs]");
            exitCode = 2;
            return true;
        }

        DumpKind kind = args.Length > 3 && Enum.TryParse(args[3], out DumpKind parsed) ? parsed : DumpKind.Normal;
        if (!TryWriteFor(pid, args[2], kind, out int lastError))
        {
            output.WriteLine($"Minidump write failed (Win32 error {lastError}).");
            exitCode = 3;
        }
        return true;
    }

    /// <summary>One <c>MiniDumpWriteDump</c> attempt: 0 on success, else the Win32 error behind it.
    /// <see cref="FileMode.Create"/> truncates, so a retry overwrites the partial file rather than
    /// appending to it.</summary>
    private static int WriteOnce(SafeProcessHandle target, int processId, string path, DumpKind kind)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        return MiniDumpWriteDump(
            target.DangerousGetHandle(),
            (uint)processId,
            fs.SafeFileHandle,
            (int)kind,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero
        )
            ? 0
            : Marshal.GetLastPInvokeError();
    }

    // Win32 299. MiniDumpWriteDump reports it when it could not read the whole target, which against
    // a live, busy process is a transient read window rather than a process that cannot be dumped:
    // dotnet-dump collect retries the same call up to five times on this error alone
    // (dotnet/diagnostics#3829). The bounded retry reduces how often this error reaches a caller but
    // does not eliminate it.
    private const int ErrorPartialCopy = 299;

    internal const int PartialCopyAttempts = 5;

    /// <summary>
    /// Runs <paramref name="attempt"/> until it succeeds or has failed
    /// <see cref="PartialCopyAttempts"/> times with <c>ERROR_PARTIAL_COPY</c>. Any other error is
    /// final on the first attempt: retrying a permission or handle failure would turn one honest
    /// error into five identical ones and delay reporting a dump that genuinely cannot be written.
    /// No delay between attempts — the contended read window this covers is the target's, and a
    /// sleep on a crash path buys nothing while the process is already dying.
    /// </summary>
    internal static bool RetryOnPartialCopy(Func<int> attempt, out int lastError)
    {
        lastError = 0;
        for (var i = 0; i < PartialCopyAttempts; i++)
        {
            lastError = attempt();
            if (lastError == 0)
                return true;
            if (lastError != ErrorPartialCopy)
                return false;
        }
        return false;
    }

    // winnt.h: PROCESS_QUERY_INFORMATION 0x0400, PROCESS_VM_READ 0x0010 -- the pair MiniDumpWriteDump
    // documents as the minimum for a target handle.
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessVmRead = 0x0010;

    [LibraryImport("dbghelp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MiniDumpWriteDump(
        IntPtr hProcess,
        uint processId,
        SafeFileHandle hFile,
        int dumpType,
        IntPtr exceptionParam,
        IntPtr userStreamParam,
        IntPtr callbackParam
    );
}
