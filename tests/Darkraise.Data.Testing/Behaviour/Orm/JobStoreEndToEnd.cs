#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using Darkraise.Data.Drivers;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs.Storage.Database;
using Darkraise.Logging;
using static Darkraise.Data.Testing.Jobs.JobStoreChecks;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The database job store as a host registers it (job storage spec §3.1, §3.7): a job server runs jobs through it, two
// servers share one database, and the registration gives the store its retries and its two loggers.
public static class JobStoreEndToEnd
{
    private const string CommandCategory = "Darkraise.Data.DbContext";
    private const string StoreCategory = "Jobs.Storage";

    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    // Below the 60 seconds the suite gives a row, so that a job that never finishes fails on what the row read.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(45);

    public static async Task Jobs_a_server_runs_an_enqueued_job_to_succeeded(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var schema = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        ConcurrentBag<string> ran = [];
        await using ServiceContainer container = Host(schema, ran, "one");
        IJobStorage store = container.GetRequiredService<IJobStorage>();

        // Enqueued before the server starts: the client stores the job and then its history entry, and a running
        // worker that claims the job between the two writes its own entry first.
        string id = await container.GetRequiredService<IJobClient>().EnqueueAsync<CountingJob>().ConfigureAwait(false);
        IJobServer jobs = container.GetRequiredService<IJobServer>();
        await jobs.StartAsync(cancellation).ConfigureAwait(false);
        try
        {
            // The outcome's history entry is written after the outcome itself, so it is what the wait ends on.
            IReadOnlyList<JobHistoryEntry> history = [];
            await PollAsync(
                    async () =>
                    {
                        history = await store.GetJobHistoryAsync(id, cancellation).ConfigureAwait(false);
                        return history.Count > 0 && history[^1].State is JobState.Succeeded or JobState.Failed;
                    },
                    cancellation
                )
                .ConfigureAwait(false);

            Check.Equal(
                "Enqueued, Processing, Succeeded",
                string.Join(", ", history.Select(entry => entry.State)),
                "the job's history"
            );
            JobRecord? job = await store.GetJobAsync(id, cancellation).ConfigureAwait(false);
            Check.Equal(JobState.Succeeded, job?.State, "the job's state");
            Check.Equal(id, string.Join(", ", ran), "the jobs whose body ran");
            Check.Equal(1L, await RowCountAsync(schema, "Jobs", cancellation).ConfigureAwait(false), "the job rows");
            Check.Equal(3L, await RowCountAsync(schema, "JobHistory", cancellation).ConfigureAwait(false), "the history rows");
        }
        finally
        {
            await jobs.StopAsync().ConfigureAwait(false);
        }
    }

