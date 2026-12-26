#pragma warning disable CA1002, CA1812, CA1819, CA1859, CA2000, CA2227, CA1822, CA1707, CA1062, CA1716, CA1725, CA1720, CA1034, CA1724, CA1050, CA2201, CA1861, CA1305, CA1310, CA1307, CA1308, CA1303, CA1852, CA1515, CA1031, CA2007, CA1848
using System.Collections.Concurrent;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;
using Darkraise.Jobs.Storage.Database;
using Darkraise.Logging;
using Xunit;

namespace Darkraise.Tests.Data;

// Acceptance tests of docs/dforge/specs/2026-12-08-data-job-storage-design.md, written from its Acceptance section.
// Server tests run once per announced PostgreSQL server (RqDb), each in a throwaway database.

internal static class Js
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static readonly DateTime Base = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    public static DatabaseJobStorage Store(
        RqDb db,
        RqLog? log = null,
        string prefix = "",
        string? schema = null,
        bool auto = false,
        bool retry = false
    )
    {
        DbContextOptionsBuilder<JobStorageContext> builder = new DbContextOptionsBuilder<JobStorageContext>().UsePostgres(
            db.Source
        );
        if (retry)
            builder.EnableRetryOnFailure();
        if (log is not null)
            builder.UseLogger(log);
        return new DatabaseJobStorage(
            builder.Options,
            new DatabaseJobStorageOptions
            {
                TablePrefix = prefix,
                Schema = schema,
                AutoCreateTables = auto,
            }
        );
    }

    public static async Task<DatabaseJobStorage> FreshAsync(RqDb db, RqLog? log = null)
    {
        DatabaseJobStorage store = Store(db, log);
        Assert.True(await store.EnsureCreatedAsync(Ct));
        return store;
    }

    public static JobRecord Job(string id, JobState state = JobState.Enqueued, int second = 0) =>
        new()
        {
            Id = id,
            JobTypeName = "Acceptance.Job",
            State = state,
            CreatedAt = Base.AddSeconds(second),
        };

    public static RecurringJobRecord Recurring(string id, DateTime? next) =>
        new()
        {
            Id = id,
            JobTypeName = "Acceptance.Job",
            CronExpression = "* * * * *",
            CreatedAt = Base,
            NextExecutionAt = next,
        };

    public static string Snap(JobRecord? j) =>
        j is null
            ? "null"
            : string.Join(
                "|",
                new object?[]
                {
                    j.Id,
                    j.JobTypeName,
                    j.ArgsTypeName,
                    j.SerializedArgs,
                    j.State,
                    j.CreatedAt.Ticks,
                    j.ScheduledAt?.Ticks,
                    j.StartedAt?.Ticks,
                    j.CompletedAt?.Ticks,
                    j.RetryCount,
                    j.MaxRetries,
                    j.NextRetryAt?.Ticks,
                    j.LastError,
                    j.LastErrorStackTrace,
                    j.ParentJobId,
                    j.RecurringJobId,
                    j.ServerName,
                    j.TimeoutSeconds,
                    j.RetryBaseDelaySeconds,
                    j.CancellationRequestedAt?.Ticks,
                    j.ClaimId,
                    j.HeartbeatAt?.Ticks,
                }.Select(x => x?.ToString() ?? "~")
            );

    public static string SnapRecurring(RecurringJobRecord? r) =>
        r is null
            ? "null"
            : string.Join(
                "|",
                new object?[]
                {
                    r.Id,
                    r.JobTypeName,
                    r.ArgsTypeName,
                    r.SerializedArgs,
                    r.CronExpression,
                    r.CreatedAt.Ticks,
                    r.LastExecutedAt?.Ticks,
                    r.NextExecutionAt?.Ticks,
                    r.LastJobId,
                    r.LastJobState,
                }.Select(x => x?.ToString() ?? "~")
            );

    /// <summary>Creates a Processing job under a claim, as a worker's claim leaves it.</summary>
    public static async Task<JobRecord> ClaimedAsync(DatabaseJobStorage store, string id, string server = "srv")
    {
        await store.CreateJobAsync(Job(id, second: 0), Ct);
        JobRecord? claimed = await store.FetchNextJobAsync(server, Ct);
        Assert.NotNull(claimed);
        Assert.Equal(id, claimed.Id);
        return claimed;
    }

    public static DatabaseJobStorage Registered(
        RqDb db,
        ISimpleLoggerFactory? factory,
        Action<DbContextOptionsBuilder<JobStorageContext>>? more,
        Action<DatabaseJobStorageOptions>? storage
    )
    {
        ServiceContainer container = new();
        if (factory is not null)
            container.AddSingleton<ISimpleLoggerFactory>(factory);
        container
            .AddJobs()
            .UseDatabaseStorage(
                options =>
                {
                    options.UsePostgres(db.Source);
                    more?.Invoke(options);
                },
                storage
            );
        return (DatabaseJobStorage)container.GetRequiredService<IJobStorage>();
    }

    public static async Task<string?> ConnectionTextAsync(RqDb db, string sql) => await db.TextAsync(sql);
}

public sealed class DataJobStorageAcceptance
{
    private static CancellationToken Ct => Js.Ct;

    // A3 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a3_sixteen_concurrent_fetchers_return_every_job_once() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage[] stores = [.. Enumerable.Range(0, 4).Select(_ => Js.Store(db))];
            Assert.True(await stores[0].EnsureCreatedAsync(Ct));
            for (int i = 0; i < 200; i++)
                await stores[0].CreateJobAsync(Js.Job($"j{i:000}", second: i), Ct);

            ConcurrentBag<(int Loop, JobRecord Job)> results = [];
            using Barrier start = new(16);
            await Task.WhenAll(
                Enumerable
                    .Range(0, 16)
                    .Select(loop =>
                        Task.Run(
                            async () =>
                            {
                                DatabaseJobStorage store = stores[loop % 4];
                                start.SignalAndWait(Ct);
                                while (await store.FetchNextJobAsync($"server-{loop}", Ct) is { } job)
                                    results.Add((loop, job));
                            },
                            Ct
                        )
                    )
            );

