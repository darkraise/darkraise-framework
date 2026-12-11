# Review record: 2026-12-09-data-job-storage

Plan: docs/dforge/plans/2026-12-09-data-job-storage.md
Retained: 2026-12-09

Review depth: full (spec,task-risk:9)
Acceptance QA: complete — 35 pass, 0 fail, 0 flaky, 2 cannot-test, 0 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens test-quality — 0 Critical, 3 Important, 0 Minor; fixed 3, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-csharp=0,lang-python=0,type-design=0,docs-comments=0
Test ratio: 9069 test / 1929 code lines (f390785..ac0590b)
Final review: clean (commits f390785..ac0590b)

## Amendments

## A1 — Task 7
Reason: `JobStoreScope.cs` names `SchemaScope`, which exists only under `DATA_DRIVER_POSTGRES`, and `SchemaScope.Options` cannot take the command logger.
Cost if wrong: a harmless `#if` around one test-support file.
### Old
````text
1. `JobStoreScope` and `ContractClock` as Contracts "Test support" states: the scope builds its options from `SchemaScope.Options<JobStorageContext>()` with a logger that records each command text, builds the store with the internal constructor (its clock, a recording `Jobs.Storage` logger) and leaves `Schema` null unless `configure` sets it.
````
### New
````text
1. `JobStoreScope` and `ContractClock` as Contracts "Test support" states, the whole file inside `#if DATA_DRIVER_POSTGRES` as `SchemaScope.cs` is (it names `SchemaScope` and `UsePostgres`, and the `-p:DataDrivers=none` publish of Task 17 must still compile): the scope builds its options as `SchemaScope.Options<JobStorageContext>()` does but with a logger, `new DbContextOptionsBuilder<JobStorageContext>().UsePostgres(schema.Source).UseLogger(<a logger that records each command text>).Options` (`SchemaScope.Options` returns built options and takes no logger), builds the store with the internal constructor (its clock, a recording `Jobs.Storage` logger) and leaves `Schema` null unless `configure` sets it.
````

## A2 — Task 8
Reason: spec §3.7's replaced-characters log line is missing for the history `Reason`, the third cleaned text.
Cost if wrong: one Debug line and one assertion are removed.
### Old
````text
2. `AddHistoryEntryAsync` is one insert; `GetJobHistoryAsync` orders by `Id`.
````
### New
````text
2. `AddHistoryEntryAsync` is one insert, logging the replaced-characters line of Contracts when the count is above zero, as `CreateJobAsync` does (`Jobs_history_is_returned_in_insertion_order` also asserts that `StoreLog` holds `Replaced 1 characters that PostgreSQL text cannot store` at Debug); `GetJobHistoryAsync` orders by `Id`.
````

## A3 — Task 14
Reason: the test expects table creation at the first resolve, against spec §3.1, A17 and Task 7's first-operation gate, and never sets `AutoCreateTables`.
Cost if wrong: none; the new wording is what A17 and A32 state.
### Old
````text
- `…::Jobs_registration_wires_retries_and_the_two_loggers` (integration, A32, A34): given a container with an `ISimpleLoggerFactory` that records by category, asserts the first resolve of `IJobStorage` logs `Job tables created` under `Jobs.Storage` and command texts under `Darkraise.Data.DbContext`; with a `UseLogger(other)` in the host's delegate the commands go to `other` instead; with a `BEFORE UPDATE` trigger that raises SQLSTATE 40001 when `nextval` of a sequence in the scope's schema returns 1 (a sequence keeps its value when the statement rolls back, a counter table does not), `UpdateJobAsync` returns true for a store registered with the provider only, and throws the `DatabaseException` for one whose delegate calls `EnableRetryOnFailure(0)`; neither delegate has run before the first resolve (a counter in each); fails today for the same reason.
````
### New
````text
- `…::Jobs_registration_wires_retries_and_the_two_loggers` (integration, A17, A32, A34): given a container with an `ISimpleLoggerFactory` that records by category and a store registered with `s => s.AutoCreateTables = true`, asserts that resolving `IJobStorage` records no command text and leaves the scope's schema without tables, and that the first operation on the resolved store (`GetJobAsync`) then logs `Job tables created` under `Jobs.Storage` and command texts under `Darkraise.Data.DbContext`; with a `UseLogger(other)` in the host's delegate the commands go to `other` instead; with a `BEFORE UPDATE` trigger that raises SQLSTATE 40001 when `nextval` of a sequence in the scope's schema returns 1 (a sequence keeps its value when the statement rolls back, a counter table does not), `UpdateJobAsync` returns true for a store registered with the provider only, and throws the `DatabaseException` for one whose delegate calls `EnableRetryOnFailure(0)`; neither delegate has run before the first resolve (a counter in each); fails today for the same reason.
````

