# Review record: 2026-12-08-data-bulk-concurrency

Plan: docs/dforge/plans/2026-12-08-data-bulk-concurrency.md
Retained: 2026-12-08

Review depth: full (spec,task-risk:8)
Acceptance QA: complete — 31 pass, 0 fail, 0 flaky, 7 cannot-test, 0 demo
Acceptance QA: complete — 38 pass, 0 fail, 0 flaky, 0 cannot-test, 0 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens test-quality — 0 Critical, 2 Important, 3 Minor; fixed 3, rejected 1
final review lens silent-failures — 0 Critical, 0 Important, 2 Minor; fixed 2, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 6 Minor; fixed 3, rejected 3; parts lang-csharp=3,lang-python=0,type-design=2,docs-comments=1
Test ratio: 12163 test / 2954 code lines (6518cc6..608d3fb)
Final review: clean (commits 6518cc6..608d3fb, 1 parked)
Final review: clean (commits 6518cc6..b830164, 1 parked)

## Amendments

## A1 — Task 1
Reason: The DISTINCT/UNION/GROUP BY probes cast to `bigint` and cannot fail; the raw `xid` form the module writes inside derived tables and set operands is not probed.
Cost if wrong: Three extra statements in one probe row; a failing raw form goes through Step 3.2's ruling path.
### Old
````text
- `ConcurrencyProbes.Row_version_outcomes` (the three outcomes of §3.6): the reader's column name for `"xmin"::text::bigint` in a `RETURNING` list is `xmin`; `SELECT xmin::text::bigint + 1` succeeds and returns the value plus one; `SELECT DISTINCT xmin::text::bigint`, the same in a `UNION` and in a `GROUP BY` each succeed; `WHERE xmin = ANY($1::text[]::xid[])` with a bound `Int64[]` parameter holding the row's value returns the row, and holding only another value returns none; `ORDER BY xmin` and `WHERE xmin < $1::text::xid` fail with a SQLSTATE the row records (assert the class `42`).
````
### New
````text
- `ConcurrencyProbes.Row_version_outcomes` (the three outcomes of §3.6): the reader's column name for `"xmin"::text::bigint` in a `RETURNING` list is `xmin`; `SELECT xmin::text::bigint + 1` succeeds and returns the value plus one; `SELECT DISTINCT xmin::text::bigint`, the same in a `UNION` and in a `GROUP BY` each succeed, and so do the same three over the raw column (`SELECT DISTINCT xmin FROM t`, `SELECT xmin FROM t UNION SELECT xmin FROM t`, `SELECT xmin, count(*) FROM t GROUP BY xmin`), which is the form a derived table or a set operand carries where no read cast applies (a raw form that fails is a contrary observation, Step 3.2, and Task 28's README records the outcome either way); `WHERE xmin = ANY($1::text[]::xid[])` with a bound `Int64[]` parameter holding the row's value returns the row, and holding only another value returns none; `ORDER BY xmin` and `WHERE xmin < $1::text::xid` fail with a SQLSTATE the row records (assert the class `42`).
````

