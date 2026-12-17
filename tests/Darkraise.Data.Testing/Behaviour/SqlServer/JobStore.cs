#if DATA_DRIVER_SQLSERVER
using System.Globalization;
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// The database job store on SQL Server alone: the tables it creates, the indexes its bounded reads use, ids that compare
// under the database's collation, and the purge's transactions.
public static class JobStore
{
    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    // The shape of the store's three tables on SQL Server, frozen from the release that added it (README §Tables).
    private static readonly string[] Ddl =
    [
        "CREATE TABLE [JobHistory] ([Id] bigint NOT NULL IDENTITY(1,1), [Duration] time(7), [JobId] nvarchar(32) NOT NULL, [Reason] nvarchar(max), [ServerName] nvarchar(max), [State] int NOT NULL, [Timestamp] datetime2(7) NOT NULL, CONSTRAINT [PK_JobHistory] PRIMARY KEY ([Id]))",
        "CREATE TABLE [Jobs] ([Id] nvarchar(32) NOT NULL, [ArgsTypeName] nvarchar(max), [CancellationRequestedAt] datetime2(7), [ClaimId] nvarchar(32), [CompletedAt] datetime2(7), [CreatedAt] datetime2(7) NOT NULL, [HeartbeatAt] datetime2(7), [JobTypeName] nvarchar(max) NOT NULL, [LastError] nvarchar(max), [LastErrorStackTrace] nvarchar(max), [MaxRetries] int NOT NULL, [NextRetryAt] datetime2(7), [ParentJobId] nvarchar(32), [RecurringJobId] nvarchar(200), [RetryBaseDelaySeconds] int, [RetryCount] int NOT NULL, [ScheduledAt] datetime2(7), [SerializedArgs] nvarchar(max), [ServerName] nvarchar(max), [StartedAt] datetime2(7), [State] int NOT NULL, [TimeoutSeconds] int, CONSTRAINT [PK_Jobs] PRIMARY KEY ([Id]))",
        "CREATE TABLE [RecurringJobs] ([Id] nvarchar(200) NOT NULL, [ArgsTypeName] nvarchar(max), [CreatedAt] datetime2(7) NOT NULL, [CronExpression] nvarchar(max) NOT NULL, [JobTypeName] nvarchar(max) NOT NULL, [LastExecutedAt] datetime2(7), [LastJobId] nvarchar(32), [LastJobState] int, [NextExecutionAt] datetime2(7), [SerializedArgs] nvarchar(max), CONSTRAINT [PK_RecurringJobs] PRIMARY KEY ([Id]))",
        "CREATE INDEX [IX_JobHistory_JobId_Id] ON [JobHistory] ([JobId], [Id])",
        "CREATE INDEX [IX_Jobs_State_CreatedAt_Id] ON [Jobs] ([State], [CreatedAt], [Id])",
        "CREATE INDEX [IX_Jobs_State_ScheduledAt] ON [Jobs] ([State], [ScheduledAt])",
        "CREATE INDEX [IX_Jobs_State_NextRetryAt] ON [Jobs] ([State], [NextRetryAt])",
        "CREATE INDEX [IX_Jobs_State_CompletedAt] ON [Jobs] ([State], [CompletedAt])",
        "CREATE INDEX [IX_Jobs_ParentJobId] ON [Jobs] ([ParentJobId])",
    ];

    public static async Task Sqlserver_job_store_golden_ddl(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope
            .CreateAsync(server, cancellation, o => o.AutoCreateTables = true, createTables: false)
            .ConfigureAwait(false);
        Check.True(
            await scope.Store.GetJobAsync("missing", cancellation).ConfigureAwait(false) is null,
            "the first operation's read"
        );

        string[] ddl = [.. scope.CommandTexts.Where(text => text.StartsWith("CREATE ", StringComparison.Ordinal))];
        Check.Equal(string.Join("\n", Ddl), string.Join("\n", ddl), "the statements that create the tables");
    }

    public static async Task Sqlserver_job_store_bounded_reads_use_indexes(DatabaseServer server, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);

        // Some ten thousand jobs as a polled store holds them: most are finished, and few are due or running. With a large
        // share of the table due, the server rightly scans it instead.
        const string now = "CAST('2031-02-03 04:05:06' AS datetime2)";
        string aroundNow = $"DATEADD(second, value * 576, DATEADD(hour, -12, {now}))";
        (JobState State, int Count, string? Column, string? Time)[] seeds =
        [
            (JobState.Succeeded, 4000, "CompletedAt", $"DATEADD(second, -value * 864, {now})"),
            (JobState.Enqueued, 2000, null, null),
            (JobState.Scheduled, 1500, "ScheduledAt", aroundNow),
            (JobState.Failed, 1500, "NextRetryAt", aroundNow),
            (JobState.Processing, 40, "HeartbeatAt", $"DATEADD(second, -value * 180, {now})"),
            (JobState.Deleted, 300, null, null),
            (JobState.Cancelled, 200, null, null),
        ];
        foreach ((JobState state, int count, string? column, string? time) in seeds)
            await SeedJobsAsync(scope, state, count, column, time, cancellation).ConfigureAwait(false);
        await scope.Server.ExecuteAsync("UPDATE STATISTICS [Jobs] WITH FULLSCAN", cancellation).ConfigureAwait(false);

