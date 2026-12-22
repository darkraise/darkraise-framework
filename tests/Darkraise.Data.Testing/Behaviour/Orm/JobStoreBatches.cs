#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Data;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;
using static Darkraise.Data.Testing.Jobs.JobStoreChecks;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The database job store's two batches (job storage spec §3.5): the scheduled transition and the requeue of abandoned
// jobs, each one bounded read and then one conditional update per row, with no transaction around them.
public static class JobStoreBatches
{
    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    // The smallest step a stored time has, and an instant's part below it, which the store drops from an argument.
    private static readonly TimeSpan Microsecond = TimeSpan.FromTicks(10);
    private static readonly TimeSpan BelowTheMicrosecond = TimeSpan.FromTicks(7);

    public static async Task Jobs_two_pollers_return_each_due_job_once(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        // Ten due times over the fifty due jobs, so the read has ties to order by id; the latest is the instant asked
        // for, and the earliest of the five others is one microsecond after it.
        for (int i = 0; i < 50; i++)
        {
            await scope
                .Store.CreateJobAsync(
                    Due(string.Create(CultureInfo.InvariantCulture, $"due-{i:00}"), Now.AddSeconds(-(i % 10))),
                    cancellation
                )
                .ConfigureAwait(false);
        }
        for (int i = 0; i < 5; i++)
        {
            await scope
                .Store.CreateJobAsync(
                    Due(string.Create(CultureInfo.InvariantCulture, $"later-{i}"), Now + ((i + 1) * Microsecond)),
                    cancellation
                )
                .ConfigureAwait(false);
        }

        int sent = scope.CommandTexts.Count;
        IReadOnlyList<JobRecord>[] polls = await TwoAtOnceAsync(
                scope,
                store => store.FetchAndEnqueueDueScheduledJobsAsync(Now + BelowTheMicrosecond, cancellation)
            )
            .ConfigureAwait(false);

        JobRecord[] returned = [.. polls.SelectMany(poll => poll)];
        Check.Equal(50, returned.Length, "the jobs the two pollers returned");
        Check.Equal(50, returned.Select(job => job.Id).Distinct(StringComparer.Ordinal).Count(), "the distinct ids");
        foreach (IReadOnlyList<JobRecord> poll in polls)
        {
            Check.Equal(
                Ids(poll.OrderBy(job => job.ScheduledAt).ThenBy(job => job.Id, StringComparer.Ordinal)),
                Ids(poll),
                "one poller's jobs, earliest first and then by id"
            );
        }
        Check.True(
            !scope.CommandTexts.Skip(sent).Any(text => text is "BEGIN" or "COMMIT"),
            "a poller opened a transaction around its updates"
        );
        Dictionary<string, string> rows = (
            await scope.Store.GetJobsByStateAsync(JobState.Enqueued, 0, 1000, cancellation).ConfigureAwait(false)
        ).ToDictionary(job => job.Id, Describe, StringComparer.Ordinal);
        Check.Equal(50, rows.Count, "the rows that are Enqueued");
        foreach (JobRecord job in returned)
        {
            Check.Equal(JobState.Enqueued, job.State, $"{job.Id}: the state returned");
            Check.Equal(rows[job.Id], Describe(job), $"{job.Id}: the returned job against its row");
        }
        Check.Equal(
            "later-0, later-1, later-2, later-3, later-4",
            Ids(
                (await scope.Store.GetJobsByStateAsync(JobState.Scheduled, 0, 100, cancellation).ConfigureAwait(false)).OrderBy(
                    job => job.Id,
                    StringComparer.Ordinal
                )
            ),
            "the jobs still scheduled"
        );
    }

    public static async Task Jobs_a_requeue_takes_jobs_at_or_before_the_threshold(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        JobRecord enqueued = Claimed("f-enqueued", startedAt: Now.AddHours(-1), heartbeatAt: null);
        enqueued.State = JobState.Enqueued;
        // The heartbeat decides wherever a job has one, whatever its start: the first job started after the threshold
        // and the third long before it.
        JobRecord[] jobs =
        [
            Claimed("a-before", startedAt: Now.AddHours(1), heartbeatAt: Now - Microsecond),
            Claimed("b-equal", startedAt: Now.AddHours(-1), heartbeatAt: Now),
            Claimed("c-after", startedAt: Now.AddHours(-1), heartbeatAt: Now + Microsecond),
            Claimed("d-started-before", startedAt: Now.AddSeconds(-1), heartbeatAt: null),
            Claimed("e-started-after", startedAt: Now + Microsecond, heartbeatAt: null),
            enqueued,
        ];
        foreach (JobRecord job in jobs)
            await scope.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);

