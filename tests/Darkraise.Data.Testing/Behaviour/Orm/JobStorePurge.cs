#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Data;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;
using static Darkraise.Data.Testing.Jobs.JobStoreChecks;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The database job store's purge (job storage spec §3.5, A11 and A31): batches of 1,000 jobs, each one transaction of
// two deletes, and the store behind the storage interface.
public static class JobStorePurge
{
    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    // The failed threshold is the later one, so a job completed between the two is purged only when it failed.
    internal static readonly DateTime CompletedBefore = Now.AddDays(-1);
    internal static readonly DateTime FailedBefore = Now.AddHours(-1);

    public static async Task Jobs_a_purge_deletes_jobs_with_their_history(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await SeedOldAsync(scope, 2500, cancellation).ConfigureAwait(false);
        JobRecord[] purgeable =
        [
            Completed("failed-old", JobState.Failed, Now.AddDays(-2)),
            Completed("failed-between", JobState.Failed, Now.AddHours(-2)),
            Completed("deleted", JobState.Deleted, null),
            Completed("cancelled", JobState.Cancelled, Now.AddDays(-2)),
        ];
        // The first is completed at the threshold itself, which the purge leaves.
        JobRecord[] newer =
        [
            Completed("at-threshold", JobState.Succeeded, CompletedBefore),
            Completed("between", JobState.Succeeded, Now.AddHours(-2)),
            Completed("fresh", JobState.Succeeded, Now),
        ];
        JobRecord removed = Completed("removed", JobState.Succeeded, Now.AddDays(-2));
        foreach (JobRecord job in (JobRecord[])[.. purgeable, .. newer, removed])
        {
            await scope.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);
            await scope.Store.AddHistoryEntryAsync(job.Id, Entry(), cancellation).ConfigureAwait(false);
        }
        await scope.Store.DeleteJobAsync("removed", cancellation).ConfigureAwait(false);
        Check.Equal(2507L, await CountAsync(scope, "Jobs", cancellation).ConfigureAwait(false), "the jobs before the purge");
        Check.Equal(2508L, await CountAsync(scope, "JobHistory", cancellation).ConfigureAwait(false), "the history before");

        int logged = scope.StoreLog.Count;
        // A threshold of unspecified kind is taken as UTC, as the store takes every time.
        int purged = await scope
            .Store.PurgeJobsAsync(
                DateTime.SpecifyKind(CompletedBefore, DateTimeKind.Unspecified),
                DateTime.SpecifyKind(FailedBefore, DateTimeKind.Unspecified),
                cancellation
            )
            .ConfigureAwait(false);