            Assert.Equal(200, results.Count);
            Assert.Equal(200, results.Select(r => r.Job.Id).Distinct().Count());
            Assert.Equal(200, results.Select(r => r.Job.ClaimId).Distinct().Count());
            foreach ((int loop, JobRecord job) in results)
            {
                Assert.Equal(JobState.Processing, job.State);
                Assert.NotNull(job.ClaimId);
                Assert.NotNull(job.StartedAt);
                Assert.Equal(job.StartedAt, job.HeartbeatAt);
                Assert.Equal($"server-{loop}", job.ServerName);
            }
            Assert.Null(await stores[1].FetchNextJobAsync("late", Ct));
            Assert.Empty(await stores[2].GetJobsByStateAsync(JobState.Enqueued, 0, 500, Ct));
            Assert.Equal(200, (await stores[3].GetJobsByStateAsync(JobState.Processing, 0, 500, Ct)).Count);
        });

    // A4 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a4_update_with_a_stale_state_or_another_claim_changes_nothing() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            JobRecord claimed = await Js.ClaimedAsync(store, "a4");
            string before = Js.Snap(await store.GetJobAsync("a4", Ct));

            JobRecord stale = (await store.GetJobAsync("a4", Ct))!;
            stale.State = JobState.Succeeded;
            stale.CompletedAt = Js.Base.AddHours(1);
            stale.LastError = "changed";
            stale.RetryCount = 9;
            Assert.False(await store.UpdateJobAsync(stale, JobState.Enqueued, Ct));
            Assert.Equal(before, Js.Snap(await store.GetJobAsync("a4", Ct)));

            JobRecord foreign = (await store.GetJobAsync("a4", Ct))!;
            foreign.ClaimId = "someone-else";
            foreign.State = JobState.Succeeded;
            foreign.LastError = "changed";
            foreign.ServerName = "other";
            Assert.False(await store.UpdateJobAsync(foreign, JobState.Processing, Ct));
            Assert.Equal(before, Js.Snap(await store.GetJobAsync("a4", Ct)));

            Assert.False(await store.UpdateJobAsync(Js.Job("missing", JobState.Succeeded), JobState.Processing, Ct));
            Assert.NotNull(claimed.ClaimId);
        });

    // A5 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a5_update_clears_the_claim_or_keeps_the_later_heartbeat() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);

            JobRecord done = await Js.ClaimedAsync(store, "a5-done");
            done.State = JobState.Succeeded;
            done.CompletedAt = Js.Base.AddMinutes(5);
            Assert.True(await store.UpdateJobAsync(done, JobState.Processing, Ct));
            Assert.Null(done.ClaimId);
            Assert.Null(done.HeartbeatAt);
            JobRecord? stored = await store.GetJobAsync("a5-done", Ct);
            Assert.Equal(JobState.Succeeded, stored!.State);
            Assert.Null(stored.ClaimId);
            Assert.Null(stored.HeartbeatAt);

            JobRecord running = await Js.ClaimedAsync(store, "a5-run");
            DateTime heartbeat = running.HeartbeatAt!.Value;

            // An earlier given heartbeat: the stored one stays, and is written onto the record.
            running.HeartbeatAt = heartbeat.AddHours(-1);
            running.RetryCount = 1;
            Assert.True(await store.UpdateJobAsync(running, JobState.Processing, Ct));
            Assert.Equal(heartbeat, running.HeartbeatAt);
            Assert.Equal(heartbeat, (await store.GetJobAsync("a5-run", Ct))!.HeartbeatAt);
            Assert.Equal(1, (await store.GetJobAsync("a5-run", Ct))!.RetryCount);

            // A null given heartbeat: the stored one stays.
            running.HeartbeatAt = null;
            Assert.True(await store.UpdateJobAsync(running, JobState.Processing, Ct));
            Assert.Equal(heartbeat, running.HeartbeatAt);
            Assert.Equal(heartbeat, (await store.GetJobAsync("a5-run", Ct))!.HeartbeatAt);

            // A later given heartbeat wins.
            running.HeartbeatAt = heartbeat.AddHours(2);
            Assert.True(await store.UpdateJobAsync(running, JobState.Processing, Ct));
            Assert.Equal(heartbeat.AddHours(2), running.HeartbeatAt);
            Assert.Equal(heartbeat.AddHours(2), (await store.GetJobAsync("a5-run", Ct))!.HeartbeatAt);

            // A stored null heartbeat yields the given one.
            JobRecord bare = Js.Job("a5-bare", JobState.Processing);
            bare.StartedAt = Js.Base;
            bare.ClaimId = "claim-bare";
            await store.CreateJobAsync(bare, Ct);
            JobRecord read = (await store.GetJobAsync("a5-bare", Ct))!;
            Assert.Null(read.HeartbeatAt);
            read.HeartbeatAt = Js.Base.AddMinutes(3);
            Assert.True(await store.UpdateJobAsync(read, JobState.Processing, Ct));
            Assert.Equal(Js.Base.AddMinutes(3), (await store.GetJobAsync("a5-bare", Ct))!.HeartbeatAt);
        });

    // A6 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a6_renew_changes_only_the_heartbeat() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            JobRecord claimed = await Js.ClaimedAsync(store, "a6");
            JobRecord before = (await store.GetJobAsync("a6", Ct))!;
            DateTime now = new(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc);

            Assert.True(await store.RenewClaimAsync(claimed, now, Ct));
            Assert.Equal(now, claimed.HeartbeatAt);
            JobRecord after = (await store.GetJobAsync("a6", Ct))!;
            Assert.Equal(now, after.HeartbeatAt);
            before.HeartbeatAt = now;
            Assert.Equal(Js.Snap(before), Js.Snap(after));

            // another claim
            JobRecord foreign = (await store.GetJobAsync("a6", Ct))!;
            foreign.ClaimId = "other";
            Assert.False(await store.RenewClaimAsync(foreign, now.AddHours(1), Ct));
            Assert.Equal(Js.Snap(after), Js.Snap(await store.GetJobAsync("a6", Ct)));

            // no longer Processing
            JobRecord finishing = (await store.GetJobAsync("a6", Ct))!;
            JobRecord copy = (await store.GetJobAsync("a6", Ct))!;
            finishing.State = JobState.Succeeded;
            Assert.True(await store.UpdateJobAsync(finishing, JobState.Processing, Ct));
            Assert.False(await store.RenewClaimAsync(copy, now.AddHours(2), Ct));

            // gone
            JobRecord second = await Js.ClaimedAsync(store, "a6-gone");
            await store.DeleteJobAsync("a6-gone", Ct);
            Assert.False(await store.RenewClaimAsync(second, now.AddHours(3), Ct));
        });

    // A7 ---------------------------------------------------------------------------------------------------------------

    private static JobRecord Processing(string id, DateTime? started, DateTime? heartbeat)
    {
        JobRecord job = Js.Job(id, JobState.Processing);
        job.StartedAt = started;
        job.HeartbeatAt = heartbeat;
        job.ClaimId = "claim-" + id;
        job.ServerName = "srv-" + id;
        job.CancellationRequestedAt = Js.Base.AddMinutes(1);
        return job;
    }

    [Fact]
    public Task a7_requeue_takes_exactly_the_abandoned_processing_jobs() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            DateTime threshold = Js.Base.AddHours(1);
            await store.CreateJobAsync(Processing("old-heartbeat", Js.Base, threshold.AddMinutes(-10)), Ct);
            await store.CreateJobAsync(Processing("at-threshold", Js.Base, threshold), Ct);
            await store.CreateJobAsync(Processing("fresh-heartbeat", Js.Base, threshold.AddSeconds(1)), Ct);
            await store.CreateJobAsync(Processing("old-start", threshold.AddMinutes(-5), null), Ct);
            await store.CreateJobAsync(Processing("fresh-start", threshold.AddMinutes(5), null), Ct);
            await store.CreateJobAsync(Processing("heartbeat-beats-start", Js.Base, threshold.AddMinutes(1)), Ct);
            JobRecord enqueued = Js.Job("enqueued-old");
            enqueued.StartedAt = Js.Base;
            await store.CreateJobAsync(enqueued, Ct);
            JobRecord succeeded = Js.Job("succeeded-old", JobState.Succeeded);
            succeeded.StartedAt = Js.Base;
            await store.CreateJobAsync(succeeded, Ct);

            IReadOnlyList<JobRecord> requeued = await store.RequeueAbandonedJobsAsync(threshold, Ct);

            Assert.Equal(
                ["at-threshold", "old-heartbeat", "old-start"],
                requeued.Select(j => j.Id).Order(StringComparer.Ordinal)
            );
            foreach (JobRecord job in requeued)
            {
                Assert.Equal(JobState.Enqueued, job.State);
                Assert.Null(job.StartedAt);
                Assert.Null(job.ServerName);
                Assert.Null(job.CancellationRequestedAt);
                Assert.Null(job.ClaimId);
                Assert.Null(job.HeartbeatAt);
                Assert.Equal(Js.Snap(job), Js.Snap(await store.GetJobAsync(job.Id, Ct)));
            }
            foreach (string id in new[] { "fresh-heartbeat", "fresh-start", "heartbeat-beats-start" })
            {
                JobRecord kept = (await store.GetJobAsync(id, Ct))!;
                Assert.Equal(JobState.Processing, kept.State);
                Assert.Equal("claim-" + id, kept.ClaimId);
            }
            Assert.NotNull((await store.GetJobAsync("enqueued-old", Ct))!.StartedAt);
            Assert.NotNull((await store.GetJobAsync("succeeded-old", Ct))!.StartedAt);
        });

    // A9 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a9_of_two_advances_reading_one_expectation_one_wins() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage a = await Js.FreshAsync(db);
            DatabaseJobStorage b = Js.Store(db);
            for (int round = 0; round < 10; round++)
            {
                string id = $"r{round}";
                DateTime expected = Js.Base.AddMinutes(1);
                await a.UpsertRecurringJobAsync(Js.Recurring(id, expected), Ct);
                RecurringJobRecord first = Js.Recurring(id, expected.AddMinutes(1));
                first.LastJobId = "first";
                RecurringJobRecord second = Js.Recurring(id, expected.AddMinutes(2));
                second.LastJobId = "second";
                using Barrier start = new(2);
                Task<bool> t1 = Task.Run(
                    () =>
                    {
                        start.SignalAndWait(Ct);
                        return a.TryAdvanceRecurringJobAsync(first, expected, Ct);
                    },
                    Ct
                );
                Task<bool> t2 = Task.Run(
                    () =>
                    {
                        start.SignalAndWait(Ct);
                        return b.TryAdvanceRecurringJobAsync(second, expected, Ct);
                    },
                    Ct
                );
                bool[] won = await Task.WhenAll(t1, t2);
                Assert.Equal(1, won.Count(w => w));
                RecurringJobRecord winner = won[0] ? first : second;
                Assert.Equal(Js.SnapRecurring(winner), Js.SnapRecurring(await a.GetRecurringJobAsync(id, Ct)));
            }

            // A deleted recurring job: false, and no row is created.
            await a.UpsertRecurringJobAsync(Js.Recurring("gone", Js.Base), Ct);
            await a.DeleteRecurringJobAsync("gone", Ct);
            Assert.False(await a.TryAdvanceRecurringJobAsync(Js.Recurring("gone", Js.Base.AddMinutes(1)), Js.Base, Ct));
            Assert.Null(await a.GetRecurringJobAsync("gone", Ct));
            Assert.DoesNotContain(await a.GetAllRecurringJobsAsync(Ct), r => r.Id == "gone");

            // A null expectation matches a stored null.
            await a.UpsertRecurringJobAsync(Js.Recurring("null-next", null), Ct);
            Assert.True(await a.TryAdvanceRecurringJobAsync(Js.Recurring("null-next", Js.Base), null, Ct));
            Assert.False(await a.TryAdvanceRecurringJobAsync(Js.Recurring("null-next", Js.Base.AddDays(1)), null, Ct));
            Assert.Equal(Js.Base, (await a.GetRecurringJobAsync("null-next", Ct))!.NextExecutionAt);
        });

    // A10 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a10_two_concurrent_schedule_fetches_return_each_due_job_once() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage a = await Js.FreshAsync(db);
            DatabaseJobStorage b = Js.Store(db);
            DateTime now = Js.Base.AddHours(1);
            for (int i = 0; i < 60; i++)
            {
                JobRecord job = Js.Job($"s{i:00}", JobState.Scheduled, i);
                job.ScheduledAt = now.AddSeconds(i < 50 ? -i - 1 : i + 1);
                await a.CreateJobAsync(job, Ct);
            }
            using Barrier start = new(2);
            Task<IReadOnlyList<JobRecord>> t1 = Task.Run(
                () =>
                {
                    start.SignalAndWait(Ct);
                    return a.FetchAndEnqueueDueScheduledJobsAsync(now, Ct);
                },
                Ct
            );
            Task<IReadOnlyList<JobRecord>> t2 = Task.Run(
                () =>
                {
                    start.SignalAndWait(Ct);
                    return b.FetchAndEnqueueDueScheduledJobsAsync(now, Ct);
                },
                Ct
            );
            IReadOnlyList<JobRecord>[] both = await Task.WhenAll(t1, t2);
            string[] ids = [.. both.SelectMany(r => r).Select(j => j.Id)];
            Assert.Equal(50, ids.Length);
            Assert.Equal(50, ids.Distinct().Count());
            Assert.All(both.SelectMany(r => r), j => Assert.Equal(JobState.Enqueued, j.State));
            IReadOnlyList<JobRecord> enqueued = await a.GetJobsByStateAsync(JobState.Enqueued, 0, 500, Ct);
            Assert.Equal(50, enqueued.Count);
            Assert.Equal(10, (await a.GetJobsByStateAsync(JobState.Scheduled, 0, 500, Ct)).Count);
        });

    // A11 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a11_purge_deletes_the_predicate_jobs_with_their_history() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            DateTime completedBefore = Js.Base.AddHours(10);
            DateTime failedBefore = Js.Base.AddHours(5);
            (string Id, JobState State, DateTime? Completed, bool Purged)[] cases =
            [
                ("ok-old", JobState.Succeeded, Js.Base.AddHours(9), true),
                ("ok-at", JobState.Succeeded, completedBefore, false),
                ("ok-new", JobState.Succeeded, Js.Base.AddHours(11), false),
                ("fail-old", JobState.Failed, Js.Base.AddHours(4), true),
                ("fail-mid", JobState.Failed, Js.Base.AddHours(7), false),
                ("cancel-old", JobState.Cancelled, Js.Base.AddHours(9), true),
                ("cancel-new", JobState.Cancelled, Js.Base.AddHours(10).AddSeconds(1), false),
                ("deleted", JobState.Deleted, null, true),
                ("ok-nodate", JobState.Succeeded, null, false),
                ("enqueued", JobState.Enqueued, null, false),
            ];
            foreach ((string id, JobState state, DateTime? completed, _) in cases)
            {
                JobRecord job = Js.Job(id, state);
                job.CompletedAt = completed;
                await store.CreateJobAsync(job, Ct);
                await store.AddHistoryEntryAsync(id, new JobHistoryEntry { State = state, Timestamp = Js.Base }, Ct);
            }

            int purged = await store.PurgeJobsAsync(completedBefore, failedBefore, Ct);

            Assert.Equal(cases.Count(c => c.Purged), purged);
            foreach ((string id, _, _, bool wasPurged) in cases)
            {
                Assert.Equal(wasPurged, await store.GetJobAsync(id, Ct) is null);
                int history = (await store.GetJobHistoryAsync(id, Ct)).Count;
                Assert.Equal(wasPurged ? 0 : 1, history);
            }
            Assert.Equal(0, await store.PurgeJobsAsync(completedBefore, failedBefore, Ct));
        });

    // A20 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a20_times_are_stored_as_utc_microseconds() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            DateTime local = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc).ToLocalTime();
            DateTime unspecified = new(2026, 6, 1, 13, 0, 0, DateTimeKind.Unspecified);
            JobRecord job = Js.Job("a20");
            job.CreatedAt = local.AddTicks(9);
            job.ScheduledAt = unspecified.AddTicks(7);
            job.State = JobState.Scheduled;
            await store.CreateJobAsync(job, Ct);

            JobRecord read = (await store.GetJobAsync("a20", Ct))!;
            Assert.Equal(DateTimeKind.Utc, read.CreatedAt.Kind);
            Assert.Equal(DateTimeKind.Utc, read.ScheduledAt!.Value.Kind);
            Assert.Equal(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), read.CreatedAt);
            Assert.Equal(new DateTime(2026, 6, 1, 13, 0, 0, DateTimeKind.Utc), read.ScheduledAt);

            // A threshold equal to a stored time (before truncation) matches it.
            JobRecord running = Js.Job("a20-run", JobState.Processing);
            running.ClaimId = "c";
            running.HeartbeatAt = new DateTime(2026, 6, 1, 14, 0, 0, DateTimeKind.Utc).AddTicks(9);
            await store.CreateJobAsync(running, Ct);
            Assert.Equal(
                new DateTime(2026, 6, 1, 14, 0, 0, DateTimeKind.Utc),
                (await store.GetJobAsync("a20-run", Ct))!.HeartbeatAt
            );
            IReadOnlyList<JobRecord> requeued = await store.RequeueAbandonedJobsAsync(
                new DateTime(2026, 6, 1, 14, 0, 0, DateTimeKind.Unspecified).AddTicks(9),
                Ct
            );
            Assert.Equal(["a20-run"], requeued.Select(j => j.Id));

            // The same through a due scheduled read and a Local threshold.
            DateTime due = new DateTime(2026, 6, 1, 13, 0, 0, DateTimeKind.Utc).ToLocalTime().AddTicks(5);
            IReadOnlyList<JobRecord> fetched = await store.FetchAndEnqueueDueScheduledJobsAsync(due, Ct);
            Assert.Equal(["a20"], fetched.Select(j => j.Id));
        });

    // A21 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a21_a_long_error_round_trips() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            JobRecord job = await Js.ClaimedAsync(store, "a21");
            string error = string.Concat(Enumerable.Range(0, 100_000).Select(i => (char)('a' + (i % 26))));
            job.LastError = error;
            job.LastErrorStackTrace = error + "!";
            job.State = JobState.Failed;
            Assert.True(await store.UpdateJobAsync(job, JobState.Processing, Ct));
            JobRecord read = (await store.GetJobAsync("a21", Ct))!;
            Assert.Equal(100_000, read.LastError!.Length);
            Assert.Equal(error, read.LastError);
            Assert.Equal(error + "!", read.LastErrorStackTrace);
        });

    // A22 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a22_pages_newest_first_and_history_keeps_insertion_order() =>
        RqDb.ForEachAsync(async db =>
        {
            RqLog log = new();
            DatabaseJobStorage store = await Js.FreshAsync(db, log);
            await store.CreateJobAsync(Js.Job("b", second: 1), Ct);
            await store.CreateJobAsync(Js.Job("a", second: 1), Ct);
            await store.CreateJobAsync(Js.Job("c", second: 1), Ct);
            await store.CreateJobAsync(Js.Job("old", second: 0), Ct);
            await store.CreateJobAsync(Js.Job("new", second: 2), Ct);

            string[] all = [.. (await store.GetJobsByStateAsync(JobState.Enqueued, 0, 10, Ct)).Select(j => j.Id)];
            Assert.Equal(["new", "c", "b", "a", "old"], all);
            Assert.Equal(["c", "b"], (await store.GetJobsByStateAsync(JobState.Enqueued, 1, 2, Ct)).Select(j => j.Id));
            Assert.Equal(["old"], (await store.GetJobsByStateAsync(JobState.Enqueued, 4, 10, Ct)).Select(j => j.Id));

            log.Clear();
            Assert.Empty(await store.GetJobsByStateAsync(JobState.Enqueued, 0, 0, Ct));
            Assert.Empty(await store.GetJobsByStateAsync(JobState.Enqueued, 0, -3, Ct));
            Assert.Empty(log.Sent());

            JobState[] order = [JobState.Processing, JobState.Enqueued, JobState.Succeeded, JobState.Failed];
            DateTime[] stamps = [Js.Base.AddHours(5), Js.Base.AddHours(1), Js.Base.AddHours(9), Js.Base.AddHours(2)];
            for (int i = 0; i < order.Length; i++)
                await store.AddHistoryEntryAsync("new", new JobHistoryEntry { State = order[i], Timestamp = stamps[i] }, Ct);
            Assert.Equal(order, (await store.GetJobHistoryAsync("new", Ct)).Select(h => h.State));
            Assert.Empty(await store.GetJobHistoryAsync("nothing", Ct));
        });

    // A23 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a23_a_duplicate_id_throws_and_concurrent_upserts_store_one_row() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            JobRecord first = Js.Job("dup");
            first.LastError = "first";
            await store.CreateJobAsync(first, Ct);
            string before = Js.Snap(await store.GetJobAsync("dup", Ct));
            JobRecord second = Js.Job("dup", JobState.Failed);
            second.LastError = "second";
            await Assert.ThrowsAsync<DbUpdateException>(() => store.CreateJobAsync(second, Ct));
            Assert.Equal(before, Js.Snap(await store.GetJobAsync("dup", Ct)));

            DatabaseJobStorage[] stores = [store, Js.Store(db), Js.Store(db), Js.Store(db)];
            for (int round = 0; round < 5; round++)
            {
                string id = $"new-{round}";
                using Barrier start = new(8);
                await Task.WhenAll(
                    Enumerable
                        .Range(0, 8)
                        .Select(i =>
                            Task.Run(
                                async () =>
                                {
                                    RecurringJobRecord record = Js.Recurring(id, Js.Base.AddMinutes(i));
                                    start.SignalAndWait(Ct);
                                    await stores[i % 4].UpsertRecurringJobAsync(record, Ct);
                                },
                                Ct
                            )
                        )
                );
                Assert.Single(await store.GetAllRecurringJobsAsync(Ct), r => r.Id == id);
            }
        });

    // A19 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a19_nul_and_lone_surrogates_are_stored_as_the_replacement_character() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            JobRecord running = await Js.ClaimedAsync(store, "a19-run");
            JobRecord job = Js.Job("a19", second: 5);
            job.LastError = "a\0b\uD800c\uDC00d";
            job.LastErrorStackTrace = "x\0";
            await store.CreateJobAsync(job, Ct);
            JobRecord read = (await store.GetJobAsync("a19", Ct))!;
            Assert.Equal("a�b�c�d", read.LastError);
            Assert.Equal("x�", read.LastErrorStackTrace);

            running.State = JobState.Failed;
            running.LastError = "tail \uD83D";
            running.LastErrorStackTrace = "\0\0";
            Assert.True(await store.UpdateJobAsync(running, JobState.Processing, Ct));
            JobRecord after = (await store.GetJobAsync("a19-run", Ct))!;
            Assert.Equal("tail �", after.LastError);
            Assert.Equal("��", after.LastErrorStackTrace);

            await store.AddHistoryEntryAsync(
                "a19",
                new JobHistoryEntry
                {
                    State = JobState.Failed,
                    Timestamp = Js.Base,
                    Reason = "r\0\uDBFF",
                },
                Ct
            );
            Assert.Equal("r��", (await store.GetJobHistoryAsync("a19", Ct)).Single().Reason);

            // A valid surrogate pair is kept.
            JobRecord pair = Js.Job("a19-pair");
            pair.LastError = "ok 😀";
            await store.CreateJobAsync(pair, Ct);
            Assert.Equal("ok 😀", (await store.GetJobAsync("a19-pair", Ct))!.LastError);
        });
}

