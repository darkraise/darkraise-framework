# Data grouping, set operations and subqueries Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** LINQ queries that group with aggregates and `HAVING`, combine with the four set operations, and nest sequences inside lambdas as `EXISTS` and scalar subqueries, joined collections and top-N per group, with captured queries, entity equality and date and time members, each as one parameterized PostgreSQL statement on PostgreSQL 14 and 18, under the JIT and NativeAOT.

**Architecture:** Grouping is state of the translator's current select, a set operation is a source kind, and a sequence inside a lambda is a nested translation the expression binder starts. Captured queries are spliced into the tree in a step before the text lookup. Collections and joined elements are carried by the projection and joined when the result is produced, numbered with `ROW_NUMBER()` through one builder, and built by a shaper completion step.

**Tech Stack:** .NET 10 (BCL only), `System.Linq.Expressions`, xUnit v3 (`Darkraise.Tests`), the data behaviour suite (`Darkraise.Data.Testing`) in its JIT host and its NativeAOT host `darkraise-data-tests`, PostgreSQL 14 and 18 (`tools/data/servers.py`).

**Spec:** docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md

**Execution:** inline — `claude --model opus --effort high` — the captured-query splice (Task 14) is risk 3 and totals 8

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-grouping-subqueries`

**Plan review:** 2026-12-07 — dforge:judge-opus — executability 13 / coherence 14 / coverage 16 / assumptions 13 (round 1; the panel returned no list: agy over quota, codex off by setting); all four Important and twelve Minor findings fixed after it

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. Layer table (G5, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`, unchanged by this plan): `Query` references only `Metadata`, `Sql`, `Drivers` and `ChangeTracking`; `Sql` only `Drivers`; the root `Darkraise.Data` references all of them. No public type or member is added (spec §3.1): every new type is `internal`, in `Darkraise.Data.Query`, `Darkraise.Data.Sql` or the root, and carries `[Experimental("DRDATA001")]` and XML documentation as its neighbours do; every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8).
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn`; `tools/warnings.sh core` adds none.
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`); nothing is added to the G2, G3 or G4 allow lists (A32); `LambdaExpression.Compile` only in `Darkraise.Data.Query.ParameterEvaluator` (G2); no `UnconditionalSuppressMessage` in `src`. Code over a runtime `Type` reaches generic code only through the model's per-type objects (`RuntimeEntityType<T>.Accept`) or a closed switch.
- Gate 9: every value of a query is a parameter. The only literals a statement's text holds are `0`, `1`, `2`, `''`, `TRUE`, `FALSE`, `NULL` and, written by the three date nodes only, `'UTC'`, `'day'` and `'second'`; every identifier is a quoted model name or a module alias. With `EnableSensitiveDataLogging` off, no log line or exception message carries a parameter, row, key or query-constant value: subexpressions are printed by `QueryPrinter`, never `Expression.ToString()`.
- A refusal is `NotSupportedException` built by the translator's `Refused(node, reason)` (the printed subexpression, `": "`, the reason), thrown before a connection is rented; a translation that throws caches no text. No message names an epic (A34).
- The golden SQL of epics 13 to 16 stays byte-identical (A31): an existing golden test is edited only where spec §3.15 "Superseded refusals" says so, and then only its refusal rows.
- Names and behaviour follow EF Core 10 where the spec does not say otherwise; no file adapts EF Core or Npgsql source, so no origin header is added.
- `OperationCanceledException` is never wrapped. A query's `DatabaseException` is classified as today (`QueryExecutor.Classify`).
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` do it themselves). Never run two core suites at once (earlyoom ends both with exit 143).
- Server tests need the containers: `SRV=$(mktemp)`, `python3 tools/data/servers.py up --out "$SRV" postgres-14 postgres-18` once, then `DARKRAISE_DATA_SERVERS="$SRV"`; stop them with `python3 tools/data/servers.py down` before the task ends and confirm `python3 tools/data/servers.py list` shows none. A behaviour row runs in the xUnit host as `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<comma-separated names> systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`.
- NativeAOT publish of the data test app: `export DATA_AOT=$(mktemp -d -p "$PWD/obj")` (`/tmp` is a small shared tmpfs), then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$DATA_AOT" -m:2'; dotnet build-server shutdown`; any trim or AOT warning fails it. After a killed publish delete `obj/**/native/*.o` of that project before the next one.
- A behaviour test is written once in `tests/Darkraise.Data.Testing`, listed in `BehaviourSuite.All` (server rows, inside `#if DATA_DRIVER_POSTGRES`) or `LocalChecks.All` (server-less), and runs in both hosts; only `BehaviourSuiteTests` carries `Category=Database`. `BehaviourRegistration` fails on a behaviour method not listed. Each server row compares with LINQ to Objects over the same rows through the oracle (K3), as a set unless the query orders its result.
- Do not edit Imaging, DontStarve, Benchmarks or other programmes' tests; report their failures.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; local only; `docs/dforge` is git-ignored, so files there are staged with `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

All types are `internal`. Spec sections are cited as §n, acceptance statements as An. `Translation` is the private nested class of `QueryTranslator`; its members named here are private to it and shared across its partial files.

- **K1 Collection builders** (`Darkraise.Data.Query`, `src/Darkraise/Data/Query/CollectionBuilders.cs`, Task 1). `enum CollectionKind { List, Array, Navigation }`. `abstract class CollectionBuilder` with `object Create()` (an empty buffer), `void Add(object buffer, object? element)` and `object Complete(object buffer)` (the `List<T>`, the `T[]`, or the navigation's own collection). `static class CollectionBuilders` with `CollectionBuilder ForEntity(RuntimeEntityType element, CollectionKind kind, RuntimeNavigation? navigation)` (made inside the element type's generic visit; `navigation` is required for `CollectionKind.Navigation` and is the navigation whose collection type is built) and `CollectionBuilder ForScalar(ScalarKind scalar, Type elementType, CollectionKind kind)` (a closed switch over every `ScalarKind` member and its CLR type, each also in its `Nullable<T>` form for value types; an enum element type throws `NotSupportedException`). A bare sequence member receives `CollectionKind.List`.
- **K2 Translator files** (Task 3). `src/Darkraise/Data/Query/QueryTranslator.cs` keeps `TranslatedQuery`, `SplitTranslation`, the `QueryTranslator` entry point, the element records, `Translation`'s fields, `Run`, `Apply`, `Start*`, `Operator` (the operator switch), the lambda helpers and `Refused`. `QueryTranslator.Joins.cs`: `JoinOperator`, `KeyCondition`, `SelectMany`, `RefusePaging`, the `Collection(Expression, ParameterExpression)` inner, `NavigationInner`, `SkipInner`, `KeyEquality`, `InnerQuery`, `Join`. `QueryTranslator.Includes.cs`: `Include`, `KeepIncluded`, `Included`, `Joined`, the include `Collection`, `SplitResult` and its helpers, `Filtered`, `Absent`, `KeyOrdering`, `Collects`, `CollectionPaths`, `MultipleCollections`. `QueryTranslator.Projections.cs`: `Selected`, `Build`, `New`, `Resolve`, `Typed`, `Member`, `Part`, `EntityTest`, `NullTest`, `Bind`, `Plan`, `EntityPlan`, `Expressions`. `QueryTranslator.Wrapping.cs`: `Wrap`, `Remap`, `State`, `Save`, `Restore`, `Result`, `Limited`, `Test`, `Aggregate`, `Unordered`, `Current`, `Done`, `Merged`. Tasks 8 to 21 add `QueryTranslator.Grouping.cs`, `.SetOperations.cs`, `.Subqueries.cs` and `.Collections.cs`.
- **K3 Ledger model and oracle** (Task 4; `tests/Darkraise.Data.Testing/Model/Grouping/LedgerModel.cs`, namespace `Darkraise.Data.Testing.Model.Grouping`, public, aliased `Led` in tests; `tests/Darkraise.Data.Testing/Query/LedgerOracle.cs`). `Customer` (`int Id`, `string Name`, `decimal MinTotal`, `List<Order> Orders`); `Order` (`int Id`, `int? CustomerId`, `Customer? Customer`, `int? BackupId`, `Customer? Backup`, `decimal Total`, `DateTime PlacedOn` stored `timestamp with time zone`, `DateTime LocalStamp` stored `timestamp`, `DateTimeOffset Stamped`, `DateOnly Day`, `TimeOnly At`, `OrderStatus Status` (enum `Open`, `Paid`, `Void`), `string? Note`, `Guid Reference`, `List<Line> Lines`); `Line` (`int Id`, `int OrderId`, `Order Order`, `int Quantity`, `decimal Price`); keyless `OrderView` (`int Id`, `decimal Total`) mapped with `HasNoKey().ToView("OrderView")`; `LedgerContext(DbContextOptions)` with `Customers`, `Orders`, `Lines`, `OrderViews`. `LedgerOracle.CreateAsync(DatabaseServer, CancellationToken)` creates the schema in a scope of its own, seeds it and holds the same rows in memory (`Customers`, `Orders`, `Lines`, navigations fixed up); `Ledger()` opens a context; `Offline()` (static) builds a context that never connects, for golden tests; `SameRows<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what)` and `SameOrder<T>(…)` compare as `JoinOracle` does. The seed holds: a customer with no order; orders with `CustomerId` NULL; a customer with exactly one order and one with three or more; duplicate and NULL `Note`s; duplicate `Total`s inside one customer; `PlacedOn` instants 30 minutes either side of a UTC midnight, on a Sunday, with fractional seconds, in two years and three months; an order whose `Customer` and `Backup` are the same customer and one where both are NULL. Skip-navigation cases use the existing `Rel.BlogContext` (`Post.Tags`) through `JoinOracle`.
- **K4 SQL nodes** (`Darkraise.Data.Sql`, `SqlTree.cs`; Tasks 5 and 6). `SelectExpression` gains init-only `IReadOnlyList<SqlExpression> GroupBy { get; init; } = []` and `SqlExpression? Having { get; init; }` (no positional member is added, so existing construction sites are untouched). `SqlAggregate` gains init-only `SqlExpression? Filter` and `bool Distinct`. `sealed record SqlScalarSubquery(SelectExpression Select, ScalarKind Kind, string StoreType, bool MayBeNull) : SqlExpression`. `enum SqlSetKind { Union, UnionAll, Intersect, Except }`; `sealed record SqlSetSource(SelectExpression Left, SelectExpression Right, SqlSetKind Kind, string Alias) : SqlSource(Alias)`. `enum SqlDateField { Year, Month, Day, DayOfYear, DayOfWeek, Hour, Minute, Second }`; `sealed record SqlDatePart(SqlDateField Field, SqlExpression Operand) : SqlExpression(ScalarKind.Int32, "integer", Operand.MayBeNull)`; `sealed record SqlDateTruncate(SqlExpression Operand, bool Utc) : SqlExpression` (kind and store type of its operand; the unit is always the day); `sealed record SqlAtUtc(SqlExpression Operand) : SqlExpression(ScalarKind.DateTime, "timestamp without time zone", Operand.MayBeNull)` (use the store-type string the PostgreSQL provider already writes for `timestamp`). Texts are §3.3's table, written by one overridable `SqlDialect` member per form.
- **K5 Translator state and elements** (Tasks 8, 19). `Translation` gains the current select's `GROUP BY` expressions and `HAVING` predicate; `Current` writes them into the `SelectExpression`, `Wrap` moves them into the derived table and clears them, `State`/`Save`/`Restore` carry them. `sealed record GroupingElement(Element Key, Element Rows, MethodCallExpression Source) : Element` (§3.2). `sealed record CollectionElement(SqlExpression[] Owner, SequenceSteps Steps, CollectionKind Kind, Type ResultType, bool Single) : Element` (`Single` for an entity-valued `First`/`FirstOrDefault`), with the source it starts at (a navigation, a skip navigation or a `GroupingElement`) held beside the steps. `Translation.Result` joins every `CollectionElement` the final element carries (Task 20), after wrapping the select when it pages.
- **K6 Nested sequences** (`QueryTranslator.Subqueries.cs`, Task 10). `Translation.Sequence(Expression node)` returns a nested `Translation` positioned on the sequence `node` (any start of §3.6's table, with the operators composed on it applied), sharing the parameter plans, alias counter, scope and set slots, or null when `node` is not a sequence of this query. `Translation.BindSequence(Expression node)` returns the `Mapped?` of a call that reduces a sequence to a value (the rows of §3.6's "Expression positions" table) and is asked first by `Bind`. `ExpressionTranslator.Translate` restores the binder and null test it found on exit (re-entrant). `InnerQuery`'s `setRoot` parameter and the `setRoots` restriction are removed. `Translation.WrapGroups(LambdaExpression lambda)` (`QueryTranslator.Grouping.cs`, Task 13) translates the group aggregates a lambda over groups reads into the grouped select, wraps it as a derived table and returns the element over that table's key and aggregate columns.
- **K7 Splice** (root namespace, `src/Darkraise/Data/QuerySplicer.cs`, Task 14). `static class QuerySplicer` with `static Expression Splice(Expression tree, TerminalOperator terminal, QueryCache cache, ContextQueryProvider provider)`: returns the final tree (the same instance when no slot is spliced) or throws per §3.7. `sealed record SpliceSlots(IReadOnlyList<(int Slot, Expression Subtree)> Slots)` (`Query/QueryCache.cs`); `QueryCache` gains `SpliceSlots? FindSplice(Expression tree, TerminalOperator terminal, out object?[] slotValues)`, which finds or captures the tree's shape and returns the slots to splice when the shape is a splice shape, else null. `QueryExecutor.Prepare` calls `Splice` first and uses its result for the text lookup, the `SetSlots` check and the foreign-root walk. `ContextQueryProvider.StatementsForTest` and `TranslateForTest` call `Splice` first and translate its result; they run the splice's own checks and no other, as today. **Seam for foreign-set rows:** a test that expects the foreign-set `InvalidOperationException` (or any failure `Prepare` raises) calls `provider.Executor.Prepare<TElement, TResult>(query.Expression, terminal, out _)` on an offline context, which rents no connection; a golden text is read through `StatementsForTest`.
- **K8 Sequence steps and the numbered builder** (`src/Darkraise/Data/Query/SequenceSteps.cs` and `QueryTranslator.Includes.cs`, Task 18). `sealed record SequenceSteps(IReadOnlyList<LambdaExpression> Filters, IReadOnlyList<(LambdaExpression Key, bool Descending)> Orderings, Expression? Skip, Expression? Take, LambdaExpression? Selector)` with `static SequenceSteps Read(Expression sequence, out Expression start)` (accepts `Where`, `OrderBy`/`ThenBy` and their descending forms, `Skip`, `Take`, one `Select`, in that order, through `Queryable` or `Enumerable`, `AsQueryable()` transparent; anything else is a refusal naming the accepted steps). `Translation.Numbered(SequenceSteps steps, Func<Translation, Element> start, Func<Element, IReadOnlyList<SqlExpression>> partition, List<SqlOrdering> keys)` returns the `Inner` of §3.8 "One builder": `start` positions a nested translation on the sequence's start, `partition` gives the partition expressions over its element, and `keys` receives the orderings the caller appends to the statement (the steps' orderings, then the element's key); the derived table is numbered only when `steps` pages. `Filtered` calls it for a filtered include and writes the same text as before.
- **K9 Shaping** (Task 19). `IGroupingShaper<T>` gains `T Complete(object state)`; `Begin` keeps its signature, and `ElementReader` yields `Complete(state)` when a run of rows ends (a shaper that defers construction assigns `default!` to `Begin`'s `result`). `sealed record CollectionProjection(ProjectionPlan Element, CollectionKind Kind, Type ResultType, int[] Identity, string Source) : ProjectionPlan(Source)`; `NewProjection` gains init-only `int[]? Identity` (the ordinals of the result's identity when a member is a collection). Element plans are `EntityProjection` or `ScalarProjection`.
- **K12 Collection warning** (Task 20). `TranslatedQuery` and `QueryText` gain init-only `string? CollectionWarning`, beside `IncludeWarning`; `QueryText` gains `bool ClaimCollectionWarning()` (once per text, as `ClaimIncludeWarning`); `QueryExecutor.Prepare` logs it with `logger.Warning` after the include warning. A query may carry both warnings.
- **K10 Parameter key** (Task 16). `ParameterKey` becomes `(int Slot, int Variant, int Part = 0)`; `Part` is the 1-based index of an entity value's key part, 0 for any other parameter.
- **K11 Messages** (reasons, each a test assertion after the printed subexpression and `": "`):
  - M1 `"a GroupBy must be followed by a Select of each group's Key, aggregates or elements."`
  - M2 `"between a group and its aggregate only Where, Select and Distinct translate, in that order."`
  - M3 `"Include applies after the set operation."`
  - M4 `"order the result after the SelectMany."`
  - M5 `"a paged sequence that reads the outer row needs LATERAL, which this module does not write."`
  - M6 `"filter on the navigation before the Select."`
  - M7 `"read the element in the Select, then filter."`
  - M8 `"build the FromSql query outside the lambda and capture it."`
  - M9 `"a query used inside a query must be held in a variable typed IQueryable<T>."`
  - M10 `"FirstOrDefault of a non-nullable {type} has no SQL default; select its nullable form, for example (Guid?)o.Id."` (`SingleOrDefault` in its place when that is the call)
  - M11 `InvalidOperationException` `"A query captures itself: more than 32 captured queries were spliced."`
  - M12 `"a GroupBy whose source pages cannot yield its groups' elements."`
  - M13 Warning `"The query projects the collections {members} side by side, which multiplies rows; load one collection per query."`
  - M14 `InvalidOperationException` `"A captured query is null."`
  - M15 `"a collection in a projection holds entities or scalars, and is a direct member of the result."`
  - The foreign-set message is the existing one (`QueryExecutor.ForeignSet`), its subject `FromSql query of another context instance` or `SqlQuery query of another context instance` for a raw root.

