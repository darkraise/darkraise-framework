# Review record: 2026-12-02-data-context-saving

Plan: docs/dforge/plans/2026-12-02-data-context-saving.md
Retained: 2026-12-03

Review depth: full (spec,task-risk:8)
Acceptance QA: complete — 34 pass, 1 fail, 0 flaky, 0 cannot-test, 0 demo
final review lens security — 0 Critical, 0 Important, 2 Minor; fixed 1, rejected 1
final review lens silent-failures — 0 Critical, 0 Important, 4 Minor; fixed 3, rejected 1
final review lens test-quality — 0 Critical, 3 Important, 5 Minor; fixed 6, rejected 2
final review lens code-quality — 0 Critical, 1 Important, 5 Minor; fixed 6, rejected 0; parts lang-csharp=2,type-design=1,docs-comments=3,lang-python=0
Test ratio: 10517 test / 4815 code lines (5e4cf56..8b4e5ef)
Final review: clean (commits 5e4cf56..8b4e5ef)
Final review: clean (commits 8b4e5ef..dbc4d8d)

## Amendments

## A1 — Task 3
Reason: a rebuild after `UseRetryClock` drops the seams, because Step 3.2's builder fields do not hold them.
Cost if wrong: one extra field and one assertion.
### Old
````text
2. The builder keeps provider, logger, sensitive flag and retry settings in fields and assigns `Options = new DbContextOptions<TContext>(…all…)` after every call, `UseProvider` included; each public method has XML documentation naming its EF Core counterpart.
````
### New
````text
2. The builder keeps provider, logger, sensitive flag, retry settings and the two retry-clock seams of `UseRetryClock` in fields and assigns `Options = new DbContextOptions<TContext>(…all…)` after every call, `UseProvider` and `UseRetryClock` included, so no call drops an earlier setting; each public method has XML documentation naming its EF Core counterpart. `Retry_defaults` also asserts that `UseRetryClock(random, delay)` called before `UsePostgres(...)` leaves `Options.RetryRandom` and `Options.RetryDelay` set to those delegates.
````

## A2 — Task 5
Reason: Task 5's tests call `Entry(e)`, but no `Entry` exists before Task 6.
Cost if wrong: the member is written one task earlier.
### Old
````text
- Produces: C5; `DbSet<TEntity>` members `Add`, `AddRange` (both forms), `Update`, `Remove`, `RemoveRange` (both forms), `Attach` returning `EntityEntry<TEntity>` (ranges `void`).
````
### New
````text
- Produces: C5; `DbSet<TEntity>` members `Add`, `AddRange` (both forms), `Update`, `Remove`, `RemoveRange` (both forms), `Attach` returning `EntityEntry<TEntity>` (ranges `void`); `DbContext.Entry<TEntity>(TEntity entity)` returning `EntityEntry<TEntity>` (the `DbSet` annotation and `where TEntity : class`; it calls `StateManager.Entry` with `Set<TEntity>().GetEntityType()` and does not start tracking), which this task's tests call as `Entry(e)`.
````

