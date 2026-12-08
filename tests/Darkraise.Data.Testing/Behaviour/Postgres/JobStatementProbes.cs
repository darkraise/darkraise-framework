#if DATA_DRIVER_POSTGRES
using System.Data;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// What the job store's statements (JobStatements) do on a server, which the store is built on (job storage spec §5):
// each conditional write changes exactly the row its predicate names, the bounded reads are served by their indexes,
// and a transaction of the store takes one savepoint per conditional write.
public static class JobStatementProbes
{
    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    public static async Task Jobs_statements_change_the_rows_their_predicates_name(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using JobStorageContext db = Context(scope);
        await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        await UpdateJobAsync(scope, db, cancellation).ConfigureAwait(false);
        await LaterHeartbeatAsync(scope, db, cancellation).ConfigureAwait(false);
        await ClaimAsync(scope, db, cancellation).ConfigureAwait(false);
        await RenewAsync(scope, db, cancellation).ConfigureAwait(false);
        await EnqueueScheduledAsync(scope, db, cancellation).ConfigureAwait(false);
        await UpdateRecurringAsync(scope, db, cancellation).ConfigureAwait(false);
        await AdvanceRecurringAsync(scope, db, cancellation).ConfigureAwait(false);
        await RequeueAsync(scope, db, cancellation).ConfigureAwait(false);
        await DeletePurgedJobsAsync(scope, db, cancellation).ConfigureAwait(false);
        await DeleteHistoryWithoutJobAsync(scope, db, cancellation).ConfigureAwait(false);
    }

