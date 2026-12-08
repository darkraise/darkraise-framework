#if DATA_DRIVER_POSTGRES
using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The database job store's claim (job storage spec §3.6): a candidate read, then one conditional update per candidate
// until one changes a row.
public static class JobStoreClaims
{
    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    // The clock's instant has ticks below the microsecond, which the store drops.
    private static readonly TimeSpan BelowTheMicrosecond = TimeSpan.FromTicks(1_234_567);
    private static readonly TimeSpan AsStored = TimeSpan.FromTicks(1_234_560);

    public static async Task Jobs_sixteen_fetchers_claim_each_job_once(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        scope.Clock.Advance(BelowTheMicrosecond);
        DateTime claimedAt = Now + AsStored;
        // Fifty creation times over 200 jobs, so every candidate read has ties to order by id.
        for (int i = 0; i < 200; i++)
        {
            await scope
                .Store.CreateJobAsync(
                    Enqueued(string.Create(CultureInfo.InvariantCulture, $"job-{i:000}"), Now.AddSeconds(i % 50)),
                    cancellation
                )
                .ConfigureAwait(false);
        }

        DatabaseJobStorage[] stores = [scope.Store, scope.NewStore(), scope.NewStore(), scope.NewStore()];
        var claimed = new ConcurrentQueue<(string Server, JobRecord Job)>();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loops = new List<Task>();
        for (int n = 0; n < 16; n++)
        {
            DatabaseJobStorage store = stores[n / 4];
            string serverName = string.Create(CultureInfo.InvariantCulture, $"s{n}");
            loops.Add(
                Task.Run(
                    async () =>
                    {
                        await start.Task.ConfigureAwait(false);
                        // A call that lost 33 races returns null while jobs remain, so one null does not end a loop.
                        int nulls = 0;
                        while (nulls < 2)
                        {
                            JobRecord? job = await store.FetchNextJobAsync(serverName, cancellation).ConfigureAwait(false);
                            if (job is null)
                            {
                                nulls++;
                                continue;
                            }
                            nulls = 0;
                            claimed.Enqueue((serverName, job));
                        }
                    },
                    cancellation
                )
            );
        }
        start.SetResult();
        await Task.WhenAll(loops).ConfigureAwait(false);

        (string Server, JobRecord Job)[] returned = [.. claimed];
        Check.Equal(200, returned.Length, "the jobs the sixteen loops returned");
        Check.Equal(200, returned.Select(claim => claim.Job.Id).Distinct(StringComparer.Ordinal).Count(), "the distinct ids");
        Check.Equal(
            200,
            returned.Select(claim => claim.Job.ClaimId).Distinct(StringComparer.Ordinal).Count(),
            "the distinct claim ids"
        );
        Dictionary<string, string> rows = (
            await scope.Store.GetJobsByStateAsync(JobState.Processing, 0, 1000, cancellation).ConfigureAwait(false)
        ).ToDictionary(job => job.Id, Describe, StringComparer.Ordinal);
        Check.Equal(200, rows.Count, "the rows that are Processing");
        foreach ((string serverName, JobRecord job) in returned)
        {
            Check.Equal(JobState.Processing, job.State, $"{job.Id}: the state");
            Check.Equal(32, job.ClaimId?.Length, $"{job.Id}: the length of the claim id");
            Check.Equal(Ticks(claimedAt), Ticks(job.StartedAt), $"{job.Id}: the start, as stored");
            Check.Equal(Ticks(job.StartedAt), Ticks(job.HeartbeatAt), $"{job.Id}: the heartbeat");
            Check.Equal(serverName, job.ServerName, $"{job.Id}: the server name");
            Check.Equal(rows[job.Id], Describe(job), $"{job.Id}: the returned job against its row");
        }
    }