## A3 — Task 5
Reason: the entities that Tasks 5, 9, 10, 13 and 16 test are missing from `Entities.cs`.
Cost if wrong: three small test classes go unused.
### Old
````text
- `tests/Darkraise.Tests/Data/Saving/Entities.cs`: `Note` (`int Id` generated on add, `string Body`, `DateTime Created` with `HasDefaultValueSql("now()")`), `Tag` (`Guid Id` generated on add, `string Name`), `Pair` (composite key `int A`, `int B`, `string Value`), `Stamp` (`int Id` not generated, `string Label`, `long Version` generated on add or update, declared in that order), `DefaultsOnly` (`int Id` generated on add, `DateTime Created` with `HasDefaultValueSql("now()")`), `Blob` (`int Id` generated on add, `byte[] Data`), `Link` (composite key `int A`, `int B`, no other column); context `SavingContext` with the set properties `Note`, `Tag`, `Pair`, `Stamp`, `DefaultsOnly`, `Blob` and `Link` (singular names, so the tables are `"Note"`, `"Tag"`, … as the golden SQL expects), options from `ScriptedProvider` (Task 7 adds the fake; until then the tests use `UsePostgres("Host=localhost;Username=u;Password=p")`, which opens no connection).
````
### New
````text
- `tests/Darkraise.Tests/Data/Saving/Entities.cs`: `Note` (`int Id` generated on add, `string Body`, `DateTime Created` with `HasDefaultValueSql("now()")`), `Tag` (`Guid Id` generated on add, `string Name`), `Pair` (composite key `int A`, `int B`, `string Value`), `Stamp` (`int Id` not generated, `string Label`, `long Version` generated on add or update, declared in that order), `DefaultsOnly` (`int Id` generated on add, `DateTime Created` with `HasDefaultValueSql("now()")`), `Blob` (`int Id` generated on add, `byte[] Data`), `Link` (composite key `int A`, `int B`, no other column), `Mooded` (`int Id` not generated; `Mood Mood`, an enum with members `Calm = 1` and `Cross = 2` mapped as text through `HasConversion`; `DateTime Plain` with `HasColumnType("timestamp without time zone")`; `DateTime Day` with `HasColumnType("date")`), `Coded` (`string Code` key, not generated, the reference-type key; `string Name`), `Touchy` (`int Id` generated on add; `string Body` whose setter throws `InvalidOperationException` when given `"boom"`); context `SavingContext` with the set properties `Note`, `Tag`, `Pair`, `Stamp`, `DefaultsOnly`, `Blob`, `Link`, `Mooded`, `Coded` and `Touchy` (singular names, so the tables are `"Note"`, `"Tag"`, … as the golden SQL expects), options from `ScriptedProvider` (Task 7 adds the fake; until then the tests use `UsePostgres("Host=localhost;Username=u;Password=p")`, which opens no connection). Later tasks use these entities: `Mooded` for unnamed and out-of-range enum values and `DateTime` Kind checks (Tasks 5, 9, 16), `Coded` for a null reference-type key (Task 5), `Touchy` for a setter that throws while results are applied (Tasks 10, 13).
````

## A4 — Task 8
Reason: Task 9's Kind check re-runs this test; a non-`Utc` `Created` value would then fail it.
Cost if wrong: the test value is only more specific.
### Old
````text
- `…::Generated_and_defaulted_columns` (unit, A3): a `Note` whose `Created` is non-default is written (`("Body", "Created")`, `RETURNING "Id"`); a `Stamp` insert writes `Id` and returns `Version`; a `Stamp` whose `Label` changed sends `UPDATE "Stamp" SET "Label" = $1 WHERE "Id" = $2 RETURNING "Version"`; a `Tag` insert writes its version-7 `Id` and returns nothing.
````
### New
````text
- `…::Generated_and_defaulted_columns` (unit, A3): a `Note` whose `Created` is a non-default `DateTimeKind.Utc` value (its store type is `timestamp with time zone`, so the test stays green once Task 9 adds the Kind check) is written (`("Body", "Created")`, `RETURNING "Id"`); a `Stamp` insert writes `Id` and returns `Version`; a `Stamp` whose `Label` changed sends `UPDATE "Stamp" SET "Label" = $1 WHERE "Id" = $2 RETURNING "Version"`; a `Tag` insert writes its version-7 `Id` and returns nothing.
````