## Assumptions (evidence)

- PostgreSQL 14 and 18 accept every SQL form of the spec without `LATERAL` (spec §5; probes P1 to P8 and Q1 to Q12 ran 2026-12-07 on 14.25 and 18.7, scripts not kept) — Task 2 holds each as a server row, and verifies the four forms the spec review found unprobed.
- The scalar-list switch and entity collections built in the entity type's generic visit compile under NativeAOT (spec §5: "verified by the plan's first task") — unverified — Task 1 verifies it. The spec asks the first task for the probes too; they are Task 2, still before the translator is split, because the two together fail Rule S.
- `IGroupingShaper.Begin` returns its result before the group's rows end, and `ElementReader` yields it (`src/Darkraise/Data/Query/EntityShaper.cs:140-165`, read 2026-12-07); Task 19 moves the result to `Complete`.
- `QueryExecutor.Prepare` looks the text up with `QueryCache.GetOrAdd` and then walks `ForeignRoots` over the tree (`src/Darkraise/Data/QueryExecutor.cs:64-103`, read 2026-12-07); `QueryRootExpression.Owner` is a `WeakReference<object>` that `RawQueryRootExpression.Create` does not set (`Query/QueryRootExpression.cs:10-14`).
- `ExpressionTranslator.Translate` assigns `bind = binder` and calls `RefuseSubqueries(body)` (`Query/ExpressionTranslator.cs:121-130`); the two messages naming epic 17 are `ExpressionTranslator.Subqueries` (line 718) and `QueryTranslator.CollectionsLater` (line 74), asserted by `JoinGoldenTests`, `NavigationGoldenTests`, `OperatorGoldenTests` and `data-relationships.acceptance.cs:1960` (`rg "epic 17" src tests`, 2026-12-07).
- The data steps use `--minimum-expected-tests 309` (`.github/workflows/portable-tests.yml:274,286`) and the Windows dispatch `188` (`.github/workflows/ci.yml:146,155`), read 2026-12-07; Task 24 raises them.
- The full core suite's last passing run took 609 s (`.dforge/suites.tsv`, column 7), above 300 s, so the task check is rule 4. Its three latest runs at `16e44a91a` exited 1 on tests of other programmes only (Imaging fuzz and timing rows, the testing framework's tooling acceptance; `.dforge/suites/1796611297-2800131.log`, read 2026-12-07): a full-suite run of this plan passes when no test under `Darkraise.Tests.Data` or `Category=Database` fails and the other failures are a subset of that log's; they are reported, not edited.
- Scores count the partial files of `QueryTranslator` as one file shape when the edit outside the task's own partial file is a dispatch line or a state field.
- A context transaction holds one connection for every query run inside it, so `SET LOCAL TIME ZONE` reaches the queries of Task 17's date row (the connection hold of `Darkraise.Data.ChangeTracking`; `PostgresSourceOptions` has no time-zone option, read 2026-12-07) — unverified — Task 17 verifies it by reading `current_setting('TimeZone')` around the queries.
- The module maps `DateTime` to `timestamp with time zone` or `timestamp` by `HasColumnType`, and reads a `DateTimeOffset` with offset zero (spec §3.11) — Task 4's seed row reads each back, which verifies it.
- Plan review round 1 scored executability 13 and assumptions 13 (borderline): its four Important findings named the cause of each (the foreign-set test seam, the collection Warning's member, the session time zone, the scalar-kind row) and each is fixed in K7, K12, Task 17 and Tasks 1 and 23, so the plan proceeds without a second round, which the route allows only after a Critical finding or a score of 8 or below.

## Task index

1. Collection builders under NativeAOT
2. Probe forms as server rows
3. Split QueryTranslator.cs by concern
4. Ledger test model and oracle
5. Date and time members
6. Grouping, subquery and set-source SQL nodes
7. Null semantics of the new nodes
8. GroupBy keys and group aggregates
9. Operators after a GroupBy
10. Subqueries in a lambda
11. Set operations
12. One element as a scalar subquery
13. GroupJoin groups and subqueries over groups
14. Captured-query splice
15. Raw roots carry their owner
16. Entity equality
17. Behaviour rows: grouping, sets, subqueries, dates, equality
18. Numbered builder and paged SelectMany inners
19. Shaper completion and collection plans
20. Collections and one element in a projection
21. Operators after a collection Select
22. Per-group elements
23. Behaviour rows: join positions
24. Gate check, NativeAOT app, documentation and CI floors

---

### Task 1: Collection builders under NativeAOT

**Files:**
- Create: `src/Darkraise/Data/Query/CollectionBuilders.cs`
- Create: `tests/Darkraise.Data.Testing/Model/CollectionChecks.cs`; Modify: `tests/Darkraise.Data.Testing/LocalChecks.cs` (list the check)
- Test: `tests/Darkraise.Tests/Data/Query/CollectionBuilderTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: K1.

**Items:** 11
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/CollectionBuilderTests.cs::Scalar_lists_of_every_kind` (unit): for every `ScalarKind` member with its CLR type, and the `Nullable<T>` form of each value type, `CollectionBuilders.ForScalar(kind, type, CollectionKind.List)` given two elements (and a `null` for the nullable and reference forms) completes to an object whose runtime type is exactly `List<T>` holding them in order; `CollectionKind.Array` completes to `T[]`; an enum element type throws `NotSupportedException`; fails today because `CollectionBuilders` does not exist.
- `CollectionBuilderTests::Entity_collections` (unit): over the relationship model, `ForEntity(order, List, null)` completes to `List<Order>`, `Array` to `Order[]`, and `Navigation` with `Customer.Orders` to that navigation's declared collection type; zero elements complete to an empty collection of the same type; fails today for the same reason.
- `tests/Darkraise.Data.Testing/Model/CollectionChecks.cs::Collections_build_without_runtime_generics` (local check, both hosts): builds one entity list and one entity array, and for every `ScalarKind` member a `List<T>` of its CLR type, the `List<T?>` of each value type and one `T[]`, through K1, checking each runtime type and content with `Check` (the table of kinds and CLR types is written out in the check, so the NativeAOT app runs a list of each scalar kind, A32); fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~CollectionBuilderTests"`
Expected: FAIL (does not compile: `CollectionBuilders` is not defined).

- [ ] **Step 3: Implement**

1. K1 as stated, spec §3.9 "Building the collections". The entity builders are made by an `IEntityTypeVisitor` (the two-level visitor `ShaperFactory.RowFactory` uses), so `List<TEntity>` and `TEntity[]` are statically named inside the generic visit. `CollectionKind.Navigation` creates the navigation's collection the way the navigation's `CollectionAccessor` does for a null collection; expose that creation as an internal member of the accessor if it is not reachable.
2. The scalar switch names every instantiation in code (`new ListBuilder<int>()`, `new ListBuilder<int?>()`, …): no `MakeGenericType`, no reflection.
3. Update any test that counts the server-less rows (search `tests/Darkraise.Tests/Data/Aot` and `tests/Darkraise.Tests/Data/Behaviour` for the count of `LocalChecks.All`).
4. Publish the data test app with NativeAOT (the Global Constraints command) and run `"$DATA_AOT/darkraise-data-tests"` with no server variable. If a scalar instantiation cannot be compiled, stop and take the spec's cut (§5: scalar collections leave the epic) through the ruling path, not a workaround.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then the publish and the binary.
Expected: PASS; the publish prints no warning; the binary reports every server-less row passed, `Collections_build_without_runtime_generics` among them, exit 0.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add collection builders"` with the four files.

### Task 2: Probe forms as server rows

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/GroupingProbes.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (list the rows)

**Interfaces:**
- Consumes: none.
- Produces: none (evidence for Tasks 8 to 22).

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Server rows in `GroupingProbes` (raw SQL through the driver over temporary tables, each in a transaction rolled back, session `SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh'`), each asserting the rows spec §5 states. One row per group of probes:
- `GroupingProbes.Grouped_selects`: a parameter as the whole group key returns one group (Q1); the same placeholder in `GROUP BY` and the select list succeeds, two different placeholders for one value fail with SQLSTATE 42803 (P2b); `SELECT DISTINCT` with `GROUP BY`, `HAVING` on a parameter, `ORDER BY` an aggregate and `LIMIT` (Q6); `COUNT(CASE WHEN p THEN 1 END)`, `SUM(CASE …)`, `COUNT(DISTINCT x) + COALESCE(MAX(CASE WHEN x IS NULL THEN 1 ELSE 0 END), 0)` count a NULL once, in a group and in a scalar subquery over no row (Q5).
- `GroupingProbes.Subqueries_of_grouped_selects`: a subquery of a grouped select reading an expression key's column fails with 42803; the same subquery over the grouped select wrapped as a derived table returns the per-key counts (Q2, and the unprobed wrapped form of A35).
- `GroupingProbes.Correlated_subqueries`: a derived table inside a scalar subquery reads the outer row (P1); `COALESCE((SELECT … LIMIT 1), 0)` (Q10); a set operation with a paged operand inside a correlated `EXISTS` (Q8); a scalar subquery with no `LIMIT` returns the value over one row and fails with SQLSTATE 21000 over two (unprobed, A11).
- `GroupingProbes.Set_operations`: `((SELECT …) UNION (SELECT …)) AS t`, `UNION ALL`, `INTERSECT`, `EXCEPT` read as derived tables, with a paged operand keeping its `ORDER BY … LIMIT` inside its parentheses (Q11).
- `GroupingProbes.Numbered_joins`: the per-group replay `LEFT JOIN`ed on `a = b OR (a IS NULL AND b IS NULL)` and `rn <= $n` returns the NULL-key group's rows (P7, Q7); `ROW_NUMBER()` over a `SELECT DISTINCT` wrapped first numbers the distinct rows only (unprobed); a numbered derived table whose filter reads a joined reference table (unprobed, A19).
- `GroupingProbes.Date_parts`: `EXTRACT(… FROM x AT TIME ZONE 'UTC')::integer` for each field, `EXTRACT(SECOND FROM date_trunc('second', x))::integer` truncating on `time`, `timestamp` and `timestamptz` (Q3); `date_trunc('day', x)`, `date_trunc('day', x, 'UTC')` and `date_trunc('day', x AT TIME ZONE 'UTC')` with their result types (Q4); `DOW` is 0 for a Sunday (Q9); grouping by the UTC day (Q12).

Fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers (Global Constraints), then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=GroupingProbes systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

1. Write the six rows after `ChainProbes`' pattern and list them in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES`.
2. A probe that returns other rows than stated is a contrary observation: record it and take it through the ruling path (the form leaves the epic or the spec section is amended); never change the assertion to match.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18.

- [ ] **Step 5: Commit**

`git commit -m "test(data): hold the grouping probes as rows"` with the two files.

### Task 3: Split QueryTranslator.cs by concern

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs`
- Create: `src/Darkraise/Data/Query/QueryTranslator.Joins.cs`
- Create: `src/Darkraise/Data/Query/QueryTranslator.Includes.cs`
- Create: `src/Darkraise/Data/Query/QueryTranslator.Projections.cs`
- Create: `src/Darkraise/Data/Query/QueryTranslator.Wrapping.cs`

**Interfaces:**
- Consumes: none.
- Produces: K2.

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: No new test, because the commit only moves members between partial files of one class, and every golden test of `tests/Darkraise.Tests/Data/Query` and `tests/Darkraise.Tests/Data/Sql` pins the text each moved member writes**

- [ ] **Step 2: Run the existing tests before the move**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data"`
Expected: PASS; note the total.

- [ ] **Step 3: Implement**

1. Make `QueryTranslator` and its nested `Translation` `partial` and move the members as K2 lists them, each file with the same `using`s it needs, the same namespace and `[Experimental]` usage. No member is renamed, reordered within its group beyond the move, or edited; `git diff --stat` shows only these five files and `git diff -M --color-moved=zebra` shows moved lines only (apart from the `partial` keywords and file headers).
2. Change no test.

- [ ] **Step 4: Run the tests after the move**

Run: the Step 2 command.
Expected: PASS with the same total (A31).

- [ ] **Step 5: Commit**

`git commit -m "refactor(data): split the query translator"` with the five files.

### Task 4: Ledger test model and oracle

**Files:**
- Create: `tests/Darkraise.Data.Testing/Model/Grouping/LedgerModel.cs`, `tests/Darkraise.Data.Testing/Query/LedgerOracle.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/GroupingQueries.cs`; Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: none.
- Produces: K3.

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Data.Testing/Behaviour/Postgres/GroupingQueries.cs::Ledger_seed_round_trips` (server row): after `LedgerOracle.CreateAsync`, `ledger.Orders.OrderBy(o => o.Id).ToListAsync()` equals the oracle's orders member by member (`PlacedOn` with `Kind` `Utc`, `LocalStamp` with `Kind` `Unspecified`, `Stamped` with offset zero, `Day`, `At`, `Status`, a NULL `Note`, `Reference`), `Customers` and `Lines` likewise, the seed holds every case K3 lists (asserted by counting each over the in-memory rows), and `OrderViews.CountAsync()` equals the order count; fails today because the model does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=Ledger_seed_round_trips systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. K3 as stated, after `RelationshipModel.cs` and `JoinOracle.cs` (schema scope, seeding through the context, `SameRows`, the statement log). The view `OrderView` is created by the oracle with a raw statement after `EnsureCreatedAsync` (`CREATE VIEW "OrderView" AS SELECT "Id", "Total" FROM "Order"`).
2. `Offline()` uses the offline connection string the golden tests use (`Host=localhost;Username=none;Database=none`).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

`git commit -m "test(data): add the ledger model and oracle"` with the four files.

### Task 5: Date and time members

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlTree.cs`, `src/Darkraise/Data/Sql/SqlDialect.cs` (and the PostgreSQL dialect beside it), `src/Darkraise/Data/Query/ExpressionTranslator.cs`, `src/Darkraise/Data/Query/NullSemantics.cs`
- Test: `tests/Darkraise.Tests/Data/Query/DateMemberGoldenTests.cs`

**Interfaces:**
- Consumes: K3.
- Produces: K4's three date nodes.

**Items:** 8
**Depends on:** Task 4
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `DateMemberGoldenTests::Members` (golden theory, one row per member and column of §3.11's table): `Select(o => o.PlacedOn.Year)` writes `EXTRACT(YEAR FROM "t0"."PlacedOn" AT TIME ZONE 'UTC')::integer`; `LocalStamp.Month` writes `EXTRACT(MONTH FROM "t0"."LocalStamp")::integer`; `Day`, `DayOfYear` (`DOY`), `DayOfWeek` (`DOW`), `Hour`, `Minute` likewise; `Second` writes `EXTRACT(SECOND FROM date_trunc('second', x))::integer`; the same over `Stamped`, `Day` (date fields only) and `At` (time fields only); `LocalStamp.Date` writes `date_trunc('day', "t0"."LocalStamp")`, `PlacedOn.Date` `date_trunc('day', "t0"."PlacedOn", 'UTC')`, `Stamped.Date` `date_trunc('day', "t0"."Stamped" AT TIME ZONE 'UTC')`; `DateOnly.FromDateTime(o.PlacedOn)` writes `("t0"."PlacedOn" AT TIME ZONE 'UTC')::date` and over `LocalStamp` `"t0"."LocalStamp"::date`; a nullable column through `.Value` reads the same; fails today because `ExpressionTranslator.Member` translates no date member.
- `DateMemberGoldenTests::Date_compared_with_a_value` (golden): `Where(o => o.PlacedOn.Date == value)` with a `Utc` value sends one `timestamp with time zone` parameter; with an `Unspecified` value it throws `ArgumentException` before a connection is rented; `LocalStamp.Date == value` accepts `Unspecified` and throws for `Utc` (A28); fails today for the same reason.
- `DateMemberGoldenTests::Refused_members` (unit): `PlacedOn.AddDays(1)`, `.Millisecond`, `.Ticks`, `.TimeOfDay` each throw `NotSupportedException` and cache no text; `DayOfWeek` projected reads as `DayOfWeek` (its plan's result type); passes for the refusals today and fails for the `DayOfWeek` plan.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~DateMemberGoldenTests"`
Expected: FAIL (the member rows throw `NotSupportedException`).

- [ ] **Step 3: Implement**

1. K4's `SqlDateField`, `SqlDatePart`, `SqlDateTruncate`, `SqlAtUtc`; one overridable `SqlDialect` member per form, implemented by the PostgreSQL dialect with §3.3's text. The three text literals are written by these members only.
2. `ExpressionTranslator.Member` and `Call` per §3.11's table, choosing the `AT TIME ZONE 'UTC'` form from the operand's store type; `DayOfWeek` maps as its integer. The Kind check of a value compared with a `Date` result reuses the existing check of a column of the result's store type.
3. `NullSemantics` treats the three nodes' operands as values.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `… "FullyQualifiedName~Darkraise.Tests.Data.Query"` to confirm the older golden texts.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): translate date and time members"` with the changed files.

### Task 6: Grouping, subquery and set-source SQL nodes

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlTree.cs`, `src/Darkraise/Data/Sql/SqlDialect.cs` (and the PostgreSQL dialect beside it)
- Test: `tests/Darkraise.Tests/Data/Sql/SelectGenerationTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: K4 (`GroupBy`, `Having`, `SqlAggregate.Filter`/`Distinct`, `SqlScalarSubquery`, `SqlSetKind`, `SqlSetSource`).

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Data/Sql/SelectGenerationTests.cs::Generates_select_forms`**

Added rows (hand-built trees, exact texts):
- a select with `GroupBy` of two columns and a `Having` writes `… WHERE p GROUP BY "t0"."A", "t0"."B" HAVING h ORDER BY …` in that clause order;
- `SqlAggregate` `Count` with `Filter` writes `COUNT(CASE WHEN p THEN 1 END)`; `Sum` with `Filter` `SUM(CASE WHEN p THEN x END)`; `Count`, `Sum`, `Average` with `Distinct` write `COUNT(DISTINCT x)`, `SUM(DISTINCT x)`, `AVG(DISTINCT x)`; `Count` with `Distinct` and `Filter` `COUNT(DISTINCT CASE WHEN p THEN x END)`; an aggregate other than `Count` with no operand still throws;
- `SqlScalarSubquery` writes `(SELECT … )` in parentheses wherever an expression stands;
- `SqlSetSource` of each `SqlSetKind` writes `((SELECT …) UNION (SELECT …)) AS "t2"`, `UNION ALL`, `INTERSECT`, `EXCEPT`, an operand with orderings and a limit keeping them inside its parentheses, placeholders numbered left to right across both operands.
Each row fails today because the member or node does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SelectGenerationTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

K4 and spec §3.3. The init-only members default to "absent", so every existing `new SelectExpression(…)` and `new SqlAggregate(…)` compiles and writes what it wrote. `SqlDialect` gets one overridable member for the set-operation keyword and one for the operand form.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Sql|FullyQualifiedName~Darkraise.Tests.Data.Query"`
Expected: PASS, older rows unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add grouping and set SQL nodes"` with the changed files.

### Task 7: Null semantics of the new nodes

**Files:**
- Modify: `src/Darkraise/Data/Query/NullSemantics.cs`
- Test: `tests/Darkraise.Tests/Data/Query/NullSemanticsGoldenTests.cs`

**Interfaces:**
- Consumes: K4.
- Produces: none.

**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

`tests/Darkraise.Tests/Data/Query/NullSemanticsGoldenTests.cs::New_nodes` (golden theory, one row per bullet), over hand-built trees through `NullSemantics.Rewrite` and the dialect, each pinning the generated text:
- a `Having` of `a = b` between nullable expressions is rewritten as a filter (the same text a `WHERE` of it gets), and an aggregate's `Filter` likewise;
- `GroupBy` expressions are rewritten as values (an equality inside one is the two-valued form);
- an equality inside the select of a `SqlScalarSubquery` and inside each operand of a `SqlSetSource` is expanded as in a top-level select;
- a `SqlScalarSubquery` of `COUNT(*)` and of `COALESCE(SUM(x), 0)` is not nullable, so `sub = $1` writes no `IS NULL` term; one of `MAX(x)` is nullable and writes it.
Each fails today because `Rewrite` does not visit the new members.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~NullSemanticsGoldenTests"`
Expected: FAIL (new rows).

- [ ] **Step 3: Implement**

Spec §3.12. `QueryPrinter` is taught any new expression it would otherwise print through `Expression.ToString()`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): apply null semantics to new nodes"` with the two files.

### Task 8: GroupBy keys and group aggregates

**Files:**
- Create: `src/Darkraise/Data/Query/QueryTranslator.Grouping.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (the `GroupBy` case, `GroupingElement`, the grouping state), `QueryTranslator.Wrapping.cs` (`Current`, `Wrap`, `State`)
- Test: `tests/Darkraise.Tests/Data/Query/GroupingGoldenTests.cs`

**Interfaces:**
- Consumes: K2, K3, K4, Task 5's members (a key part `o.PlacedOn.Year`).
- Produces: K5's grouping state and `GroupingElement`.

**Items:** 1
**Depends on:** Task 3, Task 5, Task 6, Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Golden rows over `LedgerOracle.Offline()` through `StatementsForTest`, each pinning the whole statement and its values:
- `GroupingGoldenTests::Aggregates` (A1): `Orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count(), Total = g.Sum(o => o.Total), Low = g.Min(o => o.Total), High = g.Max(o => o.Total), Mean = g.Average(o => o.Total) })` writes `SELECT "t0"."CustomerId", COUNT(*)::integer, COALESCE(SUM("t0"."Total"), 0), MIN("t0"."Total"), MAX("t0"."Total"), AVG("t0"."Total") FROM "Order" AS "t0" GROUP BY "t0"."CustomerId"`; `LongCount()` writes `COUNT(*)`; `Average` of `Line.Quantity` casts its operand to `double precision`.
- `GroupingGoldenTests::Keys` (A2, A29): the composite key `new { o.CustomerId, o.PlacedOn.Year }` writes both expressions in `GROUP BY` and reads `g.Key.Year` as the same expression; `GroupBy(o => o.Total > t)` and `GroupBy(o => 1)` write one placeholder for the value, the same `$n` in `GROUP BY` and the select list; the element-selector overload aggregates the selected element; the result-selector overloads `(k, g) => …` write the same text as the `Select` form; `GroupBy(o => o.Customer.Name)` joins `"Customer"`; `GroupBy(o => o.PlacedOn.Date)` groups by `date_trunc('day', "t0"."PlacedOn", 'UTC')`.
- `GroupingGoldenTests::Filtered_and_distinct` (A3): `g.Count(o => o.Total > t)` and `g.Where(o => o.Total > t).Count()` write `COUNT(CASE WHEN "t0"."Total" > $1 THEN 1 END)::integer`; `g.Where(p).Sum(o => o.Total)` writes `COALESCE(SUM(CASE WHEN p THEN "t0"."Total" END), 0)`; `g.Select(o => o.Note).Distinct().Count()` writes `(COUNT(DISTINCT "t0"."Note") + COALESCE(MAX(CASE WHEN "t0"."Note" IS NULL THEN 1 ELSE 0 END), 0))::integer`; over the non-nullable `Total` it writes `COUNT(DISTINCT "t0"."Total")::integer`; `Distinct().Sum()` writes `SUM(DISTINCT …)`; `Distinct().Max()` writes `MAX(…)`; two `Where` calls are one conjunction; the text holds no `FILTER`.
- `GroupingGoldenTests::Refused_group_reads` (A5): `g.OrderBy(o => o.Total).Take(2).Sum(o => o.Total)` throws `NotSupportedException` ending in M2; `g.Select(o => new { o.Id, o.Total }).Distinct().Count()`, a `GroupBy` with a comparer, `GroupBy(o => o.Customer)`, `g.Min(o => o.Status)` each throw `NotSupportedException`; `TextsPerShape` is unchanged after each.
- `GroupingGoldenTests::Grouping_a_paged_select`: `Orders.OrderBy(o => o.Id).Take(n).GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count() })` groups a derived table that keeps the `ORDER BY … LIMIT` (A24's translating half); a distinct select is wrapped the same way.
All fail today because `GroupBy` is refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~GroupingGoldenTests"`
Expected: FAIL (`NotSupportedException` from the operator switch).

