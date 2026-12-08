#if DATA_DRIVER_POSTGRES
using System.Data;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The database job store's conditional writes (job storage spec §3.5): an update under the state and the claim its
// caller read, the renewal of a claim, and the advance of a recurring job.
public static class JobStoreWrites
{
    private const string ReplacedOne = "Replaced 1 characters that PostgreSQL text cannot store";

    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    public static async Task Jobs_an_update_under_a_stale_state_or_claim_changes_nothing(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        JobRecord held = Full("held", JobState.Processing, "c1", Now);
        await scope.Store.CreateJobAsync(held, cancellation).ConfigureAwait(false);
        string before = await StoredAsync(scope, "held", cancellation).ConfigureAwait(false);

        // Each refusal once with a record that leaves Processing (one statement) and once with one that stays (the
        // transaction).
        foreach (JobState next in (JobState[])[JobState.Succeeded, JobState.Processing])
        {
            await RefusedAsync(
                    scope,
                    Changed(held, next, "c1"),
                    JobState.Enqueued,
                    before,
                    $"a stale state, to {next}",
                    cancellation
                )
                .ConfigureAwait(false);
            await RefusedAsync(
                    scope,
                    Changed(held, next, "c2"),
                    JobState.Processing,
                    before,
                    $"another claim, to {next}",
                    cancellation
                )
                .ConfigureAwait(false);
            await RefusedAsync(
                    scope,
                    Changed(held, next, null),
                    JobState.Processing,
                    before,
                    $"no claim, to {next}",
                    cancellation
                )
                .ConfigureAwait(false);

            JobRecord missing = Changed(held, next, "c1");
            missing.Id = "missing";
            await RefusedAsync(scope, missing, JobState.Processing, before, $"an id that is not stored, to {next}", cancellation)
                .ConfigureAwait(false);
        }
        Check.True(
            await scope.Store.GetJobAsync("missing", cancellation).ConfigureAwait(false) is null,
            "a refused update creates no row"
        );
        Check.Equal(
            0,
            scope.StoreLog.Count(line => line.Message.StartsWith("Replaced", StringComparison.Ordinal)),
            "the replaced-characters log lines of refused updates"
        );

        int texts = scope.CommandTexts.Count;
        await Check
            .ThrowsAsync<ArgumentNullException>(
                () => scope.Store.UpdateJobAsync(null!, JobState.Processing, cancellation),
                "a null job to update"
            )
            .ConfigureAwait(false);
        Check.Equal(texts, scope.CommandTexts.Count, "the commands sent for a null job");
    }