internal sealed class JsFactory : ISimpleLoggerFactory
{
    public ConcurrentDictionary<string, RqLog> Logs { get; } = new();

    public ISimpleLogger CreateLogger(string categoryName) => Logs.GetOrAdd(categoryName, _ => new RqLog());

    public ISimpleLogger<T> CreateLogger<T>() => throw new NotSupportedException();

    public RqLog Of(string category) => Logs.GetOrAdd(category, _ => new RqLog());
}

/// <summary>A second connection that holds a transaction open, so the store's statement waits on a row lock.</summary>
internal sealed class JsHolder : IAsyncDisposable
{
    private readonly DatabaseConnection connection;

    private JsHolder(DatabaseConnection connection) => this.connection = connection;

    public static async Task<JsHolder> BeginAsync(RqDb db)
    {
        DatabaseConnection c = await db.Source.OpenConnectionAsync(Js.Ct);
        await c.CreateCommand("BEGIN").ExecuteAsync(Js.Ct);
        return new JsHolder(c);
    }

    public async Task ExecAsync(string sql) => await connection.CreateCommand(sql).ExecuteAsync(Js.Ct);

    public Task CommitAsync() => ExecAsync("COMMIT");

    public ValueTask DisposeAsync() => connection.DisposeAsync();

    public static async Task WaitBlockedAsync(RqDb db)
    {
        for (int i = 0; i < 300; i++)
        {
            string? n = await db.TextAsync(
                "SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND datname = current_database()"
            );
            if (int.Parse(n!) >= 1)
                return;
            await Task.Delay(50, Js.Ct);
        }
        Assert.Fail("the store's statement never waited on the row lock");
    }
}