- [ ] **Step 3: Implement**

1. Spec §3.4 "GroupBy" and "Reading a group", decisions 8 and 9. The key selector is translated once; its `SqlExpression`s are the select's `GROUP BY` and what `g.Key` and its members bind to. The select is wrapped first when it pages, is distinct or is already grouped, dropping its orderings.
2. The group reads are bound by the translation's binder (`Bind` asks `Grouping` first when the lambda's parameter is a `GroupingElement`): the chain between `g` and the aggregate holds only `Where`, one `Select`, `Distinct`, in that order (M2 otherwise). Reuse the terminal aggregates' typing (`Aggregate`) for the outer forms (`COALESCE`, the casts).
3. K5's grouping state in `Current`, `Wrap`, `State`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `… "FullyQualifiedName~Darkraise.Tests.Data.Query"`.
Expected: PASS; older golden rows unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): translate GroupBy with aggregates"` with the changed files.

### Task 9: Operators after a GroupBy

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Grouping.cs`, `QueryTranslator.cs` (the operator switch's grouped cases), `QueryTranslator.Wrapping.cs` (terminals over a grouped select)
- Test: `tests/Darkraise.Tests/Data/Query/GroupingGoldenTests.cs`

**Interfaces:**
- Consumes: K5.
- Produces: none.

**Items:** 1
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `GroupingGoldenTests::Having` (A4): `GroupBy(o => o.CustomerId).Where(g => g.Count() > n).Select(g => new { g.Key, Total = g.Sum(o => o.Total) })` writes `… GROUP BY "t0"."CustomerId" HAVING COUNT(*)::integer > $1`; `.Select(…).Where(x => x.Total > t)` writes `HAVING COALESCE(SUM("t0"."Total"), 0) > $1`; both together are one `HAVING … AND …`; values `n` and `t` are parameters.
- `GroupingGoldenTests::Ordering_and_paging_groups` (A4): `.Select(…).OrderBy(x => x.Total).Skip(a).Take(b)` orders by the aggregate and pages the grouped select itself; a `Where` after the `Take` filters a derived table.
- `GroupingGoldenTests::Terminals_over_groups` (A4): `GroupBy(k).Select(…).CountAsync()` writes `SELECT COUNT(*)::integer FROM (SELECT … GROUP BY …) AS "t1"`; `GroupBy(k).CountAsync()`, `LongCountAsync()`, `AnyAsync()`, `AllAsync(g => g.Count() > 1)` and `GroupBy(k).Where(g => g.Count() > 1).CountAsync()` read a derived table of the key columns (with the `HAVING` inside it).
- `GroupingGoldenTests::Wrapped_before_composition`: a `Join` of the grouped select with `Customers` on the key, a second `GroupBy` over a grouped `Select`, and `SelectMany` after it each read the grouped select as a derived table.
- `GroupingGoldenTests::Final_groups_refused` (A5): `GroupBy(o => o.CustomerId).ToListAsync()`, `FirstAsync()` and the stream each throw `NotSupportedException` ending in M1.
All fail today because Task 8 refuses any operator after `GroupBy` other than the reducing `Select`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~GroupingGoldenTests"`
Expected: FAIL (new rows).

