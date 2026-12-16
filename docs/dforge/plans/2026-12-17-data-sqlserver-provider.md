# SQL Server dialect and provider

**Asked:** 1. The SQL Server dialect and provider pass the provider behaviour suite on SQL Server 2022 and 2025 (R36) 2. Job storage runs on SQL Server 3. The `data.sqlserver.orm.*` benchmark rows run 4. The carried rows mysql-provider 17 and 30 and sqlserver 20 are closed — phase 2 of `docs/dforge/plans/2026-12-17-data-programme.md`
**Panel:** requirements, design, feasibility, verification, risk (judge-fable), then design and risk once more; judge judge-opus; 35 confirmed and fixed (3 of them in part), 0 refuted
**Approved:** 2026-12-17, decisions 1-4 as recommended

## What reading the code found (2026-12-17)

Code:

- The pattern fits. A provider is a `DatabaseProvider`, a `SqlDialect`, a `StoreTypeMapping`, a `DatabaseSchema`, a source table and a `Use<Provider>` method; MySQL's is 1,165 lines. Queries, saving, schema creation, bulk statements and retries are shared.
- The shared code assumes forms T-SQL does not have: a boolean value type (and the literal `FALSE` for an empty list), a cast written after the placeholder, `RETURNING` at the statement's end, `UPDATE t AS a`, `LIMIT` at the end, `ROW_NUMBER() OVER ()`, list templates only with unnumbered placeholders, an array parameter for the existing tables, and a savepoint sent in front of a user's script. Most become dialect hooks; grouping keys, aggregates over subqueries and `IsNullOrEmpty` need translator changes.
- The job store does change, against the handoff's note: the driver reports a missing table (208) and column (207) as `HY000`, and `IsUniqueViolation` knows PostgreSQL's and MySQL's codes only. `SaveOutcome` has the same gap: only PostgreSQL's shutdown codes count as a broken connection.
- 248 neutral rows run on PostgreSQL and MySQL. Their hand-written SQL goes through `ServerScope.Ddl(postgres, mysql)` (78 uses) and about 60 two-way provider branches, which would send SQL Server silently down the wrong arm.
- The query oracles insert entities with explicit identity keys, which SQL Server refuses (decision 3).
- `data-jit` and `data-aot` took about 10.5 minutes each in the last green run, of 12 allowed. A third provider does not fit in them.

Probed with `sqlcmd` on SQL Server 2022 and 2025, same answers on both (†: 2022 only):

