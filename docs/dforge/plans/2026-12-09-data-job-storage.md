# Job storage on the data module Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A host of the Jobs module keeps its jobs in PostgreSQL through the data module (`DatabaseJobStorage`, registered with `UseDatabaseStorage`), under the JIT and NativeAOT, with several servers sharing one database and every job claimed by exactly one worker.

**Architecture:** Three internal row types are mapped by a public, otherwise empty `JobStorageContext`, whose table prefix and schema reach the data module's model cache through one internal variant hook. Every conditional write is one direct `ExecuteUpdateAsync` or `ExecuteDeleteAsync` kept in one internal statements class, so its text is pinned once and the store's methods only compose them. The existing file-store tests are ported once to a store-independent contract that runs against the database store in both hosts and against `FileJobStorage` in the xUnit host.

**Tech Stack:** .NET 10 (BCL only), the data module's public LINQ API, xUnit v3 (`Darkraise.Tests`), the data behaviour suite (`Darkraise.Data.Testing`) in its JIT host and its NativeAOT host `darkraise-data-tests`, PostgreSQL 14 and 18 (`tools/data/servers.py`).

**Spec:** docs/dforge/specs/2026-12-08-data-job-storage-design.md

**Execution:** inline — `claude --model opus --effort high` — three tasks are risk 3 (Tasks 9, 10 and 11) and the highest total is 8

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-job-storage`

**Plan review:** 2026-12-09 — dforge:judge-opus — executability 11 / coherence 11 / coverage 16 / assumptions 11 (round 1)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. The data module references nothing in `Darkraise.Jobs`; `Darkraise.Jobs.Storage.Database` is the only namespace of `Darkraise.Jobs` that references `Darkraise.Data` (spec §3.2). The data module's layer table and guard rules G1 to G8 (`src/Darkraise/Data/README.md`, `tests/Darkraise.Tests/Data/Guards`) are unchanged, and nothing is added to an allow list of G2, G3 or G4.
- The public surface this plan adds is exactly spec §3.1: `DatabaseJobStorageRegistration.UseDatabaseStorage`, `DatabaseJobStorageOptions` (`TablePrefix`, `Schema`, `AutoCreateTables`), `JobStorageContext` (no public member of its own, internal constructor) and `DatabaseJobStorage` (one public constructor, `EnsureCreatedAsync`, the `IJobStorage` members). Each carries `[Experimental("DRDATA001")]` and doc comments. The data module gains no public API.
- The store uses the data module's public API only, plus the internal `DbContext.ModelVariant` of Task 4. It uses no raw SQL member (`FromSql`, `FromSqlRaw`, `SqlQuery`, `SqlQueryRaw`, `ExecuteSqlAsync`, `ExecuteSqlRawAsync`), declares no concurrency token and names no provider namespace.
- Every conditional write is one direct `ExecuteUpdateAsync` or `ExecuteDeleteAsync` over a plain filter (spec §3.5). A statement that the translator writes in the keyed form (`UPDATE … FROM (SELECT …)`) or refuses is not worked around: Task 2 or Task 3 stops, the statement is redesigned with a narrower predicate, and when none exists the question goes up the ruling ladder (spec §5).
- Only two store methods hold a transaction, each of two statements, begun at `ReadCommitted` inside `Database.CreateExecutionStrategy().ExecuteAsync` with a context created per attempt: a purge batch, and `UpdateJobAsync` of a record whose state is `Processing`.
- Gate 9: every value is a parameter; no exception message or log line the store adds carries a job id, an argument, an error text, a time or another value. `OperationCanceledException` is never wrapped; a database failure propagates as the data module throws it, and the store catches only SQLSTATE 23505 in the recurring upsert.
- `src/Darkraise.Jobs.EFCore` is not changed. The file store and the Jobs server keep their behaviour; the only edits under `src/Darkraise/Jobs` outside `Storage/Database` are the internal `JobsBuilder.UseStorage` overload of Task 14 and the three comments of Task 16.
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended` and `IsAotCompatible`, gains no `NoWarn`, and `tools/warnings.sh core` adds none. No `UnconditionalSuppressMessage` in `src`.
- The golden SQL of epics 12 to 18 stays byte-identical (A28): no existing golden test is edited.
- Resource cap (owner rule 2026-12-08): `tools/test.sh` and `tools/build.sh` cap themselves. Every other build, publish or test executable is run as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` for `dotnet build` and `dotnet publish`, an explicit `timeout`, then `dotnet build-server shutdown`. Never run two core suites at once (earlyoom ends both with exit 143), and retry once when `csc` exits 143 while another session builds.
- A filtered run is `tools/test.sh --project core "<filter text>"`. A full-suite run passes when no test under `Darkraise.Tests.Data`, under `Darkraise.Tests.Jobs` or with `Category=Database` fails; the known failures of other programmes (WebP rows that read Git LFS pointers, Git `A12`, `PngApngQaAcceptanceTests.a27`, `TestingPlatformToolingAcceptance`) are reported and never edited.
- Server tests need the containers: `SRV=$(mktemp -p "$PWD/obj")`, `python3 tools/data/servers.py up --out "$SRV" postgres-14 postgres-18` once, then `DARKRAISE_DATA_SERVERS="$SRV"`; stop them with `python3 tools/data/servers.py down` before the task ends and confirm `python3 tools/data/servers.py list` shows none. A behaviour row runs in the xUnit host as `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<comma-separated names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`.
- NativeAOT publish of the data test app: `export DATA_AOT=$(mktemp -d -p "$PWD/obj")` (`/tmp` is a small shared tmpfs), then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$DATA_AOT" -m:2'; dotnet build-server shutdown`; any trim or AOT warning fails it. After a killed publish delete `obj/**/native/*.o` of that project before the next one.
- A behaviour test is written once in `tests/Darkraise.Data.Testing`, as a `public static Task Name(DatabaseServer server, CancellationToken cancellation)` in namespace `Darkraise.Data.Testing.Behaviour.Postgres`, listed in `BehaviourSuite.All` as `Test(Class.Name, "postgres")` inside `#if DATA_DRIVER_POSTGRES`, and runs in both hosts; its method name is its test name and is unique in the suite. Only `BehaviourSuiteTests` carries `Category=Database`. `BehaviourRegistration` fails on a behaviour method not listed. `LocalChecks.All` keeps 13 entries.
- A behaviour row never sleeps and carries no `Category=Timing` trait: a forced interleaving holds a row lock on a second connection opened through the scope's own source and waits on an observable state (`pg_stat_activity`) with a bounded poll.
- Do not edit Imaging, DontStarve, Benchmarks, Git or other programmes' tests; report their failures.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; local only; `docs/dforge` is git-ignored, so files there are staged with `git add -f`; `.superpowers/` is never staged. Run each git command as one plain command.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Folder and namespace.** `src/Darkraise/Jobs/Storage/Database/`, namespace `Darkraise.Jobs.Storage.Database`. Its `.editorconfig` holds exactly the CS1591 lines of `src/Darkraise/Data/.editorconfig`.
- **Row types** (internal sealed classes, public get/set properties): `JobRow` has the twenty public properties of `JobRecord` with their names and types, then `string? ClaimId` and `DateTime? HeartbeatAt`; `RecurringJobRow` has the ten of `RecurringJobRecord`; `JobHistoryRow` has `long Id`, `string JobId`, then the five of `JobHistoryEntry`.
- **Experimental.** `Darkraise.csproj` has no `NoWarn` for `DRDATA001`, so an internal type of the folder that names an experimental type of the data module (`JobStatements`, `RowMapping` if it touches the context, every partial of the store) carries `[Experimental("DRDATA001")]`, as the module's own internal types do (`src/Darkraise/Data/ModelTable.cs:19`).
- **Tables.** `<prefix>Jobs`, `<prefix>RecurringJobs`, `<prefix>JobHistory`; keys, lengths, store types and indexes are spec §3.3, with the index set as Task 3 leaves it.
- **`JobStorageContext`**: `internal JobStorageContext(DbContextOptions<JobStorageContext> options, string tablePrefix, string? schema)`; internal properties `TablePrefix` and `Schema`; no `DbSet` property (rows are reached through `Set<T>()`); from Task 5, `internal override object? ModelVariant => (TablePrefix, Schema)`.
- **`DbContext.ModelVariant`**: `internal virtual object? ModelVariant => null` (Task 4); `ModelTable`'s key is `(context type, provider.ModelKey, ModelVariant)`.
- **`JobStatements`** (internal static class, Task 2). Conditional writes, each returning the affected row count as `Task<int>`: `UpdateJobAsync(JobStorageContext db, JobRow values, JobState expected, CancellationToken ct)` (every column but `Id`; `WHERE Id = values.Id AND State = expected AND ClaimId = values.ClaimId`; when `values.State` is `Processing` the `HeartbeatAt` set value is the later of the stored and the given one, a null on either side yielding the other, otherwise `ClaimId` and `HeartbeatAt` are set null); `ClaimAsync(db, string id, int retryCount, DateTime now, string serverName, string claimId, ct)`; `RenewAsync(db, string id, string? claimId, DateTime now, ct)`; `EnqueueScheduledAsync(db, string id, DateTime now, ct)`; `UpdateRecurringAsync(db, RecurringJobRow values, ct)` (by key); `AdvanceRecurringAsync(db, RecurringJobRow values, DateTime? expectedNext, ct)`; `RequeueAsync(db, string id, string? claimId, DateTime before, ct)`; `DeletePurgedJobsAsync(db, string[] ids, DateTime completedBefore, DateTime failedBefore, ct)`; `DeleteHistoryWithoutJobAsync(db, string[] ids, ct)`. Bounded reads, each an `AsNoTracking` query: `IQueryable<JobRow> OldestEnqueued(db, int take)`, `DueScheduled(db, DateTime now)`, `ReadyForRetry(db, DateTime now)`, `Abandoned(db, DateTime before)`, and `IQueryable<string> PurgeCandidates(db, DateTime completedBefore, DateTime failedBefore)`; the callers add `Take`.
- **`StoreValues`** (internal static class, Task 6): `DateTime ToStored(DateTime value)` (UTC instant truncated to the microsecond, `Kind` `Utc`; `Local` converted, `Unspecified` taken as UTC), `DateTime? ToStored(DateTime? value)`, `string? Clean(string? text, ref int replaced)` (U+0000 and each lone surrogate become U+FFFD). **`RowMapping`** (internal static class, Task 6): `JobRow ToRow(JobRecord)`, `JobRecord ToRecord(JobRow)`, `RecurringJobRow ToRow(RecurringJobRecord)`, `RecurringJobRecord ToRecord(RecurringJobRow)`, `JobHistoryRow ToRow(string jobId, JobHistoryEntry)`, `JobHistoryEntry ToRecord(JobHistoryRow)`; `ToRow` applies `ToStored` to every time and `Clean` to `LastError`, `LastErrorStackTrace` and `Reason`, and returns the count replaced through an `out int replaced`.
- **`DatabaseJobStorage`** (public sealed, partial across `DatabaseJobStorage.cs`, `.Reads.cs`, `.Recurring.cs`, `.Writes.cs`, `.Claims.cs`, `.Batches.cs`, `.Purge.cs`): `public DatabaseJobStorage(DbContextOptions<JobStorageContext> options, DatabaseJobStorageOptions? storageOptions = null)`; `internal DatabaseJobStorage(DbContextOptions<JobStorageContext> options, DatabaseJobStorageOptions? storageOptions, ISimpleLogger? logger, TimeProvider timeProvider)`; `public Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken = default)`; private `JobStorageContext CreateContext()` and `Task EnterAsync(CancellationToken)` (the first-use gate). It declares `: IJobStorage` in Task 12, when its last member lands.
- **Messages the store adds** (no values in any): tables not this store's, `InvalidOperationException`: `The job tables in this database lack the ClaimId and HeartbeatAt columns, so DatabaseJobStorage did not create them (Darkraise.Jobs.EFCore creates tables of the same names). Set DatabaseJobStorageOptions.TablePrefix or Schema to give this store its own tables.`; upsert, `InvalidOperationException`: `The recurring job could not be stored: other writers inserted and deleted its row on three attempts.` Log lines to the `Jobs.Storage` logger: `Job tables created` (Information), `A claim call gave up after {n} lost races` (Debug), `Replaced {n} characters that PostgreSQL text cannot store` (Debug), `A batch stopped after {n} rows were changed` (Warning), `{n}` a count.
- **Test support** (`tests/Darkraise.Data.Testing/Jobs/`, namespace `Darkraise.Data.Testing.Jobs`, Task 7): `ContractClock : TimeProvider` with `Advance(TimeSpan)` and `SetUtcNow(DateTime)`; `JobStoreScope : IAsyncDisposable` with `static Task<JobStoreScope> CreateAsync(DatabaseServer server, CancellationToken cancellation, Action<DatabaseJobStorageOptions>? configure = null, bool createTables = true)`, properties `SchemaScope Schema`, `DatabaseJobStorage Store`, `ContractClock Clock`, `IReadOnlyList<string> CommandTexts` (every command text its contexts logged, `BEGIN`, `COMMIT` and `ROLLBACK` included), `Action<string>? OnCommandText { get; set; }` (called with each text as it is logged) and `IReadOnlyList<(string Level, string Message)> StoreLog`, and `DatabaseJobStorage NewStore(Action<DatabaseJobStorageOptions>? configure = null)` for a second store on the same schema; `DisposeAsync` fails with `Check` when a logged text is a keyed conditional write (matches `^(UPDATE|DELETE)\b.*\b(FROM|USING) \(SELECT`, the two keyed forms of `src/Darkraise/Data/README.md` §Bulk updates and deletes), then drops the schema.
- **Contract** (Task 13): `JobStoreHarness(IJobStorage Store, Func<IJobStorage> OpenAnother, Func<DateTime> UtcNow, Action<TimeSpan> Advance, TimeSpan Resolution)`, `OpenAnother` returning a new store on the same medium and clock (the file store: a new `FileJobStorage` on the directory; the database: `JobStoreScope.NewStore()`); `JobStorageContract.Cases` is `IReadOnlyList<(string Name, Func<JobStoreHarness, CancellationToken, Task> Run)>`, each `Name` the fact's name in the file-store tests (a theory row: the name, `(`, the row value, `)`, for example `Renew_returns_false_once_the_claim_is_gone(requeued and fetched again)`); a case's database row is `Jobs_contract_` followed by the name with every character that is not a letter or a digit replaced by `_` and a trailing `_` removed; the file-only list is `JobStorageContract.FileOnly`, `IReadOnlyList<(string Name, string Reason)>`.
- **`JobsBuilder.UseStorage(Func<IServiceResolver, IJobStorage> factory)`** (internal, Task 14): replaces the registered `IJobStorage` factory, returns the builder.
- **Behaviour row classes** (`tests/Darkraise.Data.Testing/Behaviour/Postgres/`): `JobStatementProbes` (Task 3), `JobStoreSchema` (7), `JobStoreReads` (8), `JobStoreWrites` (9), `JobStoreClaims` (10), `JobStoreBatches` (11), `JobStorePurge` (12), `JobStoreContractRows` (13), `JobStoreEndToEnd` (14), `JobStoreReadme` (16). Every method name starts with `Jobs_`.

