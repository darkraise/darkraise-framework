using System.Text.Json.Serialization;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Client;

// Test jobs
public class SimpleTestJob : IJob
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public class TestJobArgs
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

public class TypedTestJob : IJob<TestJobArgs>
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task ExecuteAsync(TestJobArgs args, JobContext context, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

[JobRetry(5, RetryBaseDelaySeconds = 60)]
[JobTimeout(120)]
public class AttributedTestJob : IJob
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public class JobClientTests : IDisposable
{
    private readonly string _testDir;
    private readonly FileJobStorage _storage;
    private readonly JobClient _client;

    public JobClientTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "darkraise_client_test_" + Guid.NewGuid().ToString("N")[..8]);
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
        _client = new JobClient(_storage, new JobsOptions { TypeInfoResolver = JobClientTestsJsonContext.Default });
    }

    public void Dispose()
    {
        _storage.Dispose();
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
    public async Task Enqueue_CreatesEnqueuedJob()
    {
        var jobId = await _client.EnqueueAsync<SimpleTestJob>();
        Assert.NotNull(jobId);
        Assert.NotEmpty(jobId);

        var job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        Assert.Equal(JobState.Enqueued, job.State);
        Assert.Contains(nameof(SimpleTestJob), job.JobTypeName);
    }

    [Fact]
    public async Task Enqueue_WithArgs_SerializesArgs()
    {
        var args = new TestJobArgs { Name = "test", Count = 42 };
        var jobId = await _client.EnqueueAsync<TypedTestJob, TestJobArgs>(args);

        var job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        Assert.NotNull(job.SerializedArgs);
        Assert.Contains("test", job.SerializedArgs);
        Assert.Contains("42", job.SerializedArgs);
        Assert.NotNull(job.ArgsTypeName);
    }

    [Fact]
    public async Task Schedule_WithDelay_CreatesScheduledJob()
    {
        var jobId = await _client.ScheduleAsync<SimpleTestJob>(TimeSpan.FromHours(1));

        var job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        Assert.Equal(JobState.Scheduled, job.State);
        Assert.NotNull(job.ScheduledAt);
        Assert.True(job.ScheduledAt > DateTime.UtcNow.AddMinutes(50));
    }

    [Fact]
    public async Task Schedule_WithDateTime_CreatesScheduledJob()
    {
        var scheduledAt = DateTime.UtcNow.AddDays(1);
        var jobId = await _client.ScheduleAsync<SimpleTestJob>(scheduledAt);

        var job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        Assert.Equal(JobState.Scheduled, job.State);
        Assert.NotNull(job.ScheduledAt);
    }

    [Fact]
    public async Task AddRecurring_CreatesRecurringRecord()
    {
        await _client.AddRecurringAsync<SimpleTestJob>("test-recurring", "*/5 * * * *");

        var recurring = await _storage.GetRecurringJobAsync("test-recurring");
        Assert.NotNull(recurring);
        Assert.Equal("*/5 * * * *", recurring.CronExpression);
        Assert.NotNull(recurring.NextExecutionAt);
    }

    [Fact]
    public async Task AddRecurring_InvalidCron_Throws()
    {
        await Assert.ThrowsAsync<FormatException>(() => _client.AddRecurringAsync<SimpleTestJob>("bad", "invalid"));
    }

    [Fact]
    public async Task ContinueWith_CreatesAwaitingJob()
    {
        var parentId = await _client.EnqueueAsync<SimpleTestJob>();
        var childId = await _client.ContinueWithAsync<SimpleTestJob>(parentId);

        var child = await _storage.GetJobAsync(childId);
        Assert.NotNull(child);
        Assert.Equal(JobState.AwaitingParent, child.State);
        Assert.Equal(parentId, child.ParentJobId);
    }

    [Fact]
    public async Task Delete_MarksJobAsDeleted()
    {
        var jobId = await _client.EnqueueAsync<SimpleTestJob>();
        var deleted = await _client.DeleteAsync(jobId);

        Assert.True(deleted);
        var job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        Assert.Equal(JobState.Deleted, job.State);
    }

    [Fact]
    public async Task Delete_NonExistent_ReturnsFalse()
    {
        Assert.False(await _client.DeleteAsync("nonexistent"));
    }

    [Fact]
    public async Task Requeue_ReEnqueuesFailedJob()
    {
        var jobId = await _client.EnqueueAsync<SimpleTestJob>();
        var job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        var expectedState = job.State;
        job.State = JobState.Failed;
        job.LastError = "test error";
        await _storage.UpdateJobAsync(job, expectedState);

        var requeued = await _client.RequeueAsync(jobId);
        Assert.True(requeued);

        job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        Assert.Equal(JobState.Enqueued, job.State);
        Assert.Null(job.LastError);
    }

    [Fact]
    public async Task Requeue_EnqueuedJob_ReturnsFalse()
    {
        var jobId = await _client.EnqueueAsync<SimpleTestJob>();
        Assert.False(await _client.RequeueAsync(jobId));

        // Job should still be enqueued
        var job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        Assert.Equal(JobState.Enqueued, job.State);
    }

    [Fact]
    public async Task CancelAsync_ReturnsFalse_ForAnUnknownJob()
    {
        Assert.False(await _client.CancelAsync("nope"));
    }

    [Fact]
    public async Task CancelAsync_MovesAnEnqueuedJobStraightToCancelled()
    {
        var jobId = await _client.EnqueueAsync<SimpleTestJob>();

        Assert.True(await _client.CancelAsync(jobId));

        var stored = await _storage.GetJobAsync(jobId);
        Assert.Equal(JobState.Cancelled, stored!.State);
        Assert.NotNull(stored.CancellationRequestedAt);
        Assert.NotNull(stored.CompletedAt);
    }

    [Fact]
    public async Task CancelAsync_ReturnsFalse_ForAJobThatAlreadyFinished()
    {
        var jobId = await _client.EnqueueAsync<SimpleTestJob>();
        var job = await _storage.GetJobAsync(jobId);
        job!.State = JobState.Succeeded;
        await _storage.UpdateJobAsync(job, JobState.Enqueued);

        Assert.False(await _client.CancelAsync(jobId));
    }

    [Fact]
    public async Task CancelAsync_SignalsARunningJobAndRecordsTheRequest()
    {
        var signal = new JobCancellationSignal();
        var client = new JobClient(_storage, new JobsOptions(), signal);
        var jobId = await client.EnqueueAsync<SimpleTestJob>();
        var job = await _storage.GetJobAsync(jobId);
        job!.State = JobState.Processing;
        job.StartedAt = DateTime.UtcNow;
        await _storage.UpdateJobAsync(job, JobState.Enqueued);

        using var cts = new CancellationTokenSource();
        signal.Register(jobId, cts);

        Assert.True(await client.CancelAsync(jobId));
        Assert.True(cts.IsCancellationRequested);

        var stored = await _storage.GetJobAsync(jobId);
        // Still Processing: the executor owns the terminal transition once the job stops.
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.NotNull(stored.CancellationRequestedAt);
    }

    [Fact]
    public async Task RequeueAsync_ClearsTheCancellationMarkerOnACancelledJob()
    {
        var jobId = await _client.EnqueueAsync<SimpleTestJob>();
        await _client.CancelAsync(jobId);

        Assert.True(await _client.RequeueAsync(jobId));

        var stored = await _storage.GetJobAsync(jobId);
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.CancellationRequestedAt);
    }

    [Fact]
    public async Task RemoveRecurring_RemovesDefinition()
    {
        await _client.AddRecurringAsync<SimpleTestJob>("test-recurring", "* * * * *");
        await _client.RemoveRecurringAsync("test-recurring");

        var recurring = await _storage.GetRecurringJobAsync("test-recurring");
        Assert.Null(recurring);
    }

    [Fact]
    public async Task AttributedJob_ReadsAttributes()
    {
        var jobId = await _client.EnqueueAsync<AttributedTestJob>();

        var job = await _storage.GetJobAsync(jobId);
        Assert.NotNull(job);
        Assert.Equal(5, job.MaxRetries);
        Assert.Equal(120, job.TimeoutSeconds);
    }

    [Fact]
    public async Task EnqueueAsync_CarriesTheRetryDelayFromTheAttribute()
    {
        var jobId = await _client.EnqueueAsync<AttributedTestJob>();

        var stored = await _storage.GetJobAsync(jobId);

        Assert.Equal(5, stored!.MaxRetries);
        Assert.Equal(60, stored.RetryBaseDelaySeconds);
    }

    [Fact]
    public async Task Enqueue_CreatesHistoryEntry()
    {
        var jobId = await _client.EnqueueAsync<SimpleTestJob>();

        var history = await _storage.GetJobHistoryAsync(jobId);
        Assert.Single(history);
        Assert.Equal(JobState.Enqueued, history[0].State);
    }
}

[JsonSerializable(typeof(TestJobArgs))]
internal sealed partial class JobClientTestsJsonContext : JsonSerializerContext;