        await using JobStorageContext db = scope.CreateContext();
        DateTime hourAgo = Now.AddHours(-1);
        DateTime monthAgo = Now.AddDays(-30);
        (string Read, int Rows, Func<Task<int>> Run, string[] Uses)[] reads =
        [
            (
                "OldestEnqueued",
                8,
                async () => (await JobStatements.OldestEnqueued(db, 8).ToListAsync(cancellation).ConfigureAwait(false)).Count,
                ["seek IX_Jobs_State_CreatedAt_Id"]
            ),
            (
                "DueScheduled",
                75,
                async () =>
                    (await JobStatements.DueScheduled(db, Now).Take(1000).ToListAsync(cancellation).ConfigureAwait(false)).Count,
                ["seek IX_Jobs_State_ScheduledAt"]
            ),
            (
                "ReadyForRetry",
                75,
                async () =>
                    (await JobStatements.ReadyForRetry(db, Now).Take(1000).ToListAsync(cancellation).ConfigureAwait(false)).Count,
                ["seek IX_Jobs_State_NextRetryAt"]
            ),
            (
                "Abandoned",
                21,
                async () =>
                    (await JobStatements.Abandoned(db, hourAgo).Take(1000).ToListAsync(cancellation).ConfigureAwait(false)).Count,
                // Every index that leads with State serves the range, and the pick among them follows the statistics.
                [
                    "seek IX_Jobs_State_CreatedAt_Id",
                    "seek IX_Jobs_State_ScheduledAt",
                    "seek IX_Jobs_State_NextRetryAt",
                    "seek IX_Jobs_State_CompletedAt",
                ]
            ),
            (
                "PurgeCandidates",
                1000,
                async () =>
                    (
                        await JobStatements
                            .PurgeCandidates(db, monthAgo, monthAgo)
                            .Take(1000)
                            .ToListAsync(cancellation)
                            .ConfigureAwait(false)
                    ).Count,
                ["seek IX_Jobs_State_CompletedAt"]
            ),
        ];
        foreach ((string read, int rows, Func<Task<int>> run, string[] uses) in reads)
        {
            Dictionary<string, long> before = await IndexUsesAsync(scope, cancellation).ConfigureAwait(false);
            Check.Equal(rows, await run().ConfigureAwait(false), $"{read}: the rows read");
            Dictionary<string, long> after = await IndexUsesAsync(scope, cancellation).ConfigureAwait(false);
            string used = string.Join(", ", after.Where(use => use.Value > before[use.Key]).Select(use => use.Key));
            Check.True(
                uses.Contains(used, StringComparer.Ordinal),
                $"{read}: {(used.Length == 0 ? "no index was used" : used)}, not one of {string.Join(", ", uses)}"
            );
        }
    }

    public static async Task Sqlserver_job_store_ids_follow_collation(DatabaseServer server, CancellationToken cancellation)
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

        // Under the server's default collation, which ignores case, the second upsert replaces the first job's schedule.
        await using ServerScope home = await SqlServerServerScope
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

    // Each batch is one transaction of two deletes; the reads of at most 1,000 ids before each batch, and the last that
    // finds none, run outside them.
    public static async Task Sqlserver_job_store_purge_batches_are_transactions(
        DatabaseServer server,
        CancellationToken cancellation
    )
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

    private static string Ids(IEnumerable<RecurringJobRecord> jobs) =>
        string.Join(", ", jobs.Select(job => job.Id).Order(StringComparer.Ordinal));

    // `count` jobs of one state; a time column, when named, takes `time` for the job's number.
    private static Task SeedJobsAsync(
        JobStoreScope scope,
        JobState state,
        int count,
        string? column,
        string? time,
        CancellationToken cancellation
    )
    {
        string extraColumn = column is null ? "" : $", [{column}]";
        string extraValue = column is null ? "" : $", {time}";
        string claimColumns = state == JobState.Processing ? ", [StartedAt], [ClaimId]" : "";
        string claimValues = state == JobState.Processing ? ", CAST('2031-02-01' AS datetime2), CONCAT('c', value)" : "";
        return scope.Server.ExecuteAsync(
            string.Create(
                CultureInfo.InvariantCulture,
                $"INSERT INTO [Jobs] ([Id], [JobTypeName], [State], [CreatedAt], [RetryCount], [MaxRetries]{extraColumn}{claimColumns}) "
                    + $"SELECT CONCAT('{state}-', FORMAT(value, '00000')), 'Probe', {(int)state}, "
                    + $"DATEADD(second, value, CAST('2031-01-01' AS datetime2)), 0, 3{extraValue}{claimValues} "
                    + $"FROM GENERATE_SERIES(1, {count})"
            ),
            cancellation
        );
    }

    // How often each index of the Jobs table was sought and scanned since the server started.
    private static async Task<Dictionary<string, long>> IndexUsesAsync(JobStoreScope scope, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope
            .Server.ReadAsync(
                "SELECT i.name, COALESCE(s.user_seeks, 0), COALESCE(s.user_scans, 0) FROM sys.indexes i "
                    + "LEFT JOIN sys.dm_db_index_usage_stats s ON s.database_id = DB_ID() AND s.object_id = i.object_id "
                    + "AND s.index_id = i.index_id WHERE i.object_id = OBJECT_ID(N'Jobs')",
                cancellation
            )
            .ConfigureAwait(false);
        var uses = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (object?[] row in rows)
        {
            uses.Add($"seek {row[0]}", Convert.ToInt64(row[1], CultureInfo.InvariantCulture));
            uses.Add($"scan {row[0]}", Convert.ToInt64(row[2], CultureInfo.InvariantCulture));
        }
        return uses;
    }
}
#endif