## A5 — Task 12
Reason: "neither `BEGIN`" contradicts C7, which records the user's `BEGIN` at the head of the first save's round trip, and an exact list would break under Task 13's savepoints.
Cost if wrong: the test is slightly looser than an exact sequence.
### Old
````text
- `tests/Darkraise.Tests/Data/Saving/TransactionTests.cs::Saves_join_the_user_transaction` (unit, A8, A16): after `BeginTransactionAsync(IsolationLevel.Serializable)`, two saves send neither `BEGIN` nor `COMMIT` of their own and run on one rented connection (`Rented == 1`); `CommitAsync` sends `COMMIT` and returns the connection; `CurrentTransaction` is the transaction until then, null after; fails today because `Database` does not exist.
````
### New
````text
- `tests/Darkraise.Tests/Data/Saving/TransactionTests.cs::Saves_join_the_user_transaction` (unit, A8, A16): after `BeginTransactionAsync(IsolationLevel.Serializable)`, two saves (each of two statements) run on one rented connection (`Rented == 1`); across all of `Sent`, exactly one statement starts with `BEGIN`: the user transaction's, first in the first save's round trip, as C7 records it. No statement is `COMMIT` or `ROLLBACK` before `CommitAsync`. The test asserts only these counts and positions, not whole round-trip lists, so Task 13's savepoint prefix leaves it green. `CommitAsync` sends `COMMIT` and returns the connection; `CurrentTransaction` is the transaction until then, null after; fails today because `Database` does not exist.
````

## A6 — Task 20
Reason: a C# region cannot hold type declarations and statements together, and options with retries make the sample's transaction throw.
Cost if wrong: the README sample gains one wrapper method and a `return` line.
### Old
````text
- `ReadmeSaving.cs::Saving_sample` (integration, A29): the sample of spec §3.1 (insert, find, update, transaction with remove and commit) against a `SchemaScope`, asserting `written == 1`, the found instance is the added one, and the row is gone after the commit.
````
### New
````text
- `ReadmeSaving.cs::Saving_sample` (integration, A29): the sample of spec §3.1 (insert, find, update, transaction with remove and commit) against a `SchemaScope`, asserting `written == 1`, the found instance is the added one, and the row is gone after the commit. The `// README:saving` region follows `tests/Darkraise.Data.Testing/Model/ReadmeModel.cs`: it declares `Note` and `AppDb`; a method `Register(IServiceRegistry registry, string connectionString)` holds the `AddDbContext` line and is never called by the row; a method `SampleAsync(DbContextOptions<AppDb> options, CancellationToken cancellation)` holds the remaining statements of §3.1 and ends with `return (written, note, found);`. The row passes `scope.Options<AppDb>()`, which enables no retry, so the sample's `BeginTransactionAsync` is allowed (with `EnableRetryOnFailure` it throws outside `ExecuteAsync`, spec §3.9).
````

## A7 — Task 2
Reason: a missing type is a build error, so the stated `NotImplementedException` is never observed.
Cost if wrong: only the expectation text changes.
### Old
````text
Expected: FAIL — `NotImplementedException` from `Generate`; `StatementCache` not found.
````
### New
````text
Expected: FAIL — build errors (`StatementCache`, `StatementForm` and `DbContext.GetStatements` not found); no test runs until they exist.
````

## A8 — Task 5
Reason: "contains no `1`" is fragile in both directions; the reference-type key case needs a named entity.
Cost if wrong: only one test value changes.
### Old
````text
- `…::Identity_conflicts_throw` (unit, A6): tracking a second `Stamp` with key 1 throws `InvalidOperationException` naming `Stamp` and `Id`, the message contains no `1` key value, both entries unchanged; a `Pair` composite conflict names `A, B`; a reference-type key holding null throws the same way.
````
### New
````text
- `…::Identity_conflicts_throw` (unit, A6): with a `Stamp` of key 4711 tracked, tracking a second `Stamp` instance with key 4711 throws `InvalidOperationException` naming `Stamp` and `Id`, the message does not contain `4711`, both entries unchanged; a `Pair` composite conflict names `A, B`; tracking a `Coded` whose `Code` is null throws the same way, naming `Coded` and `Code`, and tracks nothing.
````