        Check.Equal(2504, purged, "the jobs the purge returned");
        Check.Equal("", Logged(scope, logged), "the lines the store logged");
        Check.Equal(3L, await CountAsync(scope, "Jobs", cancellation).ConfigureAwait(false), "the jobs after the purge");
        Check.Equal(4L, await CountAsync(scope, "JobHistory", cancellation).ConfigureAwait(false), "the history after");
        foreach (JobRecord job in newer)
        {
            JobRecord? row = await scope.Store.GetJobAsync(job.Id, cancellation).ConfigureAwait(false);
            Check.True(row is not null, $"{job.Id}: the newer job is kept");
            Check.Equal(Describe(job), Describe(row!), $"{job.Id}: the row");
            Check.Equal(1, await HistoryAsync(scope, job.Id, cancellation).ConfigureAwait(false), $"{job.Id}: its history");
        }
        Check.Equal(
            1,
            await HistoryAsync(scope, "removed", cancellation).ConfigureAwait(false),
            "the history of the job removed with DeleteJobAsync"
        );
    }

    public static async Task Jobs_a_job_that_left_the_predicate_keeps_its_row_and_history(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        JobRecord leaving = Completed("leaving", JobState.Succeeded, Now.AddDays(-2));
        await scope.Store.CreateJobAsync(leaving, cancellation).ConfigureAwait(false);
        await scope.Store.AddHistoryEntryAsync("leaving", Entry(), cancellation).ConfigureAwait(false);
        int sent = scope.CommandTexts.Count;
        int logged = scope.StoreLog.Count;

        DatabaseConnection holder = await scope.Server.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            DatabaseConnection watcher = await scope.Server.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (watcher.ConfigureAwait(false))
            {
                Task<int>? purge = null;
                int purged;
                try
                {
                    DatabaseTransaction holding = await holder
                        .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                        .ConfigureAwait(false);
                    await using (holding.ConfigureAwait(false))
                    {
                        string waiting = await LockWaitersQueryAsync(scope, holder, cancellation).ConfigureAwait(false);
                        long locked = await LockRowAsync(scope, holder, "Jobs", "leaving", cancellation).ConfigureAwait(false);
                        Check.Equal(1L, locked, "the rows the other session locked");

                        // The purge reads the job as purgeable, and its delete waits on the row.
                        purge = scope.Store.PurgeJobsAsync(CompletedBefore, FailedBefore, cancellation);
                        var waited = Stopwatch.StartNew();
                        bool blocked = false;
                        while (!blocked && !purge.IsCompleted && waited.Elapsed < TimeSpan.FromSeconds(30))
                        {
                            blocked = await ScalarAsync(watcher, waiting, cancellation).ConfigureAwait(false) == 1;
                            if (!blocked)
                                await Task.Delay(20, cancellation).ConfigureAwait(false);
                        }
                        Check.True(blocked, "the purge's delete waits on the row the other session locked");

                        // What a requeue by hand does: the job is enqueued again while the purge waits.
                        await holder
                            .CreateCommand(
                                scope.Q(
                                    string.Create(
                                        CultureInfo.InvariantCulture,
                                        $"UPDATE \"Jobs\" SET \"State\" = {(int)JobState.Enqueued} WHERE \"Id\" = 'leaving'"
                                    )
                                )
                            )
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                        await holding.CommitAsync(cancellation).ConfigureAwait(false);
                    }
                    purged = await purge.ConfigureAwait(false);
                }
                catch
                {
                    // The other session's transaction is disposed by now, so the lock is released and the purge ends.
                    if (purge is not null)
                        await ((Task)purge).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    throw;
                }

                Check.Equal(0, purged, "the jobs the purge returned");
                // One batch, and no second read after a batch that deleted no job.
                Check.Equal("R[JH]", Commands(scope, sent), "the commands of the purge");
                Check.Equal("", Logged(scope, logged), "the lines the store logged");
                JobRecord? row = await scope.Store.GetJobAsync("leaving", cancellation).ConfigureAwait(false);
                Check.True(row is not null, "the job that left the predicate is kept");
                leaving.State = JobState.Enqueued;
                Check.Equal(Describe(leaving), Describe(row!), "the row, as created but for its state");
                Check.Equal(1, await HistoryAsync(scope, "leaving", cancellation).ConfigureAwait(false), "its history");
            }
        }
    }

    public static async Task Jobs_the_store_is_a_job_storage(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        IJobStorage storage = scope.Store;
        JobRecord[] held = [Claimed("held-a"), Claimed("held-b"), Claimed("silent-a"), Claimed("silent-b")];
        foreach (JobRecord job in held)
            await scope.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);
        RecurringJobRecord[] nightly = [Recurring("nightly-a", Now), Recurring("nightly-b", Now)];
        foreach (RecurringJobRecord recurring in nightly)
            await scope.Store.UpsertRecurringJobAsync(recurring, cancellation).ConfigureAwait(false);

        // The interface's default renewal returns true and writes nothing.
        bool renewed = false;
        string renewal = await SentAsync(
                scope,
                async () => renewed = await storage.RenewClaimAsync(held[0], Now, cancellation).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        Check.True(renewed, "a renewal through the interface is applied");
        Check.Equal(Ticks(Now), Ticks(held[0].HeartbeatAt), "the heartbeat on the record");
        JobRecord? stored = await scope.Store.GetJobAsync("held-a", cancellation).ConfigureAwait(false);
        Check.Equal(Ticks(Now), Ticks(stored?.HeartbeatAt), "the stored heartbeat");
        string ownRenewal = await SentAsync(scope, () => scope.Store.RenewClaimAsync(held[1], Now, cancellation))
            .ConfigureAwait(false);
        Check.True(ownRenewal.StartsWith("UPDATE ", StringComparison.Ordinal), "the store's renewal is one update");
        Check.Equal(ownRenewal, renewal, "the commands of a renewal through the interface");

        // The interface's default advance stores the record whatever the expectation.
        bool advanced = true;
        string advance = await SentAsync(
                scope,
                async () =>
                    advanced = await storage
                        .TryAdvanceRecurringJobAsync(Recurring("nightly-a", Now.AddDays(1)), Now.AddHours(-1), cancellation)
                        .ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        Check.True(!advanced, "an advance through the interface under a stale expectation is refused");
        RecurringJobRecord? kept = await scope.Store.GetRecurringJobAsync("nightly-a", cancellation).ConfigureAwait(false);
        Check.Equal(Ticks(Now), Ticks(kept?.NextExecutionAt), "the next execution time a refused advance leaves");
        string ownAdvance = await SentAsync(
                scope,
                () =>
                    scope.Store.TryAdvanceRecurringJobAsync(
                        Recurring("nightly-b", Now.AddDays(1)),
                        Now.AddHours(-1),
                        cancellation
                    )
            )
            .ConfigureAwait(false);
        Check.True(ownAdvance.StartsWith("UPDATE ", StringComparison.Ordinal), "the store's advance is one update");
        Check.Equal(ownAdvance, advance, "the commands of an advance through the interface");

        // The interface's default requeue reads every processing job and stores each through UpdateJobAsync. The
        // two renewed jobs stay: their heartbeat is past the threshold.
        IReadOnlyList<JobRecord> requeued = [];
        string requeue = await SentAsync(
                scope,
                async () =>
                    requeued = await storage.RequeueAbandonedJobsAsync(Now.AddMinutes(-30), cancellation).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        Check.Equal("silent-a, silent-b", string.Join(", ", requeued.Select(job => job.Id)), "the jobs requeued");
        foreach (JobRecord job in (JobRecord[])[Claimed("silent-c"), Claimed("silent-d")])
            await scope.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);
        int before = scope.CommandTexts.Count;
        string ownRequeue = await SentAsync(scope, () => scope.Store.RequeueAbandonedJobsAsync(Now.AddMinutes(-30), cancellation))
            .ConfigureAwait(false);
        Check.Equal("RCC", Shape(scope, before), "the store's requeue of two jobs");
        Check.Equal(ownRequeue, requeue, "the commands of a requeue through the interface");
    }

    // The commands a store sent from index `from` on: R for a read, [ and ] for a transaction's BEGIN and COMMIT, J
    // and H for a delete of jobs and of history, ? for anything else.
    internal static string Commands(JobStoreScope scope, int from) =>
        string.Concat(
            scope
                .CommandTexts.Skip(from)
                .Select(text =>
                    text == "BEGIN" ? "["
                    : text == "COMMIT" ? "]"
                    : text.StartsWith("SELECT ", StringComparison.Ordinal) ? "R"
                    : text.Contains(DeleteFrom(scope, "Jobs"), StringComparison.Ordinal) ? "J"
                    : text.Contains(DeleteFrom(scope, "JobHistory"), StringComparison.Ordinal) ? "H"
                    : "?"
                )
        );

    private static string DeleteFrom(JobStoreScope scope, string table) =>
        scope.Server.By($"DELETE FROM \"{table}\"", $"DELETE FROM `{table}`", $"DELETE [t0] FROM [{table}]");

    // The command texts a call sent, one per line.
    private static async Task<string> SentAsync(JobStoreScope scope, Func<Task> call)
    {
        int from = scope.CommandTexts.Count;
        await call().ConfigureAwait(false);
        return string.Join('\n', scope.CommandTexts.Skip(from));
    }

    internal static async Task<long> CountAsync(JobStoreScope scope, string table, CancellationToken cancellation)
    {
        DatabaseConnection connection = await scope.Server.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            return await ScalarAsync(connection, scope.Q($"SELECT count(*) FROM \"{table}\""), cancellation)
                .ConfigureAwait(false);
    }

    private static async Task<int> HistoryAsync(JobStoreScope scope, string jobId, CancellationToken cancellation) =>
        (await scope.Store.GetJobHistoryAsync(jobId, cancellation).ConfigureAwait(false)).Count;

    // Succeeded jobs completed before the threshold, a second apart, each with one history entry.
    internal static async Task SeedOldAsync(JobStoreScope scope, int count, CancellationToken cancellation)
    {
        string threshold = CompletedBefore.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        int succeeded = (int)JobState.Succeeded;
        // MySQL has no generate_series: the numbers 1 to 10,000 are four digits' cross join.
        const string digit =
            "(SELECT 0 AS d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 "
            + "UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9)";
        await scope
            .Server.ExecuteAsync(
                scope.Server.Ddl(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"INSERT INTO \"Jobs\" (\"Id\", \"JobTypeName\", \"State\", \"CreatedAt\", \"RetryCount\", "
                            + $"\"MaxRetries\", \"CompletedAt\") SELECT 'old-' || lpad(i::text, 4, '0'), 'Sample', "
                            + $"{succeeded}, TIMESTAMPTZ '{threshold}+00' - interval '1 day', 0, 3, "
                            + $"TIMESTAMPTZ '{threshold}+00' - i * interval '1 second' FROM generate_series(1, {count}) AS i"
                    ),
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"INSERT INTO `Jobs` (`Id`, `JobTypeName`, `State`, `CreatedAt`, `RetryCount`, `MaxRetries`, "
                            + $"`CompletedAt`) SELECT CONCAT('old-', LPAD(i, 4, '0')), 'Sample', {succeeded}, "
                            + $"TIMESTAMP '{threshold}' - INTERVAL 1 DAY, 0, 3, TIMESTAMP '{threshold}' - INTERVAL i SECOND "
                            + $"FROM (SELECT a.d + 10 * b.d + 100 * c.d + 1000 * e.d + 1 AS i FROM {digit} AS a, {digit} AS b, "
                            + $"{digit} AS c, {digit} AS e) AS n WHERE i <= {count}"
                    ),
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"INSERT INTO [Jobs] ([Id], [JobTypeName], [State], [CreatedAt], [RetryCount], [MaxRetries], [CompletedAt]) "
                            + $"SELECT CONCAT('old-', FORMAT(value, '0000')), 'Sample', {succeeded}, "
                            + $"DATEADD(day, -1, CAST('{threshold}' AS datetime2)), 0, 3, "
                            + $"DATEADD(second, -value, CAST('{threshold}' AS datetime2)) FROM GENERATE_SERIES(1, {count})"
                    )
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .Server.ExecuteAsync(
                scope.Q(
                    "INSERT INTO \"JobHistory\" (\"JobId\", \"State\", \"Timestamp\") "
                        + "SELECT \"Id\", \"State\", \"CompletedAt\" FROM \"Jobs\" WHERE \"Id\" LIKE 'old-%'"
                ),
                cancellation
            )
            .ConfigureAwait(false);
    }

    private static JobHistoryEntry Entry() => new() { State = JobState.Succeeded, Timestamp = Now };

    private static JobRecord Completed(string id, JobState state, DateTime? completedAt)
    {
        JobRecord job = Job(id, state);
        job.CompletedAt = completedAt;
        return job;
    }

    // A job a worker holds, silent for an hour.
    private static JobRecord Claimed(string id)
    {
        JobRecord job = Job(id, JobState.Processing);
        job.StartedAt = Now.AddHours(-2);
        job.ServerName = "server-a";
        job.ClaimId = "claim-" + id;
        job.HeartbeatAt = Now.AddHours(-1);
        return job;
    }

    private static JobRecord Job(string id, JobState state) =>
        new()
        {
            Id = id,
            JobTypeName = "Sample",
            ArgsTypeName = "SampleArgs",
            SerializedArgs = "{\"n\":1}",
            State = state,
            CreatedAt = Now.AddDays(-3),
            RetryCount = 1,
            MaxRetries = 3,
        };

    private static RecurringJobRecord Recurring(string id, DateTime nextExecutionAt) =>
        new()
        {
            Id = id,
            JobTypeName = "Sample",
            CronExpression = "0 0 * * *",
            CreatedAt = Now.AddDays(-3),
            NextExecutionAt = nextExecutionAt,
        };
}
#endif
