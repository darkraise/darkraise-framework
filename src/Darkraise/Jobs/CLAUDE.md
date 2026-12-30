# Jobs

The background job system's parts, then how it is used and what it promises: claims, stores, cancellation, timeouts, retries.
The database store's README is `src/Darkraise/Jobs/Storage/Database/README.md`.

- **Jobs/** - Background job system: `IJob`, `IJobClient` (`EnqueueAsync`/`ScheduleAsync`/`AddRecurringAsync`/`ContinueWithAsync`), `IJobServer`, `IJobMonitor`. Cron: `CronExpression`. Storage: `IJobStorage`, `FileJobStorage` (backups, `JobStorageCorruptedException`), and `Darkraise.Jobs.Storage.Database` (every public type `[Experimental("DRDATA001")]`): `DatabaseJobStorage` on the data module's public API (PostgreSQL, MySQL and SQL Server; claims, heartbeats, the conditional recurring advance and the requeue as single conditional statements), `DatabaseJobStorageOptions` (`TablePrefix`, `Schema`, `AutoCreateTables`), `JobStorageContext` and `DatabaseJobStorageRegistration.UseDatabaseStorage`; its README is `src/Darkraise/Jobs/Storage/Database/README.md`, and `tests/Darkraise.Tests/Data/Jobs/JobStoreGuardTests.cs` holds its rules (the only Jobs namespace that references `Darkraise.Data`, no raw SQL, two transactions, fixed messages). Shutdown: `JobsOptions.ShutdownTimeout`. Builder: `AddJobs()`, then `AddJob<TJob>()`/`AddJob<TJob, TArgs>()` per job type.

### Background Jobs

```csharp
public class MyJob : IJob
{
    public async Task ExecuteAsync(JobContext context, CancellationToken ct = default) { /* ... */ }
}
public class ReportJob : IJob<ReportArgs> { /* ExecuteAsync(ReportArgs args, JobContext context, CancellationToken ct) */ }
[JsonSerializable(typeof(ReportArgs))] internal partial class JobsJsonContext : JsonSerializerContext;

container.AddJobs(o => { o.WorkerCount = 4; o.TypeInfoResolver = JobsJsonContext.Default; })
    .ConfigureFileStorage(f => f.Directory = "data/jobs")  // database: .UseDatabaseStorage(db => db.UsePostgres(connectionString)) or db.UseMySql(…) or db.UseSqlServer(…)
    .AddJob<MyJob>()
    .AddJob<ReportJob, ReportArgs>();
