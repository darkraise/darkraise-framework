# Data context, change tracking and saving Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn the data module's model into a unit of work: tracked entities, snapshot change detection, atomic `SaveChangesAsync` and `FindAsync` on PostgreSQL through a new SQL dialect, with transactions, an opt-in retry that never replays an unknown outcome, misuse detection, dependency-injection registration and command logging.

**Architecture:** `Darkraise.Data.Sql` gains the abstract `SqlDialect` (statement text and casts) and `Providers.Postgres` its `PostgresSqlDialect`; `Darkraise.Data.ChangeTracking` holds the public entries and state enum and the internal state manager, identity map and two misuse guards; the root `Darkraise.Data` builds statements from entries, runs them through the driver contract (one command, or a transaction whose `BEGIN` travels with the first batch, or under a per-save savepoint in a user transaction), applies read-back values only after the commit, and wraps it all in an execution strategy. Failure paths are tested against a scripted fake driver in `tests/Darkraise.Tests`; server behaviour runs in both hosts of the behaviour suite, each test in its own schema.

**Tech Stack:** .NET 10 (BCL only), xUnit v3 (`Darkraise.Tests`), the data behaviour suite (`Darkraise.Data.Testing`) in its JIT host and its NativeAOT host `darkraise-data-tests`, PostgreSQL 14 and 18 (`tools/data/servers.py`).

**Spec:** docs/dforge/specs/2026-12-02-data-context-saving-design.md

**Execution:** inline — `claude --model opus --effort high` — risk-3 tasks (saving atomicity, outcome and cancellation rules, transactions and savepoints, misuse guards, retries)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: self-hosted Linux pool, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-context-saving`

**Plan review:** 2026-12-03 — dforge:judge-opus — executability 14 / coherence 14 / coverage 16 / assumptions 15 (round 2)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. Layer table (G5, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`, unchanged by this plan): `ChangeTracking` references only `Metadata` and `Drivers`; `Sql` only `Drivers`; `Metadata` only `Drivers`; `Providers`/`Providers.Postgres` may reference `Drivers`, `Sql`, `Metadata`, `ChangeTracking` (and `Drivers.Postgres`); the root `Darkraise.Data` references all of them, and only `PostgresDbContextOptionsExtensions` in the root may name `Providers.Postgres` or `Drivers.Postgres`. `Darkraise.DependencyInjection` is referenced only from the root; `Darkraise.Logging` from any row. New root-namespace code lives directly in `src/Darkraise/Data/` (a new subfolder would be a new namespace the layer table does not know).
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`); every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8). The public types this plan adds are exactly: `EntityState`, `EntityEntry`, `EntityEntry<TEntity>` (`Darkraise.Data.ChangeTracking`), and `DatabaseFacade`, `IDbContextTransaction`, `IExecutionStrategy`, `DbUpdateException`, `DbUpdateConcurrencyException`, `DataRegistration` (`Darkraise.Data`). Everything else is `internal`.
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn`; `tools/warnings.sh core` adds none.
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`); no G3 member (`PropertyInfo.GetValue`/`SetValue`, `MethodBase.Invoke`, `Delegate.DynamicInvoke`, …); no `UnconditionalSuppressMessage`; `GuardRules.Production`'s three allow lists do not change (A25). Code over a runtime `Type` reaches generic code only through the model's own per-type objects (`RuntimeEntityType`, its binders), never by constructing a generic type or method.
- Every type parameter that reaches entity reflection is annotated `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]` and constrained `where TEntity : class`; `AddDbContext`'s `TContext` carries `PublicConstructors | PublicProperties`.
- R5 / gate 9: with `EnableSensitiveDataLogging` off, no log line, exception message or `ToString` of this plan's types carries a parameter, row or key value. With it on, only the places spec §3.10 lists carry values.
- Names and behaviour follow EF Core 10.0.15; no file adapts EF Core or Npgsql code, so no origin header is added.
- `OperationCanceledException` is never wrapped (architecture §3.8). `DbUpdateException` derives from `DatabaseException` and sets `IsTransient`/`OutcomeUnknown` through its internal constructor.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` do it themselves). A filtered xUnit run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"`.
- Server tests need the containers: `python3 tools/data/servers.py up --out <file>` once, then `DARKRAISE_DATA_SERVERS=<file>`; stop them with `python3 tools/data/servers.py down` before the task ends. A behaviour row runs in the xUnit host as `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=<comma-separated names> systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`.
- NativeAOT publish of the data test app: `export DATA_AOT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$DATA_AOT" -m:2'; dotnet build-server shutdown`; any trim or AOT warning fails it. Check `df -h /tmp` first; with under 2 GB free, give `mktemp -d` a directory under the worktree's `obj/`.
- A behaviour test is written once in `tests/Darkraise.Data.Testing`, listed in `BehaviourSuite.All` (server rows) inside `#if DATA_DRIVER_POSTGRES`, and runs in both hosts; only `BehaviourSuiteTests` carries `Category=Database`. `BehaviourRegistration` fails on a behaviour method not listed.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

All types below are `internal` unless the Global Constraints list them as public. `TEntity : class` throughout. Spec sections are cited as §n.

- **C1 Statement descriptions and dialect** (`Darkraise.Data.Sql`, `Sql/SqlStatements.cs`, `Sql/SqlDialect.cs`).
  `readonly record struct SqlTable(string? Schema, string Name)`; `readonly record struct SqlColumn(string Name, string StoreType, ScalarKind Kind)`;
  `sealed record InsertStatement(SqlTable Table, IReadOnlyList<SqlColumn> Written, IReadOnlyList<SqlColumn> Returning)`;
  `sealed record UpdateStatement(SqlTable Table, IReadOnlyList<SqlColumn> Set, IReadOnlyList<SqlColumn> Key, IReadOnlyList<SqlColumn> Returning)`;
  `sealed record DeleteStatement(SqlTable Table, IReadOnlyList<SqlColumn> Key)`;
  `sealed record SelectByKeyStatement(SqlTable Table, IReadOnlyList<SqlColumn> Columns, IReadOnlyList<SqlColumn> Key)`.
  `abstract class SqlDialect`: `public abstract string Quote(string identifier)` (embedded quote doubled); `public string Table(SqlTable table)`; `public abstract string Placeholder(int ordinal)` (1-based); `public abstract string ParameterCast(SqlColumn column)` (`""` or `::<unsized type>`); `public abstract string SelectColumn(SqlColumn column)` (`"c"` or `"c"::<type> AS "c"`); `public string Generate(InsertStatement)`, `Generate(UpdateStatement)`, `Generate(DeleteStatement)`, `Generate(SelectByKeyStatement)`. Parameters are numbered in the order: written/set columns, then key columns.
  Golden forms (PostgreSQL): `INSERT INTO "Notes" ("Body") VALUES ($1) RETURNING "Id"`; `INSERT INTO "app"."Notes" DEFAULT VALUES RETURNING "Id", "Created"`; `UPDATE "Notes" SET "Body" = $1 WHERE "Id" = $2`; `UPDATE "Notes" SET "Body" = $1 WHERE "A" = $2 AND "B" = $3 RETURNING "Stamp"`; `DELETE FROM "Notes" WHERE "Id" = $1`; `SELECT "Id", "Body" FROM "Notes" WHERE "Id" = $1`; a cast parameter `$1::jsonb`; a cast column `"Amount"::bigint AS "Amount"`; `"Odd""Name"` for an identifier `Odd"Name`.