## A9 — Task 6
Reason: Step 3.3's new types are missing from Produces, and `Entry<TEntity>` moves to Task 5 (A2).
Cost if wrong: only documentation changes.
### Old
````text
- Produces: `DbContext` members `Add<TEntity>`, `Update<TEntity>`, `Remove<TEntity>`, `Attach<TEntity>`, `Entry<TEntity>`, `AddRange(params object[])`, `AddRange(IEnumerable<object>)`, `RemoveRange(params object[])`, `RemoveRange(IEnumerable<object>)`; `StateManager.DetectChanges` and `PrepareAddedKeys` bodies.
````
### New
````text
- Produces: `DbContext` members `Add<TEntity>`, `Update<TEntity>`, `Remove<TEntity>`, `Attach<TEntity>`, `AddRange(params object[])`, `AddRange(IEnumerable<object>)`, `RemoveRange(params object[])`, `RemoveRange(IEnumerable<object>)` (`Entry<TEntity>` comes from Task 5); `StateManager.DetectChanges` and `PrepareAddedKeys` bodies; internal `IEntityTypeVisitor` and `RuntimeEntityType.Accept(IEntityTypeVisitor)` (`Darkraise.Data.Metadata`), and internal `EntityTracker` and `EntityTracker<TEntity>` (`Darkraise.Data.ChangeTracking`), as Step 3.3 describes.
````

