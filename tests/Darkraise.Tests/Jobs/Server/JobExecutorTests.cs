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
        _options = new JobsOptions { MaxRetries = 3, JobTimeout = TimeSpan.FromSeconds(5) };

        _container = new ServiceContainer();
        _container.Register(typeof(SuccessJob), typeof(SuccessJob), ServiceLifetime.Scoped);
        _container.Register(typeof(FailingJob), typeof(FailingJob), ServiceLifetime.Scoped);
        _container.Register(typeof(SlowJob), typeof(SlowJob), ServiceLifetime.Scoped);
        _container.Register(typeof(TypedExecutorJob), typeof(TypedExecutorJob), ServiceLifetime.Scoped);

        _executor = new JobExecutor(_container, _storage, _options, null);
        SuccessJob.Executed = false;
        TypedExecutorJob.ReceivedValue = null;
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
}