public sealed class DataJobStorageAcceptanceInterleavings
{
    private static CancellationToken Ct => Js.Ct;

    // A8 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a8_a_renewal_between_the_sweeps_read_and_write_keeps_the_job() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            JobRecord job = Js.Job("a8", JobState.Processing);
            job.StartedAt = Js.Base;
            job.HeartbeatAt = Js.Base;
            job.ClaimId = "claim-a8";
            job.ServerName = "srv";
            await store.CreateJobAsync(job, Ct);

            await using JsHolder holder = await JsHolder.BeginAsync(db);
            await holder.ExecAsync("UPDATE \"Jobs\" SET \"RetryCount\" = \"RetryCount\" WHERE \"Id\" = 'a8'");
            Task<IReadOnlyList<JobRecord>> sweep = Task.Run(() => store.RequeueAbandonedJobsAsync(Js.Base.AddHours(1), Ct), Ct);
            await JsHolder.WaitBlockedAsync(db);
            await holder.ExecAsync("UPDATE \"Jobs\" SET \"HeartbeatAt\" = '2030-01-01T00:00:00Z' WHERE \"Id\" = 'a8'");
            await holder.CommitAsync();

            Assert.Empty(await sweep);
            JobRecord kept = (await store.GetJobAsync("a8", Ct))!;
            Assert.Equal(JobState.Processing, kept.State);
            Assert.Equal("claim-a8", kept.ClaimId);
            Assert.Equal("srv", kept.ServerName);
            Assert.Equal(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), kept.HeartbeatAt);
        });

    // A36 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a36_a_job_re_enqueued_after_the_read_is_not_claimed_from_that_read() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            await store.CreateJobAsync(Js.Job("a36"), Ct);

            await using JsHolder holder = await JsHolder.BeginAsync(db);
            await holder.ExecAsync("UPDATE \"Jobs\" SET \"RetryCount\" = \"RetryCount\" WHERE \"Id\" = 'a36'");
            Task<JobRecord?> fetch = Task.Run(() => store.FetchNextJobAsync("srv", Ct), Ct);
            await JsHolder.WaitBlockedAsync(db);
            // The job was claimed, failed and enqueued again for a retry while the fetcher waited.
            await holder.ExecAsync(
                "UPDATE \"Jobs\" SET \"RetryCount\" = 1, \"LastError\" = 'boom', \"NextRetryAt\" = '2030-01-01T00:00:00Z' WHERE \"Id\" = 'a36'"
            );
            await holder.CommitAsync();

            JobRecord? claimed = await fetch;
            Assert.NotNull(claimed);
            Assert.Equal("a36", claimed.Id);
            Assert.Equal(1, claimed.RetryCount);
            Assert.Equal("boom", claimed.LastError);
            Assert.Equal(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), claimed.NextRetryAt);
            Assert.Equal(Js.Snap(claimed), Js.Snap(await store.GetJobAsync("a36", Ct)));
        });

    // A18 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a18_a_claim_call_gives_up_after_33_lost_races() =>
        RqDb.ForEachAsync(async db =>
        {
            RqLog log = new();
            DatabaseJobStorage store = await Js.FreshAsync(db, log);
            for (int i = 0; i < 60; i++)
                await store.CreateJobAsync(Js.Job($"j{i:00}", second: i), Ct);
            // A trigger that skips every update makes every claim lose.
            await db.ExecAsync("CREATE FUNCTION qa_skip() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$");
            await db.ExecAsync("CREATE TRIGGER qa_skip BEFORE UPDATE ON \"Jobs\" FOR EACH ROW EXECUTE FUNCTION qa_skip()");
            log.Clear();

            Assert.Null(await store.FetchNextJobAsync("srv", Ct));

            Assert.Equal(33, log.Sent().Count(s => s.StartsWith("UPDATE", StringComparison.Ordinal)));
            Assert.Equal(60, (await store.GetJobsByStateAsync(JobState.Enqueued, 0, 100, Ct)).Count);
        });

    // A33 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a33_an_upsert_whose_row_keeps_appearing_throws_after_three_rounds() =>
        RqDb.ForEachAsync(async db =>
        {
            RqLog log = new();
            DatabaseJobStorage store = await Js.FreshAsync(db, log);
            await db.ExecAsync(
                "CREATE FUNCTION qa_dup() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'dup' USING ERRCODE = '23505'; END $$"
            );
            await db.ExecAsync("CREATE TRIGGER qa_dup BEFORE INSERT ON \"RecurringJobs\" FOR EACH ROW EXECUTE FUNCTION qa_dup()");
            log.Clear();

            await Assert.ThrowsAnyAsync<Exception>(() => store.UpsertRecurringJobAsync(Js.Recurring("r", Js.Base), Ct));

            Assert.Equal(3, log.Sent().Count(s => s.StartsWith("INSERT", StringComparison.Ordinal)));
            Assert.Null(await store.GetRecurringJobAsync("r", Ct));
        });

    // A37 --------------------------------------------------------------------------------------------------------------

    private static async Task SeedBatchAsync(DatabaseJobStorage store, bool scheduled)
    {
        for (int i = 1; i <= 5; i++)
        {
            JobRecord job = Js.Job($"k{i}", scheduled ? JobState.Scheduled : JobState.Processing, i);
            if (scheduled)
                job.ScheduledAt = Js.Base.AddMinutes(i);
            else
            {
                job.StartedAt = Js.Base;
                job.HeartbeatAt = Js.Base;
                job.ClaimId = "claim" + i;
            }
            await store.CreateJobAsync(job, Ct);
        }
    }

    private static Task<IReadOnlyList<JobRecord>> RunBatchAsync(DatabaseJobStorage store, bool scheduled, CancellationToken ct) =>
        scheduled
            ? store.FetchAndEnqueueDueScheduledJobsAsync(Js.Base.AddHours(1), ct)
            : store.RequeueAbandonedJobsAsync(Js.Base.AddHours(1), ct);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task a37_a_failing_row_ends_the_batch_without_losing_the_changed_rows(bool scheduled) =>
        RqDb.ForEachAsync(async db =>
        {
            JsFactory factory = new();
            DatabaseJobStorage store = Js.Registered(db, factory, null, null);
            Assert.True(await store.EnsureCreatedAsync(Ct));
            await SeedBatchAsync(store, scheduled);
            await db.ExecAsync(
                "CREATE FUNCTION qa_fail() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF OLD.\"Id\" = 'k3' THEN RAISE EXCEPTION 'secret-qa-text' USING ERRCODE = 'P0001'; END IF; RETURN NEW; END $$"
            );
            await db.ExecAsync("CREATE TRIGGER qa_fail BEFORE UPDATE ON \"Jobs\" FOR EACH ROW EXECUTE FUNCTION qa_fail()");

            IReadOnlyList<JobRecord> result = await RunBatchAsync(store, scheduled, Ct);

            Assert.Equal(["k1", "k2"], result.Select(j => j.Id));
            string[] warnings = factory.Of("Jobs.Storage").Lines(LogLevel.Warning);
            Assert.Single(warnings);
            Assert.DoesNotContain("k3", warnings[0]);
            Assert.DoesNotContain("secret", warnings[0]);
            Assert.DoesNotContain("claim", warnings[0]);
            Assert.Equal(JobState.Enqueued, (await store.GetJobAsync("k1", Ct))!.State);
            Assert.Equal(JobState.Enqueued, (await store.GetJobAsync("k2", Ct))!.State);
            Assert.NotEqual(JobState.Enqueued, (await store.GetJobAsync("k3", Ct))!.State);
            Assert.NotEqual(JobState.Enqueued, (await store.GetJobAsync("k4", Ct))!.State);

            // The first update failing: the exception is thrown and no warning is logged.
            await db.ExecAsync("DROP TRIGGER qa_fail ON \"Jobs\"");
            await db.ExecAsync("DROP FUNCTION qa_fail()");
            await db.ExecAsync("DELETE FROM \"Jobs\"");
            await SeedBatchAsync(store, scheduled);
            await db.ExecAsync(
                "CREATE FUNCTION qa_fail() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF OLD.\"Id\" = 'k1' THEN RAISE EXCEPTION 'secret-qa-text' USING ERRCODE = 'P0001'; END IF; RETURN NEW; END $$"
            );
            await db.ExecAsync("CREATE TRIGGER qa_fail BEFORE UPDATE ON \"Jobs\" FOR EACH ROW EXECUTE FUNCTION qa_fail()");
            factory.Of("Jobs.Storage").Clear();
            await Assert.ThrowsAnyAsync<Exception>(() => RunBatchAsync(store, scheduled, Ct));
            Assert.Empty(factory.Of("Jobs.Storage").Lines(LogLevel.Warning));
        });

    [Fact]
    public Task a37_a_cancelled_batch_throws_and_keeps_the_changed_rows() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = await Js.FreshAsync(db);
            await SeedBatchAsync(store, scheduled: false);
            await using JsHolder holder = await JsHolder.BeginAsync(db);
            await holder.ExecAsync("UPDATE \"Jobs\" SET \"RetryCount\" = \"RetryCount\" WHERE \"Id\" = 'k2'");
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            Task<IReadOnlyList<JobRecord>> sweep = Task.Run(() => RunBatchAsync(store, false, cts.Token), Ct);
            await JsHolder.WaitBlockedAsync(db);
            Assert.Equal(JobState.Enqueued, (await store.GetJobAsync("k1", Ct))!.State);
            await cts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sweep);
            await holder.ExecAsync("ROLLBACK");
            Assert.Equal(JobState.Enqueued, (await store.GetJobAsync("k1", Ct))!.State);
            Assert.Equal(JobState.Processing, (await store.GetJobAsync("k3", Ct))!.State);
        });

    [Fact]
    public Task a37_two_concurrent_sweeps_return_each_abandoned_job_once() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage a = await Js.FreshAsync(db);
            DatabaseJobStorage b = Js.Store(db);
            for (int i = 0; i < 60; i++)
            {
                JobRecord job = Js.Job($"s{i:00}", JobState.Processing, i);
                job.StartedAt = Js.Base;
                job.HeartbeatAt = Js.Base;
                job.ClaimId = "claim" + i;
                await a.CreateJobAsync(job, Ct);
            }
            using Barrier start = new(2);
            Task<IReadOnlyList<JobRecord>> t1 = Task.Run(
                () =>
                {
                    start.SignalAndWait(Ct);
                    return a.RequeueAbandonedJobsAsync(Js.Base.AddHours(1), Ct);
                },
                Ct
            );
            Task<IReadOnlyList<JobRecord>> t2 = Task.Run(
                () =>
                {
                    start.SignalAndWait(Ct);
                    return b.RequeueAbandonedJobsAsync(Js.Base.AddHours(1), Ct);
                },
                Ct
            );
            string[] ids = [.. (await Task.WhenAll(t1, t2)).SelectMany(r => r).Select(j => j.Id)];
            Assert.Equal(60, ids.Length);
            Assert.Equal(60, ids.Distinct().Count());
        });
}