- [ ] **Step 3: Implement**

Spec §3.4 "After the GroupBy" (decision 7 and 6). A `Where` adds to `HAVING` while the select is grouped and neither pages nor is distinct, binding either the groups or the members of the grouped `Select`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): compose operators after GroupBy"` with the changed files.

### Task 10: Subqueries in a lambda

**Files:**
- Create: `src/Darkraise/Data/Query/QueryTranslator.Subqueries.cs`
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs` (re-entrant `Translate`, `RefuseSubqueries` and `Subqueries` deleted), `QueryTranslator.Projections.cs` (`Bind` asks `BindSequence`), `QueryTranslator.Joins.cs` (`InnerQuery` without `setRoot`)
- Test: `tests/Darkraise.Tests/Data/Query/SubqueryGoldenTests.cs`; Modify (superseded refusals only): `JoinGoldenTests.cs`, `OperatorGoldenTests.cs`, `NavigationGoldenTests.cs`, `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs`

**Interfaces:**
- Consumes: K2, K3, K4 (`SqlScalarSubquery`), K5.
- Produces: K6.

**Items:** 3, 4
**Depends on:** Task 7, Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `SubqueryGoldenTests::Navigation_predicates` (A8): `Customers.Where(c => c.Orders.Any(o => o.Total > t))` writes `WHERE EXISTS (SELECT 1 FROM "Order" AS "t1" WHERE "t1"."CustomerId" = "t0"."Id" AND "t1"."Total" > $1)`; `c.Orders.Any()` the same without the filter; `c.Orders.All(o => o.Total > t)` writes `NOT EXISTS (SELECT 1 … AND NOT (…))` with the predicate two-valued; over `Rel.BlogContext`, `p.Tags.Any(t => t.Label == l)` reads the join table inside the `EXISTS`.
- `SubqueryGoldenTests::Scalar_aggregates` (A8): `c.Orders.Count() > n` writes `(SELECT COUNT(*)::integer FROM "Order" AS "t1" WHERE "t1"."CustomerId" = "t0"."Id") > $1`; `Sum`, `Max`, `Min`, `Average`, `LongCount`, `Count(p)` in a predicate and in a projection write §3.6's forms; `db.Orders.Where(o => o.CustomerId == c.Id).Count()` (a `DbSet<T>` slot) writes the same subquery and lists the slot in `QueryText.SetSlots`.
- `SubqueryGoldenTests::Contains_over_a_subquery` (A9): `Orders.Where(o => ledger.Customers.Where(c => c.MinTotal > m).Select(c => (int?)c.Id).Contains(o.CustomerId))` writes `EXISTS (SELECT 1 FROM "Customer" AS "t1" WHERE "t1"."MinTotal" > $1 AND ("t1"."Id" = "t0"."CustomerId" OR ("t1"."Id" IS NULL AND "t0"."CustomerId" IS NULL)))` (the equality as `NullSemantics` expands it for these nullabilities); `ids.Contains(o.CustomerId)` over an `int?[]` value keeps its `= ANY($1)` text.
- `SubqueryGoldenTests::Composed_subqueries` (A12): `c.Orders.OrderBy(o => o.PlacedOn).Skip(1).Take(2).Sum(o => o.Total)` sums a derived table that holds the `ORDER BY … LIMIT … OFFSET` and reads `"t0"."Id"`; `c.Orders.Select(o => o.Status).Distinct().Count()` counts a `SELECT DISTINCT` derived table; `c.Orders.Join(ledger.Lines, o => o.Id, l => l.OrderId, (o, l) => l.Quantity).Sum()` writes `(SELECT COALESCE(SUM("t2"."Quantity"), 0) FROM "Order" AS "t1" INNER JOIN "Line" AS "t2" ON "t1"."Id" = "t2"."OrderId" WHERE "t1"."CustomerId" = "t0"."Id")`; `c.Orders.GroupBy(o => o.Status).Count()` writes `(SELECT COUNT(*)::integer FROM (SELECT "t1"."Status" AS "c0" FROM "Order" AS "t1" WHERE "t1"."CustomerId" = "t0"."Id" GROUP BY "t1"."Status") AS "t2")`.
- `SubqueryGoldenTests::Refusals` (A25, A34): an `Include` inside a counted sequence (`c.Orders.AsQueryable().Include(o => o.Lines).Count()`) is ignored and writes the plain count; `ledger.Orders.FromSql(…)` written inside a lambda throws ending in M8.
- The superseded rows: `JoinGoldenTests`, `OperatorGoldenTests`, `NavigationGoldenTests` and `data-relationships.acceptance.cs` stop expecting a refusal for `c.Orders.Any()`, `c.Orders.Count()`, a set in a predicate; those forms move to `SubqueryGoldenTests`; rows for forms still refused keep their refusal and expect a message without `"epic 17"` (the collection-in-projection rows keep `CollectionsLater` until Task 20).
All new rows fail today because `RefuseSubqueries` throws.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SubqueryGoldenTests"`
Expected: FAIL (`NotSupportedException`: "a query reads one set…").