    public static async Task Jobs_a_fetch_gives_up_after_thirty_three_lost_races(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope schema = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(schema, cancellation).ConfigureAwait(false);
        for (int i = 0; i < 40; i++)
        {
            await scope
                .Store.CreateJobAsync(
                    Enqueued(string.Create(CultureInfo.InvariantCulture, $"job-{i:00}"), Now.AddSeconds(i)),
                    cancellation
                )
                .ConfigureAwait(false);
        }
        // Every update of a job changes no row: what a fetcher sees when another worker takes each candidate first.
        await schema
            .ExecuteAsync(
                $"CREATE FUNCTION {schema.Schema}.drt_skip_update() RETURNS trigger LANGUAGE plpgsql AS "
                    + "'BEGIN RETURN NULL; END'",
                cancellation
            )
            .ConfigureAwait(false);
        await schema
            .ExecuteAsync(
                $"CREATE TRIGGER drt_skip BEFORE UPDATE ON {schema.Schema}.\"Jobs\" "
                    + $"FOR EACH ROW EXECUTE FUNCTION {schema.Schema}.drt_skip_update()",
                cancellation
            )
            .ConfigureAwait(false);

        int sent = scope.CommandTexts.Count;
        int logged = scope.StoreLog.Count;
        Check.True(
            await scope.Store.FetchNextJobAsync("s1", cancellation).ConfigureAwait(false) is null,
            "a fetch that lost every race returns null"
        );
        // One candidate after the first read, eight after each of the four that follow.
        Check.Equal("RC" + Repeat("RCCCCCCCC", 4), Shape(scope, sent), "the reads and claims of a fetch that gave up");
        Check.Equal(
            "Debug: A claim call gave up after 33 lost races",
            Logged(scope, logged),
            "the store's lines after 33 lost races"
        );
        Check.Equal(
            40,
            (await scope.Store.GetJobsByStateAsync(JobState.Enqueued, 0, 100, cancellation).ConfigureAwait(false)).Count,
            "the jobs still enqueued"
        );

        // With three jobs left a read returns three candidates, and the line counts the races that were lost.
        await schema
            .ExecuteAsync($"DELETE FROM {schema.Schema}.\"Jobs\" WHERE \"Id\" > 'job-02'", cancellation)
            .ConfigureAwait(false);
        sent = scope.CommandTexts.Count;
        Check.True(
            await scope.Store.FetchNextJobAsync("s1", cancellation).ConfigureAwait(false) is null,
            "a fetch that lost every race over three jobs returns null"
        );
        Check.Equal("RC" + Repeat("RCCC", 4), Shape(scope, sent), "the reads and claims over three jobs");
        Check.Equal(
            "Debug: A claim call gave up after 33 lost races|Debug: A claim call gave up after 13 lost races",
            Logged(scope, logged),
            "the store's lines after 13 more lost races"
        );
    }