## A2 — Task 25
Reason: Bulk preparation must reuse `QueryExecutor.Prepare` and `RawSqlExecutor`'s helpers, not copy them; the run filter and the commit must cover the two extra files.
Cost if wrong: One internal refactor of `Prepare` and three `RawSqlExecutor` helpers, guarded by the existing query and `ExecuteSqlTests` suites.
### Old
````text
1. K18 (§3.3). `BulkExecutor` follows `RawSqlExecutor`'s structure rule for rule: the detector scope under the operation's name, the stream refusal, `ThrowIfFailed`, the text from the query cache (the foreign-set walk and the paging Warning as `QueryExecutor.Prepare` does them), the retrying strategy outside a transaction, the save savepoint in one batch inside one (texts from K12), the rollback to it on failure, the pending release and the replay record on success, the count clamp with its Warning, the `Information` log line and the cancellation rule. Share `RawSqlExecutor`'s savepoint and classification helpers rather than copying them where they can take the statement's text and parameter writer as arguments.
2. `ExecuteDeleteAsync` and `ExecuteUpdateAsync` in `DataQueryableExtensions` (§3.1): null checks, `ProviderOf`, the builder run once (K15), then `provider.Bulk.ExecuteAsync`. XML documentation states the tracker and foreign-key rules of §3.3 and that no concurrency token is checked or advanced (D10).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving|FullyQualifiedName~SurfaceTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): execute bulk updates and deletes"` with the four files.
````
### New
````text
1. K18 (§3.3). `BulkExecutor` follows `RawSqlExecutor`'s structure rule for rule: the detector scope under the operation's name, the stream refusal, `ThrowIfFailed`, the text from the query cache, the retrying strategy outside a transaction, the save savepoint in one batch inside one (texts from K12), the rollback to it on failure, the pending release and the replay record on success, the count clamp with its Warning, the `Information` log line and the cancellation rule.
2. The text comes through `QueryExecutor`'s own preparation, never a copy of it. Split `Prepare<TElement, TResult>` into a non-generic internal core that does the splice, the set-slot walk, the foreign-root walk, `GetOrAdd` with the entity-value checks and the paging Warning, taking the translate step as a `Func<ShapeKey, ulong[], QueryText>`; `Prepare<TElement, TResult>` passes today's `Translate<TElement, TResult>` and `BulkExecutor` passes a step that calls `QueryTranslator.Translate` and `QueryExecutor.Generate` (Task 21) and takes `BulkResult.Instance` as its shaper. No `TElement` is needed, so K18's non-generic signature stands; the existing query tests are the check that the split changed nothing.
3. `RawSqlExecutor`'s savepoint run, its rollback, the replay record and the failure classification are private today (`RunInSavepointAsync`, `RunAsync`, `MarkSent`): make them `internal` helpers that take the statement's text and a parameter writer, and call them from both executors. No logic block of `RawSqlExecutor` is copied into `BulkExecutor`; `ExecuteSqlTests` pass unedited.
4. `ExecuteDeleteAsync` and `ExecuteUpdateAsync` in `DataQueryableExtensions` (§3.1): null checks, `ProviderOf`, the builder run once (K15), then `provider.Bulk.ExecuteAsync`. XML documentation states the tracker and foreign-key rules of §3.3 and that no concurrency token is checked or advanced (D10).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving|FullyQualifiedName~Darkraise.Tests.Data.Query|FullyQualifiedName~SurfaceTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`.
Expected: PASS, every existing query and `ExecuteSqlAsync` test unedited.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): execute bulk updates and deletes"` with the six files.
````

## A3 — Task 10
Reason: Translated golden texts name the root `t0` (plan header line 100), not `d`; a scripted reader needs the `ScriptedProvider`, not `Offline()`.
Cost if wrong: None; wording only.
### Old
````text
Golden tests over `BankContext.Offline()` through `StatementsForTest`:
- `tests/Darkraise.Tests/Data/Query/RowVersionGoldenTests.cs::Equality_casts_the_parameter` (unit, A16): `db.Documents.Where(d => d.Version == v)` with a captured `uint v = 4_000_000_000` writes a predicate `"d"."xmin" = $1::text::xid` and sends the value as the `Int64` 4000000000; fails today because a `uint` value has no parameter plan (or, if it has, because the text holds a single cast).
- `RowVersionGoldenTests::Reads_cast_the_column` (unit, A16): a tracked query of `Documents`, the same with `AsNoTracking`, and `Select(d => d.Version)` each select `"d"."xmin"::text::bigint`; the select-by-key text `FindAsync` caches for `Document` selects it too; fails today for the same reason.
- `RowVersionGoldenTests::Raw_roots_select_it_themselves` (unit, A16): a non-composed `FromSql($"SELECT * FROM \"Documents\"")` read over a scripted reader whose columns lack `xmin` throws the binder's missing-column refusal naming the column `xmin`; with the column present the entity's `Version` is the scripted value.
````
### New
````text
Golden tests over `BankContext.Offline()` through `StatementsForTest` (the translator names the root `t0`, as in every translated golden text), the third over the `ScriptedProvider` of `Saving/Fakes`:
- `tests/Darkraise.Tests/Data/Query/RowVersionGoldenTests.cs::Equality_casts_the_parameter` (unit, A16): `db.Documents.Where(d => d.Version == v)` with a captured `uint v = 4_000_000_000` writes a predicate `"t0"."xmin" = $1::text::xid` and sends the value as the `Int64` 4000000000; fails today because a `uint` value has no parameter plan (or, if it has, because the text holds a single cast).
- `RowVersionGoldenTests::Reads_cast_the_column` (unit, A16): a tracked query of `Documents`, the same with `AsNoTracking`, and `Select(d => d.Version)` each select `"t0"."xmin"::text::bigint`; the select-by-key text `FindAsync` caches for `Document` selects `xmin` through the same read cast, qualified as that statement qualifies its other columns; fails today for the same reason.
- `RowVersionGoldenTests::Raw_roots_select_it_themselves` (unit, A16, on the `ScriptedProvider`, since `Offline()` never reads): a non-composed `FromSql($"SELECT * FROM \"Documents\"")` read over a scripted reader whose columns lack `xmin` throws the binder's missing-column refusal naming the column `xmin`; with the column present the entity's `Version` is the scripted value.
````

