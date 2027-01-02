using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Darkraise.Win32UI.Core;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Git;

// Starts a process already inside a job (PROC_THREAD_ATTRIBUTE_JOB_LIST), suspended until it is wrapped in a Process,
// so nothing it starts can run outside the job. The child inherits exactly its three pipe ends
// (PROC_THREAD_ATTRIBUTE_HANDLE_LIST).
internal static unsafe class WindowsProcessLauncher
{
    // Process.Start makes inheritable duplicates of the child's handles and creates the child with bInheritHandles while it
    // holds this private lock, for writing or, when the caller names the inherited handles, for reading. Taking it for
    // writing excludes both, so a concurrent Process.Start cannot inherit git's pipe ends and hold them open after git exits.
    internal static readonly Lazy<ReaderWriterLockSlim?> ProcessStartLock = new(FindProcessStartLock);

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "s_processStartLock")]
    private static extern ref ReaderWriterLockSlim RuntimeStartLock(
        [UnsafeAccessorType("System.Diagnostics.ProcessUtils, System.Diagnostics.Process")] object? utils
    );

    private static ReaderWriterLockSlim? FindProcessStartLock()
    {
        try
        {
            return RuntimeStartLock(null);
        }
        catch (Exception ex) when (ex is MissingFieldException or TypeLoadException)
        {
            return null;
        }
    }

    private const uint PipeBufferBytes = 65536;

    private static int s_pipeCounter;

    // The parent ends are overlapped named-pipe servers, so their reads and writes wait on the I/O completion port
    // instead of holding a thread-pool thread; git gets ordinary synchronous client ends, as with anonymous pipes.
    internal static (Process Process, Stream StandardInput, Stream StandardOutput, Stream StandardError) Launch(
        ProcessStartInfo startInfo,
        nint job,
        ReaderWriterLockSlim startLock,
        Func<string>? pipeName = null
    )
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        ArgumentNullException.ThrowIfNull(startLock);
        if (
            startInfo.UseShellExecute
            || !startInfo.RedirectStandardInput
            || !startInfo.RedirectStandardOutput
            || !startInfo.RedirectStandardError
            || startInfo.Arguments.Length > 0
            || !string.IsNullOrEmpty(startInfo.UserName)
            || !string.IsNullOrEmpty(startInfo.Domain)
            || startInfo.Password is not null
            || startInfo.PasswordInClearText is not null
            || startInfo.LoadUserProfile
        )
            throw new ArgumentException(
                "The launcher redirects every standard stream, takes ArgumentList only, never uses the shell and always runs as the current user.",
                nameof(startInfo)
            );

        var commandLine = CommandLine(startInfo);
        var environment = EnvironmentBlock(startInfo.Environment);
        var flags =
            NativeMethods.CREATE_SUSPENDED
            | NativeMethods.CREATE_UNICODE_ENVIRONMENT
            | NativeMethods.EXTENDED_STARTUPINFO_PRESENT
            | (startInfo.CreateNoWindow ? NativeMethods.CREATE_NO_WINDOW : 0);
        var directory = string.IsNullOrEmpty(startInfo.WorkingDirectory) ? null : startInfo.WorkingDirectory;
        pipeName ??= DefaultPipeName;

        // CreateProcess reads the attribute values when it runs, so they must live until it returns.
        var values = stackalloc nint[4];
        nint inRead = 0,
            inWrite = 0,
            outRead = 0,
            outWrite = 0,
            errRead = 0,
            errWrite = 0,
            attributes = 0,
            descriptor = 0;
        var info = default(PROCESS_INFORMATION);
        var created = false;
        try
        {
            descriptor = CurrentUserDescriptor();
            startLock.EnterWriteLock();
            try
            {
                CreateOverlappedPipe(pipeName(), inbound: false, descriptor, ref inWrite, ref inRead);
                CreateOverlappedPipe(pipeName(), inbound: true, descriptor, ref outRead, ref outWrite);
                CreateOverlappedPipe(pipeName(), inbound: true, descriptor, ref errRead, ref errWrite);
                attributes = AttributeList(values, inRead, outWrite, errWrite, job);

                var startup = new STARTUPINFOEXW();
                startup.StartupInfo.Cb = (uint)sizeof(STARTUPINFOEXW);
                startup.StartupInfo.Flags = NativeMethods.STARTF_USESTDHANDLES;
                startup.StartupInfo.StdInput = inRead;
                startup.StartupInfo.StdOutput = outWrite;
                startup.StartupInfo.StdError = errWrite;
                startup.AttributeList = attributes;
                fixed (char* block = environment)
                {
                    if (
                        !NativeMethods.CreateProcessW(
                            null,
                            commandLine,
                            0,
                            0,
                            true,
                            flags,
                            (nint)block,
                            directory,
                            ref startup,
                            out info
                        )
                    )
                        throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
                created = true;
            }
            finally
            {
                // Inheritable, so they are closed before the lock is released: a concurrent Process.Start must
                // never inherit them.
                Close(ref inRead);
                Close(ref outWrite);
                Close(ref errWrite);
                startLock.ExitWriteLock();
            }

            // Still suspended, so it cannot have exited: GetProcessById throws for a process that is gone, and the
            // handle opened here keeps ExitCode readable after it exits.
            var process = Process.GetProcessById((int)info.ProcessId);
            FileStream? input = null;
            FileStream? output = null;
            FileStream? error = null;
            try
            {
                _ = process.Handle;
                // Unbuffered, so every write reaches git at once.
                input = Wrap(ref inWrite, FileAccess.Write, bufferSize: 0);
                output = Wrap(ref outRead, FileAccess.Read, bufferSize: 4096);
                error = Wrap(ref errRead, FileAccess.Read, bufferSize: 4096);
                if (NativeMethods.ResumeThread(info.Thread) == uint.MaxValue)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                return (process, input, output, error);
            }
            catch
            {
                input?.Dispose();
                output?.Dispose();
                error?.Dispose();
                process.Dispose();
                throw;
            }
        }
        catch
        {
            if (created)
                _ = NativeMethods.TerminateJobObject(job, 1);
            throw;
        }
        finally
        {
            Close(ref inRead);
            Close(ref outWrite);
            Close(ref errWrite);
            Close(ref inWrite);
            Close(ref outRead);
            Close(ref errRead);
            if (info.Thread != 0)
                _ = NativeMethods.CloseHandle(info.Thread);
            if (info.Process != 0)
                _ = NativeMethods.CloseHandle(info.Process);
            if (attributes != 0)
            {
                NativeMethods.DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }
            if (descriptor != 0)
                _ = NativeMethods.LocalFree(descriptor);
        }
    }

    internal static string DefaultPipeName() =>
        $@"\\.\pipe\darkraise-git-{Environment.ProcessId}-{Interlocked.Increment(ref s_pipeCounter)}-{Guid.NewGuid():N}";

    // Only the current user may open the pipes; other accounts are outside the trust boundary.
    private static nint CurrentUserDescriptor()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new InvalidOperationException("The current user has no SID.");
        if (
            !NativeMethods.ConvertStringSecurityDescriptorToSecurityDescriptorW(
                $"D:P(A;;GA;;;{sid})",
                NativeMethods.SDDL_REVISION_1,
                out var descriptor,
                0
            )
        )
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        return descriptor;
    }

    // One instance, created first: opening the client end here proves no other process holds it, so a launch whose
    // client open fails (ERROR_PIPE_BUSY included) fails closed. A handle is stored the moment it exists, and only
    // when valid, so the caller's cleanup closes exactly what was opened.
    private static void CreateOverlappedPipe(string name, bool inbound, nint descriptor, ref nint parent, ref nint child)
    {
        var security = new SECURITY_ATTRIBUTES
        {
            Length = (uint)sizeof(SECURITY_ATTRIBUTES),
            SecurityDescriptor = descriptor,
            InheritHandle = 0,
        };
        var server = NativeMethods.CreateNamedPipeW(
            name,
            (inbound ? NativeMethods.PIPE_ACCESS_INBOUND : NativeMethods.PIPE_ACCESS_OUTBOUND)
                | NativeMethods.FILE_FLAG_OVERLAPPED
                | NativeMethods.FILE_FLAG_FIRST_PIPE_INSTANCE,
            NativeMethods.PIPE_TYPE_BYTE
                | NativeMethods.PIPE_READMODE_BYTE
                | NativeMethods.PIPE_WAIT
                | NativeMethods.PIPE_REJECT_REMOTE_CLIENTS,
            1,
            PipeBufferBytes,
            PipeBufferBytes,
            0,
            (nint)(&security)
        );
        if (!IsValid(server))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        parent = server;

        var client = NativeMethods.CreateFileW(
            name,
            inbound
                ? NativeMethods.GENERIC_WRITE | NativeMethods.FILE_READ_ATTRIBUTES
                : NativeMethods.GENERIC_READ | NativeMethods.FILE_WRITE_ATTRIBUTES,
            0,
            0,
            NativeMethods.OPEN_EXISTING,
            0,
            0
        );
        if (!IsValid(client))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        child = client;
        if (!NativeMethods.SetHandleInformation(child, NativeMethods.HANDLE_FLAG_INHERIT, NativeMethods.HANDLE_FLAG_INHERIT))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    private static bool IsValid(nint handle) => handle != 0 && handle != NativeMethods.INVALID_HANDLE_VALUE;

    // The handles a process inherits and, unless it is 0, the job it starts in. values has room for all four and must
    // live until the process is created.
    internal static nint AttributeList(nint* values, nint standardInput, nint standardOutput, nint standardError, nint job)
    {
        var count = job == 0 ? 1 : 2;
        nuint size = 0;
        _ = NativeMethods.InitializeProcThreadAttributeList(0, count, 0, ref size);
        var list = Marshal.AllocHGlobal((nint)size);
        if (!NativeMethods.InitializeProcThreadAttributeList(list, count, 0, ref size))
        {
            var error = Marshal.GetLastPInvokeError();
            Marshal.FreeHGlobal(list);
            throw new Win32Exception(error);
        }

        values[0] = standardInput;
        values[1] = standardOutput;
        values[2] = standardError;
        values[3] = job;
        if (
            !NativeMethods.UpdateProcThreadAttribute(
                list,
                0,
                NativeMethods.PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                (nint)values,
                (nuint)(3 * sizeof(nint)),
                0,
                0
            )
            || (
                job != 0
                && !NativeMethods.UpdateProcThreadAttribute(
                    list,
                    0,
                    NativeMethods.PROC_THREAD_ATTRIBUTE_JOB_LIST,
                    (nint)(values + 3),
                    (nuint)sizeof(nint),
                    0,
                    0
                )
            )
        )
        {
            var error = Marshal.GetLastPInvokeError();
            NativeMethods.DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            throw new Win32Exception(error);
        }
        return list;
    }

    private static FileStream Wrap(ref nint handle, FileAccess access, int bufferSize)
    {
        var owner = new SafeFileHandle(handle, ownsHandle: true);
        handle = 0;
        try
        {
            return new FileStream(owner, access, bufferSize, isAsync: true);
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }

    private static void Close(ref nint handle)
    {
        if (handle == 0)
            return;
        _ = NativeMethods.CloseHandle(handle);
        handle = 0;
    }

    // Process.Start's command line for an ArgumentList (the runtime's PasteArguments): the file name quoted unless it
    // already is, then each argument, quoted only when it is empty or holds whitespace or a quote.
    internal static char[] CommandLine(ProcessStartInfo startInfo)
    {
        var builder = new StringBuilder();
        var fileName = startInfo.FileName.Trim();
        var quoted = fileName.Length > 1 && fileName.StartsWith('"') && fileName.EndsWith('"');
        if (!quoted)
            builder.Append('"');
        builder.Append(fileName);
        if (!quoted)
            builder.Append('"');
        foreach (var argument in startInfo.ArgumentList)
            AppendArgument(builder, argument);
        builder.Append('\0');
        return builder.ToString().ToCharArray();
    }

    // The quoting CommandLineToArgvW and the MSVC runtime undo: backslashes double only before a quote or the end.
    private static void AppendArgument(StringBuilder builder, string argument)
    {
        builder.Append(' ');
        if (argument.Length != 0 && !argument.Any(character => char.IsWhiteSpace(character) || character == '"'))
        {
            builder.Append(argument);
            return;
        }

        builder.Append('"');
        var index = 0;
        while (index < argument.Length)
        {
            var character = argument[index++];
            if (character == '\\')
            {
                var backslashes = 1;
                while (index < argument.Length && argument[index] == '\\')
                {
                    index++;
                    backslashes++;
                }
                if (index == argument.Length)
                {
                    builder.Append('\\', backslashes * 2);
                }
                else if (argument[index] == '"')
                {
                    builder.Append('\\', backslashes * 2 + 1).Append('"');
                    index++;
                }
                else
                {
                    builder.Append('\\', backslashes);
                }
                continue;
            }
            if (character == '"')
            {
                builder.Append('\\').Append('"');
                continue;
            }
            builder.Append(character);
        }
        builder.Append('"');
    }

    // Sorted without regard to case, as CreateProcess expects; a null value is left out, as Process.Start leaves it.
    // The spare terminator keeps an empty block valid.
    internal static char[] EnvironmentBlock(IDictionary<string, string?> environment)
    {
        var keys = environment.Keys.ToArray();
        Array.Sort(keys, StringComparer.OrdinalIgnoreCase);
        var builder = new StringBuilder();
        foreach (var key in keys)
        {
            if (environment[key] is { } value)
                builder.Append(key).Append('=').Append(value).Append('\0');
        }
        builder.Append('\0').Append('\0');
        return builder.ToString().ToCharArray();
    }
}
