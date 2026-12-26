#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;
using static Darkraise.Data.Testing.Jobs.JobStoreChecks;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The database job store's first use and its three simplest operations (job storage spec §3.1, §3.7): when the tables
// are created and when not, whose tables it refuses, and what a created job reads back as.
public static class JobStoreSchema
{
    private const string NotThisStoresTables =
        "The job tables in this database lack the ClaimId and HeartbeatAt columns, so DatabaseJobStorage did not create "
        + "them (Darkraise.Jobs.EFCore creates tables of the same names). Set DatabaseJobStorageOptions.TablePrefix or "
        + "Schema to give this store its own tables.";

    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    public static async Task Jobs_auto_create_makes_the_tables_on_the_first_operation(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using (
            JobStoreScope scope = await JobStoreScope
                .CreateAsync(server, cancellation, o => o.AutoCreateTables = true, createTables: false)
                .ConfigureAwait(false)
        )
        {
            Check.Equal("", await TablesAsync(scope, scope.Home, cancellation).ConfigureAwait(false), "the tables once built");
            Check.Equal(0, scope.CommandTexts.Count, "the commands a store sends while it is built");

            Task<JobRecord?>[] reads = [.. Enumerable.Range(0, 16).Select(_ => scope.Store.GetJobAsync("missing", cancellation))];
            foreach (JobRecord? read in await Task.WhenAll(reads).ConfigureAwait(false))
                Check.True(read is null, "a job that was never created is read as null");

            Check.Equal(
                await scope.StoredNamesAsync("JobHistory, Jobs, RecurringJobs", cancellation).ConfigureAwait(false),
                await TablesAsync(scope, scope.Home, cancellation).ConfigureAwait(false),
                "the tables after the first operation"
            );
            Check.Equal(
                1,
                scope.StoreLog.Count(line => line == ("Information", "Job tables created")),
                "the creation's log lines"
            );
            string[] created = [.. scope.CommandTexts.Where(text => text.StartsWith("CREATE TABLE", StringComparison.Ordinal))];
            foreach (string table in (string[])["Jobs", "RecurringJobs", "JobHistory"])
            {
                Check.Equal(
                    1,
                    created.Count(text =>
                        text["CREATE TABLE".Length..].StartsWith(scope.Q($" \"{table}\" ("), StringComparison.Ordinal)
                    ),
                    $"the texts that create {table}"
                );
            }
            Check.Equal(3, created.Length, "the texts that create a table in sixteen first operations");
        }

        await using ServerScope other = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using ServerScope home = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        // A SQL Server scope's login may touch nothing outside its own schema.
        if (home.By(postgres: false, mysql: false, sqlserver: true))
            await other
                .ExecuteAsync($"GRANT ALTER, SELECT ON SCHEMA::[{other.Home}] TO [{home.Home}]", cancellation)
                .ConfigureAwait(false);
        await using JobStoreScope named = await JobStoreScope
            .CreateAsync(
                home,
                cancellation,
                o =>
                {
                    o.TablePrefix = "app_";
                    o.Schema = JobStoreScope.HomeOf(other);
                    o.AutoCreateTables = true;
                },
                createTables: false
            )
            .ConfigureAwait(false);
        Check.True(
            await named.Store.GetJobAsync("missing", cancellation).ConfigureAwait(false) is null,
            "the first operation of a store with a prefix and a schema"
        );
        Check.Equal(
            await named.StoredNamesAsync("app_JobHistory, app_Jobs, app_RecurringJobs", cancellation).ConfigureAwait(false),
            await TablesAsync(named, JobStoreScope.HomeOf(other), cancellation).ConfigureAwait(false),
            "the tables in the schema the options name"
        );
        Check.Equal(
            "",
            await TablesAsync(named, named.Home, cancellation).ConfigureAwait(false),
            "the tables in the schema the connection searches first"
        );
    }

    public static async Task Jobs_without_auto_create_runs_no_ddl(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope
            .CreateAsync(server, cancellation, createTables: false)
            .ConfigureAwait(false);

        DatabaseException failure = await Check
            .ThrowsAsync<DatabaseException>(
                () => scope.Store.GetJobAsync("missing", cancellation),
                "a read of a database without the tables"
            )
            .ConfigureAwait(false);
        Check.Equal(
            scope.Server.Ddl("42P01", "42S02", "42S02"),
            ServerError(failure).SqlState,
            "the missing table is the server's error"
        );
        Check.True(
            !scope.CommandTexts.Any(text => text.StartsWith("CREATE", StringComparison.Ordinal)),
            "a store without AutoCreateTables sent DDL"
        );
        Check.Equal(0, scope.StoreLog.Count, "the store's log lines");
        Check.Equal("", await TablesAsync(scope, scope.Home, cancellation).ConfigureAwait(false), "the tables afterwards");
    }