    public static async Task Jobs_an_update_out_of_processing_clears_the_claim(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        // The commands of the scope's own schema creation come first, its transaction among them.
        int start = scope.CommandTexts.Count;
        JobRecord held = Full("held", JobState.Processing, "c1", Now);
        await scope.Store.CreateJobAsync(held, cancellation).ConfigureAwait(false);

        string error = new string('e', 49_999) + '\0' + new string('f', 50_000);
        JobRecord failed = Changed(held, JobState.Failed, "c1");
        failed.LastError = error;
        int from = scope.CommandTexts.Count;
        Check.True(
            await scope.Store.UpdateJobAsync(failed, JobState.Processing, cancellation).ConfigureAwait(false),
            "an update by the claim's holder"
        );
        IReadOnlyList<string> sent = [.. scope.CommandTexts.Skip(from)];
        Check.Equal(1, sent.Count, "the commands of an update out of Processing");
        Check.True(sent[0].StartsWith("UPDATE ", StringComparison.Ordinal), "an update out of Processing is one UPDATE");

        Check.True(failed.ClaimId is null, "the claim is cleared on the record");
        Check.True(failed.HeartbeatAt is null, "the heartbeat is cleared on the record");
        Check.True(failed.LastError == error, "the record the caller passed keeps its text");

        JobRecord? stored = await scope.Store.GetJobAsync("held", cancellation).ConfigureAwait(false);
        Check.True(stored is not null, "the updated job is read");
        Check.True(stored!.ClaimId is null, "the claim is cleared in the row");
        Check.True(stored.HeartbeatAt is null, "the heartbeat is cleared in the row");
        Check.Equal(100_000, stored.LastError?.Length ?? 0, "the length of the error read back");
        Check.True(stored.LastError == error.Replace('\0', '�'), "the error is stored whole, U+FFFD for U+0000");
        // Every other column is the record's.
        failed.LastError = stored.LastError;
        Check.Equal(Describe(failed), Describe(stored), "the row after an update out of Processing");
        Check.Equal(1, scope.StoreLog.Count(line => line == ("Debug", ReplacedOne)), "the replaced-characters log lines");

        // A job nobody claimed: the record's null claim matches the row's NULL.
        JobRecord queued = Full("queued", JobState.Enqueued, null, null);
        await scope.Store.CreateJobAsync(queued, cancellation).ConfigureAwait(false);
        JobRecord scheduled = Changed(queued, JobState.Scheduled, null);
        Check.True(
            await scope.Store.UpdateJobAsync(scheduled, JobState.Enqueued, cancellation).ConfigureAwait(false),
            "an update of a job without a claim"
        );
        Check.Equal(
            Describe(scheduled),
            await StoredAsync(scope, "queued", cancellation).ConfigureAwait(false),
            "the unclaimed row"
        );
        Check.True(!scope.CommandTexts.Skip(start).Contains("BEGIN"), "an update out of Processing begins no transaction");
    }

    public static async Task Jobs_an_update_that_stays_processing_keeps_the_later_heartbeat(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        // The commands of the scope's own schema creation come first, its transaction among them.
        int start = scope.CommandTexts.Count;
        // Seven ticks past the microsecond: the value compared and returned is the stored one.
        DateTime given = Now.AddMinutes(1).AddTicks(1_234_567);
        DateTime kept = Now.AddMinutes(1).AddTicks(1_234_560);
        (DateTime? Stored, DateTime? Given, DateTime? Later)[] combinations =
        [
            (null, null, null),
            (null, given, kept),
            (given, null, kept),
            (given, given.AddSeconds(1), kept.AddSeconds(1)),
            (given.AddSeconds(1), given, kept.AddSeconds(1)),
        ];
        for (int i = 0; i < combinations.Length; i++)
        {
            (DateTime? storedBeat, DateTime? givenBeat, DateTime? later) = combinations[i];
            string id = string.Create(CultureInfo.InvariantCulture, $"beat-{i}");
            JobRecord held = Full(id, JobState.Processing, "c1", storedBeat);
            await scope.Store.CreateJobAsync(held, cancellation).ConfigureAwait(false);

            JobRecord update = Changed(held, JobState.Processing, "c1");
            update.HeartbeatAt = givenBeat;
            await StaysProcessingAsync(scope, update, JobState.Processing, later, $"combination {i}", cancellation)
                .ConfigureAwait(false);
        }

        // The rule follows the record's state, whatever the expected one is.
        JobRecord queued = Full("queued", JobState.Enqueued, null, null);
        await scope.Store.CreateJobAsync(queued, cancellation).ConfigureAwait(false);
        JobRecord started = Changed(queued, JobState.Processing, null);
        started.HeartbeatAt = given;
        await StaysProcessingAsync(scope, started, JobState.Enqueued, kept, "from Enqueued", cancellation).ConfigureAwait(false);

        JobRecord noted = Changed(started, JobState.Processing, null);
        noted.LastError = "bad\0text";
        Check.True(
            await scope.Store.UpdateJobAsync(noted, JobState.Processing, cancellation).ConfigureAwait(false),
            "an update that stays Processing with a text PostgreSQL cannot store"
        );
        Check.Equal("bad\0text", noted.LastError, "the record the caller passed keeps its text");
        Check.Equal(
            "bad�text",
            (await scope.Store.GetJobAsync("queued", cancellation).ConfigureAwait(false))?.LastError,
            "the text stored by an update that stays Processing"
        );
        Check.Equal(1, scope.StoreLog.Count(line => line == ("Debug", ReplacedOne)), "the replaced-characters log lines");
        Check.True(!scope.CommandTexts.Skip(start).Contains("ROLLBACK"), "no update that stays Processing rolled back");
    }