## A10 — Task 7
Reason: two files the task creates are missing from Files.
Cost if wrong: two list lines are redundant.
### Old
````text
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/Errors.cs`
````
### New
````text
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/Errors.cs`
- Create: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedCommand.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedSourceTests.cs`
````

## A11 — Task 8
Reason: a one-entity save is always alone, so the 9 MiB clause asserts nothing; A6's `FindAsync` clause has no test.
Cost if wrong: two small unit cases.
### Old
````text
- `…::Large_saves_split_into_batches` (unit, A8): 1,001 inserts send two batches before `COMMIT` (`RoundTrips == 3`); 20 `Blob` entities of a 1 MiB `byte[]` each send at least 3 batches (8 MiB bound) in one transaction; one entity of a 9 MiB `byte[]` is sent alone.
````
### New
````text
- `…::Large_saves_split_into_batches` (unit, A8): 1,001 inserts send two batches before `COMMIT` (`RoundTrips == 3`); 20 `Blob` entities of a 1 MiB `byte[]` each send at least 3 batches (8 MiB bound) in one transaction; a save of a small `Blob`, a 9 MiB `Blob` and another small `Blob`, tracked in that order, sends the 9 MiB insert as the only statement of its batch (spec §3.6: a single statement larger than the budget is sent alone), all in one transaction.
- `…::Key_set_after_add_is_found` (unit, A6): a `Note` added with `Id == 0` and then given `Id = 9` is saved by `INSERT INTO "Note" ("Id", "Body") VALUES ($1, $2) RETURNING "Created"`, and afterwards `FindAsync(9)` returns that instance with no further round trip.
````

## A12 — Task 9
Reason: spec §3.6's failed-clean-up rule is implemented in Step 3.2 but not tested.
Cost if wrong: one extra scripted case.
### Old
````text
- `tests/Darkraise.Tests/Data/Saving/FailedSaveTests.cs::Zero_rows_is_a_concurrency_failure` (unit, A10): a save of an insert and an update whose update reports 0 rows throws `DbUpdateConcurrencyException` whose `Entries` is the update's entry, a `ROLLBACK` is sent, and no `COMMIT`; the same for a delete; an insert reporting 0 rows (trigger) throws `DbUpdateConcurrencyException` for the insert's entry (A35's unit half).
````
### New
````text
- `tests/Darkraise.Tests/Data/Saving/FailedSaveTests.cs::Zero_rows_is_a_concurrency_failure` (unit, A10): a save of an insert and an update whose update reports 0 rows throws `DbUpdateConcurrencyException` whose `Entries` is the update's entry, a `ROLLBACK` is sent, and no `COMMIT`; the same for a delete; an insert reporting 0 rows (trigger) throws `DbUpdateConcurrencyException` for the insert's entry (A35's unit half); when the scripted `ROLLBACK` itself fails with `Errors.Broken(...)`, the save still throws the zero-row `DbUpdateConcurrencyException`, not the rollback's exception (spec §3.6).
````

## A13 — Task 10
Reason: the `FindAsync` timeout rule of spec §3.7 is implemented in Step 3.2 but not tested.
Cost if wrong: one extra case.
### Old
````text
- `…::Find_corrects_a_broken_connection` (unit, A13): `FindAsync` whose step is `Errors.Broken` throws a `DatabaseConnectionException` (not `DbUpdateException`) with `IsTransient` true, `OutcomeUnknown` false and the driver's exception as inner; a `Errors.Transient` failure is rethrown unchanged (same instance).
````
### New
````text
- `…::Find_corrects_a_broken_connection` (unit, A13): `FindAsync` whose step is `Errors.Broken` throws a `DatabaseConnectionException` (not `DbUpdateException`) with `IsTransient` true, `OutcomeUnknown` false and the driver's exception as inner; a `Errors.Transient` failure is rethrown unchanged (same instance); a driver `DatabaseTimeoutException` with `OutcomeUnknown` true (built in the test through its internal constructor) becomes a new `DatabaseTimeoutException` with `OutcomeUnknown` false, the driver's `IsTransient`, and the driver's exception as inner.
````

## A14 — Task 11
Reason: the blanket expected FAIL hides the driver check that Step 3's route rests on.
Cost if wrong: only the expectation text changes.
### Old
````text
Expected: FAIL.
````
### New
````text
Expected: FAIL for `Saving.CancellationTests`; `ReadAfterCancelTests.Read_continues_after_a_bare_cancel` PASSES already, because it checks the existing reader. If it fails, stop: Step 3's save-side route rests on it. Record the result in the plan's Assumptions and ask the owner.
````

## A15 — Task 14
Reason: spec §3.4's `Dispose()` failure warning is implemented in Step 3.2 but not tested.
Cost if wrong: one extra case.
### Old
````text
- `…::Disposal_with_an_open_transaction` (unit, A18): `DisposeAsync` sends `ROLLBACK` and returns the connection; `Dispose()` returns before the scripted rollback completes (the fake's rollback step blocks until released) and the connection reaches the pool afterwards; disposal twice is a no-op.
````
### New
````text
- `…::Disposal_with_an_open_transaction` (unit, A18): `DisposeAsync` sends `ROLLBACK` and returns the connection; `Dispose()` returns before the scripted rollback completes (the fake's rollback step blocks until released) and the connection reaches the pool afterwards; disposal twice is a no-op; with a capturing `ISimpleLogger` set through `UseLogger`, a `Dispose()` whose background rollback fails (`Fail(Errors.Broken(...))`) throws nothing and logs exactly one `Warning` (spec §3.4).
````

## A16 — Task 16
Reason: `LogTextTests.cs` imports the old namespace and stops compiling after the move, and Step 5 does not stage it.
Cost if wrong: one using line is changed and staged.
### Old
````text
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving
````
### New
````text
# Step 3.1's move: tests/Darkraise.Tests/Data/Drivers/Postgres/LogTextTests.cs gains `using Darkraise.Data.Drivers;` and drops `using Darkraise.Data.Drivers.Postgres;` if nothing else in it needs it
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving tests/Darkraise.Tests/Data/Drivers/Postgres/LogTextTests.cs
````

## A17 — Task 1
Reason: Task 1 now changes the PostgreSQL init script and its tools test.
Cost if wrong: the session would edit files outside the task's list.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Sql/PostgresCastTests.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Sql/PostgresCastTests.cs`
- Modify: `tools/data/postgres/darkraise-roles.sql` (installs `citext`)
- Modify: `tools/tests/test_data_servers.py` (pins that line)
````

