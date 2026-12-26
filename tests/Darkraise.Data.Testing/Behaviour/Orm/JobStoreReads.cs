#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The database job store's reads, its history and its recurring jobs (job storage spec §3.5): the orders and the
// predicates are the file store's, with the id as the last order key.
public static class JobStoreReads
{
    private const string UpsertGaveUp =
        "The recurring job could not be stored: other writers inserted and deleted its row on three attempts.";

    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    public static async Task Jobs_state_pages_are_newest_first_with_id_as_the_tie_break(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        (string Id, int Seconds)[] jobs = [("c", 1), ("a", 0), ("e", 3), ("b", 1), ("d", 2)];
        foreach ((string id, int seconds) in jobs)
        {
            await scope
                .Store.CreateJobAsync(Job(id, JobState.Enqueued, Now.AddSeconds(seconds)), cancellation)
                .ConfigureAwait(false);
        }
        await scope
            .Store.CreateJobAsync(Job("other-state", JobState.Scheduled, Now.AddSeconds(9)), cancellation)
            .ConfigureAwait(false);

        Check.Equal(
            "e, d, c, b, a",
            Ids(await scope.Store.GetJobsByStateAsync(JobState.Enqueued, 0, 10, cancellation).ConfigureAwait(false)),
            "the enqueued jobs, newest first"
        );
        Check.Equal(
            "c, b",
            Ids(await scope.Store.GetJobsByStateAsync(JobState.Enqueued, 2, 2, cancellation).ConfigureAwait(false)),
            "the third and the fourth"
        );
        Check.Equal(
            "e, d, c, b, a",
            Ids(await scope.Store.GetJobsByStateAsync(JobState.Enqueued, -1, 10, cancellation).ConfigureAwait(false)),
            "a negative skip"
        );

        int texts = scope.CommandTexts.Count;
        Check.Equal(
            0,
            (await scope.Store.GetJobsByStateAsync(JobState.Enqueued, 0, 0, cancellation).ConfigureAwait(false)).Count,
            "a take of zero"
        );
        Check.Equal(
            0,
            (await scope.Store.GetJobsByStateAsync(JobState.Enqueued, 0, -3, cancellation).ConfigureAwait(false)).Count,
            "a negative take"
        );
        Check.Equal(texts, scope.CommandTexts.Count, "the commands sent for a take of zero or less");
    }