public sealed class QaCountJob : IJob
{
    public static ConcurrentDictionary<string, int> Runs { get; } = new();

    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
    {
        Runs.AddOrUpdate(context.JobId, 1, (_, n) => n + 1);
        return Task.CompletedTask;
    }
}

public sealed class DataJobStorageAcceptanceSchema
{
    private static CancellationToken Ct => Js.Ct;

    private static readonly string[] JobsColumns =
    [
        "Id:character varying(32):NO",
        "JobTypeName:text:NO",
        "ArgsTypeName:text:YES",
        "SerializedArgs:text:YES",
        "State:integer:NO",
        "CreatedAt:timestamp with time zone:NO",
        "ScheduledAt:timestamp with time zone:YES",
        "StartedAt:timestamp with time zone:YES",
        "CompletedAt:timestamp with time zone:YES",
        "RetryCount:integer:NO",
        "MaxRetries:integer:NO",
        "NextRetryAt:timestamp with time zone:YES",
        "LastError:text:YES",
        "LastErrorStackTrace:text:YES",
        "ParentJobId:character varying(32):YES",
        "RecurringJobId:character varying(200):YES",
        "ServerName:text:YES",
        "TimeoutSeconds:integer:YES",
        "RetryBaseDelaySeconds:integer:YES",
        "CancellationRequestedAt:timestamp with time zone:YES",
        "ClaimId:character varying(32):YES",
        "HeartbeatAt:timestamp with time zone:YES",
    ];

    private static readonly string[] RecurringColumns =
    [
        "Id:character varying(200):NO",
        "JobTypeName:text:NO",
        "ArgsTypeName:text:YES",
        "SerializedArgs:text:YES",
        "CronExpression:text:NO",
        "CreatedAt:timestamp with time zone:NO",
        "LastExecutedAt:timestamp with time zone:YES",
        "NextExecutionAt:timestamp with time zone:YES",
        "LastJobId:character varying(32):YES",
        "LastJobState:integer:YES",
    ];

    private static readonly string[] HistoryColumns =
    [
        "Id:bigint:NO",
        "JobId:character varying(32):NO",
        "State:integer:NO",
        "Timestamp:timestamp with time zone:NO",
        "ServerName:text:YES",
        "Reason:text:YES",
        "Duration:interval:YES",
    ];