## A18 — Task 1
Reason: the cast row must not run `CREATE EXTENSION`; it relies on the provisioned extension.
Cost if wrong: the isolation guard keeps failing.
### Old
````text
- `tests/Darkraise.Data.Testing/Behaviour/Postgres/CastRule.cs::Every_kind_round_trips_under_its_store_types` (integration, postgres-14 and postgres-18): in a fresh `drt_cast_<16 hex>` schema (created and dropped with `CASCADE` by the test itself; Task 18 generalises it), after `CREATE EXTENSION IF NOT EXISTS citext SCHEMA public`, for every `ScalarKind` creates one table per store type in this list — the kind's `PostgresStoreTypeMapping` default, each alias of it from C2, and for String `jsonb` (value `{"a":1}`), `citext`, `character varying(50)`, a domain `drt_text_domain` over `text`; for Int32 and Decimal `numeric(12,2)`; for DateTime `date` (value Kind `Unspecified`, midnight) — inserts one row with `INSERT … VALUES ($1<ParameterCast>)` written through the driver's `ParameterWriter`, reads it back with `SELECT <SelectColumn> …` through the matching `RowReader` getter, and asserts the read value equals the written one (jsonb compared after `jsonb` normalisation: the test writes `{"a": 1}` and expects `{"a": 1}`); fails today because the dialect does not exist.
````
### New
````text
- `tests/Darkraise.Data.Testing/Behaviour/Postgres/CastRule.cs::Every_kind_round_trips_under_its_store_types` (integration, postgres-14 and postgres-18): in a fresh `drt_cast_<16 hex>` schema (created and dropped with `CASCADE` by the test itself; Task 18 generalises it), with `citext` already installed in `public` by the server's init script (the test runs no `CREATE EXTENSION`; every table, domain and type it creates is qualified with its `drt_` schema, as `BehaviourIsolationTests` requires), for every `ScalarKind` creates one table per store type in this list — the kind's `PostgresStoreTypeMapping` default, each alias of it from C2, and for String `jsonb` (value `{"a":1}`), `citext`, `character varying(50)`, a domain `drt_text_domain` over `text`; for Int32 and Decimal `numeric(12,2)`; for DateTime `date` (value Kind `Unspecified`, midnight) — inserts one row with `INSERT … VALUES ($1<ParameterCast>)` written through the driver's `ParameterWriter`, reads it back with `SELECT <SelectColumn> …` through the matching `RowReader` getter, and asserts the read value equals the written one (jsonb compared after `jsonb` normalisation: the test writes `{"a": 1}` and expects `{"a": 1}`); fails today because the dialect does not exist.
````

## A19 — Task 1
Reason: the implementation steps must include the provisioning change and its pin.
Cost if wrong: the citext row fails on freshly started servers.
### Old
````text
5. `CastRule.cs` as above, listed in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES` for provider `postgres`.
````
### New
````text
5. `CastRule.cs` as above, listed in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES` for provider `postgres`. Append `CREATE EXTENSION IF NOT EXISTS citext SCHEMA public;` as the last line of `tools/data/postgres/darkraise-roles.sql` and extend its header comment to say it also installs the extension the behaviour tests' citext rows use; add `self.assertIn("CREATE EXTENSION IF NOT EXISTS citext SCHEMA public;", script)` to `test_the_roles_script_creates_the_announced_roles` in `tools/tests/test_data_servers.py`. Do not add a second init file: `test_postgres_gets_certificates_and_files_before_start` pins the copy calls. Do not change `BehaviourIsolationTests`.
````

## A20 — Task 1
Reason: servers started before the script change lack the provisioning, and the tools test must run.
Cost if wrong: the row passes only because an earlier manual `CREATE EXTENSION` left citext behind, which hides a broken init script.
### Old
````text
Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PostgresCastTests"`, then with the servers up: `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=Every_kind_round_trips_under_its_store_types systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
````
### New
````text
Run: `timeout 600 python3 -m unittest discover -s tools/tests -p test_data_servers.py`, then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data"` (includes `BehaviourIsolationTests`), then `python3 tools/data/servers.py down` followed by `python3 tools/data/servers.py up postgres-14 postgres-18` (fresh servers, so citext comes from the init script alone), and with them up: `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=Every_kind_round_trips_under_its_store_types systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
````