- [ ] **Step 3: Implement**

1. K6 and spec §3.2 "Nested translations" and "Binding first", §3.6 "Where a sequence starts" (navigation, skip navigation, `DbSet<T>` slot; the spliced query arrives with Task 14, the `GroupJoin` group with Task 13) and "Expression positions" except the `First`/`Single` rows (Task 12). `Contains` with a scalar item is `EXISTS` with an ordinary `=` (decision 10); the array form applies when the receiver is a value that is not a query.
2. Every operator of the outer level composes inside the nested translation with the existing wrapping rules (decision 12).
3. Delete `RefuseSubqueries`, `SubqueryFinder` and `ExpressionTranslator.Subqueries`; a sequence call the binder cannot bind is refused by `Refused` with a reason naming what is accepted.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data"`
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): translate subqueries in lambdas"` with the changed files.

### Task 11: Set operations

**Files:**
- Create: `src/Darkraise/Data/Query/QueryTranslator.SetOperations.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (the four cases; tracking follows both operands)
- Test: `tests/Darkraise.Tests/Data/Query/SetOperationGoldenTests.cs`

**Interfaces:**
- Consumes: K4 (`SqlSetSource`), K6 (`Sequence` for the second operand).
- Produces: none.

**Items:** 2
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `SetOperationGoldenTests::Operations` (A6): `Customers.Select(c => c.Name).Union(Customers.Where(c => c.MinTotal > m).Select(c => c.Name))` writes `SELECT "t2"."c0" FROM ((SELECT "t0"."Name" AS "c0" FROM "Customer" AS "t0") UNION (SELECT "t1"."Name" AS "c0" FROM "Customer" AS "t1" WHERE "t1"."MinTotal" > $1)) AS "t2"`; `Concat` writes `UNION ALL`, `Intersect` `INTERSECT`, `Except` `EXCEPT`; two entity operands list the entity's columns in model order on both sides and yield an entity plan; two operands of one anonymous type pair by member; two initializers of one DTO binding the same members in another order are re-ordered.
- `SetOperationGoldenTests::Operands` (A6): an operand `OrderBy(…).Take(n)` keeps `ORDER BY … LIMIT $n` inside its parentheses and an unpaged operand's `OrderBy` is dropped; `OrderBy`, `Where`, `Take` and `CountAsync` after the operation read the derived table; a grouped select as an operand is written whole; parts whose store types differ are cast on both sides to the kind's written type; a subquery that holds a set operation while reading the outer row (`c.Orders.Select(o => o.Total).Union(c.Orders.Select(o => c.MinTotal)).Count()`) counts the set source's derived table inside the scalar subquery (A12).
- `SetOperationGoldenTests::Include_and_tracking` (A6): `a.Union(b).Include(c => c.Orders)` joins `"Order"` to the set source's derived table; a query with a `Database.SqlQuery<T>` root as its second operand is untracked (the translated query's tracking flag).
- `SetOperationGoldenTests::Refusals` (A7): an enum stored as text against the same enum stored as integer; `Customers.Cast<object>().Union(Orders)`; `Customers.Union(Customers.Select(c => new Customer { Id = c.Id }))`; two DTO initializers binding different members; an overload with a comparer; an in-memory list as the second operand; an operand with an `Include` (ending in M3) each throw `NotSupportedException`; a second operand that is a set of another `LedgerContext` instance throws the foreign-set `InvalidOperationException` through `Prepare` (K7's seam); `TextsPerShape` is unchanged after each.
All fail today because the four operators are refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SetOperationGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

Spec §3.5 (decision 15). The shape comparison walks both operands' elements part by part and names both parts in a mismatch. The untracked check that follows the first argument today is widened to both operands.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): translate set operations"` with the changed files.

### Task 12: One element as a scalar subquery

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Subqueries.cs`
- Test: `tests/Darkraise.Tests/Data/Query/SubqueryGoldenTests.cs`

**Interfaces:**
- Consumes: K6, K11 (M10).
- Produces: none.

**Items:** 3
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `SubqueryGoldenTests::First_as_a_value` (A10): `Select(c => c.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault())` writes `COALESCE((SELECT "t1"."Total" FROM "Order" AS "t1" WHERE "t1"."CustomerId" = "t0"."Id" ORDER BY "t1"."PlacedOn" DESC LIMIT 1), 0)`; `c.Orders.OrderBy(o => o.Id).First().Total` and `c.Orders.Select(o => (Guid?)o.Reference).FirstOrDefault()` write `(SELECT … LIMIT 1)` with no `COALESCE`; a `bool` member under `FirstOrDefault` coalesces to `FALSE`; `c.Orders.First().Customer.Name` joins `"Customer"` inside the subquery; `First(o => o.Total > t)` adds the predicate.
- `SubqueryGoldenTests::Single_as_a_value` (A11): `c.Orders.Select(o => o.Total).Single()` writes `(SELECT "t1"."Total" FROM "Order" AS "t1" WHERE "t1"."CustomerId" = "t0"."Id")` with no `LIMIT` and no `ORDER BY` even when the sequence orders; `SingleOrDefault()` writes `COALESCE((SELECT …), 0)`.
- `SubqueryGoldenTests::First_refusals` (A10): `c.Orders.Select(o => o.Reference).FirstOrDefault()` throws `NotSupportedException` ending in M10 with `{type}` `Guid`; the same for `DateTime` and the enum `Status`; an entity-valued `c.Orders.First()` in a `Where` operand that is not an entity comparison throws `NotSupportedException`.
All fail today because Task 10 refuses `First` and `Single` on a sequence.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SubqueryGoldenTests"`
Expected: FAIL (new rows).

- [ ] **Step 3: Implement**

Spec §3.6 "One element as a value" (decision 11). The subquery is nullable unless coalesced. An entity-valued `First` in a projection member stays refused here with a reason; Task 20 makes it a join position.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): read one element as a subquery"` with the two files.

### Task 13: GroupJoin groups and subqueries over groups

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Subqueries.cs` (the `GroupElement` start), `QueryTranslator.Grouping.cs` (the two-step form)
- Test: `tests/Darkraise.Tests/Data/Query/SubqueryGoldenTests.cs`, `GroupingGoldenTests.cs`

**Interfaces:**
- Consumes: K5, K6.
- Produces: `Translation.WrapGroups(LambdaExpression lambda)`: translates the lambda's group aggregates into the grouped select, wraps it and returns the element over the derived table's key and aggregate columns (used again by Task 22).

**Items:** 1, 3
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `SubqueryGoldenTests::GroupJoin_groups` (A13): `Customers.GroupJoin(Orders, c => c.Id, o => o.CustomerId, (c, g) => new { c.Name, N = g.Count(), Total = g.Sum(o => o.Total) })` writes two correlated scalar subqueries over `"Order"`, each under an alias of its own, on `"t1"."CustomerId" = "t0"."Id"` (with the nullable key's equality as `KeyCondition` writes it); `GroupJoin(…, (c, g) => new { c, g }).Where(x => x.g.Any())` writes `EXISTS`; the `GroupJoin` + `SelectMany(x => x.g.DefaultIfEmpty(), …)` form keeps its existing `LEFT JOIN` text byte for byte; a group that reaches the result (`(c, g) => new { c, g }` then `ToListAsync`) throws `NotSupportedException`.
- `GroupingGoldenTests::Subquery_over_groups` (A35): `Orders.GroupBy(o => o.PlacedOn.Year).Select(g => new { g.Key, N = g.Count(), Others = ledger.Orders.Count(o => o.PlacedOn.Year == g.Key) })` writes `SELECT "t1"."c0", "t1"."c1", (SELECT COUNT(*)::integer FROM "Order" AS "t2" WHERE EXTRACT(YEAR FROM "t2"."PlacedOn" AT TIME ZONE 'UTC')::integer = "t1"."c0") FROM (SELECT EXTRACT(…)::integer AS "c0", COUNT(*)::integer AS "c1" FROM "Order" AS "t0" GROUP BY EXTRACT(…)::integer) AS "t1"`; the same subquery in `Where(g => ledger.Orders.Count(…) > n)` filters the derived table with `WHERE`, not `HAVING`.
Both fail today: a `GroupJoin` group read is refused, and a subquery in a lambda over groups is written into the grouped select.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SubqueryGoldenTests|FullyQualifiedName~GroupingGoldenTests"`
Expected: FAIL (new rows).

- [ ] **Step 3: Implement**

1. Spec §3.6 "A standalone GroupJoin": each read of the group translates the inner sequence's tree again (`GroupElement.Call`) under new aliases, filtered by the key condition.
2. Spec §3.4 "A subquery in a lambda over groups": a lambda over groups that holds a sequence call other than the group's own aggregates goes through `WrapGroups`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `… "FullyQualifiedName~JoinGoldenTests"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): read GroupJoin groups as subqueries"` with the changed files.

### Task 14: Captured-query splice

**Files:**
- Create: `src/Darkraise/Data/QuerySplicer.cs`
- Modify: `src/Darkraise/Data/Query/QueryCache.cs` (splice shapes), `src/Darkraise/Data/QueryExecutor.cs` (`Prepare`), `src/Darkraise/Data/ContextQueryProvider.cs` (`StatementsForTest`, `TranslateForTest`)
- Test: `tests/Darkraise.Tests/Data/Query/CapturedQueryTests.cs`

