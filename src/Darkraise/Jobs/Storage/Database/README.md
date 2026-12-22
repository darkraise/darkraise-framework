# Darkraise.Jobs.Storage.Database

`DatabaseJobStorage` keeps the jobs of the Jobs module in a database through the data module (`Darkraise.Data`), so several job servers can share one database and each job is claimed by exactly one worker. It is tested on PostgreSQL 14 and 18, on MySQL 8.4 and 9.7 and on SQL Server 2022 and 2025, under the JIT and NativeAOT, and names no provider itself: the host's delegate does. Every public type here is `[Experimental("DRDATA001")]`, as the data module's are.

## Sample

```csharp
public sealed class ReportJob : IJob
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public static async Task<JobState> JobStoreSampleAsync(
    Action<DbContextOptionsBuilder<JobStorageContext>> useDatabase, // db.UsePostgres(…), UseMySql(…) or UseSqlServer(…)
    CancellationToken cancellation
)
{
    await using var container = new ServiceContainer();
    container
        .AddJobs()
        .UseDatabaseStorage(useDatabase) // a source or a connection string; retries are on
        .AddJob<ReportJob>();

    // Fail fast: a wrong connection or a missing right stops the start-up here, not a worker's first poll.
    var store = (DatabaseJobStorage)container.GetRequiredService<IJobStorage>();
    await store.EnsureCreatedAsync(cancellation); // creates the three tables when none of them exists

    string id = await container.GetRequiredService<IJobClient>().EnqueueAsync<ReportJob>();
    IJobServer server = container.GetRequiredService<IJobServer>();
    await server.StartAsync(cancellation);
    try
    {
        JobRecord? job = await store.GetJobAsync(id, cancellation);
        while (job?.State is not (JobState.Succeeded or JobState.Failed))
        {
            await Task.Delay(100, cancellation);
            job = await store.GetJobAsync(id, cancellation);
        }
        return job.State; // Succeeded
    }
    finally
    {
        await server.StopAsync();
    }
}
```

`UseDatabaseStorage` replaces the storage registered before it. Its two delegates run when the storage is first resolved, and no statement is sent until the store's first operation. A host that builds the store itself uses `new DatabaseJobStorage(options, storageOptions)`.

## Tables

The store owns three tables: `Jobs`, `RecurringJobs` and `JobHistory`. `DatabaseJobStorageOptions.TablePrefix` is put before each name, and `Schema` qualifies them (table creation creates a named schema that is missing). On MySQL a schema is a database: `Schema` names another database on the same server, created when missing (`CREATE SCHEMA IF NOT EXISTS`, which needs the CREATE right on it).

Nothing creates the tables by default. Either set `AutoCreateTables`, which creates them on the store's first operation, or call `EnsureCreatedAsync` before the job server starts, as the sample does. The call is the fail-fast choice: a wrong connection or a missing right then fails the host's start-up, where with `AutoCreateTables` alone it fails inside the server's loops, which log the failure and try again. `EnsureCreatedAsync` returns true when it created the tables and false when all three existed, and it throws when only some of them exist. A store that neither creates its tables nor had `EnsureCreatedAsync` called sends one read by key before its first operation, to check that the tables are its own (next but one paragraph); it runs no DDL, and while the tables are missing every operation fails on the missing table.

**The shape is frozen.** `EnsureCreatedAsync` runs no statement that changes a table once the tables exist, and the data module has no migrations yet. Until it has, a change to these tables is a breaking change that ships with the `ALTER TABLE` text a host runs by hand, in this file and in the changelog. No such change has shipped. The MySQL tables' shape is frozen the same way from the release that added MySQL, and the SQL Server tables' from the release that added SQL Server.

**Ids compare under the database's collation.** PostgreSQL compares the text keys ordinally. On MySQL the store's model names no collation, so `RecurringJobs.Id` (a host-chosen string of up to 200 characters) compares under the database's default: under MySQL's `utf8mb4_0900_ai_ci`, two ids that differ only in case or accents are one row, and the second `UpsertRecurringJobAsync` replaces the first job's schedule. A host that needs ordinal ids creates the store's database with a binary default collation (`CREATE DATABASE jobs DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin`) before the tables are created. SQL Server's usual default collation ignores case too; there it is `CREATE DATABASE jobs COLLATE Latin1_General_100_BIN2`. SQL Server also ignores trailing spaces when it compares, under every collation, so two ids that differ only in them are one row.

**`Darkraise.Jobs.EFCore` uses the same default table names with other columns.** `EnsureCreatedAsync` and the first operation of every store, whatever `AutoCreateTables` says, refuse that store's tables with an `InvalidOperationException` instead of using them, and there is no migration from it. Let the old store's jobs finish and move to an empty database, or give one of the two stores a prefix or a schema.

## Isolation and retries