## A21 — Task 1
Reason: the commit must carry the init script and its test.
Cost if wrong: the provisioning change stays uncommitted and CI servers lack citext.
### Old
````text
git add src/Darkraise/Data/Sql src/Darkraise/Data/Providers tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Sql
````
### New
````text
git add src/Darkraise/Data/Sql src/Darkraise/Data/Providers tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Sql tools/data/postgres/darkraise-roles.sql tools/tests/test_data_servers.py
````

## A22 — Header
Reason: C14 must not create a database-level object from a behaviour test; the servers are provisioned with citext instead.
Cost if wrong: Task 18 would reintroduce the statement the isolation guard convicts.
### Old
````text
- **C14 Schema scope** (`tests/Darkraise.Data.Testing/Behaviour/Postgres/SchemaScope.cs`, `#if DATA_DRIVER_POSTGRES`): `sealed class SchemaScope : IAsyncDisposable` with `static Task<SchemaScope> CreateAsync(DatabaseServer server, CancellationToken)`, `string Schema` (`drt_` + 16 lower-case hex digits), `PostgresSource Source` (its own source, `Search Path` = `<schema>, public`; `CreateAsync` runs `CREATE EXTENSION IF NOT EXISTS citext SCHEMA public` first), `DbContextOptions<TContext> Options<TContext>() where TContext : DbContext` (`UsePostgres(Source)`), `Task ExecuteAsync(string sql, CancellationToken)` (DDL helper); `DisposeAsync` disposes the source, then drops the schema with `CASCADE` on a separate connection.
````
### New
````text
- **C14 Schema scope** (`tests/Darkraise.Data.Testing/Behaviour/Postgres/SchemaScope.cs`, `#if DATA_DRIVER_POSTGRES`): `sealed class SchemaScope : IAsyncDisposable` with `static Task<SchemaScope> CreateAsync(DatabaseServer server, CancellationToken)`, `string Schema` (`drt_` + 16 lower-case hex digits), `PostgresSource Source` (its own source, `Search Path` = `<schema>, public`; `citext` is already in `public`, installed by `tools/data/postgres/darkraise-roles.sql` when the server starts, so no behaviour test creates an extension: `BehaviourIsolationTests` forbids it), `DbContextOptions<TContext> Options<TContext>() where TContext : DbContext` (`UsePostgres(Source)`), `Task ExecuteAsync(string sql, CancellationToken)` (DDL helper); `DisposeAsync` disposes the source, then drops the schema with `CASCADE` on a separate connection.
````

## A23 — Header
Reason: the citext assumption has been verified, and the extension's installation point moves to server provisioning.
Cost if wrong: a reader would believe the tests install citext themselves.
### Old
````text
- The server images (`tools/data/compose.yml`, official PostgreSQL 14 and 18) ship the `citext` contrib extension: unverified — Task 1 verifies it with `CREATE EXTENSION IF NOT EXISTS citext SCHEMA public` on each server before its row. Test schemas search `<schema>, public` so the extension's type resolves while tables are created in the test schema, and `DROP SCHEMA … CASCADE` never drops the extension.
````
### New
````text
- The server images (`tools/data/compose.yml`, official PostgreSQL 14 and 18) ship the `citext` contrib extension: verified 2026-12-03 on postgres-14 and postgres-18 (`CREATE EXTENSION IF NOT EXISTS citext SCHEMA public` as the announced user). The extension is installed when the server is provisioned, by the last line of `tools/data/postgres/darkraise-roles.sql` (run by the image's init on every `servers.py up`, the data directory being tmpfs), never by a behaviour test: `BehaviourIsolationTests` forbids `CREATE EXTENSION` in `Behaviour/Postgres`. Servers not started by `tools/data/servers.py` need citext in `public`, or the citext rows fail with `type "citext" does not exist`. Test schemas search `<schema>, public` so the extension's type resolves while tables are created in the test schema, and `DROP SCHEMA … CASCADE` never drops the extension.
````