| Fact | Consequence |
|---|---|
| A comparison is not a value, and a `bit` is not a condition | D2 |
| `ORDER BY` in a derived table without `TOP`, an `ORDER BY` parameter, a repeated key, `ROW_NUMBER` without an order, `FETCH NEXT` with a parameter of 0 (10744), `SELECT DISTINCT` with `ORDER BY (SELECT 1)`: all refused | D3 |
| A `GROUP BY` key with no column or with a subquery, and an aggregate over a subquery: refused (164, 144, 130); both work over a derived table or a `CROSS APPLY` | D3 |
| `a + b` of two `nvarchar(4000)` values is cut at 4,000 characters without an error; `LEN` and `=` ignore trailing spaces; `CHARINDEX` and `LIKE` with an `nvarchar` pattern respect them, `LIKE` with a `varchar` pattern does not; `[` is a `LIKE` wildcard | D4 |
| `decimal(18,2)` stores 1.005 as 1.01 without an error. A `decimal(38,18)` column times 1.005 keeps 6 decimals when the parameter is declared with 19 or 29 digits, as the driver does now, and 11 with 9 digits; divided it keeps 15 | D5, decision 2 |
| A `datetime` column never equals the `datetime2` value read from it unless the parameter is cast | D5 |
| An `nvarchar` parameter makes a `varchar` key scan its index under the old `SQL_…` collations and seek under Windows ones. Cast to `varchar` it always seeks, but in the database's code page: `ā` matches the row `a`, and a Cyrillic key in a Latin-1 database is not found. `k = CAST(@p COLLATE <the column's> AS varchar(8000)) AND k = @p` seeks and matches exactly. A character outside the column's code page is stored as `?` without an error | D5 |
| `OUTPUT` fails on a table with a trigger (334); `OUTPUT … INTO` returns the values from before the trigger ran. A trigger's row counts arrive with the statement's, so a stale update whose trigger writes one row reports 1 row; `@@ROWCOUNT` is the statement's own, also through the driver. After a failed statement the text runs on and answers 0 | D7 |
| A savepoint is gone after one rollback to it; rolled back and taken again in one command it works repeatedly, and the driver keeps the transaction (run through the driver); names over 32 characters are refused; there is no release | D8 |
| A conversion error (245) ends the whole transaction; a constraint, length or overflow error does not † | D8 |
| `IDENTITY_INSERT` set inside a parameterized statement ends with it, also after an error †; it needs `ALTER` on the table † | Decision 3 |
| A unique index admits one NULL; two cascade paths to a table, or a self-referencing cascade, are refused (1785); `DROP TABLE` refuses a table another still references | D9 |
| A database per test row costs about 330 ms to create; a schema with its own login 25 to 65 ms | D12 |

EF Core 10 (its generated texts were printed): one parameter per element in `Contains`, and above 2,098 one JSON parameter read with `OPENJSON`; `WHERE 0 = 1` for `Take(0)` after a `Skip`; `nvarchar(450)` for a string key; a filtered unique index over nullable columns; `decimal(18,2)`; `uint` as `bigint`.

`OPENJSON` values compare under the column's collation, also where it is not the database's.

## Design decisions

- D1 **Shape.** `Data/Providers/SqlServer` (`SqlServerProvider`, `SqlServerSqlDialect`, `SqlServerStoreTypeMapping`, `SqlServerSchema`, `SqlServerSources`, `SqlServerTypeNames`), and at the root `UseSqlServer` and `SqlServerContextOptionsBuilder` (`ManageDatabase`, `UseQuerySplittingBehavior`). One shared writer with more hooks, as the MySQL epic chose; PostgreSQL's and MySQL's texts stay byte for byte. EF Core is a behavioural reference only: nothing is adapted, so no origin header.
- D2 **Booleans.** The writer renders every boolean either as a condition (`WHERE`, `ON`, `HAVING`, `CASE WHEN`, the operands of `AND`, `OR` and `NOT`) or as a value. On SQL Server a value in a condition is `x = CAST(1 AS bit)`; a condition used as a value is `CASE WHEN p THEN 1 ELSE 0 END` as `bit`, with a `WHEN NOT p` branch where the result may be NULL. Other dialects render both alike.
- D3 **Queries.** `TOP(@n)` for a limit alone, `OFFSET … FETCH` otherwise, with `ORDER BY (SELECT 1)` when there is no key, over a derived table when the select is `DISTINCT`. Beside an offset, a limit of 0 is made legal in the same text: the select also requires `@n > 0`, and `FETCH` takes 1 in its place. An ordering without paging inside a derived table, a key with no column and a repeated key are dropped. A grouping key with no column or with a subquery is computed in a derived table (the existing `WrapKey`); an aggregate over a subquery reads it from a `CROSS APPLY`, a new join kind. Every derived column gets a name. `LongCount` is `COUNT_BIG`. `DayOfWeek` is computed with `@@DATEFIRST`, so it does not depend on the login's language.
- D4 **Strings behave as in C# where the server can.** Concatenation casts its first operand to `nvarchar(max)`, `Length` counts UTF-16 units of the `nvarchar` value, `Contains`, `StartsWith`, `EndsWith` and `IsNullOrEmpty` use exact forms that also hold for empty and space-ended text, `LIKE` patterns stay `nvarchar` and escape `[`. Equality stays the server's: the column's collation decides case, and trailing spaces are ignored, as in EF Core. `EnsureCreatedAsync` writes no collation unless the model asks, as on MySQL.
- D5 **Parameters.** `@p0, @p1, …`, one per distinct value, uncast by default, so a comparison is exact and the server's own length check fires on a write. Two exceptions, both for equality only (keys, concurrency tokens and list `Contains` included; ranges stay uncast): a `varchar` or `char` column whose collation the model names (`UseCollation`) gets the collated cast and the exact comparison together; a `datetime` or `smalldatetime` column compares with the parameter cast to its type, because it would otherwise never match its own value. Constraint: a `varchar` key under an `SQL_…` collation scans its index until the model names that collation, which the porting guide says first; characters a `varchar` column cannot hold become `?`, as in EF Core. The driver declares a decimal in 9, 19 or 29 digits, the fewest that hold it. A store-type hint was not timed: it would need a new public driver API, and the cast already gives an index seek. Computed decimals with more digits than `decimal` holds are rounded on read, as the MySQL provider does.
- D6 **`Contains`.** Padded `IN` lists as on MySQL while a statement stays within 2,098 parameters. Above that, the longest lists become one JSON parameter read with `OPENJSON`, as EF Core 10 does, each value read in its own type rather than the column's, so a long list matches exactly what a short one does. Constraint: `OPENJSON` needs database compatibility level 130 or later; below it, only these long lists fail.
- D7 **Saving.** Every save and every bulk statement reads its own row count (`…; SELECT ROWCOUNT_BIG()`), so a trigger can neither hide nor fake a conflict. `NOCOUNT` stays off, because the driver needs the server's count tokens to know that a timed-out statement had already committed. A wrong count is judged only after the whole response is read, so the server's own error comes first. Generated values come back through `OUTPUT INSERTED`, whose rows are the count, one batch per dependency level. A table with triggers whose saves read values back must be declared with EF Core's `ToTable(t => t.HasTrigger("name"))` (new API, ignored by the other providers): the save then collects the key with `OUTPUT … INTO` and reads the values from the table, after the triggers, in one transaction. Undeclared, error 334 is reported with a hint naming `HasTrigger`. A save of one statement still runs without a transaction and takes its count from the answer's row; the trigger read-back never takes that path, since its second read may fail after the write.
- D8 **Savepoints and failures.** A rollback takes the savepoint again in the same command, so the API can roll back to it repeatedly, as on PostgreSQL. A release sends nothing. Each user savepoint gets a server name of its own (`darkraise_user_<n>`), so long names work and a released name never hides an older one of the same name. In front of a user's script the savepoint is a command of its own, because `CREATE VIEW` and its kind must come first. A transaction the server ended is reported as lost, as a MySQL deadlock is; a session the server ended counts as a broken connection, so an uncommitted save is retried as on PostgreSQL.
- D9 **Schema.** DDL runs in one transaction under `sp_getapplock`, whose negative answers are raised as errors, so a failed creation leaves nothing. Unique indexes over nullable columns are filtered, as EF Core writes them. `Restrict` is written as no action. Deleting drops the model's foreign keys, then its tables. `ManageDatabase` creates the database and turns `READ_COMMITTED_SNAPSHOT` on, as EF Core does, both under one lock in `master`, so a second context waits instead of connecting in between; any other session that got into the new database is disconnected by the setting (`WITH ROLLBACK IMMEDIATE`). It refuses to drop a database in use (3702), as PostgreSQL does; EF Core would disconnect the other sessions. A model with two cascade paths fails with the server's error 1785, as in EF Core. `DatabaseSchema` is split into a transactional base and a session-lock base (mysql-provider 30).
- D10 **Store types.** `bit`, `smallint`, `int`, `bigint`, `real`, `float`, `uniqueidentifier`, `date`, `time(7)`, `datetimeoffset(7)`, `nvarchar(n)` up to 4,000 else `nvarchar(max)`, `varbinary(n)` up to 8,000 else `varbinary(max)`; `nvarchar(450)` and `varbinary(900)` when unbounded in a key, index or foreign key. `DateTimeOffset` keeps its offset here, so its date members read its own clock, not UTC's. `TimeSpan` holds less than one day. `Guid` values sort in SQL Server's own order, not C#'s (a porting row, as in EF Core). Column types the driver cannot read (`text`, `ntext`, `image`, `xml`, `sql_variant`) fail model building with the type to use instead. Decisions 1, 2 and 4 settle the rest.
- D11 **Job storage.** The driver maps 208 to `42S02` and 207 to `42S22`, their standard codes, and the store's unique-violation check also accepts 2627 and 2601. Its statements and tables do not change. Its README recommends `READ_COMMITTED_SNAPSHOT`; without it a fetch can wait for, or deadlock with, a writer, and a deadlock is retried.
- D12 **Tests.** Neutral rows run in a schema and login per row, in a test database with a binary collation and `READ_COMMITTED_SNAPSHOT` off, the server's default and the harder case; the SQL Server rows of A3, A4, A6 and A8 also run in a database with the default case-insensitive collation. `Ddl` gains a required third text, and every two-way provider branch becomes a call that names all three providers and throws on another; a guard refuses new ones. The 37 rows registered only for PostgreSQL builds move to the neutral block (mysql-provider 17). Expected exclusions: rows that assert `Guid` order, decimal products or quotients beyond what decision 2 says the server keeps, or a model with two cascade paths or a self-referencing cascade. Each gets a reason and a SQL Server row that asserts what does happen; any other exclusion is the owner's.
- D13 **CI.** `data-jit` and `data-aot` become a matrix over the three providers, each starting its own servers; each `data-aot` leg is built with its provider alone (`-p:DataDrivers=<one>`), and `data-agree` compares its counts with the full JIT build's. That is four more hosted jobs per push, each within the 12-minute bound.
- D14 **Strict TLS.** A server without TDS 8.0 is a permanent failure naming `Encrypt=Strict`, not a transient one (sqlserver 20).
- D15 **Versions.** The provider needs SQL Server 2022 or later, the versions the driver is tested on, and refuses an older one at its first connection, naming the version. `OPENJSON` (D6) is the only form that also depends on the database's compatibility level.
- Interfaces: `UseSqlServer(string, Action<SqlServerContextOptionsBuilder>?)` and `UseSqlServer(SqlServerSource, …)` on `DbContextOptionsBuilder<TContext>`; `ToTable(Action<TableBuilder<TEntity>>)` with and without a name and schema; `TableBuilder<TEntity>.HasTrigger(string)`.
- Out of scope: Azure SQL, `MERGE` inserts, JSON columns, temporal tables, `HasPrecision`, sequences, included columns, migrations, and the other carried findings (phase 3 of the programme).
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, guards G1-G8 in `src/Darkraise/Data/README.md`.

## Decisions for the owner

1. What `Kind` must a `DateTime` in a `datetime2` column have? — recommended: UTC, as you chose for PostgreSQL and MySQL: any other `Kind` is refused before the save and reads come back as `Utc`, so one model behaves alike on every provider. A column mapped as `datetime` or `smalldatetime` takes and returns `Unspecified`. The cost: EF Core accepts any `Kind` and reads `Unspecified`, so an app whose `datetime2` columns hold local time must convert its data or its mapping when it ports. The alternative is EF Core's rule for this provider only. **Decided 2026-12-17: UTC.**
2. Which column does a `decimal` with no configured type get? — recommended: `decimal(38,18)`, because EF Core's `decimal(18,2)` rounds a stored 1.005 to 1.01 without an error, and the other two providers keep every digit. The cost: 17 bytes instead of 9, and fewer decimals when the server multiplies or divides (in a query, or in `ExecuteUpdateAsync`, where the result is stored): 6 for a product or quotient of two such columns, at least 8 for a column times a value of up to 9 digits, 6 for a longer value. `decimal(18,2)` is the reverse: stored values lose digits, products do not. Only tables `EnsureCreatedAsync` creates are affected, and `HasColumnType("decimal(18,2)")` gives EF Core's column. The third way is to refuse a model whose decimals name no type, which is safest and breaks "change only the `Use` call". **Decided 2026-12-17: `decimal(38,18)`.**
3. Accept an explicit value for an identity key? — recommended: yes, by turning `IDENTITY_INSERT` on around that one insert, because PostgreSQL and MySQL accept it and code then ports unchanged. It needs `ALTER` permission on the table; without it the save fails with the server's error. EF Core refuses such a save (544) unless the app turns the setting on itself. If you decline, the tests' seeds insert through raw SQL on SQL Server instead, which makes phase 3 larger. **Decided 2026-12-17: yes.**
4. Which property types can be a row version? — recommended: `byte[]` as the server's `rowversion`, as in EF Core, which also catches writes made outside the app; and `uint` as a `bigint` counter the save increments, as on MySQL, so a model written for the other providers runs here. The alternative is `byte[]` only. **Decided 2026-12-17: `byte[]` and `uint`.**

## Phases

### Phase 1: Shared writer hooks (done)
Delivers: asked 1, 4 (mysql-provider 30) · Changes: `Data/Sql`, `Data/Query`, `SaveCommandBuilder`, `SaveExecutor`, `ContextTransaction`, `ContextConnection`, `SchemaManager`, `SchemaOperations`, `Providers/DatabaseSchema`, the PostgreSQL and MySQL dialects
- Before the first change, capture the distinct statements the suite sends to `postgres-18` (`tools/data/capture_statements.py`) and to `mysql-8.4` (the same tool, taught to read MySQL's general log).
- Add the hooks of D2 to D9: condition and value, whole-parameter cast, output clause, paging, orderings, update and delete targets, lists on numbered placeholders, `LIKE` escaping, DDL forms, savepoint names and releases, own row counts; the translator changes for grouping keys, aggregates over subqueries and `IsNullOrEmpty`. Split `DatabaseSchema`.
- Capture again: each pair of sets is equal. No expected text in an existing PostgreSQL or MySQL test is edited.
- Check: `tools/test.sh --project core Data.Sql`, then `Data.Query`.

### Phase 2: Dialect, store types and model rules (done)
Delivers: asked 1 · Changes: `Providers/SqlServer`, `ModelConventions`, `ColumnBinders`, `EntityTypeBuilder`, `TableBuilder`
- The dialect and mapping offline, with golden texts for every hook, the store-type table, `rowversion`, `HasTrigger` and the refusals.
- Check: `tools/test.sh --project core SqlServer` (the offline classes).

### Phase 3: Provider and server scope (done)
Delivers: asked 1, 4 (mysql-provider 17, sqlserver 20) · Changes: `SqlServerProvider`, `UseSqlServer`, `tools/data/servers.py`, `Darkraise.Data.Testing`, `SqlServerTls`
- The provider, its sources and options; at each rent it sets the driver's `DateTime` kind (decision 1) and decimal rounding (D5), as MySQL's does, and checks the server's version once per source (D15).
- The test database, the login per row, `ServerScope` for SQL Server, the third `Ddl` text, the moved registrations. The decimal declaration of D5 in the driver. Rows not yet green stand in a pending list that a guard holds, and that is empty by the end of phase 7.
- Check: `Round_trip_through_scope` and the model rows on both versions.

### Phase 4: Saving (done)
Delivers: asked 1 · Changes: saving paths, SQL Server rows
- Own row counts, `OUTPUT`, explicit identity values, `rowversion` and the counter, triggers, savepoints, lost transactions, retried deadlocks.
- Check: the saving, transaction, savepoint and concurrency rows on both versions.

### Phase 5: Queries (done)
Delivers: asked 1 · Changes: query paths, SQL Server rows
- The query, projection, relationship, grouping, set, collection and date rows; `Contains` up to and above 2,098 values.
- Check: the query rows on `sqlserver-2025`; both versions in the background.

### Phase 6: Bulk, raw SQL and schema (done)
Delivers: asked 1 · Changes: bulk, raw SQL and schema paths, SQL Server rows
- Check: the bulk, raw SQL and schema rows on both versions.

### Phase 7: Job storage (done)
Delivers: asked 2 · Changes: `ServerErrors.cs`, `DatabaseJobStorage.cs`, its README, the job rows
- Every contract and store row for SQL Server, plus SQL Server's golden DDL and an index-use row. A row that fails for another reason than D11 stops for the owner instead of changing the store's statements. Remove the pending list. Capture PostgreSQL's and MySQL's statements a third time: every text of the first capture is still there, and each new one belongs to a row this epic added or moved.
- Check: the `Jobs_` rows on both versions.

### Phase 8: Sample, benchmarks, CI and documents
Delivers: asked 1, 3 · Changes: the sample, `tests/Darkraise.Benchmarks`, `tools/data/map_check.py`, `ci.yml`, `portable-tests.yml`, `publish.yml`, README, PORTING, `CLAUDE.md`
- The sample with `--provider sqlserver`; the seven `data.sqlserver.orm.*` runners; the provider in the map check; the CI matrix of D13 and the Windows dispatch with exact minimum counts; the dispatch's sample run on Express; the README section held by a test, the porting rows for every difference named above, for `Snapshot` isolation (it needs `ALLOW_SNAPSHOT_ISOLATION`), for a NULL raw-SQL value against a binary column, for composing on raw SQL that holds an `ORDER BY`, a `WITH` or an `EXEC`, and for `CREATE DATABASE` in a raw script.
- Check: `python3 tools/tool-tests.py` on the touched tool tests, the porting and README tests, and the sample under NativeAOT against both versions.

## Sessions

Session 1: phase 1 · Session 2: phases 2-3 · Session 3: phase 4 · Session 4: phase 5 · Session 5: phases 6-7 · Session 6: phase 8 · Session 7, with the owner's push rule: Verify, CI dispatches, merge into local `master` — each ends with a handoff note.

No parallel phases: one worktree, and each phase builds on the one before. Memory: each SQL Server container may grow to 2.5 GB and a capped build to 6 GB, 11 GB of the 15 GB now free; while imaging builds on the same host, a phase's check runs one server version at a time.

## Acceptance

- A1 (asked 1): every neutral row passes on SQL Server 2022 and 2025 under the JIT and NativeAOT, except rows of the groups D12 names, each listed with its reason and replaced by a SQL Server row; the pending list is gone — CI `data-jit` and `data-aot` (sqlserver), `data-agree`.
- A2 (asked 1): PostgreSQL and MySQL are unchanged — the three statement captures of phases 1 and 7, and a diff that edits no expected text in their tests.
- A3 (asked 1): no silent loss or false match: a string of 4,000 plus 1 characters concatenates whole; a too-long value fails a save to a `varchar` column; a key `ā` neither finds nor deletes the row `a`; a Cyrillic `varchar` key in a Latin-1 database is found, updated and deleted, with and without `UseCollation`; `Length`, `StartsWith`, `EndsWith` and `IsNullOrEmpty` match C# with trailing spaces, empty text and `[`; `DayOfWeek` is right for a French login — tests `Sqlserver_strings_*`, `Sqlserver_values_language`.
- A4 (asked 1): `Contains` matches LINQ to Objects for 0, 1, 2,098, 2,099 and 10,000 values, for every scalar kind it accepts, with NULLs, over `varchar` and `datetime` columns, and with a value finer than a `decimal` or `datetime2(n)` column's scale on both sides of 2,098; `Skip(1)` with `Take(0)` or `Take(-1)` is empty, also in a subquery and a split query; a range over a `smalldatetime` column is exact — tests `Sqlserver_contains_lists`, `Sqlserver_paging`.
- A5 (asked 1): on a table with triggers, a stale update whose trigger writes one row throws `DbUpdateConcurrencyException`; saves and bulk statements return their own counts; a duplicate key in a batch is reported as itself, not as a conflict; a bulk statement cancelled after it committed says in its inner exception that the work stands; a declared trigger that changes the saved row leaves the entity with the final values, and its next save succeeds; undeclared with values to read back, the exception names `HasTrigger` — test `Sqlserver_saving_triggers`.
- A6 (asked 1): two contexts updating one `rowversion` row conflict, a raw SQL write in between is detected, and the `uint` counter conflicts as on MySQL — test `Sqlserver_row_versions`.
- A7 (asked 1): rolling back twice to one savepoint, releasing an inner savepoint and rolling back to an outer one of the same name, and a 60-character name give PostgreSQL's results; after a conversion error every command is refused until `RollbackAsync`; a save whose session the server killed before its commit is retried — test `Sqlserver_savepoints`, `Sqlserver_saving_retries`.
- A8 (asked 1): an explicit identity value is stored, the next generated key follows it, and a user without `ALTER` gets the server's error with nothing written — test `Sqlserver_identity_values`.
- A9 (asked 1): `EnsureCreatedAsync` writes the store types of D10, is refused or rolled back whole on a failure, and runs once when two contexts race, for tables and for the managed database, which has `READ_COMMITTED_SNAPSHOT` on; `EnsureDeletedAsync` drops a model whose tables reference each other; `ManageDatabase` creates and drops, and refuses a database in use — tests `Sqlserver_schema_creation_*`.
- A10 (asked 2): every job store row passes on both versions, sixteen concurrent fetchers among them — the `Jobs_` rows.
- A11 (asked 3): a bench dispatch runs the seven rows against EF Core and their results are recorded; a ratio above 2 stops for the owner's ruling — `bench=true bench_rows=data.sqlserver.orm.*`.
- A12 (asked 4): each provider's own build runs as many rows as the full build does for that provider (`data-agree`) and holds no type of the others (`Data driver selection`); `Strict` against a server without TDS 8.0 is not retried (test `Sqlserver_tls_strict_not_transient`); `DatabaseSchema` has no member that throws for the other mode (review).
- A13 (asked 1): the suite passes on Express in the Windows dispatch, and the sample passes its eleven scenarios on 2022, 2025 and Express as a native binary — the dispatch's `data` and `data-aot` suites, steps `Data sample (linux-x64)` and `(win-x64)`.
- A14 (asked 1): decimals: a stored value of 18 decimals reads back equal, a `decimal(18,4)` column times 1.005 is exact, and the decimals decision 2 promises are asserted — test `Sqlserver_values_decimals`.

## Gates

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus` · **CI:** `ci.yml`

- Dev host: gates 1, 2, 3, 11 and 12 of `docs/dforge/gates.md` — 10 s together; the filtered rows above under the memory cap.
- By review: 7 (the driver parses nothing new; `OPENJSON` text is written, not read), 8 and 9.
- On CI: the push run for 5, 15 and 16 — 900 s; 13 — 720 s; a Windows dispatch — 3,600 s; a bench dispatch — 3,600 s; a nightly dispatched on the branch for 4, 6, 10 and 14 — 5,400 s.
- Known: the timing-dependent tests carried to the programme's phase 3; gate 14 is red on `master` for another programme's reasons.
- `feat/imaging-wave-a` changes the same workflow files: whichever branch merges second takes `master` in first.

## Log

- 2026-12-17, approval: the owner approved the plan with decisions 1-4 as recommended.
- Owner's files: .superpowers/
- 2026-12-17, phase 1: probed on SQL Server 2022 through `sp_executesql`: `FETCH NEXT CASE WHEN @n > 0 THEN @n ELSE 1 END` runs; `ORDER BY` inside a parenthesised set operand is refused even with `TOP` (156), so a paged operand is read through a derived table; `ORDER BY LEN(s), LEN(s)` is refused (169), so keys are told apart by their text; a `GROUP BY` key of outer columns alone is refused (164), so a key must read a column of its own select; `IS NOT DISTINCT FROM` runs at compatibility level 100, so null-safe equality does not add to D15's exception.
- 2026-12-17, phase 1: on a numbered dialect a list's parameters follow every other parameter, and its mark in the template holds its index — because the writer may write a value's text twice (a nullable predicate as a value) and a list's length is known only when the query runs.
- 2026-12-17, phase 1: the hooks have no test of their own yet: PostgreSQL and MySQL take their defaults, and phase 2's golden texts are the first to run the other side. Left to the phases that name them: `OPENJSON` lists (5), `IDENTITY_INSERT` and the trigger read-back (texts in 2, saving in 4), a created database under its lock (6).
- 2026-12-17, phase 1: the capture tool also replaces random names and session ids, the only differences between two captures of the unchanged build.
- 2026-12-17, phase 2: the thin `SqlServerProvider`, its sources, options and `SqlServerSchema` were written here rather than in phase 3, because the golden texts are generated through a context; what talks to a server at each rent (DateTime kind, decimal rounding, version check) is still phase 3's. `SqlServerSchema` covers table mode; the created database's lock and `READ_COMMITTED_SNAPSHOT` are phase 6's.
- 2026-12-17, phase 2: the string tests are all `CHARINDEX` forms with an answer of their own for an empty text, `EndsWith` from a start position counted in the collation's characters; probed on 2022 and 2025 with trailing spaces, empty text, `[`, NULL and a surrogate pair under an `_SC` collation and without one.
- 2026-12-17, phase 2: a computed decimal is never cast: the pseudo type `decimal` leaves the server's own precision, and only an integer operand is cast, to the narrowest decimal that holds its type. `money` is computed as `decimal(19,4)`.
- 2026-12-17, phase 2: the trigger read-back collects only generated key columns in a table variable and finds the row by the key's parameter otherwise (`@@ROWCOUNT = 1`), because a table variable's text column would take the database's collation and refuse the comparison. `InsertStatement` has `Key`, `HasTriggers` and `WritesIdentity` for it; the save builder does not set them yet (4).
- 2026-12-17, phase 2: `ToTable(name, null)` stays the schema overload through `OverloadResolutionPriority`; without it the new `ToTable(name, buildAction)` would make existing calls ambiguous.
- 2026-12-17, phase 2: a row version the model names now reports a column another property also maps, on MySQL too, where the check compared an empty name; its refusals name the column's type instead of an empty name.
- 2026-12-17, phase 2: the porting guide has the rows of the four new public members now, because a test requires one per member; the rest of the guide is phase 8's.
- 2026-12-17, phase 3: the version check reads the version the login's answer carries, so it costs no round trip and runs at every rent instead of once per source.
- 2026-12-17, phase 3: under `Encrypt=Strict` any connection broken during the TLS handshake is permanent, because a server without TDS 8.0 closes the socket after its ServerHello and cannot be told from a broken network.
- 2026-12-17, phase 3: `servers.py` creates two databases for the neutral rows, `darkraise_orm` (`Latin1_General_100_BIN2`) and `darkraise_orm_ci` (the server's default collation). A row's login also gets `VIEW SERVER STATE`, for the rows that wait until another session is blocked.
- 2026-12-17, phase 3: three-way differences go through `ServerScope.By`, `Ddl`, `Quoted` and `InformationSchema`, and `By` on a model's options; `ProviderChoiceGuardTests` refuses a two-way branch and holds the pending list (`SqlServerPending`), whose rows run with `DARKRAISE_DATA_PENDING=1`.
- 2026-12-17, phase 3: the two triggers that refuse a job's first write raise error 50001 on SQL Server, which is not transient: `THROW` takes no number below 50000, so phase 7 has to find another way to cause a retried failure there.
- 2026-12-17, phase 4: `IDENTITY_INSERT` is turned on only when the server says the column is an identity (`COLUMNPROPERTY`), because the server refuses it for a table without one (8106) and a model maps a plain `int` key as generated by convention; EF Core saves such a row.
- 2026-12-17, phase 4: a wrong count is still judged after the whole response (D7), but a lasting server error of a later statement no longer hides it: a conflict on the update that clears a foreign key makes the delete behind it fail, and the conflict is the cause.
- 2026-12-17, phase 4: every SQL Server error of class 20 or above counts as a broken connection before a commit, so the save is retried; a lone statement whose session ended keeps its unknown outcome and is not.
- 2026-12-17, phase 4: `READ_COMMITTED_SNAPSHOT` is off in the test databases, so the four rows that read an open transaction's table from another session go through `ServerScope.UnseenElsewhereAsync`, which on SQL Server checks that a read that may not wait fails on the lock (1222).
- 2026-12-17, phase 4: a bulk statement cancelled after it committed (A5) is tested against the scripted TDS server (`SqlServerSaveTests`), because a real server leaves no moment between the commit and the count to cancel in.
- 2026-12-17, phase 4: the neutral models declare their triggers with `HasTrigger` for every provider, which also shows that PostgreSQL and MySQL ignore it. Most rows of phase 5 left the pending list here, once the seeds could insert.
- 2026-12-17, phase 5: a packed list is an array of groups, one per type its values are read in: text up to 4,000 characters and longer (`OPENJSON` cuts a value to its type without an error), bytes likewise, and a decimal as `decimal(38,9)`, `(38,18)` or `(38,28)`, because no one type holds C#'s range. Which groups a list has is part of its text's cache key.
- 2026-12-17, phase 5: a list `Contains` counts as a subquery when a grouping key or an aggregate's argument is judged, for short lists too: the template is written before the length is known, and T-SQL refuses the long form there.
- 2026-12-17, phase 5: a packed list refuses a NaN, infinite or subnormal floating-point value before any I/O: the server reads a subnormal's text as 0, which would match a row that holds 0.
- 2026-12-17, phase 5: the driver maps 512 (a subquery with a second row) to `21000`, its standard code, which the neutral rows expect.
- 2026-12-17, phase 5: the `Save_graph_Severed` rows are not excluded: on SQL Server they assert error 1785, then create the table without the cascade, since the save severs the row itself.
- 2026-12-17, phase 6: the lock in `master` is one per database name, owned by the session and released by closing the maintenance connection, which is therefore not pooled; it is taken before the existence read, for a drop too.
- 2026-12-17, phase 6: `WITH ROLLBACK IMMEDIATE` (D9) costs about 3 s per created database on both versions, also with nobody connected; without it the setting takes 0.14 s but waits for any session in the database until the command times out, and neither `NO_WAIT` nor `LOCK_TIMEOUT` bounds that wait. Kept as approved.
- 2026-12-17, phase 6: the server waits about 20 s before it refuses to drop a database in use (3702), so that refusal is a row of its own.
- 2026-12-17, phase 6: the driver shows the server's text of 1785, 1801, 3702 and 8102 without `Include Error Detail`: their arguments are identifiers only (checked in `sys.messages` of both versions).
- 2026-12-17, phase 6: an identity key cannot be changed by a bulk update (8102), and a text with a hole may hold several statements, each committing alone; both are SQL Server arms of the neutral rows, with porting rows left to phase 8.
- 2026-12-17, phase 6: the refusal of a generated column without a default names the provider's own function (`NEWID()` here); MySQL's still names PostgreSQL's, which predates this plan.
- 2026-12-17, phase 7: the store's statements and tables did not change; D11's codes cleared four of the ten pending rows, and the other six failed on the rows' own scaffolding: the form of SQL Server's texts, a trigger error that was not transient, rights on a second schema, sequences the scope's clean-up left, and retries the scope did not turn on.
- 2026-12-17, phase 7: a retried failure is a real lock timeout (1222): the trigger reads, with `LOCK_TIMEOUT 0`, a row another session keeps locked, on its first run only.
- 2026-12-17, phase 7: a trigger without `SET NOCOUNT ON` sends a count before the error, so a lone write it refuses has an unknown outcome and is not retried; the porting guide says so in phase 8.
- 2026-12-17, phase 7: the index-use row holds few due and few running jobs: with 750 of 10,000 small rows due, SQL Server scans the table, which is the cheaper plan there.
- 2026-12-17, phase 7: measured on both versions, sixteen fetchers claiming 200 jobs: 82 to 129 deadlocks and 24 to 28 s without `READ_COMMITTED_SNAPSHOT`, none and 5 to 6 s with it; every job was claimed once either way, at the default retries. The store's README and docs say to turn it on. The rows run without it and with short retry waits (20 of at most 200 ms), so a slow CI machine stays within a row's 60 s.
- 2026-12-17, phase 7, third capture (A2): all 1,652 PostgreSQL texts are the same; of MySQL's 1,709 one differs, the hand-written `CREATE TABLE` of the saving row with the unknown enum value, which phase 3 qualified with its schema. Nothing the module sends changed.
