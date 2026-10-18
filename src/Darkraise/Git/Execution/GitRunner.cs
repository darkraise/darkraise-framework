using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Darkraise.Git.Execution;

public sealed class GitRunner(GitExecutable git, GitRunnerOptions? options = null)
{
    public GitExecutable Git { get; } = git ?? throw new ArgumentNullException(nameof(git));

    public GitRunnerOptions Options { get; } = options ?? new GitRunnerOptions();

    public GitProcess Start(GitInvocation invocation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        var arguments = GitEnvironment.BuildArguments(invocation.Arguments, invocation.IsRead, Options.Isolation);
        var startInfo = new ProcessStartInfo(Git.Path)
        {
            WorkingDirectory = invocation.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        var operationId = invocation.OperationId ?? Guid.NewGuid().ToString("N");
        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId);

        var containment = Options.Containment ?? NoProcessContainment.Instance;
        return GitProcess.Start(startInfo, containment, arguments, invocation, operationId, cancellationToken);
    }

    public async Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default)
    {
        var process = Start(invocation, cancellationToken);
        await using (process.ConfigureAwait(false))
        {
            using var output = new MemoryStream();
            var copy = process.StandardOutput.CopyToAsync(output, cancellationToken);
            var result = await process.Completion.ConfigureAwait(false);
            await copy.ConfigureAwait(false);
            return result with { StandardOutput = output.ToArray() };
        }
    }
}

public sealed class GitProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly IGitProcessScope _scope;
    private readonly IReadOnlyList<string> _arguments;
    private readonly string _operationId;
    private readonly CancellationTokenRegistration _cancellation;

    private GitProcess(
        Process process,
        IGitProcessScope scope,
        IReadOnlyList<string> arguments,
        GitInvocation invocation,
        string operationId,
        CancellationToken cancellationToken
    )
    {
        _process = process;
        _scope = scope;
        _arguments = arguments;
        _operationId = operationId;
        StandardOutput = process.StandardOutput.BaseStream;
        _cancellation = cancellationToken.Register(static state => ((GitProcess)state!).Terminate(), this);
        Completion = CompleteAsync(invocation, cancellationToken);
    }

    public Stream StandardOutput { get; }

    public Task<GitRunResult> Completion { get; }

    internal static GitProcess Start(
        ProcessStartInfo startInfo,
        IGitProcessContainment containment,
        IReadOnlyList<string> arguments,
        GitInvocation invocation,
        string operationId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch
        {
            process.Dispose();
            throw;
        }

        // The host's containment (a Job Object on Windows) takes the process after Start rather than atomically at
        // creation; a child started in that gap would run outside it. Measured as unreachable even for the
        // cmd\git.exe launcher, and Terminate() also kills by parent id.
        IGitProcessScope scope;
        try
        {
            scope = containment.Contain(process);
        }
        catch
        {
            KillTree(process);
            // Kill only requests termination; until the process exits it still holds its working directory.
            process.WaitForExit();
            process.Dispose();
            throw;
        }

        return new GitProcess(process, scope, arguments, invocation, operationId, cancellationToken);
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        // Callers may dispose twice (a finally after an explicit dispose); the host's scope must be released once.
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cancellation.Dispose();
        try
        {
            if (!Completion.IsCompleted)
                Terminate();
            await Completion.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Completion's outcome (cancellation, an observer failure) belongs to whoever awaits it;
            // disposal only releases resources and must not throw.
        }
        finally
        {
            _scope.Dispose();
            _process.Dispose();
        }
    }

    private void Terminate()
    {
        KillTree(_process);
        _scope.Terminate();
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        catch (Win32Exception)
        {
            // Exiting while being killed; the scope's Terminate that follows covers the rest.
        }
        catch (AggregateException)
        {
            // Some descendants could not be killed; the scope's Terminate that follows covers them.
        }
    }

    private async Task<GitRunResult> CompleteAsync(GitInvocation invocation, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        // Anonymous pipes are synchronous handles, so these loops run on the thread pool rather than
        // inside the constructor, where a full pipe would block Start().
        // Not the run's token: a token cancelled before these start would skip the drain Completion promises.
        var input = Task.Run(() => WriteInputAsync(invocation.StandardInput), CancellationToken.None);
        var error = Task.Run(() => ReadErrorAsync(invocation.Progress), CancellationToken.None);

        await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        var standardError = await error.ConfigureAwait(false);
        await input.ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, stopwatch.Elapsed)
        {
            OperationId = _operationId,
        };
    }

    private async Task WriteInputAsync(ReadOnlyMemory<byte>? input)
    {
        var stream = _process.StandardInput.BaseStream;
        try
        {
            if (input is { IsEmpty: false } bytes)
                await stream.WriteAsync(bytes).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // git exited before consuming its input; its exit code reports why.
        }
        finally
        {
            try
            {
                _process.StandardInput.Close();
            }
            catch (IOException)
            {
                // Same broken pipe as above.
            }
        }
    }

    private async Task<string> ReadErrorAsync(IProgress<GitProgress>? progress)
    {
        var all = new StringBuilder();
        var line = new StringBuilder();
        var buffer = new char[1024];
        Exception? observerFailure = null;
        int read;
        while ((read = await _process.StandardError.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                var character = buffer[i];
                all.Append(character);
                if (character is '\r' or '\n')
                    FlushLine();
                else
                    line.Append(character);
            }
        }

        FlushLine();
        if (observerFailure is not null)
            ExceptionDispatchInfo.Throw(observerFailure);
        return all.ToString();

        void FlushLine()
        {
            if (line.Length == 0)
                return;
            var text = line.ToString();
            line.Clear();
            if (progress is null || observerFailure is not null || !GitProgressParser.TryParse(text, out var parsed))
                return;

            // A failing observer must not stop the drain, or git blocks on a full stderr pipe; the failure
            // surfaces from Completion once git has exited.
            try
            {
                progress.Report(parsed);
            }
            catch (Exception exception)
            {
                observerFailure = exception;
            }
        }
    }
}
