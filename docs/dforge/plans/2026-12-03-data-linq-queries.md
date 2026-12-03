# Data basic LINQ queries and the PostgreSQL dialect Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** LINQ over a context's sets: a `System.Linq.Queryable` query executed by an asynchronous terminal operator becomes one parameterized PostgreSQL statement, cached by shape, whose rows come back as tracked entities, untracked entities or projections, and an untranslatable query fails before any I/O.

**Architecture:** `Darkraise.Data.Sql` gains a provider-neutral SQL tree (`SelectExpression` and its nodes) and its text generation, with the PostgreSQL forms in `PostgresSqlDialect`; `Darkraise.Data.Query` holds the query root node, the shape key and value slots, `ParameterEvaluator` (G2's one compiling type), the two-level `QueryCache`, the translator with its null-semantics rewrite, the expression printer and the shapers; the root `Darkraise.Data` holds the public `DataQueryableExtensions`, the query provider and queryable, the buffered `QueryExecutor` and the stream, which run on the context's detector, connection, hold, retries and log exactly as `FindAsync` does.

**Tech Stack:** .NET 10 (BCL only), `System.Linq.Expressions`, xUnit v3 (`Darkraise.Tests`), the data behaviour suite (`Darkraise.Data.Testing`) in its JIT host and its NativeAOT host `darkraise-data-tests`, PostgreSQL 14 and 18 (`tools/data/servers.py`), the NativeAOT bench harness `darkraise-bench`.

**Spec:** docs/dforge/specs/2026-12-03-data-linq-queries-design.md

**Execution:** inline — `claude --model opus --effort high` — risk-3 tasks (cache concurrency, retries, streams holding the connection, disposal under a stream)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: self-hosted Linux pool, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Plan review:** 2026-12-03 — dforge:judge-opus (panel fallback: agy quota, codex off) — executability 11 / coherence 12 / coverage 13 / assumptions 13 (round 1; 16 Important and 4 Minor findings fixed, no Critical, no score of 8 or below, so no round 2)

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-linq-queries`

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. Layer table (G5, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`, unchanged by this plan): `Query` references only `Metadata`, `Sql`, `Drivers` and `ChangeTracking`; `Sql` only `Drivers`; `Metadata` only `Drivers`; `ChangeTracking` only `Metadata` and `Drivers`; `Providers`/`Providers.Postgres` may reference `Drivers`, `Sql`, `Metadata`, `Query`, `ChangeTracking`; the root `Darkraise.Data` references all of them, and only `PostgresDbContextOptionsExtensions` in the root may name `Providers.Postgres` or `Drivers.Postgres`. New `Query` code lives in `src/Darkraise/Data/Query/`, new root code directly in `src/Darkraise/Data/`.
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`); every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8). The only public type this plan adds is `Darkraise.Data.DataQueryableExtensions`; `DbSet<TEntity>` gains `IQueryable<TEntity>`. Everything else is `internal`.
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn`; `tools/warnings.sh core` adds none.
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`); no G3 member outside G3's list (`PropertyInfo.GetValue`/`SetValue`, `MethodBase.Invoke`, `Delegate.DynamicInvoke`, `MethodInvoker.Invoke`, `ConstructorInvoker.Invoke` once Task 21 adds it); `LambdaExpression.Compile` only in `Darkraise.Data.Query.ParameterEvaluator` (G2); no `UnconditionalSuppressMessage` in `src`. Code over a runtime `Type` reaches generic code only through the model's own per-type objects (`RuntimeEntityType.Accept(IEntityTypeVisitor)`, its binders) or through generic methods the query's own tree instantiates (`Queryable`'s), never by constructing a generic type or method.
- Every type parameter that reaches entity reflection is annotated `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]` and constrained `where TEntity : class`.
- R5 / gate 9: with `EnableSensitiveDataLogging` off, no log line, exception message or `ToString` of this plan's types carries a parameter, row, key or query-constant value: subexpressions are printed by `QueryPrinter` (C6), never `Expression.ToString()`.
- Names and behaviour follow EF Core 10.0.15 (`EntityFrameworkQueryableExtensions`); no file adapts EF Core or Npgsql code, so no origin header is added.
- `OperationCanceledException` is never wrapped (architecture §3.8). A query's `DatabaseException` is classified through `SaveOutcome.Classify(SavePhase.Find, …)` and wrapped exactly as `DbSet.FindCoreAsync` wraps it.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` do it themselves). A filtered xUnit run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"`.
- Server tests need the containers: `python3 tools/data/servers.py up --out <file>` once, then `DARKRAISE_DATA_SERVERS=<file>`; stop them with `python3 tools/data/servers.py down` before the task ends. A behaviour row runs in the xUnit host as `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=<comma-separated names> systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`.
- NativeAOT publish of the data test app: `export DATA_AOT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$DATA_AOT" -m:2'; dotnet build-server shutdown`; any trim or AOT warning fails it. Check `df -h /tmp` first; with under 2 GB free, give `mktemp -d` a directory under the worktree's `obj/`.
- A behaviour test is written once in `tests/Darkraise.Data.Testing`, listed in `BehaviourSuite.All` (server rows) inside `#if DATA_DRIVER_POSTGRES`, and runs in both hosts; only `BehaviourSuiteTests` carries `Category=Database`. `BehaviourRegistration` fails on a behaviour method not listed.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.


## Contracts

All types are `internal` unless stated public. Spec sections are cited as §n; rulings as R<n> (spec `## Review rulings`).