        int sent = scope.CommandTexts.Count;
        int logged = scope.StoreLog.Count;
        IReadOnlyList<JobRecord> requeued = await scope
            .Store.RequeueAbandonedJobsAsync(Now + BelowTheMicrosecond, cancellation)
            .ConfigureAwait(false);

        Check.Equal("a-before, b-equal, d-started-before", Ids(requeued), "the jobs requeued, by id");
        // One read, then one update per abandoned job, each on its own.
        Check.Equal("RCCC", Shape(scope, sent), "the commands of the sweep");
        Check.Equal("", Logged(scope, logged), "the lines the store logged");
        foreach (JobRecord job in jobs)
        {
            JobRecord? returned = requeued.SingleOrDefault(other => other.Id == job.Id);
            if (returned is not null)
            {
                Check.Equal(JobState.Enqueued, returned.State, $"{job.Id}: the state returned");
                Check.True(returned.StartedAt is null, $"{job.Id}: a start time was returned");
                Check.True(returned.ServerName is null, $"{job.Id}: a server name was returned");
                Check.True(returned.CancellationRequestedAt is null, $"{job.Id}: a cancellation request was returned");
                Check.True(returned.ClaimId is null, $"{job.Id}: a claim was returned");
                Check.True(returned.HeartbeatAt is null, $"{job.Id}: a heartbeat was returned");
                // What the requeue writes, on the job as it was created: every other column is as it was.
                job.State = JobState.Enqueued;
                job.StartedAt = null;
                job.ServerName = null;
                job.CancellationRequestedAt = null;
                job.ClaimId = null;
                job.HeartbeatAt = null;
                Check.Equal(Describe(job), Describe(returned), $"{job.Id}: the returned job against the one created");
            }
            Check.Equal(
                Describe(job),
                Describe((await scope.Store.GetJobAsync(job.Id, cancellation).ConfigureAwait(false))!),
                $"{job.Id}: the row"
            );
        }
    }

    public static async Task Jobs_a_renewal_between_the_sweeps_read_and_write_keeps_the_job(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        JobRecord abandoned = Claimed("abandoned", startedAt: Now.AddHours(-2), heartbeatAt: Now.AddHours(-1));
        await scope.Store.CreateJobAsync(abandoned, cancellation).ConfigureAwait(false);
        int sent = scope.CommandTexts.Count;
        int logged = scope.StoreLog.Count;

        DatabaseConnection holder = await scope.Server.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            DatabaseConnection watcher = await scope.Server.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (watcher.ConfigureAwait(false))
            {
                Task<IReadOnlyList<JobRecord>>? sweep = null;
                IReadOnlyList<JobRecord> requeued;
                try
                {
                    DatabaseTransaction holding = await holder
                        .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                        .ConfigureAwait(false);
                    await using (holding.ConfigureAwait(false))
                    {
                        string waiting = await LockWaitersQueryAsync(scope, holder, cancellation).ConfigureAwait(false);
                        long locked = await LockRowAsync(scope, holder, "Jobs", "abandoned", cancellation).ConfigureAwait(false);
                        Check.Equal(1L, locked, "the rows the other session locked");

                        // The sweep reads the job as abandoned, and its update waits on the row.
                        sweep = scope.Store.RequeueAbandonedJobsAsync(Now, cancellation);
                        var waited = Stopwatch.StartNew();
                        bool blocked = false;
                        while (!blocked && !sweep.IsCompleted && waited.Elapsed < TimeSpan.FromSeconds(30))
                        {
                            blocked = await ScalarAsync(watcher, waiting, cancellation).ConfigureAwait(false) == 1;
                            if (!blocked)
                                await Task.Delay(20, cancellation).ConfigureAwait(false);
                        }
                        Check.True(blocked, "the sweep's update waits on the row the other session locked");

                        // What the job's worker does: a renewal that puts the heartbeat past the threshold.
                        await holder
                            .CreateCommand(
                                scope.Server.Ddl(
                                    "UPDATE \"Jobs\" SET \"HeartbeatAt\" = \"HeartbeatAt\" + interval '2 hours' "
                                        + "WHERE \"Id\" = 'abandoned'",
                                    "UPDATE `Jobs` SET `HeartbeatAt` = `HeartbeatAt` + INTERVAL 2 HOUR WHERE `Id` = 'abandoned'",
                                    "UPDATE [Jobs] SET [HeartbeatAt] = DATEADD(hour, 2, [HeartbeatAt]) WHERE [Id] = 'abandoned'"
                                )
                            )
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                        await holding.CommitAsync(cancellation).ConfigureAwait(false);
                    }
                    requeued = await sweep.ConfigureAwait(false);
                }
                catch
                {
                    // The other session's transaction is disposed by now, so the lock is released and the sweep ends.
                    if (sweep is not null)
                        await ((Task)sweep).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    throw;
                }

                Check.Equal(0, requeued.Count, "the jobs the sweep returned");
                Check.Equal("RC", Shape(scope, sent), "the read and the update of the sweep");
                Check.Equal("", Logged(scope, logged), "the lines the store logged");
                JobRecord row = (await scope.Store.GetJobAsync("abandoned", cancellation).ConfigureAwait(false))!;
                Check.Equal(JobState.Processing, row.State, "the state of the renewed job");
                Check.Equal("claim-abandoned", row.ClaimId, "the claim of the renewed job");
                abandoned.HeartbeatAt = Now.AddHours(1);
                Check.Equal(Describe(abandoned), Describe(row), "the row, as created but for the renewed heartbeat");
            }
        }
    }

    public static async Task Jobs_two_sweeps_return_each_abandoned_job_once(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        for (int i = 0; i < 50; i++)
        {
            await scope
                .Store.CreateJobAsync(
                    Claimed(
                        string.Create(CultureInfo.InvariantCulture, $"abandoned-{i:00}"),
                        startedAt: Now.AddHours(-1),
                        heartbeatAt: Now.AddSeconds(-(i % 10))
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
        }
        for (int i = 0; i < 5; i++)
        {
            await scope
                .Store.CreateJobAsync(
                    Claimed(
                        string.Create(CultureInfo.InvariantCulture, $"live-{i}"),
                        startedAt: Now.AddHours(-1),
                        heartbeatAt: Now + ((i + 1) * Microsecond)
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
        }

        int sent = scope.CommandTexts.Count;
        IReadOnlyList<JobRecord>[] sweeps = await TwoAtOnceAsync(
                scope,
                store => store.RequeueAbandonedJobsAsync(Now, cancellation)
            )
            .ConfigureAwait(false);

        JobRecord[] returned = [.. sweeps.SelectMany(sweep => sweep)];
        Check.Equal(50, returned.Length, "the jobs the two sweeps returned");
        Check.Equal(50, returned.Select(job => job.Id).Distinct(StringComparer.Ordinal).Count(), "the distinct ids");
        foreach (IReadOnlyList<JobRecord> sweep in sweeps)
            Check.Equal(Ids(sweep.OrderBy(job => job.Id, StringComparer.Ordinal)), Ids(sweep), "one sweep's jobs, by id");
        Check.True(
            !scope.CommandTexts.Skip(sent).Any(text => text is "BEGIN" or "COMMIT"),
            "a sweep opened a transaction around its updates"
        );
        Dictionary<string, string> rows = (
            await scope.Store.GetJobsByStateAsync(JobState.Enqueued, 0, 1000, cancellation).ConfigureAwait(false)
        ).ToDictionary(job => job.Id, Describe, StringComparer.Ordinal);
        Check.Equal(50, rows.Count, "the rows that are Enqueued");
        foreach (JobRecord job in returned)
        {
            Check.True(job.ClaimId is null, $"{job.Id}: a claim was returned");
            Check.Equal(rows[job.Id], Describe(job), $"{job.Id}: the returned job against its row");
        }
        Check.Equal(
            "live-0, live-1, live-2, live-3, live-4",
            Ids(
                (await scope.Store.GetJobsByStateAsync(JobState.Processing, 0, 100, cancellation).ConfigureAwait(false)).OrderBy(
                    job => job.Id,
                    StringComparer.Ordinal
                )
            ),
            "the jobs still processing"
        );
    }

    public static async Task Jobs_a_batch_that_fails_midway_returns_what_it_changed(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        foreach (bool requeue in (bool[])[false, true])
        {
            await BatchOfThreeAsync(server, requeue, refused: 2, cancellation).ConfigureAwait(false);
            await BatchOfThreeAsync(server, requeue, refused: 1, cancellation).ConfigureAwait(false);
            await BatchOfThreeAsync(server, requeue, refused: 0, cancellation).ConfigureAwait(false);
        }
    }

    // One batch over three jobs: the scheduled transition, or the requeue. `refused` is the place, in the order the
    // batch takes its jobs, of the job whose update the server refuses; with 0 no update is refused and the call is
    // cancelled when its second update is logged.
    private static async Task BatchOfThreeAsync(DatabaseServer server, bool requeue, int refused, CancellationToken cancellation)
    {
        await using var schema = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(schema, cancellation).ConfigureAwait(false);
        string batch = string.Create(
            CultureInfo.InvariantCulture,
            $"{(requeue ? "the requeue" : "the scheduled transition")}, refused {refused}"
        );
        // The scheduled transition takes its jobs by due time, which is not their order by id here.
        string[] ids = requeue ? ["job-1", "job-2", "job-3"] : ["job-3", "job-1", "job-2"];
        JobState untouched = requeue ? JobState.Processing : JobState.Scheduled;
        for (int i = 0; i < ids.Length; i++)
        {
            await scope
                .Store.CreateJobAsync(
                    requeue
                        ? Claimed(ids[i], startedAt: Now.AddHours(-2), heartbeatAt: Now.AddHours(-1))
                        : Due(ids[i], Now.AddSeconds(i - 3)),
                    cancellation
                )
                .ConfigureAwait(false);
        }
        if (refused > 0)
        {
            string home = scope.Home;
            await schema
                .ExecuteAsync(
                    schema.Ddl(
                        $"CREATE FUNCTION {home}.drt_refuse_update() RETURNS trigger LANGUAGE plpgsql AS "
                            + $"'BEGIN IF NEW.\"Id\" = ''{ids[refused - 1]}'' THEN "
                            + "RAISE EXCEPTION ''refused'' USING ERRCODE = ''23514''; END IF; RETURN NEW; END'",
                        $"CREATE TRIGGER drt_refuse BEFORE UPDATE ON `Jobs` FOR EACH ROW BEGIN IF NEW.`Id` = '{ids[refused - 1]}' "
                            + "THEN SIGNAL SQLSTATE '23514' SET MESSAGE_TEXT = 'refused'; END IF; END",
                        $"CREATE TRIGGER drt_refuse ON [Jobs] AFTER UPDATE AS IF EXISTS (SELECT 1 FROM inserted WHERE [Id] = '{ids[refused - 1]}') "
                            + "THROW 50001, 'refused', 1"
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
            if (schema.By(postgres: true, mysql: false, sqlserver: false))
            {
                await schema
                    .ExecuteAsync(
                        $"CREATE TRIGGER drt_refuse BEFORE UPDATE ON {home}.\"Jobs\" "
                            + $"FOR EACH ROW EXECUTE FUNCTION {home}.drt_refuse_update()",
                        cancellation
                    )
                    .ConfigureAwait(false);
            }
        }

        using var call = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        int[] updates = [0];
        if (refused == 0)
        {
            scope.OnCommandText = text =>
            {
                if (text.StartsWith("UPDATE ", StringComparison.Ordinal) && Interlocked.Increment(ref updates[0]) == 2)
                    call.Cancel();
            };
        }
        int sent = scope.CommandTexts.Count;
        int logged = scope.StoreLog.Count;
        Func<Task<IReadOnlyList<JobRecord>>> run = requeue
            ? () => scope.Store.RequeueAbandonedJobsAsync(Now, call.Token)
            : () => scope.Store.FetchAndEnqueueDueScheduledJobsAsync(Now, call.Token);

        string states;
        switch (refused)
        {
            case 2:
                IReadOnlyList<JobRecord> changed = await run().ConfigureAwait(false);
                Check.Equal(ids[0], Ids(changed), $"{batch}: the jobs returned");
                // The read, the first job's update and the refused one; an update of the third job would be a fourth.
                Check.Equal("RCC", Shape(scope, sent), $"{batch}: the commands");
                Check.Equal(
                    Describe((await scope.Store.GetJobAsync(ids[0], cancellation).ConfigureAwait(false))!),
                    Describe(changed[0]),
                    $"{batch}: the returned job against its row"
                );
                Check.Equal(
                    "Warning: A batch stopped after 1 rows were changed",
                    Logged(scope, logged),
                    $"{batch}: the lines the store logged"
                );
                states = $"{JobState.Enqueued}, {untouched}, {untouched}";
                break;
            case 1:
                DatabaseException failure = await Check
                    .ThrowsAsync<DatabaseException>(run, $"{batch}: a batch whose first update is refused")
                    .ConfigureAwait(false);
                Check.Equal(
                    schema.By(postgres: "23514", mysql: "23514", sqlserver: "HY000"),
                    (failure as DatabaseServerException)?.SqlState,
                    $"{batch}: the server's error"
                );
                Check.Equal("RC", Shape(scope, sent), $"{batch}: the commands");
                Check.Equal("", Logged(scope, logged), $"{batch}: the lines the store logged");
                states = $"{untouched}, {untouched}, {untouched}";
                break;
            default:
                await Check
                    .ThrowsAsync<OperationCanceledException>(run, $"{batch}: a batch cancelled after its second update")
                    .ConfigureAwait(false);
                Check.Equal("", Logged(scope, logged), $"{batch}: the lines the store logged");
                // The two updates that were sent stay: the third job is the only one not reached.
                states = $"{JobState.Enqueued}, {JobState.Enqueued}, {untouched}";
                break;
        }

        var stored = new List<string>();
        foreach (string id in ids)
            stored.Add((await scope.Store.GetJobAsync(id, cancellation).ConfigureAwait(false))!.State.ToString());
        Check.Equal(states, string.Join(", ", stored), $"{batch}: the states stored, in the batch's order");
    }

    // Two stores on the same tables make the same call at once.
    private static async Task<IReadOnlyList<JobRecord>[]> TwoAtOnceAsync(
        JobStoreScope scope,
        Func<DatabaseJobStorage, Task<IReadOnlyList<JobRecord>>> call
    )
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IReadOnlyList<JobRecord>>[] calls =
        [
            .. new[] { scope.Store, scope.NewStore() }.Select(store =>
                Task.Run(async () =>
                {
                    await start.Task.ConfigureAwait(false);
                    return await call(store).ConfigureAwait(false);
                })
            ),
        ];
        start.SetResult();
        return await Task.WhenAll(calls).ConfigureAwait(false);
    }

    private static string Ids(IEnumerable<JobRecord> jobs) => string.Join(", ", jobs.Select(job => job.Id));

    private static JobRecord Due(string id, DateTime scheduledAt)
    {
        JobRecord job = Job(id, JobState.Scheduled);
        job.ScheduledAt = scheduledAt;
        return job;
    }

    // A job a worker holds, with a cancellation requested: everything a requeue clears has a value.
    private static JobRecord Claimed(string id, DateTime startedAt, DateTime? heartbeatAt)
    {
        JobRecord job = Job(id, JobState.Processing);
        job.StartedAt = startedAt;
        job.ServerName = "server-a";
        job.CancellationRequestedAt = Now.AddMinutes(-1);
        job.ClaimId = "claim-" + id;
        job.HeartbeatAt = heartbeatAt;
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
            CreatedAt = Now.AddDays(-1),
            RetryCount = 1,
            MaxRetries = 3,
            LastError = "the first attempt failed",
            ParentJobId = "parent",
            RecurringJobId = "recurring",
            TimeoutSeconds = 30,
            RetryBaseDelaySeconds = 5,
        };
}
#endif
