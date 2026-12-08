# Review record: 2026-12-07-data-grouping-subqueries

Plan: docs/dforge/plans/2026-12-07-data-grouping-subqueries.md
Retained: 2026-12-07

Review depth: full (task-risk:14)
Final review: note — in progress at HEAD 66d89005b, MERGE_BASE c0ac0c1f6 (the run's base feat/data-grouping-subqueries): depth full recorded; step 0 done (ruling above: gates 1-4 and 9 green, 5 and 6 not run without a push, [ci] items for the two ci-mirror commands failing on the ruled set only); step 0.2 ui-proof ok (gate off). Next: step 0.5 QA (35 test statements, timer 3600 s, qa-files begin first), step 1 review-package + lens-route + judge-opus primary + integration check in a temporary detached worktree (ci-mirror did not pass, so it runs; compare failing lines with a MERGE_BASE run), step 2 external round (agy-gate, codex-gate), then dedupe and the fix wave
Final review: note — step 1 reports in the workspace: final-review-report.md (0 Critical, 4 Important, 4 Minor), lens-security (0), lens-silent-failures (1 Minor), lens-test-quality (1 Important, 4 Minor), lens-code-quality (1 Important, 5 Minor); external round produced no list (one list, no dedupe); QA dispatched in the background (timer 3600 s started with it); the fix wave waits for QA's report, then triages every finding of those five reports plus the two [ci] items
Acceptance QA: complete — 35 pass, 0 fail, 0 flaky, 0 cannot-test, 0 demo
Final review: note — QA committed acceptance tests up to ad5925122 (24 server rows added to BehaviourSuite.All, JIT and NativeAOT 462/462 each), so the CI floors of 15a562de1 (360 Linux, 214 Windows) sit below the new totals: the fix wave raises them with the QA rows (24 x 2 on Linux, 24 x 1 on Windows) and re-pins tools/tests; QA read A2 as over orders that have a customer (the unfiltered GroupBy(o => o.Customer.Name) adds a NULL-name group): a finding for triage
Final review: note — fix wave in progress (FIX_BASE ad5925122): committed 253357c8b (UNION ALL roots numbered + golden rows + server row Query_collections_Concatenated), 27b1d8a25 (result selector reads group elements; golden + per-group server compare), 7931ecf6d (paged GroupBy source checked over the whole subtree), 24e50bed2 (null captured query composed on: slot evaluates to null, M14), and the depth bound, set-slot removal and one-collection split Warning commits after it. Verified before committing: Darkraise.Tests.Data 3046 total 0 failed 73 skipped; BehaviourSuiteTests with postgres-14/18 464/464; NativeAOT publish no warning, 464 passed = JIT; tools/tests workflow modules 98 OK; servers down, AOT dir removed. Uncommitted, still to commit in this order: refactor RowIdentity validation (ProjectionPlan.cs, ProjectionShaper.cs, CollectionShapingTests.cs); docs (QueryCache.cs capacity/Evictions, QueryMetrics.cs, README 580 cache and 648 Joins hunks); test wrapped sequences + Contains(null) (SubqueryGoldenTests remaining hunks); test refusal messages (Grouping, EntityEquality, CollectionProjection, SetOperation, DateMember goldens); test gate check (GateCheckTests: Led.Order sentinel, 5 cases, §3.10); chore(ci) floors 410/239/13 with Python pins. Partial staging: use context hunks (-U3) or an intermediate file, never -U0 (it misplaced a hunk once; redone). Then write final-fix-report.md (rejections: Splice_shapes_in_the_cache pins spec §3.7 bookkeeping; A2 QA reading matches the spec's "over orders that have a customer"; A18 foreign; [ci] items ruled set; RowIdentity factories for the other plan members not added, they are checked in the shaper constructors before any row; gate check narrowing recorded as a ruling), suite-run the integration check, scoped re-review over ad5925122..HEAD, ci-mirror, gates, retained lines, clean line, finishing.
final review lens code-quality — 0 Critical, 1 Important, 5 Minor; fixed 6, rejected 0; parts docs-comments=5,type-design=1
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 1 Minor; fixed 1, rejected 0
final review lens test-quality — 0 Critical, 1 Important, 4 Minor; fixed 4, rejected 1
Test ratio: 11181 test / 5248 code lines (c0ac0c1..b5ebdf4)
Final review: clean (commits c0ac0c1f6..b5ebdf418)

## Amendments

## A1 — Task 8
Reason: The existing `group-by` refusal row breaks once `GroupBy` translates, and `Bind` lives in a file Task 8 does not list.
Cost if wrong: Task 8 ends red or edits an unlisted test.
### Old
````text
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (the `GroupBy` case, `GroupingElement`, the grouping state), `QueryTranslator.Wrapping.cs` (`Current`, `Wrap`, `State`)
````
### New
````text
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (the `GroupBy` case, `GroupingElement`, the grouping state, M1 for a query that returns rows while its element is still a `GroupingElement`), `QueryTranslator.Wrapping.cs` (`Current`, `Wrap`, `State`), `QueryTranslator.Projections.cs` (`Bind` asks the group binder)
- Modify (superseded refusal only): `tests/Darkraise.Tests/Data/Query/OperatorGoldenTests.cs`, the `group-by` refusal row (`Patrons(s).GroupBy(p => p.Age)` under `ToList`): it stays refused and expects the reason M1 after the printed subexpression the refusal names, in place of `"GroupBy is not supported by Darkraise.Data queries."`. `data-linq-queries.acceptance.cs` asserts only that its `GroupBy` refusal message contains `"GroupBy"` and stays unedited.
````

## A2 — Task 9
Reason: The terminal `CountAsync` writes `COUNT(*)` with no cast (`OperatorGoldenTests` `distinct-count`); only a count inside a select or a subquery is `::integer`.
Cost if wrong: one golden string.
### Old
````text
- `GroupingGoldenTests::Terminals_over_groups` (A4): `GroupBy(k).Select(…).CountAsync()` writes `SELECT COUNT(*)::integer FROM (SELECT … GROUP BY …) AS "t1"`; `GroupBy(k).CountAsync()`, `LongCountAsync()`, `AnyAsync()`, `AllAsync(g => g.Count() > 1)` and `GroupBy(k).Where(g => g.Count() > 1).CountAsync()` read a derived table of the key columns (with the `HAVING` inside it).
````
### New
````text
- `GroupingGoldenTests::Terminals_over_groups` (A4): `GroupBy(k).Select(…).CountAsync()` writes `SELECT COUNT(*) FROM (SELECT … GROUP BY …) AS "t1"` (the existing terminal form, as `OperatorGoldenTests`' `distinct-count` writes it; `::integer` belongs to a count inside a select or a subquery, not to the terminal); `GroupBy(k).CountAsync()`, `LongCountAsync()`, `AnyAsync()`, `AllAsync(g => g.Count() > 1)` and `GroupBy(k).Where(g => g.Count() > 1).CountAsync()` read a derived table of the key columns (with the `HAVING` inside it).
````

## A3 — Task 10
Reason: `Apply` references the deleted `ExpressionTranslator.Subqueries`, and `data-linq-queries.acceptance.cs` asserts that a form Task 10 translates is refused.
Cost if wrong: Task 10 does not compile, or fails on an unlisted file.
### Old
````text
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs` (re-entrant `Translate`, `RefuseSubqueries` and `Subqueries` deleted), `QueryTranslator.Projections.cs` (`Bind` asks `BindSequence`), `QueryTranslator.Joins.cs` (`InnerQuery` without `setRoot`)
- Test: `tests/Darkraise.Tests/Data/Query/SubqueryGoldenTests.cs`; Modify (superseded refusals only): `JoinGoldenTests.cs`, `OperatorGoldenTests.cs`, `NavigationGoldenTests.cs`, `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs` (re-entrant `Translate`, `RefuseSubqueries` and `Subqueries` deleted), `QueryTranslator.Projections.cs` (`Bind` asks `BindSequence`), `QueryTranslator.Joins.cs` (`InnerQuery` without `setRoot`), `QueryTranslator.cs` (`Apply`: a `DbSet<T>` slot is a root without the `setRoots` guard; a slot whose value type is another `IQueryable` stays refused, with the interim reason `"a captured query cannot be read as a subquery."` in place of the deleted `ExpressionTranslator.Subqueries`, until Task 14 splices it)
- Test: `tests/Darkraise.Tests/Data/Query/SubqueryGoldenTests.cs`; Modify (superseded refusals only): `JoinGoldenTests.cs`, `OperatorGoldenTests.cs`, `NavigationGoldenTests.cs`, `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs`, `tests/Darkraise.Tests/Data/data-linq-queries.acceptance.cs` (in `a4_last_and_a_second_set_are_refused` the `second` form, `shop.Patrons.Where(p => shop.Visits.Any(…))`, translates and leaves the test; the `capturedSet` form stays refused and its `"subquer"` assertion holds with the interim reason). The rows of captured `IQueryable` values (`JoinGoldenTests`' `composed` and `typed`, `OperatorGoldenTests`' `captured-queryable`) expect the interim reason.
````

## A4 — Task 14
Reason: Once spliced, four existing captured-query refusals translate, and splicing leaves `Apply`'s interim refusal unreachable.
Cost if wrong: the risk-3 task ends red on files outside its list.
### Old
````text
- Modify: `src/Darkraise/Data/Query/QueryCache.cs` (splice shapes), `src/Darkraise/Data/QueryExecutor.cs` (`Prepare`), `src/Darkraise/Data/ContextQueryProvider.cs` (`StatementsForTest`, `TranslateForTest`)
- Test: `tests/Darkraise.Tests/Data/Query/CapturedQueryTests.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/Query/QueryCache.cs` (splice shapes), `src/Darkraise/Data/QueryExecutor.cs` (`Prepare`), `src/Darkraise/Data/ContextQueryProvider.cs` (`StatementsForTest`, `TranslateForTest`), `src/Darkraise/Data/Query/QueryTranslator.cs` (`Apply`'s interim refusal of an `IQueryable` slot deleted: after the splice no such slot reaches the translator)
- Test: `tests/Darkraise.Tests/Data/Query/CapturedQueryTests.cs`; `Splices_and_shares_a_text` also holds `Customers.SelectMany(c => composed)`, with `IQueryable<Order> composed = ledger.Orders.Where(o => o.Total > t)`, translating through `StatementsForTest` with `t` among its values
- Modify (superseded refusals only; each form translates now and leaves its refusal list): `JoinGoldenTests.cs` (`composed` and `typed`), `OperatorGoldenTests.cs` (`captured-queryable`), `tests/Darkraise.Tests/Data/data-linq-queries.acceptance.cs` (`capturedSet` in `a4_last_and_a_second_set_are_refused`), `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs` (the form `SelectMany(c => composed.Where(o => o.CustomerId == c.Id))`, with the array's index checks adjusted)
````

## A5 — Task 16
Reason: `data-relationships.acceptance.cs` asserts that `o.Customer == someone` fails before any I/O, and Task 16 makes it translate.
Cost if wrong: Task 16's Step 4 fails.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Query/EntityEqualityGoldenTests.cs`; Modify (superseded refusal only): `tests/Darkraise.Tests/Data/Query/NavigationGoldenTests.cs` (the row that expects `o.Customer == customer` to throw)
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Query/EntityEqualityGoldenTests.cs`; Modify (superseded refusals only): `tests/Darkraise.Tests/Data/Query/NavigationGoldenTests.cs` (the row that expects `o.Customer == customer` to throw) and `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs` (the form `db.Set<RqShop.Order>().Where(o => o.Customer == someone)` leaves the refusal array, with the array's index checks adjusted)
````

## A6 — Task 18
Reason: `data-relationships.acceptance.cs` asserts that a paged navigation `SelectMany` inner is refused, and Task 18 makes it translate.
Cost if wrong: Task 18 fails, caught only at the next full-suite check.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Query/JoinPositionGoldenTests.cs`; Modify (superseded refusal only): the `SelectMany` inner with `Take` row of `JoinGoldenTests.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Query/JoinPositionGoldenTests.cs`; Modify (superseded refusals only): the `SelectMany` inner with `Take` row of `JoinGoldenTests.cs`, and in `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs` the form `db.Set<RqShop.Customer>().SelectMany(c => c.Orders.OrderBy(o => o.Id).Take(1))`, which leaves the refusal array (with the array's index checks adjusted)
````

## A7 — Header
Reason: K5 names Task 19 for `CollectionElement`, but only Task 20 touches the projection translator.
Cost if wrong: no task builds the record, or Task 19 strays outside its files.
### Old
````text
- **K5 Translator state and elements** (Tasks 8, 19). `Translation` gains the current select's `GROUP BY` expressions and `HAVING` predicate; `Current` writes them into the `SelectExpression`, `Wrap` moves them into the derived table and clears them, `State`/`Save`/`Restore` carry them. `sealed record GroupingElement(Element Key, Element Rows, MethodCallExpression Source) : Element` (§3.2). `sealed record CollectionElement(SqlExpression[] Owner, SequenceSteps Steps, CollectionKind Kind, Type ResultType, bool Single) : Element` (`Single` for an entity-valued `First`/`FirstOrDefault`), with the source it starts at (a navigation, a skip navigation or a `GroupingElement`) held beside the steps. `Translation.Result` joins every `CollectionElement` the final element carries (Task 20), after wrapping the select when it pages.
````
### New
````text
- **K5 Translator state and elements** (Tasks 8, 20). `Translation` gains the current select's `GROUP BY` expressions and `HAVING` predicate; `Current` writes them into the `SelectExpression`, `Wrap` moves them into the derived table and clears them, `State`/`Save`/`Restore` carry them (Task 8). `sealed record GroupingElement(Element Key, Element Rows, MethodCallExpression Source) : Element` (§3.2, Task 8). `sealed record CollectionElement(SqlExpression[] Owner, SequenceSteps Steps, CollectionKind Kind, Type ResultType, bool Single) : Element` (`Single` for an entity-valued `First`/`FirstOrDefault`), with the source it starts at (a navigation, a skip navigation or a `GroupingElement`) held beside the steps, declared by Task 20 in `QueryTranslator.Collections.cs`. `Translation.Result` joins every `CollectionElement` the final element carries (Task 20), after wrapping the select when it pages.
````

## A8 — Task 20
Reason: Task 20 is the only producer of K12 and `CollectionElement`, yet it lists them as consumed and leaves out the files K12 changes.
Cost if wrong: M13 is never logged, or is logged through `IncludeWarning`.
### Old
````text
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Projections.cs` (`Build` carries a `CollectionElement`; `Plan` writes K9; `RefuseCollections` and `CollectionsLater` deleted), `QueryTranslator.Wrapping.cs` (`Result` joins the carried collections)
- Test: `tests/Darkraise.Tests/Data/Query/CollectionProjectionGoldenTests.cs`; Modify (superseded refusals only): `NavigationGoldenTests.cs`, `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs`

**Interfaces:**
- Consumes: K5 (`CollectionElement`), K8, K9, K11 (M13, M15), K12.
- Produces: the carried-collection join at `Result` (used by Tasks 21 and 22).
````
### New
````text
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Projections.cs` (`Build` carries a `CollectionElement`; `Plan` writes K9; `RefuseCollections` and `CollectionsLater` deleted), `QueryTranslator.Wrapping.cs` (`Result` joins the carried collections), `QueryTranslator.cs` (`TranslatedQuery.CollectionWarning`), `src/Darkraise/Data/Query/QueryCache.cs` (`QueryText.CollectionWarning`, `ClaimCollectionWarning`), `src/Darkraise/Data/QueryExecutor.cs` (`Prepare` logs the claimed warning after the include warning)
- Test: `tests/Darkraise.Tests/Data/Query/CollectionProjectionGoldenTests.cs`; Modify (superseded refusals only): `NavigationGoldenTests.cs`, `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs`

**Interfaces:**
- Consumes: K5 (the grouping state), K8, K9, K11 (M13, M15).
- Produces: K5's `CollectionElement` (declared in `QueryTranslator.Collections.cs`), K12, and the carried-collection join at `Result` (used by Tasks 21 and 22).
````

## A9 — Task 20
Reason: Spec A21 fixes the golden text as `rn <= 1`, and the module writes `First`'s bound as the literal `1` (`LIMIT 1`).
Cost if wrong: one golden string.
### Old
````text
- `CollectionProjectionGoldenTests::One_element` (A21): `Select(c => new { c.Name, Latest = c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault() })` joins the numbered table on `rn <= $1` with the value `1` and plans `Latest` as an optional entity; `First()` writes the same text and plan.
````
### New
````text
- `CollectionProjectionGoldenTests::One_element` (A21): `Select(c => new { c.Name, Latest = c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault() })` joins the numbered table on `"rn" <= 1`, a literal as a `First` terminal's `LIMIT 1` is, with no parameter for it (`Numbered` numbers the derived table for an element read by `First`/`FirstOrDefault` even though the steps do not page), and plans `Latest` as an optional entity; `First()` writes the same text and plan.
````

## A10 — Task 22
Reason: The entity-valued `First` join comes from the same builder as Task 20's, so it writes the same literal form (A9).
Cost if wrong: two golden tests disagree for one builder call.
### Old
````text
- `GroupElementGoldenTests::Top_per_group` (A23): `Orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count(), Top = g.OrderByDescending(o => o.Total).Take(2).ToList(), Best = g.OrderByDescending(o => o.Total).First(), BestTotal = g.OrderByDescending(o => o.Total).First().Total })` writes one statement: the grouped select as a derived table (`"c0"` the key, `"c1"` the count); two `LEFT JOIN`s to the replayed `"Order"` numbered `ROW_NUMBER() OVER (PARTITION BY "CustomerId" ORDER BY "Total" DESC, "Id")`, each `ON ("c0" = key OR ("c0" IS NULL AND key IS NULL)) AND "rn" <= $n` with the values `2` and `1`; and `(SELECT … FROM "Order" … WHERE <key equal, NULLs matching> ORDER BY "Total" DESC LIMIT 1)` for `BestTotal`; ordered by the derived table's key columns, then each join's row number.
````
### New
````text
- `GroupElementGoldenTests::Top_per_group` (A23): `Orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count(), Top = g.OrderByDescending(o => o.Total).Take(2).ToList(), Best = g.OrderByDescending(o => o.Total).First(), BestTotal = g.OrderByDescending(o => o.Total).First().Total })` writes one statement: the grouped select as a derived table (`"c0"` the key, `"c1"` the count); two `LEFT JOIN`s to the replayed `"Order"` numbered `ROW_NUMBER() OVER (PARTITION BY "CustomerId" ORDER BY "Total" DESC, "Id")`, each `ON ("c0" = key OR ("c0" IS NULL AND key IS NULL))` and then `AND "rn" <= $n` with the value `2` for `Top`, `AND "rn" <= 1` (a literal, as Task 20's one element writes it) for `Best`; and `(SELECT … FROM "Order" … WHERE <key equal, NULLs matching> ORDER BY "Total" DESC LIMIT 1)` for `BestTotal`; ordered by the derived table's key columns, then each join's row number.
````

## A11 — Task 1
Reason: Steps 3.1 and 3.3 may change files beyond the four the commit names.
Cost if wrong: a scope finding, or a count test left unchanged.
### Old
````text
`git commit -m "feat(data): add collection builders"` with the four files.
````
### New
````text
`git commit -m "feat(data): add collection builders"` with the four files, plus any test of the server-less row count Step 3.3 updated and the navigation accessor if Step 3.1 exposed its collection creation.
````

## A12 — Task 16
Reason: "`(object)line`-style" can be read as the next row's case, which spec §3.10 gives a different exception.
Cost if wrong: one row asserts the wrong exception, or two rows test one path.
### Old
````text
- `EntityEqualityGoldenTests::Refusals` (A27): `o.Customer == (object)line`-style operands of two entity types, two `OrderView`s compared, `list.Contains(o.Customer)` over a `List<Customer>` value, `OrderBy(o => o.Customer)` and `Join(…, o => o.Customer, c => c, …)` each throw `NotSupportedException` before a connection is rented; a captured value typed `object` holding a `Line` compared with `o.Customer` throws `InvalidOperationException`; `TextsPerShape` is unchanged after each.
````
### New
````text
- `EntityEqualityGoldenTests::Refusals` (A27): operands of two entity types known from the tree (`ledger.Lines.Where(l => (object)l.Order == (object)l.Order.Customer)`, and a captured variable statically typed `Line` compared as `(object)o.Customer == (object)line`), two `OrderView`s compared, `list.Contains(o.Customer)` over a `List<Customer>` value, `OrderBy(o => o.Customer)` and `Join(…, o => o.Customer, c => c, …)` each throw `NotSupportedException` before a connection is rented; a captured variable statically typed `object` holding a `Line` compared with `o.Customer` (the entity type is known only from the other operand, the mismatch only from the runtime value) throws `InvalidOperationException`; `TextsPerShape` is unchanged after each.
````