    public static async Task Jobs_a_renewal_writes_only_the_heartbeat(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        // The commands of the scope's own schema creation come first, its transaction among them.
        int start = scope.CommandTexts.Count;
        JobRecord held = Full("held", JobState.Processing, "c1", Now);
        await scope.Store.CreateJobAsync(held, cancellation).ConfigureAwait(false);

        // The record differs from the row in every column a renewal must not write.
        JobRecord claimed = Changed(held, JobState.Processing, "c1");
        string given = Describe(claimed);
        DateTime now = Now.AddMinutes(5).AddTicks(1_234_567).ToLocalTime();
        DateTime renewed = Now.AddMinutes(5).AddTicks(1_234_560);
        int from = scope.CommandTexts.Count;
        Check.True(
            await scope.Store.RenewClaimAsync(claimed, now, cancellation).ConfigureAwait(false),
            "a renewal by the holder"
        );
        IReadOnlyList<string> sent = [.. scope.CommandTexts.Skip(from)];
        Check.Equal(1, sent.Count, "the commands of a renewal");
        Check.True(sent[0].StartsWith("UPDATE ", StringComparison.Ordinal), "a renewal is one UPDATE");

        held.HeartbeatAt = renewed;
        string after = await StoredAsync(scope, "held", cancellation).ConfigureAwait(false);
        Check.Equal(Describe(held), after, "the row after a renewal");
        Check.Equal(Ticks(renewed), Ticks(claimed.HeartbeatAt), "the heartbeat on the record");
        claimed.HeartbeatAt = Now;
        Check.Equal(given, Describe(claimed), "the rest of the record after a renewal");

        await NotRenewedAsync(scope, Changed(held, JobState.Processing, "c2"), "a record with another claim", cancellation)
            .ConfigureAwait(false);
        await NotRenewedAsync(scope, Changed(held, JobState.Processing, null), "a record with no claim", cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            after,
            await StoredAsync(scope, "held", cancellation).ConfigureAwait(false),
            "the row after refused renewals"
        );

        // The same claim on a job that is not Processing.
        JobRecord queued = Full("queued", JobState.Enqueued, "c1", Now);
        await scope.Store.CreateJobAsync(queued, cancellation).ConfigureAwait(false);
        string queuedRow = await StoredAsync(scope, "queued", cancellation).ConfigureAwait(false);
        await NotRenewedAsync(scope, Copy(queued), "an Enqueued job", cancellation).ConfigureAwait(false);
        Check.Equal(queuedRow, await StoredAsync(scope, "queued", cancellation).ConfigureAwait(false), "the Enqueued row");

        await scope.Store.DeleteJobAsync("held", cancellation).ConfigureAwait(false);
        await NotRenewedAsync(scope, Copy(held), "a deleted job", cancellation).ConfigureAwait(false);
        Check.True(
            await scope.Store.GetJobAsync("held", cancellation).ConfigureAwait(false) is null,
            "a refused renewal creates no row"
        );
        Check.True(!scope.CommandTexts.Skip(start).Contains("BEGIN"), "a renewal begins no transaction");

        int texts = scope.CommandTexts.Count;
        await Check
            .ThrowsAsync<ArgumentNullException>(
                () => scope.Store.RenewClaimAsync(null!, Now, cancellation),
                "a null job to renew"
            )
            .ConfigureAwait(false);
        Check.Equal(texts, scope.CommandTexts.Count, "the commands sent for a null job");
    }

