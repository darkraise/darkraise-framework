#if DATA_DRIVER_MYSQL
using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// The database job store on MySQL alone (MySQL provider spec §3.11, A31): the tables it creates, the indexes its bounded
// reads use, and ids that compare under the database's collation.
public static partial class JobStore
{
    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    // The shape of the store's three tables on MySQL, frozen from the MySQL provider epic (README §Tables).
    private static readonly string[] Ddl =
    [
        "CREATE TABLE `JobHistory` (`Id` bigint NOT NULL AUTO_INCREMENT, `Duration` time(6), `JobId` varchar(32) NOT NULL, `Reason` longtext, `ServerName` longtext, `State` int NOT NULL, `Timestamp` datetime(6) NOT NULL, CONSTRAINT `PK_JobHistory` PRIMARY KEY (`Id`))",
        "CREATE TABLE `Jobs` (`Id` varchar(32) NOT NULL, `ArgsTypeName` longtext, `CancellationRequestedAt` datetime(6), `ClaimId` varchar(32), `CompletedAt` datetime(6), `CreatedAt` datetime(6) NOT NULL, `HeartbeatAt` datetime(6), `JobTypeName` longtext NOT NULL, `LastError` longtext, `LastErrorStackTrace` longtext, `MaxRetries` int NOT NULL, `NextRetryAt` datetime(6), `ParentJobId` varchar(32), `RecurringJobId` varchar(200), `RetryBaseDelaySeconds` int, `RetryCount` int NOT NULL, `ScheduledAt` datetime(6), `SerializedArgs` longtext, `ServerName` longtext, `StartedAt` datetime(6), `State` int NOT NULL, `TimeoutSeconds` int, CONSTRAINT `PK_Jobs` PRIMARY KEY (`Id`))",
        "CREATE TABLE `RecurringJobs` (`Id` varchar(200) NOT NULL, `ArgsTypeName` longtext, `CreatedAt` datetime(6) NOT NULL, `CronExpression` longtext NOT NULL, `JobTypeName` longtext NOT NULL, `LastExecutedAt` datetime(6), `LastJobId` varchar(32), `LastJobState` int, `NextExecutionAt` datetime(6), `SerializedArgs` longtext, CONSTRAINT `PK_RecurringJobs` PRIMARY KEY (`Id`))",
        "CREATE INDEX `IX_JobHistory_JobId_Id` ON `JobHistory` (`JobId`, `Id`)",
        "CREATE INDEX `IX_Jobs_State_CreatedAt_Id` ON `Jobs` (`State`, `CreatedAt`, `Id`)",
        "CREATE INDEX `IX_Jobs_State_ScheduledAt` ON `Jobs` (`State`, `ScheduledAt`)",
        "CREATE INDEX `IX_Jobs_State_NextRetryAt` ON `Jobs` (`State`, `NextRetryAt`)",
        "CREATE INDEX `IX_Jobs_State_CompletedAt` ON `Jobs` (`State`, `CompletedAt`)",
        "CREATE INDEX `IX_Jobs_ParentJobId` ON `Jobs` (`ParentJobId`)",
    ];

    public static async Task Mysql_job_store_golden_ddl(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope
            .CreateAsync(server, cancellation, o => o.AutoCreateTables = true, createTables: false)
            .ConfigureAwait(false);
        Check.True(
            await scope.Store.GetJobAsync("missing", cancellation).ConfigureAwait(false) is null,
            "the first operation's read"
        );

        string[] ddl = [.. scope.CommandTexts.Where(text => !text.StartsWith("SELECT ", StringComparison.Ordinal))];
        Check.Equal(string.Join("\n", Ddl), string.Join("\n", ddl), "the statements that create the tables");
    }

