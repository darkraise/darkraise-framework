using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

// Test job implementations
public class SuccessJob : IJob
{
    public static bool Executed { get; set; }

    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
    {
        Executed = true;
        return Task.CompletedTask;
    }
}

public class FailingJob : IJob
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
    {
        throw new InvalidOperationException("Job failed intentionally");
    }
}

public class SlowJob : IJob
{
    public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
    {
        await Task.Delay(TimeSpan.FromMinutes(5), cancellationToken);
    }
}

/// <summary>Cooperatively cancels and returns without rethrowing.</summary>
public class CancellationObservingJob : IJob
{
    public static bool ReturnedNormally { get; set; }

    public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Cooperative: observe the cancellation and return without rethrowing.
            ReturnedNormally = true;
        }
    }
}

/// <summary>Observes cancellation and rethrows, the conventional shape for a cancellable job.</summary>
public class CancellationThrowingJob : IJob
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) =>
        Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
}

public class ExecutorTestArgs
{
    public string Value { get; set; } = "";
}

public class TypedExecutorJob : IJob<ExecutorTestArgs>
{
    public static string? ReceivedValue { get; set; }

    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    public Task ExecuteAsync(ExecutorTestArgs args, JobContext context, CancellationToken cancellationToken = default)
    {
        ReceivedValue = args.Value;
        return Task.CompletedTask;
    }
}

public class SlowTypedJob : IJob<ExecutorTestArgs>
{
    public static bool ObservedCancellation { get; set; }

    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public async Task ExecuteAsync(ExecutorTestArgs args, JobContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            ObservedCancellation = true;
            throw;
        }
    }
}

public class JobExecutorTests : IDisposable
{
    private readonly string _testDir;
    private readonly FileJobStorage _storage;
    private readonly ServiceContainer _container;
    private readonly JobsOptions _options;
    private readonly JobExecutor _executor;

