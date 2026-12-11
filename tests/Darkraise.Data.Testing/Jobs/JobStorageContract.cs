using System.Globalization;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;
using static Darkraise.Data.Testing.Jobs.JobStoreChecks;

namespace Darkraise.Data.Testing.Jobs;

// Asserts restated here because the file-store fact's own depends on that store's medium:
//
// | Case                                                    | The fact                                 | The case                                        |
// |---------------------------------------------------------|------------------------------------------|-------------------------------------------------|
// | Renew_returns_false_once_the_claim_is_gone (four rows)  | jobs.json keeps its bytes                | the stored job keeps every column, or stays gone |
// | Fetch_sets_a_new_claim_and_heartbeat                    | the second job is created one tick later | it is created one Resolution later              |
//
// Two arranges differ for the same reason. The facts of FileJobStorageTests read DateTime.UtcNow and the cases read the
// harness's clock. The TryAdvance fact adds its recurring job through a JobClient and the case upserts that record.

/// <summary>
/// The storage contract (job storage spec §3.9): the file store's facts, each written once against
/// <see cref="IJobStorage"/> and run on every store.
/// </summary>
public static class JobStorageContract
{
    private const string RecurringId = "every-minute";

    private static readonly DateTime Due = new(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The cases. A name is its fact's name in <c>tests/Darkraise.Core.Tests/Jobs</c>, and a theory row's is the name
    /// followed by the row in parentheses.
    /// </summary>
    public static IReadOnlyList<(string Name, Func<JobStoreHarness, CancellationToken, Task> Run)> Cases { get; } =
    [
        (nameof(CreateJob_And_GetJob_RoundTrip), CreateJob_And_GetJob_RoundTrip),
        (nameof(GetJob_NonExistent_ReturnsNull), GetJob_NonExistent_ReturnsNull),
        (nameof(UpdateJob_ChangesState), UpdateJob_ChangesState),
        (nameof(UpdateJob_WithStaleExpectedState_IsRejected), UpdateJob_WithStaleExpectedState_IsRejected),
        (nameof(DeleteJob_RemovesJob), DeleteJob_RemovesJob),
        (nameof(GetJobsByState_FiltersCorrectly), GetJobsByState_FiltersCorrectly),
        (nameof(FetchNextJob_ClaimsJob), FetchNextJob_ClaimsJob),
        (nameof(FetchNextJob_NoJobs_ReturnsNull), FetchNextJob_NoJobs_ReturnsNull),
        (nameof(FetchNextJob_AlreadyProcessing_SkipsIt), FetchNextJob_AlreadyProcessing_SkipsIt),
        (nameof(GetDueScheduledJobs_ReturnsDueJobs), GetDueScheduledJobs_ReturnsDueJobs),
        (nameof(GetJobsReadyForRetry_ReturnsReadyJobs), GetJobsReadyForRetry_ReturnsReadyJobs),
        (nameof(GetContinuations_ReturnsContinuations), GetContinuations_ReturnsContinuations),
        (nameof(GetStatistics_ReturnsCorrectCounts), GetStatistics_ReturnsCorrectCounts),
        (nameof(GetStatisticsAsync_CountsCancelledJobs), GetStatisticsAsync_CountsCancelledJobs),
        (nameof(UpsertRecurringJob_And_GetRecurringJob_RoundTrip), UpsertRecurringJob_And_GetRecurringJob_RoundTrip),
        (nameof(GetAllRecurringJobs_ReturnsAll), GetAllRecurringJobs_ReturnsAll),
        (nameof(DeleteRecurringJob_RemovesIt), DeleteRecurringJob_RemovesIt),
        (nameof(AddHistoryEntry_And_GetHistory_RoundTrip), AddHistoryEntry_And_GetHistory_RoundTrip),
        (nameof(PurgeJobs_RemovesOldCompletedJobs), PurgeJobs_RemovesOldCompletedJobs),
        (nameof(PurgeJobs_RemovesDeletedJobs), PurgeJobs_RemovesDeletedJobs),
        (
            nameof(PurgeJobsAsync_PurgesCancelledJobsOnTheCompletedSchedule),
            PurgeJobsAsync_PurgesCancelledJobsOnTheCompletedSchedule
        ),
        (nameof(Fetch_sets_a_new_claim_and_heartbeat), Fetch_sets_a_new_claim_and_heartbeat),
        (nameof(An_update_under_a_stale_claim_is_refused), An_update_under_a_stale_claim_is_refused),
        (nameof(An_update_out_of_Processing_clears_the_claim), An_update_out_of_Processing_clears_the_claim),
        (
            nameof(An_update_that_stays_Processing_keeps_the_later_heartbeat),
            An_update_that_stays_Processing_keeps_the_later_heartbeat
        ),
        (nameof(Renew_writes_only_the_heartbeat), Renew_writes_only_the_heartbeat),
        Row(nameof(Renew_returns_false_once_the_claim_is_gone), "requeued", Renew_returns_false_once_the_claim_is_gone),
        Row(
            nameof(Renew_returns_false_once_the_claim_is_gone),
            "requeued and fetched again",
            Renew_returns_false_once_the_claim_is_gone
        ),
        Row(nameof(Renew_returns_false_once_the_claim_is_gone), "deleted", Renew_returns_false_once_the_claim_is_gone),
        Row(nameof(Renew_returns_false_once_the_claim_is_gone), "updated to Deleted", Renew_returns_false_once_the_claim_is_gone),
        (nameof(Requeue_takes_jobs_at_or_before_the_threshold), Requeue_takes_jobs_at_or_before_the_threshold),
        (nameof(A_renewal_racing_a_requeue_ends_in_one_of_two_states), A_renewal_racing_a_requeue_ends_in_one_of_two_states),
        Row(
            nameof(TryAdvance_is_refused_when_the_record_moved_or_is_gone),
            "moved",
            TryAdvance_is_refused_when_the_record_moved_or_is_gone
        ),
        Row(
            nameof(TryAdvance_is_refused_when_the_record_moved_or_is_gone),
            "gone",
            TryAdvance_is_refused_when_the_record_moved_or_is_gone
        ),
    ];

    /// <summary>The file-store facts that are not cases, each with the reason it holds for that store alone.</summary>
    public static IReadOnlyList<(string Name, string Reason)> FileOnly { get; } =
    [("A_file_written_before_the_claim_loads_and_requeues_by_StartedAt", "asserts what is in a file")];

    private static (string Name, Func<JobStoreHarness, CancellationToken, Task> Run) Row(
        string theory,
        string row,
        Func<JobStoreHarness, string, CancellationToken, Task> run
    ) => ($"{theory}({row})", (harness, cancellation) => run(harness, row, cancellation));

    private static async Task CreateJob_And_GetJob_RoundTrip(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord job = NewJob(harness);
        await harness.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);

        JobRecord retrieved = Present(
            await harness.Store.GetJobAsync(job.Id, cancellation).ConfigureAwait(false),
            "the created job"
        );
        Check.Equal(job.Id, retrieved.Id, "the id read back");
        Check.Equal(job.JobTypeName, retrieved.JobTypeName, "the job type read back");
        Check.Equal(job.State, retrieved.State, "the state read back");
    }

