# Review record: 2026-12-10-data-mysql-provider

Plan: docs/dforge/plans/2026-12-10-data-mysql-provider.md
Retained: 2026-12-12

Review depth: full (spec,task-risk:13)
Acceptance QA: complete — 43 pass, 1 fail, 0 flaky, 1 cannot-test, 1 demo
final review lens code-quality — 0 Critical, 0 Important, 8 Minor; fixed 6, rejected 1; parts docs-comments=5,lang-python=1,type-design=2
final review lens security — 0 Critical, 0 Important, 2 Minor; fixed 0, rejected 1
final review lens silent-failures — 0 Critical, 0 Important, 4 Minor; fixed 4, rejected 0
final review lens test-quality — 0 Critical, 0 Important, 6 Minor; fixed 5, rejected 1
Test ratio: 22128 test / 4514 code lines (d76d72a..36af703)
Final review: clean (commits d76d72a..40bf5e9, 2 parked)

## Amendments

## A1 — Task 4
Reason: the `*ContextOptionsBuilder.cs` pattern exempts the neutral `DbContextOptionsBuilder.cs`, and `Providers/*`/`Drivers/*` exempt neutral files that A44 covers.
Cost if wrong: none; the wider scan finds no literal in today's neutral provider and driver files.
### Old
````text
- `tests/Darkraise.Tests/Data/Guards/ProductNameGuardTests.cs::Neutral_files_name_no_database_product` (unit): scans every `.cs` file under `src/Darkraise/Data` outside `Providers/*` and `Drivers/*` for string literals containing `PostgreSQL`, `Postgres`, `MySQL`, `SQL Server` or `SQLite` (case-sensitive), and the provider-specific root files `*DbContextOptionsExtensions.cs` and `*ContextOptionsBuilder.cs`, excepting `"characters that PostgreSQL text cannot store"` in `src/Darkraise/Jobs`; asserts none; fails today because `SchemaManager.cs`, `RawBinder.cs` and the others hold such literals.
````
### New
````text
- `tests/Darkraise.Tests/Data/Guards/ProductNameGuardTests.cs::Neutral_files_name_no_database_product` (unit): scans every `.cs` file under `src/Darkraise/Data` except those under `Providers/Postgres/`, `Providers/MySql/`, `Drivers/Postgres/` and `Drivers/MySql/` and the four provider root files `PostgresDbContextOptionsExtensions.cs`, `PostgresContextOptionsBuilder.cs`, `MySqlDbContextOptionsExtensions.cs` and `MySqlContextOptionsBuilder.cs` (excluded by exact name: a `*ContextOptionsBuilder.cs` pattern would also exclude the provider-neutral `DbContextOptionsBuilder.cs`), for string literals containing `PostgreSQL`, `Postgres`, `MySQL`, `SQL Server` or `SQLite` (case-sensitive); the files directly under `Providers/`, `Drivers/` and `Drivers/Pooling/` are scanned (they hold no such literal on 2026-12-10); the job store's pinned line `"characters that PostgreSQL text cannot store"` is in `src/Darkraise/Jobs`, outside the scan; asserts none; fails today because `SchemaManager.cs`, `RawBinder.cs` and the others hold such literals.
````

## A2 — Task 8
Reason: Task 6's `ProviderBasics` rows predate `ServerScope`, so they create a database or write into `darkraise_test`, and the new scan exempts only `ProviderProbes`.
Cost if wrong: one small rewrite of two rows.
### Old
````text
2. The guards as the tests state; the driver's own MySQL rows (Task 1's probes, `Behaviour/MySql` from the driver epic) pass the isolation scan or carry a listed exception with its reason (the driver's admin rows restore globals in `finally`); `ProviderProbes` is exempted by class name (C-8).
````
### New
````text
2. The guards as the tests state; the driver's own MySQL rows (Task 1's probes, `Behaviour/MySql` from the driver epic) pass the isolation scan or carry a listed exception with its reason (the driver's admin rows restore globals in `finally`); `ProviderProbes` is exempted by class name (C-8). `ProviderBasics` (Task 6) gets no exemption: rewrite both of its rows over `await using var scope = await ServerScope.OpenAsync(server, cancellationToken)` (the table through `scope.ExecuteAsync`, the non-strict row's one-connection source through `scope.CreateSource` with `MaximumPoolSize = 1` and `ConnectionReset = false`), keeping their names and assertions, and run them by name on `mysql-8.4` and `mysql-9.7` in Step 4.
````