    public static async Task Jobs_of_two_advances_with_one_expectation_one_wins(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        // The commands of the scope's own schema creation come first, its transaction among them.
        int start = scope.CommandTexts.Count;
        // A local time seven ticks past the microsecond: the expectation is compared as it is stored, where the driver
        // refuses a local time.
        DateTime expected = Now.AddHours(1).AddTicks(1_234_567).ToLocalTime();
        RecurringJobRecord nightly = Recurring("nightly", "Sample", expected);
        await scope.Store.UpsertRecurringJobAsync(nightly, cancellation).ConfigureAwait(false);

        RecurringJobRecord first = Recurring("nightly", "First", Now.AddHours(2));
        first.LastExecutedAt = Now;
        first.LastJobId = "job-a";
        first.LastJobState = JobState.Enqueued;
        RecurringJobRecord second = Recurring("nightly", "Second", Now.AddHours(3));
        second.LastExecutedAt = Now.AddSeconds(1);
        second.LastJobId = "job-b";
        second.LastJobState = JobState.Succeeded;

        DatabaseJobStorage other = scope.NewStore();
        (bool firstWon, bool secondWon) = await BothWaitingAsync(
                scope,
                "nightly",
                () => scope.Store.TryAdvanceRecurringJobAsync(first, expected, cancellation),
                () => other.TryAdvanceRecurringJobAsync(second, expected, cancellation),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(firstWon != secondWon, $"one of two advances wins: first {firstWon}, second {secondWon}");
        RecurringJobRecord? stored = await scope.Store.GetRecurringJobAsync("nightly", cancellation).ConfigureAwait(false);
        Check.True(stored is not null, "the advanced recurring job is read");
        Check.Equal(Describe(firstWon ? first : second), Describe(stored!), "the stored record is the winner's");

        await scope.Store.DeleteRecurringJobAsync("nightly", cancellation).ConfigureAwait(false);
        Check.True(
            !await scope.Store.TryAdvanceRecurringJobAsync(first, stored!.NextExecutionAt, cancellation).ConfigureAwait(false),
            "an advance of a deleted recurring job"
        );
        Check.Equal(
            0,
            (await scope.Store.GetAllRecurringJobsAsync(cancellation).ConfigureAwait(false)).Count,
            "the rows after an advance of a deleted recurring job"
        );

        RecurringJobRecord manual = Recurring("manual", "Sample", null);
        await scope.Store.UpsertRecurringJobAsync(manual, cancellation).ConfigureAwait(false);
        RecurringJobRecord advanced = Recurring("manual", "Advanced", Now.AddHours(4));
        Check.True(
            await scope.Store.TryAdvanceRecurringJobAsync(advanced, null, cancellation).ConfigureAwait(false),
            "an advance that expects no next execution, of a row that has none"
        );
        Check.True(
            !await scope
                .Store.TryAdvanceRecurringJobAsync(Recurring("manual", "Late", Now.AddHours(5)), null, cancellation)
                .ConfigureAwait(false),
            "an advance that expects no next execution, of a row that has one"
        );
        RecurringJobRecord? read = await scope.Store.GetRecurringJobAsync("manual", cancellation).ConfigureAwait(false);
        Check.True(read is not null, "the second recurring job is read");
        Check.Equal(Describe(advanced), Describe(read!), "the row a refused advance left");
        Check.True(!scope.CommandTexts.Skip(start).Contains("BEGIN"), "an advance begins no transaction");

        int texts = scope.CommandTexts.Count;
        await Check
            .ThrowsAsync<ArgumentNullException>(
                () => scope.Store.TryAdvanceRecurringJobAsync(null!, null, cancellation),
                "a null recurring job to advance"
            )
            .ConfigureAwait(false);
        Check.Equal(texts, scope.CommandTexts.Count, "the commands sent for a null recurring job");
    }

    private static async Task RefusedAsync(
        JobStoreScope scope,
        JobRecord record,
        JobState expected,
        string before,
        string what,
        CancellationToken cancellation
    )
    {
        record.LastError = "bad\0text";
        string given = Describe(record);
        Check.True(
            !await scope.Store.UpdateJobAsync(record, expected, cancellation).ConfigureAwait(false),
            $"{what}: the update is refused"
        );
        Check.Equal(before, await StoredAsync(scope, "held", cancellation).ConfigureAwait(false), $"{what}: the stored row");
        Check.Equal(given, Describe(record), $"{what}: the record passed");
    }

    private static async Task StaysProcessingAsync(
        JobStoreScope scope,
        JobRecord update,
        JobState expected,
        DateTime? later,
        string what,
        CancellationToken cancellation
    )
    {
        int from = scope.CommandTexts.Count;
        Check.True(
            await scope.Store.UpdateJobAsync(update, expected, cancellation).ConfigureAwait(false),
            $"{what}: the update is applied"
        );
        IReadOnlyList<string> sent = [.. scope.CommandTexts.Skip(from)];

        JobRecord? stored = await scope.Store.GetJobAsync(update.Id, cancellation).ConfigureAwait(false);
        Check.True(stored is not null, $"{what}: the updated job is read");
        Check.Equal(Ticks(later), Ticks(stored!.HeartbeatAt), $"{what}: the stored heartbeat");
        Check.Equal(Ticks(later), Ticks(update.HeartbeatAt), $"{what}: the heartbeat on the record");
        Check.Equal(Describe(update), Describe(stored), $"{what}: the row");

        Check.Equal("BEGIN", sent[0], $"{what}: the first command");
        Check.Equal("COMMIT", sent[^1], $"{what}: the last command");
        Check.Equal(1, sent.Count(text => text == "BEGIN"), $"{what}: the transactions begun");
        Check.Equal(1, sent.Count(text => text == "COMMIT"), $"{what}: the transactions committed");
        Check.Equal(1, sent.Count(text => text.Contains("UPDATE ", StringComparison.Ordinal)), $"{what}: the updates");
        Check.Equal(1, sent.Count(text => text.Contains("SELECT ", StringComparison.Ordinal)), $"{what}: the reads");
    }

    private static async Task NotRenewedAsync(JobStoreScope scope, JobRecord record, string what, CancellationToken cancellation)
    {
        string given = Describe(record);
        Check.True(
            !await scope.Store.RenewClaimAsync(record, Now.AddHours(1), cancellation).ConfigureAwait(false),
            $"{what}: the renewal is refused"
        );
        Check.Equal(given, Describe(record), $"{what}: the record passed");
    }

    // Starts both calls while another session holds the row of recurring job `id` locked, waits until both wait behind
    // that lock, releases it and returns what the calls returned. The watcher is outside a transaction, so each poll
    // reads a fresh pg_stat_activity.
    private static async Task<(bool First, bool Second)> BothWaitingAsync(
        JobStoreScope scope,
        string id,
        Func<Task<bool>> first,
        Func<Task<bool>> second,
        CancellationToken cancellation
    )
    {
        DatabaseConnection holder = await scope.Schema.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            DatabaseConnection watcher = await scope.Schema.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (watcher.ConfigureAwait(false))
            {
                Task<bool>? firstCall = null;
                Task<bool>? secondCall = null;
                try
                {
                    DatabaseTransaction holding = await holder
                        .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                        .ConfigureAwait(false);
                    await using (holding.ConfigureAwait(false))
                    {
                        long pid = await ScalarAsync(holder, "SELECT pg_backend_pid()::int8", cancellation).ConfigureAwait(false);
                        long locked = await ScalarAsync(
                                holder,
                                $"SELECT count(*) FROM (SELECT 1 FROM \"RecurringJobs\" WHERE \"Id\" = '{id}' FOR UPDATE) AS held",
                                cancellation
                            )
                            .ConfigureAwait(false);
                        Check.Equal(1L, locked, "the rows the other session locked");

                        firstCall = first();
                        secondCall = second();

                        // A session waits behind the lock when the holder blocks it, or blocks a session that blocks it:
                        // the second writer of a row queues behind the first, not behind the holder.
                        string holderPid = pid.ToString(CultureInfo.InvariantCulture);
                        string waiting =
                            "SELECT count(*) FROM pg_stat_activity AS a WHERE a.wait_event_type = 'Lock' AND ("
                            + holderPid
                            + " = ANY(pg_blocking_pids(a.pid)) OR EXISTS (SELECT 1 FROM pg_stat_activity AS b WHERE "
                            + "b.wait_event_type = 'Lock' AND "
                            + holderPid
                            + " = ANY(pg_blocking_pids(b.pid)) AND b.pid = ANY(pg_blocking_pids(a.pid))))";
                        var waited = Stopwatch.StartNew();
                        bool blocked = false;
                        while (
                            !blocked
                            && !firstCall.IsCompleted
                            && !secondCall.IsCompleted
                            && waited.Elapsed < TimeSpan.FromSeconds(30)
                        )
                        {
                            blocked = await ScalarAsync(watcher, waiting, cancellation).ConfigureAwait(false) == 2;
                            if (!blocked)
                                await Task.Delay(20, cancellation).ConfigureAwait(false);
                        }
                        await holding.CommitAsync(cancellation).ConfigureAwait(false);
                        bool firstWon = await firstCall.ConfigureAwait(false);
                        bool secondWon = await secondCall.ConfigureAwait(false);
                        Check.True(blocked, "both advances wait on the row the other session locked");
                        return (firstWon, secondWon);
                    }
                }
                catch
                {
                    // The other session's transaction is disposed by now, so the lock is released and both calls end.
                    if (firstCall is not null)
                        await ((Task)firstCall).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    if (secondCall is not null)
                        await ((Task)secondCall).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    throw;
                }
            }
        }
    }

