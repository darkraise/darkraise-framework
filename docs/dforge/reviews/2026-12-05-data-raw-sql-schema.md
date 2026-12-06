# Review record: 2026-12-05-data-raw-sql-schema

Plan: docs/dforge/plans/2026-12-05-data-raw-sql-schema.md
Retained: 2026-12-06

Review depth: full (spec,task-risk:2)
Acceptance QA: complete — 33 pass, 0 fail, 0 flaky, 0 cannot-test, 0 demo (mutation check cannot-test on the 10 neg statements: owner rule; tests 715daed15)
final review lens security — 0 Critical, 0 Important, 1 Minor; fixed 1, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 2 Minor; fixed 1, rejected 1
final review lens test-quality — 0 Critical, 5 Important, 3 Minor; fixed 4, rejected 4
final review lens code-quality — 0 Critical, 0 Important, 6 Minor; fixed 5, rejected 1; parts lang-csharp=1,lang-python=0,type-design=2,docs-comments=3
Test ratio: 7761 test / 2659 code lines (ed14321..624d58b)
Final review: clean (commits ed143217f..624d58bdf, 0 parked)
Final review: clean (commits ed143217f..7313ca27b, 0 parked)

## Amendments

## A1 — Task 2
Reason: making `ExecuteScriptAsync` abstract breaks four unlisted subclasses, two of which must forward the call faithfully.
Cost if wrong: one wider Files line; otherwise a logging or transaction stub ships untested.
### Old
````text
- Modify: `src/Darkraise/Data/Drivers/DatabaseConnection.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`, `src/Darkraise/Data/Drivers/Pooling/ConnectionPool.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs` (`RecordsFrom` becomes `internal`)
````
### New
````text
- Modify: `src/Darkraise/Data/Drivers/DatabaseConnection.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`, `src/Darkraise/Data/Drivers/Pooling/ConnectionPool.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs` (`RecordsFrom` becomes `internal`)
- Modify (each overrides `ExecuteScriptAsync`, none throws): `src/Darkraise/Data/Drivers/Postgres/PostgresLease.cs` (forwards to the leased connection); `src/Darkraise/Data/ContextConnection.cs` (`TransactionConnection` forwards to the transaction's connection); `src/Darkraise/Data/ContextLog.cs` (`LoggingConnection` forwards to its inner connection and logs the script as one command with no parameters, exactly as it logs an ordinary command, failures included); `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedConnection.cs` (consumes the next script step as an executed command, records the text as it records any command, and returns the step's rows-affected count or raises its failure; consumed by Task 15)
````

## A2 — Task 11
Reason: the tests use K19's `TitleYear` and `BookStat` from Task 3, which is not a transitive dependency.
Cost if wrong: none while execution stays sequential.
### Old
````text
**Depends on:** Task 6, Task 10
````
### New
````text
**Depends on:** Task 3, Task 6, Task 10
````

## A3 — Task 21
Reason: K19's raw half exists from Task 3; the text still describes it as missing and as something to create.
Cost if wrong: a session rewrites `RawModel.cs` that Tasks 4 and 11 already pinned.
### Old
````text
Fail today because the rows are not listed and the model does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the behaviour rows with `DARKRAISE_DATA_TESTS=` the names above.
Expected: FAIL (compile errors until K19 exists).

- [ ] **Step 3: Implement**