## A3 — Task 7
Reason: `BehaviourRegistration` refuses two behaviour tests sharing a name, so two `Test` calls per neutral method fail registration.
Cost if wrong: none; the per-provider result rows are unchanged.
### Old
````text
2. `BehaviourSuite.Neutral(method)` yields `Test(method, "postgres")` under `DATA_DRIVER_POSTGRES` and `Test(method, "mysql")` under `DATA_DRIVER_MYSQL`; row names stay unique.
````
### New
````text
2. `BehaviourSuite.Neutral(method)` returns one `Test(method, providers)` whose provider list holds `"postgres"` under `DATA_DRIVER_POSTGRES` and `"mysql"` under `DATA_DRIVER_MYSQL`: one registration per method, as the existing `Test(Func<…>, params string[] providers)` already allows, because `BehaviourRegistration` refuses two behaviour tests sharing a name; row names stay unique.
````

## A4 — Header
Reason: `DARKRAISE_DATA_TESTS` matches a substring of a row's method name, so the class-word filters in the moving tasks' Step 4 commands miss the moved rows.
Cost if wrong: longer filter strings in each moving task.
### Old
````text
- A behaviour row changes nothing server-wide: no `SET GLOBAL`, `SET PERSIST`, `CREATE USER`, or database outside its scope (A45). A MySQL row uses a `drt_` database from its `ServerScope`.
````
### New
````text
- A behaviour row changes nothing server-wide: no `SET GLOBAL`, `SET PERSIST`, `CREATE USER`, or database outside its scope (A45). A MySQL row uses a `drt_` database from its `ServerScope`.
- `DARKRAISE_DATA_TESTS` selects a row when one of its comma-separated entries is an ordinal, case-sensitive substring of the row's method name, never of its class or file name (`BehaviourRows.For`); moved rows keep names such as `Operators_match_linq` and `Direct_forms`. A task that moves rows replaces every class word in its Step 4 behaviour command (`Quer`, `Saving,Relationship`, `Concurrency,Conflict`, `Transaction,Savepoint,SavingFailures`, `Bulk`, `Schema`, `Raw`, `Readme`) with the moved rows' method names plus its new rows' names, and its ledger note records that filter.
````

## A5 — Task 8
Reason: Task 10 moves the `Model.cs` rows and Task 21 the job store rows, both outside "(Tasks 11-20)".
Cost if wrong: none; the guard accepts any task number.
### Old
````text
1. `PostgresOnlyRows.Reasons` lists every ORM row still under `Behaviour/Postgres`, each `"moves in Task <n>"` naming the task that moves it (Tasks 11-20) or its permanent reason (`xmin`, `citext`, chain probes, PostgreSQL raw SQL and DDL probes, the driver).
````
### New
````text
1. `PostgresOnlyRows.Reasons` lists every ORM row still under `Behaviour/Postgres`, each `"moves in Task <n>"` naming the task that moves it (Tasks 10-21: the `Model.cs` rows move in Task 10, the job store rows in Task 21) or its permanent reason (`xmin`, `citext`, chain probes, PostgreSQL raw SQL and DDL probes, the driver).
````

## A6 — Task 14
Reason: `RowVersions.Counter_bumps_and_conflicts` asserts that `ExecuteUpdateAsync` bumps the counter, but the bump setter is only in Task 16's files, so Task 14's Step 4 cannot pass.
Cost if wrong: Task 16 finds the direct bump present and only folds it into `OrderSetters`.
### Old
````text
- Modify: `src/Darkraise/Data/Sql/StoreTypeMapping.cs` (`ClientBumped`), `src/Darkraise/Data/Providers/MySql/MySqlStoreTypeMapping.cs`, `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/SaveExecutor.cs` (apply after commit); move `Behaviour/Postgres/ConcurrencyTokens.cs` and `ConflictResolution.cs` ORM rows to `Behaviour/Orm/`
````
### New
````text
- Modify: `src/Darkraise/Data/Sql/StoreTypeMapping.cs` (`ClientBumped`), `src/Darkraise/Data/Providers/MySql/MySqlStoreTypeMapping.cs`, `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/SaveExecutor.cs` (apply after commit), `src/Darkraise/Data/Query/QueryTranslator.Bulk.cs` (on MySQL, `ExecuteUpdateAsync` on an entity with a client-bumped row version appends the setter `Version = IF(Version = 4294967295, 0, Version + 1)` after the caller's setters in the direct form, spec §3.7, which `RowVersions.Counter_bumps_and_conflicts` needs; that row's `ExecuteUpdateAsync` uses a plain `Where` filter, since the keyed form is Task 16's; Task 16 makes the bump take part in `OrderSetters` and writes the keyed form's qualified bump); move `Behaviour/Postgres/ConcurrencyTokens.cs` and `ConflictResolution.cs` ORM rows to `Behaviour/Orm/`
````