    public static async Task Jobs_a_job_requeued_for_a_retry_is_not_claimed_from_a_stale_read(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope.Store.CreateJobAsync(Enqueued("retried", Now), cancellation).ConfigureAwait(false);
        int sent = scope.CommandTexts.Count;
        int logged = scope.StoreLog.Count;

        DatabaseConnection holder = await scope.Schema.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            DatabaseConnection watcher = await scope.Schema.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (watcher.ConfigureAwait(false))
            {
                Task<JobRecord?>? fetch = null;
                JobRecord? job;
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
                                "SELECT count(*) FROM (SELECT 1 FROM \"Jobs\" WHERE \"Id\" = 'retried' FOR UPDATE) AS held",
                                cancellation
                            )
                            .ConfigureAwait(false);
                        Check.Equal(1L, locked, "the rows the other session locked");

                        // The fetch reads the job as a candidate with RetryCount 0, and its claim waits on the row.
                        fetch = scope.Store.FetchNextJobAsync("s1", cancellation);
                        string waiting =
                            "SELECT count(*) FROM pg_stat_activity AS a WHERE a.wait_event_type = 'Lock' AND "
                            + pid.ToString(CultureInfo.InvariantCulture)
                            + " = ANY(pg_blocking_pids(a.pid))";
                        var waited = Stopwatch.StartNew();
                        bool blocked = false;
                        while (!blocked && !fetch.IsCompleted && waited.Elapsed < TimeSpan.FromSeconds(30))
                        {
                            blocked = await ScalarAsync(watcher, waiting, cancellation).ConfigureAwait(false) == 1;
                            if (!blocked)
                                await Task.Delay(20, cancellation).ConfigureAwait(false);
                        }
                        Check.True(blocked, "the claim waits on the row the other session locked");

                        // What a worker's failure and the retry scan leave: the job enqueued again, one retry counted.
                        await holder
                            .CreateCommand(
                                "UPDATE \"Jobs\" SET \"RetryCount\" = 1, \"LastError\" = 'the first attempt failed' "
                                    + "WHERE \"Id\" = 'retried'"
                            )
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                        await holding.CommitAsync(cancellation).ConfigureAwait(false);
                    }
                    job = await fetch.ConfigureAwait(false);
                }
                catch
                {
                    // The other session's transaction is disposed by now, so the lock is released and the fetch ends.
                    if (fetch is not null)
                        await ((Task)fetch).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    throw;
                }

                Check.True(job is not null, "the fetch returns the job");
                // The first claim changed no row only because its RetryCount condition no longer held: the state was
                // Enqueued throughout.
                Check.Equal("RCRC", Shape(scope, sent), "the reads and claims of the fetch");
                Check.Equal("retried", job!.Id, "the job returned");
                Check.Equal(1, job.RetryCount, "the retry count returned");
                Check.Equal("the first attempt failed", job.LastError, "the error returned");
                Check.Equal(JobState.Processing, job.State, "the state returned");
                Check.Equal(
                    Describe((await scope.Store.GetJobAsync("retried", cancellation).ConfigureAwait(false))!),
                    Describe(job),
                    "the returned job against its row"
                );
                Check.Equal("", Logged(scope, logged), "the lines the store logged");
            }
        }
    }

    public static async Task Jobs_a_fetch_returns_the_oldest_enqueued_job(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        // The Processing job is the oldest of all, and the two that share a creation time are created against their id
        // order.
        JobRecord processing = Enqueued("a-processing", Now.AddHours(-1));
        processing.State = JobState.Processing;
        processing.ServerName = "s0";
        processing.ClaimId = "c0";
        processing.HeartbeatAt = Now;
        await scope.Store.CreateJobAsync(processing, cancellation).ConfigureAwait(false);
        await scope.Store.CreateJobAsync(Enqueued("z-tied", Now.AddSeconds(1)), cancellation).ConfigureAwait(false);
        await scope.Store.CreateJobAsync(Enqueued("m-tied", Now.AddSeconds(1)), cancellation).ConfigureAwait(false);
        await scope.Store.CreateJobAsync(Enqueued("k-first", Now), cancellation).ConfigureAwait(false);
        string held = Describe((await scope.Store.GetJobAsync("a-processing", cancellation).ConfigureAwait(false))!);
        scope.Clock.Advance(BelowTheMicrosecond);
        int logged = scope.StoreLog.Count;

        var claimIds = new HashSet<string>(StringComparer.Ordinal);
        string[] expected = ["k-first", "m-tied", "z-tied"];
        for (int i = 0; i < expected.Length; i++)
        {
            string serverName = string.Create(CultureInfo.InvariantCulture, $"s{i + 1}");
            DateTime claimedAt = Now.AddSeconds(i) + AsStored;
            int sent = scope.CommandTexts.Count;
            JobRecord? job = await scope.Store.FetchNextJobAsync(serverName, cancellation).ConfigureAwait(false);
            Check.Equal(expected[i], job?.Id, $"fetch {i + 1}: the job");
            // One read and one claim: the returned job is the candidate with its five values set, not read again.
            Check.Equal("RC", Shape(scope, sent), $"fetch {i + 1}: the reads and claims");
            Check.Equal(JobState.Processing, job!.State, $"fetch {i + 1}: the state");
            Check.Equal(Ticks(claimedAt), Ticks(job.StartedAt), $"fetch {i + 1}: the start, as stored");
            Check.Equal(Ticks(claimedAt), Ticks(job.HeartbeatAt), $"fetch {i + 1}: the heartbeat");
            Check.Equal(serverName, job.ServerName, $"fetch {i + 1}: the server name");
            Check.Equal(32, job.ClaimId?.Length, $"fetch {i + 1}: the length of the claim id");
            Check.True(claimIds.Add(job.ClaimId!), $"fetch {i + 1}: a claim id of its own");
            Check.Equal(
                Describe((await scope.Store.GetJobAsync(expected[i], cancellation).ConfigureAwait(false))!),
                Describe(job),
                $"fetch {i + 1}: the returned job against its row"
            );
            scope.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        int before = scope.CommandTexts.Count;
        Check.True(
            await scope.Store.FetchNextJobAsync("s4", cancellation).ConfigureAwait(false) is null,
            "a fetch with nothing enqueued returns null"
        );
        Check.Equal("R", Shape(scope, before), "the reads and claims of a fetch with nothing enqueued");
        Check.Equal("", Logged(scope, logged), "the lines the store logged");
        Check.Equal(
            held,
            Describe((await scope.Store.GetJobAsync("a-processing", cancellation).ConfigureAwait(false))!),
            "the Processing job after the fetches"
        );

        before = scope.CommandTexts.Count;
        await Check
            .ThrowsAsync<ArgumentNullException>(() => scope.Store.FetchNextJobAsync(null!, cancellation), "a null server name")
            .ConfigureAwait(false);
        Check.Equal(before, scope.CommandTexts.Count, "the commands sent for a null server name");
    }

    // The commands a store sent from index `from` on: R for a read, C for a claim's update, ? for anything else.
    private static string Shape(JobStoreScope scope, int from) =>
        string.Concat(
            scope
                .CommandTexts.Skip(from)
                .Select(text =>
                    text.StartsWith("SELECT ", StringComparison.Ordinal) ? "R"
                    : text.StartsWith("UPDATE ", StringComparison.Ordinal) ? "C"
                    : "?"
                )
        );

    // The lines the stores logged from index `from` on.
    private static string Logged(JobStoreScope scope, int from) =>
        string.Join('|', scope.StoreLog.Skip(from).Select(line => $"{line.Level}: {line.Message}"));

    private static string Repeat(string text, int times) => string.Concat(Enumerable.Repeat(text, times));

    private static async Task<long> ScalarAsync(DatabaseConnection connection, string sql, CancellationToken cancellation)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a scalar read returns a row");
            return reader.GetInt64(0);
        }
    }

    private static JobRecord Enqueued(string id, DateTime createdAt) =>
        new()
        {
            Id = id,
            JobTypeName = "Sample",
            ArgsTypeName = "SampleArgs",
            SerializedArgs = "{\"n\":1}",
            State = JobState.Enqueued,
            CreatedAt = createdAt,
            MaxRetries = 3,
            ParentJobId = "parent",
            RecurringJobId = "recurring",
            TimeoutSeconds = 30,
            RetryBaseDelaySeconds = 5,
        };

    // Every column of a job, so that a returned job compares with its row as text.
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
            job.LastError,
            job.LastErrorStackTrace,
            job.ParentJobId,
            job.RecurringJobId,
            job.ServerName,
            job.TimeoutSeconds?.ToString(CultureInfo.InvariantCulture),
            job.RetryBaseDelaySeconds?.ToString(CultureInfo.InvariantCulture),
            Ticks(job.CancellationRequestedAt),
            job.ClaimId,
            Ticks(job.HeartbeatAt)
        );

    private static string? Ticks(DateTime? time) =>
        time is { } value ? $"{value.Ticks.ToString(CultureInfo.InvariantCulture)}{value.Kind}" : null;
}
#endif