    private static async Task<string[]> ColumnsAsync(RqDb db, string schema, string table) =>
        (
            await db.TextAsync(
                "SELECT string_agg(column_name || ':' || CASE data_type WHEN 'character varying' THEN 'character varying(' || character_maximum_length || ')' ELSE data_type END || ':' || is_nullable, ',') "
                    + $"FROM information_schema.columns WHERE table_schema = '{schema}' AND table_name = '{table}'"
            ) ?? ""
        ).Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static async Task<string[]> IndexesAsync(RqDb db, string schema, string table) =>
        (
            await db.TextAsync(
                "SELECT string_agg(regexp_replace(indexdef, '^.*\\((.*)\\)$', '\\1'), ';') "
                    + $"FROM pg_indexes WHERE schemaname = '{schema}' AND tablename = '{table}'"
            ) ?? ""
        )
            .Replace("\"", "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries);

    private static async Task<string[]> TablesAsync(RqDb db, string schema) =>
        (
            await db.TextAsync(
                $"SELECT string_agg(table_name, ',') FROM information_schema.tables WHERE table_schema = '{schema}'"
            ) ?? ""
        ).Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static void AssertSame(string[] expected, string[] actual) =>
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));

    // A14 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a14_auto_create_makes_three_tables_with_the_frozen_shape() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage store = Js.Store(db, auto: true);
            Assert.Empty(await TablesAsync(db, "public"));
            Assert.Null(await store.GetJobAsync("none", Ct));
            AssertSame(["Jobs", "RecurringJobs", "JobHistory"], await TablesAsync(db, "public"));
            AssertSame(JobsColumns, await ColumnsAsync(db, "public", "Jobs"));
            AssertSame(RecurringColumns, await ColumnsAsync(db, "public", "RecurringJobs"));
            AssertSame(HistoryColumns, await ColumnsAsync(db, "public", "JobHistory"));
            AssertSame(
                ["Id", "State, CreatedAt, Id", "State, ScheduledAt", "State, NextRetryAt", "State, CompletedAt", "ParentJobId"],
                await IndexesAsync(db, "public", "Jobs")
            );
            AssertSame(["Id"], await IndexesAsync(db, "public", "RecurringJobs"));
            AssertSame(["Id", "JobId, Id"], await IndexesAsync(db, "public", "JobHistory"));
            Assert.Equal(
                "YES",
                await db.TextAsync(
                    "SELECT is_identity FROM information_schema.columns WHERE table_name = 'JobHistory' AND column_name = 'Id'"
                )
            );
            Assert.Equal(
                "0",
                await db.TextAsync(
                    "SELECT count(*) FROM information_schema.table_constraints WHERE constraint_type = 'FOREIGN KEY'"
                )
            );

            DatabaseJobStorage prefixed = Js.Store(db, prefix: "app_", schema: "qa_jobs", auto: true);
            Assert.Null(await prefixed.GetJobAsync("none", Ct));
            AssertSame(["app_Jobs", "app_RecurringJobs", "app_JobHistory"], await TablesAsync(db, "qa_jobs"));
            AssertSame(JobsColumns, await ColumnsAsync(db, "qa_jobs", "app_Jobs"));
            AssertSame(["Id", "JobId, Id"], await IndexesAsync(db, "qa_jobs", "app_JobHistory"));
        });

    // A15 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a15_stores_with_different_prefixes_use_their_own_tables() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage one = Js.Store(db, prefix: "one_", auto: true);
            DatabaseJobStorage two = Js.Store(db, prefix: "two_", auto: true);
            DatabaseJobStorage twoAgain = Js.Store(db, prefix: "two_", auto: true);
            await one.CreateJobAsync(Js.Job("only-one"), Ct);
            await two.CreateJobAsync(Js.Job("only-two"), Ct);
            await one.AddHistoryEntryAsync(
                "only-one",
                new JobHistoryEntry { State = JobState.Enqueued, Timestamp = Js.Base },
                Ct
            );
            await one.UpsertRecurringJobAsync(Js.Recurring("rec", Js.Base), Ct);

            Assert.Null(await one.GetJobAsync("only-two", Ct));
            Assert.Null(await two.GetJobAsync("only-one", Ct));
            Assert.NotNull(await twoAgain.GetJobAsync("only-two", Ct));
            Assert.Empty(await two.GetAllRecurringJobsAsync(Ct));
            Assert.Empty(await two.GetJobHistoryAsync("only-one", Ct));
            Assert.Single(await one.GetAllRecurringJobsAsync(Ct));
            Assert.Equal("1", await db.TextAsync("SELECT count(*) FROM \"one_Jobs\""));
            Assert.Equal("1", await db.TextAsync("SELECT count(*) FROM \"two_Jobs\""));
            Assert.Equal("0", await db.TextAsync("SELECT count(*) FROM \"two_JobHistory\""));
            AssertSame(
                ["one_Jobs", "one_RecurringJobs", "one_JobHistory", "two_Jobs", "two_RecurringJobs", "two_JobHistory"],
                await TablesAsync(db, "public")
            );
        });

    // A16 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a16_without_auto_create_no_ddl_runs_and_operations_throw() =>
        RqDb.ForEachAsync(async db =>
        {
            RqLog log = new();
            DatabaseJobStorage store = Js.Store(db, log);
            await Assert.ThrowsAnyAsync<DatabaseException>(() => store.GetJobAsync("x", Ct));
            await Assert.ThrowsAnyAsync<DatabaseException>(() => store.CreateJobAsync(Js.Job("x"), Ct));
            await Assert.ThrowsAnyAsync<DatabaseException>(() => store.FetchNextJobAsync("s", Ct));
            Assert.DoesNotContain(
                log.Sent().Concat(log.Lines(LogLevel.Error)),
                s =>
                    s.Contains("CREATE", StringComparison.OrdinalIgnoreCase)
                    && !s.Contains("error", StringComparison.OrdinalIgnoreCase)
            );
            Assert.DoesNotContain(log.Sent(), s => s.StartsWith("CREATE", StringComparison.Ordinal));
            Assert.Empty(await TablesAsync(db, "public"));
        });

    // A17 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a17_registration_sends_nothing_and_concurrent_first_operations_create_once() =>
        RqDb.ForEachAsync(async db =>
        {
            RqLog log = new();
            DatabaseJobStorage store = Js.Registered(db, null, o => o.UseLogger(log), s => s.AutoCreateTables = true);
            Assert.Empty(log.Sent());
            Assert.Empty(await TablesAsync(db, "public"));

            using Barrier start = new(8);
            await Task.WhenAll(
                Enumerable
                    .Range(0, 8)
                    .Select(i =>
                        Task.Run(
                            async () =>
                            {
                                start.SignalAndWait(Ct);
                                Assert.Null(await store.GetJobAsync("none" + i, Ct));
                            },
                            Ct
                        )
                    )
            );
            Assert.Equal(3, log.Sent().Count(s => s.StartsWith("CREATE TABLE", StringComparison.Ordinal)));
            AssertSame(["Jobs", "RecurringJobs", "JobHistory"], await TablesAsync(db, "public"));
        });

    // A35 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a35_tables_of_the_other_store_are_refused_and_left_alone() =>
        RqDb.ForEachAsync(async db =>
        {
            string jobs = string.Join(
                ", ",
                JobsColumns
                    .Where(c =>
                        !c.StartsWith("ClaimId", StringComparison.Ordinal)
                        && !c.StartsWith("HeartbeatAt", StringComparison.Ordinal)
                    )
                    .Select(c =>
                    {
                        string[] p = c.Split(':');
                        string type = p[1].StartsWith("character varying", StringComparison.Ordinal)
                            ? "varchar" + p[1][17..]
                            : p[1];
                        return $"\"{p[0]}\" {type}{(p[2] == "NO" ? " NOT NULL" : "")}";
                    })
            );
            await db.ExecAsync($"CREATE TABLE \"Jobs\" ({jobs}, PRIMARY KEY (\"Id\"))");
            await db.ExecAsync(
                "CREATE TABLE \"RecurringJobs\" (\"Id\" varchar(200) NOT NULL PRIMARY KEY, \"JobTypeName\" text NOT NULL, \"CronExpression\" text NOT NULL, \"CreatedAt\" timestamptz NOT NULL)"
            );
            await db.ExecAsync(
                "CREATE TABLE \"JobHistory\" (\"Id\" bigint NOT NULL PRIMARY KEY, \"JobId\" varchar(32) NOT NULL, \"State\" integer NOT NULL, \"Timestamp\" timestamptz NOT NULL)"
            );
            await db.ExecAsync(
                "INSERT INTO \"Jobs\" (\"Id\", \"JobTypeName\", \"State\", \"CreatedAt\", \"RetryCount\", \"MaxRetries\") VALUES ('old', 'T', 1, now(), 0, 3)"
            );
            await db.ExecAsync("INSERT INTO \"RecurringJobs\" VALUES ('r', 'T', '* * * * *', now())");
            string before = (
                await db.TextAsync(
                    "SELECT (SELECT count(*) FROM \"Jobs\") || ':' || (SELECT \"State\" FROM \"Jobs\") || ':' || (SELECT count(*) FROM \"RecurringJobs\") || ':' || (SELECT count(*) FROM \"JobHistory\")"
                )
            )!;
            Assert.Equal("1:1:1:0", before);

            DatabaseJobStorage explicitStore = Js.Store(db);
            InvalidOperationException e1 = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                explicitStore.EnsureCreatedAsync(Ct)
            );
            Assert.Contains("TablePrefix", e1.Message);
            Assert.Contains("Schema", e1.Message);

            DatabaseJobStorage autoStore = Js.Store(db, auto: true);
            InvalidOperationException e2 = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                autoStore.GetJobAsync("old", Ct)
            );
            Assert.Contains("TablePrefix", e2.Message);
            Assert.Contains("Schema", e2.Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() => autoStore.CreateJobAsync(Js.Job("new"), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                autoStore.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow, Ct)
            );

            Assert.Equal(
                before,
                await db.TextAsync(
                    "SELECT (SELECT count(*) FROM \"Jobs\") || ':' || (SELECT \"State\" FROM \"Jobs\") || ':' || (SELECT count(*) FROM \"RecurringJobs\") || ':' || (SELECT count(*) FROM \"JobHistory\")"
                )
            );
            Assert.DoesNotContain(
                await ColumnsAsync(db, "public", "Jobs"),
                c => c.StartsWith("ClaimId", StringComparison.Ordinal)
            );
        });

    // A32 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a32_the_store_logs_to_jobs_storage_and_its_commands_to_the_data_logger() =>
        RqDb.ForEachAsync(async db =>
        {
            JsFactory factory = new();
            DatabaseJobStorage store = Js.Registered(db, factory, null, s => s.AutoCreateTables = true);
            Assert.Null(await store.GetJobAsync("x", Ct));
            Assert.Contains(
                factory.Of("Jobs.Storage").Lines(LogLevel.Information),
                l => l.Contains("tables created", StringComparison.OrdinalIgnoreCase)
            );
            Assert.Contains(
                factory.Of("Darkraise.Data.DbContext").Sent(),
                s => s.StartsWith("CREATE TABLE", StringComparison.Ordinal)
            );
            Assert.Contains(factory.Of("Darkraise.Data.DbContext").Sent(), s => s.StartsWith("SELECT", StringComparison.Ordinal));

            // A host's UseLogger replaces the command logger.
            JsFactory second = new();
            RqLog own = new();
            DatabaseJobStorage replaced = Js.Registered(db, second, o => o.UseLogger(own), s => s.TablePrefix = "p2_");
            Assert.True(await replaced.EnsureCreatedAsync(Ct));
            Assert.Null(await replaced.GetJobAsync("x", Ct));
            Assert.NotEmpty(own.Sent());
            Assert.Empty(second.Of("Darkraise.Data.DbContext").Sent());
            Assert.Contains(
                second.Of("Jobs.Storage").Lines(LogLevel.Information),
                l => l.Contains("tables created", StringComparison.OrdinalIgnoreCase)
            );
        });

    // A34 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a34_retries_are_on_by_default_and_off_with_a_count_of_zero() =>
        RqDb.ForEachAsync(async db =>
        {
            DatabaseJobStorage retrying = Js.Registered(db, null, null, null);
            Assert.True(await retrying.EnsureCreatedAsync(Ct));
            RqLog plainLog = new();
            DatabaseJobStorage plain = Js.Registered(
                db,
                null,
                o =>
                {
                    o.EnableRetryOnFailure(0);
                    o.UseLogger(plainLog);
                },
                null
            );
            await db.ExecAsync("CREATE SEQUENCE qa_seq");
            await db.ExecAsync(
                "CREATE FUNCTION qa_transient() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF COALESCE(NEW.\"LastError\", '') = 'transient' AND nextval('qa_seq') = 1 THEN RAISE EXCEPTION 'serialization' USING ERRCODE = '40001'; END IF; RETURN NEW; END $$"
            );
            await db.ExecAsync(
                "CREATE TRIGGER qa_transient BEFORE UPDATE ON \"Jobs\" FOR EACH ROW EXECUTE FUNCTION qa_transient()"
            );

            JobRecord job = await Js.ClaimedAsync(retrying, "a34");
            job.State = JobState.Failed;
            job.LastError = "transient";
            Assert.True(await retrying.UpdateJobAsync(job, JobState.Processing, Ct));
            Assert.Equal("transient", (await retrying.GetJobAsync("a34", Ct))!.LastError);
            Assert.Equal("2", await db.TextAsync("SELECT last_value FROM qa_seq"));

            await db.ExecAsync("ALTER SEQUENCE qa_seq RESTART");
            await retrying.CreateJobAsync(Js.Job("a34-b"), Ct);
            JobRecord second = (await plain.FetchNextJobAsync("srv", Ct))!;
            Assert.Equal("a34-b", second.Id);
            second.State = JobState.Failed;
            second.LastError = "transient";
            await Assert.ThrowsAnyAsync<Exception>(() => plain.UpdateJobAsync(second, JobState.Processing, Ct));
            JobRecord stored = (await plain.GetJobAsync("a34-b", Ct))!;
            Assert.Equal(JobState.Processing, stored.State);
            Assert.Null(stored.LastError);
        });

    // A31 / A12 / A13 --------------------------------------------------------------------------------------------------

    private static async Task<List<(string Member, string[] Sent)>> TraceAllMembersAsync(RqDb db, RqLog log)
    {
        DatabaseJobStorage store = await Js.FreshAsync(db, log);
        List<(string, string[])> trace = [];
        async Task Step(string name, Func<Task> act)
        {
            log.Clear();
            await act();
            trace.Add((name, log.Sent()));
        }

        await Step("Create", () => store.CreateJobAsync(Js.Job("t1", second: 1), Ct));
        await store.CreateJobAsync(Js.Job("t2", second: 2), Ct);
        await store.CreateJobAsync(Js.Job("t3", second: 3), Ct);
        await Step("Get", () => store.GetJobAsync("t1", Ct));
        JobRecord claimed = null!;
        await Step("Fetch", async () => claimed = (await store.FetchNextJobAsync("srv", Ct))!);
        // Update: to Processing with a claim, to another state with a claim.
        claimed.RetryCount = 1;
        await Step(
            "UpdateProcessingWithClaim",
            async () => Assert.True(await store.UpdateJobAsync(claimed, JobState.Processing, Ct))
        );
        await Step("Renew", async () => Assert.True(await store.RenewClaimAsync(claimed, Js.Base.AddHours(1), Ct)));
        claimed.State = JobState.Succeeded;
        claimed.CompletedAt = Js.Base;
        await Step("UpdateOtherWithClaim", async () => Assert.True(await store.UpdateJobAsync(claimed, JobState.Processing, Ct)));
        // Without a claim.
        JobRecord noClaim = Js.Job("nc", JobState.Processing);
        noClaim.StartedAt = Js.Base;
        await store.CreateJobAsync(noClaim, Ct);
        JobRecord nc = (await store.GetJobAsync("nc", Ct))!;
        await Step("UpdateProcessingNoClaim", async () => Assert.True(await store.UpdateJobAsync(nc, JobState.Processing, Ct)));
        nc.State = JobState.Failed;
        await Step("UpdateOtherNoClaim", async () => Assert.True(await store.UpdateJobAsync(nc, JobState.Processing, Ct)));
        await Step("GetByState", () => store.GetJobsByStateAsync(JobState.Enqueued, 0, 10, Ct));
        JobRecord sched = Js.Job("sc", JobState.Scheduled);
        sched.ScheduledAt = Js.Base;
        await store.CreateJobAsync(sched, Ct);
        await Step("GetDue", () => store.GetDueScheduledJobsAsync(Js.Base.AddHours(1), Ct));
        await Step(
            "FetchAndEnqueue",
            async () => Assert.Single(await store.FetchAndEnqueueDueScheduledJobsAsync(Js.Base.AddHours(1), Ct))
        );
        await Step("GetRetry", () => store.GetJobsReadyForRetryAsync(Js.Base, Ct));
        await Step("GetContinuations", () => store.GetContinuationsAsync("t1", Ct));
        await Step("Statistics", () => store.GetStatisticsAsync(Ct));
        await Step("UpsertNew", () => store.UpsertRecurringJobAsync(Js.Recurring("r", Js.Base), Ct));
        await Step("UpsertExisting", () => store.UpsertRecurringJobAsync(Js.Recurring("r", Js.Base), Ct));
        await Step("GetRecurring", () => store.GetRecurringJobAsync("r", Ct));
        await Step("GetAllRecurring", () => store.GetAllRecurringJobsAsync(Ct));
        await Step(
            "AdvanceNonNull",
            async () =>
                Assert.True(await store.TryAdvanceRecurringJobAsync(Js.Recurring("r", Js.Base.AddMinutes(1)), Js.Base, Ct))
        );
        await store.UpsertRecurringJobAsync(Js.Recurring("rn", null), Ct);
        await Step(
            "AdvanceNull",
            async () => Assert.True(await store.TryAdvanceRecurringJobAsync(Js.Recurring("rn", Js.Base), null, Ct))
        );
        await Step("DeleteRecurring", () => store.DeleteRecurringJobAsync("r", Ct));
        await Step(
            "AddHistory",
            () => store.AddHistoryEntryAsync("t1", new JobHistoryEntry { State = JobState.Enqueued, Timestamp = Js.Base }, Ct)
        );
        await Step("GetHistory", () => store.GetJobHistoryAsync("t1", Ct));
        // Requeue with and without a claim.
        JobRecord withClaim = Js.Job("rq1", JobState.Processing);
        withClaim.StartedAt = Js.Base;
        withClaim.HeartbeatAt = Js.Base;
        withClaim.ClaimId = "cc";
        await store.CreateJobAsync(withClaim, Ct);
        await Step("RequeueWithClaim", async () => Assert.Single(await store.RequeueAbandonedJobsAsync(Js.Base.AddHours(1), Ct)));
        JobRecord withoutClaim = Js.Job("rq2", JobState.Processing);
        withoutClaim.StartedAt = Js.Base;
        await store.CreateJobAsync(withoutClaim, Ct);
        await Step(
            "RequeueWithoutClaim",
            async () => Assert.Single(await store.RequeueAbandonedJobsAsync(Js.Base.AddHours(1), Ct))
        );
        await Step("Purge", async () => Assert.Equal(1, await store.PurgeJobsAsync(Js.Base.AddDays(1), Js.Base.AddDays(1), Ct)));
        await Step("Delete", () => store.DeleteJobAsync("t2", Ct));
        return trace;
    }

    [Fact]
    public Task a12_a13_a31_statement_texts_and_transactions() =>
        RqDb.ForEachAsync(async db =>
        {
            RqLog log = new();
            List<(string Member, string[] Sent)> trace = await TraceAllMembersAsync(db, log);
            string dump = string.Join("\n", trace.Select(t => t.Member + ": " + string.Join(" ;; ", t.Sent)));
            static string[] Statements(string[] sent) =>
                [
                    .. sent.SelectMany(trip => trip.Split("; "))
                        .Select(text => text.Split(" [Parameters")[0].Trim())
                        .Where(text =>
                            !text.StartsWith("SAVEPOINT", StringComparison.Ordinal)
                            && !text.StartsWith("RELEASE", StringComparison.Ordinal)
                        ),
                ];

            foreach ((string member, string[] sent) in trace)
            {
                foreach (
                    string text in Statements(sent)
                        .Where(s =>
                            s.StartsWith("UPDATE", StringComparison.Ordinal) || s.StartsWith("DELETE", StringComparison.Ordinal)
                        )
                )
                {
                    Assert.False(
                        System.Text.RegularExpressions.Regex.IsMatch(
                            text,
                            @"FROM\s*\(\s*SELECT",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase
                        ),
                        $"{member}: keyed form: {text}"
                    );
                    Assert.DoesNotContain("'", text);
                    Assert.True(
                        text.StartsWith("UPDATE \"", StringComparison.Ordinal)
                            || text.StartsWith("DELETE FROM \"", StringComparison.Ordinal),
                        text
                    );
                }
            }
            string[] conditional =
            [
                "Fetch",
                "UpdateProcessingWithClaim",
                "UpdateOtherWithClaim",
                "UpdateProcessingNoClaim",
                "UpdateOtherNoClaim",
                "Renew",
                "FetchAndEnqueue",
                "AdvanceNonNull",
                "AdvanceNull",
                "RequeueWithClaim",
                "RequeueWithoutClaim",
                "Purge",
            ];
            foreach (string member in conditional)
                Assert.True(
                    Statements(trace.Single(t => t.Member == member).Sent)
                        .Any(s =>
                            s.StartsWith("UPDATE", StringComparison.Ordinal) || s.StartsWith("DELETE", StringComparison.Ordinal)
                        ),
                    $"{member} sent no UPDATE or DELETE:\n{dump}"
                );

            // A31: transactions.
            foreach ((string member, string[] sent) in trace)
            {
                int begins = sent.Count(s => s.StartsWith("BEGIN", StringComparison.Ordinal));
                int commits = sent.Count(s => s.StartsWith("COMMIT", StringComparison.Ordinal));
                if (member is "Purge" or "UpdateProcessingWithClaim" or "UpdateProcessingNoClaim")
                {
                    Assert.True(begins == 1 && commits == 1, $"{member}: {begins} BEGIN, {commits} COMMIT:\n{dump}");
                    int open = Array.FindIndex(sent, s => s.StartsWith("BEGIN", StringComparison.Ordinal));
                    int close = Array.FindIndex(sent, open, s => s.StartsWith("COMMIT", StringComparison.Ordinal));
                    string[] inside = Statements(sent[(open + 1)..close]);
                    Assert.True(inside.Length <= 2, $"{member}: {inside.Length} statements in the transaction:\n{dump}");
                    if (member == "Purge")
                    {
                        Assert.Equal(2, inside.Length);
                        Assert.All(inside, s => Assert.StartsWith("DELETE FROM", s, StringComparison.Ordinal));
                    }
                    else
                    {
                        Assert.StartsWith("UPDATE", inside[0], StringComparison.Ordinal);
                        Assert.StartsWith("SELECT", inside[1], StringComparison.Ordinal);
                    }
                }
                else
                    Assert.True(begins == 0 && commits == 0, $"{member} began a transaction:\n{dump}");
            }
        });
}

