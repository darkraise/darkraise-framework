using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Darkraise.Git.Execution;

public sealed class GitRunner(GitExecutable git, GitRunnerOptions? options = null)
{
    // RunAsync shows the observer this much of the captured stdout; Start reports none because the caller reads it.
    internal const int OutputPreviewBytes = 4096;

    public GitExecutable Git { get; } = git ?? throw new ArgumentNullException(nameof(git));

    public GitRunnerOptions Options { get; } = options ?? new GitRunnerOptions();

    public GitProcess Start(GitInvocation invocation, CancellationToken cancellationToken = default) =>
        StartCore(invocation, reportCompletion: true, cancellationToken);

    public async Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default)
    {
        var process = StartCore(invocation, reportCompletion: false, cancellationToken);
        await using (process.ConfigureAwait(false))
        {
            using var output = new MemoryStream();
            Task? copy = null;
            try
            {
                copy = process.StandardOutput.CopyToAsync(output, cancellationToken);
                var result = await process.Completion.ConfigureAwait(false);
                await copy.ConfigureAwait(false);
                var bytes = output.ToArray();
                process.ReportCompleted(Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, OutputPreviewBytes)));
                return result with { StandardOutput = bytes };
            }
            catch
            {
                // Not awaited: the copy can run until disposal closes the pipe. Observing its fault keeps it from
                // surfacing later as an unobserved task exception.
                _ = copy?.ContinueWith(
                    static task => _ = task.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default
                );
                process.ReportCompleted(null);
                throw;
            }
        }
    }

    private GitProcess StartCore(GitInvocation invocation, bool reportCompletion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        var operationId = invocation.OperationId ?? Guid.NewGuid().ToString("N");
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
        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId, invocation.UseEditor);

        var observer = Options.Observer;
        GitRunNotifier.Started(
            observer,
            new GitRunStarted(operationId, invocation.WorkingDirectory, arguments, DateTimeOffset.Now)
        );
        try
        {
            return GitProcess.Start(
                startInfo,
                Options.Containment ?? NoProcessContainment.Instance,
                arguments,
                invocation,
                operationId,
                observer,
                reportCompletion,
                cancellationToken
            );
        }
        catch (Exception exception)
        {
            // Every reported start gets a completion, even when git never ran.
            GitRunNotifier.Completed(
                observer,
                new GitRunCompleted(
                    operationId,
                    null,
                    exception is OperationCanceledException,
                    TimeSpan.Zero,
                    exception.Message,
                    null
                )
            );
            throw;
        }
    }
}

// A failing observer must not fail the git run it is watching.
internal static class GitRunNotifier
{
    internal static void Started(IGitRunObserver? observer, GitRunStarted run)
    {
        if (observer is null)
            return;
        try
        {
            observer.OnStarted(run);
        }
        catch (Exception)
        {
            // Swallowed by design.
        }
    }

    internal static void Completed(IGitRunObserver? observer, GitRunCompleted run)
    {
        if (observer is null)
            return;
        try
        {
            observer.OnCompleted(run);
        }
        catch (Exception)
        {
            // Swallowed by design.
        }
    }
}

public sealed class GitProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly IGitProcessScope _scope;
    private readonly IReadOnlyList<string> _arguments;
    private readonly string _operationId;
    private readonly IGitRunObserver? _observer;
    private readonly bool _reportOnCompletion;
    private readonly CancellationTokenRegistration _cancellation;
    private int _reported;
    private volatile bool _abandoned;
    private int? _exitCode;
    private bool _cancelled;
    private string _standardError = "";
    private TimeSpan _duration;

    private GitProcess(
        Process process,
        IGitProcessScope scope,
        IReadOnlyList<string> arguments,
        GitInvocation invocation,
        string operationId,
        IGitRunObserver? observer,
        bool reportOnCompletion,
        CancellationToken cancellationToken
    )
    {
        _process = process;
        _scope = scope;
        _arguments = arguments;
        _operationId = operationId;
        _observer = observer;
        _reportOnCompletion = reportOnCompletion;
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
        IGitRunObserver? observer,
        bool reportOnCompletion,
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

        return new GitProcess(
            process,
            scope,
            arguments,
            invocation,
            operationId,
            observer,
            reportOnCompletion,
            cancellationToken
        );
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
            {
                // A run its owner stopped early is reported as cancelled, not as git's kill exit code. A git that
                // already exited and is only draining stderr keeps its real exit code.
                if (!_process.HasExited)
                    _abandoned = true;
                Terminate();
            }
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

    // Reports the completion once; RunAsync calls it with the stdout preview, Start's Completion without one.
    internal void ReportCompleted(string? standardOutputPreview)
    {
        if (_observer is null || Interlocked.Exchange(ref _reported, 1) == 1)
            return;
        GitRunNotifier.Completed(
            _observer,
            new GitRunCompleted(_operationId, _exitCode, _cancelled, _duration, _standardError, standardOutputPreview)
        );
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
        var (standardError, observerFailure) = await error.ConfigureAwait(false);
        await input.ConfigureAwait(false);

        _duration = stopwatch.Elapsed;
        _standardError = standardError;
        _cancelled = cancellationToken.IsCancellationRequested || _abandoned;
        _exitCode = _cancelled ? null : _process.ExitCode;
        if (_reportOnCompletion)
            ReportCompleted(null);

        if (observerFailure is not null)
            ExceptionDispatchInfo.Throw(observerFailure);
        cancellationToken.ThrowIfCancellationRequested();
        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, _duration) { OperationId = _operationId };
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

    private async Task<(string Text, Exception? ObserverFailure)> ReadErrorAsync(IProgress<GitProgress>? progress)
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
        return (all.ToString(), observerFailure);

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
