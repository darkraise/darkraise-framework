using System.Runtime.ExceptionServices;
using Darkraise.DependencyInjection;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;
using Darkraise.Serialization;

namespace Darkraise.Jobs.Server;

/// <summary>
/// Executes individual jobs within a DI scope.
/// </summary>
internal sealed class JobExecutor
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IJobStorage _storage;
    private readonly JobsOptions _options;
    private readonly ISimpleLogger? _logger;
    private readonly JobRegistry _registry;
    private readonly IJobCancellationSignal? _cancellationSignal;
    private static readonly TimeSpan MaxRenewalInterval = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
    private static readonly TimeSpan MinRenewalInterval = TimeSpan.FromMilliseconds(1);
    private readonly TimeProvider _timeProvider;

    public JobExecutor(
        IServiceScopeFactory scopeFactory,
        IJobStorage storage,
        JobsOptions options,
        ISimpleLogger? logger,
        JobRegistry registry,
        IJobCancellationSignal? cancellationSignal = null,
        TimeProvider? timeProvider = null
    )
    {
        _scopeFactory = scopeFactory;
        _storage = storage;
        _options = options;
        _logger = logger;
        _registry = registry;
        _cancellationSignal = cancellationSignal;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Executes a job record.
    /// </summary>
    /// <param name="job">The job to execute.</param>
    /// <param name="cancellationToken">The server's shutdown token.</param>
    /// <param name="abandonToken">Stops the renewal of the job's claim; nothing else changes when it fires.</param>
    public async Task ExecuteAsync(JobRecord job, CancellationToken cancellationToken, CancellationToken abandonToken = default)
    {
        var startedAt = DateTime.UtcNow;
        _logger?.Debug($"Executing job {job.Id} ({job.JobTypeName})");

        // Linked source: the outer token stops every job on shutdown, while this source can be
        // cancelled for one job alone by a cancellation request. The two cases are distinguished
        // in the catch filters below, because they have opposite outcomes — shutdown re-enqueues,
        // a cancellation request is terminal.
        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        using var scope = _scopeFactory.CreateScope();

        try
        {
            _cancellationSignal?.Register(job.Id, jobCts);

            // CancelAsync may have persisted its request after the worker fetched this record
            // but before this execution registered its token source. Reconcile that narrow gap
            // before invoking user code; requests made after registration reach jobCts directly.
            var persisted = await _storage.GetJobAsync(job.Id, cancellationToken);
            if (persisted?.CancellationRequestedAt is not null)
            {
                job.CancellationRequestedAt = persisted.CancellationRequestedAt;
                _logger?.Information($"Job {job.Id} cancelled before execution started");
                await MarkCancelled(job, startedAt);
                return;
            }

            if (!_registry.TryGet(job.JobTypeName, out var entry))
            {
                var message = JobRegistry.UnregisteredMessage(job.JobTypeName);
                _logger?.Error($"Job {job.Id} failed: {message}");
                await MarkUnregistered(job, startedAt, message);
                return;
            }

            var jobInstance =
                scope.Resolver.GetService(entry.JobType) as IJob
                ?? throw new InvalidOperationException($"Cannot resolve job instance for type: {job.JobTypeName}");

            var context = new JobContext
            {
                JobId = job.Id,
                JobTypeName = job.JobTypeName,
                RetryCount = job.RetryCount,
                CreatedAt = job.CreatedAt,
                SerializedArgs = job.SerializedArgs,
                RecurringJobId = job.RecurringJobId,
                ParentJobId = job.ParentJobId,
                Resolver = scope.Resolver,
            };

            Func<CancellationToken, Task> invoke;
            if (
                entry.ArgsStoredName is null
                || job.ArgsTypeName is null
                || job.SerializedArgs is null
                || job.SerializedArgs.AsSpan().Trim().SequenceEqual("null")
            )
            {
                invoke = ct => jobInstance.ExecuteAsync(context, ct);
            }
            else
            {
                if (
                    !string.Equals(
                        JobRegistry.Normalize(job.ArgsTypeName),
                        JobRegistry.Normalize(entry.ArgsStoredName),
                        StringComparison.Ordinal
                    )
                )
                {
                    throw new InvalidOperationException(
                        $"Stored arguments type {job.ArgsTypeName} does not match registered {entry.ArgsStoredName} for job {job.JobTypeName}"
                    );
                }

                // The invocation stays inside ExecuteWithTimeout so the typed job receives the
                // timeout-linked token; invoking it outside handed the wrapper an already-running
                // task, and the timeout then cancelled a token nobody observed.
                var serializedArgs = job.SerializedArgs;
                var argsOptions = JsonResolution.Create(Constants.DefaultSerializerOptions, _options.TypeInfoResolver);
                invoke = ct => entry.Invoke(jobInstance, serializedArgs, argsOptions, context, ct);
            }

            if (!await RunBodyAsync(invoke, job, jobCts, abandonToken))
                return;

            await CompleteAsync(job, startedAt, jobCts, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Server is shutting down — re-enqueue for retry
            _logger?.Warning($"Job {job.Id} cancelled due to server shutdown, re-enqueuing");
            var expectedState = job.State;
            job.State = JobState.Enqueued;
            job.StartedAt = null;
            job.ServerName = null;
            if (!await TryTransitionAsync(job, expectedState, CancellationToken.None))
                return;

            await _storage.AddHistoryEntryAsync(
                job.Id,
                new JobHistoryEntry
                {
                    State = JobState.Enqueued,
                    Timestamp = DateTime.UtcNow,
                    ServerName = _options.ServerName,
                    Reason = "Re-enqueued due to server shutdown",
                },
                CancellationToken.None
            );
        }
        catch (OperationCanceledException) when (jobCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            await MarkCancelled(job, startedAt, requested: true, logRequest: true);
        }
        catch (Exception ex)
        {
            _logger?.Error($"Job {job.Id} failed: {ex.Message}", ex);
            await MarkFailed(job, startedAt, ex);
        }
        finally
        {
            _cancellationSignal?.Unregister(job.Id, jobCts);
        }
    }

    /// <summary>
    /// Runs the job's body while renewing its claim. Returns false when the claim was lost while the body ran: another
    /// party owns the job then, so the caller writes no outcome. Otherwise the body's own exception, if any, is rethrown.
    /// </summary>
    private async Task<bool> RunBodyAsync(
        Func<CancellationToken, Task> invoke,
        JobRecord job,
        CancellationTokenSource jobCts,
        CancellationToken abandonToken
    )
    {
        if (_options.AbandonedJobTimeout == Timeout.InfiniteTimeSpan)
        {
            await ExecuteWithTimeout(invoke, job, jobCts.Token);
            return true;
        }

        using var renewalCts = CancellationTokenSource.CreateLinkedTokenSource(abandonToken);
        var claim = new ClaimRenewal();
        var renewal = RenewClaimWhileRunningAsync(job, jobCts, claim, renewalCts.Token);

        ExceptionDispatchInfo? failure = null;
        try
        {
            await ExecuteWithTimeout(invoke, job, jobCts.Token);
        }
        catch (Exception ex)
        {
            failure = ExceptionDispatchInfo.Capture(ex);
        }

        await renewalCts.CancelAsync();
        await renewal;

        if (claim.Lost)
            return false;

        failure?.Throw();
        return true;
    }

    // A result that arrives once the renewal token is cancelled is ignored: the body has ended or the server abandoned
    // the job, and either way the outcome is no longer this loop's to decide.
    private async Task RenewClaimWhileRunningAsync(
        JobRecord job,
        CancellationTokenSource jobCts,
        ClaimRenewal claim,
        CancellationToken renewalToken
    )
    {
        var interval = TimeSpan.FromTicks(
            Math.Clamp((_options.AbandonedJobTimeout / 4).Ticks, MinRenewalInterval.Ticks, MaxRenewalInterval.Ticks)
        );
        while (true)
        {
            try
            {
                await Task.Delay(interval, _timeProvider, renewalToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            bool renewed;
            try
            {
                renewed = await _storage.RenewClaimAsync(job, _timeProvider.GetUtcNow().UtcDateTime, renewalToken);
            }
            catch (Exception) when (renewalToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger?.Error($"Job {job.Id}: renewing its claim failed: {ex.Message}", ex);
                continue;
            }

            if (renewalToken.IsCancellationRequested)
                return;
            if (renewed)
                continue;

            claim.Lost = true;
            await jobCts.CancelAsync();
            await WarnAsync(
                job.Id,
                $"Job {job.Id} lost its claim; this execution is cancelled and writes no outcome.",
                CancellationToken.None
            );
            return;
        }
    }

    private sealed class ClaimRenewal
    {
        public bool Lost { get; set; }
    }

    private async Task ExecuteWithTimeout(
        Func<CancellationToken, Task> action,
        JobRecord job,
        CancellationToken cancellationToken
    )
    {
        var timeout = job.TimeoutSeconds.HasValue ? TimeSpan.FromSeconds(job.TimeoutSeconds.Value) : _options.JobTimeout;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            await action(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Job {job.Id} exceeded timeout of {timeout.TotalSeconds}s");
        }
    }

    private async Task MarkSucceeded(JobRecord job, DateTime startedAt)
    {
        var now = DateTime.UtcNow;
        var expectedState = job.State;
        job.State = JobState.Succeeded;
        job.CompletedAt = now;
        if (!await TryTransitionAsync(job, expectedState))
            return;

        await _storage.AddHistoryEntryAsync(
            job.Id,
            new JobHistoryEntry
            {
                State = JobState.Succeeded,
                Timestamp = now,
                ServerName = _options.ServerName,
                Duration = now - startedAt,
            }
        );

        _logger?.Debug($"Job {job.Id} succeeded in {(now - startedAt).TotalMilliseconds:F0}ms");

        // Trigger continuations
        await TriggerContinuationsAsync(job.Id);
    }

    /// <summary>
    /// Decides the terminal state of a job whose body returned without throwing. A job that
    /// observes cancellation and returns normally must not be recorded as succeeded — that
    /// would make a cancelled scan indistinguishable from a completed one.
    /// </summary>
    private async Task CompleteAsync(
        JobRecord job,
        DateTime startedAt,
        CancellationTokenSource jobCts,
        CancellationToken shutdownToken
    )
    {
        if (jobCts.IsCancellationRequested && !shutdownToken.IsCancellationRequested)
        {
            await MarkCancelled(job, startedAt, requested: true);
            return;
        }

        await MarkSucceeded(job, startedAt);
    }

    /// <param name="job">The executing job.</param>
    /// <param name="startedAt">When this execution started.</param>
    /// <param name="requested">This execution's token was cancelled by a request, so a refusal from a store that holds
    /// the job deleted is the delete stopping the body, not another party's claim.</param>
    /// <param name="logRequest">Logs the request once the transition is written.</param>
    private async Task MarkCancelled(JobRecord job, DateTime startedAt, bool requested = false, bool logRequest = false)
    {
        var now = DateTime.UtcNow;
        var expectedState = job.State;
        job.State = JobState.Cancelled;
        job.CompletedAt = now;
        job.NextRetryAt = null;
        job.CancellationRequestedAt ??= now;
        if (!await _storage.UpdateJobAsync(job, expectedState))
        {
            if (_logger is null)
                return;
            var (stored, readFailure) = await ReadToDescribeAsync(job.Id, CancellationToken.None);
            if (requested && stored?.State == JobState.Deleted)
                _logger.Information($"Job {job.Id} stopped after being deleted");
            else
                _logger.Warning(Describe(RefusedMessage(job), stored, readFailure));
            return;
        }

        if (logRequest)
            _logger?.Information($"Job {job.Id} cancelled by request");

        await _storage.AddHistoryEntryAsync(
            job.Id,
            new JobHistoryEntry
            {
                State = JobState.Cancelled,
                Timestamp = now,
                ServerName = _options.ServerName,
                Duration = now - startedAt,
                Reason = "Cancelled by request",
            }
        );

        // A continuation waits on its parent succeeding. A cancelled parent will never
        // succeed, so its continuations are released as failed rather than left awaiting
        // a parent that is now terminal.
        await JobContinuations.FailChainAsync(_storage, job.Id, _options.ServerName, _logger, now);
    }

    private async Task MarkFailed(JobRecord job, DateTime startedAt, Exception exception)
    {
        var now = DateTime.UtcNow;
        var expectedState = job.State;
        job.RetryCount++;
        job.LastError = exception.Message;
        job.LastErrorStackTrace = exception.StackTrace;
        job.CompletedAt = now;

        var isPermanentFailure = job.RetryCount >= job.MaxRetries;

        if (!isPermanentFailure)
        {
            // Schedule for retry with exponential backoff
            job.NextRetryAt = now + ComputeRetryDelay(job, job.RetryCount);
            job.State = JobState.Failed;
        }
        else
        {
            job.State = JobState.Failed;
            job.NextRetryAt = null;
        }

        if (!await TryTransitionAsync(job, expectedState))
            return;

        if (isPermanentFailure)
            _logger?.Warning($"Job {job.Id} permanently failed after {job.RetryCount} retries");
        else
            _logger?.Information(
                $"Job {job.Id} failed, retry {job.RetryCount}/{job.MaxRetries} scheduled for {job.NextRetryAt:O}"
            );

        await _storage.AddHistoryEntryAsync(
            job.Id,
            new JobHistoryEntry
            {
                State = JobState.Failed,
                Timestamp = now,
                ServerName = _options.ServerName,
                Duration = now - startedAt,
                Reason = exception.Message,
            }
        );

        // Propagate failure to waiting continuations when retries are exhausted
        if (isPermanentFailure)
        {
            await JobContinuations.FailChainAsync(_storage, job.Id, _options.ServerName, _logger, now);
        }
    }

    /// <summary>
    /// Fails a job whose type has no registry entry without consuming a retry: a retry in the
    /// same process cannot succeed, and RequeueAsync runs it again once the type is registered.
    /// </summary>
    private async Task MarkUnregistered(JobRecord job, DateTime startedAt, string message)
    {
        var now = DateTime.UtcNow;
        var expectedState = job.State;
        job.State = JobState.Failed;
        job.LastError = message;
        job.LastErrorStackTrace = null;
        job.CompletedAt = now;
        job.NextRetryAt = null;
        if (!await TryTransitionAsync(job, expectedState))
            return;

        await _storage.AddHistoryEntryAsync(
            job.Id,
            new JobHistoryEntry
            {
                State = JobState.Failed,
                Timestamp = now,
                ServerName = _options.ServerName,
                Duration = now - startedAt,
                Reason = message,
            }
        );

        await JobContinuations.FailChainAsync(_storage, job.Id, _options.ServerName, _logger, now);
    }

    /// <summary>
    /// Writes a transition of the executing job. A refusal means another party owns the job now (a second claim after
    /// a sweep, a client's delete or cancel), so the caller writes no history and touches no continuation.
    /// </summary>
    private async Task<bool> TryTransitionAsync(
        JobRecord job,
        JobState expectedState,
        CancellationToken cancellationToken = default
    )
    {
        if (await _storage.UpdateJobAsync(job, expectedState, cancellationToken))
            return true;

        await WarnAsync(job.Id, RefusedMessage(job), cancellationToken);
        return false;
    }

    private static string RefusedMessage(JobRecord job) =>
        $"Job {job.Id}: the store refused the transition to {job.State}; another party owns the job.";

    private async Task WarnAsync(string jobId, string message, CancellationToken cancellationToken = default)
    {
        if (_logger is null)
            return;

        var (stored, readFailure) = await ReadToDescribeAsync(jobId, cancellationToken);
        _logger.Warning(Describe(message, stored, readFailure));
    }

    private async Task<(JobRecord? Stored, Exception? Failure)> ReadToDescribeAsync(
        string jobId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return (await _storage.GetJobAsync(jobId, cancellationToken), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return (null, ex);
        }
    }

    private static string Describe(string message, JobRecord? stored, Exception? readFailure)
    {
        if (readFailure is not null)
            return message + $" Reading the job to describe it failed: {readFailure.Message}";
        // The hint is worded for the file store, whose directory a server older than the claim change can share.
        // The database store keeps claims too and every claim of it writes one, so there this state means a record
        // that was stored as Processing without being claimed.
        if (stored is { State: JobState.Processing, ClaimId: null })
            return message
                + " The stored record is Processing with no claim: a server older than the claim change is probably writing this directory.";
        return message;
    }

    private async Task TriggerContinuationsAsync(string parentJobId)
    {
        var continuations = await _storage.GetContinuationsAsync(parentJobId);
        foreach (var continuation in continuations)
        {
            var expectedState = continuation.State;
            continuation.State = JobState.Enqueued;
            if (!await _storage.UpdateJobAsync(continuation, expectedState))
                continue;

            await _storage.AddHistoryEntryAsync(
                continuation.Id,
                new JobHistoryEntry
                {
                    State = JobState.Enqueued,
                    Timestamp = DateTime.UtcNow,
                    ServerName = _options.ServerName,
                    Reason = $"Parent job '{parentJobId}' succeeded",
                }
            );

            _logger?.Debug($"Continuation job {continuation.Id} enqueued (parent: {parentJobId})");
        }
    }

    /// <summary>
    /// Doubles the base delay per retry, saturating at the configured maximum. Computing this
    /// as RetryBaseDelay * 2^(retryCount-1) overflows TimeSpan once retryCount grows, and the
    /// resulting OverflowException would escape the failure path that was meant to record the
    /// failure in the first place.
    /// </summary>
    private TimeSpan ComputeRetryDelay(JobRecord job, int retryCount)
    {
        var maxDelay = _options.MaxRetryDelay;
        var delay = job.RetryBaseDelaySeconds is { } seconds and > 0 ? TimeSpan.FromSeconds(seconds) : _options.RetryBaseDelay;

        if (delay <= TimeSpan.Zero)
            return TimeSpan.Zero;

        for (var i = 1; i < retryCount; i++)
        {
            if (delay >= maxDelay || delay.Ticks > long.MaxValue / 2)
                return maxDelay;

            delay = TimeSpan.FromTicks(delay.Ticks * 2);
        }

        return delay > maxDelay ? maxDelay : delay;
    }
}
