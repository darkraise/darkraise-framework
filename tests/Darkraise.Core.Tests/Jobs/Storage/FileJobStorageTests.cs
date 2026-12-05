using Darkraise.Jobs;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Storage;

public class FileJobStorageTests : IDisposable
{
    private readonly string _testDir;
    private readonly FileJobStorage _storage;

    public FileJobStorageTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "darkraise_test_" + Guid.NewGuid().ToString("N")[..8]);
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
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

    private static JobRecord CreateJob(string? id = null, JobState state = JobState.Enqueued)
    {
        return new JobRecord
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            JobTypeName = "TestJob, TestAssembly",
            State = state,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
    }

    [Fact]
    public async Task CreateJob_And_GetJob_RoundTrip()
    {
        var job = CreateJob();
        await _storage.CreateJobAsync(job);

        var retrieved = await _storage.GetJobAsync(job.Id);
        Assert.NotNull(retrieved);
        Assert.Equal(job.Id, retrieved.Id);
        Assert.Equal(job.JobTypeName, retrieved.JobTypeName);
        Assert.Equal(job.State, retrieved.State);
    }

    [Fact]
    public async Task GetJob_NonExistent_ReturnsNull()
    {
        var result = await _storage.GetJobAsync("nonexistent");
        Assert.Null(result);
    }

    [Fact]
    public async Task UpdateJob_ChangesState()
    {
        var job = CreateJob();
        await _storage.CreateJobAsync(job);

        var expectedState = job.State;
        job.State = JobState.Processing;
        job.StartedAt = DateTime.UtcNow;
        Assert.True(await _storage.UpdateJobAsync(job, expectedState));

        var retrieved = await _storage.GetJobAsync(job.Id);
        Assert.NotNull(retrieved);
        Assert.Equal(JobState.Processing, retrieved.State);
        Assert.NotNull(retrieved.StartedAt);
    }

    [Fact]
    public async Task UpdateJob_WithStaleExpectedState_IsRejected()
    {
        var job = CreateJob();
        await _storage.CreateJobAsync(job);

        var claimed = await _storage.FetchNextJobAsync("server-a");
        Assert.NotNull(claimed);

        // A second server still holding the pre-claim snapshot must not overwrite the claim.
        job.State = JobState.Succeeded;
        Assert.False(await _storage.UpdateJobAsync(job, JobState.Enqueued));

        var retrieved = await _storage.GetJobAsync(job.Id);
        Assert.NotNull(retrieved);
        Assert.Equal(JobState.Processing, retrieved.State);
    }

    [Fact]
    public async Task DeleteJob_RemovesJob()
    {
        var job = CreateJob();
        await _storage.CreateJobAsync(job);
        await _storage.DeleteJobAsync(job.Id);

        var result = await _storage.GetJobAsync(job.Id);
        Assert.Null(result);
    }

    [Fact]
    public async Task GetJobsByState_FiltersCorrectly()
    {
        var enqueued = CreateJob(state: JobState.Enqueued);
        var processing = CreateJob(state: JobState.Processing);
        var succeeded = CreateJob(state: JobState.Succeeded);

        await _storage.CreateJobAsync(enqueued);
        await _storage.CreateJobAsync(processing);
        await _storage.CreateJobAsync(succeeded);

        var enqueuedJobs = await _storage.GetJobsByStateAsync(JobState.Enqueued);
        Assert.Single(enqueuedJobs);
        Assert.Equal(enqueued.Id, enqueuedJobs[0].Id);
    }

    [Fact]
    public async Task FetchNextJob_ClaimsJob()
    {
        var job = CreateJob();
        await _storage.CreateJobAsync(job);

        var fetched = await _storage.FetchNextJobAsync("server-1");
        Assert.NotNull(fetched);
        Assert.Equal(job.Id, fetched.Id);
        Assert.Equal(JobState.Processing, fetched.State);
        Assert.Equal("server-1", fetched.ServerName);
        Assert.NotNull(fetched.StartedAt);
    }

    [Fact]
    public async Task FetchNextJob_NoJobs_ReturnsNull()
    {
        var result = await _storage.FetchNextJobAsync("server-1");
        Assert.Null(result);
    }

    [Fact]
    public async Task FetchNextJob_AlreadyProcessing_SkipsIt()
    {
        var processing = CreateJob(state: JobState.Processing);
        await _storage.CreateJobAsync(processing);

        var result = await _storage.FetchNextJobAsync("server-1");
        Assert.Null(result);
    }

    [Fact]
    public async Task GetDueScheduledJobs_ReturnsDueJobs()
    {
        var dueJob = CreateJob(state: JobState.Scheduled);
        dueJob.ScheduledAt = DateTime.UtcNow.AddMinutes(-1);

        var futureJob = CreateJob(state: JobState.Scheduled);
        futureJob.ScheduledAt = DateTime.UtcNow.AddHours(1);

        await _storage.CreateJobAsync(dueJob);
        await _storage.CreateJobAsync(futureJob);

        var dueJobs = await _storage.GetDueScheduledJobsAsync(DateTime.UtcNow);
        Assert.Single(dueJobs);
        Assert.Equal(dueJob.Id, dueJobs[0].Id);
    }

    [Fact]
    public async Task GetJobsReadyForRetry_ReturnsReadyJobs()
    {
        var retryReady = CreateJob(state: JobState.Failed);
        retryReady.RetryCount = 1;
        retryReady.MaxRetries = 3;
        retryReady.NextRetryAt = DateTime.UtcNow.AddMinutes(-1);

        var notYet = CreateJob(state: JobState.Failed);
        notYet.RetryCount = 1;
        notYet.MaxRetries = 3;
        notYet.NextRetryAt = DateTime.UtcNow.AddHours(1);

        await _storage.CreateJobAsync(retryReady);
        await _storage.CreateJobAsync(notYet);

        var ready = await _storage.GetJobsReadyForRetryAsync(DateTime.UtcNow);
        Assert.Single(ready);
        Assert.Equal(retryReady.Id, ready[0].Id);
    }

    [Fact]
    public async Task GetContinuations_ReturnsContinuations()
    {
        var parent = CreateJob(state: JobState.Succeeded);
        var continuation = CreateJob(state: JobState.AwaitingParent);
        continuation.ParentJobId = parent.Id;

        await _storage.CreateJobAsync(parent);
        await _storage.CreateJobAsync(continuation);

        var continuations = await _storage.GetContinuationsAsync(parent.Id);
        Assert.Single(continuations);
        Assert.Equal(continuation.Id, continuations[0].Id);
    }

    [Fact]
    public async Task GetStatistics_ReturnsCorrectCounts()
    {
        await _storage.CreateJobAsync(CreateJob(state: JobState.Enqueued));
        await _storage.CreateJobAsync(CreateJob(state: JobState.Enqueued));
        await _storage.CreateJobAsync(CreateJob(state: JobState.Processing));
        await _storage.CreateJobAsync(CreateJob(state: JobState.Succeeded));

        var stats = await _storage.GetStatisticsAsync();
        Assert.Equal(2, stats.Enqueued);
        Assert.Equal(1, stats.Processing);
        Assert.Equal(1, stats.Succeeded);
    }

    [Fact]
    public async Task GetStatisticsAsync_CountsCancelledJobs()
    {
        var job = CreateJob("stat-cancelled", JobState.Cancelled);
        job.CompletedAt = DateTime.UtcNow;
        await _storage.CreateJobAsync(job);

        var stats = await _storage.GetStatisticsAsync();

        Assert.Equal(1, stats.Cancelled);
    }

    // --- Recurring ---

    [Fact]
    public async Task UpsertRecurringJob_And_GetRecurringJob_RoundTrip()
    {
        var recurring = new RecurringJobRecord
        {
            Id = "test-recurring",
            JobTypeName = "TestJob, TestAssembly",
            CronExpression = "* * * * *",
            CreatedAt = DateTime.UtcNow,
        };

        await _storage.UpsertRecurringJobAsync(recurring);
        var retrieved = await _storage.GetRecurringJobAsync("test-recurring");

        Assert.NotNull(retrieved);
        Assert.Equal("test-recurring", retrieved.Id);
        Assert.Equal("* * * * *", retrieved.CronExpression);
    }

    [Fact]
    public async Task GetAllRecurringJobs_ReturnsAll()
    {
        await _storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "r1",
                JobTypeName = "TestJob",
                CronExpression = "* * * * *",
                CreatedAt = DateTime.UtcNow,
            }
        );
        await _storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "r2",
                JobTypeName = "TestJob",
                CronExpression = "0 * * * *",
                CreatedAt = DateTime.UtcNow,
            }
        );

        var all = await _storage.GetAllRecurringJobsAsync();
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public async Task DeleteRecurringJob_RemovesIt()
    {
        await _storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "r1",
                JobTypeName = "TestJob",
                CronExpression = "* * * * *",
                CreatedAt = DateTime.UtcNow,
            }
        );

        await _storage.DeleteRecurringJobAsync("r1");
        var result = await _storage.GetRecurringJobAsync("r1");
        Assert.Null(result);
    }

    // --- History ---

    [Fact]
    public async Task AddHistoryEntry_And_GetHistory_RoundTrip()
    {
        var jobId = "test-job";
        await _storage.AddHistoryEntryAsync(
            jobId,
            new JobHistoryEntry
            {
                State = JobState.Enqueued,
                Timestamp = DateTime.UtcNow,
                Reason = "Created",
            }
        );
        await _storage.AddHistoryEntryAsync(
            jobId,
            new JobHistoryEntry
            {
                State = JobState.Processing,
                Timestamp = DateTime.UtcNow,
                ServerName = "server-1",
            }
        );

        var history = await _storage.GetJobHistoryAsync(jobId);
        Assert.Equal(2, history.Count);
        Assert.Equal(JobState.Enqueued, history[0].State);
        Assert.Equal(JobState.Processing, history[1].State);
    }

    // --- Maintenance ---

    [Fact]
    public async Task PurgeJobs_RemovesOldCompletedJobs()
    {
        var oldSucceeded = CreateJob(state: JobState.Succeeded);
        oldSucceeded.CompletedAt = DateTime.UtcNow.AddDays(-2);

        var recentSucceeded = CreateJob(state: JobState.Succeeded);
        recentSucceeded.CompletedAt = DateTime.UtcNow;

        var enqueued = CreateJob(state: JobState.Enqueued);

        await _storage.CreateJobAsync(oldSucceeded);
        await _storage.CreateJobAsync(recentSucceeded);
        await _storage.CreateJobAsync(enqueued);

        var purged = await _storage.PurgeJobsAsync(
            completedBefore: DateTime.UtcNow.AddDays(-1),
            failedBefore: DateTime.UtcNow.AddDays(-7)
        );

        Assert.Equal(1, purged);

        // Old succeeded should be gone
        Assert.Null(await _storage.GetJobAsync(oldSucceeded.Id));
        // Recent succeeded and enqueued should remain
        Assert.NotNull(await _storage.GetJobAsync(recentSucceeded.Id));
        Assert.NotNull(await _storage.GetJobAsync(enqueued.Id));
    }

    [Fact]
    public async Task PurgeJobs_RemovesDeletedJobs()
    {
        var deleted = CreateJob(state: JobState.Deleted);
        await _storage.CreateJobAsync(deleted);

        var purged = await _storage.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow);
        Assert.Equal(1, purged);
        Assert.Null(await _storage.GetJobAsync(deleted.Id));
    }

    [Fact]
    public async Task PurgeJobsAsync_PurgesCancelledJobsOnTheCompletedSchedule()
    {
        var old = DateTime.UtcNow.AddDays(-30);
        var job = CreateJob("purge-cancelled", JobState.Cancelled);
        job.CreatedAt = old;
        job.CompletedAt = old;
        await _storage.CreateJobAsync(job);

        var purged = await _storage.PurgeJobsAsync(DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(-1));

        Assert.Equal(1, purged);
        Assert.Null(await _storage.GetJobAsync("purge-cancelled"));
    }
}