**Interfaces:**
- Consumes: K6 (a spliced tree is an ordinary sequence start), K11 (M9, M11, M14).
- Produces: K7.

**Items:** 6
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `CapturedQueryTests::Splices_and_shares_a_text` (A14): with `IQueryable<Order> recent = ledger.Orders.Where(o => o.PlacedOn > since)`, `Customers.Where(c => recent.Any(o => o.CustomerId == c.Id))` through `StatementsForTest` writes the `EXISTS` over `"Order"` with `since` as `$1` in the values; `Prepare` twice with two `since` values returns the same `QueryText` instance and `Hits` rises by one; a captured query that captures another translates with both values as parameters; two captured queries of different shapes in the same outer tree yield two texts (`TextCount` rises by two); `IQueryable<Order> all = ledger.Orders` (a `DbSet<T>` held in an `IQueryable<T>` variable) used as `all.Any(o => o.CustomerId == c.Id)` splices to the set's root and writes the same text as `ledger.Orders.Any(…)` written inline, with an empty `SetSlots`.
- `CapturedQueryTests::Composed_inside_the_lambda` (A14): `Customers.Where(c => recent.Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))` sends `since` and `t` as parameters and its second `Prepare` is a cache hit.
- `CapturedQueryTests::Splice_shapes_in_the_cache` (A14): after the first test's query, `TextsPerShape()` lists the outer tree's splice shape with 0 texts and `ShapeCount` counts it; a cache of capacity 4 filled with five distinct captured-query shapes evicts (`Evictions` > 0) and a splice shape no longer listed is captured again on its next use.
- `CapturedQueryTests::Failures_before_any_io` (A15): through `Prepare` (K7's seam): a captured `IQueryable<Order>` of another `LedgerContext` instance, and `IQueryable<int> ids = shop.Set<Rel.Order>().Select(o => o.Id)` of a `Rel.ShopContext` (another model) used as `Customers.Where(c => ids.Contains(c.Id))`, each throw `InvalidOperationException` with the foreign-set message; a null `IQueryable<Order>` throws `InvalidOperationException` M14; `IQueryable<Order> q = null!; q = ledger.Orders.Where(o => q.Any())` executed throws M11; `new List<Order>().AsQueryable()` captured throws `NotSupportedException`; `IEnumerable<int> ids = ledger.Customers.Select(c => c.Id)` used as `ids.Contains(o.Id)` throws `NotSupportedException` ending in M9; a captured `recent = ctxA.Orders.Join(ctxB.Customers, …)` run on `ctxA`, and `ctxA.Customers.Where(c => ctxB.Orders.Any(o => o.CustomerId == c.Id))`, each throw the foreign-set `InvalidOperationException`; the offline contexts prove no connection is rented; `TextCount` is unchanged after each.
- `CapturedQueryTests::Tracking_is_query_wide` (A20): a captured `ledger.Orders.AsNoTracking()` used only in a predicate makes the translated query untracked.
- `CapturedQueryTests::Concurrent_splices` (unit): 8 tasks each preparing the same captured-query tree 200 times with distinct values on contexts sharing one cache all get texts whose SQL is identical, with no exception, and `TextCount` is 1.
All fail today because an `IQueryable` slot is refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~CapturedQueryTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. K7 and spec §3.7, decision 13. `Splice` loops: `cache.FindSplice` on the current tree; for each slot whose static type is an `IQueryable` other than `DbSet<T>`, run the checks in §3.7's order (null → M14; `Provider` not a `ContextQueryProvider` → `NotSupportedException`; a provider that is not the executing one → the foreign-set `InvalidOperationException`), then replace the slot's subtree in the live tree with the value's `Expression`; more than 32 splices → M11.
2. The cache lists a splice shape in its table when first captured, stamps it on each match, counts it against the capacity and removes it in the same sweep as a text, under the lock the table already uses; `ShapeCount` and `TextsPerShape` document that a splice shape holds no text. The uncached path splices too.
3. `Prepare` calls `Splice` first, looks the final tree's text up, and runs `ForeignRoots.Find` over the final tree on every execution. `StatementsForTest` and `TranslateForTest` splice the same way.
4. A slot whose value is a query of this module at run time but whose static type is not `IQueryable` is refused with M9 before the null pattern would enumerate it.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Query"`
Expected: PASS, `QueryCacheTests` included.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): splice captured queries"` with the changed files.

### Task 15: Raw roots carry their owner

**Files:**
- Modify: `src/Darkraise/Data/Query/RawQueryRootExpression.cs`, `src/Darkraise/Data/QueryExecutor.cs` (the foreign-set subject), the callers of `RawQueryRootExpression.Create`
- Test: `tests/Darkraise.Tests/Data/Query/CapturedQueryTests.cs`

**Interfaces:**
- Consumes: K7.
- Produces: none.

**Items:** 7
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `CapturedQueryTests::Raw_roots_of_another_context` (A15, register row 7): through `Prepare` (K7's seam), `ctxA.Customers.Join(ctxB.Orders.FromSql($"select * from \"Order\""), c => c.Id, o => o.CustomerId, (c, o) => c.Id)` throws `InvalidOperationException` whose message is the foreign-set message with the subject `FromSql query of another context instance`; the same for `FromSqlRaw`, for `ctxB.Database.SqlQuery<int>(…)` as the second operand of a `Union` (subject `SqlQuery query of another context instance`), and for a raw root of `ctxB` inside a captured query of `ctxA`; the same queries with `ctxA` in place of `ctxB` translate; fails today because the raw root carries no owner and the query translates.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~CapturedQueryTests"`
Expected: FAIL (no exception thrown).

- [ ] **Step 3: Implement**

Spec §3.7 "FromSql roots carry their owner": `RawQueryRootExpression.Create` takes and sets `Owner` for `FromSql`, `FromSqlRaw`, `SqlQuery` and `SqlQueryRaw`; `ForeignRoots` reports a raw root with its `RawOrigin` in the subject.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~CapturedQueryTests|FullyQualifiedName~Raw"`
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "fix(data): check the context of raw query roots"` with the changed files.

### Task 16: Entity equality

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Projections.cs` (the entity comparison in `Bind`), `QueryTranslator.Subqueries.cs` (`Contains(entity)`), `src/Darkraise/Data/Sql/SqlTree.cs` (`ParameterKey.Part`), `src/Darkraise/Data/Query/ValueSlots.cs` (the key-part plan)
- Test: `tests/Darkraise.Tests/Data/Query/EntityEqualityGoldenTests.cs`; Modify (superseded refusal only): `tests/Darkraise.Tests/Data/Query/NavigationGoldenTests.cs` (the row that expects `o.Customer == customer` to throw)

**Interfaces:**
- Consumes: K6.
- Produces: K10.

**Items:** 10
**Depends on:** Task 10
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `EntityEqualityGoldenTests::Compared_with_a_value` (A26): `Orders.Where(o => o.Customer == customer)` with a `Customer` whose `Id` is 7 writes `WHERE "t0"."CustomerId" = $1` with the value `7` and no join; `!=` writes the negation through `NullSemantics`; `o.Customer.Equals(customer)` the same as `==`; a null `customer` writes `"t0"."CustomerId" IS NULL` with no parameter; `Customers.Where(c => c == customer)` compares `"t0"."Id"`; the parameter's `ParameterKey.Part` is 1; with sensitive data logging off a failing value check names no key value.
- `EntityEqualityGoldenTests::Compared_with_an_entity` (A26): `o.Customer == o.Backup` writes `"t0"."CustomerId" = "t0"."BackupId" OR ("t0"."CustomerId" IS NULL AND "t0"."BackupId" IS NULL)` with no join; `!=` its negation.
- `EntityEqualityGoldenTests::Contains_an_entity` (A26): `Customers.Where(c => c.Orders.Contains(order))` writes `EXISTS (SELECT 1 FROM "Order" AS "t1" WHERE "t1"."CustomerId" = "t0"."Id" AND "t1"."Id" = $1)`; `ledger.Orders.Where(o => o.Total > t).Contains(order)` in a predicate writes the `EXISTS` with both parameters.
- `EntityEqualityGoldenTests::Refusals` (A27): `o.Customer == (object)line`-style operands of two entity types, two `OrderView`s compared, `list.Contains(o.Customer)` over a `List<Customer>` value, `OrderBy(o => o.Customer)` and `Join(…, o => o.Customer, c => c, …)` each throw `NotSupportedException` before a connection is rented; a captured value typed `object` holding a `Line` compared with `o.Customer` throws `InvalidOperationException`; `TextsPerShape` is unchanged after each.
All translating rows fail today because an entity comparison with a value is refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~EntityEqualityGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

Spec §3.10 (decision 19). One `ParameterPlan` per key part, keyed by K10's `Part`, reading the value through the key property's getter when the parameters are written; a reference navigation on the dependent side is read as its foreign-key columns. Every existing `new ParameterKey(slot, variant)` keeps `Part` 0, so existing placeholders and texts are unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data"`
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): compare entities by key"` with the changed files.

### Task 17: Behaviour rows: grouping, sets, subqueries, dates, equality