- **C1 SQL tree** (`Darkraise.Data.Sql`, `Sql/SqlTree.cs`). `abstract record SqlExpression(ScalarKind Kind, string StoreType, bool MayBeNull)`; a predicate has `Kind` `Boolean`, `StoreType` `"boolean"`. Sealed record nodes: `SqlColumnRef(string Table, string Name, …)`; `SqlParameter(ParameterKey Key, …)` with `readonly record struct ParameterKey(int Slot, int Variant)` (`ParameterKey.ModuleSlot = -1` for the module's own parameters, R2a); `SqlLiteral(SqlLiteralKind Literal)` with `enum SqlLiteralKind { Zero, One, Two, EmptyString, True, False, Null }`; `SqlBinary(SqlOperator Operator, SqlExpression Left, SqlExpression Right, …)` with `enum SqlOperator { Equal, NotEqual, Less, LessOrEqual, Greater, GreaterOrEqual, And, Or, Add, Subtract, Multiply, Divide, Modulo, Concat }`; `SqlUnary(SqlUnaryOperator Operator, SqlExpression Operand, …)` with `enum SqlUnaryOperator { Not, Negate, IsNull, IsNotNull }`; `SqlStringFunction(SqlStringOperation Operation, IReadOnlyList<SqlExpression> Arguments, …)` with `enum SqlStringOperation { Contains, StartsWith, EndsWith, Length, Lower, Upper, Trim }`; `SqlLike(SqlExpression Match, SqlExpression Pattern)`; `SqlAny(SqlExpression Item, SqlExpression Array)`; `SqlCase(IReadOnlyList<SqlWhen> Branches, SqlExpression Else, …)` with `record SqlWhen(SqlExpression When, SqlExpression Then)`; `SqlCoalesce(IReadOnlyList<SqlExpression> Arguments, …)`; `SqlExists(SelectExpression Select)`; `SqlCast(SqlExpression Operand, string TargetType, ScalarKind Kind)`; `SqlAggregate(SqlAggregateKind Aggregate, SqlExpression? Operand, …)` with `enum SqlAggregateKind { Count, Sum, Average, Min, Max }`. `sealed record SelectExpression(SqlSource? Source, SqlExpression? Predicate, IReadOnlyList<SqlOrdering> Orderings, SqlExpression? Limit, SqlExpression? Offset, bool Distinct, IReadOnlyList<SqlProjection> Projection)`; `abstract record SqlSource(string Alias)` with `SqlTableSource(SqlTable Table, string Alias)` and `SqlDerivedSource(SelectExpression Select, string Alias)`; `record SqlOrdering(SqlExpression Expression, bool Descending)`; `record SqlProjection(SqlExpression Expression, string? Alias)`. `SqlDialect` gains `public abstract bool Reads(ScalarKind kind, string storeType)` and `public abstract string WrittenType(ScalarKind kind)` (implemented by `PostgresSqlDialect` over `PostgresTypeNames`, so `Sql` never names `Providers.Postgres`) and `public GeneratedQuery Generate(SelectExpression select)` with `sealed record GeneratedQuery(string Sql, IReadOnlyList<SqlParameter> Placeholders)`: placeholder `$i+1` is `Placeholders[i]`; two parameter nodes share a placeholder exactly when their `Key` and `StoreType` are equal (§3.10, R2).
- **C2 PostgreSQL text forms** (`PostgresSqlDialect`, golden): `SqlStringFunction` Contains `strpos(x, y) > 0`, StartsWith `starts_with(x, y)`, EndsWith `right(x, length(y)) = y`, Length `length(x)`, Lower `lower(x)`, Upper `upper(x)`, Trim `btrim(x, y)`; `SqlLike` `x LIKE y`; `SqlAny` `x = ANY(y)` (array cast `::<type>[]` when the element store type is not the kind's written type); ordering `NULLS FIRST` ascending / `NULLS LAST` descending only when `MayBeNull`; paging `LIMIT y OFFSET z` (`OFFSET` alone without a limit); casts `x::<unsized type>`; aliases `"t<n>"` (sources) and `"c<n>"` (derived columns). Text conventions every golden follows: keywords upper case; one space between tokens; a `WHERE` predicate, a `CASE` branch and a function argument written without outer parentheses, every nested binary operand that is itself a binary or a `NOT` wrapped in parentheses (`("t0"."Age" > $1) AND ("t0"."IsActive")` is not written: `"t0"."Age" > $1 AND "t0"."IsActive"` is, while `a OR b` inside `AND` is `(a OR b)`); an entity select list is every mapped column in model order as `"t0"."<column>"`; a scalar or anonymous outermost select list writes each expression without an alias unless a cast needs one; derived columns are `AS "c<n>"` in projection order; `COUNT(*)`. The cast rules of §3.10 (R5, R8, R10) are applied by `Generate`, never by the translator, except `SqlCast` nodes the translator writes for C#'s widening conversions.
- **C3 Query surface.** `Darkraise.Data.Query.QueryRootExpression` (`Query/QueryRootExpression.cs`): `abstract class QueryRootExpression : Expression` with `abstract Type EntityType`, `NodeType` `Extension`, `CanReduce` false, `VisitChildren` returning itself, `ToString()` the entity type's name (R28); `sealed class QueryRootExpression<TEntity> : QueryRootExpression` with `Type` `typeof(IQueryable<TEntity>)`. `Darkraise.Data.ContextQueryProvider(DbContext context) : IQueryProvider` (`ContextQueryProvider.cs`) and `ContextQueryable<T>(ContextQueryProvider provider, Expression expression) : IOrderedQueryable<T>` (`ContextQueryable.cs`); `DbContext` gains `internal ContextQueryProvider QueryProvider { get; }`; `DbSet<TEntity>` implements `IQueryable<TEntity>`. Messages: M1 `Queries of a Darkraise.Data context execute asynchronously: use ToListAsync or AsAsyncEnumerable instead of enumerating the query.`; M2 `Queries of a Darkraise.Data context execute asynchronously: use {Op}Async instead of {Op}.`; M3 `{Op} is not supported by Darkraise.Data queries.`; M4 `The source is not a query of a Darkraise.Data context: {Method} applies only to a DbSet<T> or a query composed from one.` (`InvalidOperationException`). `ContextQueryProvider` gains (Task 14) `Task<TResult> ExecuteAsync<TElement, TResult>(Expression source, TerminalOperator terminal, CancellationToken cancellationToken)` (`TElement` the query's element type; for `ToList`/`ToArray` `TResult` is `List<TElement>`/`TElement[]`, for every other terminal `TResult` is `TElement` or the aggregate's type) and (Task 16) `IAsyncEnumerable<T> Stream<T>(Expression source)`; on its constructor `[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(decimal))]` (architecture §3.5). Public `DataQueryableExtensions` (`DataQueryableExtensions.cs`, `[Experimental("DRDATA001")]`): the methods of §3.1, each that executes taking `CancellationToken cancellationToken = default` last; a predicate or selector overload applies `Queryable.Where`/`Queryable.Select` itself, then the plain operator.
- **C4 Shape and slots** (`Darkraise.Data.Query`). `enum TerminalOperator { ToList, ToArray, First, FirstOrDefault, Single, SingleOrDefault, Any, All, Count, LongCount, Sum, Average, Min, Max, Stream }`. `sealed class ShapeKey`: `static ShapeKey Capture(Expression tree, TerminalOperator terminal)` (a copy with every value position replaced by `SlotExpression(int Index, Type Type)`), `int Hash`, `bool Tracking`, `bool Matches(Expression tree, TerminalOperator terminal)` (§3.4 step 1, R11: an unhandled node kind is never equal). `static class ValueSlots`: `IReadOnlyList<ValueSlot> Find(Expression tree)` with `sealed record ValueSlot(int Index, Expression Subtree, Type Type)`: one slot per occurrence of a maximal subtree that references no lambda parameter (R2), in walk order. `static class ParameterEvaluator` (G2): `Func<object?[], object?> Build(ValueSlot slot)`, the closure-field read by `FieldInfo.GetValue`, any other subtree compiled once over the constants array, a `ReadOnlySpan<T>.op_Implicit` evaluated through its array operand. `enum ValueTransform { None, LikeContains, LikeStartsWith, LikeEndsWith, ClampCount, EnumNumber, EnumName }` (its integer is `ParameterKey.Variant`). `sealed record ParameterPlan(ParameterKey Key, ValueTransform Transform, ScalarKind Kind, string StoreType, …)` with `void Check(ReadOnlySpan<object?> slotValues)` (the `DateTime` `Kind`, an enum value with no member name, a null collection: each throws as C8 says, before any I/O) and `void Write(ParameterWriter writer, ReadOnlySpan<object?> slotValues)`. `NullPattern.Of(IReadOnlyList<ValueSlot> slots, ReadOnlySpan<object?> slotValues)` → `ulong[]` (one bit per slot that can hold null, one per collection slot holding a null element).
- **C5 Cache** (`Darkraise.Data.Query`, `Query/QueryCache.cs`, `Query/QueryMetrics.cs`). `sealed class QueryCache(string contextTypeName, int capacity = 1024)`: `QueryText GetOrAdd(Expression tree, TerminalOperator terminal, Func<ShapeKey, ulong[], QueryText> translate, out object?[] slotValues)`; `long Hits`, `long Misses`, `long Evictions`, `int TextCount`, `int ShapeCount`. `sealed class QueryText(string Sql, IReadOnlyList<ParameterPlan> Parameters, object Shaper, string? PagingWarning)`. `QueryMetrics` publishes the three observable counters of §3.4 on its own `Meter("Darkraise.Data")`, tag `db.context.type` = the context type's `FullName` (R23). `BuiltModel` gains `QueryCache Queries`; `DbContext` gains `internal QueryCache GetQueries()`.
- **C6 Translation** (`Darkraise.Data.Query`). `static class QueryTranslator`: `TranslatedQuery Translate(ShapeKey key, ulong[] nullPattern, RuntimeModel model, SqlDialect dialect, bool sensitive)` with `sealed record TranslatedQuery(SelectExpression Select, ProjectionPlan Projection, IReadOnlyList<ParameterPlan> Parameters, string? PagingWarning)`; it throws `NotSupportedException` `"{printed subexpression}: {reason}"` for anything §3.5/§3.6 refuse. `static class QueryPrinter`: `string Print(Expression node, bool sensitive)` (constants as `<TypeName>`, a captured variable as its member name, values only when `sensitive`, R12). `static class NullSemantics`: `SelectExpression Rewrite(SelectExpression select)` (§3.6, R6). Test seam: `ContextQueryProvider.TranslateForTest(Expression tree, TerminalOperator terminal)` → `(string Sql, IReadOnlyList<object?> Values)`, values written in placeholder order after their transforms.
- **C7 Shaping** (`Darkraise.Data.Query`). `abstract record ProjectionPlan(string Source)`: `EntityProjection(RuntimeEntityType Type, int[] Ordinals, string Source)`, `ScalarProjection(ScalarKind Kind, int Ordinal, Type ResultType, string Source)` (enum text/number mapping carried), `NewProjection(ConstructorInfo Constructor, IReadOnlyList<ProjectionPlan> Arguments, IReadOnlyList<(PropertyInfo Property, ProjectionPlan Value)> Bindings, Type ResultType, string Source)`. `abstract class QueryShaper<T> { public abstract T Shape(RowReader reader, ShapingContext context); }` with `readonly record struct ShapingContext(StateManager Manager, bool Tracking, bool Sensitive)`; `static class ShaperFactory { QueryShaper<T> Create<T>(ProjectionPlan plan); }`. `EntityMaterializer<TEntity>` gains `static EntityMaterializer<TEntity> ForOrdinals(RuntimeEntityType<TEntity> type, int[] ordinals)`. `static class ScalarRead<TResult>` (Task 1): `TResult Read(RowReader reader, int ordinal)` for every R19 type, its nullable form, and enums and nullable enums through their underlying integer. NULL into a value-type target: `InvalidOperationException` N1 `{Member} from {Source}: the column holds NULL and the target cannot.` (`{Member}` is `Dto.Discount`, a constructor parameter `Dto(discount)`, or `the result`).
- **C8 Execution** (`Darkraise.Data`, `QueryExecutor.cs`). `sealed class QueryExecutor(DbContext context)`: `Task<TResult> ExecuteAsync<TElement, TResult>(Expression tree, TerminalOperator terminal, CancellationToken cancellationToken)`, shaping rows with `QueryShaper<TElement>` and building `List<TElement>`/`TElement[]` for the list terminals (returned as `TResult` through `(TResult)(object)`; no `MakeGenericType`). Order of one execution: detector entry, cache lookup and translation, slot evaluation, `ParameterPlan.Check` of every value (C4), then the transaction's `ThrowIfFailed`, `RentAsync`, `Write`, execution: every value failure is raised before a connection is rented. Terminal results and messages follow LINQ: `Sequence contains no elements`, `Sequence contains more than one element`. Paging Warning W1 `{Operator} without OrderBy in a query of {Entity}: which rows it returns is not determined.` (R13). A `DateTime` of the wrong `Kind` against a column: `ArgumentException` `{Entity}.{Property}: a DateTime of Kind {kind} cannot be compared with a column of type {storeType}, which takes Kind {expected}.`
- **C9 Stream** (`Darkraise.Data`, `QueryStream.cs`). `sealed class QueryStream<T>(DbContext context, Expression tree) : IAsyncEnumerable<T>`; its enumerator rents, takes `context.Hold` as `AsAsyncEnumerable`, executes on the first `MoveNextAsync`; ends as §3.9 says. `ContextTransaction` gains `internal bool DeferDisposal()` (called by its `DisposeAsync` when the context's hold is taken: logs W2, records the deferral, returns true and sends nothing) and `internal ValueTask CompleteDeferredDisposalAsync()` (rolls back and ends the transaction, returning its connection); the stream's end sequence calls `context.Connection.Transaction?.CompleteDeferredDisposalAsync()` after it disposes the reader and releases the hold, before `LeaveAsync`. Disposal Warning W2 `{Context} was disposed while a stream started by 'AsAsyncEnumerable' holds its connection; the connection returns when the stream is disposed or reaches its end.` (the same text with `the transaction` in place of `{Context}` for a user transaction, R15).
- **C10 Query test model** (`tests/Darkraise.Data.Testing/Query/QueryModel.cs`, namespace `Darkraise.Data.Testing.Query`, public). `enum Status { None, Bronze, Silver, Gold }`; `enum Mood { Calm, Busy }`; `sealed class Patron` (column store types as given; unlisted ones take the kind's default) with `int Id`, `string Name` (`text`), `string? Nickname` (`text`), `string? Alias` (`text`, the second nullable string for two-nullable comparisons), `int Age`, `short Qty`, `long Points`, `decimal Balance` (`numeric(12,2)`), `decimal? Discount` (`numeric(12,2)`), `double Score`, `float Ratio`, `bool IsActive`, `Status Level` (integer), `Status Tier` (`character varying(20)`, `HasConversion<string>()`), `Status? Rank` (nullable integer), `Mood? Mood` (stored as names in the PostgreSQL enum type `mood`, `HasConversion<string>()` and `HasColumnType("mood")`, created by the test scope before the table), `DateTime Created` (`timestamp with time zone`), `DateTime Stamp` (`timestamp without time zone`), `DateTime Day` (`date`), `int Units` (`numeric`), `string Doc` (`jsonb`), `string Email` (`citext`), `Guid ExternalId`, `byte[]? Photo`; `sealed class Visit` (`int Id`, `int PatronId`) for the second-set refusal; `QueryShop(DbContextOptions options) : DbContext` with `DbSet<Patron> Patrons`, `DbSet<Visit> Visits`, table `"Patrons"`; `static QueryShop QueryShop.Offline()` over a source that never connects (golden tests); `static IReadOnlyList<Patron> QuerySeed.Rows` (unique keys; NULLs in every nullable column; strings with `%`, `_`, `\`, tab, newline, U+3000; every `Status` value).

## Assumptions (evidence)

- C# 14 emits `arr.Contains(c.Id)` as `MemoryExtensions.Contains(ReadOnlySpan<int>.op_Implicit(…), c.Id)`, enum comparisons through `Convert(…, Int32)` and string `+` as `string.Concat` (spec Riskiest assumption, probe 2026-12-03). Observed by Task 1's probes (`QueryProbes.Contains_trees_evaluate`, the same trees and results under the JIT and in the NativeAOT app, 2026-12-03): `int[]` → `MemoryExtensions.Contains(ReadOnlySpan<int>.op_Implicit(int[]), int)`; `List<int>` → instance `List<int>.Contains(int)`; `HashSet<int>` → instance `HashSet<int>.Contains(int)`; `Status[]` → `MemoryExtensions.Contains(ReadOnlySpan<Status>.op_Implicit(Status[]), Status, Constant null)` (the comparer overload, comparer a null constant); `Status?[]` → `MemoryExtensions.Contains(ReadOnlySpan<Status?>.op_Implicit(Status?[]), Status?, Constant null)`; `int?[]` with an `int` item → `MemoryExtensions.Contains(ReadOnlySpan<int?>.op_Implicit(int?[]), Convert(item, int?), Constant null)`; `string[]` → `MemoryExtensions.Contains(ReadOnlySpan<string>.op_Implicit(string[]), string)`. Every form compiles inside an expression tree, so no `Enumerable.Contains` replacement is needed; each `op_Implicit` is a `MethodCallExpression` whose array operand evaluates to the captured instance through `Compile()` in both hosts. `ScalarRead<TResult>` for enums and nullable enums and the entity materializer built through `IEntityTypeVisitor` pass natively (`Enum_reads_and_entity_materializer_by_visitor`).
- `RuntimeEntityType.Accept(IEntityTypeVisitor)` and `IEntityTypeVisitor.Visit<TEntity>` carry the annotation and `class` constraint `EntityMaterializer<TEntity>` needs (`src/Darkraise/Data/Metadata/RuntimeEntityType.cs`, read 2026-12-03; Fable round 2 R16).
- `ContextConnection.RentAsync` refuses while `context.Hold` is taken (`ContextConnection.cs`, `RentAsync`, `context.Hold.ThrowIfHeld(operation)`), so a stream rents before it takes the hold (R15). `ContextTransaction.DisposeAsync` checks neither guard (`ContextTransaction.cs`, read 2026-12-03).
- `StateManager.EnterAsyncOperation` throws `ObjectDisposedException` once the context is disposed (`ChangeTracking/StateManager.cs`), and `DbContext.LeaveAsync` releases only when neither the detector nor the hold is held (`DbContext.Busy`).
- The scripted fake driver names a reader's columns from the SQL's first `SELECT … FROM` list (`ScriptedReader.ColumnNames`); a generated query with a derived table or `SELECT EXISTS (…)` needs the outermost list, parentheses balanced (Task 14 extends it).
- `darkraise-bench` has no internals access (`src/Darkraise/Darkraise.csproj` `InternalsVisibleTo`: six assemblies, read 2026-12-03), so the `orm.bykey` runner reads the public instruments (R19).
- The pool steps use `--minimum-expected-tests 94` (`.github/workflows/portable-tests.yml`, steps `Data tests` and `Data tests (NativeAOT)`); the Windows no-server step uses 9 (`ci.yml`). Task 24 raises them by the rows added.
- The full suite last passed in 824 s (`.dforge/suites.tsv`, 2026-12-03), so the Task check is the full suite every 3 tasks: Tasks 3, 6, 9, 12, 15, 18, 21 and 24 run the Integration check.

## Task index

1. NativeAOT probes and typed scalar reads
2. The SQL tree and its text
3. Casts in query text
4. Query root, provider and the synchronous refusal
5. Shape key, value slots and parameter evaluation
6. The query cache, its bound and its counters
7. Operator translation, wrapping and the expression printer
8. Members, comparisons, conversions and type mapping
9. Strings and collections
10. Null semantics and NULL ordering
11. Projections and the five extra forms
12. Entity shaping and tracking
13. Scalar and projection shapers
14. Buffered execution and terminal operators
15. Failures, retries and query logging
16. Streams and the connection hold
17. Disposal under an open stream
18. Server queries: operators and null semantics
19. Server queries: strings, collections, enums and casts
20. Server projections and the NativeAOT run
21. Gate check and guards
22. README queries section and handed-on notes
23. The orm benchmark rows
24. CI counts and the epic's full run

---

### Task 1: NativeAOT probes and typed scalar reads

**Files:**
- Create: `src/Darkraise/Data/Query/ScalarRead.cs`
- Create: `tests/Darkraise.Data.Testing/Query/QueryProbes.cs`
- Modify: `tests/Darkraise.Data.Testing/LocalChecks.cs`
- Test: `tests/Darkraise.Tests/Data/Query/ScalarReadTests.cs`

**Interfaces:**
- Produces: C7's `ScalarRead<TResult>`.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/ScalarReadTests.cs::Reads_every_kind_typed` (unit): over a `TestRowReader` row holding one value of each R19 kind, a NULL, an `int` 2 and a `short` 1, asserts `ScalarRead<int>.Read` = the int, `ScalarRead<int?>.Read` of the NULL column = null, `ScalarRead<Status>.Read` of the int column = `Status.Silver`, `ScalarRead<Status?>.Read` of the NULL = null, and the same for every other R19 type and its nullable form; fails today because `ScalarRead` does not exist.
- `tests/Darkraise.Data.Testing/Query/QueryProbes.cs::Contains_trees_evaluate` (unit, a `LocalChecks` row, so it runs in the xUnit host and the NativeAOT app): for `int[]`, `List<int>`, `HashSet<int>`, `Status[]`, `int?[]` and `string[]` captured and used as `p => xs.Contains(p.Id|Level|Rank|Name)` in an `Expression<Func<Patron, bool>>`, asserts the call's declaring type and name as observed (recorded in the test as the expected trees, e.g. `MemoryExtensions.Contains` over `ReadOnlySpan<int>.op_Implicit` for `int[]`), and that evaluating the collection operand (through the array operand of an `op_Implicit`) with `Expression.Lambda<Func<object>>(…).Compile()` returns the captured instance; a form that does not compile inside an expression tree is replaced by `Enumerable.Contains(xs, x)` and recorded in the test's comment as the form the README names (R17).
- `…::Enum_reads_and_entity_materializer_by_visitor` (unit, a `LocalChecks` row): builds `QueryShop.Offline()`'s model, gets `Patron`'s `RuntimeEntityType`, and through an `IEntityTypeVisitor` whose `Visit<TEntity>` calls `EntityMaterializer<TEntity>.For(type, reader)` materializes a `TestRowReader` row as an `object`, asserting the result is a `Patron` with the row's `Id`; and `ScalarRead<Status>.Read` / `ScalarRead<Status?>.Read` return `Status.Gold` / null.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run (Global Constraints) with `ScalarReadTests`.
Expected: FAIL — build error, `ScalarRead` not found.

- [ ] **Step 3: Implement**

1. `ScalarRead<TResult>`: a static readonly `Func<RowReader, int, TResult>` chosen once by `typeof(TResult)` comparisons (JIT-folded): each R19 type reads its typed getter; `Nullable<T>` checks `IsNull` first; an enum or nullable enum reads its underlying integer getter (`Enum.GetUnderlyingType`) and converts with `Unsafe.As` between identical layouts; any other `TResult` throws `NotSupportedException` naming it. No boxing on the read path.
2. `QueryProbes` and C10's `QueryModel.cs` (this task creates C10 in full: entities, `QueryShop`, `Offline()`, `QuerySeed.Rows`); list both probes in `LocalChecks.All` inside `#if DATA_DRIVER_POSTGRES` (the model needs the provider).
3. Publish the data test app with NativeAOT and run it with no server announced: both probes pass natively. Then replace the first Assumptions bullet's `unverified` clause with the observed forms, one per collection type (declaring type and method, under the JIT and natively, and for a form that did not compile the `Enumerable.Contains` form used instead): Tasks 9 and 19 implement exactly the forms that bullet lists. If a probe fails natively, stop and record the failure there.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `ScalarReadTests|BehaviourSuiteTests`, then the NativeAOT publish (Global Constraints) and `"$DATA_AOT/darkraise-data-tests"`.
Expected: PASS; the native run lists both probes passed and exits 0.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Query/ScalarRead.cs tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Query
git commit -m "test(data): probe query trees under NativeAOT"
```

### Task 2: The SQL tree and its text

**Files:**
- Create: `src/Darkraise/Data/Sql/SqlTree.cs`
- Modify: `src/Darkraise/Data/Sql/SqlDialect.cs`
- Modify: `src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/SelectGenerationTests.cs`

**Interfaces:**
- Produces: C1, C2 (text forms; casts follow in Task 3).

**Items:** 3
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/SelectGenerationTests.cs::Generates_select_forms` (unit, theory over hand-built `SelectExpression`s with `PostgresSqlDialect.Instance`): asserts exact text for: `SELECT "t0"."Id", "t0"."Name" FROM "Patrons" AS "t0"`; a schema-qualified table and a table name with an embedded quote (`"app"."Odd""Name"`); `WHERE "t0"."Age" > $1`; `ORDER BY "t0"."Name" NULLS FIRST, "t0"."Id" DESC` (the first nullable, the second not) and `"t0"."Nickname" DESC NULLS LAST`; `LIMIT $1 OFFSET $2`, `OFFSET $1` alone, `LIMIT 1`, `LIMIT 2`; `SELECT DISTINCT`; a derived table `FROM (SELECT "t0"."Id" AS "c0", "t0"."Name" AS "c1" FROM "Patrons" AS "t0" LIMIT $1) AS "t1"`; `SELECT EXISTS (SELECT 1 FROM "Patrons" AS "t0")`; `SELECT NOT EXISTS (SELECT 1 FROM "Patrons" AS "t0" WHERE NOT ("t0"."IsActive"))`; `COUNT(*)` (aggregate casts are pinned in Task 3), `CASE WHEN … THEN … ELSE … END`, `COALESCE(a, b)`, `x IS NULL`, `x IS NOT NULL`, `-x`, `a || b`, `TRUE`, `FALSE`, `''`; and every C2 string form, `x LIKE $1`, `x = ANY($1)`. Fails today because `SqlTree.cs` and `Generate(SelectExpression)` do not exist.
- `…::Placeholders_are_numbered_by_first_appearance` (unit): a tree using parameters with keys (3,0), (1,0), (3,0) again with the same store type, (3,1), and (−1,0) asserts the text holds `$1`, `$2`, `$1`, `$3`, `$4` and `Placeholders` lists the four distinct nodes in that order; the same key with a different store type is a new placeholder.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `SelectGenerationTests`.
Expected: FAIL — build errors, the C1 types not found.

- [ ] **Step 3: Implement**

1. `SqlTree.cs` exactly as C1 (records, so trees compare and copy with `with`).
2. `SqlDialect.Generate(SelectExpression)`: writes the select list, `FROM` (table or derived, aliases as given), `WHERE`, `ORDER BY` with C2's NULLS rule, `LIMIT`/`OFFSET`, `DISTINCT`; operators parenthesised exactly as C2's text conventions say, `NOT (…)` always with its parentheses; numbers placeholders by first appearance with C1's sharing rule; protected abstract hooks for the C2 string forms, `LIKE`, `ANY` and casts, implemented by `PostgresSqlDialect`.
3. No literal other than C1's `SqlLiteralKind` is ever written; identifiers only through `Quote`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `SelectGenerationTests|PostgresStatementTests|PostgresCastTests`.
Expected: PASS (the statement goldens of epic 12 unchanged).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Sql src/Darkraise/Data/Providers/Postgres tests/Darkraise.Tests/Data/Sql
git commit -m "feat(data): add the SQL select tree and its text"
```

### Task 3: Casts in query text

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlDialect.cs`
- Modify: `src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/SelectCastTests.cs`

**Interfaces:**
- Consumes: C1. Produces: C2's cast rules.

**Items:** 3, 5
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/SelectCastTests.cs::Parameters_cast_against_their_store_type` (unit, theory): a parameter of kind String with store type `jsonb` → `$1::jsonb`, `citext` → `$1::citext`, Int32 `numeric` → `$1::numeric`, Int32 `integer` → `$1`, DateTime `timestamp with time zone` and `date` → `$1` (never cast); an array parameter of String elements with store type `citext` → `$1::citext[]`.
- `…::Select_list_casts` (unit, theory over the outermost projection): a column Int32/`numeric` → `"t0"."Units"::integer AS "Units"`; a text enum in a `character varying(20)` column (`Tier`) → uncast; a text enum in the PostgreSQL enum column `mood` (`Mood`) → `"t0"."Mood"::text AS "Mood"`; a DateTime/`date` column → `"t0"."Day"::timestamp without time zone AS "Day"`; `"t0"."Units" + $1` (Int32, `numeric` column) → `("t0"."Units"::integer + $1)` in the list with no outer cast; a `COALESCE` of two `numeric` Int32 columns → each operand cast to `integer`; inside a derived table no select-list cast is written (`"t0"."Units" AS "c0"`).
- `…::Arithmetic_operand_casts` (unit): `"t0"."Units" / $1` where `Units` is Int32/`numeric` → `"t0"."Units"::integer / $1` in a predicate (R10).
- `…::Aggregates` (unit): `SUM` of Int32 → `COALESCE(SUM("t0"."Age"), 0)::integer` (the result kind's written type) and of Int64 → `COALESCE(SUM("t0"."Points"), 0)::bigint`; `AVG` over Int32 → `AVG("t0"."Age"::double precision)`; `MAX` over a `timestamp without time zone` column → `MAX("t0"."Stamp")` uncast; `MIN` over Int32/`numeric` → `MIN("t0"."Units")::integer` (R5).

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `SelectCastTests`.
Expected: FAIL — the texts are written uncast.

- [ ] **Step 3: Implement**

1. In `Generate`: a parameter gets `ParameterCast` from its own `StoreType`/`Kind` (existing rule: never a DateTime); an array parameter gets `::<type>[]` when its element store type is not the kind's written type.
2. Every expression of the outermost select list has a derived store type (column: the model's; arithmetic and functions: the kind's written type after operand casts; `COALESCE`/`CASE`: their branches'); it is cast to the kind's written type and aliased (a column to its own name) when `PostgresTypeNames.Reads(kind, storeType)` is false; derived tables write no select-list cast.
3. A column operand of arithmetic whose store type is not its kind's written type is cast first. Aggregates per §3.8: `SUM` and `AVG` cast to the result kind's written type, `AVG` of an integer kind over `x::double precision`, `MIN`/`MAX` follow the select-list rule.
4. A `SqlCast` node the translator wrote is written `x::<type>`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `SelectCastTests|SelectGenerationTests`, then the Integration check.
Expected: PASS; the Integration check passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Sql src/Darkraise/Data/Providers/Postgres tests/Darkraise.Tests/Data/Sql
git commit -m "feat(data): apply the cast rules to query text"
```

### Task 4: Query root, provider and the synchronous refusal

**Files:**
- Create: `src/Darkraise/Data/Query/QueryRootExpression.cs`
- Create: `src/Darkraise/Data/ContextQueryProvider.cs`, `src/Darkraise/Data/ContextQueryable.cs`
- Create: `src/Darkraise/Data/DataQueryableExtensions.cs` (`AsNoTracking` only; Tasks 14 and 16 add the rest)
- Modify: `src/Darkraise/Data/DbSet.cs`, `src/Darkraise/Data/DbContext.cs`
- Test: `tests/Darkraise.Tests/Data/Query/SurfaceTests.cs`

**Interfaces:**
- Produces: C3 (provider, queryable, root, M1–M4, `AsNoTracking`).

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/SurfaceTests.cs::Set_is_a_queryable` (unit): `QueryShop.Offline().Patrons` is an `IQueryable<Patron>` whose `Expression` is a `QueryRootExpression` with `EntityType` `typeof(Patron)` and `ToString()` `Patron`, and `Where(p => p.Age > 1)` returns a `ContextQueryable<Patron>` over the same provider; an `ExpressionVisitor` that visits the root returns it unchanged.
- `…::Synchronous_execution_is_refused` (unit, A17): `ToList()` and `foreach` throw `NotSupportedException` with M1; `First()` with M2 for `First`; `Count()` with M2 for `Count`; `Last()` with M3 for `Last`; the scripted source records no connection opened.
- `…::Non_generic_CreateQuery_is_refused` (unit): `IQueryProvider.CreateQuery(Expression)` throws `NotSupportedException`.
- `…::AsNoTracking_on_a_foreign_source` (unit, A18 part): `new List<Patron>().AsQueryable().AsNoTracking()` throws `InvalidOperationException` with M4 naming `AsNoTracking`.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `Data.Query.SurfaceTests`.
Expected: FAIL — `DbSet<Patron>` is not an `IQueryable`.

- [ ] **Step 3: Implement**

1. C3's types; `DbSet<TEntity>` keeps one `QueryRootExpression<TEntity>` and returns `context.QueryProvider`.
2. `ContextQueryProvider.Execute`/`Execute<T>` read the outermost `MethodCallExpression`'s method name: an operator with an asynchronous counterpart in §3.1 gets M2, any other M3.
3. The `DynamicDependency` of C3 on `ContextQueryProvider`'s constructor. `AsNoTracking<TEntity>` builds `Expression.Call` over its own `MethodInfo`, taken from a delegate to its closed instantiation (no `MakeGenericMethod`), after checking `source.Provider is ContextQueryProvider` (else M4).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `Data.Query.SurfaceTests|Data.Model|Data.Saving`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): make a set a queryable"
```

### Task 5: Shape key, value slots and parameter evaluation

**Files:**
- Create: `src/Darkraise/Data/Query/ShapeKey.cs` (with `SlotExpression`, `TerminalOperator`)
- Create: `src/Darkraise/Data/Query/ValueSlots.cs` (with `ParameterEvaluator`, `ParameterPlan`, `ValueTransform`, `NullPattern`)
- Test: `tests/Darkraise.Tests/Data/Query/ShapeKeyTests.cs`

**Interfaces:**
- Consumes: C3's root. Produces: C4.

**Items:** 4
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/ShapeKeyTests.cs::Same_shape_different_values_match` (unit): `Patrons.Where(p => p.Age > x)` captured with `x = 1` and with `x = 2` give equal `Hash` and `Matches` true.
- `…::Different_shapes_do_not_match` (unit, theory, R11): `p.Age > x` vs `p.Points > x`; `int x` vs `long x` captured; `First` vs `Single` terminal; tracked vs `AsNoTracking()`; the same lambda text over `Patron` and over a second entity type with a same-named property; `Where(…).OrderBy(…)` vs `OrderBy(…).Where(…)`; each pair `Matches` false.
- `…::Each_occurrence_is_a_slot` (unit, R2): `q.Where(p).Where(p)` (one closure) finds two slots; evaluated values are independent; `q.Where(p1).Where(p2)` (two closures of one lambda, values 1 and 2) matches the first key, and its slot values are `[1, 2]`.
- `…::Slots_evaluate` (unit): a closure field (`FieldInfo.GetValue`), `request.CustomerId` (a member chain, compiled once by `ParameterEvaluator`), `DateTime.UtcNow`, and an `int[]` behind `ReadOnlySpan<int>.op_Implicit` (returns the array) each evaluate; a subtree whose evaluation throws `KeyNotFoundException` propagates it unchanged.
- `…::Compiled_slot_reads_each_execution` (unit): `Where(p => p.Id == request.CustomerId)` executed with two different `request` objects (one shape) evaluates 1 then 2 through the delegate `Build` returned once; a weak reference to the first `request` is collected after it is dropped while the delegate is alive.
- `…::Null_pattern` (unit): a nullable slot null vs not null, and a collection slot with and without a null element, give different patterns; a non-nullable slot contributes no bit.
- `…::Captured_object_is_not_retained` (unit, A8): after `Capture` of a query that captured an object and a context, dropping all references and `GC.Collect()` + `WaitForPendingFinalizers` collects both (weak references) while the `ShapeKey` is alive.
- `…::Transforms` (unit, theory): `LikeContains` of `a%b_c\` writes `%a\%b\_c\\%`; `LikeStartsWith` appends `%`, `LikeEndsWith` prepends it; `ClampCount` writes −1 as 0; `EnumNumber` of `Status.Gold` writes 3; `EnumName` writes `Gold`, and of `(Status)9` throws `InvalidOperationException` naming the property, the value absent unless sensitive.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `ShapeKeyTests`.
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. `ShapeKey.Capture` walks the tree once, hashing node kinds, `Type`, methods (with generic arguments), constructors, members, binding members, `IsLifted` and the terminal; it copies the tree with every maximal parameter-free subtree replaced by a `SlotExpression` (so the copy holds no value, decision 8). `Matches` compares node by node and returns false on any node kind it does not handle; lambda parameters match by declaring lambda and position.
2. `ValueSlots.Find` returns the occurrences in walk order; `ParameterEvaluator.Build` reads a closure field by `FieldInfo.GetValue` and compiles any other subtree once, as a lambda over the constants array (the only `Compile` in `src`, G2).
3. `ParameterPlan.Write` applies the transform and writes through `ScalarValue`/`ParameterWriter` (a collection through a closed switch over its element kind to `AddArray<T>`, Task 9 uses it). `NullPattern.Of` as C4.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `ShapeKeyTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Query tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): capture query shapes and value slots"
```

### Task 6: The query cache, its bound and its counters

**Files:**
- Create: `src/Darkraise/Data/Query/QueryCache.cs`, `src/Darkraise/Data/Query/QueryMetrics.cs`
- Modify: `src/Darkraise/Data/ModelTable.cs`, `src/Darkraise/Data/DbContext.cs`
- Test: `tests/Darkraise.Tests/Data/Query/QueryCacheTests.cs`

**Interfaces:**
- Consumes: C4. Produces: C5.

**Items:** 2, 4
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/QueryCacheTests.cs::Hit_after_miss` (unit, A6 part): two `GetOrAdd` calls of one shape with different values call `translate` once; `Misses` 1, `Hits` 1; a null value of a nullable slot adds one text (`Misses` 2) and then hits.
- `…::Bound_and_eviction` (unit, A7): with capacity 1,024, adding 1,100 distinct texts leaves `TextCount` ≤ 1,024, every shape with at least one text (`ShapeCount` equals the number of shapes holding texts), `Evictions` > 0, and a text hit just before the overflow still hits after it (its use stamp is recent).
- `…::Concurrent_first_executions` (unit): 16 parallel `GetOrAdd` of one new shape all return a text with equal `Sql`; `TextCount` is 1.
- `…::Removed_shape_race` (unit): with capacity 8, the `translate` callback of a new text for shape A first fills the cache past its bound so eviction removes shape A, then returns; the add meets A's removed mark, goes through a fresh lookup, and the next `GetOrAdd` of A hits (no shape without a text, `ShapeCount` consistent).
- `…::Metrics` (unit, A27): a `MeterListener` on meter `Darkraise.Data` sees `darkraise.data.query.cache_hits`, `darkraise.data.query.cache_misses`, `darkraise.data.query.cache_evictions` with tag `db.context.type` = `typeof(QueryShop).FullName`, equal to the cache's counts.
- `…::One_cache_per_model` (unit): two `QueryShop` contexts share `GetQueries()`; the model does not refer to it.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `QueryCacheTests`.
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. `QueryCache`: a concurrent table of shapes by `ShapeKey.Hash` (candidates checked with `Matches`), each shape a small table of `QueryText` by null pattern with a use stamp; on an insertion past the capacity the least recently used eighth of texts is removed in one sweep; a shape left with no text is removed and marked; counts are `Interlocked` longs.
2. `QueryMetrics` per §3.4 and C5; `BuiltModel(RuntimeModel Model, StatementCache Statements, QueryCache Queries)` built in `ModelTable.Build`; `DbContext.GetQueries()`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `QueryCacheTests|ModelTableTests`, then the Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): cache query texts by shape"
```

### Task 7: Operator translation, wrapping and the expression printer

**Files:**
- Create: `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/QueryPrinter.cs`
- Modify: `src/Darkraise/Data/ContextQueryProvider.cs` (`TranslateForTest`)
- Test: `tests/Darkraise.Tests/Data/Query/OperatorGoldenTests.cs`

**Interfaces:**
- Consumes: C1, C4. Produces: C6 (operators of §3.5; Tasks 8–11 add expression forms).

**Items:** 1, 3
**Depends on:** Task 3, Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/OperatorGoldenTests.cs::Operators` (unit, theory over `TranslateForTest` of `QueryShop.Offline()`, A1): exact text and values, following C2's conventions, e.g. `Where(p => p.Age > x && p.IsActive).Count()` → `SELECT COUNT(*) FROM "Patrons" AS "t0" WHERE "t0"."Age" > $1 AND "t0"."IsActive"` with values `[x]`, and `Any()` → `SELECT EXISTS (SELECT 1 FROM "Patrons" AS "t0")`; cases: `Where` with `p.Age > x` and `&&`; `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`; `Skip`, `Take`, `Skip`+`Take`; `Distinct`; every terminal (`First`/`FirstOrDefault` → `LIMIT 1`, `Single`/`SingleOrDefault` → `LIMIT 2`, `Any` → `SELECT EXISTS (…)`, `All` → `SELECT NOT EXISTS (… WHERE NOT (…))`, `Count`, `LongCount`, `Sum`, `Average`, `Min`, `Max`).
- `…::Wrapping` (unit, theory, A13): `OrderBy(p => p.Id).Take(n).Where(…)` → a derived table with `LIMIT $1` inside and the ordering repeated outside; `Distinct().Count()` → `SELECT COUNT(*) FROM (SELECT DISTINCT …) AS "t1"`; `OrderBy(…).Skip(n).Count()` (orderings stay inside the derived table, none outside); `Select(…).Distinct().OrderBy(…)`; `OrderBy(p => p.Id).Take(a).Skip(b)`; `OrderBy(p => p.Id).Skip(a).Skip(b)`; `OrderBy(p => p.Id).Take(n).First()`; `OrderBy(p => p.Name).Select(p => p.Id).Take(a).Skip(b)` and `…Take(n).Where(…)` → the inner list holds the hidden `"t0"."Name" AS "c1"`, the outer `ORDER BY "t1"."c1"`, the outer list only `"t1"."c0"` (R3); `OrderBy(p => p.Name).Count()` → no `ORDER BY` (R4).
- `…::Refusals` (unit, theory, A4, A30): `GroupBy`, `Join`, `Last`, `Reverse`, `ElementAt`, an indexed `Where((p, i) => …)`, `ThenBy` after `Take` (reached through a cast), a second set inside a lambda and a captured `IQueryable` each throw `NotSupportedException` whose message starts with the `QueryPrinter` text of the subexpression; `Take(-1)` and `Skip(-1)` translate (values clamped to 0 by `ClampCount`).
- `…::Printer_never_prints_values` (unit, R12): `Expression.Constant("SENTINEL-7f3a")` inside a refused call yields a message without `SENTINEL-7f3a` and with `<String>`; with `sensitive` true it holds the value.
- `…::Paging_warning` (unit, R13): `TranslatedQuery.PagingWarning` is W1 for `Take(5)` without `OrderBy` and for `First()` with neither ordering nor predicate; null for `FirstOrDefault(p => p.Id == k)`, `Single()`, and any ordered query.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `OperatorGoldenTests`.
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. `QueryTranslator.Translate` walks the chain from the root outwards keeping one `SelectExpression` and a projection map (LINQ member → SQL expression), applying §3.5's table: each operator wraps first when its column says so, making the current select a `SqlDerivedSource` with `"c<n>"` columns; orderings are repeated outside unless the operator replaces or drops them; an ordering not in the inner projection is added as a hidden `"c<n>"` column only when it is repeated outside (R3b); aggregate and test terminals remove the select's orderings first.
2. Value positions become `SqlParameter`s keyed by their slot (C4). Refusals per §3.5 and R27 with `QueryPrinter` text.
3. `TranslateForTest` runs `Capture`, `Translate`, `Generate` and writes each plan's value to a recording writer, returning the values in placeholder order.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `OperatorGoldenTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): translate query operators to SQL"
```

### Task 8: Members, comparisons, conversions and type mapping

**Files:**
- Create: `src/Darkraise/Data/Query/ExpressionTranslator.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs`
- Test: `tests/Darkraise.Tests/Data/Query/ExpressionGoldenTests.cs`

**Interfaces:**
- Consumes: C6.

**Items:** 1, 5
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/ExpressionGoldenTests.cs::Forms` (unit, theory, A1): members (`p.Rank.HasValue`, `p.Rank.Value`), `==`/`!=`/`<`/`<=`/`>`/`>=`, `&&`/`||`/`!`, a `bool` column as a predicate, arithmetic `+ - * / %` and unary `-`, `Equals` (instance `int.Equals(int)`, `string.Equals(string)`, static `string.Equals(a, b)`, `object.Equals(object)` with a same-type argument), `string.IsNullOrEmpty(p.Nickname)`, `p.Photo == null` (a `byte[]` null check → `"t0"."Photo" IS NULL`) and `p.Photo == bytes` refused (C# compares references); each with its exact text per C2's conventions (e.g. `p.Age % 2 == 1` → `"t0"."Age" % $1 = $2`).
- `…::Conversions` (unit, theory, R8): `p.Qty == 5` (short column, int constant) → `"t0"."Qty" = $1` with no cast on the column; `p.Age == someLong` → `"t0"."Age" = $1` uncast; `p.Age + 1.5` → `"t0"."Age"::double precision + $1`; `p.Rank == r` with `r` nullable → no cast; refused: `(int)p.Balance`, `(Status)p.Age`, `(int)p.Tier`, `ConvertChecked`, `p as object`.
- `…::Enums_and_type_mapping` (unit, theory, R9, A25 golden part): `p.Level == Status.Gold` → value `3`; `p.Tier == s` → value `"Gold"`; `(p.Mood ?? Mood.Calm) == m` → the parameter typed as the text column; `p.Level == p.Tier` → `NotSupportedException`; `p.Tier > s` → `NotSupportedException` (decision 11); `Min(p => p.Level)` → `NotSupportedException` (R5); a captured `(Status)9` compared with `p.Tier` → `InvalidOperationException` naming `Patron.Tier` before any I/O.
- `…::DateTime_kinds` (unit, R7): `p.Created > local` (a `Local` value) and `p.Stamp > utc` and `p.Day > utc` throw C8's `ArgumentException` naming the column at translation of the values (before a connection is rented); `p.Created > utc` and `p.Day > unspecified` pass; a `DateTime` parameter compared with no column (`Select(p => local > utc2)`) is written by its `Kind`, and a `Local` one fails with the driver's `ArgumentException` before a connection is rented.
- `…::Kindless_parameter` (unit, R27): comparing with a captured `Uri` throws `NotSupportedException`.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `ExpressionGoldenTests`.
Expected: FAIL — the forms are refused.

- [ ] **Step 3: Implement**

1. `ExpressionTranslator` maps the §3.6 forms to C1 nodes. Each SQL expression carries a mapping (kind, store type, enum storage) passed through `COALESCE`, `CASE`, derived columns and `Nullable` conversions; a parameter takes the mapping of what it is compared with, combined with or tested against (R9).
2. Conversions per §3.6 (R8): transparent, cast (widening, except a column directly compared within one operator family), refused.
3. Enum values become `EnumNumber`/`EnumName` transforms by the column's storage; the DateTime check runs on the slot values against `SqlDialect.DateTimeKindOf(storeType)` before execution (C8 message).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `ExpressionGoldenTests|OperatorGoldenTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Query tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): translate comparisons and conversions"
```

### Task 9: Strings and collections

**Files:**
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs`, `src/Darkraise/Data/Query/ValueSlots.cs`
- Test: `tests/Darkraise.Tests/Data/Query/StringCollectionGoldenTests.cs`

**Interfaces:**
- Consumes: C4, C6.

**Items:** 1, 3
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/StringCollectionGoldenTests.cs::Strings` (unit, theory, A1, A23 golden part): `p.Name.Contains(s)` → `strpos("t0"."Name", $1) > 0`; `StartsWith(s)` → `"t0"."Name" LIKE $1` with value `s%` escaped; `EndsWith(s)` → `LIKE $1` with `%s`; `StartsWith(p.Nickname)` → `starts_with(…)`; `EndsWith(p.Nickname)` → `right(x, length(y)) = y`; `Length`, `ToLower()`, `ToUpper()`, `Trim()` → `btrim("t0"."Name", $n)` whose value holds every `char.IsWhiteSpace` character (a placeholder with slot `ModuleSlot`); `p.Name == s || p.Name.StartsWith(s)` → `$1` raw and `$2` escaped (R2); `Contains(s, StringComparison.Ordinal)`, `StartsWith('a')` and `ToLower(CultureInfo…)` refused.
- `…::Collections` (unit, theory, A24 golden part): `ids.Contains(p.Id)` for `int[]` (span-bound), `List<int>`, `HashSet<int>`, `IEnumerable<int>` (via `Enumerable.Contains`), `ImmutableArray<int>`, a `Status[]` over the integer column and over the text column (values as numbers / names), each in the form the first Assumptions bullet records → `"t0"."Id" = ANY($1)` with one array value; a collection holding null → `(… = ANY($1) OR "t0"."Rank" IS NULL)` with the null removed from the array; an empty collection → `= ANY($1)` with an empty array; a null collection → `InvalidOperationException` naming the expression; a `Collection<int>` (no recognised `Contains`) → `NotSupportedException`; `MemoryExtensions.Contains` with a comparer argument that is the constant null translates, with a non-null comparer is refused.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `StringCollectionGoldenTests`.
Expected: FAIL — the forms are refused.

- [ ] **Step 3: Implement**

1. The string forms of §3.6/§3.10: a parameter argument of `StartsWith`/`EndsWith`/`Contains`-by-`LIKE` becomes a `SqlLike` over a transformed placeholder (`LikeStartsWith`, `LikeEndsWith`); `Contains(string)` stays `strpos`; a column argument uses the function forms; `Trim()` adds the module whitespace parameter.
2. The recognised `Contains` forms of §3.6 (R17), matched by generic type definition; the value enumerated through non-generic `IEnumerable` and written by a closed switch over the element kind to `ParameterWriter.AddArray<T>`; null elements removed and flagged in the null pattern.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `StringCollectionGoldenTests|ExpressionGoldenTests`, then the Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Query tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): translate string and collection forms"
```

### Task 10: Null semantics and NULL ordering

**Files:**
- Create: `src/Darkraise/Data/Query/NullSemantics.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs`
- Test: `tests/Darkraise.Tests/Data/Query/NullSemanticsGoldenTests.cs`

**Interfaces:**
- Consumes: C1, C6.

**Items:** 1
**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/NullSemanticsGoldenTests.cs::Rewrites` (unit, theory, A1, A3 golden part): `p.Nickname == x` with `x` null → `"t0"."Nickname" IS NULL` and with `x` set → `"t0"."Nickname" = $1` (two texts); `p.Nickname == p.Name` (one nullable) → `"t0"."Nickname" = "t0"."Name"` under a predicate and two-valued forms elsewhere; `p.Nickname == p.Alias` (two nullable) → `("t0"."Nickname" = "t0"."Alias" OR ("t0"."Nickname" IS NULL AND "t0"."Alias" IS NULL))`; `!=` → `(a <> b OR a IS NULL OR b IS NULL) AND NOT (a IS NULL AND b IS NULL)` forms with the terms for a non-nullable operand left out; `!(p.Rank > 1)` → `NOT (COALESCE("t0"."Rank" > $1, FALSE))`; `All(p => p.Nickname.StartsWith("a"))` → `NOT EXISTS (… WHERE NOT (COALESCE(… LIKE $1, FALSE)))`; `p.Name.StartsWith(nullString)` → `FALSE`; `!list.Contains(p.Rank)` with and without a null element; a projected `bool` (`Select(p => p.Rank > 1)`) → `COALESCE(…, FALSE)`; comparisons written before `IS NULL` terms.
- `…::Null_ordering` (unit, decision 16): `OrderBy(p => p.Nickname)` → `NULLS FIRST`; `OrderByDescending(p => p.Nickname)` → `NULLS LAST`; `OrderBy(p => p.Name)` → neither; `OrderBy(p => p.Nickname ?? p.Name)` → neither (cannot be NULL).
- `…::May_be_null` (unit, R6): the derivation rules of §3.6 over a table of nodes (column, parameter by pattern, arithmetic, function, cast, comparison, `COALESCE` all/any, `CASE`, `IS NULL`, `EXISTS`).

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `NullSemanticsGoldenTests`.
Expected: FAIL — three-valued texts.

- [ ] **Step 3: Implement**

1. `MayBeNull` set bottom-up by the translator per §3.6 (R6); `NullSemantics.Rewrite` applies the `==`/`!=` expansions, `COALESCE(p, FALSE)` in two-valued positions, `FALSE` for a null parameter with no `IS NULL` rewrite, and the `Contains` null-element term, with the null pattern known.
2. Orderings rely on C2's NULLS rule through `MayBeNull`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `NullSemanticsGoldenTests|OperatorGoldenTests|ExpressionGoldenTests|StringCollectionGoldenTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Query tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): give queries C# null semantics"
```

### Task 11: Projections and the five extra forms

**Files:**
- Create: `src/Darkraise/Data/Query/ProjectionPlan.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/ExpressionTranslator.cs`
- Test: `tests/Darkraise.Tests/Data/Query/ProjectionGoldenTests.cs`

**Interfaces:**
- Consumes: C6. Produces: C7's `ProjectionPlan`.

**Items:** 1
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/ProjectionGoldenTests.cs::Select_forms` (unit, theory, A1): the entity (no `Select`, `Select(p => p)`) → every column in model order with an `EntityProjection` whose ordinals match; a scalar; an anonymous type; a record; a constructor DTO; an initializer DTO; a nested anonymous type; an entity inside an anonymous type; a later `Where` on a projected member (`Select(p => new { T = p.Age * 2 }).Where(x => x.T > 4)`) translating to the projected expression; each with exact text and plan shape, e.g. `Select(p => new { p.Id, Twice = p.Age * 2 })` → `SELECT "t0"."Id", "t0"."Age" * $1 FROM "Patrons" AS "t0"` with a `NewProjection` over ordinals 0 and 1.
- `…::Extra_forms` (unit, theory, decision 10, A29 golden part): `p.Name + p.Nickname` → `"t0"."Name" || COALESCE("t0"."Nickname", '')`; `p.Nickname ?? p.Name` → `COALESCE(…)`; `p.IsActive ? p.Name : p.Email` → `CASE WHEN … THEN … ELSE … END`; `string.IsNullOrEmpty(p.Nickname)` → `("t0"."Nickname" IS NULL OR "t0"."Nickname" = '')`; `p.Name.Equals(s)`.
- `…::Untranslatable_member` (unit, decision 3): `Select(p => Format(p.Name))` (a user method) throws `NotSupportedException` naming `Format(p.Name)`; `Select(p => p.Name.Substring(1))` likewise.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `ProjectionGoldenTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `Select` replaces the projection map; the translator records `ProjectionPlan`s with the outermost column ordinals (shapers read by ordinal only) and each member's `QueryPrinter` source text.
2. The five forms of decision 10 as C1 nodes; `+` wraps a nullable operand in `COALESCE(x, '')`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `ProjectionGoldenTests|NullSemanticsGoldenTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Query tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): translate projections"
```

### Task 12: Entity shaping and tracking

**Files:**
- Create: `src/Darkraise/Data/Query/EntityShaper.cs` (with `ShaperFactory` and `ShapingContext`)
- Modify: `src/Darkraise/Data/Metadata/EntityMaterializer.cs` (`ForOrdinals`)
- Test: `tests/Darkraise.Tests/Data/Query/EntityShaperTests.cs`

**Interfaces:**
- Consumes: C7's `ProjectionPlan`. Produces: C7's `QueryShaper<T>`, `ShapingContext`, `ShaperFactory`, `ForOrdinals`.

**Items:** 1
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/EntityShaperTests.cs::Tracks_unchanged` (unit, A9): shaping two `TestRowReader` rows with `Tracking` true returns entities whose entries are `Unchanged`.
- `…::Identity_resolution` (unit, A9): with an entity of key 1 already tracked as `Modified` with an edited `Name`, a row of key 1 returns that same instance, its `Name` and state unchanged.
- `…::No_tracking` (unit, A9): `Tracking` false returns new instances each time, entries `Detached`, the identity map untouched.
- `…::Built_through_the_visitor` (unit, R16): `ShaperFactory.Create<object>(EntityProjection)` and `Create<Patron>` both shape a `Patron`; the reader's column names differ from the property names (aliases `c0`…) and shaping still reads by ordinal.
- `…::Allocations` (unit, A11): shaping 1,000 rows untracked allocates, beyond what a hand-written loop filling the same list from the same reader allocates, under 1 KiB (`GC.GetAllocatedBytesForCurrentThread`, warmed once, in the `Allocation` collection).

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `EntityShaperTests`.
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. `EntityMaterializer<TEntity>.ForOrdinals` beside `For`.
2. `ShaperFactory` builds an entity shaper through `RuntimeEntityType.Accept(IEntityTypeVisitor)` (as `EntityTracker`'s factory does) and casts it to `QueryShaper<T>`; the shaper reads the key first and resolves identity through the state manager before materializing, then tracks `Unchanged`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `EntityShaperTests|MaterializerTests|AllocationTests`, then the Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): shape and track query entities"
```

### Task 13: Scalar and projection shapers

**Files:**
- Create: `src/Darkraise/Data/Query/ProjectionShaper.cs` (scalar and `new` shapers)
- Modify: `src/Darkraise/Data/Query/EntityShaper.cs` (`ShaperFactory` dispatch)
- Test: `tests/Darkraise.Tests/Data/Query/ProjectionShaperTests.cs`

**Interfaces:**
- Consumes: C7.

**Items:** 1
**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/ProjectionShaperTests.cs::Shapes_every_form` (unit, A10 no-server part): scalars of every R19 type and nullable form (integer enum, text enum, named nullable enum included), an anonymous type, a record, a constructor DTO, an initializer DTO with a nullable enum property (set through `MethodInvoker`) and a plain enum property (setter over its underlying integer), a nested anonymous type and an entity inside an anonymous type (tracked) each return the row's values.
- `…::Null_into_value_type` (unit, A10): `Select(p => p.Discount.Value)`, `Select(p => p.Nickname.Length)` and a constructor DTO with an `int` argument over a NULL column throw `InvalidOperationException` N1 naming the member and the printed source; a `string` or `byte[]` target receives null.
- `…::Scalar_allocations` (unit, A11): shaping 1,000 `int` rows allocates under 1 KiB beyond the hand-written baseline.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `ProjectionShaperTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Scalar shaper over `ScalarRead<TResult>` with the text-enum conversion through `EnumNames`; a NULL check before every value-type target.
2. `new` shapers per §3.7: `ConstructorInvoker` with boxed arguments; top-level initializer setters as `Action<TResult, TProperty>` from `MethodInfo.CreateDelegate`, created once per text; nested initializers and nullable enum properties through `MethodInvoker`. No `Activator`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `ProjectionShaperTests|EntityShaperTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Query tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): shape scalar and projected results"
```

### Task 14: Buffered execution and terminal operators

**Files:**
- Create: `src/Darkraise/Data/QueryExecutor.cs`
- Modify: `src/Darkraise/Data/DataQueryableExtensions.cs` (every terminal of §3.1 but `AsAsyncEnumerable`), `src/Darkraise/Data/ContextQueryProvider.cs`
- Modify: `tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedReader.cs` (`ColumnNames` reads the outermost select list, parentheses balanced)
- Test: `tests/Darkraise.Tests/Data/Query/ExecutionTests.cs`

**Interfaces:**
- Consumes: C3, C5, C6, C7. Produces: C8.

**Items:** 1, 9
**Depends on:** Task 6, Task 13
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/ExecutionTests.cs::Terminals` (unit, scripted source, A12): `First`/`Single` on no rows throw `InvalidOperationException` `Sequence contains no elements`; both `Single` forms on two rows throw `Sequence contains more than one element`; `OrDefault` forms return `default`; `SumAsync` of no rows returns 0; `Min`/`Max`/`Average` of no rows throw for `int` and return null for `int?`; `AverageAsync` of `int` returns the server's `double`; `CountAsync` over a `COUNT(*)` of 3,000,000,000 throws `OverflowException`; `ToArrayAsync` and the predicate and selector overloads return what the composed form returns.
- `…::Foreign_source` (unit, A18): `new List<Patron>().AsQueryable().ToListAsync()` throws `InvalidOperationException` M4 naming `ToListAsync`.
- `…::Second_operation_refused` (unit, A15): a `ToListAsync` blocked in the script (`ScriptStep.Block`) and a second query started meanwhile → the second throws the detector's message naming `ToListAsync`; the first completes with its rows.
- `…::Cancellation` (unit, A20): a cancelled token throws `OperationCanceledException` with no round trip; cancelling while rows are read throws it unwrapped and `ScriptedSource.InUse` is 0 afterwards.
- `…::Inside_a_user_transaction` (unit, A21 no-server part): inside `BeginTransactionAsync`, a query runs on the transaction's connection (one connection rented in all).
- `…::Translation_failures_open_nothing` (unit, A4): a refused query, an unknown entity type and a wrong `DateTime` `Kind` throw before any connection is rented (`ScriptedSource.Rented` 0).

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `Data.Query.ExecutionTests`.
Expected: FAIL — build errors (`ToListAsync` not found).

- [ ] **Step 3: Implement**

1. Extensions check the provider (M4), apply `Where`/`Select` for predicate and selector overloads, and call `ContextQueryProvider.ExecuteAsync<TElement, TResult>(expression, terminal, token)` (C3).
2. `QueryExecutor.ExecuteAsync<TElement, TResult>`, shaped as `DbSet.FindAsync`, in C8's order: `EnterAsyncOperation(<operator>Async)`; the cache lookup (`GetQueries().GetOrAdd`, translating on a miss through `QueryTranslator` and `Generate`, building the shaper with `ShaperFactory`); every plan's `Check`; the transaction's `ThrowIfFailed`; `Connection.RentAsync`; parameters written by the plans; rows read and shaped; the terminal's rule applied; `ReturnAsync`; leave and `LeaveAsync`.
3. `ScriptedReader.ColumnNames` takes the outermost select list (skipping parenthesised groups), naming an unaliased expression `?column?`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `Data.Query|Data.Saving`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data
git commit -m "feat(data): execute buffered queries"
```

### Task 15: Failures, retries and query logging

**Files:**
- Modify: `src/Darkraise/Data/QueryExecutor.cs`
- Test: `tests/Darkraise.Tests/Data/Query/QueryFailureTests.cs`

**Interfaces:**
- Consumes: C8.

**Items:** 1
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/QueryFailureTests.cs::Retries` (unit, `EnableRetryOnFailure` with the retry clock seam, A19): a transient failure before the first row is retried and returns the rows; a `DatabaseConnectionException` with `IsTransient` false and `OutcomeUnknown` true (a broken connection) is reclassified and retried; a transient failure after 2 of 4 rows is retried and returns each row once (entities of the failed attempt resolved by identity); an `OutcomeUnknown` failure that the classification keeps unknown is not retried; a failure inside a user transaction is not retried.
- `…::Wrapping` (unit): a reclassified failure reaches the caller as `DatabaseConnectionException`/`DatabaseTimeoutException` with the new flags, a message naming the operator and the driver's exception inner; an unchanged one is rethrown as is.
- `…::Logging` (unit, A26): with a recording `ISimpleLogger`, the SQL is logged at `Information`, values as `?` unless sensitive data logging is on; a `DatabaseException` raised while rows are read is logged once at `Error`; `Take(5)` with no `OrderBy` logs W1 once per cached text (twice executed, one Warning); `FirstOrDefaultAsync(p => p.Id == k)` and `SingleAsync()` log none.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `QueryFailureTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The attempt body runs through `context.OperationRetries.RetryOperationAsync` outside a user transaction and a strategy delegate; each attempt builds a new result.
2. `catch (DatabaseException)`: `Connection.Log?.FailedOnce`, `SaveOutcome.Classify(SavePhase.Find, …)` and the `FindCoreAsync` wrapping with the operator's name.
3. W1 logged through `context.Options.Logger` the first time a `QueryText` with a `PagingWarning` is executed (a flag on the text).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `Data.Query|Data.Saving.RetryTests`, then the Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): retry, wrap and log query failures"
```

### Task 16: Streams and the connection hold

**Files:**
- Create: `src/Darkraise/Data/QueryStream.cs`
- Modify: `src/Darkraise/Data/DataQueryableExtensions.cs` (`AsAsyncEnumerable`)
- Test: `tests/Darkraise.Tests/Data/Query/StreamTests.cs`

**Interfaces:**
- Consumes: C8. Produces: C9.

**Items:** 1, 9
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/StreamTests.cs::Streams_row_by_row` (unit, A14): the first `MoveNextAsync` hands out a row before the scripted reader is asked for the second (the reader records reads).
- `…::Hold_between_rows` (unit, A14): between rows `Add`, `Remove` and `Entry` work; `SaveChangesAsync` with changes, a `FindAsync` of an untracked key and another query throw `InvalidOperationException` with the hold's message naming `AsAsyncEnumerable`; `FindAsync` of a tracked key and `SaveChangesAsync` with nothing to write succeed; after the stream ends, and after an early `DisposeAsync`, they all work and `ScriptedSource.InUse` is 0.
- `…::Detector_per_step` (unit): a `MoveNextAsync` while another operation is in progress throws the detector's message.
- `…::Retry_only_while_opening` (unit, A19): a transient failure of the stream's opening is retried and the stream yields its rows; a transient failure after the first row propagates without a retry; a broken connection after the first row reaches the caller as `DatabaseConnectionException` reclassified and wrapped as `FindAsync` wraps it, naming `AsAsyncEnumerable`, and is logged once at `Error`.
- `…::Cancellation` (unit, A20): `WithCancellation(token)` cancelled between rows throws `OperationCanceledException` and returns the connection.
- `…::Each_enumeration_executes` (unit, R29): enumerating the same `AsAsyncEnumerable()` twice sends two queries.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `Data.Query.StreamTests`.
Expected: FAIL — build errors.

- [ ] **Step 3: Implement**

1. `QueryStream<T>`'s enumerator: the first `MoveNextAsync` enters the detector, rents the connection, takes `context.Hold` with `AsAsyncEnumerable`, executes (retried only here, through the strategy) and reads the first row; each later `MoveNextAsync` enters the detector, reads and shapes one row.
2. At the end or on `DisposeAsync`: dispose the reader, return the connection, release the hold, leave the detector, then `context.LeaveAsync()` (§3.9 order).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `Data.Query|Data.Saving.ConcurrencyTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "feat(data): stream query rows under the hold"
```

### Task 17: Disposal under an open stream

**Files:**
- Modify: `src/Darkraise/Data/QueryStream.cs`, `src/Darkraise/Data/DbContext.cs`, `src/Darkraise/Data/ContextTransaction.cs`
- Test: `tests/Darkraise.Tests/Data/Query/StreamDisposalTests.cs`

**Interfaces:**
- Consumes: C9.

**Items:** 9, 10
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/StreamDisposalTests.cs::Context_disposed_under_a_stream` (unit, A16): disposing the context between rows logs W2; the connection stays rented until the stream's `DisposeAsync`, after which the context's transaction is ended and `InUse` is 0.
- `…::Next_row_after_disposal` (unit, A16, R14): after the context's disposal, the next `MoveNextAsync` ends the stream (connection returned, hold released) and throws `ObjectDisposedException`; a first `MoveNextAsync` on a disposed context throws it with no round trip.
- `…::In_flight_row_completes` (unit, R14): a `MoveNextAsync` blocked in the script when the context is disposed completes with its row.
- `…::Transaction_disposed_under_a_stream` (unit, A16, R15): disposing a user transaction while its stream is open logs W2 with `the transaction`, sends no `ROLLBACK` while the reader is open, and rolls back and returns the connection when the stream is disposed.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `StreamDisposalTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `DbContext` disposal: when `Hold.IsHeld`, log W2 (the release already waits for `LeaveAsync`).
2. `QueryStream` `MoveNextAsync`: on `ObjectDisposedException` from entering the detector, run the end sequence, then rethrow.
3. `ContextTransaction.DisposeAsync`: when the owning context's hold is taken, `DeferDisposal()` (C9) and return; the stream's end sequence calls `CompleteDeferredDisposalAsync()` as C9 says.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `Data.Query|Data.Saving.TransactionTests|Data.Saving.ConcurrencyTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "fix(data): release a context disposed under a stream"
```

### Task 18: Server queries: operators and null semantics

**Files:**
- Create: `tests/Darkraise.Data.Testing/Query/QueryOracle.cs` (seeding a `SchemaScope` with `QuerySeed.Rows`, the multiset and order comparisons of §3.11)
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Querying.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: C3, C10.

**Items:** 1, 3
**Depends on:** Task 17
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Data.Testing/Behaviour/Postgres/Querying.cs::Operators_match_linq` (integration, postgres-14 and 18, A2): for each operator group of §3.5 (filters, orderings, paging, distinct, every terminal), the query's result equals the same operators applied by `Enumerable` delegates to `QuerySeed.Rows` (receivers guarded, §3.11), compared as a multiset unless the query has a total order.
- `…::Wrapped_queries_match_linq` (integration, A13): the seven A13 queries, `OrderBy(c => c.Id).Select(c => c.Name).Take(a).Skip(b)` with order checked, `…Take(n).Where(…)`, and `OrderBy(c => c.Name).CountAsync()`.
- `…::Null_semantics_match_linq` (integration, A3): every A3 case, `!list.Contains(x)` with no null element over a NULL `x` included; ordering by `Nickname` ascending and descending matches LINQ to Objects' NULL placement (decision 16).
- `…::Negative_paging` (integration, A30): `Take(-1)` returns no rows and `Skip(-1)` skips none, with no server error.
- `…::Sees_uncommitted_rows` (integration, A21): inside a user transaction a query returns a row the transaction inserted.

- [ ] **Step 2: Run test to verify it fails**

Run: with the servers up, the behaviour rows (Global Constraints) named `Operators_match_linq,Wrapped_queries_match_linq,Null_semantics_match_linq,Negative_paging,Sees_uncommitted_rows`.
Expected: FAIL — `BehaviourRegistration` reports the new methods until listed, then any translation gap.

- [ ] **Step 3: Implement**

1. `QueryOracle` creates `Patrons` in a `SchemaScope` (enum, `citext`, `jsonb` and `numeric` columns as C10) and seeds `QuerySeed.Rows`; comparison helpers per §3.11.
2. List the rows in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES` for `postgres`. Fix any translator gap the server shows in its own task's file, with a golden case added beside it.

- [ ] **Step 4: Run test to verify it passes**

Run: the behaviour rows above, then the Integration check; `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "test(data): run queries on the servers"
```

### Task 19: Server queries: strings, collections, enums and casts

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/QueryingValues.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: C10, Task 18's `QueryOracle`.

**Items:** 3, 5
**Depends on:** Task 18
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Data.Testing/Behaviour/Postgres/QueryingValues.cs::Strings_match_linq` (integration, A23): `p.Name == s || p.Name.StartsWith(s)`; `Contains`/`StartsWith`/`EndsWith` with `%`, `_`, `\` matched literally; `Length`, `ToLower`, `ToUpper`, `Trim` over the ASCII and whitespace rows (tab, newline, U+3000) equal LINQ to Objects.
- `…::Collections_match_linq` (integration, A24): every A24 collection form, an enum array and a nullable array (or the README's `Enumerable.Contains` form, per Task 1).
- `…::Enums_match_linq` (integration, A25): captured and constant comparisons for `Level` and `Tier`, `(p.Mood ?? Mood.Calm) == m` and `(p.Rank ?? Status.None) == s`; an ordering comparison on `Tier` throws `NotSupportedException`; an unnamed value throws `InvalidOperationException` before any I/O; `Level == Tier` throws `NotSupportedException`.
- `…::Casts_on_the_server` (integration, A22): `Take(10).Where(p => p.Mood == m)` over a PostgreSQL enum-typed column (created by the scope); parameters against `citext`, `jsonb`, `numeric`-mapped `int`; `Select(p => p.Units / 2)` and `Where(p => p.Units / 2 == 1)` give C#'s integer division; `Select` of `Units`, `Tier` (in a non-`text` column) and `Day`; a wrong-`Kind` `DateTime` (a `Local` one included) against `Created`, `Stamp` and `Day` throws `ArgumentException` naming the column before any I/O.
- `…::Decimal_comparison` (integration, A31): `p.Balance >= x` returns the right rows.
- `…::Max_of_timestamp` (integration, A12): `MaxAsync(p => p.Stamp)` returns the seeded maximum unshifted with `Kind` `Unspecified`.
- `…::Extra_forms_match_linq` (integration, A29): string `+` (null as empty), `??`, `?:`, `string.IsNullOrEmpty`, `Equals`.

- [ ] **Step 2: Run test to verify it fails**

Run: the behaviour rows named above, servers up.
Expected: FAIL until listed.

- [ ] **Step 3: Implement**

1. Write the rows against `QueryOracle`; list them in `BehaviourSuite.All`. A translator gap is fixed with a golden case beside it.

- [ ] **Step 4: Run test to verify it passes**

Run: the behaviour rows above; `python3 tools/data/servers.py down`.
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing src/Darkraise/Data tests/Darkraise.Tests/Data/Query
git commit -m "test(data): check query values on the servers"
```

### Task 20: Server projections and the NativeAOT run

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/QueryingProjections.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `tests/Darkraise.Tests/Data/Aot/ProjectGuard.cs` (allows exactly the two method-level suppressions)

**Interfaces:**
- Consumes: C10, Task 18's `QueryOracle`.

**Items:** 6
**Depends on:** Task 19
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Data.Testing/Behaviour/Postgres/QueryingProjections.cs::Constructor_projections_match_linq` (integration, A10): an entity, a scalar of every R19 type and nullable form (enums included), a record, a constructor DTO; the entity tracked; NULL into a value-type target throws N1.
- `…::Anonymous_projections_match_linq` (integration, A10, A28): one method carrying `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Anonymous projections bind the constructor the query tree references (spec §3.11).")]` holding the anonymous type, the nested anonymous type and the entity inside an anonymous type.
- `…::Initializer_projections_match_linq` (integration, A10, A28): one method suppressed the same way (`Justification = "Initializer projections bind the setters the query tree references (spec §3.11)."`) holding the initializer DTO, with a plain and a nullable enum property.
- `tests/Darkraise.Tests/Data/Aot/DataAotProjectTests.cs::Query_projection_suppressions` (unit, a new test beside the guard's): the behaviour suite holds exactly two `UnconditionalSuppressMessage` attributes, both `IL2026`, both on methods of `QueryingProjections`.

- [ ] **Step 2: Run test to verify it fails**

Run: the behaviour rows named above with servers up, and the filtered run with `DataAotProjectTests`.
Expected: FAIL — the guard refuses the suppressions until allowed; the rows are unlisted.

- [ ] **Step 3: Implement**

1. The three rows, listed in `BehaviourSuite.All`; the project guard allows exactly those two methods.
2. Publish the data test app with NativeAOT (Global Constraints) and run it against the servers: every query row passes natively and the publish has no warning (A28, A2's NativeAOT half).

- [ ] **Step 4: Run test to verify it passes**

Run: the behaviour rows and `DataAotProjectTests`; then `DARKRAISE_DATA_SERVERS=<file> "$DATA_AOT/darkraise-data-tests"`; `python3 tools/data/servers.py down`.
Expected: PASS in both hosts, exit 0 natively.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Aot
git commit -m "test(data): run query projections under NativeAOT"
```

### Task 21: Gate check and guards

**Files:**
- Create: `tests/Darkraise.Tests/Data/Query/GateCheckTests.cs`
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`, `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs`, the G3 fixture under `tests/Darkraise.Tests/Data/Guards/Fixtures/Members/`, `tests/Darkraise.Tests/Data/Guards/MemberRuleTests.cs`
- Modify: the golden test files of Tasks 7–11 (`tests/Darkraise.Tests/Data/Query/*GoldenTests.cs`: case lists moved into shared `TheoryData` members)

**Interfaces:**
- Consumes: C6's `TranslateForTest`.

**Items:** 7
**Depends on:** Task 20
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/GateCheckTests.cs::Every_value_is_a_parameter` (unit, A5): over every golden case of Tasks 7–11 (shared case lists), with each captured or constant value replaced by a sentinel of its type (strings `"Z9q-<n>"`; `int`/`long` 7,777,001+n, `short` 7,001+n, `decimal`/`double`/`float` 7777.5+n; `Guid` `7a7a0000-0000-0000-0000-00000000000<n>`; `DateTime` 2099-07-07 plus n days with the `Kind` its column requires; an integer enum `(Status)(70+n)`; a text enum `Status.Gold`, checked as the absence of `Gold` from the text; a collection an array of sentinels; a `bool` left as is and checked as a placeholder instead), asserts no sentinel appears in the SQL text, every literal is one of `0`, `1`, `2`, `''` (keywords `TRUE`, `FALSE`, `NULL` aside) and every identifier is a quoted model table or column or a `"t<n>"`/`"c<n>"` alias.
- `tests/Darkraise.Tests/Data/Guards/MemberRuleTests.cs::Production_rules_hold` (unit, a new test beside the existing ones, A34): G3's member list holds `System.Reflection.ConstructorInvoker.Invoke`; its fixture is reported; G3's allow list holds exactly the shapers that call `ConstructorInvoker.Invoke` and `MethodInvoker.Invoke`, each with its reason; G2 still names only `ParameterEvaluator`.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `GateCheckTests|MemberRuleTests|ModuleGuardTests|LayerRuleTests`.
Expected: FAIL — `ConstructorInvoker.Invoke` is not in G3's list and the shapers are not allowed.

- [ ] **Step 3: Implement**

1. Move the golden case lists of Tasks 7–11 into shared `TheoryData` members the gate check enumerates.
2. Add `ConstructorInvoker.Invoke` to G3's members; move its fixture from the near-neighbour list to the reported fixtures; allow the projection shapers with reasons citing spec §3.7.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run above, then the Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Data
git commit -m "test(data): check queries against gate 9 and G3"
```

### Task 22: README queries section and handed-on notes

**Files:**
- Modify: `src/Darkraise/Data/README.md` (`## Queries`, G3 row)
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/ReadmeQueries.cs`
- Create: `tests/Darkraise.Tests/Data/Query/QueryDocumentationTests.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `docs/dforge/specs/2026-11-29-data-architecture-design.md` (two notes), `docs/dforge/registers/2026-11-28-data-programme.md` (row 15 note)

**Interfaces:**
- Consumes: C3.

**Items:** 1
**Depends on:** Task 21
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Data.Testing/Behaviour/Postgres/ReadmeQueries.cs::Query_sample` (integration, A35): holds the sample's code between `// README:queries` markers (as `ReadmeSaving.cs` holds saving's between `// README:saving`), runs it against the server and asserts the rows the README states.
- `tests/Darkraise.Tests/Data/Query/QueryDocumentationTests.cs::Readme_queries_sample_equals_the_check` (unit): the README's `## Queries` code block equals the marked code of `ReadmeQueries.cs`, as `SavingDocumentationTests.Readme_saving_sample_equals_the_check` does for saving.

- [ ] **Step 2: Run test to verify it fails**

Run: the behaviour row `Query_sample`, servers up.
Expected: FAIL — the README has no queries sample.

- [ ] **Step 3: Implement**

1. README `## Queries`: operators and forms, terminal operators, tracking and `AsNoTracking`, streaming and its hold, every difference of §3.6 (the R26 additions and decision 16's index note included), the cache and its counters, and the checked sample; the G3 row names `ConstructorInvoker.Invoke`.
2. Architecture spec notes: G3's fixture moved (§3.12) and decision 14's second suppressed case amends its decision 3. Programme register row 15 note: the porting rows of §3.12.

- [ ] **Step 4: Run test to verify it passes**

Run: the behaviour row `Query_sample`, and the filtered run with `QueryDocumentationTests|ModelDocumentationTests|SavingDocumentationTests`; `python3 tools/data/servers.py down`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/README.md tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Query
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/registers/2026-11-28-data-programme.md
git commit -m "docs(data): document queries"
```

### Task 23: The orm benchmark rows

**Files:**
- Create: `tests/Darkraise.Benchmarks/Rows/PostgresOrmRows.cs`
- Modify: `tests/Darkraise.Benchmarks/BenchCommand.cs`, `tests/Darkraise.Benchmarks/rows.json`
- Test: `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`

**Interfaces:**
- Consumes: C3, C5's instruments.

**Items:** 2, 8
**Depends on:** Task 22
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs::Orm_rows_are_declared_and_managed` (unit, a new test in the existing file, A32): `rows.json` holds no `"managed": "pending"` on the seven `data.postgres.orm.*` rows; `darkraise-bench list` prints them; a fake `orm.bykey` pass that records a cache miss (via the `MeterListener` the runner uses) fails the row with a message naming the miss.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `BenchRowsTests`.
Expected: FAIL — the rows are still pending.

- [ ] **Step 3: Implement**

1. `PostgresOrmRows`: a `BenchContext` over `BenchCustomer` (`bench_customers`) and runners for the seven rows with the queries of the benchmark rows spec §3.1, each through `BenchProtocol.TimeAsync`; `orm.coldstart` writes `first-row` to its output; `orm.bykey` reads hits and misses through a `MeterListener` on `darkraise.data.query.cache_*` and fails on a miss in a timed pass (R19).
2. Register them in `BenchCommand`; drop the seven `managed` keys.
3. On the dev host (A33): `python3 tools/data/servers.py up --project darkraise-bench --out <scratch>/servers.json`, publish `darkraise-bench` with NativeAOT under the memory cap, run `tools/benchmarks/run.py --rows 'data.postgres.orm.*' --servers <scratch>/servers.json`, confirm every row completes on both sides with checksums equal to the dataset's, show the owner the report's ratios (no gate), then `down` with the same flags.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `BenchRowsTests`, and the `run.py` command above.
Expected: PASS; every orm row reports both sides.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks
git commit -m "feat(bench): add the Darkraise side of the orm rows"
```

### Task 24: CI counts and the epic's full run

**Files:**
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml`

**Interfaces:**
- Consumes: the behaviour rows of Tasks 1, 18–20 and 22.

**Items:** 3
**Depends on:** Task 23
**Evaluation:** files 0 - spec 2 - coupling 0 - risk 1 = 3

- [ ] **Step 1: No new test, because the CI steps themselves fail when `--minimum-expected-tests` exceeds what runs, and the counts are read from a local run of both hosts.**

- [ ] **Step 2: Run the hosts to count**

Run: with the servers up, `DARKRAISE_DATA_SERVERS=<file> systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --filter-trait "Category=Database"` (after a Release build under the memory cap) and the NativeAOT app against the same file; record both totals and the no-server native total.
Expected: the two server totals equal.

- [ ] **Step 3: Implement**

1. Raise `--minimum-expected-tests` of `Data tests` and `Data tests (NativeAOT)` in `portable-tests.yml` (and `publish.yml` if it carries the steps) to the server total, and the Windows no-server step in `ci.yml` to the no-server native total.

- [ ] **Step 4: Run the Integration check**

Run: the Integration check; `tools/warnings.sh core` (no new warning); `python3 tools/data/servers.py down`.
Expected: PASS. The pool CI run of the pushed branch (A36) happens at finishing, by the owner's rule of 2026-11-29.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows
git commit -m "ci(data): raise the data test counts"
```