    public static async Task Jobs_history_is_returned_in_insertion_order(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        JobHistoryEntry[] entries =
        [
            new()
            {
                State = JobState.Enqueued,
                Timestamp = Now.AddMinutes(3),
                ServerName = "one",
            },
            new()
            {
                State = JobState.Processing,
                Timestamp = Now.AddMinutes(2),
                Reason = "bad\uD800reason",
            },
            new()
            {
                State = JobState.Succeeded,
                Timestamp = Now.AddMinutes(1),
                Duration = TimeSpan.FromMilliseconds(1500),
            },
        ];
        foreach (JobHistoryEntry entry in entries)
            await scope.Store.AddHistoryEntryAsync("job", entry, cancellation).ConfigureAwait(false);
        await scope
            .Store.AddHistoryEntryAsync("neighbour", new() { State = JobState.Deleted, Timestamp = Now }, cancellation)
            .ConfigureAwait(false);

        IReadOnlyList<JobHistoryEntry> history = await scope.Store.GetJobHistoryAsync("job", cancellation).ConfigureAwait(false);
        Check.Equal(
            "Enqueued, Processing, Succeeded",
            string.Join(", ", history.Select(entry => entry.State)),
            "the history in the order it was added"
        );
        Check.Equal(Now.AddMinutes(3), history[0].Timestamp, "the first entry's time");
        Check.Equal(DateTimeKind.Utc, history[0].Timestamp.Kind, "the kind of a history time");
        Check.Equal("one", history[0].ServerName, "the first entry's server");
        Check.Equal("bad�reason", history[1].Reason, "the reason read back");
        Check.Equal(TimeSpan.FromMilliseconds(1500), history[2].Duration, "the duration read back");
        Check.Equal("bad\uD800reason", entries[1].Reason, "the entry the caller passed keeps its text");
        Check.Equal(
            1,
            scope.StoreLog.Count(line => line == ("Debug", "Replaced 1 characters that PostgreSQL text cannot store")),
            "the replaced-characters log lines"
        );
        Check.Equal(
            0,
            (await scope.Store.GetJobHistoryAsync("another", cancellation).ConfigureAwait(false)).Count,
            "the history of a job with none"
        );

        int texts = scope.CommandTexts.Count;
        await Check
            .ThrowsAsync<ArgumentNullException>(
                () => scope.Store.AddHistoryEntryAsync(null!, entries[0], cancellation),
                "a null id to add history to"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentNullException>(
                () => scope.Store.AddHistoryEntryAsync("job", null!, cancellation),
                "a null entry"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentNullException>(
                () => scope.Store.GetJobHistoryAsync(null!, cancellation),
                "a null id to read history of"
            )
            .ConfigureAwait(false);
        Check.Equal(texts, scope.CommandTexts.Count, "the commands sent for null arguments");
    }

    public static async Task Jobs_due_retry_and_continuation_reads_follow_the_file_stores_predicates(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);

        // Stored times keep microseconds: s2 and s3 are stored as Now, and a threshold a few ticks later is compared
        // as Now too.
        await CreateAsync(scope, Scheduled("s4", Now.AddMinutes(1)), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Scheduled("s3", Now.AddTicks(7)), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Scheduled("s2", Now.AddTicks(7)), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Scheduled("s1", Now.AddMinutes(-1)), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Job("s0", JobState.Scheduled, Now), cancellation).ConfigureAwait(false);

        await CreateAsync(scope, Failed("f4", null, 0), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Failed("f3", Now.AddMinutes(1), 1), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Failed("f2", Now.AddMinutes(-1), 3), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Failed("f1", Now.AddMinutes(-1), 1), cancellation).ConfigureAwait(false);

        await CreateAsync(scope, Child("c3", "p", JobState.AwaitingParent), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Child("c1", "p", JobState.AwaitingParent), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Child("c4", "p", JobState.Enqueued), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Child("c2", "p", JobState.AwaitingParent), cancellation).ConfigureAwait(false);
        await CreateAsync(scope, Child("c5", "q", JobState.AwaitingParent), cancellation).ConfigureAwait(false);

        DateTime now = Now.AddTicks(5);
        Check.Equal(
            "s1, s2, s3",
            Ids(await scope.Store.GetDueScheduledJobsAsync(now, cancellation).ConfigureAwait(false)),
            "the due scheduled jobs"
        );
        Check.Equal(
            "f1",
            Ids(await scope.Store.GetJobsReadyForRetryAsync(now, cancellation).ConfigureAwait(false)),
            "the jobs ready for a retry"
        );
        Check.Equal(
            "c1, c2, c3",
            Ids(await scope.Store.GetContinuationsAsync("p", cancellation).ConfigureAwait(false)),
            "the continuations of p"
        );
        Check.Equal(
            "",
            Ids(await scope.Store.GetContinuationsAsync("none", cancellation).ConfigureAwait(false)),
            "the continuations of a job with none"
        );
        await Check
            .ThrowsAsync<ArgumentNullException>(() => scope.Store.GetContinuationsAsync(null!, cancellation), "a null parent id")
            .ConfigureAwait(false);
    }

    public static async Task Jobs_statistics_count_each_state_and_the_recurring_jobs(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        JobStatistics empty = await scope.Store.GetStatisticsAsync(cancellation).ConfigureAwait(false);
        Check.Equal("0, 0, 0, 0, 0, 0, 0, 0, 0", Counts(empty), "the statistics of an empty store");

        (string Id, JobState State)[] jobs =
        [
            ("e1", JobState.Enqueued),
            ("e2", JobState.Enqueued),
            ("s1", JobState.Scheduled),
            ("f1", JobState.Failed),
            ("x1", JobState.Cancelled),
        ];
        foreach ((string id, JobState state) in jobs)
            await CreateAsync(scope, Job(id, state, Now), cancellation).ConfigureAwait(false);
        foreach (string id in (string[])["r1", "r2", "r3"])
            await scope.Store.UpsertRecurringJobAsync(Recurring(id, "Sample", "0 * * * *"), cancellation).ConfigureAwait(false);

        JobStatistics statistics = await scope.Store.GetStatisticsAsync(cancellation).ConfigureAwait(false);
        // Enqueued, Processing, Scheduled, Succeeded, Failed, Deleted, AwaitingParent, Cancelled, Recurring.
        Check.Equal("2, 0, 1, 0, 1, 0, 0, 1, 3", Counts(statistics), "the statistics");
    }

    public static async Task Jobs_a_concurrent_upsert_of_a_new_id_stores_one_row(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        RecurringJobRecord[] records = [.. Enumerable.Range(0, 16).Select(i => Recurring("nightly", $"Type{i}", $"{i} 0 * * *"))];
        await Task.WhenAll(records.Select(record => scope.Store.UpsertRecurringJobAsync(record, cancellation)))
            .ConfigureAwait(false);

        IReadOnlyList<RecurringJobRecord> all = await scope.Store.GetAllRecurringJobsAsync(cancellation).ConfigureAwait(false);
        Check.Equal(1, all.Count, "the rows of sixteen concurrent upserts of one id");
        Check.True(
            records.Any(record => record.JobTypeName == all[0].JobTypeName && record.CronExpression == all[0].CronExpression),
            "the stored row is one of the records"
        );
        Check.Equal(Now, all[0].CreatedAt, "the time read back");
        Check.Equal(DateTimeKind.Utc, all[0].CreatedAt.Kind, "the kind of a recurring job's time");

        RecurringJobRecord changed = Recurring("nightly", "Changed", "5 5 * * *");
        changed.LastJobId = "last";
        changed.LastJobState = JobState.Succeeded;
        changed.NextExecutionAt = Now.AddHours(1);
        await scope.Store.UpsertRecurringJobAsync(changed, cancellation).ConfigureAwait(false);
        await scope.Store.UpsertRecurringJobAsync(Recurring("hourly", "Sample", "0 * * * *"), cancellation).ConfigureAwait(false);

        RecurringJobRecord? read = await scope.Store.GetRecurringJobAsync("nightly", cancellation).ConfigureAwait(false);
        Check.True(read is not null, "the upserted recurring job is read");
        Check.Equal(
            "Changed|5 5 * * *|last|Succeeded",
            $"{read!.JobTypeName}|{read.CronExpression}|{read.LastJobId}|{read.LastJobState}",
            "the second upsert's values"
        );
        Check.Equal(Now.AddHours(1), read.NextExecutionAt, "the next execution read back");
        Check.Equal(
            "hourly, nightly",
            string.Join(", ", (await scope.Store.GetAllRecurringJobsAsync(cancellation).ConfigureAwait(false)).Select(r => r.Id)),
            "every recurring job, by id"
        );

        await scope.Store.DeleteRecurringJobAsync("nightly", cancellation).ConfigureAwait(false);
        await scope.Store.DeleteRecurringJobAsync("nightly", cancellation).ConfigureAwait(false);
        Check.True(
            await scope.Store.GetRecurringJobAsync("nightly", cancellation).ConfigureAwait(false) is null,
            "a deleted recurring job is read as null"
        );

        int texts = scope.CommandTexts.Count;
        await Check
            .ThrowsAsync<ArgumentNullException>(
                () => scope.Store.UpsertRecurringJobAsync(null!, cancellation),
                "a null recurring job"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentNullException>(() => scope.Store.GetRecurringJobAsync(null!, cancellation), "a null id to read")
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentNullException>(
                () => scope.Store.DeleteRecurringJobAsync(null!, cancellation),
                "a null id to delete"
            )
            .ConfigureAwait(false);
        Check.Equal(texts, scope.CommandTexts.Count, "the commands sent for null arguments");
    }

    public static async Task Jobs_an_upsert_gives_up_after_three_rounds(DatabaseServer server, CancellationToken cancellation)
    {
        await using var schema = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(schema, cancellation).ConfigureAwait(false);
        string home = scope.Home;
        // Every insert meets the duplicate key's error while no row exists: what a store sees when other writers
        // insert and delete the row between its update and its insert.
        await schema
            .ExecuteAsync(
                schema.Ddl(
                    $"CREATE FUNCTION {home}.drt_refuse_insert() RETURNS trigger LANGUAGE plpgsql AS "
                        + "'BEGIN RAISE EXCEPTION ''refused'' USING ERRCODE = ''23505''; END'",
                    "CREATE TRIGGER drt_refuse BEFORE INSERT ON `RecurringJobs` FOR EACH ROW "
                        + "SIGNAL SQLSTATE '23000' SET MYSQL_ERRNO = 1062, MESSAGE_TEXT = 'refused'",
                    "CREATE TRIGGER drt_refuse ON [RecurringJobs] INSTEAD OF INSERT AS "
                        + "INSERT INTO [RecurringJobs] SELECT * FROM inserted UNION ALL SELECT * FROM inserted"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        if (schema.By(postgres: true, mysql: false, sqlserver: false))
        {
            await schema
                .ExecuteAsync(
                    $"CREATE TRIGGER drt_refuse BEFORE INSERT ON {home}.\"RecurringJobs\" "
                        + $"FOR EACH ROW EXECUTE FUNCTION {home}.drt_refuse_insert()",
                    cancellation
                )
                .ConfigureAwait(false);
        }

        InvalidOperationException gaveUp = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => scope.Store.UpsertRecurringJobAsync(Recurring("nightly", "Sample", "0 0 * * *"), cancellation),
                "an upsert whose insert is refused every time"
            )
            .ConfigureAwait(false);
        Check.Equal(UpsertGaveUp, gaveUp.Message, "the message of an upsert that gave up");
        Check.Equal(
            3,
            scope.CommandTexts.Count(text => text.StartsWith("INSERT", StringComparison.Ordinal)),
            "the inserts of an upsert that gave up"
        );
        Check.Equal(
            3,
            scope.CommandTexts.Count(text => text.StartsWith("UPDATE", StringComparison.Ordinal)),
            "the updates of an upsert that gave up"
        );
        Check.Equal(
            0,
            (await scope.Store.GetAllRecurringJobsAsync(cancellation).ConfigureAwait(false)).Count,
            "the rows after an upsert that gave up"
        );
    }

    private static Task CreateAsync(JobStoreScope scope, JobRecord job, CancellationToken cancellation) =>
        scope.Store.CreateJobAsync(job, cancellation);

    private static JobRecord Job(string id, JobState state, DateTime createdAt) =>
        new()
        {
            Id = id,
            JobTypeName = "Sample",
            State = state,
            CreatedAt = createdAt,
            MaxRetries = 3,
        };

    private static JobRecord Scheduled(string id, DateTime scheduledAt)
    {
        JobRecord job = Job(id, JobState.Scheduled, Now);
        job.ScheduledAt = scheduledAt;
        return job;
    }

    private static JobRecord Failed(string id, DateTime? nextRetryAt, int retryCount)
    {
        JobRecord job = Job(id, JobState.Failed, Now);
        job.NextRetryAt = nextRetryAt;
        job.RetryCount = retryCount;
        return job;
    }

    private static JobRecord Child(string id, string parent, JobState state)
    {
        JobRecord job = Job(id, state, Now);
        job.ParentJobId = parent;
        return job;
    }

    private static RecurringJobRecord Recurring(string id, string jobTypeName, string cron) =>
        new()
        {
            Id = id,
            JobTypeName = jobTypeName,
            CronExpression = cron,
            CreatedAt = Now,
        };

    private static string Ids(IReadOnlyList<JobRecord> jobs) => string.Join(", ", jobs.Select(job => job.Id));

    private static string Counts(JobStatistics s) =>
        string.Join(
            ", ",
            (long[])
                [
                    s.Enqueued,
                    s.Processing,
                    s.Scheduled,
                    s.Succeeded,
                    s.Failed,
                    s.Deleted,
                    s.AwaitingParent,
                    s.Cancelled,
                    s.Recurring,
                ]
        );
}
#endif