public sealed class DataJobStorageAcceptanceHosts
{
    private static CancellationToken Ct => Js.Ct;

    private static ServiceContainer Server(RqDb db, string name)
    {
        ServiceContainer container = new();
        container
            .AddJobs(o =>
            {
                o.PollingInterval = TimeSpan.FromMilliseconds(100);
                o.SchedulePollingInterval = TimeSpan.FromMilliseconds(200);
                o.WorkerCount = 4;
                o.ServerName = name;
            })
            .UseDatabaseStorage(o => o.UsePostgres(db.Source), s => s.AutoCreateTables = true)
            .AddJob<QaCountJob>();
        return container;
    }

    // A24 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a24_a_job_server_runs_jobs_and_two_servers_run_each_job_once() =>
        RqDb.ForEachAsync(async db =>
        {
            QaCountJob.Runs.Clear();
            await using ServiceContainer one = Server(db, "server-one");
            await using ServiceContainer two = Server(db, "server-two");
            IJobStorage storage = one.GetRequiredService<IJobStorage>();
            IJobClient client = one.GetRequiredService<IJobClient>();

            // One server, one job, to Succeeded.
            IJobServer first = one.GetRequiredService<IJobServer>();
            string single = await client.EnqueueAsync<QaCountJob>();
            await first.StartAsync(Ct);
            JobRecord? job = await WaitAsync(storage, single);
            Assert.Equal(JobState.Succeeded, job!.State);
            Assert.Null(job.ClaimId);

            // Two servers, 50 jobs, each run once.
            IJobServer second = two.GetRequiredService<IJobServer>();
            await second.StartAsync(Ct);
            List<string> ids = [];
            for (int i = 0; i < 50; i++)
                ids.Add(await client.EnqueueAsync<QaCountJob>());
            foreach (string id in ids)
                Assert.Equal(JobState.Succeeded, (await WaitAsync(storage, id))!.State);
            await second.StopAsync();
            await first.StopAsync();

            // The executor writes the Succeeded history entry after the state: the stop waits for it.
            IReadOnlyList<JobHistoryEntry> history = await storage.GetJobHistoryAsync(single, Ct);
            Assert.Contains(history, h => h.State == JobState.Enqueued);
            Assert.Contains(history, h => h.State == JobState.Processing);
            Assert.Equal(JobState.Succeeded, history[^1].State);

            foreach (string id in ids.Append(single))
                Assert.Equal(1, QaCountJob.Runs.GetValueOrDefault(id));
            Assert.Equal(51, QaCountJob.Runs.Count);
            string?[] servers =
            [
                .. (await Task.WhenAll(ids.Select(id => storage.GetJobAsync(id, Ct)))).Select(j => j!.ServerName),
            ];
            Assert.All(servers, s => Assert.Contains(s, new[] { "server-one", "server-two" }));
        });

    private static async Task<JobRecord?> WaitAsync(IJobStorage storage, string id)
    {
        DateTime limit = DateTime.UtcNow.AddSeconds(60);
        JobRecord? job = null;
        while (DateTime.UtcNow < limit)
        {
            job = await storage.GetJobAsync(id, Ct);
            if (job?.State is JobState.Succeeded or JobState.Failed)
                return job;
            await Task.Delay(50, Ct);
        }
        return job;
    }