- **C2 PostgreSQL dialect** (`Darkraise.Data.Providers.Postgres`, `Providers/Postgres/PostgresSqlDialect.cs`, `Providers/Postgres/PostgresTypeNames.cs`). `sealed class PostgresSqlDialect : SqlDialect` with `public static PostgresSqlDialect Instance`. `static class PostgresTypeNames`: `public static string Normalize(string storeType)` (lower case, size and precision removed, aliases mapped to the canonical name: `int4`→`integer`, `int2`→`smallint`, `int8`→`bigint`, `float4`→`real`, `float8`→`double precision`, `bool`→`boolean`, `varchar`→`character varying`, `char`/`bpchar`→`character`, `timestamptz`→`timestamp with time zone`, `timestamp`→`timestamp without time zone`, `timetz`→`time with time zone`, `time`→`time without time zone`, `decimal`→`numeric`); `public static string Written(ScalarKind kind)` (the type the driver's codec writes); `public static bool Reads(ScalarKind kind, string normalizedStoreType)` (the codec reads that type's binary result). `DatabaseProvider` gains `public abstract SqlDialect Dialect { get; }`; `PostgresProvider.Dialect => PostgresSqlDialect.Instance`.
- **C3 Options** (`Darkraise.Data`). `DbContextOptions` gains `internal ISimpleLogger? Logger`, `internal bool SensitiveDataLogging`, `internal RetrySettings? Retry`, `internal Func<double>? RetryRandom`, `internal Func<TimeSpan, CancellationToken, Task>? RetryDelay` (test seam, set by the internal builder method `UseRetryClock(Func<double> random, Func<TimeSpan, CancellationToken, Task> delay)`; null means `Random.Shared.NextDouble` and `Task.Delay`); `readonly record struct RetrySettings(int MaxRetryCount, TimeSpan MaxRetryDelay)` (`RetrySettings.cs`). `DbContextOptionsBuilder<TContext>` keeps every setting in its own fields and rebuilds `Options` from all of them on every call (`UseProvider` included); public `UseLogger(ISimpleLogger logger)`, `EnableSensitiveDataLogging(bool enabled = true)`, `EnableRetryOnFailure(int maxRetryCount = 6, TimeSpan? maxRetryDelay = null)` (30 s when null; `ArgumentOutOfRangeException` for a negative count or a negative delay), each returning the builder.
- **C4 Metadata additions** (`Darkraise.Data.Metadata`). `ColumnBinder<TEntity>` gains `public abstract void Set(TEntity entity, in ScalarValue value)` (throws the binder's `InvalidOperationException` for a value its property cannot hold: null into a non-nullable property, an out-of-range or unnamed enum) and `public abstract bool TryConvertKey(object? value, out ScalarValue result)` (true only for a non-null value of exactly the property's CLR type, an enum key as its enum type). `ScalarValue` gains `public void WriteTo(ParameterWriter writer)` (`AddNull(Kind)` for null, else the kind's `Add`).
- **C5 Entries and state** (`Darkraise.Data.ChangeTracking`). Public: `enum EntityState { Detached = 0, Unchanged = 1, Deleted = 2, Modified = 3, Added = 4 }`; `abstract class EntityEntry` with `public object Entity { get; }`, `public EntityState State { get; set; }`; `sealed class EntityEntry<TEntity> : EntityEntry` with `public new TEntity Entity { get; }`. Internal: `abstract class InternalEntry` (`EntityState State`, `RuntimeEntityType EntityType`, `object Entity`, `long Order` (tracking order), `ScalarValue[]? Snapshot`, `ulong[] ToWrite`, `bool InKeyIndex`); `sealed class InternalEntry<TEntity> : InternalEntry`; `sealed class StateManager` (one per context): `EntityEntry<TEntity> Track<TEntity>(RuntimeEntityType<TEntity> type, TEntity entity, TrackOperation operation)` with `enum TrackOperation { Add, Attach, Update, Remove }`, `EntityEntry<TEntity> Entry<TEntity>(RuntimeEntityType<TEntity> type, TEntity entity)`, `void SetState(InternalEntry entry, EntityState state)`, `bool TryGetTracked<TEntity>(RuntimeEntityType<TEntity> type, in ScalarValue key, out TEntity entity)` and the `CompositeKey` overload, `void DetectChanges()` (every entry), `void DetectChanges(InternalEntry entry)`, `void PrepareAddedKeys()` (§3.3 re-keying), `IReadOnlyList<InternalEntry> Pending()` (entries `Added`, `Modified` or `Deleted`, in tracking order), `void AcceptSaved(InternalEntry entry)` (Added/Modified → Unchanged with a new snapshot and the key index entered; Deleted → detached), `void Detach(InternalEntry entry)`. A `Guid` key generated on add holding `Guid.Empty` receives `Guid.CreateVersion7()` whenever its entry becomes `Added`.
- **C6 Guards** (`Darkraise.Data.ChangeTracking`, `ChangeTracking/ConcurrencyDetector.cs`, `ChangeTracking/ConnectionHold.cs`). `sealed class ConcurrencyDetector`: `public Scope Enter(string operation)` (`readonly struct Scope : IDisposable`), throwing `InvalidOperationException` with message `A second operation was started on this context while '<operation in progress>' was still in progress. A DbContext serves one operation at a time; use one context per concurrent flow.` `sealed class ConnectionHold`: `public void Take(string holder)`, `public void Release()`, `public void ThrowIfHeld(string operation)` throwing `InvalidOperationException` with message `'<operation>' needs the context's connection, which an open stream started by '<holder>' holds until it is disposed or reaches its end.` Both use `Interlocked.Exchange`.
- **C7 Scripted fake driver** (`tests/Darkraise.Tests/Data/Saving/Fakes/`, namespace `Darkraise.Tests.Data.Saving.Fakes`). `ScriptedSource : DatabaseSource`, `ScriptedConnection : DatabaseConnection`, `ScriptedCommand : DatabaseCommand`, `ScriptedBatch : DatabaseBatch`, `ScriptedReader : RowReader`, `ScriptedTransaction : DatabaseTransaction`, `ScriptedProvider : DatabaseProvider` (dialect `PostgresSqlDialect.Instance`, mapping `PostgresStoreTypeMapping.Instance`, `ModelKey` `typeof(ScriptedProvider)`). The script is a queue of `ScriptStep` records answered in order: `ScriptStep.Rows(params StatementResult[] results)` (one per statement: `StatementResult(long RowsAffected, object?[][]? Returning = null)`), `ScriptStep.Fail(DatabaseException error, int completedStatements = 0)`, `ScriptStep.Ok()` (for `COMMIT`, `ROLLBACK`, savepoint commands), `ScriptStep.BlockUntilCancelled()`, `ScriptStep.Block(Task release, ScriptStep then)` (waits for `release`, then answers `then`), `ScriptStep.CancelThen(CancellationTokenSource source, ScriptStep then)` (cancels the caller's token source, then answers `then`), `ScriptStep.BareCancelBuffered(ScriptStep answer)` (the reader's next read whose token is cancelled throws a bare `OperationCanceledException` and keeps `answer` buffered; a read with `CancellationToken.None` then returns it), and `ScriptStep.Rows(…)` with `brokenAfter: true` (the connection reports broken once the results are read, as `CommandCancellation.End` leaves it). Recorded: `RoundTrips` (a `BeginTransactionAsync` costs none; its `BEGIN` is recorded at the head of the next command or batch, as the driver sends it), `Sent` (`IReadOnlyList<IReadOnlyList<string>>`: the SQL of each round trip), `Parameters` (per statement), `Rented`, `Returned`, `InUse`. `Errors.Transient(...)`, `Errors.Broken(...)` (a `DatabaseConnectionException` with `IsTransient` false, `OutcomeUnknown` true, as `MessageReader` reports), `Errors.Server(sqlState, statementIndex, severity = "ERROR", constraint = null)`, `Errors.Protocol(...)` build exceptions through the internal constructors. Options: `new DbContextOptionsBuilder<T>().UseProvider(new ScriptedProvider(source))`.
- **C8 Save pipeline** (`Darkraise.Data`, `SaveCommandBuilder.cs`, `SaveExecutor.cs`, `StatementCache.cs`). `StatementCache` (one per model-table entry, `ModelTable.GetOrBuild` returning `BuiltModel(RuntimeModel Model, StatementCache Statements)`; `DbContext.GetModel()` unchanged, `internal StatementCache GetStatements()` added): `public string GetOrAdd(RuntimeEntityType type, StatementForm form, ReadOnlySpan<ulong> columns, Func<string> build)`, `enum StatementForm { Insert, Update, Delete, SelectByKey }`, at most 256 texts per entity type (approximate, no lock), past that the text is built and not cached. `SaveCommandBuilder` turns `StateManager.Pending()` into `SaveCommand`s (`InternalEntry Entry`, `string Sql`, `int ReturningCount`, `long EstimatedBytes`, write action) ordered deletes, updates, inserts, each in tracking order; a `Modified` entry with nothing to set yields no command. `SaveExecutor.SaveAsync(DbContext context, CancellationToken)` returns `Task<int>` and owns round trips, checks, outcome flags and the apply phase.
- **C9 Failure types** (`Darkraise.Data`, public): `class DbUpdateException : DatabaseException` with `public IReadOnlyList<EntityEntry> Entries { get; }` and `internal DbUpdateException(string message, IReadOnlyList<EntityEntry> entries, bool isTransient, bool outcomeUnknown, Exception? innerException)`; `sealed class DbUpdateConcurrencyException : DbUpdateException` with the same internal constructor shape. Messages name entity types and, only with sensitive data logging on, key values; a committed failure's message contains `the save committed`; a user-transaction apply failure's contains `were applied in the open transaction`.
- **C10 Transactions** (`Darkraise.Data`). Public `DatabaseFacade` (`DbContext.Database`): `Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)`, `Task<IDbContextTransaction> BeginTransactionAsync(IsolationLevel isolationLevel, CancellationToken cancellationToken = default)`, `IDbContextTransaction? CurrentTransaction`, `IExecutionStrategy CreateExecutionStrategy()`. Public `IDbContextTransaction : IAsyncDisposable` with `Task CommitAsync(CancellationToken cancellationToken = default)`, `Task RollbackAsync(CancellationToken cancellationToken = default)`. Internal `ContextTransaction : IDbContextTransaction` holds the rented connection, the driver transaction, `int SavepointCounter`, `string? PendingRelease`, `Exception? FailedCause`, `bool Ended`. Savepoint names `darkraise_save_<n>`, n from 1.
- **C11 Execution strategy** (`Darkraise.Data`). Public `IExecutionStrategy` with `Task ExecuteAsync(Func<Task> operation)`, `Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)`, `Task<TResult> ExecuteAsync<TResult>(Func<Task<TResult>> operation)`, `Task<TResult> ExecuteAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)`. Internal `NonRetryingExecutionStrategy`, `RetryingExecutionStrategy(DbContext context, RetrySettings settings, Func<double> random, Func<TimeSpan, CancellationToken, Task> delay)` (production: `Random.Shared.NextDouble`, `Task.Delay`); delay before retry n is `min(MaxRetryDelay, 2^(n-1) s × (1.0 + 0.1 × random()))`. `ExecutionAttempt` holds `static AsyncLocal<ExecutionAttempt?> Current`, `bool Ended`, and the list of contexts that accepted a save inside a transaction during the attempt; the `BeginTransactionAsync` refusal message names `CreateExecutionStrategy().ExecuteAsync`; the replay refusal message contains `create and dispose the context inside the delegate`.
- **C12 Context log** (`Darkraise.Data`, `ContextLog.cs`; the escaping helper `LogText` moves from `Drivers/Postgres/LogText.cs` to `Drivers/LogText.cs`, namespace `Darkraise.Data.Drivers`, unchanged). Lines: `Information` `Executed (<ms> ms): <sql> [Parameters: $1=<v>, $2=<v>]` (sensitive off: `[Parameters: ?, ?]`; no bracket with no parameter); `Information` for `BEGIN`, `COMMIT`, `ROLLBACK`, `SAVEPOINT`/`RELEASE SAVEPOINT`/`ROLLBACK TO SAVEPOINT` the same form; `Error` `Failed (<ms> ms) <ExceptionType> <SqlState>: <sql>` plus ` constraint=<c> table=<t> column=<col> message=<text>` for the parts the `DatabaseServerException` has; `Warning` `Save of <n> entries (<entity types>) failed: <rolled back|committed|outcome unknown>; IsTransient=<b>, OutcomeUnknown=<b>`; `Warning` `Retry <n> of <max> in <ms> ms after <ExceptionType> <SqlState or ->`; `Debug` `Model built for <context type>:` plus `ToDebugString()`. Category `Darkraise.Data.DbContext`.
- **C13 Registration** (`Darkraise.Data`, `DataRegistration.cs`, public static): `AddDbContext<[DAM(PublicConstructors | PublicProperties)] TContext>(this IServiceRegistry registry, Action<DbContextOptionsBuilder<TContext>> configure, ServiceLifetime lifetime = ServiceLifetime.Scoped) where TContext : DbContext` and the `Action<IServiceResolver, DbContextOptionsBuilder<TContext>>` overload, each returning `IServiceRegistry`; a second call for one `TContext` throws `InvalidOperationException` `DbContext <TContext full name> is already registered; AddDbContext registers a context type once.`
- **C14 Schema scope** (`tests/Darkraise.Data.Testing/Behaviour/Postgres/SchemaScope.cs`, `#if DATA_DRIVER_POSTGRES`): `sealed class SchemaScope : IAsyncDisposable` with `static Task<SchemaScope> CreateAsync(DatabaseServer server, CancellationToken)`, `string Schema` (`drt_` + 16 lower-case hex digits), `PostgresSource Source` (its own source, `Search Path` = `<schema>, public`; `CreateAsync` runs `CREATE EXTENSION IF NOT EXISTS citext SCHEMA public` first), `DbContextOptions<TContext> Options<TContext>() where TContext : DbContext` (`UsePostgres(Source)`), `Task ExecuteAsync(string sql, CancellationToken)` (DDL helper); `DisposeAsync` disposes the source, then drops the schema with `CASCADE` on a separate connection.

## Assumptions (evidence)

- The PostgreSQL cast rule of spec §3.12 decides from the store type's name alone whether a parameter of the kind's written type is accepted and whether the codec reads the column: unverified — Task 1 verifies it on postgres-14 and postgres-18 before anything builds on it.
- `RowReader.RecordsAffected` is the per-statement row count once a statement's result is read to its end, -1 before (`src/Darkraise/Data/Drivers/RowReader.cs`, read 2026-12-02).
- The driver's `BeginTransactionAsync` defers `BEGIN` to the next command or batch (`PostgresRowReader._beginPending`, `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs`); a save-owned transaction therefore costs no extra round trip for its `BEGIN`.
- `PostgresRowReader.ThrowIfCancelled` throws a bare `OperationCanceledException` without reading the server's answer and without changing the reader's state, so a later read with `CancellationToken.None` continues where it stopped (`src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs`, `ThrowIfCancelled`, read 2026-12-02); Task 11's `Read_continues_after_a_bare_cancel` verifies it on the real reader.
- The driver reports a connection break on read as `IsTransient` false, `OutcomeUnknown` true (`Protocol/MessageReader.cs`), and `ServerErrors.ToException` marks only `40001` and `40P01` transient (spec review F3, 2026-12-02).
- `ServiceContainer.Register` replaces a registration silently and `IsRegistered(Type)` exists (`src/Darkraise/DependencyInjection/ServiceContainer.cs`, `IServiceRegistry.cs`); a synchronous scope disposal calls `Dispose()` and swallows its exception (`DisposableTracker.DisposeAll`).
- Pool counts for A18 are reachable through `PostgresSource.Pool` (`Open`, `InUse`, `Idle`, internal) on a server, and through `ScriptedSource.InUse` on the fake.
- The server images (`tools/data/compose.yml`, official PostgreSQL 14 and 18) ship the `citext` contrib extension: unverified — Task 1 verifies it with `CREATE EXTENSION IF NOT EXISTS citext SCHEMA public` on each server before its row. Test schemas search `<schema>, public` so the extension's type resolves while tables are created in the test schema, and `DROP SCHEMA … CASCADE` never drops the extension.
- The pool steps use `--minimum-expected-tests 60` (`.github/workflows/portable-tests.yml`, steps `Data tests` and `Data tests (NativeAOT)`); Task 21 raises both by the server rows added. The Windows no-server step (`ci.yml`, `--minimum-expected-tests 9`) does not change: this plan adds no `LocalChecks` row.
- Tasks 3, 6, 9, 12, 15, 18 and 21 run the Integration check (every third task, as the Task check line says).
- Plan review round 2 left 12 Minor findings (`.dforge/sdd/2026-12-02-data-context-saving/plan-review-round-2-report.md`); they do not change what is built and are read by the session where its task touches them.

## Task index

1. Cast rule verified on the servers
2. Statement forms and the statement cache
3. Options that accumulate
4. Metadata for saving and finding
5. Entries, states and the identity map
6. Context tracking members and change detection
7. Scripted fake driver and FindAsync
8. Saving: statements, round trips and batches
9. Failed saves: exceptions, entries and an unchanged tracker
10. Outcome flags and failures after the commit
11. Cancellation of a save
12. User transactions
13. Savepoints per save
14. Concurrent use, the connection hold and disposal
15. Execution strategy and retries
16. Command logging and sensitive data
17. AddDbContext
18. Schema per test and server saves
19. Server failures and transactions
20. README Saving section and documentation
21. NativeAOT publish, guards and CI counts

---

### Task 1: Cast rule verified on the servers

**Files:**
- Create: `src/Darkraise/Data/Sql/SqlStatements.cs`
- Create: `src/Darkraise/Data/Sql/SqlDialect.cs`
- Create: `src/Darkraise/Data/Providers/Postgres/PostgresTypeNames.cs`
- Create: `src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs`
- Modify: `src/Darkraise/Data/Providers/DatabaseProvider.cs`
- Modify: `src/Darkraise/Data/Providers/Postgres/PostgresProvider.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/CastRule.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/PostgresCastTests.cs`

**Interfaces:**
- Produces: C1 (the casts, `Quote`, `Table`, `Placeholder`, `SelectColumn`; the four `Generate` methods may throw `NotImplementedException` until Task 2), C2.

**Items:** 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/PostgresCastTests.cs::Normalize_maps_aliases` (unit): theory over (`int4`, `integer`), (`INT4`, `integer`), (`varchar(50)`, `character varying`), (`numeric(10,2)`, `numeric`), (`timestamptz`, `timestamp with time zone`), (`timestamp(3)`, `timestamp without time zone`), (`float8`, `double precision`), (`bpchar`, `character`), (`decimal(5)`, `numeric`), (`jsonb`, `jsonb`); asserts `PostgresTypeNames.Normalize(input) == expected`; fails today because the type does not exist.
- `…::Parameter_cast` (unit): theory over (`jsonb`, String → `::jsonb`), (`citext`, String → `::citext`), (`numeric(10,2)`, Int32 → `::numeric`), (`character varying(50)`, String → `::character varying`), (`integer`, Int32 → ``), (`int4`, Int32 → ``), (`text`, String → ``), (`date`, DateTime → ``), (`timestamp with time zone`, DateTime → ``), (`my_domain`, String → `::my_domain`); asserts `PostgresSqlDialect.Instance.ParameterCast(new SqlColumn("c", storeType, kind))`.
- `…::Select_column_cast` (unit): theory over (`numeric`, Int64 → `"c"::bigint AS "c"`), (`numeric(12,4)`, Double → `"c"::double precision AS "c"`), (`date`, DateTime → `"c"::timestamp without time zone AS "c"`), (`integer`, Int32 → `"c"`), (`character varying(20)`, String → `"c"`); asserts `SelectColumn`.
- `…::Quote_doubles_embedded_quotes` (unit): `Quote("Odd\"Name") == "\"Odd\"\"Name\""`, `Table(new SqlTable("app", "Notes")) == "\"app\".\"Notes\""`, `Placeholder(3) == "$3"`.
- `tests/Darkraise.Data.Testing/Behaviour/Postgres/CastRule.cs::Every_kind_round_trips_under_its_store_types` (integration, postgres-14 and postgres-18): in a fresh `drt_cast_<16 hex>` schema (created and dropped with `CASCADE` by the test itself; Task 18 generalises it), after `CREATE EXTENSION IF NOT EXISTS citext SCHEMA public`, for every `ScalarKind` creates one table per store type in this list — the kind's `PostgresStoreTypeMapping` default, each alias of it from C2, and for String `jsonb` (value `{"a":1}`), `citext`, `character varying(50)`, a domain `drt_text_domain` over `text`; for Int32 and Decimal `numeric(12,2)`; for DateTime `date` (value Kind `Unspecified`, midnight) — inserts one row with `INSERT … VALUES ($1<ParameterCast>)` written through the driver's `ParameterWriter`, reads it back with `SELECT <SelectColumn> …` through the matching `RowReader` getter, and asserts the read value equals the written one (jsonb compared after `jsonb` normalisation: the test writes `{"a": 1}` and expects `{"a": 1}`); fails today because the dialect does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PostgresCastTests"`
Expected: FAIL — build errors, `PostgresTypeNames` and `PostgresSqlDialect` not found.

- [ ] **Step 3: Implement**

1. `SqlStatements.cs` and `SqlDialect.cs` as C1; `Quote`, `Table`, `Placeholder` and `SelectColumn` are implemented here, the four `Generate` methods in Task 2.
2. `PostgresTypeNames.Written(kind)`: read the type OID `PostgresParameterWriter` sends for each `ScalarKind` (`src/Darkraise/Data/Drivers/Postgres/`) and map OID to canonical name; DateTime has no single written type (its Kind decides) and `ParameterCast` never casts it. `Reads(kind, type)`: the canonical names whose OIDs the row reader's getter for that kind accepts, read from the driver source the same way.
3. `ParameterCast` returns `""` when the kind is DateTime or `Normalize(storeType) == Written(kind)`, otherwise `"::" + Normalize(storeType)`; an unknown name is cast. `SelectColumn` returns the quoted name when `Reads(kind, Normalize(storeType))`, otherwise `"<q>"::<Written(kind) or, for DateTime, timestamp without time zone> AS "<q>"`.
4. `DatabaseProvider.Dialect` (C2) and `PostgresProvider.Dialect`.
5. `CastRule.cs` as above, listed in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES` for provider `postgres`.
6. **If a server row fails**, the riskiest assumption of the spec is false: stop executing the plan, record the failing kind and store type in the plan's Assumptions, and ask the owner (the alternative is reading `pg_type`/`pg_cast` at model build). Do not widen the name table to make one row pass unless the failure is a missing alias.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PostgresCastTests"`, then with the servers up: `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=Every_kind_round_trips_under_its_store_types systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS on postgres-14 and postgres-18; then `python3 tools/data/servers.py down`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Sql src/Darkraise/Data/Providers tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Sql
git commit -m "feat(data): verify the PostgreSQL cast rule"
```

### Task 2: Statement forms and the statement cache

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlDialect.cs`
- Create: `src/Darkraise/Data/StatementCache.cs`
- Modify: `src/Darkraise/Data/ModelTable.cs`
- Modify: `src/Darkraise/Data/DbContext.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/PostgresStatementTests.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/StatementCacheTests.cs`

**Interfaces:**
- Consumes: C1, C2.
- Produces: C1's `Generate` methods; C8's `StatementCache`, `StatementForm`, `BuiltModel`, `DbContext.GetStatements()`.

**Items:** 2
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/PostgresStatementTests.cs::Generates_golden_text` (unit): theory over every golden form of C1 (insert with and without `RETURNING`, insert `DEFAULT VALUES` with `RETURNING`, update with single and composite key, update with `RETURNING`, delete, select by key single and composite, schema-qualified table, an identifier holding a double quote, a `jsonb` parameter cast in an insert, a `numeric` column cast in a `RETURNING` and in a select); asserts `PostgresSqlDialect.Instance.Generate(statement)` equals the golden string exactly; fails today because `Generate` throws.
- `tests/Darkraise.Tests/Data/Saving/StatementCacheTests.cs::Same_key_builds_once` (unit): `GetOrAdd` twice with one entity type, form and column bits calls `build` once and returns the same instance; different bits or form call it again; fails today because the type does not exist.
- `…::Caps_at_256_per_entity_type` (unit): after 256 distinct keys for one type, a 257th key calls `build` on each request (counted twice for two requests) while a cached key still calls it zero times; another entity type still caches.
- `…::Shared_by_contexts_of_one_model` (unit): two contexts of one type and options give the same `GetStatements()` instance.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PostgresStatementTests|FullyQualifiedName~StatementCacheTests"`
Expected: FAIL — `NotImplementedException` from `Generate`; `StatementCache` not found.

- [ ] **Step 3: Implement**

1. The four `Generate` methods: column lists comma-separated with `", "`, `WHERE` key columns joined with `" AND "`, `RETURNING` columns through `SelectColumn`, parameters through `Placeholder` + `ParameterCast`, numbered as C1 says; an insert with no written column is `INSERT INTO <table> DEFAULT VALUES`.
2. `StatementCache` as C8: a `ConcurrentDictionary` keyed by (`Type`, `StatementForm`, column bits as a string or a value-equal struct) plus a per-type counter read without a lock.
3. `ModelTable` entries keep a `StatementCache` beside the model (`BuiltModel`); `DbContext.GetStatements()` returns it, checking disposal as `GetModel()` does. The model does not refer to the cache.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data
git commit -m "feat(data): generate statements and cache their text"
```

### Task 3: Options that accumulate

**Files:**
- Modify: `src/Darkraise/Data/DbContextOptions.cs`
- Modify: `src/Darkraise/Data/DbContextOptionsOfTContext.cs`
- Modify: `src/Darkraise/Data/DbContextOptionsBuilder.cs`
- Create: `src/Darkraise/Data/RetrySettings.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/OptionsTests.cs`

**Interfaces:**
- Produces: C3.

**Items:** 4
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/OptionsTests.cs::Settings_survive_UsePostgres_in_any_order` (unit, A34): theory over the six orders of `UseLogger(logger)`, `EnableSensitiveDataLogging()`, `EnableRetryOnFailure(3, TimeSpan.FromSeconds(5))` around `UsePostgres("Host=localhost;Username=u;Password=p")`; asserts `Options.Logger` is the logger, `SensitiveDataLogging` true, `Retry` equals `new RetrySettings(3, TimeSpan.FromSeconds(5))` and `Provider` is a `PostgresProvider`; fails today because the members do not exist.
- `…::Retry_defaults` (unit): `EnableRetryOnFailure()` gives `RetrySettings(6, 30 s)`; `EnableRetryOnFailure(-1)` and a negative delay throw `ArgumentOutOfRangeException`; `EnableSensitiveDataLogging(false)` after `true` gives false.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Saving.OptionsTests"`
Expected: FAIL — build errors, `UseLogger` not found.

- [ ] **Step 3: Implement**

1. `DbContextOptions` gains the five internal values of C3 through its `private protected` constructor; `DbContextOptions<TContext>`'s internal constructor takes them; the internal `UseRetryClock` sets the two retry seams.
2. The builder keeps provider, logger, sensitive flag and retry settings in fields and assigns `Options = new DbContextOptions<TContext>(…all…)` after every call, `UseProvider` included; each public method has XML documentation naming its EF Core counterpart.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, plus `"FullyQualifiedName~Data.Model"` to show the model tests still pass. Expected: PASS. Then the Integration check under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 bash -c 'tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests'`. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): add logger, sensitive and retry options"
```

### Task 4: Metadata for saving and finding

**Files:**
- Modify: `src/Darkraise/Data/Metadata/ColumnBinder.cs`
- Modify: `src/Darkraise/Data/Metadata/Binders/*.cs` (the seven binder classes)
- Modify: `src/Darkraise/Data/Metadata/ScalarValue.cs`
- Test: `tests/Darkraise.Tests/Data/Model/SaveMetadataTests.cs`

**Interfaces:**
- Produces: C4.

**Items:** 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/SaveMetadataTests.cs::Set_writes_each_binder_form` (unit): for one property per binder form (value, nullable value, string, `byte[]`, enum, enum as text, named nullable enum, named nullable enum as text), `Set(entity, value)` with the value `Snapshot` produced from another entity makes the property equal that entity's; fails today because `Set` does not exist.
- `…::Set_refuses_values_the_property_cannot_hold` (unit): `Set` of `ScalarValue.Null(Int32)` into an `int` property, an out-of-range enum value and an unnamed enum value into an enum-as-text property each throw `InvalidOperationException` naming the entity, property and fault, with no value in the message.
- `…::TryConvertKey_checks_the_type` (unit): `int` key accepts `5` (`ScalarValue.From(5)`), refuses `5L`, `"5"` and null; an enum key accepts the enum value and refuses its underlying `int`; a `Guid` key accepts a `Guid`.
- `…::WriteTo_writes_the_kind` (unit): through `RecordingParameterWriter` (`tests/Darkraise.Data.Testing/Model`), `ScalarValue.From(7).WriteTo(w)` records `(Int32, 7)`, `ScalarValue.Null(ScalarKind.String).WriteTo(w)` records `(String, null)`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SaveMetadataTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. `Set` in each binder through the same setter delegate `Read` uses, converting from `ScalarValue` with the kind's `As*` accessor, and raising the binder's existing `NullIntoNonNullable`/`OutOfRange`/`NoName`/`UnknownName` exceptions.
2. `TryConvertKey` with a type test on the property's CLR type (`value is TProperty`), no boxing of the result beyond the input.
3. `ScalarValue.WriteTo` with a `switch` on `Kind`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, plus `"FullyQualifiedName~Data.Model"`. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): set and convert values for saving"
```

### Task 5: Entries, states and the identity map

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/EntityState.cs`
- Create: `src/Darkraise/Data/ChangeTracking/EntityEntry.cs`
- Create: `src/Darkraise/Data/ChangeTracking/EntityEntryOfTEntity.cs`
- Create: `src/Darkraise/Data/ChangeTracking/InternalEntry.cs`
- Create: `src/Darkraise/Data/ChangeTracking/StateManager.cs`
- Create: `src/Darkraise/Data/ChangeTracking/IdentityMap.cs`
- Modify: `src/Darkraise/Data/DbSet.cs`
- Modify: `src/Darkraise/Data/DbContext.cs` (owns one `StateManager`)
- Test: `tests/Darkraise.Tests/Data/Saving/StateTableTests.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/Entities.cs`

**Interfaces:**
- Consumes: C4 (`Snapshot`).
- Produces: C5; `DbSet<TEntity>` members `Add`, `AddRange` (both forms), `Update`, `Remove`, `RemoveRange` (both forms), `Attach` returning `EntityEntry<TEntity>` (ranges `void`).

**Items:** 1, 11
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/Entities.cs`: `Note` (`int Id` generated on add, `string Body`, `DateTime Created` with `HasDefaultValueSql("now()")`), `Tag` (`Guid Id` generated on add, `string Name`), `Pair` (composite key `int A`, `int B`, `string Value`), `Stamp` (`int Id` not generated, `string Label`, `long Version` generated on add or update, declared in that order), `DefaultsOnly` (`int Id` generated on add, `DateTime Created` with `HasDefaultValueSql("now()")`), `Blob` (`int Id` generated on add, `byte[] Data`), `Link` (composite key `int A`, `int B`, no other column); context `SavingContext` with the set properties `Note`, `Tag`, `Pair`, `Stamp`, `DefaultsOnly`, `Blob` and `Link` (singular names, so the tables are `"Note"`, `"Tag"`, … as the golden SQL expects), options from `ScriptedProvider` (Task 7 adds the fake; until then the tests use `UsePostgres("Host=localhost;Username=u;Password=p")`, which opens no connection).
- `tests/Darkraise.Tests/Data/Saving/StateTableTests.cs::Every_cell_of_the_state_table` (unit, A5): theory over (operation ∈ `Add`, `Attach`, `Update`, `Remove`, `State = Added|Unchanged|Modified|Deleted|Detached`) × (start ∈ Detached, Added, Unchanged, Modified, Deleted) on a `Stamp` with key 1 (no generated key); asserts the resulting `Entry(e).State` equals spec §3.3's cell, that "all" cells mark exactly the `Label` bit to write (`InternalEntry.ToWrite`; `Id` is a key and `Version` generated), and that `Unchanged` reached from `Modified` or `Deleted` takes a new snapshot (a later comparison of the current values finds nothing); fails today because the members do not exist.
- `…::Generated_key_cells_throw` (unit, A5): theory over the † cells for a `Note` with `Id == 0` and a `Tag` with `Guid.Empty` (where `Attach`/`Update` from Detached give `Added`); each † operation throws `InvalidOperationException` naming the key property and `has not been assigned`, and the entry's state and `ToWrite` are unchanged.
- `…::Guid_key_gets_a_version_7_value` (unit, A2): `Add(tag)` with `Guid.Empty` sets `tag.Id.Version == 7` before returning; a non-empty key is kept; `State = Added` on a detached `Tag` with `Guid.Empty` assigns one too.
- `…::Identity_conflicts_throw` (unit, A6): tracking a second `Stamp` with key 1 throws `InvalidOperationException` naming `Stamp` and `Id`, the message contains no `1` key value, both entries unchanged; a `Pair` composite conflict names `A, B`; a reference-type key holding null throws the same way.
- `…::Added_generated_keys_share_no_slot` (unit): three `Note`s with `Id == 0` are all `Added`; `TryGetTracked(type, From(0))` finds none.
- `…::Entry_of_untracked_is_detached` (unit, A5): `Entry(new Stamp())` is `Detached` and a later `Add` of the same instance starts tracking from `Detached`.
- `…::Snapshot_failure_changes_nothing` (unit): `Attach` of an entity whose enum-as-text property holds an unnamed value throws the binder's `InvalidOperationException` and the entity stays `Detached`; `Add` of the same entity succeeds (no snapshot for `Added`).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~StateTableTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. The public types of C5 with XML documentation; `EntityEntry.State`'s setter calls `StateManager.SetState`, its getter runs `DetectChanges(entry)` (Task 6 adds the detection body; here it reads the stored state).
2. `StateManager` with one `IdentityMap<TEntity>` per entity type (a `Dictionary<ScalarValue, InternalEntry<TEntity>>` or `Dictionary<CompositeKey, …>`), entries outside the index for `Added` generated keys holding the CLR default, a reference-equality map from entity to entry, a monotonically increasing `Order`, the state table of §3.3 as a single transition function, snapshots taken on `Unchanged`/`Modified` only, and the `Guid` assignment of C5.
3. `DbSet` members call `StateManager.Track` with `GetEntityType()`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): track entities with the state table"
```

### Task 6: Context tracking members and change detection

**Files:**
- Modify: `src/Darkraise/Data/DbContext.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs`
- Modify: `src/Darkraise/Data/Metadata/RuntimeEntityType.cs` (`IEntityTypeVisitor` and `Accept`)
- Create: `src/Darkraise/Data/ChangeTracking/EntityTracker.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/DetectionTests.cs`

**Interfaces:**
- Consumes: C5.
- Produces: `DbContext` members `Add<TEntity>`, `Update<TEntity>`, `Remove<TEntity>`, `Attach<TEntity>`, `Entry<TEntity>`, `AddRange(params object[])`, `AddRange(IEnumerable<object>)`, `RemoveRange(params object[])`, `RemoveRange(IEnumerable<object>)`; `StateManager.DetectChanges` and `PrepareAddedKeys` bodies.

**Items:** 1
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/DetectionTests.cs::Changed_property_makes_entry_modified` (unit, A4): after `Attach(pair)` and `pair.Value = "x"`, `Entry(pair).State == Modified` and `ToWrite` has exactly the `Value` bit; an attached entity whose values are unchanged stays `Unchanged`; a `Modified` entry (from `Update`) whose comparison finds nothing keeps every bit `Update` set.
- `…::Changing_a_key_or_generated_property_throws` (unit, A27): on an `Unchanged` and on a `Modified` `Stamp`, changing `Id`, and separately `Version`, makes the next `Entry(e).State` and the next `StateManager.DetectChanges()` throw `InvalidOperationException` naming `Stamp` and the property, with the fix (`delete and add` for a key, `nothing to set` for a generated column).
- `…::Added_keys_are_rekeyed` (unit, A6): a `Note` added with `Id == 0`, then given `Id = 9`, is found by `TryGetTracked(From(9))` after `PrepareAddedKeys()`; a second `Note` added with `Id == 0` then set to the `Id` of an attached `Note` makes `PrepareAddedKeys()` throw the identity-conflict `InvalidOperationException`.
- `…::Object_ranges_track_each_runtime_type` (unit, A28): `AddRange(note, tag, pair)` tracks each under its own entity type as `Added`; `AddRange(note, "not an entity")` throws `InvalidOperationException` naming `System.String` and tracks neither; `RemoveRange` of two attached entities makes both `Deleted`.
- `…::Generic_context_members` (unit): `Add`, `Attach`, `Update`, `Remove` and `Entry` on the context equal the set's for one entity (same state, same entry entity).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~DetectionTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. Detection through `RuntimeEntityType<TEntity>.Compare` into a stack-allocated or entry-owned `ulong` span; changed bits OR into `ToWrite`; a changed key or generated bit throws before anything else changes.
2. `PrepareAddedKeys` reads each `Added` entry's key again and moves it between the index and the unindexed list (§3.3).
3. The object ranges find `RuntimeEntityType` by `RuntimeModel.FindEntityType(obj.GetType())` and check every item first. Dispatch to typed code goes through a visitor that `Metadata` owns, so `Metadata` never names `ChangeTracking` (layer table): `Metadata` gains `interface IEntityTypeVisitor { void Visit<TEntity>(RuntimeEntityType<TEntity> type) where TEntity : class; }` (with the DAM annotation of the Global Constraints on `TEntity`) and `RuntimeEntityType.Accept(IEntityTypeVisitor visitor)`, implemented by the generic subclass as `visitor.Visit(this)`. `StateManager` keeps one `EntityTracker` per entity type (`abstract class EntityTracker { abstract EntityEntry Track(object entity, TrackOperation operation); }`, `sealed class EntityTracker<TEntity>` casting to `TEntity`), created on first use by a visitor in `ChangeTracking`. A generic virtual call is not a G1 construct.
4. The generic context members carry the `DbSet` annotation and delegate to `Set<TEntity>()`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~StateTableTests"`. Expected: PASS. Then the Integration check under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 bash -c 'tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests'`. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): detect changes and track object ranges"
```

### Task 7: Scripted fake driver and FindAsync

**Files:**
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedSource.cs`
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedConnection.cs`
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedBatch.cs`
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedReader.cs`
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedTransaction.cs`
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedProvider.cs`
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptStep.cs`
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/Errors.cs`
- Create: `src/Darkraise/Data/ContextConnection.cs` (rent and return per operation)
- Modify: `src/Darkraise/Data/DbSet.cs`
- Modify: `src/Darkraise/Data/DbContext.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/FindTests.cs`

**Interfaces:**
- Consumes: C2, C4, C5, C8 (`GetStatements`).
- Produces: C7; `DbSet.FindAsync(params object?[] keyValues)`, `DbSet.FindAsync(object?[] keyValues, CancellationToken cancellationToken)`, `DbContext.FindAsync<TEntity>` (both), each `ValueTask<TEntity?>`; `ContextConnection` with `ValueTask<DatabaseConnection> RentAsync(CancellationToken)` and `ValueTask ReturnAsync()` (returns on success and failure).

**Items:** 1, 10
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/FindTests.cs::Tracked_key_returns_instance_without_io` (unit, A7): for an `Added` `Stamp` with key 4, an `Unchanged`, a `Modified` and a `Deleted` one, `FindAsync(4)` returns that instance and `ScriptedSource.RoundTrips == 0`; fails today because `FindAsync` does not exist.
- `…::Untracked_key_selects_by_key` (unit, A7): with a script returning one row, `FindAsync([3], ct)` sends exactly `SELECT "Id", "Label", "Version" FROM "Stamp" WHERE "Id" = $1` with parameter `3`, returns an entity tracked `Unchanged`, and a second `FindAsync(3)` costs no round trip; an empty result returns null and tracks nothing; a `Pair` takes `(1, 2)` as `A`, `B`.
- `…::Wrong_key_values_throw_before_io` (unit, A7): `FindAsync()` with no value, with two values for `Stamp`, with `3L`, and with `"3"` throw `ArgumentException` and `RoundTrips == 0`.
- `…::Connection_returned_after_each_find` (unit, A18): after a successful find and after a find whose script step is `Fail(Errors.Server("XX000", null))`, `ScriptedSource.InUse == 0` and `Rented == Returned`.
- `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedSourceTests.cs::Records_round_trips` (unit): a fake self-test: a batch of two statements after `BeginTransactionAsync` records one round trip whose first SQL is `BEGIN`; a commit records a second; a scripted `Fail` throws the given exception after `completedStatements` results.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~FindTests|FullyQualifiedName~ScriptedSourceTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. The fake as C7; its reader answers the typed getters from `object?[]` rows with the getter's type, `RecordsAffected` per statement after the result is read, and throws the scripted exception at the scripted statement.
2. `ContextConnection` rents from `Options.Provider.Source` and returns in `finally`; outside a transaction nothing is held between operations.
3. `FindAsync`: identity map first (C5 `TryGetTracked`), key conversion through `TryConvertKey` (`ArgumentException` naming the entity and the key's property types), then `SelectByKeyStatement` through the statement cache, `EntityMaterializer.For(type, reader)`, tracked `Unchanged` with a snapshot.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): find entities by key"
```

### Task 8: Saving: statements, round trips and batches

**Files:**
- Create: `src/Darkraise/Data/SaveCommandBuilder.cs`
- Create: `src/Darkraise/Data/SaveExecutor.cs`
- Modify: `src/Darkraise/Data/DbContext.cs` (`SaveChangesAsync(CancellationToken cancellationToken = default)`)
- Test: `tests/Darkraise.Tests/Data/Saving/SaveTests.cs`

**Interfaces:**
- Consumes: C1, C4, C5, C7, C8 (`StatementCache`), `ContextConnection`.
- Produces: C8 (`SaveCommandBuilder`, `SaveCommand`, `SaveExecutor.SaveAsync`), `DbContext.SaveChangesAsync`.

**Items:** 2, 11
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/SaveTests.cs::One_insert_is_one_command` (unit, A1, A8): `Add(note)` with `Id == 0`; script `Rows(new StatementResult(1, [[41, created]]))`; `SaveChangesAsync` returns 1, `RoundTrips == 1`, the only SQL is `INSERT INTO "Note" ("Body") VALUES ($1) RETURNING "Id", "Created"` with no `BEGIN`, `note.Id == 41`, `note.Created == created`, the entry is `Unchanged`, and `FindAsync(41)` returns `note` with no round trip; fails today because `SaveChangesAsync` does not exist.
- `…::Generated_and_defaulted_columns` (unit, A3): a `Note` whose `Created` is non-default is written (`("Body", "Created")`, `RETURNING "Id"`); a `Stamp` insert writes `Id` and returns `Version`; a `Stamp` whose `Label` changed sends `UPDATE "Stamp" SET "Label" = $1 WHERE "Id" = $2 RETURNING "Version"`; a `Tag` insert writes its version-7 `Id` and returns nothing.
- `…::Update_sets_only_changed_columns` (unit, A4): an attached `Pair` with `Value` changed sends `UPDATE "Pair" SET "Value" = $1 WHERE "A" = $2 AND "B" = $3`.
- `…::Nothing_to_write_rents_nothing` (unit, A4): an unchanged attached entity, and a `Modified` entry with nothing to set (`Update` of a `Link`, whose columns are all key columns), make `SaveChangesAsync` return 0 with `Rented == 0`, the latter entry `Unchanged`.
- `…::Insert_with_no_written_column` (unit): a `DefaultsOnly` entity (added to `Entities.cs`) (generated `int Id`, `DateTime Created` with a default) sends `INSERT INTO "DefaultsOnly" DEFAULT VALUES RETURNING "Id", "Created"`.
- `…::Order_is_deletes_updates_inserts` (unit, A9): tracked in the order insert `a`, delete `b`, update `c`, insert `d`, delete `e`: the statements run `b`, `e`, `c`, `a`, `d`.
- `…::Two_statements_take_two_round_trips` (unit, A8): 2 and 1,000 small statements each take `RoundTrips == 2`: the first SQL of round trip 1 is `BEGIN`, round trip 2 is exactly `COMMIT`; the return value is the sum of rows affected.
- `…::Large_saves_split_into_batches` (unit, A8): 1,001 inserts send two batches before `COMMIT` (`RoundTrips == 3`); 20 `Blob` entities of a 1 MiB `byte[]` each send at least 3 batches (8 MiB bound) in one transaction; one entity of a 9 MiB `byte[]` is sent alone.
- `…::Read_back_applied_only_after_commit` (unit): with a script whose `COMMIT` step is `Fail(Errors.Server("40001", null))`, `note.Id` stays 0 after the failed save (decision 8; the failure types arrive in Task 9, so this test asserts only that a `DatabaseException` escapes and the entity is untouched).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Saving.SaveTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. `SaveChangesAsync`: `DetectChanges()`, `PrepareAddedKeys()`, `Pending()`; none → return 0 with no rent.
2. `SaveCommandBuilder`: per §3.5's table, the written columns of an insert (generated-on-add properties holding their CLR default and `HasDefaultValueSql` properties holding their CLR default are omitted and returned; on-add-or-update properties are never written and always returned); updates set `ToWrite` minus keys and generated columns, key in `WHERE`; deletes by key; text through `StatementCache` keyed by the column bits; `EstimatedBytes` per §3.6 (fixed per kind, `byte[]` length, 3 bytes per `char`).
3. `SaveExecutor`: one command → `CreateCommand`, `ExecuteReaderAsync`, read the result to ReadyForQuery (`NextResultAsync` false) before deciding; two or more → `BeginTransactionAsync(IsolationLevel.Unspecified)`, batches closing at 1,000 statements or 8 MiB (a larger single statement alone), each result read in order with `RecordsAffected` and the `RETURNING` row buffered as `ScalarValue[]` per entry through `ReadValue`, then `CommitAsync`.
4. Apply phase after the commit: `Set` each buffered value, then `AcceptSaved` for every entry; return the sum of counts.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): save changes in batches"
```

### Task 9: Failed saves: exceptions, entries and an unchanged tracker

**Files:**
- Create: `src/Darkraise/Data/DbUpdateException.cs`
- Create: `src/Darkraise/Data/DbUpdateConcurrencyException.cs`
- Modify: `src/Darkraise/Data/SaveExecutor.cs`
- Modify: `src/Darkraise/Data/SaveCommandBuilder.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/FailedSaveTests.cs`

**Interfaces:**
- Consumes: C7, C8.
- Produces: C9; the statement-to-entry mapping of spec §3.7 inside `SaveExecutor`.

**Items:** 2, 5, 6, 12
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/FailedSaveTests.cs::Zero_rows_is_a_concurrency_failure` (unit, A10): a save of an insert and an update whose update reports 0 rows throws `DbUpdateConcurrencyException` whose `Entries` is the update's entry, a `ROLLBACK` is sent, and no `COMMIT`; the same for a delete; an insert reporting 0 rows (trigger) throws `DbUpdateConcurrencyException` for the insert's entry (A35's unit half).
- `…::Server_error_maps_to_its_statement` (unit, A11): `Fail(Errors.Server("23505", statementIndex: 1), completedStatements: 1)` in a three-statement batch gives `DbUpdateException` whose `Entries` is the second statement's entry and whose inner exception is that `DatabaseServerException`; a null index gives every entry; in the second batch of a 1,005-statement save, index 2 maps to the 1,003rd entry in statement order (A8).
- `…::Lone_command_error_maps_to_its_entry` (unit): a one-statement save failing with a null-index server error gives `Entries` that one entry.
- `…::Failed_save_leaves_the_tracker_unchanged` (unit, A12): theory over a zero-row update, a unique violation, `Errors.Broken` on the batch and a `COMMIT` failure; afterwards every entry's `State`, `Snapshot` and `ToWrite` equal their values before the save, no entity holds a read-back value, `Tag` keys are the ones assigned at `Add`, and a second `SaveChangesAsync` with a succeeding script sends the same statements with the same parameters.
- `…::Bad_values_fail_before_io` (unit, A22): `DateTime` Kind `Local` into any column, `Unspecified` into `timestamp with time zone`, `Utc` into `timestamp without time zone` and `Utc` into `date` throw `DbUpdateException` naming the entry and the property, with an `ArgumentException` inner, and `RoundTrips == 0`; an unnamed enum value in an enum-as-text property throws `DbUpdateException` with the binder's `InvalidOperationException` inner.
- `…::Read_back_failure_rolls_back` (unit): a `RETURNING` NULL into a non-nullable property in a two-statement save throws `DbUpdateException` for that entry with the binder's `InvalidOperationException` inner, sends `ROLLBACK`, and the tracker is unchanged; a read-back key equal to another tracked instance's key does the same (A33's last clause).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~FailedSaveTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. C9 types with XML documentation; messages per C9.
2. Count checks for every statement (1 expected), read-back checks into the buffer, identity check of read-back keys against the identity map, all before `COMMIT`; any failure sends `ROLLBACK` with no token, bounded by the command timeout, and keeps the original failure if the `ROLLBACK` fails.
3. The entry mapping: batch's first entry + `StatementIndex` − the batch's prefix statements; prefix or null index → every entry; lone command → its entry.
4. The `DateTime` Kind check per §3.6 (`Unspecified` for any store type other than the two timestamp types) and the wrapping of `ArgumentException`/`InvalidOperationException` thrown while parameters are written.
5. No state change before the apply phase; `OperationCanceledException` is rethrown unwrapped.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~Saving.SaveTests"`. Expected: PASS.

- [ ] **Step 5: Run the integration check** (third task since the last): `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 bash -c 'tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests'`. Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): report failed saves by entry"
```

### Task 10: Outcome flags and failures after the commit

**Files:**
- Create: `src/Darkraise/Data/SaveOutcome.cs` (the outcome table as one function)
- Modify: `src/Darkraise/Data/SaveExecutor.cs`
- Modify: `src/Darkraise/Data/DbSet.cs` (find's flags)
- Test: `tests/Darkraise.Tests/Data/Saving/OutcomeTests.cs`

**Interfaces:**
- Consumes: C7, C8, C9.
- Produces: `SaveOutcome.Classify(SavePhase phase, Exception cause)` returning `(bool IsTransient, bool OutcomeUnknown)`, `enum SavePhase { Renting, BeforeCommit, CommitAnswered, CommitWritten, LoneStatementWritten, UserTransaction, Find }`.

**Items:** 6, 7
**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/OutcomeTests.cs::Outcome_table` (unit, A13): theory, each through the fake: rent failing with `Errors.Transient` → flags as given (transient, known); `Errors.Broken` on the first batch of a two-statement save → `IsTransient` true, `OutcomeUnknown` false; `Errors.Protocol` there → both false; `Errors.Server("57P01", null, severity: "FATAL")` there → transient, known; a `COMMIT` answered with `Errors.Server("40001", null)` → transient true, unknown false; `Errors.Broken` once the `COMMIT` is written → transient false, unknown true; a lone statement `Errors.Broken` after writing → transient false, unknown true; asserts the `DbUpdateException` flags; fails today because every failure keeps the driver's flags.
- `…::Find_corrects_a_broken_connection` (unit, A13): `FindAsync` whose step is `Errors.Broken` throws a `DatabaseConnectionException` (not `DbUpdateException`) with `IsTransient` true, `OutcomeUnknown` false and the driver's exception as inner; a `Errors.Transient` failure is rethrown unchanged (same instance).
- `…::Setter_failure_after_commit` (unit, A33): an entity whose `Body` setter throws when given `"boom"` returned by `RETURNING`; the save throws `DbUpdateException` with both flags false and a message containing `the save committed`; that entry is `Detached`, the save's other entries are `Unchanged` (or detached for deletes), and a second `SaveChangesAsync` returns 0 with no rent.
- `…::Lone_read_back_failure_after_commit` (unit, A33): a one-statement insert whose `RETURNING` value is NULL for a non-nullable property throws the same committed `DbUpdateException` and detaches the entry.
- `…::Lone_statement_error_before_ready_is_a_failed_save` (unit, A35's unit half): a one-statement save whose script fails after the statement's result with `Errors.Server("23505", null)` (a deferred constraint at the implicit commit) throws `DbUpdateException` for the entry, flags known, and the entry stays `Added`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~OutcomeTests"`
Expected: FAIL — wrong flags.

- [ ] **Step 3: Implement**

1. `SaveOutcome.Classify` exactly as spec §3.7's table: a `DatabaseConnectionException`, or a `DatabaseServerException` with severity `FATAL` and SQLSTATE `57P01`, `57P02` or `57P03`, counts as a broken connection in the `BeforeCommit`, `UserTransaction` and `Find` phases.
2. `SaveExecutor` tracks its phase and builds the `DbUpdateException` with the classified flags; `FindAsync` rethrows the driver's exception when its flags match, otherwise a new `DatabaseConnectionException` (or `DatabaseTimeoutException` for a timeout) with the corrected flags and the driver's exception inside.
3. The apply phase catches a setter's exception per entry, detaches that entry, finishes every other entry, then throws the committed `DbUpdateException` for the detached entries.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~FailedSaveTests"`. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): classify save outcomes"
```

### Task 11: Cancellation of a save

**Files:**
- Modify: `src/Darkraise/Data/SaveExecutor.cs`
- Modify: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptStep.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ReadAfterCancelTests.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/CancellationTests.cs`

**Interfaces:**
- Consumes: C7, C8, C9.
- Produces: none new.

**Items:** 7
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/CancellationTests.cs::Cancel_between_steps` (unit, A31): a token cancelled after the first batch's results (the fake cancels it from its step) ends a two-batch save with an `OperationCanceledException` (not wrapped), sends `ROLLBACK` with no token, sends no second batch and no `COMMIT`, and every entry is as before the save; fails today because the save does not check its token between steps.
- `…::Cancel_answered_by_the_server` (unit, A31): a step that throws the driver's `OperationCanceledException` (inner `Errors.Server("57014", 0)`) ends the save with that exception, tracker unchanged.
- `…::Lone_statement_answer_read_after_cancel` (unit, A31): a one-statement save whose reader throws a bare `OperationCanceledException` at read entry while its answer (1 row, `RETURNING 41`) is buffered: the save reads on and returns 1, the entry is `Unchanged` with `Id == 41`; the same with an answer of `Errors.Server("57014", null)` throws that driver exception; with `Errors.Broken` throws an exception whose inner `DatabaseException` has `OutcomeUnknown` true.
- `…::Batch_completed_despite_cancel` (unit, A31): a batch that completes after the token fired, the fake marking the connection broken (as `CommandCancellation.End` does), ends with `OperationCanceledException`, not a transient `DbUpdateException`, and no `COMMIT` is sent.
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ReadAfterCancelTests.cs::Read_continues_after_a_bare_cancel` (integration, against `ScriptedServer`): a lone `INSERT … RETURNING` whose `DataRow`, `CommandComplete` and `ReadyForQuery` the scripted server sends before the client reads; `ReadAsync` with a cancelled token throws `OperationCanceledException` with no inner exception; `ReadAsync(CancellationToken.None)` then returns true with the row, `NextResultAsync(CancellationToken.None)` returns false and `RecordsAffected == 1`; the real reader thus supports the save-side route (passes today if the assumption holds; if it fails, stop and ask the owner).
- `…::Commit_completed_despite_cancel_returns` (unit, A31): a `COMMIT` step that succeeds although the token fired returns normally and applies the read-back values.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Saving.CancellationTests|FullyQualifiedName~ReadAfterCancelTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `ThrowIfCancellationRequested` before each batch and before `COMMIT`, after rolling back what the save began.
2. For a lone statement: reads pass the caller's token; an `OperationCanceledException` with no inner `DatabaseException` is held while the save reads on with `CancellationToken.None` (bounded by the command timeout, and by the source's cancellation timeout when a cancel was sent); the answer decides as spec §3.7 says.
3. The save-side route is the plan's choice; the driver is not changed.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~Data.Saving"`. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git add tests/Darkraise.Tests/Data/Drivers/Postgres/ReadAfterCancelTests.cs
git commit -m "feat(data): observe cancellation through a save"
```

### Task 12: User transactions

**Files:**
- Create: `src/Darkraise/Data/DatabaseFacade.cs`
- Create: `src/Darkraise/Data/IDbContextTransaction.cs`
- Create: `src/Darkraise/Data/ContextTransaction.cs`
- Modify: `src/Darkraise/Data/DbContext.cs` (`Database`), `src/Darkraise/Data/ContextConnection.cs`, `src/Darkraise/Data/SaveExecutor.cs`
- Modify: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedConnection.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/TransactionTests.cs`

**Interfaces:**
- Consumes: C7, C8, C10 (produced here).
- Produces: C10 (`CreateExecutionStrategy` returns the non-retrying strategy until Task 15).

**Items:** 3
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/TransactionTests.cs::Saves_join_the_user_transaction` (unit, A8, A16): after `BeginTransactionAsync(IsolationLevel.Serializable)`, two saves send neither `BEGIN` nor `COMMIT` of their own and run on one rented connection (`Rented == 1`); `CommitAsync` sends `COMMIT` and returns the connection; `CurrentTransaction` is the transaction until then, null after; fails today because `Database` does not exist.
- `…::Rollback_and_dispose` (unit, A16): `RollbackAsync` and disposing without a commit each send `ROLLBACK` and return the connection.
- `…::Second_begin_throws` (unit, A16): a second `BeginTransactionAsync` while one is open throws `InvalidOperationException`.
- `…::Unsupported_level_returns_the_connection` (unit): the fake's `ScriptedConnection.BeginTransactionAsync` throws `NotSupportedException` for `IsolationLevel.Chaos` after the connection was rented (mirroring the PostgreSQL driver); `Database.BeginTransactionAsync(IsolationLevel.Chaos)` rethrows it, `Rented == 1` and `InUse == 0` afterwards.
- `…::Failed_commit_ends_the_transaction` (unit, A16): a `COMMIT` failing with `Errors.Broken` throws it unchanged; then `CurrentTransaction` is null, `InUse == 0`, `RollbackAsync` throws `InvalidOperationException` and `DisposeAsync` sends nothing.
- `…::Broken_connection_in_user_transaction` (unit, A13): a save inside a user transaction whose batch fails with `Errors.Broken` throws `DbUpdateException` with `IsTransient` true and `OutcomeUnknown` false.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Saving.TransactionTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. C10's public types with XML documentation; `ContextTransaction` rents through `ContextConnection` and holds it until commit, rollback, disposal or a failed commit.
2. `ContextConnection` hands the transaction's connection to saves and finds while a transaction is open.
3. `SaveExecutor` inside a user transaction never begins, commits or rolls back (savepoints in Task 13) and classifies with `SavePhase.UserTransaction`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~Data.Saving"`. Expected: PASS.

- [ ] **Step 5: Run the integration check**: the command of Task 9 Step 5. Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): add user transactions"
```

### Task 13: Savepoints per save

**Files:**
- Modify: `src/Darkraise/Data/SaveExecutor.cs`
- Modify: `src/Darkraise/Data/ContextTransaction.cs`
- Modify: `src/Darkraise/Data/ContextConnection.cs` (pending `RELEASE` prefix)
- Test: `tests/Darkraise.Tests/Data/Saving/SavepointTests.cs`

**Interfaces:**
- Consumes: C10.
- Produces: none new.

**Items:** 3, 6
**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/SavepointTests.cs::Each_save_has_its_own_savepoint` (unit, A32): two saves in one transaction send batches starting `SAVEPOINT darkraise_save_1` and `RELEASE SAVEPOINT darkraise_save_1; SAVEPOINT darkraise_save_2` (the release as the first statement of the second save's batch); a one-statement save is a batch of the savepoint and the statement; no save costs an extra round trip; fails today because no savepoint is sent.
- `…::Failed_save_rolls_back_to_its_savepoint` (unit, A32): a zero-row update after an insert in one save throws `DbUpdateConcurrencyException`, sends `ROLLBACK TO SAVEPOINT darkraise_save_1` with no token, the transaction stays usable (a further save succeeds, carrying the pending `RELEASE SAVEPOINT darkraise_save_1`), and `Entries` is the update's entry, not shifted by the prefix.
- `…::Prefix_failure_does_not_undo_an_earlier_save` (unit, A32): after save 1 succeeded, save 2's batch fails on statement 0 (`Errors.Server("57014", 0)`, and separately `25P02`); save 2 sends `ROLLBACK TO SAVEPOINT darkraise_save_2` only; when that rollback fails (scripted), the transaction is marked failed: `SaveChangesAsync`, `FindAsync` of an untracked key and `CommitAsync` throw `InvalidOperationException` naming the original cause, while `RollbackAsync` and the context's `DisposeAsync` succeed.
- `…::Setter_failure_in_user_transaction` (unit, A33): a setter that throws while results are applied inside a user transaction throws `DbUpdateException` whose message contains `were applied in the open transaction`, sends no `ROLLBACK TO SAVEPOINT`, and detaches that entry.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SavepointTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `ContextTransaction` numbers savepoints; `SaveExecutor` prefixes `SAVEPOINT darkraise_save_<n>` (and any pending `RELEASE`) to its first batch; the entry mapping subtracts both prefix statements.
2. On failure: `ROLLBACK TO SAVEPOINT darkraise_save_<n>` with `CancellationToken.None`; success sets the pending `RELEASE`; failure sets `FailedCause` and every operation but the transaction's `RollbackAsync`/`DisposeAsync` and the context's disposal checks it.
3. `ContextConnection` puts a pending `RELEASE` at the head of the next command or batch in the transaction; `COMMIT`/`ROLLBACK` clear it.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~Data.Saving"`. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): undo a failed save to its savepoint"
```

### Task 14: Concurrent use, the connection hold and disposal

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/ConcurrencyDetector.cs`
- Create: `src/Darkraise/Data/ChangeTracking/ConnectionHold.cs`
- Modify: `src/Darkraise/Data/DbContext.cs`
- Modify: `src/Darkraise/Data/DbSet.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/EntityEntry.cs`
- Modify: `src/Darkraise/Data/ContextConnection.cs`
- Modify: `src/Darkraise/Data/ContextTransaction.cs`
- Modify: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptStep.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/ConcurrencyTests.cs`

**Interfaces:**
- Consumes: C5, C10.
- Produces: C6; `DbContext` internal `ConnectionHold Hold` for epic 13's stream and this task's stand-in.

**Items:** 3, 8, 10
**Depends on:** Task 13
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/ConcurrencyTests.cs::Second_operation_throws` (unit, A17): while a save is blocked in the fake (`ScriptStep.Block(release, Rows(...))`, released by the test), `Add`, `Entry(e).State`, `SaveChangesAsync`, `FindAsync` of an untracked key, `BeginTransactionAsync` each throw `InvalidOperationException` whose message contains `SaveChangesAsync`; the blocked save then completes normally and a later `Add` succeeds; fails today because nothing detects it.
- `…::Stream_stand_in_holds_the_connection` (unit, A17): with `Hold.Take("AsAsyncEnumerable")`, `Add`, `Remove`, `Entry`, a `FindAsync` of a tracked key and a save with nothing to write succeed; a save that writes, a `FindAsync` of an untracked key and `BeginTransactionAsync` throw `InvalidOperationException` containing `AsAsyncEnumerable`; after `Release()` the save succeeds.
- `…::Disposal_during_a_save` (unit, A18): `Dispose()` and, in another case, `DisposeAsync()` called while a save is blocked do not throw; the save completes; afterwards `InUse == 0`, no transaction is open on the returned connection, and `Add` throws `ObjectDisposedException`.
- `…::Disposal_with_an_open_transaction` (unit, A18): `DisposeAsync` sends `ROLLBACK` and returns the connection; `Dispose()` returns before the scripted rollback completes (the fake's rollback step blocks until released) and the connection reaches the pool afterwards; disposal twice is a no-op.
- `…::Disposed_context_members_throw` (unit, A18): every public member of a disposed context, set and entry (`Add`, `Attach`, `Update`, `Remove`, `Entry`, `FindAsync`, `SaveChangesAsync`, `Database.BeginTransactionAsync`, `Entry(e).State`) throws `ObjectDisposedException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Saving.ConcurrencyTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. C6 types; every tracking member, `Entry` state access, save, find and transaction call enters the detector with its own member name; I/O members call `Hold.ThrowIfHeld` after the identity-map shortcut and the nothing-to-write check.
2. Disposal enters neither guard: it marks the context disposed; with no holder it disposes the transaction and connection (`DisposeAsync` awaits; `Dispose()` starts it and logs a failure at `Warning` through the options' logger); with a holder, the holder's `finally` disposes them when it exits.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~Data.Saving"`. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): detect concurrent use of a context"
```

### Task 15: Execution strategy and retries

**Files:**
- Create: `src/Darkraise/Data/IExecutionStrategy.cs`
- Create: `src/Darkraise/Data/NonRetryingExecutionStrategy.cs`
- Create: `src/Darkraise/Data/RetryingExecutionStrategy.cs`
- Create: `src/Darkraise/Data/ExecutionAttempt.cs`
- Modify: `src/Darkraise/Data/DbContext.cs`
- Modify: `src/Darkraise/Data/DbSet.cs`
- Modify: `src/Darkraise/Data/DatabaseFacade.cs`
- Modify: `src/Darkraise/Data/ContextTransaction.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/RetryTests.cs`

**Interfaces:**
- Consumes: C3 (`Retry`), C9, C10.
- Produces: C11.

**Items:** 7
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/RetryTests.cs::Save_retries_transient_failures` (unit, A14): with `EnableRetryOnFailure(3)` and `UseRetryClock(() => 0.5, recordingDelay)` (C3), a save scripted to fail with `Errors.Transient` twice then succeed returns its count, writes once (the successful attempt's statements), and records delays of 1 s × [1.0, 1.1] and 2 s × [1.0, 1.1] (random fixed at 0.5: 1.05 s, 2.1 s); four transient failures make 4 attempts (no fifth) and throw the fourth attempt's `DbUpdateException` unchanged (A30); fails today because nothing retries.
- `…::Never_retried` (unit, A14): an `OutcomeUnknown` failure, a non-transient one and an `OperationCanceledException` are each thrown after one attempt; without `EnableRetryOnFailure` a transient failure is thrown after one attempt and `CreateExecutionStrategy().ExecuteAsync` runs its delegate once and rethrows the same exception instance.
- `…::Cancelled_during_delay` (unit, A14): a token cancelled during the delay throws `OperationCanceledException` and makes no further attempt.
- `…::Find_retries` (unit, A14): a `FindAsync` failing transiently once then returning its row returns the entity.
- `…::Delay_is_capped` (unit): `EnableRetryOnFailure(10, TimeSpan.FromSeconds(3))` gives delays 1.05, 2.1, 3, 3, … s with random 0.5.
- `…::Transaction_outside_strategy_throws` (unit, A15): with retries on, `BeginTransactionAsync` outside `ExecuteAsync` throws `InvalidOperationException` containing `CreateExecutionStrategy().ExecuteAsync`; inside, on a context created inside the delegate, it succeeds.
- `…::Delegate_replayed_as_a_whole` (unit, A15): a delegate that creates and disposes a context, begins a transaction, saves and commits, scripted to fail once with `Errors.Transient` at its `COMMIT` and once with `Errors.Broken` while a save's results are read, runs three times; the final attempt's statements are committed once; an operation inside the delegate makes one attempt per delegate run.
- `…::Replay_refused_for_a_context_that_outlives_the_attempt` (unit, A15): theory over the strategy's own context, a context created before `ExecuteAsync`, a context first created inside the delegate and kept in an outer variable, and the strategy's own context with a transaction the delegate left open: each saved inside the failed attempt's uncommitted transaction; `ExecuteAsync` throws `InvalidOperationException` containing `create and dispose the context inside the delegate`, with the transient cause as inner, and the delegate ran once; a context disposed inside the failed attempt does not block the replay.
- `…::Flow_outliving_the_delegate_is_not_inside` (unit): a task started inside the delegate and awaited after `ExecuteAsync` returned throws the `BeginTransactionAsync` refusal.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Saving.RetryTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. C11 types; `SaveChangesAsync` and `FindAsync` outside a transaction run through the context's strategy, each attempt renting a fresh connection; inside `ExecutionAttempt.Current` (not ended) they make one attempt.
2. `RetryingExecutionStrategy.ExecuteAsync` sets a new `ExecutionAttempt` in the `AsyncLocal` for the delegate's flow, marks it ended in `finally`, and on a failure with `IsTransient` true (and not `OutcomeUnknown`, not cancellation): checks the attempt's list of contexts that accepted a save inside a transaction and are undisposed with that transaction uncommitted → throws the refusal; otherwise disposes its own context's open transaction, waits, and runs the delegate again; the last failure is rethrown unchanged.
3. `ContextTransaction` records accepted saves in the current attempt; a commit clears the context from the list.
4. `BeginTransactionAsync` with the retrying strategy and no current, unended attempt throws the refusal of C11.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~Data.Saving"`. Expected: PASS.

- [ ] **Step 5: Run the integration check**: the command of Task 9 Step 5. Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): retry transient failures"
```

### Task 16: Command logging and sensitive data

**Files:**
- Move: `src/Darkraise/Data/Drivers/Postgres/LogText.cs` → `src/Darkraise/Data/Drivers/LogText.cs` (namespace `Darkraise.Data.Drivers`; its callers in `Drivers/Postgres` updated)
- Create: `src/Darkraise/Data/ContextLog.cs`
- Modify: `src/Darkraise/Data/SaveExecutor.cs`
- Modify: `src/Darkraise/Data/ContextConnection.cs`
- Modify: `src/Darkraise/Data/RetryingExecutionStrategy.cs`
- Modify: `src/Darkraise/Data/ModelTable.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs`
- Modify: `src/Darkraise/Data/Metadata/EntityMaterializer.cs` (value appended by the catcher)
- Modify: `tests/Darkraise.Tests/Data/Saving/Fakes/Errors.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/LoggingTests.cs`

**Interfaces:**
- Consumes: C3, C9, C11.
- Produces: C12.

**Items:** 4, 10, 13
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/LoggingTests.cs::Commands_logged_at_information` (unit, A20): with a capturing `ISimpleLogger` (a private class in the test file, `IsEnabled => true`, recording level and message), a two-statement save logs `Information` lines starting `Executed (` for the batch and for `COMMIT`; a transaction's `BEGIN` travelling with the batch is logged; a savepoint batch logs its `SAVEPOINT`; with sensitive logging on the batch line contains `$1=` and the parameter text, off it contains `[Parameters: ?]` and no parameter text; fails today because nothing logs.
- `…::Failures_logged` (unit, A20): a unique violation with constraint `UX_Note_Body` logs one `Error` line containing `DatabaseServerException 23505` and `constraint=UX_Note_Body`, and one `Warning` line containing `failed: rolled back; IsTransient=False, OutcomeUnknown=False`; a committed failure's warning says `committed`, an unknown one `outcome unknown`; a retry logs `Warning` `Retry 1 of 3 in 1050 ms after DatabaseConnectionException -`.
- `…::Model_logged_at_debug` (unit, A20): the first context of a new model type logs one `Debug` line starting `Model built for` and containing the entity's `ToDebugString()` text.
- `…::No_values_when_sensitive_logging_is_off` (unit, A20): a test that adds, saves, finds, conflicts (identity and unique) and fails with distinctive values (`"secret-body-7f3a"`, key `987654`) collects every log line, every exception message and every `ToString()` of the context's types and entries; none contains either value.
- `…::Values_when_sensitive_logging_is_on` (unit, A21): with it on, the identity conflict and `DbUpdateException` messages contain `987654`; materializing an out-of-range enum, an unknown enum name and an unnamed enum value through `FindAsync` throws messages containing the offending value; off, the same messages contain none.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Saving.LoggingTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Move `LogText` (no behaviour change; the driver tests stay green).
2. `ContextLog` with the C12 lines through `LogText.Append`/`AppendQuoted` and the driver's caps; elapsed time from `Stopwatch.GetTimestamp`.
3. The value in mapping errors is added where the error is caught with the entity or reader at hand (find's materialization, the save's read-back), only when `SensitiveDataLogging` is on; the binders' per-row code is unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command plus `"FullyQualifiedName~Data.Drivers"`. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): log commands and saves"
```

### Task 17: AddDbContext

**Files:**
- Create: `src/Darkraise/Data/DataRegistration.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/RegistrationTests.cs`

**Interfaces:**
- Consumes: C3.
- Produces: C13.

**Items:** 4
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/RegistrationTests.cs::Registers_scoped_by_default` (unit, A19): `AddDbContext<SavingContext>(o => o.UseProvider(new ScriptedProvider(source)))` (`UseProvider` is internal and visible to the test assembly), two resolutions in one scope give the same context, another scope a different one; `DbContextOptions<SavingContext>` resolves; `ServiceLifetime.Transient` gives a new context per resolution; fails today because the method does not exist.
- `…::Resolver_overload_reads_services` (unit, A19): the `(resolver, builder)` overload reads a registered `ISimpleLogger` and passes it to `UseLogger`.
- `…::Logger_factory_supplies_the_logger` (unit, A19): with no logger configured and an `ISimpleLoggerFactory` registered, the options' logger has category `Darkraise.Data.DbContext`.
- `…::Constructor_injection` (unit): a context taking `(DbContextOptions<T>, IClock)` resolves with the registered `IClock`.
- `…::Second_registration_throws` (unit, A19): a second `AddDbContext<SavingContext>` throws `InvalidOperationException` with C13's message.
- `…::Scope_disposal_disposes_the_context` (unit): disposing an async scope calls the context's `DisposeAsync` (the context is disposed afterwards).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Saving.RegistrationTests"`
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

`DataRegistration` per C13: `IsRegistered(typeof(TContext))` check first; options registered with a factory that runs `configure` on a new builder per resolution and adds the factory's logger when none is set; `TContext` registered by type (`Register(typeof(TContext), typeof(TContext), lifetime)`) so the container constructs it.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
git commit -m "feat(data): register contexts with AddDbContext"
```

### Task 18: Schema per test and server saves

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/SchemaScope.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/SavingEntities.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Saving.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `tests/Darkraise.Data.Testing/Behaviour/Postgres/CastRule.cs` (uses `SchemaScope`)

**Interfaces:**
- Consumes: every public member of Tasks 5-17.
- Produces: C14.

**Items:** 1, 2, 14
**Depends on:** Task 17
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Each row runs on postgres-14 and postgres-18, in both hosts, in its own `SchemaScope`; tables created with SQL by the test. Each fails today because `SchemaScope` does not exist.
- `Saving.cs::Insert_reads_back_keys_and_defaults` (integration, A1, A3): adding three `Note`s (`serial` key, `Created timestamptz DEFAULT now()`) returns 3, each `Id` > 0 and distinct, `Created` within 1 minute of the server's `now()`; a `Note` with a set `Created` keeps it; afterwards `FindAsync(id)` returns the same instance.
- `…::Guid_key_inserted_as_assigned` (integration, A2): a `Tag` with `Guid.Empty` gets a version-7 key at `Add`, and `SELECT "Id"` on the server returns that key.
- `…::Generated_on_update_read_back` (integration, A3): a `Stamp` table with a trigger setting `Version = Version + 1` on update: after insert and after each update of `Label`, the entity's `Version` equals the server's.
- `…::Update_sets_only_the_changed_column` (integration, A4): changing `Body` sends `UPDATE … SET "Body" = $1 WHERE "Id" = $2` (captured logger), the server row shows the new body and the untouched column unchanged.
- `…::Delete_then_insert_same_unique_value` (integration, A9): a unique `Code` column; removing the row with `Code = 'x'` and adding a new one with `Code = 'x'` in one save succeeds.
- `…::Find_selects_and_tracks` (integration, A7): `FindAsync` of a row inserted with SQL returns it tracked `Unchanged`; a missing key returns null.
- `…::Cast_columns_round_trip` (integration, A23): an entity with `jsonb`, `citext`, `numeric(12,2)` and `varchar(20)` columns over `string`, `int` and `decimal` properties saves, finds in a new context, updates and finds again with equal values.
- `…::Defaults_only_insert` (integration): an entity with a generated key and a defaulted column only is inserted with `DEFAULT VALUES` and reads both back; `Update` of an all-key entity sends nothing and stays `Unchanged`.
- `…::Schemas_are_dropped` (integration, A26): after a scope is disposed, `SELECT count(*) FROM pg_namespace WHERE nspname = '<schema>'` is 0.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourRegistration"`
Expected: FAIL — build errors (`SchemaScope` missing).

- [ ] **Step 3: Implement**

1. `SchemaScope` per C14: schema name from `RandomNumberGenerator.GetHexString(16, lowercase: true)`; its own `PostgresSource` with `Search Path` set; `DisposeAsync` disposes the source first, then drops the schema on a connection of a separate short-lived source.
2. The rows above, listed in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES`; `CastRule` moves onto `SchemaScope`.

- [ ] **Step 4: Run test to verify it passes**

Run with the servers up: `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=Insert_reads_back_keys_and_defaults,Guid_key_inserted_as_assigned,Generated_on_update_read_back,Update_sets_only_the_changed_column,Delete_then_insert_same_unique_value,Find_selects_and_tracks,Cast_columns_round_trip,Defaults_only_insert,Schemas_are_dropped,Every_kind_round_trips_under_its_store_types systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"` twice in a row (A26). Expected: PASS both times; the second run passing and the `Schemas_are_dropped` row show that no `drt_` schema is left.

- [ ] **Step 5: Run the integration check**: the command of Task 9 Step 5 (no servers announced). Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add tests/Darkraise.Data.Testing
git commit -m "test(data): save and find on PostgreSQL"
```

### Task 19: Server failures and transactions

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/SavingFailures.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/ContextTransactions.cs` (class `ContextTransactions`; the existing `Transactions.cs` holds the driver's rows and is not touched)
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: C14 and the public API of Tasks 8-15.
- Produces: none.

**Items:** 2, 3, 6
**Depends on:** Task 18
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Each row runs on postgres-14 and postgres-18 in its own `SchemaScope`; each fails today because the file does not exist (BehaviourRegistration reports the unlisted names until they are listed).
- `SavingFailures.cs::Zero_row_update_commits_nothing` (integration, A10): one save inserting a row and updating a row deleted by SQL beforehand throws `DbUpdateConcurrencyException` with the update's entry; the server holds no inserted row.
- `…::Unique_violation_commits_nothing` (integration, A11, A12): one save of three inserts whose second violates a unique index throws `DbUpdateException` with that entry and a `DatabaseServerException` `23505` inner; the server holds none; after fixing the value, the same context's next save writes all three with their `Tag` keys unchanged.
- `…::Deferred_constraint_fails_a_lone_save` (integration, A35): a `DEFERRABLE INITIALLY DEFERRED` unique constraint; a one-statement save that violates it throws `DbUpdateException` for its entry, which stays `Added`, and no row is on the server; a `BEFORE INSERT` trigger returning null makes a save throw `DbUpdateConcurrencyException`.
- `…::Cancel_a_lock_blocked_update` (integration, A31): a second connection holds `SELECT … FOR UPDATE` on the row; a one-row update's token cancelled after 500 ms ends the save with `OperationCanceledException` within 5 s, the row unchanged on the server and the entry still `Modified`.
- `ContextTransactions.cs::Isolation_level_and_outcomes` (integration, A16): an entity `LevelProbe` (`int Id` generated, `string Level` with `HasDefaultValueSql("current_setting('transaction_isolation')")`); inside `BeginTransactionAsync(IsolationLevel.Serializable)` an added probe reads back `Level == "serializable"`, and inside `RepeatableRead` `"repeatable read"`; saves inside a transaction are on the server after `CommitAsync` and absent after `RollbackAsync` and after disposal without a commit (checked from a second context); a second begin throws `InvalidOperationException`.
- `…::Failed_save_in_transaction_rolls_back_to_savepoint` (integration, A32): inside a user transaction, a save of an insert plus a zero-row update fails, a save of a unique violation fails, a further save succeeds; after `CommitAsync` the server holds exactly the further save's rows once each.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourRegistration"`
Expected: FAIL — the new methods are not listed / do not compile.

- [ ] **Step 3: Implement**

The rows above, listed in `BehaviourSuite.All`, using only the public API (the isolation level is read back through a defaulted column, not a raw query).

- [ ] **Step 4: Run test to verify it passes**

Run with the servers up: `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=Zero_row_update_commits_nothing,Unique_violation_commits_nothing,Deferred_constraint_fails_a_lone_save,Cancel_a_lock_blocked_update,Isolation_level_and_outcomes,Failed_save_in_transaction_rolls_back_to_savepoint systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing
git commit -m "test(data): failures and transactions on PostgreSQL"
```

### Task 20: README Saving section and documentation

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/ReadmeSaving.cs`
- Modify: `src/Darkraise/Data/README.md`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `CLAUDE.md`
- Modify: `docs/dforge/registers/2026-11-28-data-programme.md` (row 13 note), `docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.15 row 13 note)
- Test: `tests/Darkraise.Tests/Data/Saving/SavingDocumentationTests.cs`

**Interfaces:**
- Consumes: C14 and the public API.
- Produces: none.

**Items:** 2
**Depends on:** Task 19
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Saving/SavingDocumentationTests.cs::Readme_saving_sample_equals_the_check` (unit, A29): finds the README line `## Saving`, takes the first fenced code block after it, takes the lines between `// README:saving` and `// README:end` in `ReadmeSaving.cs`, unindents both as `ModelDocumentationTests` does, and asserts equality line by line; fails today because the section does not exist.
- `ReadmeSaving.cs::Saving_sample` (integration, A29): the sample of spec §3.1 (insert, find, update, transaction with remove and commit) against a `SchemaScope`, asserting `written == 1`, the found instance is the added one, and the row is gone after the commit.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SavingDocumentationTests"`
Expected: FAIL — no `## Saving` section.

- [ ] **Step 3: Implement**

1. README `## Saving`: the sample; the state table; generated values and the `false`-default rule; round trips and batch bounds; the failure tables of spec §3.7 and the cancellation contract; retries, `ExecuteAsync`, the replay rule and "create and dispose the context inside the delegate", including that a scoped `AddDbContext` context cannot retry a transaction that saved; the savepoint per save and the 64-subtransaction cliff; `EnableSensitiveDataLogging` and that the source's `Include Error Detail`/`Log Parameters` stay separate; `EntityState` living in `Darkraise.Data.ChangeTracking`.
2. `CLAUDE.md`'s data bullet names the new public types and `Darkraise.Data.ChangeTracking`, and the namespace line drops `.ChangeTracking` from "planned".
3. Dated notes (2026-12-02) on programme register row 13 and architecture §3.15 row 13: `SqlDialect` and its cast rules exist (`src/Darkraise/Data/Sql/SqlDialect.cs`, `Providers/Postgres/PostgresSqlDialect.cs`).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, and with the servers up the `Saving_sample` row as in Task 19 Step 4. Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/README.md CLAUDE.md tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Saving
git add -f docs/dforge/registers/2026-11-28-data-programme.md docs/dforge/specs/2026-11-29-data-architecture-design.md
git commit -m "docs(data): document saving"
```

### Task 21: NativeAOT publish, guards and CI counts

**Files:**
- Modify: `.github/workflows/portable-tests.yml` (`--minimum-expected-tests` of steps `Data tests` and `Data tests (NativeAOT)`)
- Modify (only if the publish warns): the file the warning names

**Interfaces:**
- Consumes: every task.
- Produces: none.

**Depends on:** Task 20
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Covered by Task 18's test `Insert_reads_back_keys_and_defaults`**

The fault this task catches: code reachable from the behaviour rows that trims or fails under NativeAOT (A24), or a guard list that grew (A25); the native app running Task 18's rows is the covering test, together with `ModuleGuardTests` and `NamespaceGuardTests`.

- [ ] **Step 2: Publish and run natively**

Run: the NativeAOT publish of the Global Constraints; expected zero trim and AOT warnings. Then, with the servers up, `DARKRAISE_DATA_SERVERS=<file> "$DATA_AOT/darkraise-data-tests" --results "$DATA_AOT/r.trx"` and the xUnit host over the same file; expected: both pass with the same total and skipped counts (`python3 tools/ci-summary.py --same-counts <xunit trx> "$DATA_AOT/r.trx"`, the form `Data runs agree` uses).

- [ ] **Step 3: Implement**

1. Fix any trim or AOT warning at its source (an annotation, never a suppression).
2. Raise both `--minimum-expected-tests 60` values by the number of server rows this plan added (count `BehaviourSuite.All` entries of this plan × 2 servers), so the pool fails if a row stops running.

- [ ] **Step 4: Run the guards and the integration check**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ModuleGuardTests|FullyQualifiedName~NamespaceGuardTests"`, then the integration check of Task 9 Step 5, then `tools/warnings.sh core`; `python3 tools/data/servers.py down`.
Expected: PASS, and `GuardRules.Production` unchanged (`git diff master -- tests/Darkraise.Tests/Data/Guards/GuardRules.cs` empty).

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/portable-tests.yml src/Darkraise/Data
git commit -m "ci(data): count the saving behaviour rows"
```