**Files:**
- Modify: `tests/Darkraise.Data.Testing/Behaviour/Postgres/GroupingQueries.cs`, `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: K3 and the translations of Tasks 5 to 16.
- Produces: none.

**Items:** 1, 2, 3, 4, 6, 8, 10
**Depends on:** Task 11, Task 12, Task 13, Task 14, Task 15, Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Server rows in `GroupingQueries`, each comparing with LINQ to Objects over `LedgerOracle`'s rows on postgres-14 and postgres-18:
- `Query_grouping_Aggregates` (A1, A2, A3, A29): the queries of `GroupingGoldenTests::Aggregates`, `Keys` and `Filtered_and_distinct`, the NULL-key group included; `Mean` compared to 1e-9; the year-and-month and `PlacedOn.Date` keys.
- `Query_grouping_HavingAndPaging` (A4): `Having`, `Ordering_and_paging_groups` and `Terminals_over_groups`' queries; an aggregate over a filter that leaves a group empty (`g.Where(p).Max(…)` into a nullable member is `null`).
- `Query_grouping_SubqueryOverGroups` (A35): both A35 queries.
- `Query_sets_Operations` (A6): the four operations over scalars, entities and an anonymous type with duplicates and NULLs; a paged operand; entities from a `Union` are one tracked object per key (`ChangeTracker` count); `Union(…).Include(c => c.Orders)` loads the orders; a `SqlQuery<int>` operand leaves the context tracking nothing.
- `Query_subqueries_Predicates` (A8, A9, A12, A13): each query of `SubqueryGoldenTests::Navigation_predicates`, `Scalar_aggregates`, `Contains_over_a_subquery`, `Composed_subqueries` and `GroupJoin_groups` for customers with and without orders; `Max` over no order is `null` in a nullable member and throws `InvalidOperationException` naming the member when read into a non-nullable one.
- `Query_subqueries_OneElement` (A10, A11): the `First`/`FirstOrDefault` forms; `First()` over no row into a non-nullable member throws `InvalidOperationException` when the row is read; `Single()` returns the value for the customer with exactly one order, and over all customers the statement fails with `DatabaseServerException` (the driver's `DatabaseException` subtype) whose `SqlState` is `21000`; `SingleOrDefault()` over no order yields `0`.
- `Query_captured_Queries` (A14, A15): the three translating forms of A14 equal LINQ to Objects, with the statement log showing one text for two values; a captured query of another context throws before any statement is logged.
- `Query_dates_Members` (A28): inside `await ledger.Database.BeginTransactionAsync()`, after `ExecuteSqlRawAsync("SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh'")` and with `Database.SqlQueryRaw<string>("select current_setting('TimeZone') as \"Value\"")` asserted to return `Asia/Ho_Chi_Minh` on the transaction's connection before and after the queries, every member of §3.11 over `PlacedOn`, `LocalStamp`, `Stamped`, `Day` and `At` equals the C# member of the value the module reads, for every seeded order; `DayOfWeek` of the Sunday row is `DayOfWeek.Sunday`; `Where(o => o.PlacedOn.Date == value)` equals LINQ to Objects for a `Utc` value.
- `Query_equality_Entities` (A26): each translating query of `EntityEqualityGoldenTests` equals LINQ to Objects over tracked instances, with a tracked and a detached `customer`.
Each fails today because the row does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=Query_grouping_Aggregates,Query_grouping_HavingAndPaging,Query_grouping_SubqueryOverGroups,Query_sets_Operations,Query_subqueries_Predicates,Query_subqueries_OneElement,Query_captured_Queries,Query_dates_Members,Query_equality_Entities systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

1. Write the nine rows after `RelationshipQueries`' pattern and list them in `BehaviourSuite.All`.
2. A row that differs from LINQ to Objects in a way spec §3.4 to §3.6 does not state is a defect of the translating task: fix the translator and add the golden row that pins the fix; never weaken the comparison.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then the full `BehaviourSuiteTests` class with the servers up; then `python3 tools/data/servers.py down`.
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

`git commit -m "test(data): add grouping and subquery rows"` with the two files (and any translator fix in a commit of its own).

### Task 18: Numbered builder and paged SelectMany inners

**Files:**
- Create: `src/Darkraise/Data/Query/SequenceSteps.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Includes.cs` (`Filtered` over `Numbered`), `QueryTranslator.Joins.cs` (`SelectMany`, `RefusePaging`)
- Test: `tests/Darkraise.Tests/Data/Query/JoinPositionGoldenTests.cs`; Modify (superseded refusal only): the `SelectMany` inner with `Take` row of `JoinGoldenTests.cs`

**Interfaces:**
- Consumes: K2, K6, K11 (M4, M5).
- Produces: K8.

**Items:** 5
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `JoinPositionGoldenTests::Paged_SelectMany_inner` (A16): `Customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(2))` writes `FROM "Customer" AS "t0" INNER JOIN (SELECT …, ROW_NUMBER() OVER (PARTITION BY "t1"."CustomerId" ORDER BY "t1"."PlacedOn" DESC, "t1"."Id") AS "rn" FROM "Order" AS "t1") AS "t2" ON "t0"."Id" = "t2"."CustomerId" AND "t2"."rn" <= $1` (the column aliases as the filtered-include form writes them) with the value `2`; with `Skip(1)` the range is `rn > $1 AND rn <= $2` with values `1` and `3`; with `DefaultIfEmpty()` the join is `LEFT JOIN`; over `Post.Tags` the derived table joins the join table and partitions by its owner column; an inner `Where(o => o.Total > t)` is inside the derived table; an uncorrelated paged inner (`ledger.Orders.OrderBy(o => o.Id).Take(2)`) is a `CROSS JOIN` to its derived table.
- `JoinPositionGoldenTests::Inner_refusals` (A17): `c.Orders.OrderBy(o => o.PlacedOn)` (no paging) throws `NotSupportedException` ending in M4; `ledger.Orders.Where(o => o.CustomerId == c.Id).Take(2)` and `c.Orders.Where(o => o.Total > c.MinTotal).Take(3)` throw `NotSupportedException` ending in M5.
- `IncludeGoldenTests` (existing, unedited): every filtered-include row passes with its text byte-identical.
The new rows fail today because a `SelectMany` inner that pages is refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~JoinPositionGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

K8 and spec §3.8 "SelectMany with a paged inner" and "One builder, and what a paged inner may read". A reference navigation read by a step joins inside the derived table. A step that reads the outer row in a paged join position is refused with M5.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~JoinPositionGoldenTests|FullyQualifiedName~IncludeGoldenTests|FullyQualifiedName~JoinGoldenTests|FullyQualifiedName~SplitQueryTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): page SelectMany inners by row number"` with the changed files.

### Task 19: Shaper completion and collection plans

**Files:**
- Modify: `src/Darkraise/Data/Query/EntityShaper.cs` (`IGroupingShaper<T>`, `ElementReader<T>`, `IncludeShaper`, `UpcastShaper`), `src/Darkraise/Data/Query/ProjectionPlan.cs`, `src/Darkraise/Data/Query/ProjectionShaper.cs` (`NewShaper`, the whole-result collection shaper)
- Test: `tests/Darkraise.Tests/Data/Query/CollectionShapingTests.cs`

**Interfaces:**
- Consumes: K1.
- Produces: K9.

**Items:** 11
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Server-less tests over `TestRowReader` rows and hand-built plans (K9), through `ElementReader<T>`:
- `CollectionShapingTests::Completes_a_list_member`: a `NewProjection` of an anonymous type `(string Name, List<Order> Orders)` with identity ordinals; rows `(Ann, o1) (Ann, o2) (Bob, NULL…)` yield two results in order, `Ann` with two orders and `Bob` with an empty list, each result yielded only after its last row.
- `CollectionShapingTests::Array_and_bound_list`: an array member completes to `Order[]`; a member bound by an initializer (`new Dto { Name = …, Totals = … }`) receives its `List<decimal>` at completion.
- `CollectionShapingTests::Side_by_side_collections`: two collections whose rows are the product of 2 orders and 3 totals yield 2 and 3 elements, each once, in first-occurrence order.
- `CollectionShapingTests::Null_element_against_absent_row`: a scalar collection of `string?` with hidden key ordinals holds a `null` for a row whose key is present and element NULL, and nothing for a row whose key is NULL.
- `CollectionShapingTests::Identity_by_key_and_by_row_number`: elements are told apart by a key ordinal set and by a row-number ordinal; two rows with one identity add one element.
- `CollectionShapingTests::Whole_result_collection`: a plan whose whole result is one collection per run yields one `List<Order>` per identity.
- `CollectionShapingTests::Scalar_kinds`: a scalar list of each `ScalarKind` reads its column through the kind's reader.
- `IncludeShapingTests`, `StreamTests`, `StreamDisposalTests` (existing, unedited) pass.
The new tests fail today because `CollectionProjection` and `Complete` do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~CollectionShapingTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

K9 and spec §3.9 (decision 21). `ElementReader` takes a grouping shaper's result from `Complete` when a run ends; `IncludeShaper.Complete` returns the root it built. A `NewShaper` whose plan holds a collection defers: `Begin` reads the other arguments and bound values and starts each collection through K1, `Continue` adds while the result's identity is unchanged, `Complete` completes each collection and invokes the constructor or setters. An element is added when its identity columns are not NULL and differ from every identity the collection holds.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~CollectionShapingTests|FullyQualifiedName~IncludeShapingTests|FullyQualifiedName~StreamTests|FullyQualifiedName~StreamDisposalTests|FullyQualifiedName~ProjectionShaperTests|FullyQualifiedName~SplitQueryTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): complete results with collections"` with the changed files.

### Task 20: Collections and one element in a projection

**Files:**
- Create: `src/Darkraise/Data/Query/QueryTranslator.Collections.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Projections.cs` (`Build` carries a `CollectionElement`; `Plan` writes K9; `RefuseCollections` and `CollectionsLater` deleted), `QueryTranslator.Wrapping.cs` (`Result` joins the carried collections)
- Test: `tests/Darkraise.Tests/Data/Query/CollectionProjectionGoldenTests.cs`; Modify (superseded refusals only): `NavigationGoldenTests.cs`, `tests/Darkraise.Tests/Data/data-relationships.acceptance.cs`

**Interfaces:**
- Consumes: K5 (`CollectionElement`), K8, K9, K11 (M13, M15), K12.
- Produces: the carried-collection join at `Result` (used by Tasks 21 and 22).

**Items:** 4, 11
**Depends on:** Task 18, Task 19
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `CollectionProjectionGoldenTests::Two_collections` (A18): `Customers.OrderBy(c => c.Name).Select(c => new { c.Name, Orders = c.Orders.OrderBy(o => o.PlacedOn).ToList(), Totals = c.Orders.Select(o => o.Total).ToArray() })` writes one statement: `"Customer"` `LEFT JOIN`ed to a derived table of the ordered orders and to a second one of the totals with the order key as hidden columns, `ORDER BY "t0"."Name", "t0"."Id", <first collection's PlacedOn, Id>, <second's Id>`; the plan is a `NewProjection` with `Identity` set and two `CollectionProjection`s (`List`, `Array`); the translated query's `CollectionWarning` (K12) is M13 naming `Orders, Totals`, set whatever the splitting behaviour and also under `AsSplitQuery()`, and null for a projection with one collection.
- `CollectionProjectionGoldenTests::Bare_and_composed` (A19): `Select(c => c.Orders)` is a `LEFT JOIN` to `"Order"` itself with a whole-result `CollectionProjection` of kind `Navigation`; `Select(c => c.Orders.Where(o => o.Total > t).Select(o => o.Note))` joins a derived table holding the filter with `t` a parameter; `c.Orders.OrderBy(o => o.Id).Skip(1).Take(2).ToList()` joins the numbered table on `rn > $1 AND rn <= $2`; `c.Orders.Where(o => o.Backup.Name == n).Select(o => o.Backup.Name)` joins `"Customer"` inside the derived table; an unpaged step reading the outer row (`c.Orders.Where(o => o.Total > c.MinTotal)`) puts its predicate in the `ON`.
- `CollectionProjectionGoldenTests::Identity` (A19): after a `Join`, and over a `Select`ed non-entity root, the select is wrapped with a row number that orders the result; `Customers.Distinct().Select(c => new { c.Name, c.Orders })` keeps the key as identity; a distinct projected root is wrapped once and numbered in a second derived table; `Take(3)` before the `Select` and `FirstAsync` wrap the root's page before the joins.
- `CollectionProjectionGoldenTests::One_element` (A21): `Select(c => new { c.Name, Latest = c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault() })` joins the numbered table on `rn <= $1` with the value `1` and plans `Latest` as an optional entity; `First()` writes the same text and plan.
- `CollectionProjectionGoldenTests::Refusals` (A25): a collection of anonymous objects, of the enum `Status`, of collections (`c.Orders.Select(o => o.Lines)`); a collection over `ledger.Orders.Where(o => o.CustomerId == c.Id)` and over a `GroupJoin` group; one inside a nested object; an entity-valued `Single()`; an `Include` inside a collection's sequence; a paged collection whose step reads the outer row (M5) each throw `NotSupportedException` (ending in M15 where the element type or position is the reason); `TextsPerShape` is unchanged after each.
- The superseded rows of `NavigationGoldenTests` and `data-relationships.acceptance.cs:1960` stop expecting `CollectionsLater` for `Select(c => c.Orders)`.
All fail today with `CollectionsLater`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~CollectionProjectionGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

Spec §3.8 "Collections in a projection", "One element", "Carried, then joined" (the carrying and the join at the result; the operators between are Task 21) and "Rules common to collections and joined elements"; §3.9 "Plans". `Build` turns a member that is a navigation sequence (bare, composed per K8, optionally ended by `ToList()`/`ToArray()`, through a conversion C# inserts) into a `CollectionElement` carrying the owner's key expressions as hidden columns; `Result` joins each carried element (wrapping the select first when it pages), writes the ordering and the plans, and sets K12's `CollectionWarning` to M13 when two or more collections are joined; `Prepare` logs it once per text. Entities in collections are tracked like any entity of a result; no navigation is marked loaded.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data"`
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): project collections and one element"` with the changed files.

