using System.ComponentModel;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Git;

namespace Darkraise.Win32UI.Automation.Process;

/// <summary>Runs a console program for what it writes.</summary>
[SupportedOSPlatform("windows")]
public static class ConsoleProgram
{
    const int BufferBytes = 65536;
    static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(500);

    // Process.Start passes on every inheritable handle of this process, the program's ends of the pipes included, and what
    // it starts would then hold them open. It takes this lock around its own pipes, so the two never overlap.
    static readonly object StartLock = WindowsProcessLauncher.ProcessStartLock.Value ?? new object();

    /// <summary>
    /// Runs a console program without a window, and outside the caller's job when that job lets it leave, and returns what
    /// it wrote.
    /// </summary>
    /// <remarks>
    /// The program finds its input ended and inherits no handle but its three standard ones. The task ends when the program
    /// has ended and its output is complete; when a program it started holds the output open, half a second after its end.
    /// </remarks>
    /// <param name="fileName">The program's full path; <c>PATH</c> is not searched and no extension is added.</param>
    /// <param name="arguments">The arguments, each quoted as needed.</param>
    /// <param name="workingDirectory">The program's working directory; null for this process's.</param>
    /// <param name="timeout">How long the program may run; <see cref="Timeout.InfiniteTimeSpan"/> sets no limit.</param>
    /// <param name="cancellationToken">Ends the program when cancelled.</param>
    /// <exception cref="Win32Exception">The program could not be started; the message ends with Windows' reason.</exception>
    /// <exception cref="TimeoutException">
    /// The program was still running after <paramref name="timeout"/>. It was ended; what it had started keeps running.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The token was cancelled, before the start or while the program ran. The program was ended as on a timeout.
    /// </exception>
    public static async Task<ConsoleOutput> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        cancellationToken.ThrowIfCancellationRequested();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);

        using var output = new OutputPipe();
        using var error = new OutputPipe();
        using var process = Start(fileName, arguments, workingDirectory, output, error);
        using var stopReading = new CancellationTokenSource();
        var read = Task.WhenAll(output.ReadToEndAsync(stopReading.Token), error.ReadToEndAsync(stopReading.Token));
        var ended = process.WaitForExitAsync(CancellationToken.None);
        try
        {
            var exitCode = await ended.WaitAsync(limit.Token).ConfigureAwait(false);
            stopReading.CancelAfter(Grace);
            var written = await read.ConfigureAwait(false);
            return new ConsoleOutput(exitCode, written[0], written[1]);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            // Windows ends a process after the call returns; waiting for that frees its files before the caller goes on.
            await ((Task)ended.WaitAsync(Grace, CancellationToken.None)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"'{fileName}' was still running after {timeout.TotalSeconds} s and was ended."
                )
            );
        }
        finally
        {
            await stopReading.CancelAsync().ConfigureAwait(false);
            await ((Task)read).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    static unsafe StartedProcess Start(
        string fileName,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        OutputPipe output,
        OutputPipe error
    )
    {
        lock (StartLock)
        {
            // Closed unwritten when this method returns, which is the end of the program's input. The null device would say
            // the same, but programs take it for a terminal.
            using var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            using var inputEnd = input.ClientSafePipeHandle;
            using var outputEnd = output.OpenWriter();
            using var errorEnd = error.OpenWriter();

            var startup = new STARTUPINFOEXW();
            startup.StartupInfo.Cb = (uint)sizeof(STARTUPINFOEXW);
            startup.StartupInfo.Flags = NativeMethods.STARTF_USESTDHANDLES;
            startup.StartupInfo.StdInput = inputEnd.DangerousGetHandle();
            startup.StartupInfo.StdOutput = outputEnd.SafePipeHandle.DangerousGetHandle();
            startup.StartupInfo.StdError = errorEnd.SafePipeHandle.DangerousGetHandle();
            var values = stackalloc nint[4];
            startup.AttributeList = WindowsProcessLauncher.AttributeList(
                values,
                startup.StartupInfo.StdInput,
                startup.StartupInfo.StdOutput,
                startup.StartupInfo.StdError,
                job: 0
            );
            try
            {
                var flags = DetachedProcess.CreationFlags(showWindow: false);
                var info = DetachedProcess.Create(fileName, arguments, workingDirectory, flags, startup);
                NativeMethods.CloseHandle(info.Thread);
                return new StartedProcess(info.Process, (int)info.ProcessId);
            }
            finally
            {
                NativeMethods.DeleteProcThreadAttributeList(startup.AttributeList);
                Marshal.FreeHGlobal(startup.AttributeList);
            }
        }
    }

    /// <summary>
    /// One output of the program. This end is overlapped, so a read holds no thread and can be cancelled; the program gets
    /// an ordinary one.
    /// </summary>
    sealed class OutputPipe : IDisposable
    {
        readonly string _name = $"darkraise-console-{Guid.NewGuid():N}";
        readonly NamedPipeServerStream _reader;

        public OutputPipe() =>
            _reader = new NamedPipeServerStream(
                _name,
                PipeDirection.In,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance,
                BufferBytes,
                0
            );

        /// <summary>Opens the inheritable end the program writes to.</summary>
        public NamedPipeClientStream OpenWriter()
        {
            // With ReadAttributes, as an anonymous pipe's writing end has: programs ask their output what it is.
            var writer = new NamedPipeClientStream(
                ".",
                _name,
                PipeAccessRights.Write | PipeAccessRights.ReadAttributes | PipeAccessRights.Synchronize,
                PipeOptions.None,
                TokenImpersonationLevel.None,
                HandleInheritability.Inheritable
            );
            try
            {
                writer.Connect();
                _reader.WaitForConnection();
                return writer;
            }
            catch
            {
                writer.Dispose();
                throw;
            }
        }

        /// <summary>Reads until every writer has closed its end, or until <paramref name="stop"/> is cancelled.</summary>
        public async Task<byte[]> ReadToEndAsync(CancellationToken stop)
        {
            var buffer = new byte[BufferBytes];
            using var written = new MemoryStream();
            try
            {
                // Not CopyToAsync, which drops a block it has read when the token is cancelled just then.
                while (await _reader.ReadAsync(buffer, stop).ConfigureAwait(false) is > 0 and var count)
                    written.Write(buffer, 0, count);
            }
            catch (OperationCanceledException) { }
            return written.ToArray();
        }

        public void Dispose() => _reader.Dispose();
    }
}

/// <summary>What a console program wrote, as bytes, and its exit code.</summary>
/// <param name="ExitCode">The program's exit code.</param>
/// <param name="Output">The bytes of its standard output.</param>
/// <param name="Error">The bytes of its standard error.</param>
public sealed record ConsoleOutput(int ExitCode, byte[] Output, byte[] Error);