    // A29 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public Task a29_nothing_the_store_adds_to_a_message_or_a_log_holds_a_value() =>
        RqDb.ForEachAsync(async db =>
        {
            JsFactory factory = new();
            DatabaseJobStorage store = Js.Registered(db, factory, null, s => s.AutoCreateTables = true);
            List<string> messages = [];

            // Characters PostgreSQL cannot store: a debug line.
            JobRecord job = Js.Job("secret-job-29");
            job.LastError = "secret-error-29\0";
            await store.CreateJobAsync(job, Ct);

            // Lost races: a debug line. A trigger that skips every update makes every claim lose.
            await db.ExecAsync("CREATE FUNCTION qa_skip() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$");
            await db.ExecAsync("CREATE TRIGGER qa_skip BEFORE UPDATE ON \"Jobs\" FOR EACH ROW EXECUTE FUNCTION qa_skip()");
            for (int i = 0; i < 40; i++)
                await store.CreateJobAsync(Js.Job("secret-job-29-" + i, second: i), Ct);
            Assert.Null(await store.FetchNextJobAsync("secret-server-29", Ct));
            await db.ExecAsync("DROP TRIGGER qa_skip ON \"Jobs\"");

            // Upsert giving up: an exception.
            await db.ExecAsync(
                "CREATE FUNCTION qa_dup() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'dup' USING ERRCODE = '23505'; END $$"
            );
            await db.ExecAsync("CREATE TRIGGER qa_dup BEFORE INSERT ON \"RecurringJobs\" FOR EACH ROW EXECUTE FUNCTION qa_dup()");
            Exception gaveUp = await Assert.ThrowsAnyAsync<Exception>(() =>
                store.UpsertRecurringJobAsync(Js.Recurring("secret-rec-29", Js.Base), Ct)
            );
            messages.Add(gaveUp.Message);

            // A batch stopping midway: a warning.
            await db.ExecAsync("DROP TRIGGER qa_dup ON \"RecurringJobs\"");
            await db.ExecAsync("DELETE FROM \"Jobs\"");
            for (int i = 1; i <= 3; i++)
            {
                JobRecord p = Js.Job("secret-p" + i, JobState.Processing, i);
                p.StartedAt = Js.Base;
                p.HeartbeatAt = Js.Base;
                p.ClaimId = "secret-claim" + i;
                await store.CreateJobAsync(p, Ct);
            }
            await db.ExecAsync(
                "CREATE FUNCTION qa_fail() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF OLD.\"Id\" = 'secret-p2' THEN RAISE EXCEPTION 'x' USING ERRCODE = 'P0001'; END IF; RETURN NEW; END $$"
            );
            await db.ExecAsync("CREATE TRIGGER qa_fail BEFORE UPDATE ON \"Jobs\" FOR EACH ROW EXECUTE FUNCTION qa_fail()");
            Assert.Single(await store.RequeueAbandonedJobsAsync(Js.Base.AddDays(1), Ct));
            await db.ExecAsync("DROP TRIGGER qa_fail ON \"Jobs\"");

            string[] lines =
            [
                .. factory
                    .Of("Jobs.Storage")
                    .Lines(LogLevel.Debug)
                    .Concat(factory.Of("Jobs.Storage").Lines(LogLevel.Information))
                    .Concat(factory.Of("Jobs.Storage").Lines(LogLevel.Warning))
                    .Concat(factory.Of("Jobs.Storage").Lines(LogLevel.Error)),
            ];
            Assert.True(lines.Length >= 4, string.Join("\n", lines));
            foreach (string text in lines.Concat(messages))
            {
                Assert.DoesNotContain("secret", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("2026", text);
                Assert.DoesNotContain("2030", text);
                Assert.DoesNotContain("�", text);
            }
        });
}

public sealed class DataJobStorageAcceptanceGuards
{
    private static string Root => Darkraise.Tests.Testing.Census.CallSiteCensus.RepositoryRoot();

    private static IEnumerable<(string File, int Line, string Text)> CodeLines(string folder, Func<string, bool>? skip = null) =>
        Directory
            .EnumerateFiles(Path.Combine(Root, folder), "*.cs", SearchOption.AllDirectories)
            .Where(f => skip is null || !skip(f.Replace('\\', '/')))
            .SelectMany(f => File.ReadAllLines(f).Select((t, i) => (f, i + 1, t)))
            .Where(x => !x.t.TrimStart().StartsWith("//", StringComparison.Ordinal));

    // A25 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void a25_the_jobs_and_data_modules_stay_apart()
    {
        string[] jobsToData =
        [
            .. CodeLines("src/Darkraise/Jobs", f => f.Contains("/Jobs/Storage/Database/", StringComparison.Ordinal))
                .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Text, @"\bDarkraise\.Data\b"))
                .Select(x => $"{x.File}:{x.Line}"),
        ];
        Assert.Empty(jobsToData);
        string[] dataToJobs =
        [
            .. CodeLines("src/Darkraise/Data")
                .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Text, @"\bDarkraise\.Jobs\b"))
                .Select(x => $"{x.File}:{x.Line}"),
        ];
        Assert.Empty(dataToJobs);

        // The same through the compiled assembly: no member signature or base type of Darkraise.Jobs outside the
        // store's namespace names a Darkraise.Data type, and none of Darkraise.Data names a Darkraise.Jobs type.
        System.Reflection.Assembly assembly = typeof(DatabaseJobStorage).Assembly;
        const System.Reflection.BindingFlags all =
            System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.DeclaredOnly;
        static bool In(Type? t, string ns) =>
            t is not null && ((t.Namespace ?? "") == ns || (t.Namespace ?? "").StartsWith(ns + ".", StringComparison.Ordinal));
        static IEnumerable<Type> Named(System.Reflection.MemberInfo m) =>
            m switch
            {
                System.Reflection.FieldInfo f => [f.FieldType],
                System.Reflection.PropertyInfo p => [p.PropertyType],
                System.Reflection.MethodBase b => b.GetParameters()
                    .Select(p => p.ParameterType)
                    .Concat(b is System.Reflection.MethodInfo mi ? [mi.ReturnType] : []),
                _ => [],
            };
        List<string> breaches = [];
        foreach (Type type in assembly.GetTypes())
        {
            bool jobsOutside = In(type, "Darkraise.Jobs") && !In(type, "Darkraise.Jobs.Storage.Database");
            bool data = In(type, "Darkraise.Data");
            if (!jobsOutside && !data)
                continue;
            foreach (
                Type? referenced in new[] { type.BaseType }
                    .Concat(type.GetInterfaces())
                    .Concat(type.GetMembers(all).SelectMany(Named))
            )
            {
                Type? element = referenced;
                while (element is not null && (element.HasElementType || element.IsGenericType))
                {
                    if (element.IsGenericType && !element.IsGenericTypeDefinition)
                    {
                        foreach (Type arg in element.GetGenericArguments())
                            if ((jobsOutside && In(arg, "Darkraise.Data")) || (data && In(arg, "Darkraise.Jobs")))
                                breaches.Add($"{type.FullName} -> {arg.FullName}");
                        element = element.GetGenericTypeDefinition();
                    }
                    else
                        element = element.GetElementType();
                }
                if ((jobsOutside && In(element, "Darkraise.Data")) || (data && In(element, "Darkraise.Jobs")))
                    breaches.Add($"{type.FullName} -> {element!.FullName}");
            }
        }
        Assert.Empty(breaches);
    }

    // A13 (second half) ------------------------------------------------------------------------------------------------

    [Fact]
    public void a13_the_store_names_no_raw_sql_member()
    {
        string[] raw = ["FromSql", "FromSqlRaw", "SqlQuery", "SqlQueryRaw", "ExecuteSqlAsync", "ExecuteSqlRawAsync"];
        string[] hits =
        [
            .. CodeLines("src/Darkraise/Jobs/Storage/Database")
                .Where(x => raw.Any(r => System.Text.RegularExpressions.Regex.IsMatch(x.Text, @"\b" + r + @"\b")))
                .Select(x => $"{x.File}:{x.Line}"),
        ];
        Assert.Empty(hits);
        System.Reflection.Assembly assembly = typeof(DatabaseJobStorage).Assembly;
        Assert.Contains(assembly.GetTypes(), t => t.Namespace == "Darkraise.Jobs.Storage.Database");
    }

    // A26 --------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(JobRecord), "JobRow")]
    [InlineData(typeof(RecurringJobRecord), "RecurringJobRow")]
    [InlineData(typeof(JobHistoryEntry), "JobHistoryRow")]
    public void a26_every_record_property_has_a_row_property(Type record, string rowName)
    {
        Type row = typeof(DatabaseJobStorage).Assembly.GetType("Darkraise.Jobs.Storage.Database." + rowName)!;
        Assert.NotNull(row);
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance;
        string[] rowProperties = [.. row.GetProperties(flags).Select(p => p.Name)];
        string[] missing = [.. record.GetProperties(flags).Select(p => p.Name).Where(n => !rowProperties.Contains(n))];
        Assert.Empty(missing);
    }

    // A30 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void a30_the_readme_sample_equals_the_test_body_and_docs_are_required()
    {
        string[] readme = File.ReadAllLines(Path.Combine(Root, "src/Darkraise/Jobs/Storage/Database/README.md"));
        int open = Array.FindIndex(readme, l => l.Trim() == "```csharp");
        int close = Array.FindIndex(readme, open + 1, l => l.Trim() == "```");
        Assert.True(open >= 0 && close > open);
        string[] source = File.ReadAllLines(Path.Combine(Root, "tests/Darkraise.Data.Testing/Behaviour/Orm/JobStoreReadme.cs"));
        int start = Array.FindIndex(source, l => l.Trim() == "// README:job-store");
        int end = Array.FindIndex(source, start + 1, l => l.Trim() == "// README:end");
        Assert.True(start >= 0 && end > start);
        string[] body = [.. source[(start + 1)..end]];
        int indent = body.Where(l => l.Trim().Length > 0).Min(l => l.Length - l.TrimStart().Length);
        string[] text = [.. body.Select(l => l.Trim().Length > 0 ? l[indent..].TrimEnd() : "")];
        Assert.Equal(
            text.SkipWhile(l => l.Length == 0).Reverse().SkipWhile(l => l.Length == 0).Reverse(),
            readme[(open + 1)..close]
        );

        Assert.Contains(
            "dotnet_diagnostic.CS1591.severity = error",
            File.ReadAllText(Path.Combine(Root, "src/Darkraise/Jobs/Storage/Database/.editorconfig"))
        );
        Dictionary<string, bool> documented = [];
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, "src/Darkraise/Jobs/Storage/Database"), "*.cs"))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                    lines[i],
                    @"^\s*public\s+(sealed\s+|static\s+|partial\s+|abstract\s+)*(class|record|struct|interface|enum)\s+(\w+)"
                );
                if (!m.Success)
                    continue;
                int j = i - 1;
                while (j >= 0 && lines[j].TrimStart().StartsWith('['))
                    j--;
                bool has = j >= 0 && (lines[j].TrimStart().StartsWith("///", StringComparison.Ordinal));
                documented[m.Groups[3].Value] = documented.GetValueOrDefault(m.Groups[3].Value) || has;
            }
        }
        Assert.Contains("DatabaseJobStorage", documented.Keys);
        Assert.Contains("DatabaseJobStorageOptions", documented.Keys);
        Assert.Contains("JobStorageContext", documented.Keys);
        Assert.Contains("DatabaseJobStorageRegistration", documented.Keys);
        Assert.Empty(documented.Where(d => !d.Value).Select(d => d.Key));
    }
}