    public static async Task Jobs_two_servers_run_each_of_fifty_jobs_once(DatabaseServer server, CancellationToken cancellation)
    {
        await using var schema = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        ConcurrentBag<string> ran = [];
        await using ServiceContainer first = Host(schema, ran, "one");
        await using ServiceContainer second = Host(schema, ran, "two");
        IJobStorage store = first.GetRequiredService<IJobStorage>();
        Check.True(!ReferenceEquals(store, second.GetRequiredService<IJobStorage>()), "each container has a store of its own");

        // Enqueued before either server starts, so that eight workers meet a full queue.
        IJobClient client = first.GetRequiredService<IJobClient>();
        List<string> ids = [];
        for (int i = 0; i < 50; i++)
            ids.Add(await client.EnqueueAsync<CountingJob>().ConfigureAwait(false));

        IJobServer[] servers = [first.GetRequiredService<IJobServer>(), second.GetRequiredService<IJobServer>()];
        try
        {
            await Task.WhenAll(servers.Select(jobs => jobs.StartAsync(cancellation))).ConfigureAwait(false);
            JobStatistics statistics = new();
            await PollAsync(
                    async () =>
                    {
                        statistics = await store.GetStatisticsAsync(cancellation).ConfigureAwait(false);
                        return statistics.Succeeded + statistics.Failed == ids.Count;
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(50L, statistics.Succeeded, "the jobs that succeeded");
        }
        finally
        {
            await Task.WhenAll(servers.Select(jobs => jobs.StopAsync())).ConfigureAwait(false);
        }

        Check.Equal(
            string.Join(", ", ids.Order(StringComparer.Ordinal)),
            string.Join(", ", ran.Order(StringComparer.Ordinal)),
            "the jobs whose body ran, each once"
        );
        Check.Equal(50L, await RowCountAsync(schema, "Jobs", cancellation).ConfigureAwait(false), "the job rows");
        IReadOnlyList<JobRecord> succeeded = await store
            .GetJobsByStateAsync(JobState.Succeeded, 0, 100, cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            string.Join(", ", ids.Order(StringComparer.Ordinal)),
            string.Join(", ", succeeded.Select(job => job.Id).Order(StringComparer.Ordinal)),
            "the rows that are Succeeded"
        );
    }

    public static async Task Jobs_registration_wires_retries_and_the_two_loggers(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using (ServerScope schema = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false))
        {
            using var log = new RecordingSink();
            using var loggers = new SimpleLoggerFactory(LogLevel.Trace, [log]);
            int databaseRuns = 0;
            int storageRuns = 0;
            await using var container = new ServiceContainer();
            container.AddSingleton<ISimpleLoggerFactory>(loggers);
            container
                .AddJobs()
                .UseDatabaseStorage(
                    db =>
                    {
                        databaseRuns++;
                        JobStoreScope.Use(db, schema);
                    },
                    s =>
                    {
                        storageRuns++;
                        s.AutoCreateTables = true;
                    }
                );
            Check.Equal((0, 0), (databaseRuns, storageRuns), "the delegates' runs once the store is registered");

            IJobStorage store = container.GetRequiredService<IJobStorage>();
            Check.True(store is DatabaseJobStorage, "the registered store is the database store");
            Check.True(ReferenceEquals(store, container.GetRequiredService<IJobStorage>()), "the store is resolved once");
            Check.Equal((1, 1), (databaseRuns, storageRuns), "the delegates' runs once the store is resolved");
            Check.Equal(0, log.Lines.Count, "the lines logged while the store is resolved");
            Check.Equal(0L, await TableCountAsync(schema, cancellation).ConfigureAwait(false), "the tables once resolved");

            Check.True(
                await store.GetJobAsync("missing", cancellation).ConfigureAwait(false) is null,
                "a job that was never created is read as null"
            );
            Check.Equal(
                3L,
                await TableCountAsync(schema, cancellation).ConfigureAwait(false),
                "the tables after the first operation"
            );
            Check.Equal(
                "Information: Job tables created",
                string.Join('|', log.Of(StoreCategory).Select(line => $"{line.Level}: {line.Message}")),
                "the lines of the store's logger"
            );
            string[] commands = [.. log.Of(CommandCategory).Select(line => line.Message)];
            Check.True(
                commands.Any(text =>
                    text.StartsWith("Executed (", StringComparison.Ordinal)
                    && text.Contains("CREATE TABLE", StringComparison.Ordinal)
                ),
                "the context's logger holds the statements that created the tables"
            );
            Check.True(
                commands.Any(text =>
                    text.StartsWith("Executed (", StringComparison.Ordinal)
                    && text.Contains(": SELECT ", StringComparison.Ordinal)
                ),
                "the context's logger holds the read"
            );
            Check.Equal(
                CommandCategory + ", " + StoreCategory,
                string.Join(", ", log.Lines.Select(line => line.Category).Distinct().Order(StringComparer.Ordinal)),
                "the categories written to"
            );

            // The host's own logger replaces the container's for the commands, and only for them.
            using var hostLog = new RecordingSink();
            using var hostLoggers = new SimpleLoggerFactory(LogLevel.Trace, [hostLog]);
            using var otherLog = new RecordingSink();
            using var otherLoggers = new SimpleLoggerFactory(LogLevel.Trace, [otherLog]);
            ISimpleLogger other = otherLoggers.CreateLogger("other");
            await using var replaced = new ServiceContainer();
            replaced.AddSingleton<ISimpleLoggerFactory>(hostLoggers);
            replaced
                .AddJobs()
                .UseDatabaseStorage(db => JobStoreScope.Use(db, schema).UseLogger(other), s => s.AutoCreateTables = true);
            IJobStorage second = replaced.GetRequiredService<IJobStorage>();
            Check.True(
                await second.GetJobAsync("missing", cancellation).ConfigureAwait(false) is null,
                "a read through the second store"
            );
            Check.Equal(0, hostLog.Lines.Count, "the lines the container's loggers got with a logger of the host's");
            Check.True(
                otherLog.Of("other").Any(line => line.Message.StartsWith("Executed (", StringComparison.Ordinal)),
                "the host's logger holds the second store's commands"
            );
        }

        await RetriedOutcomeAsync(server, retries: true, cancellation).ConfigureAwait(false);
        await RetriedOutcomeAsync(server, retries: false, cancellation).ConfigureAwait(false);
        await ReplayedTransactionsAsync(server, cancellation).ConfigureAwait(false);
    }

    // The store's two transactions when the server refuses a statement of the first attempt with a serialization
    // failure: the strategy runs the transaction again on a context of its own, and what the call returns is the
    // committed attempt's, as if the first attempt had never been made.
    private static async Task ReplayedTransactionsAsync(DatabaseServer server, CancellationToken cancellation)
    {
        await using var schema = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var container = new ServiceContainer();
        container.AddJobs().UseDatabaseStorage(db => JobStoreScope.Use(db, schema), s => s.AutoCreateTables = true);
        IJobStorage store = container.GetRequiredService<IJobStorage>();

        string[] finished = ["old-1", "old-2", "old-3"];
        foreach (string id in finished)
        {
            await store
                .CreateJobAsync(
                    new JobRecord
                    {
                        Id = id,
                        JobTypeName = "Sample",
                        State = JobState.Succeeded,
                        CreatedAt = Now.AddDays(-31),
                        CompletedAt = Now.AddDays(-30),
                        MaxRetries = 3,
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            await store
                .AddHistoryEntryAsync(
                    id,
                    new JobHistoryEntry { State = JobState.Succeeded, Timestamp = Now.AddDays(-30) },
                    cancellation
                )
                .ConfigureAwait(false);
        }
        await store
            .CreateJobAsync(
                new JobRecord
                {
                    Id = "running",
                    JobTypeName = "Sample",
                    State = JobState.Enqueued,
                    CreatedAt = Now,
                    MaxRetries = 3,
                },
                cancellation
            )
            .ConfigureAwait(false);
        JobRecord? job = await store.FetchNextJobAsync("one", cancellation).ConfigureAwait(false);
        Check.True(job is { Id: "running", State: JobState.Processing }, "the job is claimed");

        // A sequence keeps its value when the statement that advanced it rolls back, so each trigger refuses once; on
        // MySQL a MyISAM table does, which no transaction covers.
        string home = JobStoreScope.HomeOf(schema);
        if (schema.By(postgres: false, mysql: true, sqlserver: false))
        {
            await schema
                .ExecuteAsync("CREATE TABLE drt_replays (n bigint NOT NULL) ENGINE = MyISAM", cancellation)
                .ConfigureAwait(false);
            await schema.ExecuteAsync("INSERT INTO drt_replays VALUES (0)", cancellation).ConfigureAwait(false);
        }
        else
            await schema
                .ExecuteAsync(
                    schema.Ddl(
                        $"CREATE SEQUENCE {home}.drt_replays",
                        "",
                        "CREATE SEQUENCE drt_replays START WITH 1; CREATE TABLE drt_held (n bigint NOT NULL); INSERT INTO drt_held VALUES (0)"
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
        await using HeldRow? held = await HeldRow.OpenAsync(schema, cancellation).ConfigureAwait(false);
        await schema
            .ExecuteAsync(
                schema.Ddl(
                    $"CREATE FUNCTION {home}.drt_refuse_first() RETURNS trigger LANGUAGE plpgsql AS "
                        + $"'BEGIN IF nextval(''{home}.drt_replays'') = 1 THEN "
                        + "RAISE EXCEPTION ''refused'' USING ERRCODE = ''40001''; END IF; "
                        + "IF TG_OP = ''DELETE'' THEN RETURN OLD; END IF; RETURN NEW; END'",
                    "CREATE TRIGGER drt_refuse_update BEFORE UPDATE ON `Jobs` FOR EACH ROW " + RefuseFirst("drt_replays"),
                    "CREATE TRIGGER drt_refuse_update ON [Jobs] AFTER UPDATE AS " + RefuseFirstOnSqlServer("drt_replays")
                ),
                cancellation
            )
            .ConfigureAwait(false);
        if (schema.By(postgres: true, mysql: false, sqlserver: false))
        {
            await schema
                .ExecuteAsync(
                    $"CREATE TRIGGER drt_refuse_update BEFORE UPDATE ON {home}.\"Jobs\" "
                        + $"FOR EACH ROW EXECUTE FUNCTION {home}.drt_refuse_first()",
                    cancellation
                )
                .ConfigureAwait(false);
        }

        // An update that leaves the job Processing is the transaction of two statements.
        DateTime heartbeat = Now.AddYears(60);
        job!.HeartbeatAt = heartbeat;
        Check.True(
            await store.UpdateJobAsync(job, JobState.Processing, cancellation).ConfigureAwait(false),
            "the replayed update that stays Processing"
        );
        Check.Equal(Ticks(heartbeat), Ticks(job.HeartbeatAt), "the heartbeat on the record after the replay");
        JobRecord? stored = await store.GetJobAsync("running", cancellation).ConfigureAwait(false);
        Check.Equal(JobState.Processing, stored?.State, "the stored state after the replay");
        Check.Equal(Ticks(heartbeat), Ticks(stored?.HeartbeatAt), "the stored heartbeat after the replay");
        Check.Equal(job.ClaimId, stored?.ClaimId, "the stored claim after the replay");
        Check.Equal(
            2L,
            await CounterAsync(schema, "drt_replays", cancellation).ConfigureAwait(false),
            "the update attempts the server saw"
        );

        await schema
            .ExecuteAsync(
                schema.Ddl(
                    $"DROP TRIGGER drt_refuse_update ON {home}.\"Jobs\"",
                    "DROP TRIGGER drt_refuse_update",
                    "DROP TRIGGER drt_refuse_update"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await schema
            .ExecuteAsync(
                schema.Ddl(
                    $"ALTER SEQUENCE {home}.drt_replays RESTART",
                    "UPDATE drt_replays SET n = 0",
                    "ALTER SEQUENCE drt_replays RESTART"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await schema
            .ExecuteAsync(
                schema.Ddl(
                    $"CREATE TRIGGER drt_refuse_delete BEFORE DELETE ON {home}.\"JobHistory\" "
                        + $"FOR EACH ROW EXECUTE FUNCTION {home}.drt_refuse_first()",
                    "CREATE TRIGGER drt_refuse_delete BEFORE DELETE ON `JobHistory` FOR EACH ROW " + RefuseFirst("drt_replays"),
                    "CREATE TRIGGER drt_refuse_delete ON [JobHistory] AFTER DELETE AS " + RefuseFirstOnSqlServer("drt_replays")
                ),
                cancellation
            )
            .ConfigureAwait(false);

        // The purge batch: the first attempt deletes the three jobs and is refused at its first history row, so it
        // rolls back; the second deletes them again, and the call counts that attempt alone.
        Check.Equal(
            finished.Length,
            await store.PurgeJobsAsync(Now, Now, cancellation).ConfigureAwait(false),
            "the jobs a replayed purge batch counts"
        );
        Check.Equal(1L, await RowCountAsync(schema, "Jobs", cancellation).ConfigureAwait(false), "the jobs left after the purge");
        Check.Equal(0L, await RowCountAsync(schema, "JobHistory", cancellation).ConfigureAwait(false), "the history left");
        // SQL Server's trigger runs once per statement, not once per row.
        Check.Equal(
            schema.By(postgres: 1L + finished.Length, mysql: 1L + finished.Length, sqlserver: 2L),
            await CounterAsync(schema, "drt_replays", cancellation).ConfigureAwait(false),
            "the trigger's runs over both attempts"
        );
    }

    // An outcome write whose first attempt the server refuses with a serialization failure: a store registered with
    // the provider only writes it at the second attempt, and one whose delegate turned retries off throws.
    private static async Task RetriedOutcomeAsync(DatabaseServer server, bool retries, CancellationToken cancellation)
    {
        await using var schema = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var container = new ServiceContainer();
        container
            .AddJobs()
            .UseDatabaseStorage(
                db =>
                {
                    JobStoreScope.Use(db, schema);
                    if (!retries)
                        db.EnableRetryOnFailure(0);
                },
                s => s.AutoCreateTables = true
            );
        IJobStorage store = container.GetRequiredService<IJobStorage>();
        await store
            .CreateJobAsync(
                new JobRecord
                {
                    Id = "job-1",
                    JobTypeName = "Sample",
                    State = JobState.Enqueued,
                    CreatedAt = Now,
                    MaxRetries = 3,
                },
                cancellation
            )
            .ConfigureAwait(false);
        JobRecord? job = await store.FetchNextJobAsync("one", cancellation).ConfigureAwait(false);
        Check.True(job is { State: JobState.Processing }, "the job is claimed");

        // A sequence keeps its value when the statement that advanced it rolls back, so the trigger refuses once; on
        // MySQL a MyISAM table does, which no transaction covers.
        string home = JobStoreScope.HomeOf(schema);
        if (schema.By(postgres: false, mysql: true, sqlserver: false))
        {
            await schema
                .ExecuteAsync("CREATE TABLE drt_attempts (n bigint NOT NULL) ENGINE = MyISAM", cancellation)
                .ConfigureAwait(false);
            await schema.ExecuteAsync("INSERT INTO drt_attempts VALUES (0)", cancellation).ConfigureAwait(false);
        }
        else
            await schema
                .ExecuteAsync(
                    schema.Ddl(
                        $"CREATE SEQUENCE {home}.drt_attempts",
                        "",
                        "CREATE SEQUENCE drt_attempts START WITH 1; CREATE TABLE drt_held (n bigint NOT NULL); INSERT INTO drt_held VALUES (0)"
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
        await using HeldRow? held = await HeldRow.OpenAsync(schema, cancellation).ConfigureAwait(false);
        await schema
            .ExecuteAsync(
                schema.Ddl(
                    $"CREATE FUNCTION {home}.drt_refuse_once() RETURNS trigger LANGUAGE plpgsql AS "
                        + $"'BEGIN IF nextval(''{home}.drt_attempts'') = 1 THEN "
                        + "RAISE EXCEPTION ''refused'' USING ERRCODE = ''40001''; END IF; RETURN NEW; END'",
                    "CREATE TRIGGER drt_refuse BEFORE UPDATE ON `Jobs` FOR EACH ROW " + RefuseFirst("drt_attempts"),
                    "CREATE TRIGGER drt_refuse ON [Jobs] AFTER UPDATE AS " + RefuseFirstOnSqlServer("drt_attempts")
                ),
                cancellation
            )
            .ConfigureAwait(false);
        if (schema.By(postgres: true, mysql: false, sqlserver: false))
        {
            await schema
                .ExecuteAsync(
                    $"CREATE TRIGGER drt_refuse BEFORE UPDATE ON {home}.\"Jobs\" "
                        + $"FOR EACH ROW EXECUTE FUNCTION {home}.drt_refuse_once()",
                    cancellation
                )
                .ConfigureAwait(false);
        }

        job!.State = JobState.Succeeded;
        job.CompletedAt = Now;
        string what = retries ? "retries on" : "retries off";
        if (retries)
        {
            Check.True(
                await store.UpdateJobAsync(job, JobState.Processing, cancellation).ConfigureAwait(false),
                $"{what}: the outcome write"
            );
        }
        else
        {
            DatabaseServerException refused = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => store.UpdateJobAsync(job, JobState.Processing, cancellation),
                    $"{what}: the outcome write"
                )
                .ConfigureAwait(false);
            Check.Equal(schema.By("40001", "40001", "HY000"), refused.SqlState, $"{what}: the failure thrown");
            Check.True(refused.IsTransient, $"{what}: the failure is transient");
        }

        JobRecord? stored = await store.GetJobAsync("job-1", cancellation).ConfigureAwait(false);
        Check.Equal(retries ? JobState.Succeeded : JobState.Processing, stored?.State, $"{what}: the stored state");
        Check.Equal(
            retries ? 2L : 1L,
            await CounterAsync(schema, "drt_attempts", cancellation).ConfigureAwait(false),
            $"{what}: the attempts the server saw"
        );
    }

    // A container whose job server keeps its jobs in the scope and adds the id of each job it runs to the bag.
    private static ServiceContainer Host(ServerScope schema, ConcurrentBag<string> ran, string serverName)
    {
        var container = new ServiceContainer();
        container.AddSingleton(ran);
        container
            .AddJobs(o =>
            {
                o.WorkerCount = 4;
                o.ServerName = serverName;
                o.PollingInterval = TimeSpan.FromMilliseconds(50);
            })
            .UseDatabaseStorage(db => JobStoreScope.Use(db, schema), s => s.AutoCreateTables = true)
            .AddJob<CountingJob>();
        return container;
    }

    private static async Task PollAsync(Func<Task<bool>> done, CancellationToken cancellation)
    {
        long started = Stopwatch.GetTimestamp();
        while (!await done().ConfigureAwait(false) && Stopwatch.GetElapsedTime(started) < Limit)
            await Task.Delay(50, cancellation).ConfigureAwait(false);
    }

    private static Task<long> TableCountAsync(ServerScope schema, CancellationToken cancellation) =>
        CountAsync(
            schema,
            schema.InformationSchema(
                $"SELECT count(*) FROM information_schema.tables WHERE table_schema = '{JobStoreScope.HomeOf(schema)}'"
            ),
            cancellation
        );

    private static Task<long> RowCountAsync(ServerScope schema, string table, CancellationToken cancellation) =>
        CountAsync(
            schema,
            JobStoreScope.Q(schema, $"SELECT count(*) FROM {JobStoreScope.HomeOf(schema)}.\"{table}\""),
            cancellation
        );

    private static async Task<long> CountAsync(ServerScope schema, string sql, CancellationToken cancellation)
    {
        DatabaseConnection connection = await schema.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            return await ScalarAsync(connection, sql, cancellation).ConfigureAwait(false);
    }

    // The counter's value: the last value the sequence gave, or the MySQL table's.
    private static Task<long> CounterAsync(ServerScope schema, string name, CancellationToken cancellation) =>
        CountAsync(
            schema,
            schema.Ddl(
                $"SELECT last_value FROM {JobStoreScope.HomeOf(schema)}.{name}",
                $"SELECT n FROM {name}",
                $"SELECT CAST(current_value AS bigint) FROM sys.sequences WHERE object_id = OBJECT_ID(N'{name}')"
            ),
            cancellation
        );

    // A SQL Server trigger body that counts its runs in the sequence and refuses the first with a lock timeout (error
    // 1222) on the row a HeldRow keeps locked: THROW takes no number below 50000, so a transient failure has to be real.
    // Without SET NOCOUNT ON the driver sees a count before the error, cannot tell whether work stands, and the store
    // rightly sends nothing again.
    private static string RefuseFirstOnSqlServer(string counter) =>
        $"BEGIN SET NOCOUNT ON; DECLARE @run bigint = NEXT VALUE FOR {counter}; "
        + "IF @run = 1 BEGIN SET LOCK_TIMEOUT 0; SET @run = (SELECT n FROM drt_held WITH (READCOMMITTEDLOCK)); END; END";

    // A MySQL trigger body that counts its runs in the counter and refuses the first with a deadlock, MySQL's transient
    // failure (SQLSTATE 40001, error 1213).
    private static string RefuseFirst(string counter) =>
        $"BEGIN UPDATE {counter} SET n = n + 1; IF (SELECT n FROM {counter}) = 1 THEN "
        + "SIGNAL SQLSTATE '40001' SET MYSQL_ERRNO = 1213, MESSAGE_TEXT = 'refused'; END IF; END";

    // On SQL Server, the row of drt_held, locked by a session of its own until it is disposed.
    private sealed class HeldRow(DatabaseConnection holder, DatabaseTransaction holding) : IAsyncDisposable
    {
        public static async Task<HeldRow?> OpenAsync(ServerScope schema, CancellationToken cancellation)
        {
            if (schema.By(postgres: true, mysql: true, sqlserver: false))
                return null;
            DatabaseConnection holder = await schema.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            DatabaseTransaction holding = await holder
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await holder.CreateCommand("UPDATE drt_held SET n = 1").ExecuteAsync(cancellation).ConfigureAwait(false);
            return new HeldRow(holder, holding);
        }

        public async ValueTask DisposeAsync()
        {
            await holding.DisposeAsync().ConfigureAwait(false);
            await holder.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class CountingJob(ConcurrentBag<string> ran) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            ran.Add(context.JobId);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingSink : ILogSink
    {
        private readonly List<(string? Category, string Level, string Message)> lines = [];

        public string Name => "recording";

        public LogLevel MinimumLevel => LogLevel.Trace;

        public IReadOnlyList<(string? Category, string Level, string Message)> Lines
        {
            get
            {
                lock (lines)
                    return [.. lines];
            }
        }

        public IEnumerable<(string? Category, string Level, string Message)> Of(string category) =>
            Lines.Where(line => line.Category == category);

        public void Emit(LogEvent logEvent)
        {
            ArgumentNullException.ThrowIfNull(logEvent);
            lock (lines)
                lines.Add((logEvent.SourceContext, logEvent.Level.ToString(), logEvent.RenderedMessage));
        }

        public ValueTask EmitAsync(LogEvent logEvent, CancellationToken cancellationToken = default)
        {
            Emit(logEvent);
            return ValueTask.CompletedTask;
        }

        public void Flush() { }

        public ValueTask FlushAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public void Dispose() { }
    }
}
#endif