    public static async Task Jobs_bounded_reads_use_their_indexes(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new ProbeLog();
        await using JobStorageContext db = Context(scope, log);
        await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        // Ten thousand jobs in the proportions of a busy store, each state's time column spread around or before Now.
        const string now = "TIMESTAMPTZ '2031-02-03 04:05:06+00'";
        await SeedJobsAsync(scope, JobState.Succeeded, 4000, "CompletedAt", $"{now} - i * interval '864 seconds'", cancellation)
            .ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Enqueued, 2000, null, null, cancellation).ConfigureAwait(false);
        string aroundNow = $"{now} - interval '5 days' + i * interval '576 seconds'";
        await SeedJobsAsync(scope, JobState.Scheduled, 1500, "ScheduledAt", aroundNow, cancellation).ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Failed, 1500, "NextRetryAt", aroundNow, cancellation).ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Processing, 500, "HeartbeatAt", $"{now} - i * interval '14.4 seconds'", cancellation)
            .ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Deleted, 300, null, null, cancellation).ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Cancelled, 200, null, null, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync("ANALYZE \"Jobs\"", cancellation).ConfigureAwait(false);

        List<JobRow> oldest = await JobStatements.OldestEnqueued(db, 8).ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(8, oldest.Count, "the oldest enqueued jobs read");
        string oldestPlan = await PlanAsync(scope, log.LastSql, [p => p.Add((int)JobState.Enqueued), p => p.Add(8)], cancellation)
            .ConfigureAwait(false);
        UsesIndex(oldestPlan, "IX_Jobs_State_CreatedAt_Id", "OldestEnqueued");

        List<JobRow> due = await JobStatements.DueScheduled(db, Now).Take(1000).ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(750, due.Count, "the due scheduled jobs read");
        string duePlan = await PlanAsync(
                scope,
                log.LastSql,
                [p => p.Add((int)JobState.Scheduled), p => p.Add(Now), p => p.Add(1000)],
                cancellation
            )
            .ConfigureAwait(false);
        UsesIndex(duePlan, "IX_Jobs_State_ScheduledAt", "DueScheduled");

        List<JobRow> retry = await JobStatements
            .ReadyForRetry(db, Now)
            .Take(1000)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(750, retry.Count, "the jobs ready for a retry read");
        string retryPlan = await PlanAsync(
                scope,
                log.LastSql,
                [p => p.Add((int)JobState.Failed), p => p.Add(Now), p => p.Add(1000)],
                cancellation
            )
            .ConfigureAwait(false);
        UsesIndex(retryPlan, "IX_Jobs_State_NextRetryAt", "ReadyForRetry");

        DateTime hourAgo = Now.AddHours(-1);
        List<JobRow> abandoned = await JobStatements
            .Abandoned(db, hourAgo)
            .Take(1000)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(251, abandoned.Count, "the abandoned jobs read");
        string abandonedPlan = await PlanAsync(
                scope,
                log.LastSql,
                [p => p.Add((int)JobState.Processing), p => p.Add(hourAgo), p => p.Add(1000)],
                cancellation
            )
            .ConfigureAwait(false);
        UsesIndex(abandonedPlan, "IX_Jobs_State_", "Abandoned");

        // The purge read is a disjunction over four states ordered by Id: the primary key and a bitmap over
        // (State, CompletedAt) both serve it, so its plan only has to be one the server makes.
        DateTime monthAgo = Now.AddDays(-30);
        List<string> purge = await JobStatements
            .PurgeCandidates(db, monthAgo, monthAgo)
            .Take(1000)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(1000, purge.Count, "the purge candidates read");
        string purgePlan = await PlanAsync(
                scope,
                log.LastSql,
                [
                    p => p.Add((int)JobState.Succeeded),
                    p => p.Add(monthAgo),
                    p => p.Add((int)JobState.Failed),
                    p => p.Add(monthAgo),
                    p => p.Add((int)JobState.Cancelled),
                    p => p.Add(monthAgo),
                    p => p.Add((int)JobState.Deleted),
                    p => p.Add(1000),
                ],
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(purgePlan.Contains("\"Jobs\"", StringComparison.Ordinal), $"PurgeCandidates has a plan: {purgePlan}");
    }

    public static async Task Jobs_transactions_take_at_most_two_savepoints(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using (JobStorageContext creating = Context(scope))
            await creating.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        JobRow purged = Job("purged", JobState.Deleted);
        JobRow claimed = Job("claimed", JobState.Processing);
        claimed.ClaimId = "claim-a";
        await SeedAsync(scope, cancellation, purged, claimed).ConfigureAwait(false);
        await SeedHistoryAsync(scope, cancellation, "purged").ConfigureAwait(false);

        var purgeLog = new ProbeLog();
        await using (JobStorageContext db = Context(scope, purgeLog))
        {
            IDbContextTransaction transaction = await db
                .Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                string[] ids = ["purged"];
                int jobs = await JobStatements.DeletePurgedJobsAsync(db, ids, Now, Now, cancellation).ConfigureAwait(false);
                Check.Equal(1, jobs, "the jobs the purge transaction deleted");
                int entries = await JobStatements.DeleteHistoryWithoutJobAsync(db, ids, cancellation).ConfigureAwait(false);
                Check.Equal(1, entries, "the history entries the purge transaction deleted");
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            }
        }
        Check.Equal(2, SavepointsOfOneTransaction(purgeLog.Statements), "the savepoints of the purge transaction");

        var updateLog = new ProbeLog();
        await using (JobStorageContext db = Context(scope, updateLog))
        {
            IDbContextTransaction transaction = await db
                .Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                JobRow values = Full("claimed", JobState.Processing);
                values.ClaimId = "claim-a";
                int updated = await JobStatements
                    .UpdateJobAsync(db, values, JobState.Processing, cancellation)
                    .ConfigureAwait(false);
                Check.Equal(1, updated, "the jobs the update transaction changed");
                JobRow? read = await JobAsync(db, "claimed", cancellation).ConfigureAwait(false);
                Check.Equal(Describe(values), Describe(read), "the job read inside the update transaction");
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            }
        }
        Check.Equal(1, SavepointsOfOneTransaction(updateLog.Statements), "the savepoints of the update transaction");
    }

    private static async Task UpdateJobAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        JobRow held = Job("update-held", JobState.Processing);
        held.ClaimId = "claim-a";
        held.HeartbeatAt = Now;
        JobRow other = Job("update-other", JobState.Processing);
        other.ClaimId = "claim-b";
        other.HeartbeatAt = Now;
        JobRow unclaimed = Job("update-unclaimed", JobState.Enqueued);
        JobRow claimed = Job("update-claimed", JobState.Enqueued);
        claimed.ClaimId = "claim-c";
        await SeedAsync(scope, cancellation, held, other, unclaimed, claimed).ConfigureAwait(false);

        JobRow values = Full("update-held", JobState.Succeeded);
        values.ClaimId = "claim-a";
        Check.Equal(
            1,
            await JobStatements.UpdateJobAsync(db, values, JobState.Processing, cancellation).ConfigureAwait(false),
            "an update by the claim's holder"
        );
        // A state other than Processing ends the claim.
        values.ClaimId = null;
        values.HeartbeatAt = null;
        await HoldsAsync(db, values, "the job its holder updated", cancellation).ConfigureAwait(false);

        JobRow refused = Full("update-other", JobState.Succeeded);
        refused.ClaimId = "claim-a";
        Check.Equal(
            0,
            await JobStatements.UpdateJobAsync(db, refused, JobState.Processing, cancellation).ConfigureAwait(false),
            "an update under another claim"
        );
        await HoldsAsync(db, other, "the job another claim holds", cancellation).ConfigureAwait(false);

        JobRow scheduled = Full("update-unclaimed", JobState.Scheduled);
        scheduled.ClaimId = null;
        Check.Equal(
            1,
            await JobStatements.UpdateJobAsync(db, scheduled, JobState.Enqueued, cancellation).ConfigureAwait(false),
            "an update of an unclaimed job"
        );
        scheduled.HeartbeatAt = null;
        await HoldsAsync(db, scheduled, "the unclaimed job updated", cancellation).ConfigureAwait(false);

        JobRow late = Full("update-claimed", JobState.Scheduled);
        late.ClaimId = null;
        Check.Equal(
            0,
            await JobStatements.UpdateJobAsync(db, late, JobState.Enqueued, cancellation).ConfigureAwait(false),
            "an update without a claim of a claimed job"
        );
        await HoldsAsync(db, claimed, "the claimed job", cancellation).ConfigureAwait(false);
    }

    // An update to Processing keeps the later heartbeat of the stored and the given one, a null yielding the other.
    private static async Task LaterHeartbeatAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        DateTime later = Now.AddSeconds(1);
        (string Id, DateTime? Stored, DateTime? Given, DateTime? Expected)[] cases =
        [
            ("heartbeat-none", null, null, null),
            ("heartbeat-given", null, Now, Now),
            ("heartbeat-stored", Now, null, Now),
            ("heartbeat-newer", Now, later, later),
            ("heartbeat-older", later, Now, later),
        ];
        foreach ((string id, DateTime? stored, DateTime? given, DateTime? expected) in cases)
        {
            JobRow seeded = Job(id, JobState.Processing);
            seeded.ClaimId = "claim-h";
            seeded.HeartbeatAt = stored;
            await SeedAsync(scope, cancellation, seeded).ConfigureAwait(false);

            JobRow values = Full(id, JobState.Processing);
            values.ClaimId = "claim-h";
            values.HeartbeatAt = given;
            Check.Equal(
                1,
                await JobStatements.UpdateJobAsync(db, values, JobState.Processing, cancellation).ConfigureAwait(false),
                $"an update to Processing of {id}"
            );
            values.HeartbeatAt = expected;
            await HoldsAsync(db, values, id, cancellation).ConfigureAwait(false);
        }
    }

    private static async Task ClaimAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        JobRow free = Job("claim-free", JobState.Enqueued);
        free.RetryCount = 2;
        JobRow retried = Job("claim-retried", JobState.Enqueued);
        retried.RetryCount = 3;
        await SeedAsync(scope, cancellation, free, retried).ConfigureAwait(false);

        Check.Equal(
            1,
            await JobStatements.ClaimAsync(db, "claim-free", 2, Now, "server-a", "claim-a", cancellation).ConfigureAwait(false),
            "a claim of the job as it was read"
        );
        free.State = JobState.Processing;
        free.StartedAt = Now;
        free.ServerName = "server-a";
        free.ClaimId = "claim-a";
        free.HeartbeatAt = Now;
        await HoldsAsync(db, free, "the claimed job", cancellation).ConfigureAwait(false);

        Check.Equal(
            0,
            await JobStatements
                .ClaimAsync(db, "claim-retried", 2, Now, "server-a", "claim-a", cancellation)
                .ConfigureAwait(false),
            "a claim of a job retried since it was read"
        );
        await HoldsAsync(db, retried, "the job retried since it was read", cancellation).ConfigureAwait(false);
    }

    private static async Task RenewAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        JobRow held = Job("renew-held", JobState.Processing);
        held.ClaimId = "claim-a";
        held.HeartbeatAt = Now;
        JobRow other = Job("renew-other", JobState.Processing);
        other.ClaimId = "claim-b";
        other.HeartbeatAt = Now;
        await SeedAsync(scope, cancellation, held, other).ConfigureAwait(false);

        DateTime renewed = Now.AddMinutes(1);
        Check.Equal(
            1,
            await JobStatements.RenewAsync(db, "renew-held", "claim-a", renewed, cancellation).ConfigureAwait(false),
            "a renewal by the claim's holder"
        );
        held.HeartbeatAt = renewed;
        await HoldsAsync(db, held, "the renewed job", cancellation).ConfigureAwait(false);

        Check.Equal(
            0,
            await JobStatements.RenewAsync(db, "renew-other", "claim-a", renewed, cancellation).ConfigureAwait(false),
            "a renewal under another claim"
        );
        await HoldsAsync(db, other, "the job another claim holds", cancellation).ConfigureAwait(false);
    }

    private static async Task EnqueueScheduledAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        JobRow due = Job("scheduled-due", JobState.Scheduled);
        due.ScheduledAt = Now;
        JobRow early = Job("scheduled-early", JobState.Scheduled);
        early.ScheduledAt = Now.AddSeconds(1);
        await SeedAsync(scope, cancellation, due, early).ConfigureAwait(false);

        Check.Equal(
            1,
            await JobStatements.EnqueueScheduledAsync(db, "scheduled-due", Now, cancellation).ConfigureAwait(false),
            "the transition of a due job"
        );
        due.State = JobState.Enqueued;
        await HoldsAsync(db, due, "the due job", cancellation).ConfigureAwait(false);

        Check.Equal(
            0,
            await JobStatements.EnqueueScheduledAsync(db, "scheduled-early", Now, cancellation).ConfigureAwait(false),
            "the transition of a job not yet due"
        );
        await HoldsAsync(db, early, "the job not yet due", cancellation).ConfigureAwait(false);
    }

    private static async Task UpdateRecurringAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        RecurringJobRow stored = Recurring("recurring-stored", Now);
        RecurringJobRow other = Recurring("recurring-other", Now);
        await SeedRecurringAsync(scope, cancellation, stored, other).ConfigureAwait(false);

        RecurringJobRow values = FullRecurring("recurring-stored");
        Check.Equal(
            1,
            await JobStatements.UpdateRecurringAsync(db, values, cancellation).ConfigureAwait(false),
            "an update of a stored recurring job"
        );
        await HoldsAsync(db, values, "the recurring job updated", cancellation).ConfigureAwait(false);

        Check.Equal(
            0,
            await JobStatements.UpdateRecurringAsync(db, FullRecurring("recurring-missing"), cancellation).ConfigureAwait(false),
            "an update of a recurring job that is not stored"
        );
        await HoldsAsync(db, other, "the other recurring job", cancellation).ConfigureAwait(false);
    }

    private static async Task AdvanceRecurringAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        RecurringJobRow due = Recurring("advance-due", Now);
        RecurringJobRow moved = Recurring("advance-moved", Now.AddMinutes(1));
        RecurringJobRow unset = Recurring("advance-unset", null);
        await SeedRecurringAsync(scope, cancellation, due, moved, unset).ConfigureAwait(false);

        RecurringJobRow values = FullRecurring("advance-due");
        Check.Equal(
            1,
            await JobStatements.AdvanceRecurringAsync(db, values, Now, cancellation).ConfigureAwait(false),
            "an advance from the next execution read"
        );
        await HoldsAsync(db, values, "the recurring job advanced", cancellation).ConfigureAwait(false);

        Check.Equal(
            0,
            await JobStatements
                .AdvanceRecurringAsync(db, FullRecurring("advance-moved"), Now, cancellation)
                .ConfigureAwait(false),
            "an advance of a recurring job that moved"
        );
        await HoldsAsync(db, moved, "the recurring job that moved", cancellation).ConfigureAwait(false);

        RecurringJobRow first = FullRecurring("advance-unset");
        Check.Equal(
            1,
            await JobStatements.AdvanceRecurringAsync(db, first, null, cancellation).ConfigureAwait(false),
            "an advance from no next execution"
        );
        await HoldsAsync(db, first, "the recurring job advanced from no next execution", cancellation).ConfigureAwait(false);
    }

    private static async Task RequeueAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        DateTime before = Now.AddMinutes(-10);
        JobRow silent = Abandoned("requeue-silent", heartbeat: before, started: Now.AddMinutes(-20));
        JobRow alive = Abandoned("requeue-alive", heartbeat: before.AddSeconds(1), started: Now.AddMinutes(-20));
        JobRow neverBeat = Abandoned("requeue-never-beat", heartbeat: null, started: before);
        await SeedAsync(scope, cancellation, silent, alive, neverBeat).ConfigureAwait(false);

        foreach (JobRow abandoned in new[] { silent, neverBeat })
        {
            Check.Equal(
                1,
                await JobStatements.RequeueAsync(db, abandoned.Id, "claim-a", before, cancellation).ConfigureAwait(false),
                $"the requeue of {abandoned.Id}"
            );
            abandoned.State = JobState.Enqueued;
            abandoned.StartedAt = null;
            abandoned.ServerName = null;
            abandoned.CancellationRequestedAt = null;
            abandoned.ClaimId = null;
            abandoned.HeartbeatAt = null;
            await HoldsAsync(db, abandoned, abandoned.Id, cancellation).ConfigureAwait(false);
        }

        Check.Equal(
            0,
            await JobStatements.RequeueAsync(db, "requeue-alive", "claim-a", before, cancellation).ConfigureAwait(false),
            "the requeue of a job whose claim was renewed"
        );
        await HoldsAsync(db, alive, "the job whose claim was renewed", cancellation).ConfigureAwait(false);
    }

    private static async Task DeletePurgedJobsAsync(SchemaScope scope, JobStorageContext db, CancellationToken cancellation)
    {
        DateTime completedBefore = Now.AddDays(-7);
        DateTime failedBefore = Now.AddDays(-30);
        JobRow[] jobs =
        [
            Completed("purge-old", JobState.Succeeded, completedBefore.AddSeconds(-1)),
            Completed("purge-recent", JobState.Succeeded, completedBefore),
            Completed("purge-failed-old", JobState.Failed, failedBefore.AddSeconds(-1)),
            Completed("purge-failed-recent", JobState.Failed, completedBefore.AddSeconds(-1)),
            Completed("purge-cancelled-old", JobState.Cancelled, completedBefore.AddSeconds(-1)),
            Completed("purge-cancelled-recent", JobState.Cancelled, completedBefore),
            Job("purge-deleted", JobState.Deleted),
            Job("purge-enqueued", JobState.Enqueued),
        ];
        await SeedAsync(scope, cancellation, jobs).ConfigureAwait(false);
        string[] seeded = [.. jobs.Select(job => job.Id)];

        Task<int> Delete(params string[] ids) =>
            JobStatements.DeletePurgedJobsAsync(db, ids, completedBefore, failedBefore, cancellation);

        Check.Equal(1, await Delete("purge-old").ConfigureAwait(false), "the purge of a job past its retention");
        Check.Equal(0, await Delete("purge-recent").ConfigureAwait(false), "the purge of a job within its retention");
        Check.Equal(
            3,
            await Delete(
                    "purge-failed-old",
                    "purge-failed-recent",
                    "purge-cancelled-old",
                    "purge-cancelled-recent",
                    "purge-deleted",
                    "purge-enqueued"
                )
                .ConfigureAwait(false),
            "the purge of one job per state"
        );
        List<string> left = await db.Set<JobRow>()
            .AsNoTracking()
            .Where(job => seeded.Contains(job.Id))
            .OrderBy(job => job.Id)
            .Select(job => job.Id)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            "purge-cancelled-recent, purge-enqueued, purge-failed-recent, purge-recent",
            string.Join(", ", left),
            "the jobs the purge left"
        );
    }

    private static async Task DeleteHistoryWithoutJobAsync(
        SchemaScope scope,
        JobStorageContext db,
        CancellationToken cancellation
    )
    {
        await SeedAsync(scope, cancellation, Job("history-kept", JobState.Succeeded)).ConfigureAwait(false);
        await SeedHistoryAsync(scope, cancellation, "history-kept", "history-gone").ConfigureAwait(false);

        Check.Equal(
            1,
            await JobStatements.DeleteHistoryWithoutJobAsync(db, ["history-gone"], cancellation).ConfigureAwait(false),
            "the history deleted for a job that is gone"
        );
        Check.Equal(
            0,
            await JobStatements.DeleteHistoryWithoutJobAsync(db, ["history-kept"], cancellation).ConfigureAwait(false),
            "the history deleted for a job that is stored"
        );
        List<string> left = await db.Set<JobHistoryRow>()
            .AsNoTracking()
            .OrderBy(entry => entry.Id)
            .Select(entry => entry.JobId)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("history-kept", string.Join(", ", left), "the history left");
    }

    private static JobStorageContext Context(SchemaScope scope, ProbeLog? log = null)
    {
        DbContextOptionsBuilder<JobStorageContext> builder = new DbContextOptionsBuilder<JobStorageContext>().UsePostgres(
            scope.Source
        );
        if (log is not null)
            builder.UseLogger(log);
        return new JobStorageContext(builder.Options, "", null);
    }

    private static JobRow Job(string id, JobState state) =>
        new()
        {
            Id = id,
            JobTypeName = "Probe",
            State = state,
            CreatedAt = Now,
            MaxRetries = 3,
        };

    private static JobRow Completed(string id, JobState state, DateTime completedAt)
    {
        JobRow job = Job(id, state);
        job.CompletedAt = completedAt;
        return job;
    }

    private static JobRow Abandoned(string id, DateTime? heartbeat, DateTime started)
    {
        JobRow job = Job(id, JobState.Processing);
        job.ClaimId = "claim-a";
        job.HeartbeatAt = heartbeat;
        job.StartedAt = started;
        job.ServerName = "server-a";
        job.CancellationRequestedAt = Now;
        return job;
    }

    // A job with a value of its own in every column, so that a column a statement does not write shows.
    private static JobRow Full(string id, JobState state) =>
        new()
        {
            Id = id,
            JobTypeName = "Probe.Changed",
            ArgsTypeName = "Probe.Args",
            SerializedArgs = "{\"n\":1}",
            State = state,
            CreatedAt = Now.AddMinutes(1),
            ScheduledAt = Now.AddMinutes(2),
            StartedAt = Now.AddMinutes(3),
            CompletedAt = Now.AddMinutes(4),
            RetryCount = 2,
            MaxRetries = 5,
            NextRetryAt = Now.AddMinutes(5),
            LastError = "error",
            LastErrorStackTrace = "trace",
            ParentJobId = "parent",
            RecurringJobId = "recurring",
            ServerName = "server-b",
            TimeoutSeconds = 30,
            RetryBaseDelaySeconds = 7,
            CancellationRequestedAt = Now.AddMinutes(6),
            HeartbeatAt = Now.AddMinutes(7),
        };

    private static RecurringJobRow Recurring(string id, DateTime? next) =>
        new()
        {
            Id = id,
            JobTypeName = "Probe",
            CronExpression = "* * * * *",
            CreatedAt = Now,
            NextExecutionAt = next,
        };

    private static RecurringJobRow FullRecurring(string id) =>
        new()
        {
            Id = id,
            JobTypeName = "Probe.Changed",
            ArgsTypeName = "Probe.Args",
            SerializedArgs = "{\"n\":1}",
            CronExpression = "0 * * * *",
            CreatedAt = Now.AddMinutes(1),
            LastExecutedAt = Now.AddMinutes(2),
            NextExecutionAt = Now.AddHours(1),
            LastJobId = "last",
            LastJobState = JobState.Succeeded,
        };

    // A context of its own, so that an expectation built by changing a seeded row is never saved.
    private static async Task SeedAsync(SchemaScope scope, CancellationToken cancellation, params JobRow[] jobs)
    {
        await using JobStorageContext db = Context(scope);
        db.Set<JobRow>().AddRange(jobs);
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
    }

    private static async Task SeedRecurringAsync(SchemaScope scope, CancellationToken cancellation, params RecurringJobRow[] jobs)
    {
        await using JobStorageContext db = Context(scope);
        db.Set<RecurringJobRow>().AddRange(jobs);
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
    }

    private static async Task SeedHistoryAsync(SchemaScope scope, CancellationToken cancellation, params string[] jobIds)
    {
        await using JobStorageContext db = Context(scope);
        foreach (string jobId in jobIds)
        {
            db.Set<JobHistoryRow>()
                .Add(
                    new JobHistoryRow
                    {
                        JobId = jobId,
                        State = JobState.Succeeded,
                        Timestamp = Now,
                    }
                );
        }
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
    }

    private static Task SeedJobsAsync(
        SchemaScope scope,
        JobState state,
        int count,
        string? timeColumn,
        string? time,
        CancellationToken cancellation
    )
    {
        string column = timeColumn is null ? "" : $", \"{timeColumn}\"";
        string value = time is null ? "" : $", {time}";
        return scope.ExecuteAsync(
            "INSERT INTO \"Jobs\" (\"Id\", \"JobTypeName\", \"State\", \"CreatedAt\", \"RetryCount\", \"MaxRetries\""
                + $"{column}) SELECT md5('{state}' || i), 'Probe', {(int)state}, "
                + $"TIMESTAMPTZ '2031-02-03 04:05:06+00' - i * interval '1 second', 1, 3{value} "
                + $"FROM generate_series(1, {count}) AS i",
            cancellation
        );
    }

    private static Task<JobRow?> JobAsync(JobStorageContext db, string id, CancellationToken cancellation) =>
        db.Set<JobRow>().AsNoTracking().SingleOrDefaultAsync(job => job.Id == id, cancellation);

    private static async Task HoldsAsync(JobStorageContext db, JobRow expected, string what, CancellationToken cancellation) =>
        Check.Equal(Describe(expected), Describe(await JobAsync(db, expected.Id, cancellation).ConfigureAwait(false)), what);

    private static async Task HoldsAsync(
        JobStorageContext db,
        RecurringJobRow expected,
        string what,
        CancellationToken cancellation
    )
    {
        string id = expected.Id;
        RecurringJobRow? stored = await db.Set<RecurringJobRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(recurring => recurring.Id == id, cancellation)
            .ConfigureAwait(false);
        Check.Equal(Describe(expected), Describe(stored), what);
    }

    private static string Describe(JobRow? job) =>
        job is null
            ? "no row"
            : string.Join(
                " | ",
                job.Id,
                job.JobTypeName,
                job.ArgsTypeName ?? "null",
                job.SerializedArgs ?? "null",
                job.State,
                Time(job.CreatedAt),
                Time(job.ScheduledAt),
                Time(job.StartedAt),
                Time(job.CompletedAt),
                job.RetryCount,
                job.MaxRetries,
                Time(job.NextRetryAt),
                job.LastError ?? "null",
                job.LastErrorStackTrace ?? "null",
                job.ParentJobId ?? "null",
                job.RecurringJobId ?? "null",
                job.ServerName ?? "null",
                Number(job.TimeoutSeconds),
                Number(job.RetryBaseDelaySeconds),
                Time(job.CancellationRequestedAt),
                job.ClaimId ?? "null",
                Time(job.HeartbeatAt)
            );

    private static string Describe(RecurringJobRow? job) =>
        job is null
            ? "no row"
            : string.Join(
                " | ",
                job.Id,
                job.JobTypeName,
                job.ArgsTypeName ?? "null",
                job.SerializedArgs ?? "null",
                job.CronExpression,
                Time(job.CreatedAt),
                Time(job.LastExecutedAt),
                Time(job.NextExecutionAt),
                job.LastJobId ?? "null",
                job.LastJobState?.ToString() ?? "null"
            );

    // The instant to the tick, whatever the value's kind.
    private static string Time(DateTime? value) =>
        value?.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture) ?? "null";

    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "null";

    // The server's plan of a text the context sent, with the values it was sent with.
    private static async Task<string> PlanAsync(
        SchemaScope scope,
        string sql,
        Action<ParameterWriter>[] parameters,
        CancellationToken cancellation
    )
    {
        Check.Equal(Placeholders(sql), parameters.Length, $"the parameters of {sql}");
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand command = connection.CreateCommand("EXPLAIN " + sql);
            foreach (Action<ParameterWriter> write in parameters)
                write(command.Parameters);
            RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                var plan = new StringBuilder();
                while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
                    plan.Append(reader.GetString(0)).Append('\n');
                return plan.ToString();
            }
        }
    }

    // The highest $n of a text.
    private static int Placeholders(string sql)
    {
        int highest = 0;
        for (int at = sql.IndexOf('$', StringComparison.Ordinal); at >= 0; at = sql.IndexOf('$', at + 1))
        {
            int end = at + 1;
            while (end < sql.Length && char.IsAsciiDigit(sql[end]))
                end++;
            if (end > at + 1)
                highest = Math.Max(highest, int.Parse(sql.AsSpan(at + 1, end - at - 1), CultureInfo.InvariantCulture));
        }
        return highest;
    }

    private static void UsesIndex(string plan, string index, string read)
    {
        Check.True(!plan.Contains("Seq Scan on \"Jobs\"", StringComparison.Ordinal), $"{read} scans the whole table: {plan}");
        Check.True(plan.Contains(index, StringComparison.Ordinal), $"{read} does not use {index}: {plan}");
    }

    // The savepoints taken between the BEGIN and the COMMIT of a log that holds one transaction.
    private static int SavepointsOfOneTransaction(string[] statements)
    {
        Check.Equal("BEGIN", statements[0], "the first statement logged");
        Check.Equal("COMMIT", statements[^1], "the last statement logged");
        int count = 0;
        foreach (string statement in statements)
        {
            for (
                int at = statement.IndexOf("SAVEPOINT ", StringComparison.Ordinal);
                at >= 0;
                at = statement.IndexOf("SAVEPOINT ", at + 1, StringComparison.Ordinal)
            )
            {
                // A statement of its own: the text's first, or the next of a batch or a script. RELEASE SAVEPOINT and
                // ROLLBACK TO SAVEPOINT have a word before it.
                if (at == 0 || statement[at - 1] == '\n' || (at >= 2 && statement[at - 2] == ';'))
                    count++;
            }
        }
        return count;
    }

    private sealed class ProbeLog : ISimpleLogger
    {
        private readonly List<string> lines = [];

        public string CategoryName => "probe";

        // The SQL of each command the context executed, BEGIN, COMMIT and ROLLBACK included, without its parameters.
        public string[] Statements
        {
            get
            {
                lock (lines)
                {
                    return
                    [
                        .. lines
                            .Where(line => line.StartsWith("Executed (", StringComparison.Ordinal))
                            .Select(line => line[(line.IndexOf("): ", StringComparison.Ordinal) + 3)..]),
                    ];
                }
            }
        }

        // The text of the last command, as it was sent.
        public string LastSql
        {
            get
            {
                string last = Statements[^1];
                int bracket = last.LastIndexOf(" [Parameters: ", StringComparison.Ordinal);
                return bracket < 0 ? last : last[..bracket];
            }
        }

        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (!IsEnabled(level))
                return;
            lock (lines)
                lines.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent)
        {
            ArgumentNullException.ThrowIfNull(logEvent);
            Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
        }
    }
}
#endif