## A4 — Task 14
Reason: the step edits `DatabaseJobStorage.cs`, which Task 14 neither lists nor stages, and omits the midway-stop sentence spec §3.7 requires of the comment.
Cost if wrong: the step is a no-op when Task 7 already wrote the full comment.
### Old
````text
3. The public constructor's doc comment says it takes no logger and keeps the options as the host built them, retries included.
````
### New
````text
3. The public constructor's doc comment, in `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.cs` (a fifth file this task modifies: stage it in Step 5 with the four listed), says it takes no logger and keeps the options as the host built them, retries included, and that a batch that stops midway then shows only as the failed command its context logs, and only when the host set `UseLogger` on the options (spec §3.7).
````

## A5 — Task 15
Reason: two guards read every file under `Storage/Database`, where Task 16 adds a README that holds SQL and may name the raw SQL members; the count of eight tests had four names.
Cost if wrong: none; the scoping changes nothing when the README names no such member.
### Old
````text
Each guard is a function over source texts (read through `CallSiteCensus.RepositoryRoot()`, `bin` and `obj` skipped), tested on the real tree and on a fixture text that breaks the rule, as `ManualClockGuardTests.ForeignClocks` is.
````
### New
````text
Each guard is a function over the texts of `*.cs` files only (read through `CallSiteCensus.RepositoryRoot()`, `bin` and `obj` skipped; a `README.md` is never read, so Task 16's README in `Storage/Database` may hold SQL and name the raw SQL members), tested on the real tree and on a fixture text that breaks the rule, as `ManualClockGuardTests.ForeignClocks` is: two tests per guard, eight in all, the fixture test named after its guard with the suffix `_on_a_fixture`.
````

## A6 — Task 10
Reason: a trigger that returns `NULL` makes the claim lose with or without the `RetryCount` condition, so the test cannot fail for the fault A36 names.
Cost if wrong: one more connection and a bounded `pg_stat_activity` poll, the mechanism Tasks 9, 11 and 12 already use.
### Old
````text
- `…::Jobs_a_job_requeued_for_a_retry_is_not_claimed_from_a_stale_read` (integration, A36): given one enqueued job, a `BEFORE UPDATE` trigger function that on its first call only (a counter table in the scope's schema) rewrites the row as a retry would leave it (`RetryCount` 1, a `LastError`, `State` `Enqueued`) and returns `NULL`, asserts the first claim changes no row and the job `FetchNextJobAsync` finally returns carries `RetryCount` 1 and that `LastError`; fails today for the same reason.
````
### New
````text
- `…::Jobs_a_job_requeued_for_a_retry_is_not_claimed_from_a_stale_read` (integration, A36): given one enqueued job with `RetryCount` 0, no trigger, a second connection of the scope's source holding `SELECT … FOR UPDATE` on its row, and `FetchNextJobAsync` started while the lock is held (awaited through `pg_stat_activity` showing the claim's `UPDATE` waiting), the second connection then writing the row as a retry leaves it (`RetryCount` 1, a `LastError`, `State` `Enqueued`) and committing, asserts `CommandTexts` holds two claim updates (the first changed no row only because its `RetryCount` condition no longer held) and that the job the call returns carries `RetryCount` 1 and that `LastError`, on the record and in the row; fails today for the same reason.
````

## A7 — Header
Reason: the `RowMapping.ToRow` signatures omit the `out int replaced` the same line requires, and three tasks consume it.
Cost if wrong: one signature and its call sites change.
### Old
````text
- **`StoreValues`** (internal static class, Task 6): `DateTime ToStored(DateTime value)` (UTC instant truncated to the microsecond, `Kind` `Utc`; `Local` converted, `Unspecified` taken as UTC), `DateTime? ToStored(DateTime? value)`, `string? Clean(string? text, ref int replaced)` (U+0000 and each lone surrogate become U+FFFD). **`RowMapping`** (internal static class, Task 6): `JobRow ToRow(JobRecord)`, `JobRecord ToRecord(JobRow)`, `RecurringJobRow ToRow(RecurringJobRecord)`, `RecurringJobRecord ToRecord(RecurringJobRow)`, `JobHistoryRow ToRow(string jobId, JobHistoryEntry)`, `JobHistoryEntry ToRecord(JobHistoryRow)`; `ToRow` applies `ToStored` to every time and `Clean` to `LastError`, `LastErrorStackTrace` and `Reason`, and returns the count replaced through an `out int replaced`.
````
### New
````text
- **`StoreValues`** (internal static class, Task 6): `DateTime ToStored(DateTime value)` (UTC instant truncated to the microsecond, `Kind` `Utc`; `Local` converted, `Unspecified` taken as UTC), `DateTime? ToStored(DateTime? value)`, `string? Clean(string? text, ref int replaced)` (U+0000 and each lone surrogate become U+FFFD). **`RowMapping`** (internal static class, Task 6): `JobRow ToRow(JobRecord record, out int replaced)`, `JobRecord ToRecord(JobRow)`, `RecurringJobRow ToRow(RecurringJobRecord record)`, `RecurringJobRecord ToRecord(RecurringJobRow)`, `JobHistoryRow ToRow(string jobId, JobHistoryEntry entry, out int replaced)`, `JobHistoryEntry ToRecord(JobHistoryRow)`; every `ToRow` applies `ToStored` to every time; the job overload applies `Clean` to `LastError` and `LastErrorStackTrace` and the history overload to `Reason`, each returning the count replaced through its `out int replaced`; the recurring overload cleans nothing and has no such parameter.
````

## A8 — Task 4
Reason: Task 1's `.editorconfig` made `Jobs/Storage/Database` a module folder of the AOT guard, three tests fail on it (one under `Darkraise.Tests.Data`, which this task's Step 4 runs), and no task carries the fix.
Cost if wrong: two allow-list lines are reverted and a server-less check is added to `darkraise-aot` instead; nothing else depends on the entry.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Model/ModelVariantTests.cs`

**Interfaces:**
- Consumes: nothing from this plan.
- Produces: Contracts "`DbContext.ModelVariant`".

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Model/ModelVariantTests.cs`
- Modify: `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs` (Step 0 only: one allow-list entry)
- Modify: `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs` (Step 0 only: the same entry in `a12_the_real_folders_are_covered`)

