using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Darkraise.Git.Execution;

public sealed class GitRunner(GitExecutable git, GitRunnerOptions? options = null)
{
    // RunAsync shows the observer this much of the captured stdout; Start reports none because the caller reads it.
    internal const int OutputPreviewBytes = 4096;

    // The largest piece of standard output RunStreamingAsync hands its consumer at once.
    internal const int StreamChunkBytes = 81920;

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
                process.ReportCompleted(DecodePreview(bytes.AsSpan(0, Math.Min(bytes.Length, OutputPreviewBytes))));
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

    // Hands standard output to onOutput as git writes it; a piece is valid only during the call. Returning false stops
    // the run: git's tree is killed as on cancellation, and the result reports IsTruncated rather than a failure. The
    // result's StandardOutput is empty, since the consumer had every byte.
    public async Task<GitRunResult> RunStreamingAsync(
        GitInvocation invocation,
        Func<ReadOnlyMemory<byte>, bool> onOutput,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(onOutput);
        var process = StartCore(invocation, reportCompletion: false, cancellationToken);
        await using (process.ConfigureAwait(false))
        {
            var buffer = new byte[StreamChunkBytes];
            var preview = new byte[OutputPreviewBytes];
            var previewLength = 0;
            long bytesRead = 0;
            var stopped = false;
            try
            {
                int read;
                while (
                    (read = await process.StandardOutput.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false))
                    > 0
                )
                {
                    var copied = Math.Min(read, preview.Length - previewLength);
                    buffer.AsSpan(0, copied).CopyTo(preview.AsSpan(previewLength));
                    previewLength += copied;
                    bytesRead += read;
                    if (!onOutput(buffer.AsMemory(0, read)))
                    {
                        stopped = true;
                        process.Stop();
                        break;
                    }
                }
                var result = await process.Completion.ConfigureAwait(false);
                process.ReportCompleted(DecodePreview(preview.AsSpan(0, previewLength)));
                return result with { IsTruncated = stopped, StandardOutputBytesRead = bytesRead };
            }
            catch
            {
                // The observer's report must carry git's real outcome, which exists only once Completion has finished.
                process.Stop();
                try
                {
                    await process.Completion.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The outer exception is the one the caller sees.
                }
                process.ReportCompleted(null);
                throw;
            }
        }
    }

    // The cap can split a character; decoding its leading bytes would end the preview in U+FFFD.
    private static string DecodePreview(ReadOnlySpan<byte> preview)
    {
        var lead = preview.Length - 1;
        while (lead >= 0 && lead > preview.Length - 4 && (preview[lead] & 0xC0) == 0x80)
            lead--;
        if (lead < 0)
            return Encoding.UTF8.GetString(preview);
        var length = preview[lead] switch
        {
            >= 0xF0 => 4,
            >= 0xE0 => 3,
            >= 0xC0 => 2,
            _ => 1,
        };
        return Encoding.UTF8.GetString(preview.Length - lead < length ? preview[..lead] : preview);
    }

    private GitProcess StartCore(GitInvocation invocation, bool reportCompletion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        if (invocation.StandardInput is not null && invocation.StandardInputStream is not null)
            throw new ArgumentException("Set StandardInput or StandardInputStream, not both.", nameof(invocation));
        if (invocation.Timeout is { } timeout && (timeout <= TimeSpan.Zero || timeout > GitProcess.MaxTimeout))
            throw new ArgumentOutOfRangeException(
                nameof(invocation),
                timeout,
                "A git timeout must be positive and at most 49.7 days."
            );

        var operationId = string.IsNullOrEmpty(invocation.OperationId) ? Guid.NewGuid().ToString("N") : invocation.OperationId;
        var arguments = GitEnvironment.BuildArguments(
            invocation.Arguments,
            invocation.IsRead,
            Options.Isolation,
            Options.NonInteractive
        );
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
    // The longest timer CancellationTokenSource accepts; validated before git starts, so a bad value cannot strand a
    // started process.
    internal static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // How long a finished run waits for its input copy: a source that ignores cancellation can block its read forever.
    private static readonly TimeSpan InputGrace = TimeSpan.FromSeconds(1);

    // How long a run that was told to stop waits, once git has exited, for standard error to close. The kill by parent
    // id misses a process whose parent has exited or that git was starting at that moment, and such a process holds
    // the pipe open for as long as it lives.
    private static readonly TimeSpan ErrorDrainGrace = TimeSpan.FromSeconds(2);

    private const int TimeoutPending = 0;
    private const int TimeoutExpired = 1;
    private const int TimeoutAfterExit = 2;

    private readonly Process _process;
    private readonly IGitProcessScope _scope;
    private readonly Stream _input;
    private readonly StreamReader _error;
    private readonly IReadOnlyList<string> _arguments;
    private readonly string _operationId;
    private readonly IGitRunObserver? _observer;
    private readonly bool _reportOnCompletion;
    private readonly CancellationTokenRegistration _cancellation;
    private readonly CancellationTokenSource? _timeout;
    private readonly CancellationTokenRegistration _timeoutRegistration;
    private readonly CancellationTokenSource _inputStop = new();
    private readonly TaskCompletionSource _stopRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly StringBuilder _errorText = new();
    private volatile Exception? _progressFailure;
    private int _timeoutState;
    private volatile bool _inputFailed;
    private int _reported;
    private volatile bool _abandoned;
    private int? _exitCode;
    private bool _cancelled;
    private string _standardError = "";
    private TimeSpan _duration;

    private GitProcess(
        GitLaunchedProcess launched,
        IReadOnlyList<string> arguments,
        GitInvocation invocation,
        string operationId,
        IGitRunObserver? observer,
        bool reportOnCompletion,
        CancellationToken cancellationToken
    )
    {
        _process = launched.Process;
        _scope = launched.Scope;
        _input = launched.StandardInput;
        _error = new StreamReader(launched.StandardError, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, 4096);
        _arguments = arguments;
        _operationId = operationId;
        _observer = observer;
        _reportOnCompletion = reportOnCompletion;
        StandardOutput = launched.StandardOutput;
        _cancellation = cancellationToken.Register(static state => ((GitProcess)state!).Terminate(), this);
        if (invocation.Timeout is { } timeout)
        {
            _timeout = new CancellationTokenSource(timeout);
            _timeoutRegistration = _timeout.Token.Register(static state => ((GitProcess)state!).OnTimeout(), this);
        }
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

        var launched = (containment as IGitProcessLauncher)?.Launch(startInfo) ?? StartThenContain(startInfo, containment);
        return new GitProcess(launched, arguments, invocation, operationId, observer, reportOnCompletion, cancellationToken);
    }

    // The containment takes the process after Start rather than atomically at creation, so a child started in that gap
    // runs outside it; Terminate() also kills by parent id. A host that can launch inside its containment implements
    // IGitProcessLauncher instead.
    private static GitLaunchedProcess StartThenContain(ProcessStartInfo startInfo, IGitProcessContainment containment)
    {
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

        return new GitLaunchedProcess(
            process,
            scope,
            process.StandardInput.BaseStream,
            process.StandardOutput.BaseStream,
            process.StandardError.BaseStream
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
                Stop();
            await Completion.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Completion's outcome (cancellation, an observer failure) belongs to whoever awaits it;
            // disposal only releases resources and must not throw.
        }
        finally
        {
            // Disposing the registration waits for a timeout callback already running, so none outlives the process.
            _timeoutRegistration.Dispose();
            _timeout?.Dispose();
            try
            {
                _scope.Dispose();
            }
            finally
            {
                _process.Dispose();
                // Process.Close leaves a redirected stream the caller has read open, and a launcher's streams are never
                // the Process's own.
                StandardOutput.Dispose();
                _error.Dispose();
                CloseInput();
                _inputStop.Dispose();
            }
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

    // Ends a run its owner no longer reads. A run stopped early is reported as cancelled, not as git's kill exit code.
    // A git that already exited and is only draining stderr keeps its real exit code.
    internal void Stop()
    {
        if (!_process.HasExited)
            _abandoned = true;
        Terminate();
    }

    private void Terminate()
    {
        KillTree(_process);
        _scope.Terminate();
        _stopRequested.TrySetResult();
    }

    // Only a running git has timed out. After git exits the timer stays armed until disposal, because a descendant that
    // inherited stdout or stderr can hold the drains open; expiry then kills it and git keeps its own result. A git
    // that exits by itself between the HasExited check and the exchange is still reported as timed out: the window is a
    // few instructions wide.
    private void OnTimeout()
    {
        if (!_process.HasExited)
            Interlocked.CompareExchange(ref _timeoutState, TimeoutExpired, TimeoutPending);
        Terminate();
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
        var input = Task.Run(
            () =>
                invocation.StandardInputStream is { } source ? CopyInputAsync(source) : WriteInputAsync(invocation.StandardInput),
            CancellationToken.None
        );
        var error = Task.Run(() => ReadErrorAsync(invocation.Progress), CancellationToken.None);

        await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        var timedOut = Interlocked.CompareExchange(ref _timeoutState, TimeoutAfterExit, TimeoutPending) == TimeoutExpired;
        _inputStop.Cancel();
        var standardError = await ErrorTextAsync(error).ConfigureAwait(false);
        var observerFailure = _progressFailure;
        var stopped = cancellationToken.IsCancellationRequested || _abandoned || timedOut;
        var inputFailure = await InputOutcomeAsync(input, stopped).ConfigureAwait(false);

        _duration = stopwatch.Elapsed;
        _standardError = standardError;
        // A run the runner killed because its input failed has no exit code of its own either.
        _cancelled = stopped || _inputFailed;
        _exitCode = _cancelled ? null : _process.ExitCode;
        if (_reportOnCompletion)
            ReportCompleted(null);

        if (observerFailure is not null)
            ExceptionDispatchInfo.Throw(observerFailure);
        if (inputFailure is not null)
            ExceptionDispatchInfo.Throw(inputFailure);
        cancellationToken.ThrowIfCancellationRequested();
        if (timedOut)
            throw new TimeoutException($"git {string.Join(' ', _arguments)} did not finish within {invocation.Timeout}.");
        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, _duration) { OperationId = _operationId };
    }

    // Standard error is read to its end unless the run was told to stop: then it gets a short grace after git has
    // exited, and the text read by then is the result. An abandoned drain ends whenever the pipe closes.
    private async Task<string> ErrorTextAsync(Task drain)
    {
        if (!drain.IsCompleted)
        {
            await Task.WhenAny(drain, _stopRequested.Task).ConfigureAwait(false);
            try
            {
                await drain.WaitAsync(ErrorDrainGrace).ConfigureAwait(false);
            }
            catch (TimeoutException) when (!drain.IsCompleted)
            {
                ErrorDrainAbandonedForTest = true;
                _ = drain.ContinueWith(
                    static task => _ = task.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default
                );
            }
        }
        else
        {
            await drain.ConfigureAwait(false);
        }

        lock (_errorText)
            return _errorText.ToString();
    }

    // True when a stopped run gave up on standard error because a process the kill missed held it open. A tree-kill
    // test asserts it is false: Completion alone returns within the grace whether or not the kill reached every process.
    internal bool ErrorDrainAbandonedForTest { get; private set; }

    // After git has exited the input copy gets a short grace, and none when the run was stopped: a source that ignores
    // its CancellationToken (a synchronous FileStream, an anonymous pipe, console input) can block its read forever.
    // An abandoned copy ends whenever its read returns; its fault is observed so it never goes unobserved.
    private static async Task<Exception?> InputOutcomeAsync(Task<Exception?> input, bool stopped)
    {
        if (!input.IsCompleted && !stopped)
        {
            try
            {
                await input.WaitAsync(InputGrace).ConfigureAwait(false);
            }
            catch (TimeoutException) { }
        }
        if (input.IsCompleted)
            return await input.ConfigureAwait(false);
        _ = input.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        return null;
    }

    private async Task<Exception?> WriteInputAsync(ReadOnlyMemory<byte>? input)
    {
        try
        {
            if (input is { IsEmpty: false } bytes)
                await _input.WriteAsync(bytes).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // git exited before consuming its input; its exit code reports why.
        }
        finally
        {
            CloseInput();
        }
        return null;
    }

    // Returns the source's failure, if any. A failing source kills git and waits for it to exit before stdin is
    // closed: git that saw EOF first would take the bytes read so far as the whole input.
    private async Task<Exception?> CopyInputAsync(Stream source)
    {
        var buffer = new byte[81920];
        try
        {
            while (true)
            {
                int read;
                try
                {
                    read = await source.ReadAsync(buffer, _inputStop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_inputStop.IsCancellationRequested)
                {
                    return null;
                }
                catch (Exception exception)
                {
                    _inputFailed = true;
                    Terminate();
                    await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                    FailedInputClosedWhileRunningForTest = !_process.HasExited;
                    return exception;
                }

                if (read == 0)
                    return null;
                try
                {
                    await _input.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // git exited before consuming its input; its exit code reports why.
                    return null;
                }
            }
        }
        finally
        {
            CloseInput();
        }
    }

    // True when a failed input's stdin was closed while git was still running; always false unless the ordering above
    // breaks.
    internal bool FailedInputClosedWhileRunningForTest { get; private set; }

    private void CloseInput()
    {
        try
        {
            _input.Dispose();
        }
        catch (IOException)
        {
            // git already closed its end of the pipe.
        }
    }

    private async Task ReadErrorAsync(IProgress<GitProgress>? progress)
    {
        var line = new StringBuilder();
        var buffer = new char[1024];
        int read;
        while ((read = await _error.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
        {
            lock (_errorText)
                _errorText.Append(buffer, 0, read);
            for (var i = 0; i < read; i++)
            {
                var character = buffer[i];
                if (character is '\r' or '\n')
                    FlushLine();
                else
                    line.Append(character);
            }
        }

        FlushLine();

        void FlushLine()
        {
            if (line.Length == 0)
                return;
            var text = line.ToString();
            line.Clear();
            if (progress is null || _progressFailure is not null || !GitProgressParser.TryParse(text, out var parsed))
                return;

            // A failing observer must not stop the drain, or git blocks on a full stderr pipe; the failure
            // surfaces from Completion once git has exited.
            try
            {
                progress.Report(parsed);
            }
            catch (Exception exception)
            {
                _progressFailure = exception;
            }
        }
    }
}