Every conditional write is one statement by primary key whose affected row count tells the winner, and the store's two transactions (a purge batch, and an update of a job that stays `Processing`) begin at READ COMMITTED themselves; its single statements run at the server's default isolation level. On PostgreSQL that default must be READ COMMITTED, PostgreSQL's own: under a raised default no job is claimed twice, but a lost race is the server's serialization failure instead of a row count of zero: with retries on, the statement is sent again and changes no row, and with retries off the failure is thrown from the storage call. On MySQL the default is REPEATABLE READ, which the store accepts: InnoDB runs each conditional write as a locking read of the row's newest version, so a lost race is a row count of zero there too. A deadlock (error 1213) is transient: with retries on, the statement is sent again, and with retries off it is thrown from the storage call.

**On SQL Server, turn `READ_COMMITTED_SNAPSHOT` on for the store's database** (`ALTER DATABASE jobs SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE`, which disconnects the other sessions). The server's default is off, except on a database `EnsureCreatedAsync` created through `UseSqlServer(…, sql => sql.ManageDatabase())`, where it is on. The store is correct either way, and no job is claimed twice, but without the setting a read takes locks: a worker looking for the next job waits for a writer or deadlocks with it (error 1205, transient, so sent again with retries on and thrown with retries off), and each retry waits a second or more. Sixteen workers claiming 200 jobs met about a hundred deadlocks and took about 25 s without the setting, and met none and took 5 s with it (2026-12-17, SQL Server 2022 and 2025). Sessions run at READ COMMITTED, SQL Server's default, and a conditional write reads the row's newest version under both settings, so a lost race is a row count of zero.

Retries are on for a store registered with `UseDatabaseStorage`: the options get `EnableRetryOnFailure()` before the host's delegate runs. A statement whose failure is transient and whose outcome is known is sent again, and one whose outcome is unknown never is, so a retried claim cannot claim twice. The delegate's own `EnableRetryOnFailure(...)` replaces the setting and a count of 0 turns retries off. Without retries, one dropped connection while a worker writes a job's outcome leaves the finished job `Processing` until the abandoned-job sweep enqueues it again (`AbandonedJobTimeout`, an hour by default), and the job runs a second time. A store built with the public constructor keeps the options as the host built them, retries included.

## Clocks

A worker writes its claim's heartbeat with its own machine's clock, and the sweep of another machine compares that heartbeat with its own clock. Keep `JobsOptions.AbandonedJobTimeout` well above the largest difference between the servers' clocks, and give every server sharing the database the same value: a server whose clock runs far enough ahead takes a running job for an abandoned one and enqueues it again.

## Logging

With an `ISimpleLoggerFactory` in the container, `UseDatabaseStorage` gives the store the `Jobs.Storage` logger and its contexts the `Darkraise.Data.DbContext` logger (unless the delegate calls `UseLogger`). The store writes four lines of its own, none of which carries a job id, an argument or another value: `Job tables created` (Information), `A claim call gave up after <n> lost races` (Debug), `Replaced <n> characters that PostgreSQL text cannot store` (Debug) and `A batch stopped after <n> rows were changed` (Warning).

The public constructor takes no logger. A store built with it writes none of these lines, so a scheduled transition or a requeue that stopped midway shows only as the failed command its context logs at Error, and only when the host set `UseLogger` on the options.

## History

`GetJobHistoryAsync` returns a job's entries in the order they were inserted. `DeleteJobAsync` removes the job and keeps its history, and an entry written after its job was purged is kept too, as in the file store. Such rows are never read through the store. Remove them with:

```sql
DELETE FROM "JobHistory" h WHERE NOT EXISTS (SELECT 1 FROM "Jobs" j WHERE j."Id" = h."JobId")
```

With a prefix the two names carry it (`"app_JobHistory"`, `"app_Jobs"`), and with a schema both are qualified (`"jobs"."JobHistory"`). SQL Server names the alias after `DELETE`: `DELETE h FROM "JobHistory" h WHERE …`.

## Known hazards of the Jobs server

These belong to the Jobs server and client, not to the store, and a database makes each likelier than a local directory does, because a storage call can fail between two others.

- **A recurring occurrence can be lost.** The recurring scheduler advances a recurring job and then creates the job, as two storage calls. A storage failure between them loses that occurrence; the next one fires as scheduled.
- **A claimed job can wait for the sweep.** A worker writes a history entry after it claims a job and before it runs the body. When that write throws, the job stays `Processing` under a claim nobody renews until the sweep enqueues it again.
- **A retry can be spent on a body that never ran.** The executor reads the job before the body. When that read throws, the storage exception is recorded as the job's failure and consumes one of its retries.

The client also stores a new job and then its `Enqueued` history entry as two calls, so a running worker can claim the job between them: the history then reads `Processing`, `Enqueued`, `Succeeded` in insertion order, with timestamps that are still in order.
