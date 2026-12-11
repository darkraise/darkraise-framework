# Review record: 2026-12-03-data-linq-queries

Plan: docs/dforge/plans/2026-12-03-data-linq-queries.md
Retained: 2026-12-05

Review depth: full (spec,task-risk:6)
Acceptance QA: complete — 34 pass, 0 fail, 0 flaky, 0 cannot-test, 2 demo
Final review: scoped re-review dispatched (6a98a5029..54621c4e5, judge-sonnet-high) and the integration check started at 54621c4e5
final review lens security — 0 Critical, 0 Important, 1 Minor; fixed 1, rejected 0
final review lens silent-failures — 0 Critical, 1 Important, 1 Minor; fixed 2, rejected 0
final review lens test-quality — 0 Critical, 2 Important, 6 Minor; fixed 7, rejected 0
final review lens code-quality — 0 Critical, 1 Important, 9 Minor; fixed 10, rejected 0; parts lang-csharp=1,type-design=2,docs-comments=7,lang-python=0
Test ratio: 12455 test / 6784 code lines (f11061a..54621c4)
Final review: clean (commits f11061a..54621c4)

## Amendments

## A1 — Task 1
Reason: Step 3.2 creates C10's `QueryModel.cs`, which Files does not list.
Cost if wrong: none.
### Old
````text
- Create: `tests/Darkraise.Data.Testing/Query/QueryProbes.cs`
````
### New
````text
- Create: `tests/Darkraise.Data.Testing/Query/QueryProbes.cs`
- Create: `tests/Darkraise.Data.Testing/Query/QueryModel.cs` (C10 in full)
````

## A2 — Task 1
Reason: Step 3.3 edits the tracked plan file, and the commit does not stage it.
Cost if wrong: one extra file in the commit.
### Old
````text
git add src/Darkraise/Data/Query/ScalarRead.cs tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Query
````
### New
````text
git add src/Darkraise/Data/Query/ScalarRead.cs tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Query
git add -f docs/dforge/plans/2026-12-03-data-linq-queries.md
````