## A4 — Task 21
Reason: `StatementsForTest` generates only through `QueryExecutor.Generate`, which writes `translated.Select`; a bulk statement needs a place in `TranslatedQuery` and a branch in `Generate`.
Cost if wrong: A branch in `ContextQueryProvider` alone would also pass Task 21, but execution would then need its own second text path.
### Old
````text
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (dispatch the two terminals and the markers; the terminals join `ignoreIncludes`), `src/Darkraise/Data/ContextQueryProvider.cs` (`StatementsForTest` for a bulk terminal, only if it needs a branch)
````
### New
````text
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (dispatch the two terminals and the markers; the terminals join `ignoreIncludes`; `TranslatedQuery` gains init-only `UpdateExpression? Update` and `DeleteExpression? Delete`, its `Select` holding the translated source), `src/Darkraise/Data/QueryExecutor.cs` (`Generate` writes the translation's `Update` or `Delete` through K16's `SqlDialect.Generate` overloads when one is set, so `StatementsForTest` and execution share one text path), `src/Darkraise/Data/ContextQueryProvider.cs` (`StatementsForTest` for a bulk terminal, only if it needs a branch beyond `QueryExecutor.Generate`)
````

## A5 — Task 25
Reason: The steps (A2) change `QueryExecutor.cs` and `RawSqlExecutor.cs`, which the Files line excludes.
Cost if wrong: None; two Files entries.
### Old
````text
- Modify: `src/Darkraise/Data/DataQueryableExtensions.cs`, `src/Darkraise/Data/ContextQueryProvider.cs` (the `Bulk` accessor)
````
### New
````text
- Modify: `src/Darkraise/Data/DataQueryableExtensions.cs`, `src/Darkraise/Data/ContextQueryProvider.cs` (the `Bulk` accessor), `src/Darkraise/Data/QueryExecutor.cs` (the non-generic preparation core both executors call), `src/Darkraise/Data/RawSqlExecutor.cs` (its savepoint, replay and classification helpers made internal and shared)
````

## A6 — Task 28
Reason: The first commit would hold documentation tests whose README blocks land one commit later, and two touched files belong to no named commit.
Cost if wrong: None; it only regroups the commits.
### Old
````text
`git commit -m "test(data): extend the gate check to bulk"` with the test files; `git commit -m "docs(data): document bulk, tokens and savepoints"` with the three documents and the porting inventory; `git commit -m "chore(ci): raise the data test floors"` with the two workflow files and the two tools tests.
````
### New
````text
`git commit -m "test(data): extend the gate check to bulk"` with `GateCheckTests.cs` alone; `git commit -m "docs(data): document bulk, tokens and savepoints"` with `src/Darkraise/Data/README.md`, `src/Darkraise/Data/PORTING.md`, `CLAUDE.md`, `tools/data/efcore-inventory.txt` (if regenerated), `PortingGuide.cs`, `data-base-exit.acceptance.cs` (if changed), `QueryDocumentationTests.cs`, `SavingDocumentationTests.cs`, `ReadmeQueries.cs`, `ReadmeSaving.cs` and `BehaviourSuite.cs`, so the sample tests and the README blocks they compare land in one commit and each commit passes its own tests; `git commit -m "chore(ci): raise the data test floors"` with the two workflow files and the two tools tests.
````

## A7 — Task 24
Reason: `Setter_rules` names no source for the builder with no `SetProperty`, and the keyed form now reaches the dialect's own message, so B4 must be asserted for both forms.
Cost if wrong: One extra assertion in one test; no code beyond the check Task 24 already writes.
### Old
````text
- `BulkRefusalTests::Setter_rules` (unit, A5): a builder with no `SetProperty` throws `InvalidOperationException` B4; `Balance` set twice throws B5 with `Account.Balance`; `SetProperty(d => d.Version, 1u)` on documents throws B6 with `Document.Version`.
````
### New
````text
- `BulkRefusalTests::Setter_rules` (unit, A5): a builder with no `SetProperty` throws `InvalidOperationException` B4 over a direct source (`Accounts.Where(a => a.Status == s)`) and over a keyed one (`Accounts.Where(a => a.Branch.Name == n)`), each message exactly B4 and never the dialect's `"A bulk update sets at least one column."` (the check runs in `Translation.Bulk` before the statement is classified, so both forms meet it); `Balance` set twice throws B5 with `Account.Balance`; `SetProperty(d => d.Version, 1u)` on documents throws B6 with `Document.Version`.
````
