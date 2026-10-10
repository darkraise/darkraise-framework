using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Darkraise.DependencyInjection;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;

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
    private readonly IJobCancellationSignal? _cancellationSignal;

    public JobExecutor(
        IServiceScopeFactory scopeFactory,
        IJobStorage storage,
        JobsOptions options,
        ISimpleLogger? logger,
        IJobCancellationSignal? cancellationSignal = null
    )
    {
        _scopeFactory = scopeFactory;
        _storage = storage;
        _options = options;
        _logger = logger;
        _cancellationSignal = cancellationSignal;
    }

    /// <summary>
    /// Executes a job record.
    /// </summary>
    /// <param name="job">The job to execute.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [RequiresUnreferencedCode(
        "Resolves the job type from its stored name and deserializes its arguments to a runtime type via reflection; "
            + "the job and argument types must be preserved for trimming."
    )]
    [RequiresDynamicCode(
        "Deserializes job arguments to a runtime type and invokes the typed job method via reflection, which requires runtime code generation."
    )]
    public async Task ExecuteAsync(JobRecord job, CancellationToken cancellationToken)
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

            var jobType =
                JobTypeResolver.ResolveType(job.JobTypeName)
                ?? throw new InvalidOperationException($"Cannot resolve job type: {job.JobTypeName}");

            var jobInstance =
                scope.Resolver.GetService(jobType) as IJob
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

            // Deserialize args and set on context if this is a typed job
            if (job.SerializedArgs is not null && job.ArgsTypeName is not null)
            {
                var argsType = JobTypeResolver.ResolveType(job.ArgsTypeName);
                if (argsType is not null)
                {
                    var args = JsonSerializer.Deserialize(job.SerializedArgs, argsType, Constants.DefaultSerializerOptions);
                    if (args is not null)
                    {
                        // For IJob<TArgs>, we need to call the typed ExecuteAsync via reflection
                        var typedInterface = jobType
                            .GetInterfaces()
                            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IJob<>));

                        if (typedInterface is not null)
                        {
                            var typedMethod =
                                typedInterface.GetMethod(
                                    nameof(IJob<object>.ExecuteAsync),
                                    [argsType, typeof(JobContext), typeof(CancellationToken)]
                                )
                                ?? throw new InvalidOperationException(
                                    $"Job {job.Id}: typed ExecuteAsync({argsType.Name}, JobContext, CancellationToken) not found on {jobType.FullName}."
                                );

                            // The invocation is deferred into ExecuteWithTimeout so the job receives
                            // the timeout-linked token. Invoking here and handing the wrapper an
                            // already-running Task meant the timeout could never interrupt a typed
                            // job: CancelAfter fired on a token nobody was observing.
                            await ExecuteWithTimeout(
                                ct => InvokeTyped(typedMethod, jobInstance, args, context, job, ct),
                                job,
                                jobCts.Token
                            );

                            await CompleteAsync(job, startedAt, jobCts, cancellationToken);
                            return;
                        }
                    }
                }
            }

            // Fall back to base IJob.ExecuteAsync
            await ExecuteWithTimeout(ct => jobInstance.ExecuteAsync(context, ct), job, jobCts.Token);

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
            await _storage.UpdateJobAsync(job, expectedState, CancellationToken.None);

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
            _logger?.Information($"Job {job.Id} cancelled by request");
            await MarkCancelled(job, startedAt);
        }
        catch (Exception ex)
        {
            _logger?.Error($"Job {job.Id} failed: {ex.Message}", ex);
            await MarkFailed(job, startedAt, ex);
        }
        finally
        {
            _cancellationSignal?.Unregister(job.Id);
        }
    }

    /// <summary>
    /// Invokes a typed job's ExecuteAsync through reflection and returns its Task.
    /// </summary>
    /// <remarks>
    /// A job that throws synchronously — before its first await — surfaces as
    /// TargetInvocationException, which would defeat the cancellation and timeout catch filters
    /// upstream. Unwrapping restores the original exception so those filters see what they expect.
    /// </remarks>
    private static Task InvokeTyped(
        System.Reflection.MethodInfo method,
        object instance,
        object args,
        JobContext context,
        JobRecord job,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return (Task)method.Invoke(instance, [args, context, cancellationToken])!
                ?? throw new InvalidOperationException($"Job {job.Id}: typed ExecuteAsync returned null.");
        }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
        {
            return Task.FromException(ex.InnerException);
        }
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
        await _storage.UpdateJobAsync(job, expectedState);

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
            await MarkCancelled(job, startedAt);
            return;
        }

        await MarkSucceeded(job, startedAt);
    }

    private async Task MarkCancelled(JobRecord job, DateTime startedAt)
    {
        var now = DateTime.UtcNow;
        var expectedState = job.State;
        job.State = JobState.Cancelled;
        job.CompletedAt = now;
        job.NextRetryAt = null;
        job.CancellationRequestedAt ??= now;
        await _storage.UpdateJobAsync(job, expectedState);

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
        await FailContinuationsAsync(job.Id);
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

            _logger?.Information(
                $"Job {job.Id} failed, retry {job.RetryCount}/{job.MaxRetries} scheduled for {job.NextRetryAt:O}"
            );
        }
        else
        {
            job.State = JobState.Failed;
            job.NextRetryAt = null;
            _logger?.Warning($"Job {job.Id} permanently failed after {job.RetryCount} retries");
        }

        await _storage.UpdateJobAsync(job, expectedState);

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
            await FailContinuationsAsync(job.Id);
        }
    }

    private async Task TriggerContinuationsAsync(string parentJobId)
    {
        var continuations = await _storage.GetContinuationsAsync(parentJobId);
        foreach (var continuation in continuations)
        {
            var expectedState = continuation.State;
            continuation.State = JobState.Enqueued;
            await _storage.UpdateJobAsync(continuation, expectedState);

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

    private async Task FailContinuationsAsync(string parentJobId)
    {
        var continuations = await _storage.GetContinuationsAsync(parentJobId);
        if (continuations.Count == 0)
            return;

        var now = DateTime.UtcNow;
        foreach (var continuation in continuations)
        {
            var expectedState = continuation.State;
            continuation.State = JobState.Failed;
            continuation.CompletedAt = now;
            continuation.LastError = $"Parent job '{parentJobId}' permanently failed";
            await _storage.UpdateJobAsync(continuation, expectedState);

            await _storage.AddHistoryEntryAsync(
                continuation.Id,
                new JobHistoryEntry
                {
                    State = JobState.Failed,
                    Timestamp = now,
                    ServerName = _options.ServerName,
                    Reason = $"Parent job '{parentJobId}' permanently failed",
                }
            );

            _logger?.Warning($"Continuation job {continuation.Id} failed because parent '{parentJobId}' permanently failed");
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