## Assumptions (evidence)

- Riskiest assumption (spec §5): every statement of spec §3.5 and §3.6 translates to the direct form through the public LINQ API and publishes with NativeAOT with zero warnings, and the model accepts internal entity types reached only through `ModelBuilder.Entity<T>()` and `Set<T>()`. unverified — Task 1 verifies it, in three steps that nothing else is built before: Task 1 the model part, Task 2 the translation and the golden texts, Task 3 the servers (plans, savepoints, PostgreSQL 14 and 18, the NativeAOT publish).
- The Jobs contract this plan builds on is on this branch: `RenewClaimAsync`, `TryAdvanceRecurringJobAsync` and `RequeueAbandonedJobsAsync` in `src/Darkraise/Jobs/Storage/IJobStorage.cs:91,184,238`, `ClaimId` and `HeartbeatAt` in `src/Darkraise/Jobs/JobRecord.cs:118,125` (`git merge master`, 2026-12-09, spec decision 16).
- The contract's source facts: `tests/Darkraise.Core.Tests/Jobs/Storage/FileJobStorageTests.cs` has 21 facts and `FileJobStorageClaimTests.cs` 8 facts and the theory `Renew_returns_false_once_the_claim_is_gone` with rows `requeued`, `requeued and fetched again`, `deleted` and `updated to Deleted` (`FileJobStorageClaimTests.cs:175-178`); the theory `TryAdvance_is_refused_when_the_record_moved_or_is_gone` has rows `moved` and `gone` (`RecurringJobSchedulerTests.cs:156-159`). One claim fact is file-only, so the contract has 21 + 7 + 4 + 2 = 34 cases.
- A direct bulk statement's text has the form `UPDATE "Accounts" AS "t0" SET "Note" = $1 WHERE "t0"."Status" = $2` (`tests/Darkraise.Tests/Data/Saving/BulkExecuteTests.cs:13`), and server-less tests read the texts a context sent from `ScriptedSource.Sent` (`tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedSource.cs:23`).
- `Darkraise.Data.Testing` and `Darkraise.Tests` see the internals of `Darkraise` (`src/Darkraise/Darkraise.csproj:20,24`), so the row types, `JobStatements` and the internal constructor are reachable from both; the NativeAOT app runs the suite through `Darkraise.Data.Testing`.
- `ManualClockGuardTests` reads only the `Darkraise.Tests` assembly's types and the sources of `tests/Darkraise.Core.Tests` (`tests/Darkraise.Tests/ManualClockGuardTests.cs:19-38`), so `ContractClock` in `Darkraise.Data.Testing` is outside it, and the file-store rows in `Darkraise.Tests` use that assembly's `ManualClock`.
- A context's log records every command and batch, and `BEGIN`, `COMMIT` and `ROLLBACK` as those bare words (`src/Darkraise/Data/ContextLog.cs:12,153,249`), so a test reads a transaction's extent from the log and its isolation level from the source (Task 15's guard). That a bulk statement's savepoint appears in the log as a `SAVEPOINT` command: unverified — Task 3 verifies it in its savepoint row; when the log does not carry it, that row counts the savepoints in `ScriptedSource.Sent` of a server-less twin and Tasks 9 and 12 keep their `BEGIN` and `COMMIT` assertions, which do not depend on it.
- Plan review round 1 (2026-12-09) scored executability, coherence and assumptions 11: its ten Important findings are applied in this text (the case count, the harness's second store, the keyed `DELETE` pattern, the sequence-based trigger, the retry and continuation data, the shared-model assertion, the index test's data, the first-use test, the guard's file scope, this log evidence), and no second round is owed because no score is 8 or below.
- `ModelTable` keys a model by `(Type Context, object ModelKey)` (`src/Darkraise/Data/ModelTable.cs:22,54`).
- Data floors today: 530 in `portable-tests.yml:274,286`, 272 in `ci.yml:146,155`, pinned by `tools/tests/test_workflows.py:951,1061`, `test_data_aot_test_app_acceptance.py:103` and `test_data_ci_services_acceptance.py:760`; the last Linux run counted 532 in both hosts (push run 48116777792, 2026-12-09). Task 17 raises them.
- `BehaviourSuite.Test` names a row by its method's name (`tests/Darkraise.Data.Testing/BehaviourSuite.cs:372-375`) and `BehaviourRegistration` reads namespace `Darkraise.Data.Testing.Behaviour` and below (`tests/Darkraise.Tests/Data/Behaviour/BehaviourRegistration.cs:9-15`), so the contract's database rows are one forwarding method per case.
- The predicates and orders "of the file store" (due, retry, continuations, purge, abandoned) are read from `src/Darkraise/Jobs/Storage/FileJobStorage.cs` by the task that writes each statement; the contract cases of Task 13 pin them against both stores.

## Task index

1. The model on internal row types
2. The statements in the direct form
3. The statements on PostgreSQL 14 and 18
4. The model variant in the model key
5. Table prefix and schema options
6. Row mapping, value rules and the parity guard
7. The store's skeleton and first use
8. Reads, history, statistics and recurring jobs
9. Conditional writes
10. The claim
11. The scheduled transition and the requeue
12. The purge and the storage interface
13. The storage contract on both stores
14. Registration and end to end
15. The store's guards
16. Documentation
17. Floors and the NativeAOT run

---

### Task 1: The model on internal row types

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/.editorconfig`
- Create: `src/Darkraise/Jobs/Storage/Database/JobRow.cs`
- Create: `src/Darkraise/Jobs/Storage/Database/RecurringJobRow.cs`
- Create: `src/Darkraise/Jobs/Storage/Database/JobHistoryRow.cs`
- Create: `src/Darkraise/Jobs/Storage/Database/JobStorageContext.cs`
- Test: `tests/Darkraise.Tests/Data/Jobs/JobStorageModelTests.cs`

**Interfaces:**
- Consumes: nothing from this plan.
- Produces: Contracts "Folder and namespace", "Row types", "Tables", "`JobStorageContext`" (without `ModelVariant`).

**Items:** 4
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Jobs/JobStorageModelTests.cs::The_model_maps_three_internal_row_types` (unit): given a `JobStorageContext` over a `ScriptedSource` with prefix `""` and no schema, asserts that `Set<JobRow>()`, `Set<RecurringJobRow>()` and `Set<JobHistoryRow>()` each build a query without throwing, and that the context type declares no public instance property of its own; fails today because `JobStorageContext` is not defined.
- `…::EnsureCreated_sends_the_pinned_table_texts` (unit): given the same context and `Database.EnsureCreatedAsync` scripted as `SchemaManagerTests` scripts it, asserts the `CREATE TABLE` and `CREATE INDEX` texts in `ScriptedSource.Sent` equal three golden constants with tables `"Jobs"`, `"RecurringJobs"`, `"JobHistory"`: `"Id" character varying(32)` key and the `ParentJobId` 32 and `RecurringJobId` 200 lengths on `Jobs`, `"State" integer`, every `DateTime` `timestamp with time zone`, every other string `text`, `"ClaimId" character varying(32)` and `"HeartbeatAt" timestamp with time zone` nullable; `"Id" character varying(200)`, `"LastJobId" character varying(32)` and `"LastJobState" integer` nullable on `RecurringJobs`; `"Id" bigint` identity, `"JobId" character varying(32) NOT NULL`, `"Duration" interval` and no foreign key on `JobHistory`; the indexes `(State, CreatedAt, Id)`, `(State, ScheduledAt)`, `(State, NextRetryAt)`, `(State, CompletedAt)`, `(ParentJobId)` on `Jobs` and `(JobId, Id)` on `JobHistory`; fails today because the context is not defined.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStorageModelTests"`
Expected: FAIL, the build error names `JobStorageContext`.

- [ ] **Step 3: Implement**

1. `.editorconfig`: copy the CS1591 lines of `src/Darkraise/Data/.editorconfig`.
2. The three row types as Contracts "Row types" states, with no logic and no attribute (they name no experimental type).
3. `JobStorageContext`: `public sealed`, `[Experimental("DRDATA001")]`, the internal constructor of Contracts, a doc comment saying it is public only so a host's delegate can name it and that a context built outside the store is not supported. `OnModelCreating` uses the fluent API only: `Entity<T>().ToTable(TablePrefix + name, Schema)`, the names form of `HasKey` and `HasIndex`, `HasMaxLength` on the seven keyed or indexed strings (`JobRow.Id` 32, `ParentJobId` 32, `RecurringJobId` 200, `ClaimId` 32, `RecurringJobRow.Id` 200, `LastJobId` 32, `JobHistoryRow.JobId` 32), `Property(...)` for `JobState?`; no attribute, no `DbSet` property. Read `src/Darkraise/Data/README.md` §Model for the store types the conventions give.
4. Pin the golden constants from the first run only after checking each column against spec §3.3; a refusal of an internal entity type is the redesign case of spec §5 and stops the task.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStorageModelTests"`, then `tools/warnings.sh core src/Darkraise/Jobs`
Expected: PASS; no warning added.

- [ ] **Step 5: Commit**

`git add` the six files, then `git commit -m "feat(jobs): map the job storage model"`.

### Task 2: The statements in the direct form

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/JobStatements.cs`
- Test: `tests/Darkraise.Tests/Data/Jobs/JobStatementGoldenTests.cs`

**Interfaces:**
- Consumes: Contracts "`JobStorageContext`", "Row types" (Task 1).
- Produces: Contracts "`JobStatements`".

**Items:** 3
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Every test builds a `JobStorageContext` over a `ScriptedSource` that answers each command with one affected row, calls one `JobStatements` method and reads the text from `ScriptedSource.Sent`.

- `…/JobStatementGoldenTests.cs::Conditional_writes_have_their_pinned_direct_texts` (unit, one row per text, A12): given each of `UpdateJobAsync` to `Processing` with a claim, to `Processing` with a null claim, to `Succeeded` with a claim and to `Succeeded` with a null claim; `ClaimAsync`; `RenewAsync` with a claim; `EnqueueScheduledAsync`; `AdvanceRecurringAsync` with a non-null and with a null `expectedNext`; `RequeueAsync` with a claim and with a null claim; `DeletePurgedJobsAsync`; `DeleteHistoryWithoutJobAsync`; asserts each text equals its golden constant, starts with `UPDATE "` or `DELETE FROM "`, does not match `(FROM|USING) \(SELECT`, and holds no literal of a passed value. The constants satisfy: the claim is `SET` of exactly `State`, `StartedAt`, `ServerName`, `ClaimId`, `HeartbeatAt` with `WHERE` over exactly `Id`, `State`, `RetryCount`; the renewal sets only `HeartbeatAt` with `WHERE` over `Id`, `State`, `ClaimId`; the scheduled transition sets only `State` with `WHERE` over `Id`, `State`, `ScheduledAt`; a null claim or a null `expectedNext` is written `IS NULL` with no parameter for it; `UpdateJobAsync` sets every column but `Id` (21), with a `CASE` for `HeartbeatAt` only in the two `Processing` texts; the history delete holds `NOT EXISTS` over the jobs table. Fails today because `JobStatements` is not defined.
- `…::UpdateJob_texts_over_the_servers_transitions_stay_under_the_bound` (unit): given `UpdateJobAsync` called once for each transition the Jobs server writes (enqueued to processing is the claim's; processing to succeeded, to failed with and without a retry time, to enqueued on shutdown, to cancelled, to deleted; scheduled to enqueued; awaiting-parent to enqueued and to failed; a client requeue; each with the nullable columns that transition sets), asserts the number of distinct texts is at most 64 and writes it into the test's failure message when exceeded; fails today because `JobStatements` is not defined.
- `…::Bounded_reads_order_by_their_index_keys` (unit): given `OldestEnqueued(db, 8)`, `DueScheduled`, `ReadyForRetry`, `Abandoned` and `PurgeCandidates` each ended with `Take(1000).ToListAsync`, asserts each text is one `SELECT` whose `ORDER BY` ends with `"Id"`, and for the four reads other than `PurgeCandidates` (whose filter is a disjunction over four states) that the `WHERE` holds `"State" = $` as its first condition; fails today because `JobStatements` is not defined.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStatementGoldenTests"`
Expected: FAIL, the build error names `JobStatements`.

- [ ] **Step 3: Implement**

1. Write each method of Contracts "`JobStatements`" as one LINQ statement over `db.Set<JobRow>()` (or the recurring and history sets): `Where(...)` then `ExecuteUpdateAsync(s => s.SetProperty(...)...)` or `ExecuteDeleteAsync`. Nullable equality is plain C# (`r.ClaimId == claimId`). The abandoned predicate is `(r.HeartbeatAt ?? r.StartedAt) <= before`. The purged-jobs delete is `ids.Contains(r.Id) && <the purge predicate>`; the history delete is `ids.Contains(h.JobId) && !db.Set<JobRow>().Any(j => j.Id == h.JobId)`. The later-heartbeat set value is one conditional expression over the column and the parameter.
2. Read the due, retry, purge and abandoned predicates and orders from `FileJobStorage` and write the same, with `Id` as the last order key.
3. Read `src/Darkraise/Data/README.md` §Bulk updates and deletes, "Two forms", before writing: a source the README lists as keyed (an ordering, a `Take`, a join) is never used for a conditional write.
4. Pin each golden constant from the first run after reading it against the bullet list of Step 1. A text in the keyed form, a refusal, or a value written as a literal stops the task: narrow the predicate, and when no direct form exists take the question up the ruling ladder as spec §5 says.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStatementGoldenTests"`
Expected: PASS. Record the distinct-text count in the commit body.

- [ ] **Step 5: Commit**

`git add` the two files, then `git commit -m "feat(jobs): add the job store's statements"`.

### Task 3: The statements on PostgreSQL 14 and 18

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStatementProbes.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `src/Darkraise/Jobs/Storage/Database/JobStorageContext.cs` and the golden constants of `JobStorageModelTests.cs` (only when a plan shows an index is not used)
- Modify: `docs/dforge/specs/2026-12-08-data-job-storage-design.md` (§5 evidence, §3.3 index set)

**Interfaces:**
- Consumes: Contracts "`JobStatements`", "`JobStorageContext`".
- Produces: the frozen index set of Contracts "Tables"; Contracts "Behaviour row classes" (`JobStatementProbes`).

**Depends on:** Task 1, Task 2
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Each row opens a `SchemaScope`, builds a `JobStorageContext` from `scope.Options<JobStorageContext>()` with prefix `""`, and creates the tables with `Database.EnsureCreatedAsync`.

- `…/JobStatementProbes.cs::Jobs_statements_change_the_rows_their_predicates_name` (integration): given one seeded row per statement that its predicate matches and one that it does not, asserts every `JobStatements` write returns 1 for the matching row and 0 for the other, and that the matching row then holds the set values (the later heartbeat included, in its four null combinations); fails today because the row is not written.
- `…::Jobs_bounded_reads_use_their_indexes` (integration): given 10,000 inserted jobs (4,000 `Succeeded` with `CompletedAt` spread over 40 days, 2,000 `Enqueued`, 1,500 `Scheduled` with `ScheduledAt` spread over 10 days around `now`, 1,500 `Failed` with `NextRetryAt` spread the same way, 500 `Processing` with `HeartbeatAt` spread over 2 hours, 300 `Deleted`, 200 `Cancelled`) and `ANALYZE`, asserts that `EXPLAIN` of the texts of `OldestEnqueued(8)` and of `DueScheduled`, `ReadyForRetry` and `Abandoned` each with `Take(1000)` (read from the context's log, run through the scope's source with their parameters) holds no `Seq Scan on "Jobs"` and names the index on `(State, CreatedAt, Id)`, `(State, ScheduledAt)`, `(State, NextRetryAt)` and an index whose first column is `State`, in that order; the plan of `PurgeCandidates` with `Take(1000)`, a disjunction over four states ordered by `Id`, is only recorded in the spec (the primary key or a bitmap over `(State, CompletedAt)` are both accepted) and must hold no error; fails today because the row is not written.
- `…::Jobs_transactions_take_at_most_two_savepoints` (integration): given a transaction begun at `ReadCommitted` that runs the two purge deletes, and another that runs `UpdateJobAsync` to `Processing` and one read by key, asserts the context's log shows 2 `SAVEPOINT` commands in the first and 1 in the second; fails today because the row is not written.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers as Global Constraints says, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=Jobs_statements_change_the_rows_their_predicates_name,Jobs_bounded_reads_use_their_indexes,Jobs_transactions_take_at_most_two_savepoints tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL, the rows are not in `BehaviourSuite.All`.

- [ ] **Step 3: Implement**

1. Write the three rows and list them in `BehaviourSuite.All`.
2. When a plan shows a sequential scan because the module orders a nullable column `NULLS FIRST`, correct the index in `JobStorageContext` (the same key columns in the order the read sorts them, or the read's order when an index cannot serve it) and re-pin the `CREATE INDEX` constants of Task 1. Change nothing else of the shape.
3. Publish the data test app as Global Constraints says and run `DARKRAISE_DATA_SERVERS="$SRV" "$DATA_AOT/darkraise-data-tests"`: zero warnings, the three rows pass on both servers.
4. In the spec, replace §5's `unverified — the plan's first task verifies it` paragraph with the evidence (the commands, the date, the distinct-text count of Task 2, the plans' index names) and state the final index set in §3.3.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2, then the NativeAOT run of Step 3; stop the servers.
Expected: PASS on PostgreSQL 14 and 18 in both hosts; `python3 tools/data/servers.py list` shows none.

- [ ] **Step 5: Commit**

`git add` the changed files (`git add -f` the spec), then `git commit -m "test(jobs): probe the statements on PostgreSQL"`.

### Task 4: The model variant in the model key

**Files:**
- Modify: `src/Darkraise/Data/DbContext.cs`
- Modify: `src/Darkraise/Data/ModelTable.cs`
- Test: `tests/Darkraise.Tests/Data/Model/ModelVariantTests.cs`

**Interfaces:**
- Consumes: nothing from this plan.
- Produces: Contracts "`DbContext.ModelVariant`".

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `…/ModelVariantTests.cs::Contexts_with_different_variants_build_their_own_models` (unit): given a test context type whose `ModelVariant` returns its constructor's string and whose `OnModelCreating` names its table from it, asserts two instances with `"a"` and `"b"` over `ScriptedSource`s send `SELECT` texts naming tables `"a_Things"` and `"b_Things"`; fails today because `ModelVariant` is not defined.
- `…::Contexts_with_equal_variants_share_one_model` (unit): given two instances with `"a"`, asserts `OnModelCreating` ran once (a static counter on the test context); fails today because `ModelVariant` is not defined.
- `…::A_context_without_a_variant_keeps_its_model` (unit, A28): given a context type that does not override `ModelVariant`, asserts two instances run `OnModelCreating` once; fails today because the test context does not build.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ModelVariantTests"`
Expected: FAIL, the build error names `ModelVariant`.

- [ ] **Step 3: Implement**

1. `DbContext`: add `internal virtual object? ModelVariant => null` with a comment saying why it is internal (spec §3.4: no outside consumer).
2. `ModelTable`: the key of `Models` and of `Building` becomes `(Type Context, object ModelKey, object? Variant)`, read from the context instance where the key is built; every place that builds or removes a key passes the variant. A variant must have value equality; the doc comment on `ModelVariant` says so.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data"`, then `git status --short tests/Darkraise.Tests/Data`
Expected: PASS for every data test; the only changed test file is `ModelVariantTests.cs` (no golden text edited, A28).

- [ ] **Step 5: Commit**

`git add` the three files, then `git commit -m "feat(data): key a model by its context's variant"`.

### Task 5: Table prefix and schema options

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorageOptions.cs`
- Modify: `src/Darkraise/Jobs/Storage/Database/JobStorageContext.cs`
- Test: `tests/Darkraise.Tests/Data/Jobs/JobStorageModelTests.cs`

**Interfaces:**
- Consumes: Contracts "`DbContext.ModelVariant`" (Task 4), "`JobStorageContext`" (Task 1).
- Produces: `DatabaseJobStorageOptions`; `JobStorageContext.ModelVariant`.

**Items:** 4
**Depends on:** Task 1, Task 4
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Data/Jobs/JobStorageModelTests.cs::EnsureCreated_sends_the_pinned_table_texts`**

- `…::EnsureCreated_sends_the_pinned_table_texts` (unit, row `app_` with schema `jobs`, A14): given a context with prefix `"app_"` and schema `"jobs"`, asserts the texts create `"jobs"."app_Jobs"`, `"jobs"."app_RecurringJobs"` and `"jobs"."app_JobHistory"` and equal the default texts with only those names and the index names changed; fails today because every context of the type shares the first model built.
- `…::Two_prefixes_in_one_process_build_two_models_and_equal_options_share_one` (unit, A15): given three contexts over `ScriptedSource`s, each with a recording logger set through `UseLogger`, and prefixes no other test uses (`t5a_`, `t5b_`, `t5a_`), asserts their `SELECT` texts name `"t5a_Jobs"`, `"t5b_Jobs"` and `"t5a_Jobs"` and that the three loggers together hold exactly two `Model built for JobStorageContext` lines (`ModelTable` logs one per model it builds), so equal options share one model; fails today for the second context.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStorageModelTests"`
Expected: FAIL, the second context's text names the first context's table.

- [ ] **Step 3: Implement**

1. `DatabaseJobStorageOptions` as spec §3.1 gives it, `[Experimental("DRDATA001")]`, doc comments on the class and the three properties (the EF Core store's default names are the same; what `AutoCreateTables` does and when).
2. `JobStorageContext`: `internal override object? ModelVariant => (TablePrefix, Schema)`; the constructor stores a null prefix as `""` and an empty schema as null.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStorageModelTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

`git add` the three files, then `git commit -m "feat(jobs): add prefix and schema to the job model"`.

### Task 6: Row mapping, value rules and the parity guard

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/StoreValues.cs`
- Create: `src/Darkraise/Jobs/Storage/Database/RowMapping.cs`
- Test: `tests/Darkraise.Tests/Data/Jobs/RowMappingTests.cs`
- Test: `tests/Darkraise.Tests/Data/Jobs/RowParityTests.cs`

**Interfaces:**
- Consumes: Contracts "Row types".
- Produces: Contracts "`StoreValues`", "`RowMapping`".

**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `…/RowMappingTests.cs::ToStored_gives_a_utc_instant_truncated_to_the_microsecond` (unit, A20): given `2026-01-02T03:04:05.1234567` with `Kind` `Utc`, `Unspecified` and `Local`, asserts `Kind` `Utc`, ticks `…1234560` for the first two and the same instant as `ToUniversalTime()` truncated for the third, and null for a null; fails today because `StoreValues` is not defined.
- `…::Clean_replaces_what_text_cannot_store` (unit, A19): given `"a\0b"`, a string ending in a lone high surrogate, one starting with a lone low surrogate and one holding a valid pair, asserts `"a�b"`, U+FFFD in place of each lone surrogate, the valid pair unchanged, and `replaced` 1, 1, 1 and 0; fails today because `StoreValues` is not defined.
- `…::A_record_survives_the_round_trip_through_its_row` (unit): given a `JobRecord`, a `RecurringJobRecord` and a `JobHistoryEntry` with every property set to a distinct value (times in UTC on a microsecond), asserts `ToRecord(ToRow(x))` equals `x` property by property, `ClaimId` and `HeartbeatAt` included; fails today because `RowMapping` is not defined.
- `…/RowParityTests.cs::Every_record_property_has_a_row_property` (unit, A26): given the function `Missing(Type record, Type row, IReadOnlyList<(string Name, string Reason)> unpersisted)` over the three real pairs with an empty list, asserts it returns no name; given a fixture pair whose row lacks `Extra`, asserts it returns `Extra` and that the guard's message contains `becomes a column, which is a breaking change of shape for databases already created`; fails today because the guard is not written.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~RowMappingTests|FullyQualifiedName~RowParityTests"`
Expected: FAIL, the build error names `StoreValues`.

- [ ] **Step 3: Implement**

1. `StoreValues` and `RowMapping` as Contracts states; no reflection (the parity guard is test code and reads public and internal instance properties with reflection there).
2. `ToRecord` gives every time `Kind` `Utc`.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2.
Expected: PASS.

- [ ] **Step 5: Commit**

`git add` the four files, then `git commit -m "feat(jobs): map job records to their rows"`.

### Task 7: The store's skeleton and first use

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.cs`
- Create: `tests/Darkraise.Data.Testing/Jobs/JobStoreScope.cs` (with `ContractClock`)
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreSchema.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: Contracts "`JobStorageContext`", "`RowMapping`", `DatabaseJobStorageOptions` (Task 5).
- Produces: Contracts "`DatabaseJobStorage`" (constructors, `EnsureCreatedAsync`, `CreateJobAsync`, `GetJobAsync`, `DeleteJobAsync`), "Messages the store adds" (the first), "Test support".

**Items:** 4
**Depends on:** Task 5, Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `…/JobStoreSchema.cs::Jobs_auto_create_makes_the_tables_on_the_first_operation` (integration, A14, A17): given a scope with `createTables: false` and `AutoCreateTables = true`, asserts no table exists after the store is built, that sixteen concurrent `GetJobAsync` calls all return null, that `information_schema.tables` then lists the three tables in the scope's schema, that `StoreLog` holds `Job tables created` once and that `CommandTexts` holds each `CREATE TABLE` once; with `TablePrefix = "app_"` and `Schema` a second scope's schema, the tables are `app_Jobs`, `app_RecurringJobs`, `app_JobHistory` there; fails today because `DatabaseJobStorage` is not defined.
- `…::Jobs_without_auto_create_runs_no_ddl` (integration, A16): given `createTables: false` and the default options, asserts `GetJobAsync` throws a `DatabaseException` (SQLSTATE 42P01) and `CommandTexts` holds no text starting with `CREATE`; fails today for the same reason.
- `…::Jobs_refuses_tables_without_the_claim_columns` (integration, A35): given three tables of the default names created by hand without `ClaimId` and `HeartbeatAt`, with one job row, asserts `EnsureCreatedAsync` and, on a second store with `AutoCreateTables`, `GetJobAsync` each throw `InvalidOperationException` with the message of Contracts, and that the row is unchanged; fails today for the same reason.
- `…::Jobs_create_get_and_delete_round_trip` (integration, A20, A23): given a job with a `Local` `CreatedAt` on a 100 ns tick and a `LastError` holding U+0000, asserts `GetJobAsync` returns it with `Kind` `Utc`, the instant truncated to the microsecond and U+FFFD in the text; `StoreLog` holds `Replaced 1 characters that PostgreSQL text cannot store` at Debug; a second `CreateJobAsync` with the same id throws `DbUpdateException` and leaves the stored job equal; `DeleteJobAsync` removes it and `GetJobAsync` returns null; a null argument throws `ArgumentNullException` and adds no command text; fails today for the same reason.
- `…::Jobs_two_prefixes_use_their_own_tables` (integration, A15): given two stores on one schema with prefixes `a_` and `b_`, both `AutoCreateTables`, asserts a job created through one is null through the other and six tables exist, and that setting `TablePrefix = "c_"` on the options object after the first store was built changes nothing for that store (it still reads `a_Jobs`); fails today for the same reason.
- `…::Jobs_a_failed_first_use_is_tried_again` (integration): given `createTables: false`, `AutoCreateTables = true`, sixteen `GetJobAsync` calls started together, the first with its own token, and `OnCommandText` cancelling that token when the first text starting with `CREATE` is logged, asserts the first call throws `OperationCanceledException`, every other call returns null, and the three tables exist; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<the six names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL, the build error names `DatabaseJobStorage`.

- [ ] **Step 3: Implement**

1. `JobStoreScope` and `ContractClock` as Contracts "Test support" states: the scope builds its options from `SchemaScope.Options<JobStorageContext>()` with a logger that records each command text, builds the store with the internal constructor (its clock, a recording `Jobs.Storage` logger) and leaves `Schema` null unless `configure` sets it.
2. `DatabaseJobStorage`: the two constructors (the options object is copied; a null prefix is `""`, an empty schema null), `CreateContext()`, and `EnterAsync`: when `AutoCreateTables` is off it returns at once; otherwise one caller runs the check and the others await it, a failed or cancelled check is not remembered and does not fail the waiters, the next of whom runs it (spec §3.1). The check is `Database.EnsureCreatedAsync`, then, when it returned false, one read that names `ClaimId` and `HeartbeatAt`, whose SQLSTATE 42703 becomes the `InvalidOperationException` of Contracts. `EnsureCreatedAsync` on the store runs the same and returns the module's result. Every operation validates its arguments, then awaits `EnterAsync`, then builds its own context.
3. `CreateJobAsync` (`Add` and `SaveChangesAsync`, logging the replaced-characters line when the count is above zero), `GetJobAsync` and `DeleteJobAsync` (one statement by key each).

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2; stop the servers.
Expected: PASS on PostgreSQL 14 and 18.

- [ ] **Step 5: Commit**

`git add` the four files, then `git commit -m "feat(jobs): add the database job store's skeleton"`.

### Task 8: Reads, history, statistics and recurring jobs

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.Reads.cs`
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.Recurring.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreReads.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: Contracts "`DatabaseJobStorage`", "`JobStatements`" (`DueScheduled`, `ReadyForRetry`, `UpdateRecurringAsync`), "`RowMapping`", "Test support".
- Produces: `GetJobsByStateAsync`, `GetDueScheduledJobsAsync`, `GetJobsReadyForRetryAsync`, `GetContinuationsAsync`, `GetStatisticsAsync`, `AddHistoryEntryAsync`, `GetJobHistoryAsync`, `UpsertRecurringJobAsync`, `GetRecurringJobAsync`, `GetAllRecurringJobsAsync`, `DeleteRecurringJobAsync`; Contracts "Messages the store adds" (the upsert's).

**Depends on:** Task 2, Task 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `…/JobStoreReads.cs::Jobs_state_pages_are_newest_first_with_id_as_the_tie_break` (integration, A22): given five `Enqueued` jobs, two sharing one `CreatedAt`, asserts `GetJobsByStateAsync(Enqueued, 0, 10)` returns them by `CreatedAt` descending then `Id` descending, `skip: 2, take: 2` the third and fourth, `skip: -1` the same as 0, and `take: 0` an empty list with no command text added; fails today because the method is not defined.
- `…::Jobs_history_is_returned_in_insertion_order` (integration, A22, A19): given three entries added with timestamps in descending order, the second with a `Reason` holding a lone surrogate, asserts `GetJobHistoryAsync` returns them in the order added with U+FFFD in that reason, and an empty list for another job; fails today for the same reason.
- `…::Jobs_due_retry_and_continuation_reads_follow_the_file_stores_predicates` (integration): given scheduled jobs `s1` due before `now`, `s2` and `s3` due at `now` with one `ScheduledAt`, `s4` due after; failed jobs `f1` (`NextRetryAt` before `now`, `RetryCount` 1 of 3), `f2` (`NextRetryAt` before `now`, `RetryCount` 3 of 3), `f3` (`NextRetryAt` after `now`) and `f4` (no `NextRetryAt`); and four jobs with `ParentJobId` `p`, `c1` to `c3` `AwaitingParent` and `c4` `Enqueued`; asserts `GetDueScheduledJobsAsync(now)` returns `s1, s2, s3` (by `ScheduledAt`, then `Id`), `GetJobsReadyForRetryAsync(now)` returns `f1` only, and `GetContinuationsAsync("p")` returns `c1, c2, c3` by `Id`; fails today for the same reason.
- `…::Jobs_statistics_count_each_state_and_the_recurring_jobs` (integration): given 2 enqueued, 1 scheduled, 1 failed, 1 cancelled jobs and 3 recurring jobs, asserts each `JobStatistics` count; fails today for the same reason.
- `…::Jobs_a_concurrent_upsert_of_a_new_id_stores_one_row` (integration, A23): given sixteen concurrent `UpsertRecurringJobAsync` calls for one new id, asserts none throws and one row exists, equal to one of the records; fails today for the same reason.
- `…::Jobs_an_upsert_gives_up_after_three_rounds` (integration, A33): given a `BEFORE INSERT` trigger on the recurring table in the scope's schema that raises SQLSTATE 23505 and no row for the id, asserts `InvalidOperationException` with the message of Contracts and exactly three `INSERT` texts in `CommandTexts`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<the six names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL, the build error names `GetJobsByStateAsync`.

- [ ] **Step 3: Implement**

1. The reads of spec §3.5's table, each one `AsNoTracking` query copied through `RowMapping.ToRecord`; thresholds pass through `StoreValues.ToStored`; `take <= 0` returns before `EnterAsync`. `GetStatisticsAsync` is one grouped count by `State` and one count of recurring rows.
2. `AddHistoryEntryAsync` is one insert; `GetJobHistoryAsync` orders by `Id`.
3. `UpsertRecurringJobAsync`: `JobStatements.UpdateRecurringAsync`; when it returns 0, an insert; a `DbUpdateException` whose inner `DatabaseException` carries SQLSTATE 23505 starts the next round; after three rounds the `InvalidOperationException` of Contracts. Each insert uses a new context.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2; stop the servers.
Expected: PASS on PostgreSQL 14 and 18.

- [ ] **Step 5: Commit**

`git add` the four files, then `git commit -m "feat(jobs): add the database store's reads"`.

### Task 9: Conditional writes

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.Writes.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreWrites.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: Contracts "`JobStatements`" (`UpdateJobAsync`, `RenewAsync`, `AdvanceRecurringAsync`), "`DatabaseJobStorage`", "`RowMapping`", "Test support".
- Produces: `UpdateJobAsync`, `RenewClaimAsync`, `TryAdvanceRecurringJobAsync` on the store.

**Items:** 2
**Depends on:** Task 3, Task 7, Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `…/JobStoreWrites.cs::Jobs_an_update_under_a_stale_state_or_claim_changes_nothing` (integration, A4): given a `Processing` job with claim `c1`, asserts `UpdateJobAsync(job, Enqueued)` and `UpdateJobAsync` of a copy whose `ClaimId` is `c2` or null each return false, the stored row equals the row before in every column, and the record passed is unchanged; fails today because the method is not defined.
- `…::Jobs_an_update_out_of_processing_clears_the_claim` (integration, A5, A21, A19): given a `Processing` job and a copy set to `Failed` with a `LastError` of 100,000 characters holding one U+0000, asserts true, null `ClaimId` and `HeartbeatAt` in the row and on the record, and the error stored whole with U+FFFD; fails today for the same reason.
- `…::Jobs_an_update_that_stays_processing_keeps_the_later_heartbeat` (integration, A5, A31): given stored and given heartbeats in the four combinations (null and null, null and t, t and null, t and t plus one second, t plus one second and t), asserts the stored value and the record's value are the later one, and that `CommandTexts` shows the `UPDATE` and one `SELECT` between one `BEGIN` and its `COMMIT`; fails today for the same reason.
- `…::Jobs_a_renewal_writes_only_the_heartbeat` (integration, A6): given a `Processing` job, asserts `RenewClaimAsync(job, now)` returns true, changes only `HeartbeatAt` in the row (to `now` truncated) and on the record, and returns false with the record unchanged once the job is deleted, is `Enqueued`, or carries another claim; fails today for the same reason.
- `…::Jobs_of_two_advances_with_one_expectation_one_wins` (integration, A9): given a recurring job, a second connection holding `SELECT … FOR UPDATE` on its row, two `TryAdvanceRecurringJobAsync` calls with the same `expected` started while the lock is held (awaited through `pg_stat_activity` showing both waiting), and the lock released, asserts one returns true and its record is stored and the other false; with a null `expected` on a row whose `NextExecutionAt` is null the first call returns true; for a deleted id the call returns false and the table holds no row; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<the five names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL, the build error names `UpdateJobAsync`.

- [ ] **Step 3: Implement**

1. `UpdateJobAsync`: build the row with `RowMapping.ToRow(job)`. When `job.State` is not `Processing`: one `JobStatements.UpdateJobAsync`, no transaction; on 1, clear `ClaimId` and `HeartbeatAt` on `job`. When it is `Processing`: inside `Database.CreateExecutionStrategy().ExecuteAsync`, with a context created in the delegate, begin a transaction at `IsolationLevel.ReadCommitted`, run the statement, and when it returned 1 read the row's `HeartbeatAt` by key and commit; assign the read value to `job` only after `ExecuteAsync` returned. A result of 0 commits nothing to `job`.
2. `RenewClaimAsync`: `now` through `ToStored`; on 1, `job.HeartbeatAt` is the stored value.
3. `TryAdvanceRecurringJobAsync`: `expected` through `ToStored`; true when one row changed.
4. Log the replaced-characters line once per call when the count is above zero.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2; stop the servers.
Expected: PASS on PostgreSQL 14 and 18.

- [ ] **Step 5: Commit**

`git add` the three files, then `git commit -m "feat(jobs): add the store's conditional writes"`.

### Task 10: The claim

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.Claims.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreClaims.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: Contracts "`JobStatements`" (`OldestEnqueued`, `ClaimAsync`), "`DatabaseJobStorage`", "Test support".
- Produces: `FetchNextJobAsync` on the store; Contracts "Messages the store adds" (the claim's log line).

**Items:** 3
**Depends on:** Task 3, Task 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `…/JobStoreClaims.cs::Jobs_sixteen_fetchers_claim_each_job_once` (integration, A3): given 200 enqueued jobs and four stores on one schema, each driven by four loops that call `FetchNextJobAsync("s<n>")` until it returns null twice in a row, asserts the 200 ids are each returned exactly once, every returned job is `Processing` with a 32-character `ClaimId` distinct from all others, `HeartbeatAt` equal to `StartedAt`, and the loop's server name, and that the rows hold the same; fails today because the method is not defined.
- `…::Jobs_a_fetch_gives_up_after_thirty_three_lost_races` (integration, A18): given 40 enqueued jobs and a `BEFORE UPDATE` trigger on the jobs table in the scope's schema that returns `NULL` (so every claim changes no row), asserts `FetchNextJobAsync` returns null, `CommandTexts` holds 5 candidate reads and 33 claim updates, and `StoreLog` holds `A claim call gave up after 33 lost races` at Debug; fails today for the same reason.
- `…::Jobs_a_job_requeued_for_a_retry_is_not_claimed_from_a_stale_read` (integration, A36): given one enqueued job, a `BEFORE UPDATE` trigger function that on its first call only (a counter table in the scope's schema) rewrites the row as a retry would leave it (`RetryCount` 1, a `LastError`, `State` `Enqueued`) and returns `NULL`, asserts the first claim changes no row and the job `FetchNextJobAsync` finally returns carries `RetryCount` 1 and that `LastError`; fails today for the same reason.
- `…::Jobs_a_fetch_returns_the_oldest_enqueued_job` (integration): given three enqueued jobs, two sharing one `CreatedAt`, and one `Processing`, asserts three fetches return them by `CreatedAt` then `Id`, a fourth returns null, and none returns the `Processing` one; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<the four names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL, the build error names `FetchNextJobAsync`.

- [ ] **Step 3: Implement**

1. `FetchNextJobAsync` as spec §3.6: read `OldestEnqueued(db, 1)`; none returns null. For a candidate, `ClaimAsync` with its id, its `RetryCount`, `now` from the clock through `ToStored`, the server name and `Guid.NewGuid().ToString("N")`; on 1, set the five values on the candidate's record and return it, with no second read.
2. After a lost race the reads take 8, tried in order; at most 4 such reads follow the first, so the call ends after 33 lost races with the Debug line of Contracts and returns null. A read that returns no row ends the call with null at once.
3. No transaction, no retry of a claim whose outcome is unknown: the exception propagates.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2; stop the servers.
Expected: PASS on PostgreSQL 14 and 18.

- [ ] **Step 5: Commit**

`git add` the three files, then `git commit -m "feat(jobs): claim a job with a conditional update"`.

### Task 11: The scheduled transition and the requeue

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.Batches.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreBatches.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: Contracts "`JobStatements`" (`DueScheduled`, `EnqueueScheduledAsync`, `Abandoned`, `RequeueAsync`), "`DatabaseJobStorage`", "Test support".
- Produces: `FetchAndEnqueueDueScheduledJobsAsync`, `RequeueAbandonedJobsAsync` on the store; Contracts "Messages the store adds" (the Warning).

**Items:** 2
**Depends on:** Task 3, Task 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `…/JobStoreBatches.cs::Jobs_two_pollers_return_each_due_job_once` (integration, A10): given 50 scheduled jobs due at `now` and 5 due later, two stores calling `FetchAndEnqueueDueScheduledJobsAsync(now)` concurrently, asserts the two results together hold the 50 ids once each, every returned record and row is `Enqueued`, and the 5 stay `Scheduled`; fails today because the method is not defined.
- `…::Jobs_a_requeue_takes_jobs_at_or_before_the_threshold` (integration, A7): given `Processing` jobs with a heartbeat before, equal to and after the threshold, one with no heartbeat and a `StartedAt` before it, and one `Enqueued`, asserts the first, second and fourth are returned as stored: `Enqueued`, null `StartedAt`, `ServerName`, `CancellationRequestedAt`, `ClaimId` and `HeartbeatAt`; the others are unchanged; fails today for the same reason.
- `…::Jobs_a_renewal_between_the_sweeps_read_and_write_keeps_the_job` (integration, A8): given one abandoned job, a second connection holding its row lock so the sweep's update waits (seen in `pg_stat_activity`), which then sets `HeartbeatAt` past the threshold and commits, asserts the sweep returns an empty list and the row is `Processing` under its claim; fails today for the same reason.
- `…::Jobs_two_sweeps_return_each_abandoned_job_once` (integration, A37): given 50 abandoned jobs and two stores sweeping concurrently, asserts the two results hold the 50 ids once each; fails today for the same reason.
- `…::Jobs_a_batch_that_fails_midway_returns_what_it_changed` (integration, A37): given 3 due jobs and a `BEFORE UPDATE` trigger that raises SQLSTATE 23514 for the second id by `ScheduledAt` order, asserts the call returns the first job only, `StoreLog` holds one Warning `A batch stopped after 1 rows were changed`, the third stays `Scheduled`; with the trigger raising for the first id, asserts the `DatabaseException` is thrown and no row changed; with no trigger and a token the test cancels from its command logger when the second `UPDATE` text is logged, asserts `OperationCanceledException`, that the first row stays `Enqueued` and that `StoreLog` holds no Warning; the same three cases hold for `RequeueAbandonedJobsAsync`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<the five names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL, the build error names `FetchAndEnqueueDueScheduledJobsAsync`.

- [ ] **Step 3: Implement**

1. Both methods share one private loop: read at most 1,000 rows (`DueScheduled(db, now).Take(1000)` or `Abandoned(db, before).Take(1000)`), then per row one statement on its own (`EnqueueScheduledAsync`, or `RequeueAsync` with the claim read), no transaction; a row whose statement returned 0 is left out; a row that changed is added to the result with the written values set on its record.
2. The midway rule of spec §3.5: an exception that is not the caller's cancellation, after at least one row changed, ends the loop, logs the Warning of Contracts with the count and returns the rows changed so far; with no row changed it propagates. `OperationCanceledException` for the caller's token always propagates.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2; stop the servers.
Expected: PASS on PostgreSQL 14 and 18.

- [ ] **Step 5: Commit**

`git add` the three files, then `git commit -m "feat(jobs): enqueue due and abandoned jobs per row"`.

### Task 12: The purge and the storage interface

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.Purge.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStorePurge.cs`
- Modify: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.cs` (the class declares `: IJobStorage`)
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: Contracts "`JobStatements`" (`PurgeCandidates`, `DeletePurgedJobsAsync`, `DeleteHistoryWithoutJobAsync`), "`DatabaseJobStorage`", "Test support".
- Produces: `PurgeJobsAsync`; `DatabaseJobStorage` as an `IJobStorage`.

**Items:** 1
**Depends on:** Task 8, Task 9, Task 10, Task 11
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `…/JobStorePurge.cs::Jobs_a_purge_deletes_jobs_with_their_history` (integration, A11): given 2,500 succeeded jobs completed before the threshold, each with one history entry, 3 completed after it, 2 failed before `failedBefore`, 1 deleted and 1 cancelled before the threshold, and history rows of a job removed with `DeleteJobAsync`, asserts `PurgeJobsAsync` returns 2,504, those jobs and their history are gone, the 3 newer jobs keep their rows and history, and the history of the job removed with `DeleteJobAsync` is kept; fails today because the method is not defined.
- `…::Jobs_a_job_that_left_the_predicate_keeps_its_row_and_history` (integration, A11): given one purgeable job, a second connection holding its row lock so the delete waits, which then sets it `Enqueued` and commits, asserts the purge returns 0 and the job and its history entry remain; fails today for the same reason.
- `…::Jobs_a_purge_batch_is_one_read_committed_transaction` (integration, A31): given 1,500 purgeable jobs, asserts `CommandTexts` shows two batches, each one `BEGIN`, the two deletes and one `COMMIT`, with the candidate reads outside them; fails today for the same reason.
- `…::Jobs_the_store_is_a_job_storage` (integration): given `IJobStorage storage = scope.Store`, asserts `storage.RenewClaimAsync`, `storage.TryAdvanceRecurringJobAsync` and `storage.RequeueAbandonedJobsAsync` called through the interface reach the store's own methods (a renewal of a claimed job returns true and writes the row, which the interface's default members cannot do); fails today because the class does not implement the interface.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<the four names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL, the build error names `PurgeJobsAsync`.

- [ ] **Step 3: Implement**

1. `PurgeJobsAsync`: thresholds through `ToStored`; loop: read `PurgeCandidates(...).Take(1000)` ids ordered by `Id`; none ends the loop. For a batch, inside `CreateExecutionStrategy().ExecuteAsync` with a context per attempt and a `ReadCommitted` transaction, `DeletePurgedJobsAsync` then `DeleteHistoryWithoutJobAsync`, commit; add the committed attempt's job count only. A batch that deleted no job ends the loop, so a row that keeps leaving the predicate cannot spin it.
2. Add `: IJobStorage` to the class and check that every member's signature equals the interface's, the three with default implementations included.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2, then `tools/warnings.sh core src/Darkraise/Jobs`; stop the servers.
Expected: PASS on PostgreSQL 14 and 18; no warning added.

- [ ] **Step 5: Commit**

`git add` the four files, then `git commit -m "feat(jobs): purge jobs and implement IJobStorage"`.

### Task 13: The storage contract on both stores

**Files:**
- Create: `tests/Darkraise.Data.Testing/Jobs/JobStoreHarness.cs`
- Create: `tests/Darkraise.Data.Testing/Jobs/JobStorageContract.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreContractRows.cs`
- Create: `tests/Darkraise.Tests/Data/Jobs/FileStoreContractTests.cs`
- Create: `tests/Darkraise.Tests/Data/Jobs/ContractCoverageTests.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: `DatabaseJobStorage` as an `IJobStorage` (Task 12), Contracts "Test support".
- Produces: Contracts "Contract".

**Items:** 1
**Depends on:** Task 12
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Jobs/ContractCoverageTests.cs::Every_file_store_fact_is_a_contract_case_or_file_only` (unit, A2): given the fact and theory names read from `tests/Darkraise.Core.Tests/Jobs/Storage/FileJobStorageTests.cs` and `FileJobStorageClaimTests.cs` (source text, through `CallSiteCensus.RepositoryRoot()`) and the theory `TryAdvance_is_refused_when_the_record_moved_or_is_gone` of `RecurringJobSchedulerTests.cs`, asserts each is a name in `JobStorageContract.Cases` (a theory by its rows) or in `JobStorageContract.FileOnly`, that no case or list entry names a fact that does not exist, and that the failure message names the fact and both remedies (`add a contract case of this name, or list it in JobStorageContract.FileOnly with its reason`); the same function over a fixture list with one unknown fact returns that fact; fails today because `JobStorageContract` is not defined.
- `tests/Darkraise.Tests/Data/Jobs/FileStoreContractTests.cs::A_contract_case_holds_for_the_file_store` (unit theory over `JobStorageContract.Cases`, A1): given a `FileJobStorage` on a temporary directory built with that assembly's `ManualClock` through its internal constructor, and a harness with `Resolution` one tick, asserts the case completes without a `BehaviourFailedException`; fails today because the contract is not defined.
- `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreContractRows.cs::Jobs_contract_<CaseName>` (integration, 34 forwarding methods named by the rule of Contracts "Contract", A1): given a `JobStoreScope` and a harness over its store and `ContractClock` with `Resolution` one microsecond, asserts the case of that name completes; fails today because the rows are not written.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ContractCoverageTests|FullyQualifiedName~FileStoreContractTests"`
Expected: FAIL, the build error names `JobStorageContract`.

- [ ] **Step 3: Implement**

1. `JobStoreHarness` as Contracts states. `JobStorageContract.Cases`: port each of the 21 facts of `FileJobStorageTests`, 7 of the 8 facts of `FileJobStorageClaimTests`, the four rows of its theory `Renew_returns_false_once_the_claim_is_gone` and the two rows of the `TryAdvance` theory with the same arrange and act; where a fact opens a second store over the same directory (`Open()`, `_secondStorage`) the case calls `OpenAnother`, and the same behaviour asserted, through `Check` (no xUnit), using only `IJobStorage` members and the harness; where a fact reads `ClaimId` or `HeartbeatAt` it reads the record's internal properties.
2. Restate only an assert that depends on the file store's medium, and list each restated assert in a comment table at the top of `JobStorageContract.cs`: a comparison of `jobs.json`'s bytes becomes a comparison of the stored record (`Renew_returns_false_once_the_claim_is_gone`), and two times one tick apart become two times `Resolution` apart (`Fetch_sets_a_new_claim_and_heartbeat`).
3. `FileOnly`: `A_file_written_before_the_claim_loads_and_requeues_by_StartedAt` with the reason `asserts what is in a file`. The facts of `FileJobStorageDurabilityTests` and `jobs-reliability.acceptance.cs` are outside the guard's two files and need no entry.
4. `JobStoreContractRows`: one `public static Task Jobs_contract_<CaseName>(DatabaseServer, CancellationToken)` per case, named by the rule of Contracts "Contract", each forwarding to a private `Run(server, cancellation, "<CaseName>")`, all listed in `BehaviourSuite.All`.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2, then `DARKRAISE_DATA_SERVERS="$SRV" tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`; stop the servers.
Expected: PASS: 34 file-store rows, and the 34 database rows on PostgreSQL 14 and 18.

- [ ] **Step 5: Commit**

`git add` the six files, then `git commit -m "test(jobs): run the storage contract on both stores"`.

### Task 14: Registration and end to end

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorageRegistration.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreEndToEnd.cs`
- Modify: `src/Darkraise/Jobs/JobsBuilder.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: `DatabaseJobStorage` as an `IJobStorage` (Task 12), Contracts "Test support".
- Produces: Contracts "`JobsBuilder.UseStorage(Func<IServiceResolver, IJobStorage> factory)`"; `UseDatabaseStorage`.

**Items:** 1
**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `…/JobStoreEndToEnd.cs::Jobs_a_server_runs_an_enqueued_job_to_succeeded` (e2e, A24): given `AddJobs().UseDatabaseStorage(db => db.UsePostgres(<the scope's source>), s => s.AutoCreateTables = true).AddJob<CountingJob>()`, a started `IJobServer` and one enqueued job, asserts (polling the store, bounded at 60 s) the job is `Succeeded` with history entries `Enqueued`, `Processing`, `Succeeded` in that order; fails today because `UseDatabaseStorage` is not defined.
- `…::Jobs_two_servers_run_each_of_fifty_jobs_once` (e2e, A24): given two containers on one database and schema, each with a started server of 4 workers, and 50 enqueued `CountingJob`s whose body adds its job id to a shared concurrent bag, asserts every id is in the bag exactly once and all 50 rows are `Succeeded`; fails today for the same reason.
- `…::Jobs_registration_wires_retries_and_the_two_loggers` (integration, A32, A34): given a container with an `ISimpleLoggerFactory` that records by category, asserts the first resolve of `IJobStorage` logs `Job tables created` under `Jobs.Storage` and command texts under `Darkraise.Data.DbContext`; with a `UseLogger(other)` in the host's delegate the commands go to `other` instead; with a `BEFORE UPDATE` trigger that raises SQLSTATE 40001 when `nextval` of a sequence in the scope's schema returns 1 (a sequence keeps its value when the statement rolls back, a counter table does not), `UpdateJobAsync` returns true for a store registered with the provider only, and throws the `DatabaseException` for one whose delegate calls `EnableRetryOnFailure(0)`; neither delegate has run before the first resolve (a counter in each); fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<the three names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL, the build error names `UseDatabaseStorage`.

- [ ] **Step 3: Implement**

1. `JobsBuilder`: the internal overload of Contracts, registering the factory as the singleton `IJobStorage` in place of the one `AddJobs` registered, unconditionally, as `UseStorage<TStorage>()` does (`ConfigureFileStorage` registers only when nothing is registered, which would make this a no-op).
2. `UseDatabaseStorage` as spec §3.1: null checks, then `builder.UseStorage(resolver => …)`. Inside the factory: a `DbContextOptionsBuilder<JobStorageContext>`; `EnableRetryOnFailure()`; when the resolver has an `ISimpleLoggerFactory`, `UseLogger` with its logger of category `Darkraise.Data.DbContext`; then the host's delegate; then `configureStorage` on a new options object; then the internal constructor with the `Jobs.Storage` logger and `TimeProvider.System`. Doc comments state when the delegates run, that retries are on and how to turn them off, and the READ COMMITTED requirement.
3. The public constructor's doc comment says it takes no logger and keeps the options as the host built them, retries included.
4. `CountingJob` is a private nested job type of the row class; the rows resolve servers from `ServiceContainer`s and stop them in `finally`.

- [ ] **Step 4: Run test to verify it passes**

Run: the command of Step 2, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Jobs"`; stop the servers.
Expected: PASS on PostgreSQL 14 and 18; the Jobs tests of the framework host pass.

- [ ] **Step 5: Commit**

`git add` the four files, then `git commit -m "feat(jobs): register the database job store"`.

### Task 15: The store's guards

**Files:**
- Test: `tests/Darkraise.Tests/Data/Jobs/JobStoreGuardTests.cs`

**Interfaces:**
- Consumes: the namespace `Darkraise.Jobs.Storage.Database` as Tasks 1 to 14 leave it.
- Produces: nothing a later task consumes.

**Depends on:** Task 14
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Each guard is a function over source texts (read through `CallSiteCensus.RepositoryRoot()`, `bin` and `obj` skipped), tested on the real tree and on a fixture text that breaks the rule, as `ManualClockGuardTests.ForeignClocks` is.

- `…/JobStoreGuardTests.cs::Only_the_database_store_references_the_data_module` (unit, A25): asserts no `*.cs` file under `src/Darkraise/Jobs` outside `Storage/Database` holds `using Darkraise.Data` or `Darkraise.Data.`, and no `*.cs` file under `src/Darkraise/Data` holds `Darkraise.Jobs` (the guard reads source files only, so a README may name either module); a fixture `using Darkraise.Data;` in `Jobs/Server/X.cs` is reported as `Jobs/Server/X.cs`; fails today because the guard is not written.
- `…::The_store_uses_no_raw_sql` (unit, A13): asserts no file under `Storage/Database` holds `FromSql`, `FromSqlRaw`, `SqlQuery`, `SqlQueryRaw`, `ExecuteSqlAsync` or `ExecuteSqlRawAsync`; a fixture line with `ExecuteSqlRawAsync(` is reported; fails today because the guard is not written.
- `…::Only_two_methods_begin_a_transaction` (unit, A31): asserts `BeginTransactionAsync` occurs in exactly `DatabaseJobStorage.Writes.cs` and `DatabaseJobStorage.Purge.cs`, once each, each inside a `CreateExecutionStrategy().ExecuteAsync` call and each passing `IsolationLevel.ReadCommitted`; fails today because the guard is not written.
- `…::Messages_and_log_lines_carry_no_value` (unit, A29): asserts every string literal that follows `throw new <Name>Exception(` or a logger's `.Debug(`, `.Information(`, `.Warning(` or `.Error(` under `Storage/Database` (found with those regular expressions over the source text) is one of the messages of Contracts, and that an interpolated string there holds only a count named `changed`, `replaced` or `lost`; a fixture `$"job {job.Id} failed"` is reported; fails today because the guard is not written.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStoreGuardTests"`
Expected: FAIL, the build error names the first guard function the tests call (write the tests first, against functions that do not exist yet).

- [ ] **Step 3: Implement**

1. Write the four guard functions and their tests. When a guard fails on the real tree, fix the store, not the guard, and name the fix in the commit body.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStoreGuardTests"`
Expected: PASS, 8 tests (four on the tree, four on fixtures).

- [ ] **Step 5: Commit**

`git add tests/Darkraise.Tests/Data/Jobs/JobStoreGuardTests.cs`, then `git commit -m "test(jobs): guard the database store's rules"`.

### Task 16: Documentation

**Files:**
- Create: `src/Darkraise/Jobs/Storage/Database/README.md`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreReadme.cs`
- Create: `tests/Darkraise.Tests/Data/Jobs/JobStoreReadmeTests.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `src/Darkraise/Data/README.md` (one line)
- Modify: `src/Darkraise/Jobs/JobRecord.cs`
- Modify: `src/Darkraise/Jobs/Storage/IJobStorage.cs`
- Modify: `src/Darkraise/Jobs/Server/JobExecutor.cs` (comments only)
- Modify: `CLAUDE.md`
- Modify: `CHANGELOG.md`
- Modify: `docs/dforge/registers/2026-11-28-data-programme.md`

**Interfaces:**
- Consumes: `UseDatabaseStorage` (Task 14).
- Produces: nothing a later task consumes.

**Depends on:** Task 14
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Jobs/JobStoreReadmeTests.cs::The_readme_sample_equals_the_test_body` (unit, A30): given `src/Darkraise/Jobs/Storage/Database/README.md` and the text between `// README:job-store` and `// README:end` in `JobStoreReadme.cs`, asserts the README's first `csharp` block equals that text with its common indentation removed, as the data README's sample tests compare theirs (`rg -l "README:" tests/Darkraise.Tests/Data` names them); fails today because the README does not exist.
- `tests/Darkraise.Data.Testing/Behaviour/Postgres/JobStoreReadme.cs::Jobs_readme_sample_runs` (integration, A30): given the sample (a container with `AddJobs().UseDatabaseStorage(...)`, the fail-fast `EnsureCreatedAsync` on the resolved store before `IJobServer.StartAsync`, one enqueued job), asserts the job reaches `Succeeded`; fails today because the row is not written.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStoreReadmeTests"`
Expected: FAIL, the README file is not found.

- [ ] **Step 3: Implement**

1. The README: the sample, then each statement of spec §3.8 in plain words: READ COMMITTED; retries on by default and what turning them off costs; the fail-fast `EnsureCreatedAsync`; the frozen shape and the hand-run `ALTER TABLE` rule; the default table names equal `Darkraise.Jobs.EFCore`'s, the refusal of that store's tables and no migration from it; clock skew and `AbandonedJobTimeout`; the Jobs server's three hazards (spec §2, §3.7); the statement that removes history rows without a job (`DELETE FROM "JobHistory" h WHERE NOT EXISTS (SELECT 1 FROM "Jobs" j WHERE j."Id" = h."JobId")`, with the prefix and schema note); the public constructor's missing `Jobs.Storage` logger.
2. `src/Darkraise/Data/README.md`: one line pointing to that README by its path, `src/Darkraise/Jobs/Storage/Database/README.md`. The three comments of spec §2 (`JobRecord`'s `ClaimId` and `HeartbeatAt`, `IJobStorage.UpdateJobAsync`'s remarks, `JobExecutor`'s "writing this directory" warning) no longer name the file store as the only store with claims.
3. `CLAUDE.md`: the Jobs entry and the Background Jobs pattern (`UseDatabaseStorage`), the Data entry, the namespace list (`Jobs.Storage.Database`). `CHANGELOG.md`: one `Added` entry. Programme register notes, one command per row, keeping the state the row has (`rg -n "^\| (21|23|26|27|29) " docs/dforge/registers/2026-11-28-data-programme.md` shows it): `bash /root/.claude-alt2/plugins/cache/darkraise/dforge/5.8.1/scripts/register set docs/dforge/registers/2026-11-28-data-programme.md <row> <its state> --note "<the row's note, extended>"`: rows 21, 23 and 26 (run the contract's rows on the provider), 27 (the frozen row shape), 29 (`SKIP LOCKED` as a candidate).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStoreReadmeTests"`, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=Jobs_readme_sample_runs tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`; stop the servers.
Expected: PASS.

- [ ] **Step 5: Commit**

`git add` the changed files (`git add -f` the register), then `git commit -m "docs(jobs): document the database job store"`.

### Task 17: Floors and the NativeAOT run

**Files:**
- Modify: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/ci.yml`
- Modify: `tools/tests/test_workflows.py`
- Modify: `tools/tests/test_data_aot_test_app_acceptance.py`
- Modify: `tools/tests/test_data_ci_services_acceptance.py`
- Modify: `CLAUDE.md` (the suite sizes)

**Interfaces:**
- Consumes: every row Tasks 3 to 16 listed in `BehaviourSuite.All`.
- Produces: nothing a later task consumes.

**Items:** 1
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::test_data_tests_run_only_against_started_servers`**

- `tools/tests/test_workflows.py::test_data_tests_run_only_against_started_servers`, `tools/tests/test_workflows.py::test_linux_runs_the_app_against_the_same_servers`, `tools/tests/test_data_aot_test_app_acceptance.py::test_A9_the_run_step_has_a_timeout_a_results_file_and_the_minimum_of_476` and `tools/tests/test_data_ci_services_acceptance.py::test_A10_the_data_tests_step_runs_the_database_category_and_only_the_two_data_steps_set_the_variables` (unit): given the text of `portable-tests.yml`, each asserts `--minimum-expected-tests <L>` where it asserts `530` today, `L` being `530 + 2 × R` and `R` the number of `Jobs_` rows in `BehaviourSuite.All` (`rg -c "Jobs_" tests/Darkraise.Data.Testing/BehaviourSuite.cs`); fails today because the workflow still says 530. No tools test pins the Windows floor (`rg -n 272 tools/tests` prints nothing, 2026-12-09), so `ci.yml`'s two values, `272 + R`, are checked by reading them in Step 4.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -v 2>&1 | tail -20`
Expected: FAIL in the edited assertions, naming the old floor.

- [ ] **Step 3: Implement**

1. Raise the four `--minimum-expected-tests` values (`portable-tests.yml` twice, `ci.yml` twice) to the numbers of Step 1; the server-less floor of 13 stays.
2. Publish the data test app as Global Constraints says; run it against both servers with `--results "$DATA_AOT/data-aot.trx"`; run the xUnit `Category=Database` tests against the same servers; confirm both report the same total and skipped counts (A27) and that the total is at least the new Linux floor. Publish once more with `-p:DataDrivers=none` and run `python3 tools/data/map_check.py` as the workflow's `Data driver selection` step does.
3. `CLAUDE.md`: the suite sizes it states for the core and data hosts, from this task's run.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`, then `rg -n "minimum-expected-tests" .github/workflows/ci.yml .github/workflows/portable-tests.yml`, then the Integration check of the header; stop the servers and run `dotnet build-server shutdown`.
Expected: the tools tests pass; the two Linux values are `530 + 2 × R` and the two Windows values `272 + R`; the full suite passes as Global Constraints defines a pass; no process of this task is left running.

- [ ] **Step 5: Commit**

`git add` the six files, then `git commit -m "chore(ci): raise the data floors for job rows"`.
