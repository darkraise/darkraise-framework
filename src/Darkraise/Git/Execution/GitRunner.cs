using System.Buffers;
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

    internal const int OutputPieceMaxBytes = 1048576;

    public GitExecutable Git { get; } = git ?? throw new ArgumentNullException(nameof(git));

    public GitRunnerOptions Options { get; } = options ?? new GitRunnerOptions();

    private readonly string? _laneKey;
    private readonly Func<GitPriority>? _lanePriority;

    private GitRunner(GitExecutable git, GitRunnerOptions options, string laneKey, Func<GitPriority> lanePriority)
        : this(git, options)
    {
        _laneKey = laneKey;
        _lanePriority = lanePriority;
    }

    // Runs of the returned runner share one scheduler key and take their priority from the function, except a write the
    // user started, which stays Interactive. The function may run on any thread under the scheduler's lock: it must be
    // cheap and thread-safe, and must not call the scheduler.
    public GitRunner ForRepository(string repositoryKey, Func<GitPriority> priority)
    {
        ArgumentNullException.ThrowIfNull(repositoryKey);
        ArgumentNullException.ThrowIfNull(priority);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryKey);
        return new GitRunner(Git, Options, repositoryKey, priority);
    }

    // Takes no scheduler slot: the caller reads the output at its own pace, so a slot could be held indefinitely.
    public GitProcess Start(GitInvocation invocation, CancellationToken cancellationToken = default) =>
        Launch(Prepare(invocation), invocation, reportCompletion: true, slot: null, cancellationToken);

    public async Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default)
    {
        var run = Prepare(invocation);
        using var slot = await AcquireSlotAsync(invocation, run, cancellationToken).ConfigureAwait(false);
        slot?.MarkFlow();
        var process = Launch(run, invocation, reportCompletion: false, slot, cancellationToken);
        await using (process.ConfigureAwait(false))
        {
            try
            {
                var read = ReadOutputAsync(invocation, process, cancellationToken);
                // A descendant that inherited stdout can hold the read open after git failed; the failure must not wait.
                if (await Task.WhenAny(read, process.Completion).ConfigureAwait(false) != read && process.Completion.IsFaulted)
                {
                    ObserveLater(read);
                    await process.Completion.ConfigureAwait(false);
                }
                var (bytes, truncated) = await read.ConfigureAwait(false);
                var result = await process.Completion.ConfigureAwait(false);
                process.ReportCompleted(DecodePreview(bytes.AsSpan(0, Math.Min(bytes.Length, OutputPreviewBytes))));
                return result with { StandardOutput = bytes, IsTruncated = truncated };
            }
            catch
            {
                // Nobody reads git's output any more; a git left writing to the full pipe would never exit.
                process.Stop();
                // The observer's report must carry git's real outcome, which exists only once Completion has finished.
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

    // Reads into one array of the hinted size, then into pooled pieces, and copies once into an exact array unless the
    // hinted array is exactly the output. Each read asks for at most one byte past the limit, so crossing it is seen
    // on the read that crosses it, even for a producer that never stops.
    private static async Task<(byte[] Bytes, bool Truncated)> ReadOutputAsync(
        GitInvocation invocation,
        GitProcess process,
        CancellationToken cancellationToken
    )
    {
        // A cap above what one array can hold is no cap: output past Array.MaxLength throws as it does without one.
        var capped = invocation.MaxOutputBytes <= Array.MaxLength;
        var limit = Math.Min(invocation.MaxOutputBytes ?? invocation.OutputLimitForTest ?? Array.MaxLength, Array.MaxLength);
        var head = new byte[(int)Math.Min(invocation.ExpectedOutputBytes ?? 0, limit)];
        var headLength = 0;
        var pieces = new List<byte[]>();
        var lastPieceLength = 0;
        var nextPieceBytes = StreamChunkBytes;
        long total = 0;
        var truncated = false;
        try
        {
            while (true)
            {
                Memory<byte> target;
                if (headLength < head.Length)
                {
                    target = head.AsMemory(headLength);
                }
                else
                {
                    if (pieces.Count == 0 || lastPieceLength == pieces[^1].Length)
                    {
                        pieces.Add(ArrayPool<byte>.Shared.Rent(nextPieceBytes));
                        lastPieceLength = 0;
                        nextPieceBytes = Math.Min(nextPieceBytes * 2, OutputPieceMaxBytes);
                    }
                    target = pieces[^1].AsMemory(lastPieceLength);
                }

                var request = (int)Math.Min(target.Length, limit - total + 1);
                var read = await process.StandardOutput.ReadAsync(target[..request], cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                if (headLength < head.Length)
                    headLength += read;
                else
                    lastPieceLength += read;
                total += read;
                if (total > limit)
                {
                    process.Stop();
                    if (!capped)
                        throw new InvalidOperationException("git output exceeds the largest array .NET can allocate");
                    truncated = true;
                    break;
                }
            }

            var kept = (int)Math.Min(total, limit);
            if (kept == head.Length && headLength == head.Length)
                return (head, truncated);
            var bytes = new byte[kept];
            var copied = Math.Min(headLength, kept);
            head.AsSpan(0, copied).CopyTo(bytes);
            for (var index = 0; index < pieces.Count && copied < kept; index++)
            {
                var length = Math.Min(index == pieces.Count - 1 ? lastPieceLength : pieces[index].Length, kept - copied);
                pieces[index].AsSpan(0, length).CopyTo(bytes.AsSpan(copied));
                copied += length;
            }
            return (bytes, truncated);
        }
        finally
        {
            foreach (var piece in pieces)
                ArrayPool<byte>.Shared.Return(piece);
        }
    }

    // Hands standard output to onOutput as git writes it; a piece is valid only during the call. Returning false stops
    // the run: git's tree is killed as on cancellation, and the result reports IsTruncated rather than a failure. The
    // result's StandardOutput is empty, since the consumer had every byte. The consumer is synchronous and must not block
    // on other git work; a git run it starts while git runs belongs to this run's slot, so it is admitted at once and traced.
    public async Task<GitRunResult> RunStreamingAsync(
        GitInvocation invocation,
        Func<ReadOnlyMemory<byte>, bool> onOutput,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(onOutput);
        var run = Prepare(invocation);
        using var slot = await AcquireSlotAsync(invocation, run, cancellationToken).ConfigureAwait(false);
        slot?.MarkFlow();
        var process = Launch(run, invocation, reportCompletion: false, slot, cancellationToken);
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
                        process.StopForBudget();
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

    // The read ends when disposal closes the pipe; its exception then has nobody to see it.
    private static void ObserveLater(Task task) =>
        _ = task.ContinueWith(
            static faulted => _ = faulted.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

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

    private async Task<GitSlot?> AcquireSlotAsync(GitInvocation invocation, PreparedRun run, CancellationToken cancellationToken)
    {
        if (Options.Scheduler is not { } scheduler)
            return null;
        var (priority, lane) = GitProcessScheduler.Resolve(invocation.IsRead, Options.NonInteractive, _lanePriority);
        var request = new GitSlotRequest(
            run.OperationId,
            _laneKey ?? run.StartInfo.WorkingDirectory,
            invocation.Arguments.ToArray(),
            priority,
            lane
        );
        return await scheduler.AcquireAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private readonly record struct PreparedRun(ProcessStartInfo StartInfo, IReadOnlyList<string> Arguments, string OperationId);

    // Validates and builds the start info without side effects, so a run that will be refused fails before it queues.
    private PreparedRun Prepare(GitInvocation invocation)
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
        if (invocation.ExpectedOutputBytes < 0 || invocation.MaxOutputBytes < 0)
            throw new ArgumentOutOfRangeException(
                nameof(invocation),
                "ExpectedOutputBytes and MaxOutputBytes must not be negative."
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
            // Resolved now, so a current directory that changes while the run is queued moves neither its key nor git.
            WorkingDirectory = Path.GetFullPath(
                string.IsNullOrEmpty(invocation.WorkingDirectory) ? Environment.CurrentDirectory : invocation.WorkingDirectory
            ),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        GitEnvironment.Apply(
            startInfo.Environment,
            Options,
            invocation.IsRead,
            operationId,
            invocation.UseEditor,
            invocation.IndexFile
        );
        return new PreparedRun(startInfo, arguments, operationId);
    }

    // The slot, when there is one, is freed the moment git exits, not when its output drains: a descendant that
    // inherited stdout can keep the drain open long after git is gone.
    private GitProcess Launch(
        PreparedRun run,
        GitInvocation invocation,
        bool reportCompletion,
        GitSlot? slot,
        CancellationToken cancellationToken
    )
    {
        var observer = Options.Observer;
        GitRunNotifier.Started(
            observer,
            new GitRunStarted(run.OperationId, run.StartInfo.WorkingDirectory, run.Arguments, DateTimeOffset.Now)
        );
        try
        {
            return GitProcess.Start(
                run.StartInfo,
                Options.Containment ?? NoProcessContainment.Instance,
                run.Arguments,
                invocation,
                run.OperationId,
                observer,
                reportCompletion,
                slot is null ? null : slot.Dispose,
                cancellationToken
            );
        }
        catch (Exception exception)
        {
            // Every reported start gets a completion, even when git never ran.
            GitRunNotifier.Completed(
                observer,
                new GitRunCompleted(
                    run.OperationId,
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
    private readonly Action? _exited;
    private readonly CancellationTokenRegistration _cancellation;
    private readonly CancellationTokenSource? _timeout;
    private readonly CancellationTokenRegistration _timeoutRegistration;
    private readonly CancellationTokenSource _inputStop = new();
    private readonly bool _launched;
    private readonly Lock _terminationGate = new();
    private bool _terminationClosed;
    private Task? _treeKill;
    private readonly TaskCompletionSource _stopRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly StringBuilder _errorText = new();
    private volatile Exception? _progressFailure;
    private int _timeoutState;
    private volatile bool _inputFailed;
    private int _reported;
    private int _treeKills;
    private volatile bool _abandoned;
    private volatile bool _overBudget;
    private int? _exitCode;
    private bool _cancelled;
    private string _standardError = "";
    private TimeSpan _duration;

    private GitProcess(
        GitLaunchedProcess launched,
        bool wasLaunched,
        IReadOnlyList<string> arguments,
        GitInvocation invocation,
        string operationId,
        IGitRunObserver? observer,
        bool reportOnCompletion,
        Action? exited,
        CancellationToken cancellationToken
    )
    {
        _process = launched.Process;
        _scope = launched.Scope;
        _launched = wasLaunched;
        _input = launched.StandardInput;
        _error = new StreamReader(launched.StandardError, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, 4096);
        _arguments = arguments;
        _operationId = operationId;
        _observer = observer;
        _reportOnCompletion = reportOnCompletion;
        _exited = exited;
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
        Action? exited,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Not inferred from the type: StartThenContain builds a GitLaunchedProcess too.
        var launched = (containment as IGitProcessLauncher)?.Launch(startInfo);
        var wasLaunched = launched is not null;
        launched ??= StartThenContain(startInfo, containment);
        return new GitProcess(
            launched,
            wasLaunched,
            arguments,
            invocation,
            operationId,
            observer,
            reportOnCompletion,
            exited,
            cancellationToken
        );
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
            await CloseTerminationAsync().ConfigureAwait(false);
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
            {
                StopReason =
                    _overBudget ? GitRunStopReason.Budget
                    : _cancelled ? GitRunStopReason.Cancelled
                    : GitRunStopReason.None,
            }
        );
    }

    internal void StopForBudget()
    {
        _overBudget = true;
        Stop();
    }

    // Ends a run its owner no longer reads. A run stopped early is reported as cancelled, not as git's kill exit code.
    // A git that already exited and is only draining stderr keeps its real exit code.
    internal void Stop()
    {
        if (!_process.HasExited)
            _abandoned = true;
        Terminate();
    }

    // A launched git's scope ends every process it started, so the process table is never walked for it. Any other
    // git's tree is walked once, on the pool: the walk reads the whole table and the caller may be a cancelling UI
    // thread. Scope calls hold the gate, so none overlaps disposal.
    private void Terminate()
    {
        lock (_terminationGate)
        {
            if (_terminationClosed)
                return;
            if (_launched)
            {
                _scope.Terminate();
                _stopRequested.TrySetResult();
            }
            else
            {
                _treeKill ??= Task.Run(KillTreeThenScope);
            }
        }
    }

    // Nothing observes this task until disposal, so a fault is traced here or it would vanish with the git still running.
    private void KillTreeThenScope()
    {
        try
        {
            KillOwnTree();
        }
        catch (Exception exception)
        {
            GitTrace.Warning($"git runner: killing the tree of git {_process.Id} failed: {exception.Message}");
        }
        try
        {
            lock (_terminationGate)
            {
                if (!_terminationClosed)
                    _scope.Terminate();
            }
        }
        catch (Exception exception)
        {
            GitTrace.Warning($"git runner: the containment scope of git {_process.Id} failed to terminate: {exception.Message}");
        }
        // Signalled after the kill, not before: the stderr grace must not run out while the table walk is still going.
        _stopRequested.TrySetResult();
    }

    // The queued tree kill finishes, its scope call included, before termination closes; after that no Terminate (a
    // late input failure, a second cancel) reaches the scope, which is disposed next.
    private async Task CloseTerminationAsync()
    {
        Task? kill;
        lock (_terminationGate)
            kill = _treeKill;
        await ObserveAsync(kill).ConfigureAwait(false);
        lock (_terminationGate)
        {
            _terminationClosed = true;
            kill = ReferenceEquals(kill, _treeKill) ? null : _treeKill;
        }
        await ObserveAsync(kill).ConfigureAwait(false);
    }

    private static async Task ObserveAsync(Task? task)
    {
        if (task is null)
            return;
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A host scope that failed to terminate is not the disposer's failure.
        }
    }

    private void KillOwnTree()
    {
        TreeKillThreadIdForTest = Environment.CurrentManagedThreadId;
        TreeKillOnThreadPoolForTest = Thread.CurrentThread.IsThreadPoolThread;
        Interlocked.Increment(ref _treeKills);
        if (_failTreeKillForTest)
            throw new InvalidOperationException("The tree kill failed for a test.");
        KillTree(_process);
    }

    private volatile bool _failTreeKillForTest;

    // Makes the tree kill throw without killing anything, so a test can drive the failure path.
    internal void FailTreeKillForTest() => _failTreeKillForTest = true;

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

        // A git the runner started itself has synchronous anonymous pipes, so these loops run on the thread pool rather
        // than inside the constructor, where a full pipe would block Start().
        // Not the run's token: a token cancelled before these start would skip the drain Completion promises.
        var input = Task.Run(
            () =>
                invocation.StandardInputStream is { } source ? CopyInputAsync(source) : WriteInputAsync(invocation.StandardInput),
            CancellationToken.None
        );
        var error = Task.Run(() => ReadErrorAsync(invocation.Progress), CancellationToken.None);

        await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        NotifyExited();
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

    private void NotifyExited()
    {
        try
        {
            _exited?.Invoke();
        }
        catch (Exception)
        {
            // The hook belongs to the runner; its failure must not change git's result.
        }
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

    internal int TreeKillsForTest => Volatile.Read(ref _treeKills);

    internal int TreeKillThreadIdForTest { get; private set; }

    internal bool TreeKillOnThreadPoolForTest { get; private set; }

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