## A7 — Task 27
Reason: the run's commits are on `auto/data-mysql-provider`; pushing the local `feat/data-mysql-provider` publishes none of them, and `ci-dispatch.sh` dispatches the checked-out branch unless `CI_DISPATCH_BRANCH` is set.
Cost if wrong: origin's feat branch leads the local one until the finish fast-forwards it.
### Old
````text
1. `ALLOW_PUSH=1 git push -u origin feat/data-mysql-provider`; `tools/ci-wait.sh` for the push run: the data suites, `Data runs agree`, `Data driver selection`, `Data sample (linux-x64)` green.
2. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Data sample (win-x64)" windows=true` (A35).
3. `tools/ci-dispatch.sh bench=true bench_rows='data.mysql.orm.*'` (A34); keep the baselines in `results.jsonl`; a ratio above 2x stops for a ruling.
````
### New
````text
1. The run's commits are on `auto/data-mysql-provider`, and push CI runs only for `feat/**`: push the run branch's HEAD under the epic's name with `ALLOW_PUSH=1 git push origin HEAD:feat/data-mysql-provider` (no `-u`; never push `auto/data-mysql-provider`; a non-fast-forward refusal stops for a ruling, never `--force`); `tools/ci-wait.sh --event push <sha of HEAD>` for the push run: the data suites, `Data runs agree`, `Data driver selection`, `Data sample (linux-x64)` green.
2. `CI_DISPATCH_BRANCH=feat/data-mysql-provider tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Data sample (win-x64)" windows=true` (A35).
3. `CI_DISPATCH_BRANCH=feat/data-mysql-provider tools/ci-dispatch.sh bench=true bench_rows='data.mysql.orm.*'` (A34); keep the baselines in `results.jsonl`; a ratio above 2x stops for a ruling.
````