    // A first use cancelled as its first CREATE TABLE completes: each MySQL CREATE commits, and the driver closes a
    // connection whose kill may still be in flight, so the cleanup may not reach the server. The next operation then
    // either finds the tables gone and creates them, or refuses the partial set with the DROP text that clears it.
    public static async Task Mysql_job_store_cancelled_creation_leaves_a_drop_text(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope
            .CreateAsync(server, cancellation, o => o.AutoCreateTables = true, createTables: false)
            .ConfigureAwait(false);
        using var firstCall = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        int[] cancelled = [0];
        scope.OnCommandText = text =>
        {
            if (text.StartsWith("CREATE", StringComparison.Ordinal) && Interlocked.Exchange(ref cancelled[0], 1) == 0)
                firstCall.Cancel();
        };
        await Check
            .ThrowsAsync<OperationCanceledException>(
                () => scope.Store.GetJobAsync("missing", firstCall.Token),
                "the call cancelled during the creation"
            )
            .ConfigureAwait(false);
        scope.OnCommandText = null;

        try
        {
            Check.True(
                await scope.Store.GetJobAsync("missing", cancellation).ConfigureAwait(false) is null,
                "the next operation after a cleanup that reached the server"
            );
        }
        catch (InvalidOperationException refused)
        {
            const string advice = "If an interrupted EnsureCreatedAsync left them, drop them with: ";
            int at = refused.Message.IndexOf(advice, StringComparison.Ordinal);
            Check.True(at >= 0, $"the refusal of the partial set names its DROP: {refused.Message}");
            string drop = refused.Message[(at + advice.Length)..];
            Check.True(DropOfTables().IsMatch(drop), $"the refusal ends on one DROP of the tables left: {drop}");
            await scope.Server.ExecuteAsync(drop, cancellation).ConfigureAwait(false);
            Check.True(
                await scope.Store.GetJobAsync("missing", cancellation).ConfigureAwait(false) is null,
                "the next operation once the DROP ran"
            );
        }
        Check.Equal(
            await scope.StoredNamesAsync("JobHistory, Jobs, RecurringJobs", cancellation).ConfigureAwait(false),
            string.Join(
                ", ",
                (
                    await scope
                        .Server.ReadAsync(
                            $"SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = '{scope.Home}'",
                            cancellation
                        )
                        .ConfigureAwait(false)
                )
                    .Select(row => (string)row[0]!)
                    .Order(StringComparer.Ordinal)
            ),
            "the tables in the end"
        );
    }

    // The purge's batches on MySQL (job storage spec §3.5, A11): each is one transaction of two deletes, and the reads
    // of at most 1,000 ids before each batch, and the last that finds none, run outside them.
    public static async Task Mysql_job_store_purge_batches_are_transactions(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await JobStorePurge.SeedOldAsync(scope, 1500, cancellation).ConfigureAwait(false);
        int sent = scope.CommandTexts.Count;

        int purged = await scope
            .Store.PurgeJobsAsync(JobStorePurge.CompletedBefore, JobStorePurge.FailedBefore, cancellation)
            .ConfigureAwait(false);

        Check.Equal(1500, purged, "the jobs the purge returned");
        Check.Equal("R[JH]R[JH]R", JobStorePurge.Commands(scope, sent), "the commands of the purge");
        Check.Equal(
            0L,
            await JobStorePurge.CountAsync(scope, "Jobs", cancellation).ConfigureAwait(false),
            "the jobs after the purge"
        );
        Check.Equal(
            0L,
            await JobStorePurge.CountAsync(scope, "JobHistory", cancellation).ConfigureAwait(false),
            "the history after"
        );
    }

    public static async Task Mysql_job_store_bounded_reads_use_indexes(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);