### Task 21: Operators after a collection Select

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Collections.cs`, `QueryTranslator.Wrapping.cs` (`Wrap`/`Remap` carry the hidden columns; scalar terminals drop the carried elements), `QueryTranslator.cs` (the refused operators)
- Test: `tests/Darkraise.Tests/Data/Query/CollectionProjectionGoldenTests.cs`

**Interfaces:**
- Consumes: K5, Task 20's join at `Result`, K11 (M6).
- Produces: none.

**Items:** 4, 11
**Depends on:** Task 20
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `CollectionProjectionGoldenTests::Operators_after_the_Select` (A22): `Customers.Select(c => new { c.Name, Orders = c.Orders.OrderBy(o => o.Id).ToList() }).Where(x => x.Name != n).OrderBy(x => x.Name).Skip(1).Take(2).Select(x => new { x.Orders, Upper = x.Name.ToUpper() })` writes the page as a derived table (`… WHERE "t0"."Name" <> $1 ORDER BY "t0"."Name" LIMIT $3 OFFSET $2` with the key as a hidden column) and joins `"Order"` to that derived table, ordered by the name, the key, then the order id; the final plan holds `Orders` first and `Upper` second.
- `CollectionProjectionGoldenTests::Dropped_collections` (A22): `CountAsync()` and `AnyAsync()` after the `Select` write no join to `"Order"`; a further `Select(x => x.Name)` writes no join and a `ScalarProjection`.
- `CollectionProjectionGoldenTests::Tracking_after_the_Select` (A20): `AsNoTracking()` written after the `Select` translates to the same text, untracked.
- `CollectionProjectionGoldenTests::Refused_after_the_Select` (A22): `Distinct()`, `GroupBy(x => x.Name)`, `Join(…)`, `GroupJoin(…)`, `SelectMany(…)`, `Union(…)` and `Where(x => x.Orders.Any())` after the `Select` each throw `NotSupportedException`, the last ending in M6; a `Union` whose second operand's projection holds a collection or an entity-valued `First` throws `NotSupportedException` too (spec §3.5).
All fail today because Task 20 joins only when the `Select` is the last operator.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~CollectionProjectionGoldenTests"`
Expected: FAIL (new rows).

- [ ] **Step 3: Implement**

Spec §3.8 "Carried, then joined" (decision 16): the hidden owner-key columns ride through each `Wrap`; a further `Select` may carry a `CollectionElement` on or drop it; the scalar terminals drop every carried element.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `… "FullyQualifiedName~Darkraise.Tests.Data.Query"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): compose after collection projections"` with the changed files.

### Task 22: Per-group elements

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Grouping.cs`, `QueryTranslator.Collections.cs` (a `GroupingElement` as a collection's source)
- Test: `tests/Darkraise.Tests/Data/Query/GroupElementGoldenTests.cs`

**Interfaces:**
- Consumes: K5, K8, K9, Task 13's `WrapGroups`, Task 20's join at `Result`, K11 (M5, M7, M12).
- Produces: none.

**Items:** 9
**Depends on:** Task 13, Task 21
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `GroupElementGoldenTests::Top_per_group` (A23): `Orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count(), Top = g.OrderByDescending(o => o.Total).Take(2).ToList(), Best = g.OrderByDescending(o => o.Total).First(), BestTotal = g.OrderByDescending(o => o.Total).First().Total })` writes one statement: the grouped select as a derived table (`"c0"` the key, `"c1"` the count); two `LEFT JOIN`s to the replayed `"Order"` numbered `ROW_NUMBER() OVER (PARTITION BY "CustomerId" ORDER BY "Total" DESC, "Id")`, each `ON ("c0" = key OR ("c0" IS NULL AND key IS NULL)) AND "rn" <= $n` with the values `2` and `1`; and `(SELECT … FROM "Order" … WHERE <key equal, NULLs matching> ORDER BY "Total" DESC LIMIT 1)` for `BestTotal`; ordered by the derived table's key columns, then each join's row number.
- `GroupElementGoldenTests::Expression_key`: the same with the key `o.PlacedOn.Year` partitions and correlates on the `EXTRACT(…)` expression of the replay; `g.ToList()`, `g.Select(o => o.Total).ToArray()` and a `GroupBy` with an element selector translate.
- `GroupElementGoldenTests::After_the_Select`: a `Where(x => x.N > n)` after the `Select` is a `WHERE` over the derived table.
- `GroupElementGoldenTests::Refusals` (A24, A25): `Orders.OrderBy(o => o.Id).Take(100).GroupBy(o => o.CustomerId).Select(g => new { g.Key, Items = g.ToList() })` throws `NotSupportedException` ending in M12; `Where(g => g.First().Total > t)` and `OrderBy(g => g.First().Total)` over the groups end in M7; `g.Where(o => o.Total > g.Average(x => x.Total)).Take(2).ToList()` ends in M5; `TextsPerShape` is unchanged after each.
All fail today because reading a group's elements is refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~GroupElementGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

Spec §3.8 "Per-group elements" steps 1 to 4 (decision 17). The replay translates `GroupingElement.Source`'s source tree again through `Sequence`, applies the element selector and the read's own steps (K8), and takes the key selector over it for the partition and the join; the key equality is an ordinary `=` that `NullSemantics` expands. The result's identity is the derived table's key columns, NULL equal to NULL; an element's identity is its row number.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `… "FullyQualifiedName~Darkraise.Tests.Data.Query"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): read a group's elements"` with the changed files.

### Task 23: Behaviour rows: join positions

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/CollectionQueries.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: K3 and the translations of Tasks 18 to 22.
- Produces: none.

**Items:** 4, 5, 9, 11
**Depends on:** Task 22
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Server rows in `CollectionQueries`, each comparing with LINQ to Objects over `LedgerOracle`'s rows (and `JoinOracle`'s posts and tags) on both servers:
- `Query_collections_PagedSelectMany` (A16): the four forms of `JoinPositionGoldenTests::Paged_SelectMany_inner`.
- `Query_collections_Projected` (A18, A19): A18's query returns one result per customer in name order, each collection in its own order with each element once, an empty list and an empty array for the customer with no order, and the log holds M13 once after two executions; `ToListAsync` and `AsAsyncEnumerable` yield the same results; every query of `Bare_and_composed` and `Identity`, with a `null` element for a NULL `Note`, the three customers of `Take(3)` equal to the same query without the collection, and `FirstAsync` returning the first customer's result with its whole collection.
- `Query_collections_OneElement` (A21): `FirstOrDefault()` and `First()` yield the latest order, or `null` for the customer with none.
- `Query_collections_AfterTheSelect` (A22): A22's query returns two results with their whole collections; `CountAsync()` equals the customer count.
- `Query_collections_Tracking` (A20): under tracking the orders in projected collections are tracked, one object per key across the result (reference-equal between `Orders` of the two collections' owners where shared), and `Entry(customer).Collection(c => c.Orders).IsLoaded` is false; under `AsNoTracking` the change tracker holds no entry.
- `Query_collections_PerGroup` (A23): A23's query and its `PlacedOn.Year` form equal LINQ to Objects, the NULL-key group included.
- `Query_collections_ScalarKinds` (A32): projected lists over `c.Orders` of `o.Id` (`int`), `o.BackupId` (`int?`), `(long)o.Id`, `o.Total` (`decimal`), `o.Note` (`string?`), `o.Reference` (`Guid`), `o.PlacedOn` (`DateTime`), `o.Stamped` (`DateTimeOffset`), `o.Day` (`DateOnly`), `o.At` (`TimeOnly`) and `o.Total > 0` (`bool`) equal LINQ to Objects; the remaining kinds are covered in the NativeAOT app by Task 1's local check, which builds a list of every `ScalarKind`.
Each fails today because the row does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=Query_collections_PagedSelectMany,Query_collections_Projected,Query_collections_OneElement,Query_collections_AfterTheSelect,Query_collections_Tracking,Query_collections_PerGroup,Query_collections_ScalarKinds systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

Write the seven rows and list them in `BehaviourSuite.All`. A difference from LINQ to Objects that the spec does not state is fixed in the translating task's code, with the golden row that pins it, in a commit of its own.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then the full `BehaviourSuiteTests` class with the servers up; then `python3 tools/data/servers.py down`.
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

`git commit -m "test(data): add join position rows"` with the two files.

### Task 24: Gate check, NativeAOT app, documentation and CI floors

**Files:**
- Modify: `tests/Darkraise.Tests/Data/Query/GateCheckTests.cs`, `tests/Darkraise.Tests/Data/Query/QueryDocumentationTests.cs`, `tests/Darkraise.Data.Testing/Behaviour/Postgres/ReadmeQueries.cs`, `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `src/Darkraise/Data/README.md`, `src/Darkraise/Data/PORTING.md`, `CLAUDE.md`, `tests/Darkraise.Tests/Data/Porting/PortingGuide.cs` (the inventory rows), `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml`

**Interfaces:**
- Consumes: every golden case and behaviour row of Tasks 5 to 23.
- Produces: none.

**Items:** 1, 2, 3, 4, 5, 6, 8, 9, 10, 11
**Depends on:** Task 23
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `GateCheckTests` (extend its sentinel run and literal list; A30): every golden case of `DateMemberGoldenTests`, `GroupingGoldenTests`, `SetOperationGoldenTests`, `SubqueryGoldenTests`, `CapturedQueryTests`, `EntityEqualityGoldenTests`, `JoinPositionGoldenTests`, `CollectionProjectionGoldenTests` and `GroupElementGoldenTests` joins the sentinel run; no sentinel appears in a text; every string literal is `''`, `'UTC'`, `'day'` or `'second'`, every number literal `0`, `1` or `2`, every identifier a quoted model name or a module alias; fails today because the allowed literals lack the three and the cases are not listed.
- `GateCheckTests::No_message_names_an_epic` (A34): no string literal under `src/Darkraise/Data` matches `epic \d+` (a source scan as the guards do). It is a regression guard and the module's one check of the rule: it passes on arrival when Tasks 10 and 20 deleted both messages, and fails if either remains or one is added.
- `QueryDocumentationTests` (extend; A33): the README blocks `grouping` and `subqueries` between `// README:<name>` and `// README:end` equal the bodies of `ReadmeQueries.Grouping` and `ReadmeQueries.Subqueries`; fails today because the blocks do not exist.
- `ReadmeQueries.Grouping` and `ReadmeQueries.Subqueries` (server rows): the README's samples run and return the rows their comments state (a monthly total with `HAVING` and a top-N per group; `Any`, a count, a collection in a projection, a captured query); fail today because they do not exist.
- `PortingGuideTests` (existing): passes with the rows §3.14 lists.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~GateCheckTests|FullyQualifiedName~QueryDocumentationTests|FullyQualifiedName~PortingGuideTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The gate check's cases and literal list; the two README sample rows, listed in `BehaviourSuite.All`.
2. `src/Darkraise/Data/README.md`, `PORTING.md` and `CLAUDE.md` as spec §3.14 says, with every stated difference of §3.4 to §3.8 and §3.11 (group order, empty aggregates, collation, `Count` overflow, `Single` in a subquery failing with 21000, the query-wide `AsNoTracking`, no split for projected collections, a raw source read twice, date members and indexes, the UTC rule) and §2's Out list with reasons in the porting guide; `CLAUDE.md`'s count of server-less rows follows Task 1.
3. NativeAOT: publish the data test app (Global Constraints), start the servers, run the `Category=Database` tests under the JIT (`DARKRAISE_DATA_SERVERS="$SRV" dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter-trait "Category=Database"` after a Release build under the cap) and `DARKRAISE_DATA_SERVERS="$SRV" "$DATA_AOT/darkraise-data-tests" --results "$DATA_AOT/data-aot.trx"`; both report the same total and skipped counts (A32). Stop the servers.
4. Raise the four `--minimum-expected-tests` values: `portable-tests.yml`'s two data steps to the total the run with postgres-14, postgres-18, MySQL and SQL Server announced would report (309 plus the rows this plan added times the servers each runs on, plus the local check), and `ci.yml`'s two Windows data steps (188) by the rows added for the one PostgreSQL server there; record the arithmetic in the commit body.
5. Gates of spec §3.16 are run by dforge:running-gates at the end of the plan, not here.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; `python3 -m unittest discover -s tools/tests`; the publish and both data runs of Step 3.3.
Expected: PASS; the publish prints no warning; the two data runs agree.

- [ ] **Step 5: Commit**

`git commit -m "test(data): extend the gate check to grouping"` with the test files; `git commit -m "docs(data): document grouping and subqueries"` with the three documents and the porting inventory; `git commit -m "chore(ci): raise the data test floors"` with the two workflow files.