    private static async Task<long> ScalarAsync(DatabaseConnection connection, string sql, CancellationToken cancellation)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a scalar read returns a row");
            return reader.GetInt64(0);
        }
    }

    private static async Task<string> StoredAsync(JobStoreScope scope, string id, CancellationToken cancellation)
    {
        JobRecord? stored = await scope.Store.GetJobAsync(id, cancellation).ConfigureAwait(false);
        Check.True(stored is not null, $"the job {id} is stored");
        return Describe(stored!);
    }

    // A job with a value in every column, its times whole seconds in UTC so that it reads back as it was written.
    private static JobRecord Full(string id, JobState state, string? claimId, DateTime? heartbeatAt) =>
        new()
        {
            Id = id,
            JobTypeName = "Sample",
            ArgsTypeName = "SampleArgs",
            SerializedArgs = "{\"n\":1}",
            State = state,
            CreatedAt = Now,
            ScheduledAt = Now.AddSeconds(1),
            StartedAt = Now.AddSeconds(2),
            CompletedAt = Now.AddSeconds(3),
            RetryCount = 1,
            MaxRetries = 3,
            NextRetryAt = Now.AddSeconds(4),
            LastError = "error",
            LastErrorStackTrace = "trace",
            ParentJobId = "parent",
            RecurringJobId = "recurring",
            ServerName = "server-a",
            TimeoutSeconds = 30,
            RetryBaseDelaySeconds = 5,
            CancellationRequestedAt = Now.AddSeconds(5),
            ClaimId = claimId,
            HeartbeatAt = heartbeatAt,
        };

    // A copy of `job` with another value in every column but the id and the heartbeat.
    private static JobRecord Changed(JobRecord job, JobState state, string? claimId) =>
        new()
        {
            Id = job.Id,
            JobTypeName = "Changed",
            ArgsTypeName = "ChangedArgs",
            SerializedArgs = "{\"n\":2}",
            State = state,
            CreatedAt = Now.AddDays(1),
            ScheduledAt = null,
            StartedAt = Now.AddDays(1).AddSeconds(2),
            CompletedAt = null,
            RetryCount = 2,
            MaxRetries = 4,
            NextRetryAt = null,
            LastError = "changed",
            LastErrorStackTrace = null,
            ParentJobId = null,
            RecurringJobId = "other",
            ServerName = "server-b",
            TimeoutSeconds = null,
            RetryBaseDelaySeconds = 6,
            CancellationRequestedAt = null,
            ClaimId = claimId,
            HeartbeatAt = job.HeartbeatAt,
        };

    private static JobRecord Copy(JobRecord job) =>
        new()
        {
            Id = job.Id,
            JobTypeName = job.JobTypeName,
            ArgsTypeName = job.ArgsTypeName,
            SerializedArgs = job.SerializedArgs,
            State = job.State,
            CreatedAt = job.CreatedAt,
            ScheduledAt = job.ScheduledAt,
            StartedAt = job.StartedAt,
            CompletedAt = job.CompletedAt,
            RetryCount = job.RetryCount,
            MaxRetries = job.MaxRetries,
            NextRetryAt = job.NextRetryAt,
            LastError = job.LastError,
            LastErrorStackTrace = job.LastErrorStackTrace,
            ParentJobId = job.ParentJobId,
            RecurringJobId = job.RecurringJobId,
            ServerName = job.ServerName,
            TimeoutSeconds = job.TimeoutSeconds,
            RetryBaseDelaySeconds = job.RetryBaseDelaySeconds,
            CancellationRequestedAt = job.CancellationRequestedAt,
            ClaimId = job.ClaimId,
            HeartbeatAt = job.HeartbeatAt,
        };

    private static RecurringJobRecord Recurring(string id, string jobTypeName, DateTime? nextExecutionAt) =>
        new()
        {
            Id = id,
            JobTypeName = jobTypeName,
            CronExpression = "0 0 * * *",
            CreatedAt = Now,
            NextExecutionAt = nextExecutionAt,
        };

    // Every column of a job, the claim and the heartbeat included, so that two jobs compare as text; a long text is
    // its length.
    private static string Describe(JobRecord job) =>
        string.Join(
            '|',
            job.Id,
            job.JobTypeName,
            job.ArgsTypeName,
            job.SerializedArgs,
            job.State,
            Ticks(job.CreatedAt),
            Ticks(job.ScheduledAt),
            Ticks(job.StartedAt),
            Ticks(job.CompletedAt),
            job.RetryCount.ToString(CultureInfo.InvariantCulture),
            job.MaxRetries.ToString(CultureInfo.InvariantCulture),
            Ticks(job.NextRetryAt),
            Text(job.LastError),
            Text(job.LastErrorStackTrace),
            job.ParentJobId,
            job.RecurringJobId,
            job.ServerName,
            job.TimeoutSeconds?.ToString(CultureInfo.InvariantCulture),
            job.RetryBaseDelaySeconds?.ToString(CultureInfo.InvariantCulture),
            Ticks(job.CancellationRequestedAt),
            job.ClaimId,
            Ticks(job.HeartbeatAt)
        );

    // Every column of a recurring job, a time as the instant the store keeps.
    private static string Describe(RecurringJobRecord recurring) =>
        string.Join(
            '|',
            recurring.Id,
            recurring.JobTypeName,
            recurring.ArgsTypeName,
            recurring.SerializedArgs,
            recurring.CronExpression,
            Ticks(recurring.CreatedAt),
            Ticks(recurring.LastExecutedAt),
            Ticks(recurring.NextExecutionAt),
            recurring.LastJobId,
            recurring.LastJobState?.ToString()
        );

    private static string? Text(string? text) =>
        text is { Length: > 64 } ? string.Create(CultureInfo.InvariantCulture, $"[{text.Length} characters]") : text;

    private static string? Ticks(DateTime? time) =>
        time is { } value ? $"{value.Ticks.ToString(CultureInfo.InvariantCulture)}{value.Kind}" : null;
}
#endif