    public static async Task Jobs_refuses_tables_without_the_claim_columns(DatabaseServer server, CancellationToken cancellation)
    {
        await using var home = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using JobStoreScope scope = await JobStoreScope
            .CreateAsync(home, cancellation, createTables: false)
            .ConfigureAwait(false);
        string schema = scope.Home;
        // The columns of Darkraise.Jobs.EFCore's tables that the purge and the recurring advance name, and no claim
        // column: against them both statements would run.
        await home.ExecuteAsync(
                home.Ddl(
                    $"CREATE TABLE {schema}.\"Jobs\" (\"Id\" character varying(32) PRIMARY KEY, "
                        + "\"JobTypeName\" text NOT NULL, \"State\" integer NOT NULL, \"CompletedAt\" timestamp with time zone)",
                    "CREATE TABLE `Jobs` (`Id` varchar(32) PRIMARY KEY, `JobTypeName` longtext NOT NULL, `State` int NOT NULL, "
                        + "`CompletedAt` datetime(6))",
                    "CREATE TABLE [Jobs] ([Id] nvarchar(32) PRIMARY KEY, [JobTypeName] nvarchar(max) NOT NULL, [State] int NOT NULL, "
                        + "[CompletedAt] datetime2(7))"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await home.ExecuteAsync(
                home.Ddl(
                    $"CREATE TABLE {schema}.\"RecurringJobs\" (\"Id\" character varying(200) PRIMARY KEY, "
                        + "\"ArgsTypeName\" text, \"CreatedAt\" timestamp with time zone NOT NULL, "
                        + "\"CronExpression\" text NOT NULL, \"JobTypeName\" text NOT NULL, "
                        + "\"LastExecutedAt\" timestamp with time zone, \"LastJobId\" character varying(32), "
                        + "\"LastJobState\" integer, \"NextExecutionAt\" timestamp with time zone, \"SerializedArgs\" text)",
                    "CREATE TABLE `RecurringJobs` (`Id` varchar(200) PRIMARY KEY, `ArgsTypeName` longtext, "
                        + "`CreatedAt` datetime(6) NOT NULL, `CronExpression` longtext NOT NULL, `JobTypeName` longtext NOT NULL, "
                        + "`LastExecutedAt` datetime(6), `LastJobId` varchar(32), `LastJobState` int, "
                        + "`NextExecutionAt` datetime(6), `SerializedArgs` longtext)",
                    "CREATE TABLE [RecurringJobs] ([Id] nvarchar(200) PRIMARY KEY, [ArgsTypeName] nvarchar(max), "
                        + "[CreatedAt] datetime2(7) NOT NULL, [CronExpression] nvarchar(max) NOT NULL, [JobTypeName] nvarchar(max) NOT NULL, "
                        + "[LastExecutedAt] datetime2(7), [LastJobId] nvarchar(32), [LastJobState] int, "
                        + "[NextExecutionAt] datetime2(7), [SerializedArgs] nvarchar(max))"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await home.ExecuteAsync(
                home.Ddl(
                    $"CREATE TABLE {schema}.\"JobHistory\" (\"Id\" bigint PRIMARY KEY, \"JobId\" character varying(32) NOT NULL)",
                    "CREATE TABLE `JobHistory` (`Id` bigint PRIMARY KEY, `JobId` varchar(32) NOT NULL)",
                    "CREATE TABLE [JobHistory] ([Id] bigint PRIMARY KEY, [JobId] nvarchar(32) NOT NULL)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await home.ExecuteAsync(
                home.Ddl(
                    "INSERT INTO \"Jobs\" VALUES ('kept', 'Other', 3, '2001-01-01T00:00:00Z')",
                    "INSERT INTO `Jobs` VALUES ('kept', 'Other', 3, '2001-01-01 00:00:00')",
                    "INSERT INTO [Jobs] VALUES ('kept', 'Other', 3, '2001-01-01T00:00:00')"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await home.ExecuteAsync(scope.Q("INSERT INTO \"JobHistory\" VALUES (1, 'kept')"), cancellation).ConfigureAwait(false);
        await home.ExecuteAsync(
                home.Ddl(
                    "INSERT INTO \"RecurringJobs\" (\"Id\", \"CreatedAt\", \"CronExpression\", \"JobTypeName\", "
                        + "\"NextExecutionAt\") VALUES ('nightly', '2001-01-01T00:00:00Z', '0 0 * * *', 'Other', "
                        + "'2031-02-03T04:05:06Z')",
                    "INSERT INTO `RecurringJobs` (`Id`, `CreatedAt`, `CronExpression`, `JobTypeName`, `NextExecutionAt`) "
                        + "VALUES ('nightly', '2001-01-01 00:00:00', '0 0 * * *', 'Other', '2031-02-03 04:05:06')",
                    "INSERT INTO [RecurringJobs] ([Id], [CreatedAt], [CronExpression], [JobTypeName], [NextExecutionAt]) "
                        + "VALUES ('nightly', '2001-01-01T00:00:00', '0 0 * * *', 'Other', '2031-02-03T04:05:06')"
                ),
                cancellation
            )
            .ConfigureAwait(false);

        // A store with default options creates nothing, and still does not take the other store's tables over.
        var advanced = new RecurringJobRecord
        {
            Id = "nightly",
            JobTypeName = "Other",
            CronExpression = "0 0 * * *",
            CreatedAt = Now,
            NextExecutionAt = Now.AddDays(1),
        };
        InvalidOperationException advance = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => scope.Store.TryAdvanceRecurringJobAsync(advanced, Now, cancellation),
                "an advance by a store with default options over another store's tables"
            )
            .ConfigureAwait(false);
        Check.Equal(NotThisStoresTables, advance.Message, "the message of the advance");
        InvalidOperationException purge = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => scope.Store.PurgeJobsAsync(Now, Now, cancellation),
                "a purge by a store with default options over another store's tables"
            )
            .ConfigureAwait(false);
        Check.Equal(NotThisStoresTables, purge.Message, "the message of the purge");
        Check.True(
            scope.CommandTexts.All(text => text.StartsWith("SELECT", StringComparison.Ordinal)),
            $"a store with default options wrote to another store's tables: {string.Join(" | ", scope.CommandTexts)}"
        );
        Check.Equal(
            "nightly|2031-02-03 04:05:06",
            string.Join(
                ", ",
                await ReadAsync(
                        scope,
                        home.Ddl(
                            "SELECT \"Id\" || '|' || to_char(\"NextExecutionAt\" AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS') "
                                + "FROM \"RecurringJobs\"",
                            "SELECT CONCAT(`Id`, '|', DATE_FORMAT(`NextExecutionAt`, '%Y-%m-%d %H:%i:%s')) FROM `RecurringJobs`",
                            "SELECT CONCAT([Id], '|', CONVERT(nvarchar(19), [NextExecutionAt], 120)) FROM [RecurringJobs]"
                        ),
                        cancellation
                    )
                    .ConfigureAwait(false)
            ),
            "the other store's recurring job after the refused advance"
        );
        Check.Equal(
            "kept",
            string.Join(
                ", ",
                await ReadAsync(
                        scope,
                        home.Ddl(
                            "SELECT \"JobId\"::text FROM \"JobHistory\"",
                            "SELECT `JobId` FROM `JobHistory`",
                            "SELECT [JobId] FROM [JobHistory]"
                        ),
                        cancellation
                    )
                    .ConfigureAwait(false)
            ),
            "the other store's history after the refused purge"
        );

        InvalidOperationException ensured = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => scope.Store.EnsureCreatedAsync(cancellation),
                "EnsureCreatedAsync over another store's tables"
            )
            .ConfigureAwait(false);
        Check.Equal(NotThisStoresTables, ensured.Message, "the message of EnsureCreatedAsync");

        DatabaseJobStorage creating = scope.NewStore(o => o.AutoCreateTables = true);
        InvalidOperationException first = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => creating.GetJobAsync("kept", cancellation),
                "the first operation over another store's tables"
            )
            .ConfigureAwait(false);
        Check.Equal(NotThisStoresTables, first.Message, "the message of the first operation");
        InvalidOperationException second = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => creating.GetJobAsync("kept", cancellation),
                "the second operation over another store's tables"
            )
            .ConfigureAwait(false);
        Check.Equal(NotThisStoresTables, second.Message, "the message of the second operation");

        List<string> rows = await ReadAsync(
                scope,
                home.Ddl(
                    "SELECT \"Id\" || '|' || \"JobTypeName\" || '|' || \"State\"::text FROM \"Jobs\"",
                    "SELECT CONCAT(`Id`, '|', `JobTypeName`, '|', `State`) FROM `Jobs`",
                    "SELECT CONCAT([Id], '|', [JobTypeName], '|', [State]) FROM [Jobs]"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("kept|Other|3", string.Join(", ", rows), "the rows of the other store's table");
        Check.Equal(
            await scope.StoredNamesAsync("JobHistory, Jobs, RecurringJobs", cancellation).ConfigureAwait(false),
            await TablesAsync(scope, scope.Home, cancellation).ConfigureAwait(false),
            "the tables afterwards"
        );
        Check.Equal(0, scope.StoreLog.Count, "the store's log lines");
    }

    public static async Task Jobs_create_get_and_delete_round_trip(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);

        // 1,234,567 ticks past the second: PostgreSQL keeps microseconds, so the last tick digit is dropped.
        DateTime created = Now.AddTicks(1_234_567).ToLocalTime();
        var job = new JobRecord
        {
            Id = "round-trip",
            JobTypeName = "Sample",
            State = JobState.Failed,
            CreatedAt = created,
            MaxRetries = 3,
            LastError = "bad\0text",
        };
        await scope.Store.CreateJobAsync(job, cancellation).ConfigureAwait(false);

        JobRecord? stored = await scope.Store.GetJobAsync("round-trip", cancellation).ConfigureAwait(false);
        Check.True(stored is not null, "the created job is read");
        Check.Equal(DateTimeKind.Utc, stored!.CreatedAt.Kind, "the kind of a time read back");
        Check.Equal(Now.AddTicks(1_234_560), stored.CreatedAt, "the instant read back");
        Check.Equal("bad�text", stored.LastError, "the text read back");
        Check.Equal("Sample", stored.JobTypeName, "the job type read back");
        Check.Equal(JobState.Failed, stored.State, "the state read back");
        Check.Equal(3, stored.MaxRetries, "the retry limit read back");
        Check.Equal(
            1,
            scope.StoreLog.Count(line => line == ("Debug", "Replaced 1 characters that PostgreSQL text cannot store")),
            "the replaced-characters log lines"
        );
        Check.Equal(DateTimeKind.Local, job.CreatedAt.Kind, "the record the caller passed keeps its time");
        Check.Equal("bad\0text", job.LastError, "the record the caller passed keeps its text");

        var again = new JobRecord
        {
            Id = "round-trip",
            JobTypeName = "Other",
            State = JobState.Enqueued,
            CreatedAt = Now.AddDays(1),
            MaxRetries = 9,
        };
        await Check
            .ThrowsAsync<DbUpdateException>(
                () => scope.Store.CreateJobAsync(again, cancellation),
                "a second job with an id that exists"
            )
            .ConfigureAwait(false);
        JobRecord? kept = await scope.Store.GetJobAsync("round-trip", cancellation).ConfigureAwait(false);
        Check.True(kept is not null, "the first job is still stored");
        Check.Equal(Describe(stored), Describe(kept!), "the stored job after the refused insert");

        int texts = scope.CommandTexts.Count;
        await Check
            .ThrowsAsync<ArgumentNullException>(() => scope.Store.CreateJobAsync(null!, cancellation), "a null job")
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentNullException>(() => scope.Store.GetJobAsync(null!, cancellation), "a null id to read")
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<ArgumentNullException>(() => scope.Store.DeleteJobAsync(null!, cancellation), "a null id to delete")
            .ConfigureAwait(false);
        Check.Equal(texts, scope.CommandTexts.Count, "the commands sent for null arguments");

        await scope.Store.DeleteJobAsync("round-trip", cancellation).ConfigureAwait(false);
        Check.True(
            await scope.Store.GetJobAsync("round-trip", cancellation).ConfigureAwait(false) is null,
            "the deleted job is read as null"
        );
        await scope.Store.DeleteJobAsync("round-trip", cancellation).ConfigureAwait(false);
    }

    public static async Task Jobs_two_prefixes_use_their_own_tables(DatabaseServer server, CancellationToken cancellation)
    {
        DatabaseJobStorageOptions? held = null;
        await using JobStoreScope scope = await JobStoreScope
            .CreateAsync(
                server,
                cancellation,
                o =>
                {
                    o.TablePrefix = "a_";
                    o.AutoCreateTables = true;
                    held = o;
                },
                createTables: false
            )
            .ConfigureAwait(false);
        DatabaseJobStorage second = scope.NewStore(o =>
        {
            o.TablePrefix = "b_";
            o.AutoCreateTables = true;
        });

        await scope.Store.CreateJobAsync(Job("in-a"), cancellation).ConfigureAwait(false);
        await second.CreateJobAsync(Job("in-b"), cancellation).ConfigureAwait(false);
        Check.True(
            await second.GetJobAsync("in-a", cancellation).ConfigureAwait(false) is null,
            "the other prefix reads a_'s job"
        );
        Check.True(
            await scope.Store.GetJobAsync("in-b", cancellation).ConfigureAwait(false) is null,
            "the other prefix reads b_'s job"
        );
        Check.True(await second.GetJobAsync("in-b", cancellation).ConfigureAwait(false) is not null, "b_ reads its own job");
        Check.Equal(
            await scope
                .StoredNamesAsync("a_JobHistory, a_Jobs, a_RecurringJobs, b_JobHistory, b_Jobs, b_RecurringJobs", cancellation)
                .ConfigureAwait(false),
            await TablesAsync(scope, scope.Home, cancellation).ConfigureAwait(false),
            "the tables of two prefixes"
        );

        held!.TablePrefix = "c_";
        Check.True(
            await scope.Store.GetJobAsync("in-a", cancellation).ConfigureAwait(false) is not null,
            "a store reads its own table after its options object changed"
        );
        Check.True(
            !scope.CommandTexts.Any(text => text.Contains(scope.Q("\"c_"), StringComparison.Ordinal)),
            "a command named the prefix set after the store was built"
        );
    }

    public static async Task Jobs_a_failed_first_use_is_tried_again(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope
            .CreateAsync(server, cancellation, o => o.AutoCreateTables = true, createTables: false)
            .ConfigureAwait(false);
        using var firstCall = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        int[] cancelled = [0];
        // PostgreSQL's DDL is transactional, so the cancel lands on the first CREATE. MySQL commits each CREATE, and one
        // cancelled as it completes can leave its table (Mysql_job_store_cancelled_creation_leaves_a_drop_text), so there
        // the cancel lands on the read of the existing tables, before any DDL.
        string cancelOn = scope.Server.Ddl("CREATE", "SELECT TABLE_SCHEMA", "CREATE");
        scope.OnCommandText = text =>
        {
            if (text.StartsWith(cancelOn, StringComparison.Ordinal) && Interlocked.Exchange(ref cancelled[0], 1) == 0)
                firstCall.Cancel();
        };

        var calls = new Task<JobRecord?>[16];
        calls[0] = scope.Store.GetJobAsync("missing", firstCall.Token);
        for (int i = 1; i < calls.Length; i++)
            calls[i] = scope.Store.GetJobAsync("missing", cancellation);

        await Check
            .ThrowsAsync<OperationCanceledException>(() => calls[0], "the call whose token was cancelled during the creation")
            .ConfigureAwait(false);
        for (int i = 1; i < calls.Length; i++)
            Check.True(await calls[i].ConfigureAwait(false) is null, "a call that waited for the failed creation reads null");

        Check.Equal(1, cancelled[0], "the creation was cancelled");
        Check.Equal(
            await scope.StoredNamesAsync("JobHistory, Jobs, RecurringJobs", cancellation).ConfigureAwait(false),
            await TablesAsync(scope, scope.Home, cancellation).ConfigureAwait(false),
            "the tables after the creation was tried again"
        );
        Check.Equal(1, scope.StoreLog.Count(line => line == ("Information", "Job tables created")), "the creation's log lines");
    }

    private static JobRecord Job(string id) =>
        new()
        {
            Id = id,
            JobTypeName = "Sample",
            State = JobState.Enqueued,
            CreatedAt = Now,
            MaxRetries = 3,
        };

    // The tables of a schema (a database on MySQL), in ordinal order.
    private static async Task<string> TablesAsync(JobStoreScope scope, string schema, CancellationToken cancellation)
    {
        List<string> tables = await ReadAsync(
                scope,
                scope.Server.Ddl(
                    $"SELECT table_name::text FROM information_schema.tables WHERE table_schema = '{schema}'",
                    $"SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = '{schema}'",
                    $"SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = '{schema}'"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        tables.Sort(StringComparer.Ordinal);
        return string.Join(", ", tables);
    }

    private static async Task<List<string>> ReadAsync(JobStoreScope scope, string sql, CancellationToken cancellation)
    {
        DatabaseConnection connection = await scope.Server.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                var values = new List<string>();
                while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
                    values.Add(reader.GetString(0));
                return values;
            }
        }
    }

    private static DatabaseServerException ServerError(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is DatabaseServerException server)
                return server;
        }
        throw new BehaviourFailedException($"{error.GetType().Name} carries no server error: {error.Message}");
    }
}
#endif