    private static async Task GetJob_NonExistent_ReturnsNull(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord? result = await harness.Store.GetJobAsync("nonexistent", cancellation).ConfigureAwait(false);
        Check.True(result is null, "a job that was never created is not found");
    }

    private static async Task UpdateJob_ChangesState(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord job = NewJob(harness);
        await harness.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);

        JobState expectedState = job.State;
        job.State = JobState.Processing;
        job.StartedAt = harness.UtcNow();
        Check.True(
            await harness.Store.UpdateJobAsync(job, expectedState, cancellation).ConfigureAwait(false),
            "an update from the stored state is applied"
        );

        JobRecord retrieved = Present(
            await harness.Store.GetJobAsync(job.Id, cancellation).ConfigureAwait(false),
            "the updated job"
        );
        Check.Equal(JobState.Processing, retrieved.State, "the state after the update");
        Check.True(retrieved.StartedAt is not null, "the start time is stored");
    }

    private static async Task UpdateJob_WithStaleExpectedState_IsRejected(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord job = NewJob(harness);
        await harness.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);

        JobRecord? claimed = await harness.Store.FetchNextJobAsync("server-a", cancellation).ConfigureAwait(false);
        Check.True(claimed is not null, "the job is claimed");

        // A second server still holding the snapshot from before the claim must not overwrite the claim.
        job.State = JobState.Succeeded;
        Check.True(
            !await harness.Store.UpdateJobAsync(job, JobState.Enqueued, cancellation).ConfigureAwait(false),
            "an update expecting the state before the claim is refused"
        );

        JobRecord retrieved = Present(
            await harness.Store.GetJobAsync(job.Id, cancellation).ConfigureAwait(false),
            "the claimed job"
        );
        Check.Equal(JobState.Processing, retrieved.State, "the state after the refused update");
    }

    private static async Task DeleteJob_RemovesJob(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord job = NewJob(harness);
        await harness.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);
        await harness.Store.DeleteJobAsync(job.Id, cancellation).ConfigureAwait(false);

        JobRecord? result = await harness.Store.GetJobAsync(job.Id, cancellation).ConfigureAwait(false);
        Check.True(result is null, "a deleted job is not found");
    }

    private static async Task GetJobsByState_FiltersCorrectly(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord enqueued = NewJob(harness, state: JobState.Enqueued);
        JobRecord processing = NewJob(harness, state: JobState.Processing);
        JobRecord succeeded = NewJob(harness, state: JobState.Succeeded);

        await harness.Store.CreateJobAsync(enqueued, cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(processing, cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(succeeded, cancellation).ConfigureAwait(false);

        IReadOnlyList<JobRecord> enqueuedJobs = await harness
            .Store.GetJobsByStateAsync(JobState.Enqueued, cancellationToken: cancellation)
            .ConfigureAwait(false);
        Check.Equal(enqueued.Id, Ids(enqueuedJobs), "the enqueued jobs");
    }

    private static async Task FetchNextJob_ClaimsJob(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord job = NewJob(harness);
        await harness.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);

        JobRecord fetched = Present(
            await harness.Store.FetchNextJobAsync("server-1", cancellation).ConfigureAwait(false),
            "the fetched job"
        );
        Check.Equal(job.Id, fetched.Id, "the fetched id");
        Check.Equal(JobState.Processing, fetched.State, "the fetched state");
        Check.Equal("server-1", fetched.ServerName, "the fetching server");
        Check.True(fetched.StartedAt is not null, "the fetched job has its start time");
    }

    private static async Task FetchNextJob_NoJobs_ReturnsNull(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord? result = await harness.Store.FetchNextJobAsync("server-1", cancellation).ConfigureAwait(false);
        Check.True(result is null, "an empty store has no job to fetch");
    }

    private static async Task FetchNextJob_AlreadyProcessing_SkipsIt(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord processing = NewJob(harness, state: JobState.Processing);
        await harness.Store.CreateJobAsync(processing, cancellation).ConfigureAwait(false);

        JobRecord? result = await harness.Store.FetchNextJobAsync("server-1", cancellation).ConfigureAwait(false);
        Check.True(result is null, "a job that is processing is not fetched");
    }

    private static async Task GetDueScheduledJobs_ReturnsDueJobs(JobStoreHarness harness, CancellationToken cancellation)
    {
        DateTime now = harness.UtcNow();
        JobRecord dueJob = NewJob(harness, state: JobState.Scheduled);
        dueJob.ScheduledAt = now.AddMinutes(-1);

        JobRecord futureJob = NewJob(harness, state: JobState.Scheduled);
        futureJob.ScheduledAt = now.AddHours(1);

        await harness.Store.CreateJobAsync(dueJob, cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(futureJob, cancellation).ConfigureAwait(false);

        IReadOnlyList<JobRecord> dueJobs = await harness.Store.GetDueScheduledJobsAsync(now, cancellation).ConfigureAwait(false);
        Check.Equal(dueJob.Id, Ids(dueJobs), "the due scheduled jobs");
    }

    private static async Task GetJobsReadyForRetry_ReturnsReadyJobs(JobStoreHarness harness, CancellationToken cancellation)
    {
        DateTime now = harness.UtcNow();
        JobRecord retryReady = NewJob(harness, state: JobState.Failed);
        retryReady.RetryCount = 1;
        retryReady.MaxRetries = 3;
        retryReady.NextRetryAt = now.AddMinutes(-1);

        JobRecord notYet = NewJob(harness, state: JobState.Failed);
        notYet.RetryCount = 1;
        notYet.MaxRetries = 3;
        notYet.NextRetryAt = now.AddHours(1);

        await harness.Store.CreateJobAsync(retryReady, cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(notYet, cancellation).ConfigureAwait(false);

        IReadOnlyList<JobRecord> ready = await harness.Store.GetJobsReadyForRetryAsync(now, cancellation).ConfigureAwait(false);
        Check.Equal(retryReady.Id, Ids(ready), "the jobs ready for a retry");
    }

    private static async Task GetContinuations_ReturnsContinuations(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord parent = NewJob(harness, state: JobState.Succeeded);
        JobRecord continuation = NewJob(harness, state: JobState.AwaitingParent);
        continuation.ParentJobId = parent.Id;

        await harness.Store.CreateJobAsync(parent, cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(continuation, cancellation).ConfigureAwait(false);

        IReadOnlyList<JobRecord> continuations = await harness
            .Store.GetContinuationsAsync(parent.Id, cancellation)
            .ConfigureAwait(false);
        Check.Equal(continuation.Id, Ids(continuations), "the parent's continuations");
    }

    private static async Task GetStatistics_ReturnsCorrectCounts(JobStoreHarness harness, CancellationToken cancellation)
    {
        await harness.Store.CreateJobAsync(NewJob(harness, state: JobState.Enqueued), cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(NewJob(harness, state: JobState.Enqueued), cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(NewJob(harness, state: JobState.Processing), cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(NewJob(harness, state: JobState.Succeeded), cancellation).ConfigureAwait(false);

        JobStatistics stats = await harness.Store.GetStatisticsAsync(cancellation).ConfigureAwait(false);
        Check.Equal(2L, stats.Enqueued, "the enqueued count");
        Check.Equal(1L, stats.Processing, "the processing count");
        Check.Equal(1L, stats.Succeeded, "the succeeded count");
    }

    private static async Task GetStatisticsAsync_CountsCancelledJobs(JobStoreHarness harness, CancellationToken cancellation)
    {
        JobRecord job = NewJob(harness, "stat-cancelled", JobState.Cancelled);
        job.CompletedAt = harness.UtcNow();
        await harness.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);

        JobStatistics stats = await harness.Store.GetStatisticsAsync(cancellation).ConfigureAwait(false);

        Check.Equal(1L, stats.Cancelled, "the cancelled count");
    }

    private static async Task UpsertRecurringJob_And_GetRecurringJob_RoundTrip(
        JobStoreHarness harness,
        CancellationToken cancellation
    )
    {
        var recurring = new RecurringJobRecord
        {
            Id = "test-recurring",
            JobTypeName = "TestJob, TestAssembly",
            CronExpression = "* * * * *",
            CreatedAt = harness.UtcNow(),
        };

        await harness.Store.UpsertRecurringJobAsync(recurring, cancellation).ConfigureAwait(false);
        RecurringJobRecord retrieved = Present(
            await harness.Store.GetRecurringJobAsync("test-recurring", cancellation).ConfigureAwait(false),
            "the recurring job"
        );

        Check.Equal("test-recurring", retrieved.Id, "the recurring job's id");
        Check.Equal("* * * * *", retrieved.CronExpression, "the recurring job's cron expression");
    }

    private static async Task GetAllRecurringJobs_ReturnsAll(JobStoreHarness harness, CancellationToken cancellation)
    {
        await harness.Store.UpsertRecurringJobAsync(Recurring(harness, "r1", "* * * * *"), cancellation).ConfigureAwait(false);
        await harness.Store.UpsertRecurringJobAsync(Recurring(harness, "r2", "0 * * * *"), cancellation).ConfigureAwait(false);

        IReadOnlyList<RecurringJobRecord> all = await harness.Store.GetAllRecurringJobsAsync(cancellation).ConfigureAwait(false);
        Check.Equal(2, all.Count, "the number of recurring jobs");
    }

    private static async Task DeleteRecurringJob_RemovesIt(JobStoreHarness harness, CancellationToken cancellation)
    {
        await harness.Store.UpsertRecurringJobAsync(Recurring(harness, "r1", "* * * * *"), cancellation).ConfigureAwait(false);

        await harness.Store.DeleteRecurringJobAsync("r1", cancellation).ConfigureAwait(false);
        RecurringJobRecord? result = await harness.Store.GetRecurringJobAsync("r1", cancellation).ConfigureAwait(false);
        Check.True(result is null, "a deleted recurring job is not found");
    }

    private static async Task AddHistoryEntry_And_GetHistory_RoundTrip(JobStoreHarness harness, CancellationToken cancellation)
    {
        const string jobId = "test-job";
        await harness
            .Store.AddHistoryEntryAsync(
                jobId,
                new JobHistoryEntry
                {
                    State = JobState.Enqueued,
                    Timestamp = harness.UtcNow(),
                    Reason = "Created",
                },
                cancellation
            )
            .ConfigureAwait(false);
        await harness
            .Store.AddHistoryEntryAsync(
                jobId,
                new JobHistoryEntry
                {
                    State = JobState.Processing,
                    Timestamp = harness.UtcNow(),
                    ServerName = "server-1",
                },
                cancellation
            )
            .ConfigureAwait(false);

        IReadOnlyList<JobHistoryEntry> history = await harness
            .Store.GetJobHistoryAsync(jobId, cancellation)
            .ConfigureAwait(false);
        Check.Equal("Enqueued,Processing", string.Join(',', history.Select(entry => entry.State)), "the history in order");
    }

    private static async Task PurgeJobs_RemovesOldCompletedJobs(JobStoreHarness harness, CancellationToken cancellation)
    {
        DateTime now = harness.UtcNow();
        JobRecord oldSucceeded = NewJob(harness, state: JobState.Succeeded);
        oldSucceeded.CompletedAt = now.AddDays(-2);

        JobRecord recentSucceeded = NewJob(harness, state: JobState.Succeeded);
        recentSucceeded.CompletedAt = now;

        JobRecord enqueued = NewJob(harness, state: JobState.Enqueued);

        await harness.Store.CreateJobAsync(oldSucceeded, cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(recentSucceeded, cancellation).ConfigureAwait(false);
        await harness.Store.CreateJobAsync(enqueued, cancellation).ConfigureAwait(false);

        int purged = await harness
            .Store.PurgeJobsAsync(completedBefore: now.AddDays(-1), failedBefore: now.AddDays(-7), cancellation)
            .ConfigureAwait(false);

        Check.Equal(1, purged, "the number of jobs purged");
        Check.True(
            await harness.Store.GetJobAsync(oldSucceeded.Id, cancellation).ConfigureAwait(false) is null,
            "the old succeeded job is gone"
        );
        Check.True(
            await harness.Store.GetJobAsync(recentSucceeded.Id, cancellation).ConfigureAwait(false) is not null,
            "the recent succeeded job stays"
        );
        Check.True(
            await harness.Store.GetJobAsync(enqueued.Id, cancellation).ConfigureAwait(false) is not null,
            "the enqueued job stays"
        );
    }

    private static async Task PurgeJobs_RemovesDeletedJobs(JobStoreHarness harness, CancellationToken cancellation)
    {
        DateTime now = harness.UtcNow();
        JobRecord deleted = NewJob(harness, state: JobState.Deleted);
        await harness.Store.CreateJobAsync(deleted, cancellation).ConfigureAwait(false);

        int purged = await harness.Store.PurgeJobsAsync(now, now, cancellation).ConfigureAwait(false);
        Check.Equal(1, purged, "the number of jobs purged");
        Check.True(
            await harness.Store.GetJobAsync(deleted.Id, cancellation).ConfigureAwait(false) is null,
            "the deleted job is gone"
        );
    }

    private static async Task PurgeJobsAsync_PurgesCancelledJobsOnTheCompletedSchedule(
        JobStoreHarness harness,
        CancellationToken cancellation
    )
    {
        DateTime now = harness.UtcNow();
        DateTime old = now.AddDays(-30);
        JobRecord job = NewJob(harness, "purge-cancelled", JobState.Cancelled);
        job.CreatedAt = old;
        job.CompletedAt = old;
        await harness.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);

        int purged = await harness.Store.PurgeJobsAsync(now.AddDays(-1), now.AddDays(-1), cancellation).ConfigureAwait(false);

        Check.Equal(1, purged, "the number of jobs purged");
        Check.True(
            await harness.Store.GetJobAsync("purge-cancelled", cancellation).ConfigureAwait(false) is null,
            "the cancelled job is gone"
        );
    }

    private static async Task Fetch_sets_a_new_claim_and_heartbeat(JobStoreHarness harness, CancellationToken cancellation)
    {
        IJobStorage store = harness.Store;
        await store.CreateJobAsync(Job("first", harness.UtcNow()), cancellation).ConfigureAwait(false);
        await store.CreateJobAsync(Job("second", harness.UtcNow() + harness.Resolution), cancellation).ConfigureAwait(false);
        DateTime t = harness.UtcNow();

        JobRecord first = Present(await store.FetchNextJobAsync("server", cancellation).ConfigureAwait(false), "the first job");
        JobRecord second = Present(await store.FetchNextJobAsync("server", cancellation).ConfigureAwait(false), "the second job");

        Check.True(first.ClaimId is not null, "the first fetch sets a claim");
        Check.True(second.ClaimId is not null, "the second fetch sets a claim");
        Check.True(first.ClaimId != second.ClaimId, "the two claims differ");
        foreach (JobRecord fetched in new[] { first, second })
        {
            Check.Equal<DateTime?>(t, fetched.HeartbeatAt, "the fetched heartbeat");
            Check.Equal<DateTime?>(t, fetched.StartedAt, "the fetched start time");
            JobRecord stored = Present(
                await store.GetJobAsync(fetched.Id, cancellation).ConfigureAwait(false),
                "the fetched job"
            );
            Check.Equal(fetched.ClaimId, stored.ClaimId, "the stored claim");
            Check.Equal<DateTime?>(t, stored.HeartbeatAt, "the stored heartbeat");
            Check.Equal<DateTime?>(t, stored.StartedAt, "the stored start time");
        }
    }

    private static async Task An_update_under_a_stale_claim_is_refused(JobStoreHarness harness, CancellationToken cancellation)
    {
        IJobStorage store = harness.Store;
        JobRecord copyA = await EnqueueAndFetchAsync(harness, store, "job", cancellation).ConfigureAwait(false);
        IReadOnlyList<JobRecord> requeued = await store
            .RequeueAbandonedJobsAsync(harness.UtcNow(), cancellation)
            .ConfigureAwait(false);
        Check.Equal("job", Ids(requeued), "the requeued jobs");
        JobRecord copyB = Present(
            await harness.OpenAnother().FetchNextJobAsync("other", cancellation).ConfigureAwait(false),
            "the job fetched again"
        );

        copyA.State = JobState.Succeeded;
        copyA.CompletedAt = harness.UtcNow();
        bool applied = await harness.OpenAnother().UpdateJobAsync(copyA, JobState.Processing, cancellation).ConfigureAwait(false);

        Check.True(!applied, "an update under the first claim is refused");
        JobRecord stored = Present(await store.GetJobAsync("job", cancellation).ConfigureAwait(false), "the job");
        Check.Equal(JobState.Processing, stored.State, "the state after the refused update");
        Check.Equal(copyB.ClaimId, stored.ClaimId, "the stored claim is the second fetch's");
        Check.True(copyA.ClaimId != stored.ClaimId, "the stored claim is not the first fetch's");
    }

    private static async Task An_update_out_of_Processing_clears_the_claim(
        JobStoreHarness harness,
        CancellationToken cancellation
    )
    {
        IJobStorage store = harness.Store;
        JobRecord fetched = await EnqueueAndFetchAsync(harness, store, "job", cancellation).ConfigureAwait(false);
        Check.True(fetched.ClaimId is not null, "the fetch sets a claim");

        fetched.State = JobState.Succeeded;
        fetched.CompletedAt = harness.UtcNow();
        bool applied = await store.UpdateJobAsync(fetched, JobState.Processing, cancellation).ConfigureAwait(false);

        Check.True(applied, "the claim holder's update is applied");
        JobRecord stored = Present(await store.GetJobAsync("job", cancellation).ConfigureAwait(false), "the job");
        Check.Equal(JobState.Succeeded, stored.State, "the stored state");
        Check.True(stored.ClaimId is null, "the stored claim is cleared");
        Check.True(stored.HeartbeatAt is null, "the stored heartbeat is cleared");
        Check.True(fetched.ClaimId is null, "the record's claim is cleared");
        Check.True(fetched.HeartbeatAt is null, "the record's heartbeat is cleared");
    }

    private static async Task An_update_that_stays_Processing_keeps_the_later_heartbeat(
        JobStoreHarness harness,
        CancellationToken cancellation
    )
    {
        IJobStorage store = harness.Store;
        DateTime t = harness.UtcNow();
        JobRecord fetched = await EnqueueAndFetchAsync(harness, store, "job", cancellation).ConfigureAwait(false);
        JobRecord fresh = Present(await store.GetJobAsync("job", cancellation).ConfigureAwait(false), "the job");
        Check.True(
            await store.RenewClaimAsync(fresh, t.AddSeconds(10), cancellation).ConfigureAwait(false),
            "the renewal is applied"
        );

        fetched.CancellationRequestedAt = t;
        bool applied = await store.UpdateJobAsync(fetched, JobState.Processing, cancellation).ConfigureAwait(false);

        Check.True(applied, "the update that stays processing is applied");
        JobRecord stored = Present(await store.GetJobAsync("job", cancellation).ConfigureAwait(false), "the job");
        Check.Equal<DateTime?>(t.AddSeconds(10), stored.HeartbeatAt, "the stored heartbeat");
        Check.Equal<DateTime?>(t, stored.CancellationRequestedAt, "the stored cancellation request");
        Check.Equal(fetched.ClaimId, stored.ClaimId, "the stored claim");
        Check.Equal<DateTime?>(t.AddSeconds(10), fetched.HeartbeatAt, "the record's heartbeat");
    }

    private static async Task Renew_writes_only_the_heartbeat(JobStoreHarness harness, CancellationToken cancellation)
    {
        IJobStorage store = harness.Store;
        DateTime t = harness.UtcNow();
        JobRecord fetched = await EnqueueAndFetchAsync(harness, store, "job", cancellation).ConfigureAwait(false);
        JobRecord fresh = Present(await harness.OpenAnother().GetJobAsync("job", cancellation).ConfigureAwait(false), "the job");
        fresh.CancellationRequestedAt = t;
        Check.True(
            await harness.OpenAnother().UpdateJobAsync(fresh, JobState.Processing, cancellation).ConfigureAwait(false),
            "the other store's update is applied"
        );

        bool renewed = await store.RenewClaimAsync(fetched, t.AddSeconds(5), cancellation).ConfigureAwait(false);

        Check.True(renewed, "the renewal is applied");
        Check.Equal<DateTime?>(t.AddSeconds(5), fetched.HeartbeatAt, "the record's heartbeat");
        JobRecord stored = Present(await store.GetJobAsync("job", cancellation).ConfigureAwait(false), "the job");
        Check.Equal<DateTime?>(t.AddSeconds(5), stored.HeartbeatAt, "the stored heartbeat");
        Check.Equal<DateTime?>(t, stored.CancellationRequestedAt, "the stored cancellation request");
        Check.Equal(JobState.Processing, stored.State, "the stored state");
    }

    private static async Task Renew_returns_false_once_the_claim_is_gone(
        JobStoreHarness harness,
        string change,
        CancellationToken cancellation
    )
    {
        IJobStorage store = harness.Store;
        DateTime t = harness.UtcNow();
        JobRecord fetched = await EnqueueAndFetchAsync(harness, store, "job", cancellation).ConfigureAwait(false);
        IJobStorage other = harness.OpenAnother();
        switch (change)
        {
            case "requeued":
                Check.Equal("job", Ids(await other.RequeueAbandonedJobsAsync(t, cancellation).ConfigureAwait(false)), "requeued");
                break;
            case "requeued and fetched again":
                Check.Equal("job", Ids(await other.RequeueAbandonedJobsAsync(t, cancellation).ConfigureAwait(false)), "requeued");
                Check.True(
                    await other.FetchNextJobAsync("other", cancellation).ConfigureAwait(false) is not null,
                    "the requeued job is fetched again"
                );
                break;
            case "deleted":
                await other.DeleteJobAsync("job", cancellation).ConfigureAwait(false);
                break;
            case "updated to Deleted":
                JobRecord fresh = Present(await other.GetJobAsync("job", cancellation).ConfigureAwait(false), "the job");
                fresh.State = JobState.Deleted;
                Check.True(
                    await other.UpdateJobAsync(fresh, JobState.Processing, cancellation).ConfigureAwait(false),
                    "the update to Deleted is applied"
                );
                break;
            default:
                throw new BehaviourFailedException($"the contract has no row '{change}'");
        }
        string? before = await StoredAsync(store, "job", cancellation).ConfigureAwait(false);

        bool renewed = await store.RenewClaimAsync(fetched, t.AddSeconds(5), cancellation).ConfigureAwait(false);

        Check.True(!renewed, "a renewal under a claim that is gone is refused");
        Check.Equal(
            before,
            await StoredAsync(store, "job", cancellation).ConfigureAwait(false),
            "the stored job after the refused renewal"
        );
    }

    private static async Task Requeue_takes_jobs_at_or_before_the_threshold(
        JobStoreHarness harness,
        CancellationToken cancellation
    )
    {
        IJobStorage store = harness.Store;
        DateTime t = harness.UtcNow();
        JobRecord Processing(string id, DateTime heartbeat)
        {
            JobRecord job = Job(id, t.AddHours(-2), JobState.Processing);
            job.StartedAt = t.AddHours(-1);
            job.ServerName = "server";
            job.CancellationRequestedAt = t.AddMinutes(-30);
            job.ClaimId = "claim-" + id;
            job.HeartbeatAt = heartbeat;
            return job;
        }
        await store.CreateJobAsync(Processing("before", t.AddSeconds(-1)), cancellation).ConfigureAwait(false);
        await store.CreateJobAsync(Processing("at", t), cancellation).ConfigureAwait(false);
        await store.CreateJobAsync(Processing("after", t.AddSeconds(1)), cancellation).ConfigureAwait(false);

        IReadOnlyList<JobRecord> requeued = await store.RequeueAbandonedJobsAsync(t, cancellation).ConfigureAwait(false);

        Check.Equal("at,before", Ids(requeued), "the requeued jobs");
        foreach (string id in new[] { "before", "at" })
        {
            JobRecord stored = Present(await store.GetJobAsync(id, cancellation).ConfigureAwait(false), "a requeued job");
            Check.Equal(JobState.Enqueued, stored.State, "a requeued job's state");
            Check.True(stored.StartedAt is null, "a requeued job has no start time");
            Check.True(stored.ServerName is null, "a requeued job has no server");
            Check.True(stored.CancellationRequestedAt is null, "a requeued job has no cancellation request");
            Check.True(stored.ClaimId is null, "a requeued job has no claim");
            Check.True(stored.HeartbeatAt is null, "a requeued job has no heartbeat");
        }
        JobRecord kept = Present(
            await store.GetJobAsync("after", cancellation).ConfigureAwait(false),
            "the job after the threshold"
        );
        Check.Equal(JobState.Processing, kept.State, "the kept job's state");
        Check.Equal<DateTime?>(t.AddHours(-1), kept.StartedAt, "the kept job's start time");
        Check.Equal("server", kept.ServerName, "the kept job's server");
        Check.Equal<DateTime?>(t.AddMinutes(-30), kept.CancellationRequestedAt, "the kept job's cancellation request");
        Check.Equal("claim-after", kept.ClaimId, "the kept job's claim");
        Check.Equal<DateTime?>(t.AddSeconds(1), kept.HeartbeatAt, "the kept job's heartbeat");
    }

    private static async Task A_renewal_racing_a_requeue_ends_in_one_of_two_states(
        JobStoreHarness harness,
        CancellationToken cancellation
    )
    {
        IJobStorage renewing = harness.Store;
        IJobStorage sweeping = harness.OpenAnother();
        DateTime t = harness.UtcNow();
        for (int repetition = 0; repetition < 200; repetition++)
        {
            string id = "job-" + repetition.ToString(CultureInfo.InvariantCulture);
            JobRecord fetched = await EnqueueAndFetchAsync(harness, renewing, id, cancellation).ConfigureAwait(false);
            using var barrier = new Barrier(2);

            Task<bool> renewal = Task.Run(
                async () =>
                {
                    Check.True(
                        barrier.SignalAndWait(TimeSpan.FromSeconds(10), cancellation),
                        "the renewal starts with the sweep"
                    );
                    return await renewing.RenewClaimAsync(fetched, t.AddHours(2), cancellation).ConfigureAwait(false);
                },
                cancellation
            );
            Task<IReadOnlyList<JobRecord>> requeue = Task.Run(
                async () =>
                {
                    Check.True(
                        barrier.SignalAndWait(TimeSpan.FromSeconds(10), cancellation),
                        "the sweep starts with the renewal"
                    );
                    return await sweeping.RequeueAbandonedJobsAsync(t.AddHours(1), cancellation).ConfigureAwait(false);
                },
                cancellation
            );
            await Task.WhenAll(renewal, requeue).ConfigureAwait(false);

            bool renewed = await renewal.ConfigureAwait(false);
            IReadOnlyList<JobRecord> requeued = await requeue.ConfigureAwait(false);
            JobRecord stored = Present(await sweeping.GetJobAsync(id, cancellation).ConfigureAwait(false), "the raced job");
            if (renewed)
            {
                Check.Equal(JobState.Processing, stored.State, "the state after a renewal that won");
                Check.Equal<DateTime?>(t.AddHours(2), stored.HeartbeatAt, "the heartbeat after a renewal that won");
                Check.Equal("", Ids(requeued), "the jobs requeued after a renewal that won");
            }
            else
            {
                Check.Equal(JobState.Enqueued, stored.State, "the state after a sweep that won");
                Check.Equal(id, Ids(requeued), "the jobs requeued by a sweep that won");
            }
            await renewing.DeleteJobAsync(id, cancellation).ConfigureAwait(false);
        }
    }

    private static async Task TryAdvance_is_refused_when_the_record_moved_or_is_gone(
        JobStoreHarness harness,
        string row,
        CancellationToken cancellation
    )
    {
        IJobStorage store = harness.Store;
        IJobStorage second = harness.OpenAnother();
        RecurringJobRecord due = Recurring(harness, RecurringId, "* * * * *");
        due.NextExecutionAt = Due;
        await store.UpsertRecurringJobAsync(due, cancellation).ConfigureAwait(false);
        RecurringJobRecord stale = Present(
            await store.GetRecurringJobAsync(RecurringId, cancellation).ConfigureAwait(false),
            "the recurring job"
        );
        DateTime moved = Due.AddMinutes(5);
        switch (row)
        {
            case "moved":
                RecurringJobRecord other = Present(
                    await second.GetRecurringJobAsync(RecurringId, cancellation).ConfigureAwait(false),
                    "the recurring job in the second store"
                );
                other.NextExecutionAt = moved;
                await second.UpsertRecurringJobAsync(other, cancellation).ConfigureAwait(false);
                break;
            case "gone":
                await second.DeleteRecurringJobAsync(RecurringId, cancellation).ConfigureAwait(false);
                break;
            default:
                throw new BehaviourFailedException($"the contract has no row '{row}'");
        }

        stale.NextExecutionAt = Due.AddMinutes(1);
        stale.LastJobId = "stale";

        Check.True(
            !await store.TryAdvanceRecurringJobAsync(stale, Due, cancellation).ConfigureAwait(false),
            "an advance from a next execution that is no longer stored is refused"
        );

        RecurringJobRecord? stored = await store.GetRecurringJobAsync(RecurringId, cancellation).ConfigureAwait(false);
        if (row == "gone")
        {
            Check.True(stored is null, "a refused advance does not bring the recurring job back");
            return;
        }

        RecurringJobRecord kept = Present(stored, "the moved recurring job");
        Check.Equal<DateTime?>(moved, kept.NextExecutionAt, "the next execution after the refused advance");
        Check.True(kept.LastJobId is null, "a refused advance writes no last job");

        Check.True(
            await store.TryAdvanceRecurringJobAsync(stale, moved, cancellation).ConfigureAwait(false),
            "an advance from the stored next execution is applied"
        );
        RecurringJobRecord advanced = Present(
            await store.GetRecurringJobAsync(RecurringId, cancellation).ConfigureAwait(false),
            "the advanced recurring job"
        );
        Check.Equal<DateTime?>(Due.AddMinutes(1), advanced.NextExecutionAt, "the next execution after the advance");
        Check.Equal("stale", advanced.LastJobId, "the last job after the advance");
    }

    private static JobRecord NewJob(JobStoreHarness harness, string? id = null, JobState state = JobState.Enqueued) =>
        Job(id ?? Guid.NewGuid().ToString("N"), harness.UtcNow(), state);

    private static JobRecord Job(string id, DateTime createdAt, JobState state = JobState.Enqueued) =>
        new()
        {
            Id = id,
            JobTypeName = "TestJob, TestAssembly",
            State = state,
            CreatedAt = createdAt,
            MaxRetries = 3,
        };

    private static RecurringJobRecord Recurring(JobStoreHarness harness, string id, string cron) =>
        new()
        {
            Id = id,
            JobTypeName = "TestJob",
            CronExpression = cron,
            CreatedAt = harness.UtcNow(),
        };

    private static async Task<JobRecord> EnqueueAndFetchAsync(
        JobStoreHarness harness,
        IJobStorage store,
        string id,
        CancellationToken cancellation
    )
    {
        await store.CreateJobAsync(Job(id, harness.UtcNow()), cancellation).ConfigureAwait(false);
        JobRecord fetched = Present(
            await store.FetchNextJobAsync("server", cancellation).ConfigureAwait(false),
            "the enqueued job"
        );
        Check.Equal(id, fetched.Id, "the fetched id");
        return fetched;
    }

    // Every column of the stored job as text, or null when the store has no such job.
    private static async Task<string?> StoredAsync(IJobStorage store, string id, CancellationToken cancellation) =>
        await store.GetJobAsync(id, cancellation).ConfigureAwait(false) is { } job ? Describe(job) : null;

    private static string Ids(IEnumerable<JobRecord> jobs) =>
        string.Join(',', jobs.Select(job => job.Id).Order(StringComparer.Ordinal));

    private static T Present<T>(T? value, string what)
        where T : class => value ?? throw new BehaviourFailedException($"{what} is not in the store");
}