    public JobExecutorTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "darkraise_executor_test_" + Guid.NewGuid().ToString("N")[..8]);
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
        _options = new JobsOptions
        {
            MaxRetries = 3,
            JobTimeout = TimeSpan.FromSeconds(5),
            TypeInfoResolver = JobExecutorTestsJsonContext.Default,
        };

        _container = new ServiceContainer();
        _container.Register(typeof(SuccessJob), typeof(SuccessJob), ServiceLifetime.Scoped);
        _container.Register(typeof(FailingJob), typeof(FailingJob), ServiceLifetime.Scoped);
        _container.Register(typeof(SlowJob), typeof(SlowJob), ServiceLifetime.Scoped);
        _container.Register(typeof(TypedExecutorJob), typeof(TypedExecutorJob), ServiceLifetime.Scoped);
        _container.Register(typeof(SlowTypedJob), typeof(SlowTypedJob), ServiceLifetime.Scoped);
        _container.Register(typeof(CancellationObservingJob), typeof(CancellationObservingJob), ServiceLifetime.Scoped);
        _container.Register(typeof(CancellationThrowingJob), typeof(CancellationThrowingJob), ServiceLifetime.Scoped);

        _executor = new JobExecutor(_container, _storage, _options, null, Registry());
        SuccessJob.Executed = false;
        TypedExecutorJob.ReceivedValue = null;
    }

    private static JobRegistry Registry()
    {
        var container = new ServiceContainer();
        container
            .AddJobs()
            .AddJob<SuccessJob>()
            .AddJob<FailingJob>()
            .AddJob<SlowJob>()
            .AddJob<TypedExecutorJob, ExecutorTestArgs>()
            .AddJob<SlowTypedJob, ExecutorTestArgs>()
            .AddJob<CancellationObservingJob>()
            .AddJob<CancellationThrowingJob>();
        return container.GetRequiredService<JobRegistry>();
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            try
            {
                Directory.Delete(_testDir, true);
            }
            catch { }
        }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task Execute_SuccessJob_MarksSucceeded()
    {
        var job = new JobRecord
        {
            Id = "test-1",
            JobTypeName = typeof(SuccessJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);

        await _executor.ExecuteAsync(job, CancellationToken.None);

        Assert.True(SuccessJob.Executed);
        var updated = await _storage.GetJobAsync("test-1");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Succeeded, updated.State);
        Assert.NotNull(updated.CompletedAt);
    }

    [Fact]
    public async Task Execute_FailingJob_MarksFailedWithRetry()
    {
        var job = new JobRecord
        {
            Id = "test-2",
            JobTypeName = typeof(FailingJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
            RetryCount = 0,
        };
        await _storage.CreateJobAsync(job);

        await _executor.ExecuteAsync(job, CancellationToken.None);

        var updated = await _storage.GetJobAsync("test-2");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Failed, updated.State);
        Assert.Equal(1, updated.RetryCount);
        Assert.NotNull(updated.NextRetryAt);
        Assert.Contains("intentionally", updated.LastError);
    }

    [Fact]
    public async Task Execute_FailingJob_MaxRetriesReached_NullNextRetry()
    {
        var job = new JobRecord
        {
            Id = "test-3",
            JobTypeName = typeof(FailingJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 1,
            RetryCount = 0,
        };
        await _storage.CreateJobAsync(job);

        await _executor.ExecuteAsync(job, CancellationToken.None);

        var updated = await _storage.GetJobAsync("test-3");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Failed, updated.State);
        Assert.Equal(1, updated.RetryCount);
        Assert.Null(updated.NextRetryAt);
    }

    [Fact]
    public async Task Execute_SlowJob_TimesOut()
    {
        var job = new JobRecord
        {
            Id = "test-4",
            JobTypeName = typeof(SlowJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
            TimeoutSeconds = 1, // 1 second timeout
        };
        await _storage.CreateJobAsync(job);

        await _executor.ExecuteAsync(job, CancellationToken.None);

        var updated = await _storage.GetJobAsync("test-4");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Failed, updated.State);
        Assert.Contains("timeout", updated.LastError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Execute_TypedJob_DeserializesArgs()
    {
        var job = new JobRecord
        {
            Id = "test-5",
            JobTypeName = typeof(TypedExecutorJob).AssemblyQualifiedName!,
            ArgsTypeName = typeof(ExecutorTestArgs).AssemblyQualifiedName!,
            SerializedArgs = """{"value":"hello"}""",
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);

        await _executor.ExecuteAsync(job, CancellationToken.None);

        Assert.Equal("hello", TypedExecutorJob.ReceivedValue);
        var updated = await _storage.GetJobAsync("test-5");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Succeeded, updated.State);
    }

    [Fact]
    public async Task Execute_SuccessJob_TriggersContinuations()
    {
        var parentJob = new JobRecord
        {
            Id = "parent-1",
            JobTypeName = typeof(SuccessJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        var continuation = new JobRecord
        {
            Id = "child-1",
            JobTypeName = typeof(SuccessJob).AssemblyQualifiedName!,
            State = JobState.AwaitingParent,
            ParentJobId = "parent-1",
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };

        await _storage.CreateJobAsync(parentJob);
        await _storage.CreateJobAsync(continuation);

        await _executor.ExecuteAsync(parentJob, CancellationToken.None);

        var child = await _storage.GetJobAsync("child-1");
        Assert.NotNull(child);
        Assert.Equal(JobState.Enqueued, child.State);
    }

    [Fact]
    public async Task Execute_SuccessJob_CreatesHistoryEntry()
    {
        var job = new JobRecord
        {
            Id = "test-6",
            JobTypeName = typeof(SuccessJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);

        await _executor.ExecuteAsync(job, CancellationToken.None);

        var history = await _storage.GetJobHistoryAsync("test-6");
        Assert.Single(history);
        Assert.Equal(JobState.Succeeded, history[0].State);
        Assert.NotNull(history[0].Duration);
    }

    [Fact]
    public async Task ExecuteAsync_MarksJobCancelled_WhenSignalledWhileRunning()
    {
        CancellationObservingJob.ReturnedNormally = false;
        var signal = new JobCancellationSignal();
        var executor = new JobExecutor(_container, _storage, _options, null, Registry(), signal);
        var job = new JobRecord
        {
            Id = "cancel-1",
            JobTypeName = typeof(CancellationObservingJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);

        var execution = executor.ExecuteAsync(job, CancellationToken.None);
        await CancelOnceRunningAsync(signal, "cancel-1");
        await execution;

        var stored = await _storage.GetJobAsync("cancel-1");
        Assert.Equal(JobState.Cancelled, stored!.State);
        Assert.Equal(0, stored.RetryCount);
        Assert.Null(stored.NextRetryAt);
    }

    [Fact]
    public async Task ExecuteAsync_MarksJobCancelled_EvenWhenTheJobSwallowsTheCancellation()
    {
        CancellationObservingJob.ReturnedNormally = false;
        var signal = new JobCancellationSignal();
        var executor = new JobExecutor(_container, _storage, _options, null, Registry(), signal);
        var job = new JobRecord
        {
            Id = "cancel-2",
            JobTypeName = typeof(CancellationObservingJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);

        var execution = executor.ExecuteAsync(job, CancellationToken.None);
        await CancelOnceRunningAsync(signal, "cancel-2");
        await execution;

        Assert.True(CancellationObservingJob.ReturnedNormally);
        var stored = await _storage.GetJobAsync("cancel-2");
        Assert.Equal(JobState.Cancelled, stored!.State);
    }

    [Fact]
    public async Task ExecuteAsync_MarksJobCancelled_WhenTheJobLetsTheExceptionEscape()
    {
        // The swallow-and-return path and the rethrow path reach Cancelled through different
        // code — CompleteAsync versus the catch filter. Without this test the filter could be
        // omitted entirely and the suite would stay green while an escaping cancellation was
        // still treated as a failure and retried, which is the bug being fixed.
        var signal = new JobCancellationSignal();
        var executor = new JobExecutor(_container, _storage, _options, null, Registry(), signal);
        var job = new JobRecord
        {
            Id = "cancel-throw",
            JobTypeName = typeof(CancellationThrowingJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);

        var execution = executor.ExecuteAsync(job, CancellationToken.None);
        await CancelOnceRunningAsync(signal, "cancel-throw");
        await execution;

        var stored = await _storage.GetJobAsync("cancel-throw");
        Assert.Equal(JobState.Cancelled, stored!.State);
        Assert.Equal(0, stored.RetryCount);
        Assert.Null(stored.NextRetryAt);
    }

    [Fact]
    public async Task ExecuteAsync_UnregistersTheJobAfterExecution()
    {
        var signal = new JobCancellationSignal();
        var executor = new JobExecutor(_container, _storage, _options, null, Registry(), signal);
        var job = new JobRecord
        {
            Id = "cancel-3",
            JobTypeName = typeof(SuccessJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);

        await executor.ExecuteAsync(job, CancellationToken.None);

        Assert.False(signal.TryCancel("cancel-3"));
    }

    [Fact]
    public async Task ExecuteAsync_HonoursCancellationRequestedBeforeSignalRegistration()
    {
        SuccessJob.Executed = false;
        var signal = new JobCancellationSignal();
        var executor = new JobExecutor(_container, _storage, _options, null, Registry(), signal);

        // The worker fetched this copy before CancelAsync persisted its marker. The persisted
        // copy therefore carries the request while the executor's stale copy does not.
        var persisted = new JobRecord
        {
            Id = "cancel-before-register",
            JobTypeName = typeof(SuccessJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
            CancellationRequestedAt = DateTime.UtcNow,
        };
        await _storage.CreateJobAsync(persisted);

        var staleWorkerCopy = new JobRecord
        {
            Id = persisted.Id,
            JobTypeName = persisted.JobTypeName,
            State = JobState.Processing,
            CreatedAt = persisted.CreatedAt,
            MaxRetries = persisted.MaxRetries,
        };

        await executor.ExecuteAsync(staleWorkerCopy, CancellationToken.None);

        var stored = await _storage.GetJobAsync(persisted.Id);
        Assert.False(SuccessJob.Executed);
        Assert.Equal(JobState.Cancelled, stored!.State);
    }

    [Fact]
    public async Task ExecuteAsync_TimesOutATypedJob()
    {
        SlowTypedJob.ObservedCancellation = false;
        var executor = new JobExecutor(_container, _storage, _options, null, Registry());
        var job = new JobRecord
        {
            Id = "typed-timeout",
            JobTypeName = typeof(SlowTypedJob).AssemblyQualifiedName!,
            ArgsTypeName = typeof(ExecutorTestArgs).AssemblyQualifiedName!,
            // Serialized with the executor's own options so the round trip matches how the
            // job server deserializes; a mismatch here binds no properties and quietly
            // misleads whoever copies this test next.
            SerializedArgs = System.Text.Json.JsonSerializer.Serialize(
                new ExecutorTestArgs(),
                JobExecutorTestsJsonContext.Default.ExecutorTestArgs
            ),
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 0,
            TimeoutSeconds = 1,
        };
        await _storage.CreateJobAsync(job);

        await executor.ExecuteAsync(job, CancellationToken.None);

        // Before this fix the typed path never received the timeout token, so the job ran to
        // completion and was recorded as succeeded thirty seconds later.
        var stored = await _storage.GetJobAsync("typed-timeout");
        Assert.Equal(JobState.Failed, stored!.State);
        Assert.Contains("timeout", stored.LastError!, StringComparison.OrdinalIgnoreCase);
        Assert.True(SlowTypedJob.ObservedCancellation);
    }

    [Fact]
    public async Task ExecuteAsync_StillTimesOutAnUntypedJob()
    {
        var executor = new JobExecutor(_container, _storage, _options, null, Registry());
        var job = new JobRecord
        {
            Id = "untyped-timeout",
            JobTypeName = typeof(SlowJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 0,
            TimeoutSeconds = 1,
        };
        await _storage.CreateJobAsync(job);

        await executor.ExecuteAsync(job, CancellationToken.None);

        var stored = await _storage.GetJobAsync("untyped-timeout");
        Assert.Equal(JobState.Failed, stored!.State);
    }

    [Fact]
    public async Task MarkFailed_UsesThePerJobRetryDelayWhenOneIsSet()
    {
        var options = new JobsOptions { MaxRetries = 3, RetryBaseDelay = TimeSpan.FromMinutes(10) };
        var executor = new JobExecutor(_container, _storage, options, null, Registry());
        var job = new JobRecord
        {
            Id = "retry-delay",
            JobTypeName = typeof(FailingJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
            RetryBaseDelaySeconds = 5,
        };
        await _storage.CreateJobAsync(job);

        var before = DateTime.UtcNow;
        await executor.ExecuteAsync(job, CancellationToken.None);

        var stored = await _storage.GetJobAsync("retry-delay");
        Assert.NotNull(stored!.NextRetryAt);
        // Five seconds, not the ten-minute global default.
        Assert.True(stored.NextRetryAt!.Value < before.AddMinutes(1), $"NextRetryAt was {stored.NextRetryAt}");
    }

    [Fact]
    public async Task MarkFailed_FallsBackToTheGlobalRetryDelay()
    {
        var options = new JobsOptions { MaxRetries = 3, RetryBaseDelay = TimeSpan.FromSeconds(5) };
        var executor = new JobExecutor(_container, _storage, options, null, Registry());
        var job = new JobRecord
        {
            Id = "retry-default",
            JobTypeName = typeof(FailingJob).AssemblyQualifiedName!,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);

        var before = DateTime.UtcNow;
        await executor.ExecuteAsync(job, CancellationToken.None);

        var stored = await _storage.GetJobAsync("retry-default");
        Assert.NotNull(stored!.NextRetryAt);
        Assert.True(stored.NextRetryAt!.Value < before.AddMinutes(1));
    }

    /// <summary>
    /// Cancels a job as soon as its execution has registered a token source. TryCancel returns
    /// false until the executor registers, so retrying it is both the wait and the cancel; a
    /// fixed sleep would make this test flaky on a loaded host.
    /// </summary>
    private static async Task CancelOnceRunningAsync(JobCancellationSignal signal, string jobId)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (signal.TryCancel(jobId))
                return;

            await Task.Delay(10);
        }

        throw new TimeoutException($"Job {jobId} never registered its cancellation source.");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ExecutorTestArgs))]
internal sealed partial class JobExecutorTestsJsonContext : JsonSerializerContext;