1. K19's raw half; the view and `citext` (`CREATE EXTENSION IF NOT EXISTS citext` where available; the row skips with a reason when the extension is missing) are created by the row's setup in the scope schema.
````
### New
````text
Fail today because the rows are not listed in `BehaviourSuite.All` (K19's raw half exists from Task 3 and is used unchanged).

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `BehaviourRegistration`, then the behaviour rows with `DARKRAISE_DATA_TESTS=` the names above.
Expected: FAIL (`BehaviourRegistration` reports the new methods as not listed).

- [ ] **Step 3: Implement**

1. Use K19's raw half from Task 3 without changing `RawModel.cs`; the view and `citext` (`CREATE EXTENSION IF NOT EXISTS citext` where available; the row skips with a reason when the extension is missing) are created by the row's setup in the scope schema.
````

## A4 — Task 5
Reason: `IndexBuilder` has `HasDatabaseName`, not `HasName`; `KeyBuilder.HasName` exists.
Cost if wrong: the row does not compile and the session guesses an API.
### Old
````text
- `IdentifierNameTests::Convention_names_shortened_at_build` (unit, A19): an entity whose table name is 60 characters with a 2-column index; asserts `Key.Name` and the index's `Name` are at most 63 bytes and an explicit `HasName` index name over 63 bytes is kept unchanged.
````
### New
````text
- `IdentifierNameTests::Convention_names_shortened_at_build` (unit, A19): an entity whose table name is 60 characters with a 2-column index; asserts `Key.Name` and the index's `Name` are at most 63 bytes, and that an explicit index name over 63 bytes (`HasIndex(…).HasDatabaseName(…)`) and an explicit key name over 63 bytes (`HasKey(…).HasName(…)`) are kept unchanged.
````

## A5 — Task 10
Reason: A7's "before any I/O" for hole refusals is not asserted on the executing path anywhere.
Cost if wrong: one extra unit row.
### Old
````text
- `RawGoldenTests::Paging_warning_names_T` (unit): `SqlQuery<int>(…).Take(1)` without `OrderBy`; asserts the Warning names `Int32`.
````
### New
````text
- `RawGoldenTests::Paging_warning_names_T` (unit): `SqlQuery<int>(…).Take(1)` without `OrderBy`; asserts the Warning names `Int32`.
- `RawGoldenTests::Hole_refusals_before_rent` (unit, A7, theory): against the scripted source, `FromSqlRaw("SELECT * FROM \"Books\" WHERE \"Id\" = ANY({0})", new List<int> { 1 })` and `FromSql($"SELECT * FROM \"Books\" WHERE \"Added\" > {DateTime.Now}")` (Kind Local), each with `ToListAsync`; asserts K9's `NotSupportedException` for the first and `Check`'s `ArgumentException` for the second, and that the scripted source saw no rent in either.
````

## A6 — Task 17
Reason: K19's `SchemaModel` has neither a sole generated `Guid` key nor a `ToView` type, so the row asserts cases its model cannot exhibit.
Cost if wrong: the `Guid`-key rule and the `ToView` exclusion stay untested at the unit level.
### Old
````text
- `SchemaOperationsTests::Operations_in_order` (unit, A18): the `SchemaModel`; asserts `CREATE SCHEMA` per named schema, then tables in model order (identity on the `OnAdd` int key, no default for a sole generated `Guid` key, `DEFAULT` for configured SQL, the keyless table without a key), then indexes; `ToView` types are absent from `Tables` and from the operations.
````
### New
````text
- `SchemaOperationsTests::Operations_in_order` (unit, A18): the `SchemaModel`; asserts `CREATE SCHEMA` per named schema, then tables in model order (identity on the `OnAdd` int key, `DEFAULT` for configured SQL, the keyless table without a key), then indexes.
- `SchemaOperationsTests::Guid_key_and_view` (unit, A18): a model local to the test file with an entity whose sole `Guid` key is generated on add (by convention) and a keyless `HasNoKey().ToView("v")` type; asserts the `Guid` key column has no `DEFAULT` and no identity, and that the `ToView` type is absent from `Tables` and from the operations.
````

## A7 — Task 18
Reason: the abstract `DatabaseProvider.Schema` breaks `ScriptedProvider`, and Tasks 19 and 20 need a scripted schema seam.
Cost if wrong: one fake in a file the unit tests already use.
### Old
````text
- Create: `src/Darkraise/Data/Providers/DatabaseSchema.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSchema.cs`, `src/Darkraise/Data/PostgresContextOptionsBuilder.cs`
- Modify: `src/Darkraise/Data/Providers/DatabaseProvider.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresProvider.cs`, `src/Darkraise/Data/PostgresDbContextOptionsExtensions.cs`, `src/Darkraise/Data/DbContextOptions.cs`
````
### New
````text
- Create: `src/Darkraise/Data/Providers/DatabaseSchema.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSchema.cs` (the three statements and the two SQLSTATE predicates are `internal static` members its overrides return, so the test schema reuses them), `src/Darkraise/Data/PostgresContextOptionsBuilder.cs`
- Modify: `src/Darkraise/Data/Providers/DatabaseProvider.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresProvider.cs`, `src/Darkraise/Data/PostgresDbContextOptionsExtensions.cs`, `src/Darkraise/Data/DbContextOptions.cs`
- Modify: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedProvider.cs`: `ScriptedProvider` overrides `Schema` with an internal `ScriptedSchema : DatabaseSchema` in the same file, whose statements and `IsAlreadyExists`/`IsMissingDatabase` return `PostgresSchema`'s static members (no text or rule copied), whose `DatabaseName` and maintenance `ScriptedSource` (returned by `CreateMaintenanceSource`, which records the name it was given) the test sets, and which counts `ClearIdle()` calls; Tasks 19 and 20 drive their rows through it.
````

## A8 — Task 24
Reason: the new `Readme.cs` server rows must be listed in `BehaviourSuite.All`, and the CI floor must count them.
Cost if wrong: a registration failure and a floor two rows low.
### Old
````text
- Modify: `src/Darkraise/Data/README.md`, `tests/Darkraise.Data.Testing/Behaviour/Postgres/Readme.cs`, `tests/Darkraise.Tests/Data/Query/QueryDocumentationTests.cs`, `docs/dforge/specs/2026-11-29-data-architecture-design.md`, `CLAUDE.md`, `docs/dforge/registers/2026-11-28-data-programme.md`, `.github/workflows/portable-tests.yml` (`tests/Darkraise.Data.AotTests` needs no change: `Program.cs` passes `BehaviourSuite.All` to `SuiteHost`)
````
### New
````text
- Modify: `src/Darkraise/Data/README.md`, `tests/Darkraise.Data.Testing/Behaviour/Postgres/Readme.cs`, `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (lists the new `// README:raw-sql` and `// README:schema` rows inside `#if DATA_DRIVER_POSTGRES`; Step 3 item 4's floor counts these rows as well as those of Tasks 1, 21, 22 and 23), `tests/Darkraise.Tests/Data/Query/QueryDocumentationTests.cs`, `docs/dforge/specs/2026-11-29-data-architecture-design.md`, `CLAUDE.md`, `docs/dforge/registers/2026-11-28-data-programme.md`, `.github/workflows/portable-tests.yml` (`tests/Darkraise.Data.AotTests` needs no change: `Program.cs` passes `BehaviourSuite.All` to `SuiteHost`)
````

## A9 — Task 1
Reason: making `AddNull()` abstract breaks three `src` writers and four test fakes the brief does not list, and Step 3 edits the unlisted `BehaviourSuite.cs`.
Cost if wrong: a non-forwarding logging writer drops the NULL parameter, unseen until the server rows.
### Old
````text
- Modify: `src/Darkraise/Data/Drivers/ParameterWriter.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresParameterWriter.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/Drivers/ParameterWriter.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresParameterWriter.cs`, `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (Step 3 item 2's row)
- Modify (each overrides `AddNull()` the way its `AddNull(ScalarKind)` behaves, with no kind; none throws): `src/Darkraise/Data/ContextLog.cs` (`RecordingWriter` forwards to its inner writer and records the logged value `NULL` whether or not sensitive data logging is on), `src/Darkraise/Data/ContextQueryProvider.cs` (`RecordingWriter` records a NULL), `src/Darkraise/Data/SaveCommandBuilder.cs` (`ParameterSizer` counts one parameter with no payload), `tests/Darkraise.Data.Testing/Model/CountingParameterWriter.cs`, `tests/Darkraise.Data.Testing/Model/RecordingParameterWriter.cs` (records the call so Task 9's `Null_hole_is_untyped` can assert it), `tests/Darkraise.Tests/Data/Model/data-entity-model.acceptance.cs` (`Recorder` and `Sink`)
````

## A10 — Task 18
Reason: G5's `LayerTable` lets only a root type named `*DbContextOptionsExtensions` name a provider namespace; the step permits the builder to do so.
Cost if wrong: Task 18's own Guards run fails and forces a rework.
### Old
````text
1. K16 and K17; `PostgresSchema.ClearIdle` calls `PostgresSource`'s pool `ClearIdle()`; the root names no Postgres namespace outside `PostgresDbContextOptionsExtensions` and the new builder beside it.
````
### New
````text
1. K16 and K17; `PostgresSchema.ClearIdle` calls `PostgresSource`'s pool `ClearIdle()`. Only `PostgresDbContextOptionsExtensions` names a Postgres namespace (G5's `LayerTable` exempts only a root type named `*DbContextOptionsExtensions`): `PostgresContextOptionsBuilder` names none and only records the maintenance database name, which `UsePostgres` copies into `DbContextOptions.MaintenanceDatabase`.
````

## A11 — Task 23
Reason: `SchemaModel` is created by Task 17; the step reads as creating it again.
Cost if wrong: a second, diverging model.
### Old
````text
1. `SchemaModel`; each database-mode row drops its database in a `finally` through the maintenance database.
````
### New
````text
1. Use K19's `SchemaModel` from Task 17 without changing `SchemaModel.cs`; each database-mode row drops its database in a `finally` through the maintenance database.
````