## A3 — Task 3
Reason: `Generate` is in `Darkraise.Data.Sql` and may not name `Providers.Postgres` (G5); C1 defines the hooks it should call.
Cost if wrong: none.
### Old
````text
2. Every expression of the outermost select list has a derived store type (column: the model's; arithmetic and functions: the kind's written type after operand casts; `COALESCE`/`CASE`: their branches'); it is cast to the kind's written type and aliased (a column to its own name) when `PostgresTypeNames.Reads(kind, storeType)` is false; derived tables write no select-list cast.
````
### New
````text
2. Every expression of the outermost select list has a derived store type (column: the model's; arithmetic and functions: the kind's written type after operand casts; `COALESCE`/`CASE`: their branches'); it is cast to `WrittenType(kind)` and aliased (a column to its own name) when the dialect's `Reads(kind, storeType)` hook (C1; `PostgresSqlDialect` implements both over `PostgresTypeNames`) is false; derived tables write no select-list cast. `SqlDialect` never names `PostgresTypeNames` (G5).
````

## A4 — Task 3
Reason: Task 3's parenthesised select-list item contradicts Task 11's golden `SELECT "t0"."Id", "t0"."Age" * $1 FROM …`.
Cost if wrong: one golden string in each of Tasks 3 and 11.
### Old
````text
- `…::Select_list_casts` (unit, theory over the outermost projection): a column Int32/`numeric` → `"t0"."Units"::integer AS "Units"`; a text enum in a `character varying(20)` column (`Tier`) → uncast; a text enum in the PostgreSQL enum column `mood` (`Mood`) → `"t0"."Mood"::text AS "Mood"`; a DateTime/`date` column → `"t0"."Day"::timestamp without time zone AS "Day"`; `"t0"."Units" + $1` (Int32, `numeric` column) → `("t0"."Units"::integer + $1)` in the list with no outer cast; a `COALESCE` of two `numeric` Int32 columns → each operand cast to `integer`; inside a derived table no select-list cast is written (`"t0"."Units" AS "c0"`).
````
### New
````text
- `…::Select_list_casts` (unit, theory over the outermost projection): a column Int32/`numeric` → `"t0"."Units"::integer AS "Units"`; a text enum in a `character varying(20)` column (`Tier`) → uncast; a text enum in the PostgreSQL enum column `mood` (`Mood`) → `"t0"."Mood"::text AS "Mood"`; a DateTime/`date` column → `"t0"."Day"::timestamp without time zone AS "Day"`; `"t0"."Units" + $1` (Int32, `numeric` column) → `"t0"."Units"::integer + $1` in the list, with no outer cast and no outer parentheses (a select-list item, like a `WHERE` predicate, is written without outer parentheses, as Task 11's `"t0"."Age" * $1`); a `COALESCE` of two `numeric` Int32 columns → each operand cast to `integer`; inside a derived table no select-list cast is written (`"t0"."Units" AS "c0"`).
````

## A5 — Task 7
Reason: C6's `TranslatedQuery` carries a `ProjectionPlan`, so the type must exist when Task 7 builds.
Cost if wrong: three small records are written two tasks early.
### Old
````text
- Create: `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/QueryPrinter.cs`
- Modify: `src/Darkraise/Data/ContextQueryProvider.cs` (`TranslateForTest`)
- Test: `tests/Darkraise.Tests/Data/Query/OperatorGoldenTests.cs`

**Interfaces:**
- Consumes: C1, C4. Produces: C6 (operators of §3.5; Tasks 8–11 add expression forms).
````
### New
````text
- Create: `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/QueryPrinter.cs`
- Create: `src/Darkraise/Data/Query/ProjectionPlan.cs` (C7's `ProjectionPlan`, `EntityProjection`, `ScalarProjection` and `NewProjection` records, which C6's `TranslatedQuery` carries; this task produces `EntityProjection` for entity results and `ScalarProjection` for the aggregate and test terminals; Task 11 adds the `Select` translation)
- Modify: `src/Darkraise/Data/ContextQueryProvider.cs` (`TranslateForTest`)
- Test: `tests/Darkraise.Tests/Data/Query/OperatorGoldenTests.cs`

**Interfaces:**
- Consumes: C1, C4. Produces: C6 (operators of §3.5; Tasks 8–11 add expression forms) and C7's `ProjectionPlan` records.
````

## A6 — Task 8
Reason: Task 7 already translates basic lambda bodies inside `QueryTranslator`; Task 8 must move them, not duplicate them.
Cost if wrong: none.
### Old
````text
1. `ExpressionTranslator` maps the §3.6 forms to C1 nodes. Each SQL expression carries a mapping (kind, store type, enum storage) passed through `COALESCE`, `CASE`, derived columns and `Nullable` conversions; a parameter takes the mapping of what it is compared with, combined with or tested against (R9).
````
### New
````text
1. `ExpressionTranslator` takes over the lambda-body translation Task 7 wrote inside `QueryTranslator` (moved, not copied: `QueryTranslator` keeps the operator chain and calls `ExpressionTranslator` for every lambda body) and maps the §3.6 forms to C1 nodes. Each SQL expression carries a mapping (kind, store type, enum storage) passed through `COALESCE`, `CASE`, derived columns and `Nullable` conversions; a parameter takes the mapping of what it is compared with, combined with or tested against (R9).
````

## A7 — Task 8
Reason: `local > utc2` has no lambda parameter, so it is one `bool` slot; and the driver's `Local` refusal fires after `RentAsync`, which breaks spec §3.6's "before any I/O".
Cost if wrong: the message is the module's, not the driver's, word for word.
### Old
````text
- `…::DateTime_kinds` (unit, R7): `p.Created > local` (a `Local` value) and `p.Stamp > utc` and `p.Day > utc` throw C8's `ArgumentException` naming the column at translation of the values (before a connection is rented); `p.Created > utc` and `p.Day > unspecified` pass; a `DateTime` parameter compared with no column (`Select(p => local > utc2)`) is written by its `Kind`, and a `Local` one fails with the driver's `ArgumentException` before a connection is rented.
````
### New
````text
- `…::DateTime_kinds` (unit, R7): `p.Created > local` (a `Local` value) and `p.Stamp > utc` and `p.Day > utc` throw C8's `ArgumentException` naming the column from `ParameterPlan.Check` (before a connection is rented; `TranslateForTest` runs every plan's `Check` before writing); `p.Created > utc` and `p.Day > unspecified` pass; a `DateTime` parameter compared with no column (`Select(p => p.IsActive ? a : b)` over two captured `DateTime`s, so both reach SQL as parameters: `CASE WHEN "t0"."IsActive" THEN $1 ELSE $2 END`, uncast) is written by its `Kind`, and with `a` of `Kind` `Local`, `ParameterPlan.Check` throws `ArgumentException` (message: the printed source, then that a `DateTime` of `Kind` `Local` cannot be sent and must be converted with `ToUniversalTime()` or given `Kind` `Unspecified`) before a connection is rented.
````

## A8 — Task 10
Reason: `p.Rank > 1` does not compile (`Status?` against an `int` literal other than 0).
Cost if wrong: none.
### Old
````text
- `tests/Darkraise.Tests/Data/Query/NullSemanticsGoldenTests.cs::Rewrites` (unit, theory, A1, A3 golden part): `p.Nickname == x` with `x` null → `"t0"."Nickname" IS NULL` and with `x` set → `"t0"."Nickname" = $1` (two texts); `p.Nickname == p.Name` (one nullable) → `"t0"."Nickname" = "t0"."Name"` under a predicate and two-valued forms elsewhere; `p.Nickname == p.Alias` (two nullable) → `("t0"."Nickname" = "t0"."Alias" OR ("t0"."Nickname" IS NULL AND "t0"."Alias" IS NULL))`; `!=` → `(a <> b OR a IS NULL OR b IS NULL) AND NOT (a IS NULL AND b IS NULL)` forms with the terms for a non-nullable operand left out; `!(p.Rank > 1)` → `NOT (COALESCE("t0"."Rank" > $1, FALSE))`; `All(p => p.Nickname.StartsWith("a"))` → `NOT EXISTS (… WHERE NOT (COALESCE(… LIKE $1, FALSE)))`; `p.Name.StartsWith(nullString)` → `FALSE`; `!list.Contains(p.Rank)` with and without a null element; a projected `bool` (`Select(p => p.Rank > 1)`) → `COALESCE(…, FALSE)`; comparisons written before `IS NULL` terms.
````
### New
````text
- `tests/Darkraise.Tests/Data/Query/NullSemanticsGoldenTests.cs::Rewrites` (unit, theory, A1, A3 golden part): `p.Nickname == x` with `x` null → `"t0"."Nickname" IS NULL` and with `x` set → `"t0"."Nickname" = $1` (two texts); `p.Nickname == p.Name` (one nullable) → `"t0"."Nickname" = "t0"."Name"` under a predicate and two-valued forms elsewhere; `p.Nickname == p.Alias` (two nullable) → `("t0"."Nickname" = "t0"."Alias" OR ("t0"."Nickname" IS NULL AND "t0"."Alias" IS NULL))`; `!=` → `(a <> b OR a IS NULL OR b IS NULL) AND NOT (a IS NULL AND b IS NULL)` forms with the terms for a non-nullable operand left out; `!(p.Rank > Status.Bronze)` → `NOT (COALESCE("t0"."Rank" > $1, FALSE))` with value `1`; `All(p => p.Nickname.StartsWith("a"))` → `NOT EXISTS (… WHERE NOT (COALESCE(… LIKE $1, FALSE)))`; `p.Name.StartsWith(nullString)` → `FALSE`; `!list.Contains(p.Rank)` with and without a null element; a projected `bool` (`Select(p => p.Rank > Status.Bronze)`) → `COALESCE(…, FALSE)`; comparisons written before `IS NULL` terms.
````

## A9 — Task 11
Reason: Task 7 now creates `ProjectionPlan.cs` (A7).
Cost if wrong: none.
### Old
````text
- Create: `src/Darkraise/Data/Query/ProjectionPlan.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/ExpressionTranslator.cs`
- Test: `tests/Darkraise.Tests/Data/Query/ProjectionGoldenTests.cs`

**Interfaces:**
- Consumes: C6. Produces: C7's `ProjectionPlan`.
````
### New
````text
- Modify: `src/Darkraise/Data/Query/ProjectionPlan.cs` (created by Task 7), `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/ExpressionTranslator.cs`
- Test: `tests/Darkraise.Tests/Data/Query/ProjectionGoldenTests.cs`

**Interfaces:**
- Consumes: C6, C7's `ProjectionPlan` records (Task 7). Produces: the `Select` translation into `ProjectionPlan`s (`NewProjection` and projected scalars).
````

## A10 — Task 14
Reason: Spec A8 requires no retention while the shape is cached; only a bare `ShapeKey` is tested.
Cost if wrong: one more scripted-source test.
### Old
````text
- `…::Translation_failures_open_nothing` (unit, A4): a refused query, an unknown entity type and a wrong `DateTime` `Kind` throw before any connection is rented (`ScriptedSource.Rented` 0).
````
### New
````text
- `…::Translation_failures_open_nothing` (unit, A4): a refused query, an unknown entity type and a wrong `DateTime` `Kind` throw before any connection is rented (`ScriptedSource.Rented` 0).
- `…::Cached_shape_keeps_no_value` (unit, A8): in a non-inlined helper, a context over the scripted source runs `Patrons.Where(p => p.Name == holder.Name).ToListAsync()` with `holder` a captured object, records weak references to `holder` and the context, and drops both; after `GC.Collect()`, `GC.WaitForPendingFinalizers()` and `GC.Collect()`, both weak references are dead while a fresh `QueryShop` over the same options still reports the shape (`GetQueries().ShapeCount` ≥ 1).
````

## A11 — Task 15
Reason: Step 3.3 adds a flag to `QueryText`, which lives in `Query/QueryCache.cs`.
Cost if wrong: none.
### Old
````text
- Modify: `src/Darkraise/Data/QueryExecutor.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/QueryExecutor.cs`
- Modify: `src/Darkraise/Data/Query/QueryCache.cs` (`QueryText`'s once-only paging-Warning flag, set with `Interlocked`)
````

## A12 — Task 18
Reason: Step 3.2 and the commit touch `src` and the goldens, which Files does not list.
Cost if wrong: none.
### Old
````text
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
````
### New
````text
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify (only for a translator gap the server shows): the `src/Darkraise/Data/Query/*.cs` file holding the gap and the matching `tests/Darkraise.Tests/Data/Query/*GoldenTests.cs`
````

## A13 — Task 18
Reason: Spec A6's "both return LINQ to Objects' rows" is executed nowhere.
Cost if wrong: one more behaviour row, counted by Task 24.
### Old
````text
- `…::Negative_paging` (integration, A30): `Take(-1)` returns no rows and `Skip(-1)` skips none, with no server error.
- `…::Sees_uncommitted_rows` (integration, A21): inside a user transaction a query returns a row the transaction inserted.

- [ ] **Step 2: Run test to verify it fails**

Run: with the servers up, the behaviour rows (Global Constraints) named `Operators_match_linq,Wrapped_queries_match_linq,Null_semantics_match_linq,Negative_paging,Sees_uncommitted_rows`.
````
### New
````text
- `…::Negative_paging` (integration, A30): `Take(-1)` returns no rows and `Skip(-1)` skips none, with no server error.
- `…::Sees_uncommitted_rows` (integration, A21): inside a user transaction a query returns a row the transaction inserted.
- `…::Repeated_closures_match_linq` (integration, A6): `q.Where(p).Where(p)` (one closure) and then `q.Where(p1).Where(p2)` (two closures of one lambda, different captured values) each return the rows LINQ to Objects returns (rows only: the cache hit is asserted by Tasks 5 and 6, since concurrent behaviour rows share the model's cache).

- [ ] **Step 2: Run test to verify it fails**

Run: with the servers up, the behaviour rows (Global Constraints) named `Operators_match_linq,Wrapped_queries_match_linq,Null_semantics_match_linq,Negative_paging,Sees_uncommitted_rows,Repeated_closures_match_linq`.
````

## A14 — Task 19
Reason: Step 3.1 and the commit touch `src` and the goldens, which Files does not list.
Cost if wrong: none.
### Old
````text
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
````
### New
````text
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify (only for a translator gap the server shows): the `src/Darkraise/Data/Query/*.cs` file holding the gap and the matching `tests/Darkraise.Tests/Data/Query/*GoldenTests.cs`
````

## A15 — Task 19
Reason: `Tier` is `character varying(20)` and is uncast (Task 3); A22's select-list cast case is the enum-typed `Mood`.
Cost if wrong: §3.10's codec rule governs either way.
### Old
````text
- `…::Casts_on_the_server` (integration, A22): `Take(10).Where(p => p.Mood == m)` over a PostgreSQL enum-typed column (created by the scope); parameters against `citext`, `jsonb`, `numeric`-mapped `int`; `Select(p => p.Units / 2)` and `Where(p => p.Units / 2 == 1)` give C#'s integer division; `Select` of `Units`, `Tier` (in a non-`text` column) and `Day`; a wrong-`Kind` `DateTime` (a `Local` one included) against `Created`, `Stamp` and `Day` throws `ArgumentException` naming the column before any I/O.
````
### New
````text
- `…::Casts_on_the_server` (integration, A22): `Take(10).Where(p => p.Mood == m)` over a PostgreSQL enum-typed column (created by the scope); parameters against `citext`, `jsonb`, `numeric`-mapped `int`; `Select(p => p.Units / 2)` and `Where(p => p.Units / 2 == 1)` give C#'s integer division; `Select` of `Units`, `Mood` (a text enum in the enum-typed column `mood`, selected through `::text`) and `Day`, each equal to the seeded value, and `Select` of `Tier` (`character varying(20)`, read uncast); a wrong-`Kind` `DateTime` (a `Local` one included) against `Created`, `Stamp` and `Day` throws `ArgumentException` naming the column before any I/O.
````

## A16 — Task 20
Reason: Step 1 extends `DataAotProjectTests.cs`, and `ProjectGuard.cs` needs no change.
Cost if wrong: none.
### Old
````text
- Modify: `tests/Darkraise.Tests/Data/Aot/ProjectGuard.cs` (allows exactly the two method-level suppressions)
````
### New
````text
- Modify: `tests/Darkraise.Tests/Data/Aot/DataAotProjectTests.cs` (`Query_projection_suppressions`; `ProjectGuard.cs` already accepts method-level suppressions and stays unchanged)
````

## A17 — Task 20
Reason: `ProjectGuard` refuses only `[assembly:`/`[module:` suppressions, so it never refuses the two method-level ones.
Cost if wrong: none.
### Old
````text
Expected: FAIL — the guard refuses the suppressions until allowed; the rows are unlisted.

- [ ] **Step 3: Implement**

1. The three rows, listed in `BehaviourSuite.All`; the project guard allows exactly those two methods.
````
### New
````text
Expected: FAIL — `Query_projection_suppressions` finds no suppressed method yet; the rows are unlisted.

- [ ] **Step 3: Implement**

1. The three rows, listed in `BehaviourSuite.All`; `ProjectGuard` is unchanged (it refuses only assembly- and module-level suppressions), and `Query_projection_suppressions` holds the count of exactly two.
````

## A18 — Task 21
Reason: Refusal and throwing cases produce no SQL text for the gate check to scan.
Cost if wrong: refusal messages are covered by Task 7's printer test instead.
### Old
````text
1. Move the golden case lists of Tasks 7–11 into shared `TheoryData` members the gate check enumerates.
````
### New
````text
1. Move the golden case lists of Tasks 7–11 into shared `TheoryData` members; the gate check enumerates only the members whose cases produce SQL text, never the refusal and by-design throwing cases (their own theories keep them, and Task 7's `Printer_never_prints_values` covers their messages).
````

## A19 — Task 22
Reason: The behaviour row fails because it is unlisted, and the README check is the documentation test, which Step 2 does not run.
Cost if wrong: none.
### Old
````text
Run: the behaviour row `Query_sample`, servers up.
Expected: FAIL — the README has no queries sample.
````
### New
````text
Run: the behaviour row `Query_sample`, servers up, and the filtered run with `QueryDocumentationTests`.
Expected: FAIL — `BehaviourRegistration` reports `Query_sample` unlisted, and `Readme_queries_sample_equals_the_check` finds no `## Queries` code block in the README.
````

## A20 — Header
Reason: `LikeContains` has no producer: spec §3.10 writes `Contains(string)` only as `strpos`.
Cost if wrong: a later epic re-adds one enum member.
### Old
````text
- **C4 Shape and slots** (`Darkraise.Data.Query`). `enum TerminalOperator { ToList, ToArray, First, FirstOrDefault, Single, SingleOrDefault, Any, All, Count, LongCount, Sum, Average, Min, Max, Stream }`. `sealed class ShapeKey`: `static ShapeKey Capture(Expression tree, TerminalOperator terminal)` (a copy with every value position replaced by `SlotExpression(int Index, Type Type)`), `int Hash`, `bool Tracking`, `bool Matches(Expression tree, TerminalOperator terminal)` (§3.4 step 1, R11: an unhandled node kind is never equal). `static class ValueSlots`: `IReadOnlyList<ValueSlot> Find(Expression tree)` with `sealed record ValueSlot(int Index, Expression Subtree, Type Type)`: one slot per occurrence of a maximal subtree that references no lambda parameter (R2), in walk order. `static class ParameterEvaluator` (G2): `Func<object?[], object?> Build(ValueSlot slot)`, the closure-field read by `FieldInfo.GetValue`, any other subtree compiled once over the constants array, a `ReadOnlySpan<T>.op_Implicit` evaluated through its array operand. `enum ValueTransform { None, LikeContains, LikeStartsWith, LikeEndsWith, ClampCount, EnumNumber, EnumName }` (its integer is `ParameterKey.Variant`). `sealed record ParameterPlan(ParameterKey Key, ValueTransform Transform, ScalarKind Kind, string StoreType, …)` with `void Check(ReadOnlySpan<object?> slotValues)` (the `DateTime` `Kind`, an enum value with no member name, a null collection: each throws as C8 says, before any I/O) and `void Write(ParameterWriter writer, ReadOnlySpan<object?> slotValues)`. `NullPattern.Of(IReadOnlyList<ValueSlot> slots, ReadOnlySpan<object?> slotValues)` → `ulong[]` (one bit per slot that can hold null, one per collection slot holding a null element).
````
### New
````text
- **C4 Shape and slots** (`Darkraise.Data.Query`). `enum TerminalOperator { ToList, ToArray, First, FirstOrDefault, Single, SingleOrDefault, Any, All, Count, LongCount, Sum, Average, Min, Max, Stream }`. `sealed class ShapeKey`: `static ShapeKey Capture(Expression tree, TerminalOperator terminal)` (a copy with every value position replaced by `SlotExpression(int Index, Type Type)`), `int Hash`, `bool Tracking`, `bool Matches(Expression tree, TerminalOperator terminal)` (§3.4 step 1, R11: an unhandled node kind is never equal). `static class ValueSlots`: `IReadOnlyList<ValueSlot> Find(Expression tree)` with `sealed record ValueSlot(int Index, Expression Subtree, Type Type)`: one slot per occurrence of a maximal subtree that references no lambda parameter (R2), in walk order. `static class ParameterEvaluator` (G2): `Func<object?[], object?> Build(ValueSlot slot)`, the closure-field read by `FieldInfo.GetValue`, any other subtree compiled once over the constants array, a `ReadOnlySpan<T>.op_Implicit` evaluated through its array operand. `enum ValueTransform { None, LikeStartsWith, LikeEndsWith, ClampCount, EnumNumber, EnumName }` (its integer is `ParameterKey.Variant`; `Contains(string)` is `strpos` and takes its argument untransformed). `sealed record ParameterPlan(ParameterKey Key, ValueTransform Transform, ScalarKind Kind, string StoreType, …)` with `void Check(ReadOnlySpan<object?> slotValues)` (the `DateTime` `Kind` against its column, a `Local` `DateTime` compared with no column, an enum value with no member name, a null collection: each throws as C8 says, before any I/O) and `void Write(ParameterWriter writer, ReadOnlySpan<object?> slotValues)`. `NullPattern.Of(IReadOnlyList<ValueSlot> slots, ReadOnlySpan<object?> slotValues)` → `ulong[]` (one bit per slot that can hold null, one per collection slot holding a null element).
````

## A21 — Task 5
Reason: `LikeContains` is removed (A1); the escaping is tested through the transforms that remain.
Cost if wrong: as A1.
### Old
````text
- `…::Transforms` (unit, theory): `LikeContains` of `a%b_c\` writes `%a\%b\_c\\%`; `LikeStartsWith` appends `%`, `LikeEndsWith` prepends it; `ClampCount` writes −1 as 0; `EnumNumber` of `Status.Gold` writes 3; `EnumName` writes `Gold`, and of `(Status)9` throws `InvalidOperationException` naming the property, the value absent unless sensitive.
````
### New
````text
- `…::Transforms` (unit, theory): `LikeStartsWith` of `a%b_c\` writes `a\%b\_c\\%` and `LikeEndsWith` of it writes `%a\%b\_c\\`; `ClampCount` writes −1 as 0; `EnumNumber` of `Status.Gold` writes 3; `EnumName` writes `Gold`, and of `(Status)9` throws `InvalidOperationException` naming the property, the value absent unless sensitive.
````

## A22 — Task 9
Reason: The step contradicts itself and its own `strpos` golden; `Contains(string)` never becomes `LIKE`.
Cost if wrong: as A1.
### Old
````text
1. The string forms of §3.6/§3.10: a parameter argument of `StartsWith`/`EndsWith`/`Contains`-by-`LIKE` becomes a `SqlLike` over a transformed placeholder (`LikeStartsWith`, `LikeEndsWith`); `Contains(string)` stays `strpos`; a column argument uses the function forms; `Trim()` adds the module whitespace parameter.
````
### New
````text
1. The string forms of §3.6/§3.10: a parameter argument of `StartsWith`/`EndsWith` becomes a `SqlLike` over a transformed placeholder (`LikeStartsWith`, `LikeEndsWith`); `Contains(string)` is always `strpos`, its argument untransformed, whether a parameter or a column; a column argument of `StartsWith`/`EndsWith` uses the function forms; `Trim()` adds the module whitespace parameter.
````

## A23 — Task 13
Reason: Task 13 introduces the first `MethodInvoker.Invoke` caller, so it must own the G3 allow-list entry and the acceptance tests that pin that list.
Cost if wrong: three test files edited one task earlier than the guard task.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Query/ProjectionShaperTests.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Query/ProjectionShaperTests.cs`
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardRules.cs` (G3 allows `Darkraise.Data.Query.InvokerBinding`)
- Modify: `tests/Darkraise.Tests/Data/Guards/data-architecture.acceptance.cs` (a1's literal `InvokeAllowed` gains `Darkraise.Data.Query.InvokerBinding`)
- Modify: `tests/Darkraise.Tests/Data/Model/data-entity-model.acceptance.cs` (A20: the `literal` rules' `InvokeAllowed` gains `Darkraise.Data.Query.InvokerBinding`; `Assert.Single(production.InvokeAllowed)` becomes a check that the `Darkraise.Data.SetDiscovery` entry is present with a non-blank reason)
- Modify: `tests/Darkraise.Tests/Data/data-context-saving.acceptance.cs` (a25: the `InvokeAllowed` equality becomes a check that `Darkraise.Data.SetDiscovery` is present with its reason; the `CompileAllowed` and `SuppressAllowed` checks stay exact)
````

## A24 — Task 13
Reason: the implementation step must add the allow-list entry that spec §3.12 requires for the `MethodInvoker.Invoke` caller.
Cost if wrong: as A1.
### Old
````text
2. `new` shapers per §3.7: `ConstructorInvoker` with boxed arguments; top-level initializer setters as `Action<TResult, TProperty>` from `MethodInfo.CreateDelegate`, created once per text; nested initializers and nullable enum properties through `MethodInvoker`. No `Activator`.
````
### New
````text
2. `new` shapers per §3.7: `ConstructorInvoker` with boxed arguments; top-level initializer setters as `Action<TResult, TProperty>` from `MethodInfo.CreateDelegate`, created once per text; nested initializers and nullable enum properties through `MethodInvoker`, called only from `Darkraise.Data.Query.InvokerBinding`. No `Activator`.
3. G3: `GuardRules.Production.InvokeAllowed` gains `["Darkraise.Data.Query.InvokerBinding"] = "sets nested initializer properties and nullable enum properties of query projections (spec §3.7)"`; the same key joins the literal `InvokeAllowed` lists of `data-architecture.acceptance.cs` a1 and `data-entity-model.acceptance.cs` A20; A20's `Assert.Single` and a25's equality on `production.InvokeAllowed` become checks that the `Darkraise.Data.SetDiscovery` entry is present with its reason (Task 21's `Production_rules_hold` holds the exact list).
````

## A25 — Task 13
Reason: the verification run must cover the guard and acceptance tests this task now changes.
Cost if wrong: a red guard is caught only at the Integration check.
### Old
````text
Run: the filtered run with `ProjectionShaperTests|EntityShaperTests`.
````
### New
````text
Run: the filtered run with `ProjectionShaperTests|EntityShaperTests|Data.Guards|A20_the_guard_rules_pass|a25_the_production_allow_lists`.
````

## A26 — Task 13
Reason: the commit must include the guard and acceptance files this task now modifies.
Cost if wrong: the guard edits are left uncommitted.
### Old
````text
git add src/Darkraise/Data/Query tests/Darkraise.Tests/Data/Query
````
### New
````text
git add src/Darkraise/Data/Query tests/Darkraise.Tests/Data/Query tests/Darkraise.Tests/Data/Guards tests/Darkraise.Tests/Data/Model/data-entity-model.acceptance.cs tests/Darkraise.Tests/Data/data-context-saving.acceptance.cs
````

## A27 — Task 21
Reason: once `ConstructorInvoker.Invoke` joins G3's members, the literal allow lists in a1 and A20 must also name its callers, or those tests turn red.
Cost if wrong: Task 21's Integration check fails on files outside its list.
### Old
````text
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`, `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs`, the G3 fixture under `tests/Darkraise.Tests/Data/Guards/Fixtures/Members/`, `tests/Darkraise.Tests/Data/Guards/MemberRuleTests.cs`
````
### New
````text
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`, `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs`, the G3 fixture under `tests/Darkraise.Tests/Data/Guards/Fixtures/Members/`, `tests/Darkraise.Tests/Data/Guards/MemberRuleTests.cs`
- Modify: `tests/Darkraise.Tests/Data/Guards/data-architecture.acceptance.cs` (a1) and `tests/Darkraise.Tests/Data/Model/data-entity-model.acceptance.cs` (A20): their literal `InvokeAllowed` lists gain the `ConstructorInvoker.Invoke` callers
````

## A28 — Task 21
Reason: the production list also holds `SetDiscovery` from an earlier epic, so "exactly the shapers" would be false.
Cost if wrong: an implementer drops `SetDiscovery` to satisfy the wording, and G3 then reports set discovery.
### Old
````text
- `tests/Darkraise.Tests/Data/Guards/MemberRuleTests.cs::Production_rules_hold` (unit, a new test beside the existing ones, A34): G3's member list holds `System.Reflection.ConstructorInvoker.Invoke`; its fixture is reported; G3's allow list holds exactly the shapers that call `ConstructorInvoker.Invoke` and `MethodInvoker.Invoke`, each with its reason; G2 still names only `ParameterEvaluator`.
````
### New
````text
- `tests/Darkraise.Tests/Data/Guards/MemberRuleTests.cs::Production_rules_hold` (unit, a new test beside the existing ones, A34): G3's member list holds `System.Reflection.ConstructorInvoker.Invoke`; its fixture is reported; G3's allow list holds exactly `Darkraise.Data.SetDiscovery` and the shapers that call `ConstructorInvoker.Invoke` and `MethodInvoker.Invoke` (`Darkraise.Data.Query.InvokerBinding` since Task 13), each with its reason; G2 still names only `ParameterEvaluator`.
````

## A29 — Task 21
Reason: `InvokerBinding` has been allowed since Task 13, so only the `ConstructorInvoker` callers are missing at this task's red step.
Cost if wrong: a misleading Expected line, nothing more.
### Old
````text
Expected: FAIL — `ConstructorInvoker.Invoke` is not in G3's list and the shapers are not allowed.
````
### New
````text
Expected: FAIL — `ConstructorInvoker.Invoke` is not in G3's list and the shapers that call it are not allowed.
````

## A30 — Task 21
Reason: the implementation step must extend the allow lists, a1 and A20 included, by the `ConstructorInvoker` callers only.
Cost if wrong: as A5.
### Old
````text
2. Add `ConstructorInvoker.Invoke` to G3's members; move its fixture from the near-neighbour list to the reported fixtures; allow the projection shapers with reasons citing spec §3.7.
````
### New
````text
2. Add `ConstructorInvoker.Invoke` to G3's members; move its fixture from the near-neighbour list to the reported fixtures; allow the projection shapers that call it with reasons citing spec §3.7, in `GuardRules.Production` and in the literal `InvokeAllowed` lists of a1 (`data-architecture.acceptance.cs`) and A20 (`data-entity-model.acceptance.cs`).
````