var server = container.GetRequiredService<IJobServer>();
await server.StartAsync();
var client = container.GetRequiredService<IJobClient>();
await client.EnqueueAsync<MyJob>();
await client.ScheduleAsync<MyJob>(TimeSpan.FromMinutes(30));
await client.AddRecurringAsync<MyJob>("daily", CronExpression.Predefined.Daily);
await client.EnqueueAsync<ReportJob, ReportArgs>(new ReportArgs(2026));
```

Enqueueing a job type that was not registered with `AddJob` throws, and a stored job whose type no server registered
fails without retry, so every server sharing a job store registers every job type stored in it.
`JobsOptions.TypeInfoResolver`, `RestClientOptions.TypeInfoResolver` and `SettingsOptions.TypeInfoResolver` take a
source-generated `JsonSerializerContext` listing the types they serialize; a `PublishAot` project must supply one even
under the JIT, where reflection-based JSON is off too.

- **Claims:** `FileJobStorage.FetchNextJobAsync` gives a job an internal claim (`ClaimId`, `HeartbeatAt`); its
  worker renews it every `AbandonedJobTimeout / 4`. An update under another claim is refused, so a worker that lost its
  claim writes no outcome, and the sweep re-enqueues only a job whose claim went unrenewed for `AbandonedJobTimeout`.
  `DatabaseJobStorage` keeps the same claims in its `ClaimId` and `HeartbeatAt` columns and writes each claim, renewal
  and requeue as one conditional statement. `EfCoreJobStorage` has neither claims nor heartbeats until the EF Core
  bridge epic (M14).
- **Jobs in PostgreSQL:** `.UseDatabaseStorage(db => db.UsePostgres(connectionString), s => s.AutoCreateTables = true)`
  on the builder replaces the file storage (retries on, the database's default isolation level READ COMMITTED). The
  store's own three tables are frozen in shape and are not those of `Darkraise.Jobs.EFCore`, whose tables it refuses;
  a host that wants a wrong connection to fail its start-up calls `DatabaseJobStorage.EnsureCreatedAsync` before
  `IJobServer.StartAsync`. Servers sharing a database keep `AbandonedJobTimeout` equal and well above their clocks'
  skew (`src/Darkraise/Jobs/Storage/Database/README.md`).
- **Jobs in SQL Server** (`db.UseSqlServer(…)`): turn `READ_COMMITTED_SNAPSHOT` on for the database. Without it the store is
  still correct, but concurrent fetches deadlock and retry (sixteen workers claiming 200 jobs: about 100 deadlocks and 25 s,
  against none and 5 s).
- **A body that never returns** keeps its claim renewed, its job `Processing` and its worker busy until the process
  ends; the sweep does not run it again while its server runs. A `StopAsync` that times out stops renewing its
  claim, so a server started again in the same process may run it again once the sweep re-enqueues it.
- **A shared directory:** every process runs the same version (an older build drops every claim when it writes, so
  the newer servers' running jobs are cancelled and run again), the same `AbandonedJobTimeout`, and clocks that
  agree. Stop an older process before a newer one starts on the directory.
- **Corrupt files:** every write keeps the previous content as `<file>.bak`. An unreadable `jobs.json` or
  `recurring.json` is restored from it (the unreadable copy kept as `<file>.corrupted-<hash>`, a warning on the
  `Jobs.Storage` logger), or every operation throws `JobStorageCorruptedException` until both files are repaired or
  deleted; an unreadable history file with no readable backup restarts empty. Deleting `jobs.json` by hand restores
  it from `jobs.json.bak`: delete both to empty the queue. A restore loses the last write: a job whose completion was
  that write runs again, and an enqueue it acknowledged is gone.
- **Recurring jobs** advance with `TryAdvanceRecurringJobAsync` (compare-and-swap on `NextExecutionAt`), so an
  occurrence fires once across servers sharing a store, and one removed while firing stays removed.
- A store decorator forwards `RenewClaimAsync`, `RequeueAbandonedJobsAsync` and `TryAdvanceRecurringJobAsync`: their
  default interface bodies have no claims and no compare-and-swap.

### Job cancellation

- `IJobClient.CancelAsync(jobId)` is the only supported way to cancel a job.
- Cancellation is **terminal**: a cancelled job is never retried. Use `RequeueAsync` to run it again.
- A job body should observe its `CancellationToken` and return, or let `OperationCanceledException`
  propagate. Both reach `JobState.Cancelled`.
- `IJobCancellationSignal` is **process-local**. Cancelling a job running on another server records
  `CancellationRequestedAt` but does not interrupt it. Add a storage-polling signal when a
  multi-server deployment actually needs one.
- `DeleteAsync` on a running job stops it on any server (file store and database store): on this server at once,
  through its token; on another, at the next claim renewal, which finds the claim gone and cancels the body. A body
  on another server, or one that ignores its token, can still overlap a `RequeueAsync`.
- A cancelled, deleted or permanently failed parent fails its **whole continuation chain** (`Failed`, reason
  `Parent job '<id>' permanently failed`); `RequeueAsync` on the parent does not bring them back.
- `JobsOptions.ShutdownTimeout` (default 30 s) bounds `StopAsync`. A job still running at the timeout is named in a
  warning, loses its claim renewal and stays `Processing` until the sweep re-enqueues it after `AbandonedJobTimeout`;
  its late outcome is refused once the sweep has re-enqueued it (one written before then is kept).
  `Timeout.InfiniteTimeSpan` waits without a bound.

### Job timeouts and retries

- `[JobTimeout(seconds)]` applies to both `IJob` and `IJob<TArgs>`. A typed job's `ExecuteAsync`
  is invoked *inside* the timeout wrapper so it receives the timeout-linked token; do not
  refactor that invocation back out, which is what silently disabled the timeout before.
- A timed-out job is a **failure** and is retried; a cancelled job is terminal and is not.
- `[JobRetry(maxRetries, RetryBaseDelaySeconds = n)]` sets the per-job backoff base. Omit it and
  `JobsOptions.RetryBaseDelay` applies.
- Recovery of a job whose server died is bounded by `AbandonedJobSweepInterval` plus
  `AbandonedJobTimeout` after its last claim renewal, not by `MaintenanceInterval`.
- `AbandonedJobTimeout` takes a positive value or `Timeout.InfiniteTimeSpan`; `MaintenanceInterval` and
  `AbandonedJobSweepInterval` take 1 ms to 4,294,967,294 ms or Infinite (that loop never runs); a setter refuses any
  other value with `ArgumentOutOfRangeException`. Claims renew every quarter of the timeout, at least 1 ms apart. An
  Infinite timeout never re-enqueues and renews no claim: every server sharing the store must set it (a finite
  server's sweep runs an Infinite server's bodies again), a delete or cancel on another server no longer stops a
  body, and a lost claim is not detected.