## A8 — Task 11
Reason: Task 1's probe found that a HAVING naming a merged derived table's computed key fails with 1054, a case the spec's derived-table fallback does not address; the writer form must be fixed before Task 11.
Cost if wrong: one writer branch and one unit expectation switch to a NO_MERGE hint.
### Old
````text
1. The remaining MySQL dialect members of §3.4, with Task 1's recorded fallbacks applied (group keys holding a captured value, duplicate derived-table names, paging, date extremes).
````
### New
````text
1. The remaining MySQL dialect members of §3.4, with Task 1's recorded fallbacks applied (group keys holding a captured value, duplicate derived-table names, paging, date extremes). A group key, `DISTINCT` ordering or `HAVING` holding a parameter is written in the derived-table form (`SELECT … FROM (SELECT x DIV ? AS k, … FROM t) AS d GROUP BY d.k`). In a grouped outer query, every reference to a derived table's computed key in `HAVING` or `ORDER BY` that is not already inside an aggregate is written `MIN(d.k)`: MySQL merges the derived table and refuses a bare `d.k` there with 1054 (Task 1's probe; `MIN` is exact because the key is constant per group). Use no `NO_MERGE` hint and do not add the key to the select list. A `DISTINCT` query with no `GROUP BY` keeps the bare `d.k` in `ORDER BY`. `MySqlExpressionTests::Forms` gains one case per form: a `GroupBy(p => p.Age / n)` with a `Where` over the group's key after it writes `HAVING MIN(d.k) …` (identifiers backtick-quoted), and the same with an `OrderBy` over the key writes `ORDER BY MIN(d.k)`.
````

## A9 — Task 15
Reason: Task 14's `RowVersions.Reload_in_repeatable_read` saves inside a user transaction, which needs the MySQL savepoints that Task 15 adds.
Cost if wrong: none; one row lands one task later.
### Old
````text
- MySQL rows: `Mysql_transactions_deadlock_and_lost` runs its deadlock through a context's `SaveChangesAsync` (A39, register 15); `Mysql_saving_retried_deadlock` replays a deadlocked save under the retrying strategy, including a row-versioned entity ending one version above its original (A17); `Mysql_saving_sensitive_logging` shows no parameter value with logging off and the value with it on, and a server-ended session inside a context transaction disposes without throwing and logs no unsent `ROLLBACK` (A38).
````
### New
````text
- MySQL rows: `Mysql_transactions_deadlock_and_lost` runs its deadlock through a context's `SaveChangesAsync` (A39, register 15); `Mysql_saving_retried_deadlock` replays a deadlocked save under the retrying strategy, including a row-versioned entity ending one version above its original (A17); `Mysql_saving_sensitive_logging` shows no parameter value with logging off and the value with it on, and a server-ended session inside a context transaction disposes without throwing and logs no unsent `ROLLBACK` (A38).
- `Mysql_row_versions_reload_in_repeatable_read` (integration, `mysql`; deferred from Task 14 because its saves need MySQL savepoints): add it to Task 14's `tests/Darkraise.Data.Testing/Behaviour/MySql/RowVersions.cs` and register it there for `mysql`. Inside a user transaction at the default level (REPEATABLE READ), `ReloadAsync` after a conflict returns the snapshot and the next save fails again with `DbUpdateConcurrencyException`. In a transaction begun at `READ COMMITTED`, the reload sees the other session's row and the save succeeds (A43). Step 4's behaviour filter includes `Mysql_row_versions_reload_in_repeatable_read`.
````

## A10 — Task 17
Reason: Task 14 relabelled its `ConcurrencyTokens.cs` and `ConflictResolution.cs` rows "moves in Task 17" under C-6 (they seed through `BankOracle`'s `EnsureCreatedAsync`), and Task 17's brief does not carry Task 14's `xmin` rule.
Cost if wrong: none; the line names files the general clause already covers.
### Old
````text
- Modify: `src/Darkraise/Data/Providers/DatabaseSchema.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSchema.cs`, `src/Darkraise/Data/Providers/MySql/MySqlSchema.cs`, `src/Darkraise/Data/SchemaManager.cs`, `src/Darkraise/Data/Providers/MySql/MySqlProvider.cs` (`ManagesDatabase`); move the ORM rows of `Behaviour/Postgres/SchemaCreation.cs`, `ReadmeQueries.cs`, `ReadmeSaving.cs`, `ReadmeRelationships.cs` and every other row seeded by `EnsureCreatedAsync` to `Behaviour/Orm/` (C-6 move rule)
````
### New
````text
- Modify: `src/Darkraise/Data/Providers/DatabaseSchema.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSchema.cs`, `src/Darkraise/Data/Providers/MySql/MySqlSchema.cs`, `src/Darkraise/Data/SchemaManager.cs`, `src/Darkraise/Data/Providers/MySql/MySqlProvider.cs` (`ManagesDatabase`); move the ORM rows of `Behaviour/Postgres/SchemaCreation.cs`, `ReadmeQueries.cs`, `ReadmeSaving.cs`, `ReadmeRelationships.cs` and every other row seeded by `EnsureCreatedAsync` to `Behaviour/Orm/` (C-6 move rule). Those rows include the concurrency rows that Task 14 relabelled because they seed through `BankOracle` (`ConcurrencyTokens.cs`, `ConflictResolution.cs`): `Schema_and_round_trip`, `Application_token_conflicts`, `Row_version_conflicts`, `Nullable_token`, `Cycles_of_row_versioned_rows`, `Repeatable_read_is_a_failed_save`, `Client_wins`, `Database_wins`, `Merge`, `The_documented_loop`. A row that reads `xmin` stays in `Behaviour/Postgres`, and its `PostgresOnlyRows.Reasons` entry changes to the permanent reason `xmin`. A row that only checks a row version moves, with one expectation per provider through `scope.Provider`, or is split into a PostgreSQL-only row and a MySQL-only row.
````