        // Ten thousand jobs in the proportions of a busy store, each state's time column spread around or before Now.
        const string now = "TIMESTAMP '2031-02-03 04:05:06'";
        await SeedJobsAsync(scope, JobState.Succeeded, 4000, "CompletedAt", $"{now} - INTERVAL i * 864 SECOND", cancellation)
            .ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Enqueued, 2000, null, null, cancellation).ConfigureAwait(false);
        string aroundNow = $"{now} - INTERVAL 5 DAY + INTERVAL i * 576 SECOND";
        await SeedJobsAsync(scope, JobState.Scheduled, 1500, "ScheduledAt", aroundNow, cancellation).ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Failed, 1500, "NextRetryAt", aroundNow, cancellation).ConfigureAwait(false);
        await SeedJobsAsync(
                scope,
                JobState.Processing,
                500,
                "HeartbeatAt",
                $"{now} - INTERVAL i * 14400000 MICROSECOND",
                cancellation
            )
            .ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Deleted, 300, null, null, cancellation).ConfigureAwait(false);
        await SeedJobsAsync(scope, JobState.Cancelled, 200, null, null, cancellation).ConfigureAwait(false);
        await scope.Server.ExecuteAsync("ANALYZE TABLE `Jobs`", cancellation).ConfigureAwait(false);

        await using JobStorageContext db = scope.CreateContext();
        DateTime hourAgo = Now.AddHours(-1);
        DateTime monthAgo = Now.AddDays(-30);
        (string Read, Func<Task<int>> Run, object[] Parameters, string[] Indexes)[] reads =
        [
            (
                "OldestEnqueued",
                async () => (await JobStatements.OldestEnqueued(db, 8).ToListAsync(cancellation).ConfigureAwait(false)).Count,
                [(int)JobState.Enqueued, 8],
                ["IX_Jobs_State_CreatedAt_Id"]
            ),
            (
                "DueScheduled",
                async () =>
                    (await JobStatements.DueScheduled(db, Now).Take(1000).ToListAsync(cancellation).ConfigureAwait(false)).Count,
                [(int)JobState.Scheduled, Now, 1000],
                ["IX_Jobs_State_ScheduledAt"]
            ),
            (
                "ReadyForRetry",
                async () =>
                    (await JobStatements.ReadyForRetry(db, Now).Take(1000).ToListAsync(cancellation).ConfigureAwait(false)).Count,
                [(int)JobState.Failed, Now, 1000],
                ["IX_Jobs_State_NextRetryAt"]
            ),
            (
                "Abandoned",
                async () =>
                    (await JobStatements.Abandoned(db, hourAgo).Take(1000).ToListAsync(cancellation).ConfigureAwait(false)).Count,
                [(int)JobState.Processing, hourAgo, 1000],
                // A range on State = Processing: every index that leads with State serves it, and the planner's pick among
                // them follows the statistics.
                [
                    "IX_Jobs_State_CreatedAt_Id",
                    "IX_Jobs_State_ScheduledAt",
                    "IX_Jobs_State_NextRetryAt",
                    "IX_Jobs_State_CompletedAt",
                ]
            ),
            (
                "PurgeCandidates",
                async () =>
                    (
                        await JobStatements
                            .PurgeCandidates(db, monthAgo, monthAgo)
                            .Take(1000)
                            .ToListAsync(cancellation)
                            .ConfigureAwait(false)
                    ).Count,
                [
                    (int)JobState.Succeeded,
                    monthAgo,
                    (int)JobState.Failed,
                    monthAgo,
                    (int)JobState.Cancelled,
                    monthAgo,
                    (int)JobState.Deleted,
                    1000,
                ],
                // A disjunction over four states ordered by Id: (State, CompletedAt) and the primary key both serve it.
                ["IX_Jobs_State_CompletedAt", "PRIMARY"]
            ),
        ];
        int[] counts = [8, 750, 750, 251, 1000];
        for (int i = 0; i < reads.Length; i++)
        {
            (string read, Func<Task<int>> run, object[] parameters, string[] indexes) = reads[i];
            Check.Equal(counts[i], await run().ConfigureAwait(false), $"{read}: the rows read");
            string sql = scope.CommandTexts[^1];
            Check.Equal(parameters.Length, sql.Count(c => c == '?'), $"{read}: the parameters of {sql}");
            (string type, string? key) = await PlanAsync(scope, sql, parameters, cancellation).ConfigureAwait(false);
            Check.True(type != "ALL", $"{read} scans the whole table: {sql}");
            Check.True(
                key is not null && indexes.Contains(key, StringComparer.Ordinal),
                $"{read} uses {key ?? "no index"}, not one of {string.Join(", ", indexes)}"
            );
        }
    }

    public static async Task Mysql_job_store_ids_follow_collation(DatabaseServer server, CancellationToken cancellation)
    {
        // The scope's own database is binary: ids compare as C# compares them.
        await using (JobStoreScope binary = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false))
        {
            await UpsertTwoAsync(binary, cancellation).ConfigureAwait(false);
            Check.Equal(
                "Nightly, nightly",
                Ids(await binary.Store.GetAllRecurringJobsAsync(cancellation).ConfigureAwait(false)),
                "the recurring jobs under a binary collation"
            );
        }

        // Under the server's default collation (utf8mb4_0900_ai_ci) two ids that differ only in case are one row: the
        // second upsert replaces the first job's schedule.
        await using ServerScope home = await MySqlServerScope
            .OpenWithServerDefaultCollationAsync(server, cancellation)
            .ConfigureAwait(false);
        await using JobStoreScope folded = await JobStoreScope.CreateAsync(home, cancellation).ConfigureAwait(false);
        await UpsertTwoAsync(folded, cancellation).ConfigureAwait(false);
        IReadOnlyList<RecurringJobRecord> stored = await folded
            .Store.GetAllRecurringJobsAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("Nightly", Ids(stored), "the recurring jobs under the server's default collation");
        Check.Equal("0 12 * * *", stored[0].CronExpression, "the schedule the second upsert left");
    }

    private static async Task UpsertTwoAsync(JobStoreScope scope, CancellationToken cancellation)
    {
        foreach ((string id, string cron) in ((string, string)[])[("Nightly", "0 0 * * *"), ("nightly", "0 12 * * *")])
        {
            await scope
                .Store.UpsertRecurringJobAsync(
                    new RecurringJobRecord
                    {
                        Id = id,
                        JobTypeName = "Sample",
                        CronExpression = cron,
                        CreatedAt = Now,
                        NextExecutionAt = Now.AddDays(1),
                    },
                    cancellation
                )
                .ConfigureAwait(false);
        }
    }

    [GeneratedRegex(@"^DROP TABLE IF EXISTS `(?:JobHistory|Jobs|RecurringJobs)`(?:, `(?:JobHistory|Jobs|RecurringJobs)`)*$")]
    private static partial Regex DropOfTables();

    private static string Ids(IEnumerable<RecurringJobRecord> jobs) =>
        string.Join(", ", jobs.Select(job => job.Id).Order(StringComparer.Ordinal));

    // `count` jobs of one state; a time column, when named, takes `time` for the job's number i.
    private static Task SeedJobsAsync(
        JobStoreScope scope,
        JobState state,
        int count,
        string? column,
        string? time,
        CancellationToken cancellation
    )
    {
        const string digit =
            "(SELECT 0 AS d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 "
            + "UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9)";
        string extraColumn = column is null ? "" : $", `{column}`";
        string extraValue = column is null ? "" : $", {time}";
        string startedAt = state == JobState.Processing ? ", `StartedAt`, `ClaimId`" : "";
        string startedValue = state == JobState.Processing ? $", TIMESTAMP '2031-02-01 00:00:00', CONCAT('c', i)" : "";
        return scope.Server.ExecuteAsync(
            string.Create(
                CultureInfo.InvariantCulture,
                $"INSERT INTO `Jobs` (`Id`, `JobTypeName`, `State`, `CreatedAt`, `RetryCount`, `MaxRetries`{extraColumn}{startedAt}) "
                    + $"SELECT CONCAT('{state}-', LPAD(i, 5, '0')), 'Probe', {(int)state}, "
                    + $"TIMESTAMP '2031-01-01 00:00:00' + INTERVAL i SECOND, 0, 3{extraValue}{startedValue} "
                    + $"FROM (SELECT a.d + 10 * b.d + 100 * c.d + 1000 * e.d + 1 AS i FROM {digit} AS a, {digit} AS b, "
                    + $"{digit} AS c, {digit} AS e) AS n WHERE i <= {count}"
            ),
            cancellation
        );
    }

    // EXPLAIN of `sql` with its parameters: the access type and the index of the plan's first row.
    private static async Task<(string Type, string? Key)> PlanAsync(
        JobStoreScope scope,
        string sql,
        object[] parameters,
        CancellationToken cancellation
    )
    {
        DatabaseConnection connection = await scope.Server.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand command = connection.CreateCommand("EXPLAIN FORMAT=TRADITIONAL " + sql);
            foreach (object parameter in parameters)
            {
                if (parameter is int number)
                    command.Parameters.Add(number);
                else
                    command.Parameters.Add((DateTime)parameter);
            }
            RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the plan has a row");
                int type = Ordinal(reader, "type");
                int key = Ordinal(reader, "key");
                return (reader.IsNull(type) ? "" : reader.GetString(type), reader.IsNull(key) ? null : reader.GetString(key));
            }
        }
    }

    private static int Ordinal(RowReader reader, string name)
    {
        for (int i = 0; i < reader.FieldCount; i++)
        {
            if (reader.GetFieldName(i) == name)
                return i;
        }
        throw new BehaviourFailedException($"EXPLAIN has no column {name}");
    }
}
#endif