**Interfaces:**
- Consumes: nothing from this plan.
- Produces: Contracts "`DbContext.ModelVariant`".

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 0: Allow-list the job store's folder in the AOT module guard**

Ruled on 2026-12-09 (blocked-plan item `integration-3-module-guard`): Task 1's `.editorconfig` makes `Jobs/Storage/Database` a module folder of `ModuleGuard`, so `ModuleGuardTests.Every_module_folder_has_a_check`, `AotMatrixAcceptanceTests.a12_the_real_folders_are_covered` and `DataPostgresDriverAcceptance.a22_the_guard_tests_pass_over_the_driver_and_the_core_build_adds_no_warning` fail with `Jobs/Storage/Database: no check covers this folder`. The folder is covered natively by the data module's own app (`darkraise-data-tests`), as `Data` is, so it takes an allow-list entry and no check is added to `tests/Darkraise.AotTests`. These two edits are the only ones this plan makes to another programme's tests; the Global Constraint stands for everything else.

1. `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs`: in the `Allowlist` dictionary, after the line `["Data"] = "the data module's own app",`, add the line `["Jobs/Storage/Database"] = "the data module's own app",`.
2. `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs`: in `a12_the_real_folders_are_covered`, add `["Jobs/Storage/Database"] = "the data module's own app"` as a third entry of the `allowlist` initializer, after the `["Data"]` entry.
3. Change nothing else in either file, and nothing in `ModuleGuard.cs`, `core-aot.acceptance.cs`, `tests/Darkraise.AotTests` or the workflows. Run `csharpier format` on the two files.
4. Run: `tools/test.sh --project core "FullyQualifiedName~ModuleGuardTests|FullyQualifiedName~a12_the_real_folders_are_covered|FullyQualifiedName~a22_the_guard_tests_pass_over_the_driver"`. Expected: PASS, with no line `Jobs/Storage/Database: no check covers this folder` (the Git programme's own `A12` is another test and is not in this filter). A failure that names another folder or a warning is reported, not fixed here.
5. `git add` the two files, then `git commit -m "test(aot): allow-list the job store's folder"`, the body saying that the folder's native coverage is `darkraise-data-tests` and naming this ruling.

- [ ] **Step 1: Write the failing test**
````
