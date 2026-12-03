# Data basic LINQ queries and the PostgreSQL dialect — design

**Written 2026-12-03.** Data programme epic 13 (`docs/dforge/registers/2026-11-28-data-programme.md` row 13; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R24, R25, R26), inside the architecture of
`docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.1, §3.5, §3.6, §3.14, §3.15 row 13) and on the context
of `docs/dforge/specs/2026-12-02-data-context-saving-design.md` (§3.8, §3.12). darkraise-framework at `f11061a61`,
branch `feat/data-linq-queries` in `../darkraise-framework-ef`. Requirement register:
`docs/dforge/registers/2026-12-03-data-linq-queries.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-03).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29: every data epic takes the full flow).
2. **Operator order.** Asked: every order of R24's operators, wrapping the query so far as a derived table where an
   operator follows `Skip`, `Take` or `Distinct` (EF Core's behaviour), or only orders that fit one flat `SELECT`.
   Answer: **"Any order, wrap (Recommended)"** (§3.5). Subqueries inside predicates stay in epic 17.
3. **What a final `Select` may contain.** Asked: every member must translate to SQL, else `NotSupportedException`; or,
   as EF Core, the outermost `Select` may hold code run on each row after the query. Answer: **"SQL only, else throw
   (Recommended)"** (§3.7). R24 stands unamended: nothing is evaluated on the client.
4. **Async terminal operators.** Asked: R24's list plus `ToArrayAsync`, R24's list only, or EF Core's full set.
   Answer: **"R24's list + ToArrayAsync (Recommended)"**, each with its predicate or selector overloads (§3.1). The
   porting guide (epic 15) lists the rest as unsupported.
5. **Null semantics.** Asked: C# semantics, where the SQL adds `IS NULL` terms so results match LINQ to Objects (EF
   Core's default), or SQL's three-valued logic (EF Core's `UseRelationalNulls`). Answer: **"C# semantics
   (Recommended)"** (§3.6).
6. **How the translator is built.** Asked: LINQ into an internal SQL tree, rewritten (wrapping, null terms) and then
   written as text by the dialect, as architecture §3.6 planned; LINQ straight to text; or only the shapes the
   benchmark rows use. Answer: **"SQL tree, then text (Recommended)"** (§3.2, §3.5).

Proposed by the author, each recorded where the design states it:

7. **Constants become parameters too** (§3.4). EF Core writes a constant of the lambda (`c.Age > 18`) into the SQL
   text; here every value from the query tree is a parameter, as R5 and architecture §3.6 require, so `> 18` and
   `> 21` share one cached text. The only literals in generated SQL are the module's own: `0`, `1`, `2` and `''`
   (§3.10).
8. **The cache keeps no value and no context** (§3.4). A cached shape stores a copy of the tree with every value
   replaced by its slot, so a captured object, a captured value or a context is never kept alive by the process-wide
   cache.
9. **Widening conversions only** (§3.6). A conversion C# inserts to widen a numeric operand (`int` to `long`, `int`
   to `double`) translates to a cast; an explicit narrowing conversion (`(int)c.Price`) is not translated, because
   PostgreSQL rounds where C# truncates.
10. **Five forms beyond R24's list** (§3.6): string concatenation (`+` on two strings), `??`, the conditional operator
    `?:`, `string.IsNullOrEmpty` and `Equals` between two values of one type. Decision 3 leaves a projection no other
    way to express a fallback or a joined name; each is one SQL node.
11. **Ordering comparisons on an enum stored as text are refused** (§3.6): `<`, `<=`, `>` and `>=` between such a
    column and a value throw `NotSupportedException`, because C# compares the numbers and the column holds names.
    `OrderBy` on such a column orders by the stored text, as EF Core does, and the README says so.
12. **A stream is retried only until it hands out its first row** (§3.9). EF Core instead buffers every row before
    returning the first when retries are on; here a buffered terminal operator is retried like `FindAsync`, and a
    stream keeps streaming.
13. **The SQL cache's counters are public `System.Diagnostics.Metrics` instruments** on the module's existing meter
    name `Darkraise.Data` (§3.4), as the pool's are and as EF Core 9 exposes its compiled-query cache hits and
    misses.
14. **Two projection forms carry a method-level IL2026 suppression in the behaviour suite** (§3.11): one
    anonymous-type projection and one property-initializer projection. Data AOT test app register row 9 asked for
    the anonymous one; the initializer form raises the same warning and needs a server test too (R26), and every
    server test runs in the NativeAOT app.
15. **The query provider, the queryable and the executor live in `Darkraise.Data`**, translation and shaping in
    `Darkraise.Data.Query` (§3.2): execution needs the context's connection, retries and log, which are in
    `Darkraise.Data`, and `Query` may not reference it (architecture §3.1).

Early CI: none

Finish: merge

Worktree: in-place

The `Early CI:` line records the recommended answer; the spec review asks the owner and replaces it. The `Finish:` line follows the owner's rule of
2026-11-29: a green data branch is merged into local `master` in the primary checkout and never pushed. The
`Worktree:` line follows the owner's rule of the same day: data work happens only in `../darkraise-framework-ef`,
where this branch is already checked out.

## 1. Goal

LINQ over a context's sets: a query composed with `System.Linq.Queryable`, executed by an asynchronous terminal
operator, becomes one parameterized PostgreSQL statement whose rows come back as tracked entities, untracked entities
or projections; a repeated query skips translation; and a query the module cannot translate fails before any I/O.

## 2. Scope

In:

- R24's operators and terminal operators, the five forms of decision 10, `AsNoTracking`, `ToArrayAsync` (decision 4),
  derived-table wrapping (decision 2) and C# null semantics (decision 5).
- The two-level SQL cache beside the model, its counters and its bound (R25, architecture §3.6 and §3.14).
- The SQL tree in `Darkraise.Data.Sql` and its PostgreSQL text, with the cast rules of architecture §3.15 row 13
  applied to queries (R26).
- Streaming with `AsAsyncEnumerable` under the context's connection hold, and the fix of context saving register
  row 18 (§3.9).
- Golden SQL tests, execution tests in the behaviour suite, the machine check of data gates register row 9, the
  NativeAOT projection cases of data AOT test app register row 9, and the Darkraise side of the seven
  `data.postgres.orm.*` benchmark rows (data benchmark rows register row 9).
- The README's query section and the guard updates.

Out: joins, `Include` and navigations (epic 16); `GroupBy`, set operations and subqueries in predicates (epic 17);
`ExecuteUpdateAsync`/`ExecuteDeleteAsync` (epic 18); raw SQL (epic 14); the porting guide itself and recording the
benchmark baselines (epic 15); compiled queries and `ToQueryString` (candidate rows); date and time members
(`.Year`, `.Date`, `AddDays`), `string.Compare`, `Substring`, `Replace`, `IndexOf`, `TrimStart`, `TrimEnd` and any
other method not listed in §3.6 (candidate rows, added when a consumer needs one).

## 3. Design

### 3.1 The public surface

- `DbSet<TEntity>` implements `IQueryable<TEntity>` (and so `IEnumerable<TEntity>`). Its `Expression` is a query root
  (§3.3) and its `Provider` the context's query provider. It does not implement `IAsyncEnumerable<TEntity>`
  (architecture §3.6).
- `Darkraise.Data.DataQueryableExtensions` (public, static, `[Experimental("DRDATA001")]`), named after EF Core's
  `EntityFrameworkQueryableExtensions` and with EF Core's method names and parameter order, each method ending with
  `CancellationToken cancellationToken = default`:
  - `AsNoTracking()`;
  - `ToListAsync`, `ToArrayAsync`, `AsAsyncEnumerable()`;
  - `FirstAsync`, `FirstOrDefaultAsync`, `SingleAsync`, `SingleOrDefaultAsync`, `AnyAsync`, `CountAsync`,
    `LongCountAsync`, each with and without a predicate; `AllAsync` with a predicate;
  - `SumAsync` and `AverageAsync` for `int`, `long`, `float`, `double`, `decimal` and their nullable forms, each with
    and without a selector;
  - `MinAsync` and `MaxAsync`, without a selector (generic over the element type) and with one (generic over the
    result type).
- A predicate or selector overload is the plain operator after a `Queryable.Where` or `Queryable.Select` the
  extension applies itself, so it caches and translates as the composed form does.
- Synchronous execution throws `NotSupportedException` naming the asynchronous method (architecture decision 4):
  enumerating a query (`foreach`, `ToList()`) names `ToListAsync` or `AsAsyncEnumerable`, and
  `IQueryProvider.Execute` (`First()`, `Count()`, …) names the operator with `Async` appended.
- An extension method applied to a queryable that is not a query of a context of this module throws
  `InvalidOperationException` saying so, before anything else.

### 3.2 Layers and types

| Namespace | New types (internal unless stated) |
|---|---|
| `Darkraise.Data` | `DataQueryableExtensions` (public); `ContextQueryProvider` (`IQueryProvider`, holds the context, roots `decimal`'s operators with `[DynamicDependency(PublicMethods, typeof(decimal))]` on its constructor, architecture §3.5); `ContextQueryable<T>` (`IOrderedQueryable<T>`); `QueryExecutor` (runs a compiled query on the context: detector, hold, connection, retries, log) |
| `Darkraise.Data.Query` | `QueryRootExpression` (the root node); `ShapeKey` and its comparer; `ParameterEvaluator` (G2's one compiling type); `QueryTranslator`; `NullSemantics` (the rewrite of §3.6); `QueryCache` with `QueryShape` and `QueryText`; `QueryMetrics`; the shapers (`EntityShaper<T>`, `ScalarShaper<T>`, `ProjectionShaper<T>`) |
| `Darkraise.Data.Sql` | the SQL tree: `SqlExpression` and its nodes (column, parameter, literal, binary, unary, function, `LIKE`, `= ANY`, `CASE`, `COALESCE`, `EXISTS`, cast), `SelectExpression` with its sources (table, derived table), orderings, limit, offset and `DISTINCT`; `SqlDialect.Generate(SelectExpression)` |
| `Darkraise.Data.Providers.Postgres` | `PostgresSqlDialect` gains the function, `LIKE`, paging and cast forms of §3.10 |

The layer table of architecture §3.1 is unchanged: `Query` references `Metadata`, `Sql`, `Drivers` and
`ChangeTracking`; `Darkraise.Data` references `Query` (decision 15). The model table's entry (`BuiltModel`) gains the
`QueryCache` beside the `StatementCache`; the model does not refer to it (architecture §3.14).

### 3.3 The query root and composition

- `DbSet<T>.Expression` is a `QueryRootExpression`: a node of type `ExpressionType.Extension` whose `Type` is
  `IQueryable<T>`, holding the entity's CLR type and nothing else. It is not reducible. The context is reached only
  through the provider, never through the tree, so a cached tree cannot keep a context alive.
- `ContextQueryProvider.CreateQuery<TElement>(Expression)` returns a `ContextQueryable<TElement>` over the same
  provider; `System.Linq.Queryable` calls it generically, so no type is constructed at run time (R2). The non-generic
  `CreateQuery(Expression)` throws `NotSupportedException`: it would need `MakeGenericType`.
- `AsNoTracking()` is a method call node in the tree, recognised by the translator and recorded in the shape key; it
  applies to the whole query wherever it appears, as in EF Core.
- An extension method builds its terminal call as a `TerminalOperator` value (an internal enum: `ToList`, `First`,
  `FirstOrDefault`, …, `Sum`, `Average`, `Min`, `Max`, `Stream`) passed beside the source tree, not as a
  `MethodCallExpression`: nothing then needs a `MethodInfo` instantiated at run time.

### 3.4 One execution: shape, parameters, SQL text

1. **Shape lookup.** One walk of the tree computes a hash over node kinds, methods, members, types and the terminal
   operator, and collects the tree's values in walk order: each `ConstantExpression`'s value, a captured closure
   object included. The hash finds candidate shapes in the model's `QueryCache`; a hit requires structural equality
   between the tree and the shape's stored key, compared node by node with every value position matched by type
   only. The stored key is a copy of the first tree seen with every value replaced by a typed slot (decision 8).
2. **Parameter values.** The shape holds one parameter plan per slot. A captured variable
   (`value(closure).field`) is read with `FieldInfo.GetValue`. Any other value expression that references no lambda
   parameter of the query (`request.CustomerId`, `DateTime.UtcNow`, `ids` behind `ReadOnlySpan<T>.op_Implicit`) is
   compiled once, when the shape is first built, by `ParameterEvaluator` into a delegate over the collected values,
   and invoked on each execution; under NativeAOT it runs in the expression interpreter (architecture §3.6). A
   `ReadOnlySpan<T>.op_Implicit` call is evaluated through its array operand, never as a span. A value plan may
   transform its value: the escaped `LIKE` pattern (§3.6), the clamp of a negative `Skip` or `Take` count to 0 (as
   LINQ to Objects treats it), an enum's underlying integer or member name.
3. **SQL text.** The values' null pattern (one bit per nullable slot, and one per collection slot that holds a null
   element) selects one `QueryText` within the shape: the SQL text, the order of its placeholders and the row shaper
   factory. A hit skips translation and generation (R25).
4. **Miss.** The tree is translated into a `SelectExpression` (§3.5), rewritten for null semantics with the null
   pattern known (§3.6), and generated as text by the provider's dialect (§3.10).
5. **Execution:** `QueryExecutor` writes the parameters, runs the command and shapes the rows (§3.7, §3.9).

Bounds and counters:

- The cache holds at most 1,024 SQL texts per model, the default of architecture §3.6, counting texts, not shapes.
  When an insertion passes the limit, the least recently used eighth of the texts is evicted in one sweep, judged by
  a use stamp each hit updates; under concurrent use the order is approximate. A shape left with no text is removed
  with its last text; a shape carries a removed mark, and a text added to a shape marked removed meanwhile is
  re-added through a fresh lookup, so no text is held by a shape the table no longer lists.
- Concurrent first executions of one shape may each translate; one result is kept, and each execution uses a correct
  text either way.
- `QueryMetrics` publishes three counters on a `Meter` named `Darkraise.Data` (decision 13):
  `darkraise.data.query.cache_hits` (a text found), `darkraise.data.query.cache_misses` (a text translated) and
  `darkraise.data.query.cache_evictions`, each tagged `db.context.type` with the context type's name. They are
  observable counters over the three counts the cache keeps, the one source the tests and the `orm.bykey` runner
  read directly.

### 3.5 Translation: the SQL tree and the operator order

The translator walks the operator chain from the root outwards, keeping one `SelectExpression`: its source (the
entity's table under the alias `"t0"`, or a derived table), the predicate, the orderings, limit, offset, `DISTINCT`,
and a projection that maps each LINQ member (`x.Total` after `Select(c => new { Total = … })`) to a SQL expression,
so a later `Where` or `OrderBy` on a projected member translates to that expression.

| Operator | Applied to the current select | Wraps first (decision 2) when the select has |
|---|---|---|
| `Where` | `AND` into the predicate | a limit, an offset or `DISTINCT` |
| `OrderBy`, `OrderByDescending` | replaces the orderings | a limit, an offset or `DISTINCT` |
| `ThenBy`, `ThenByDescending` | appends an ordering | (follows an `OrderBy`, which already wrapped) |
| `Skip` | sets the offset | a limit or an offset |
| `Take` | sets the limit | a limit |
| `Distinct` | sets `DISTINCT`; orderings before it are dropped, as in EF Core | a limit or an offset |
| `Select` | replaces the projection | `DISTINCT` |
| a terminal: `First…` `Single…` | sets the limit to the literal 1 or 2 | a limit |
| a terminal: `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average`, `Any`, `All` | aggregates or tests the select | a limit, an offset or `DISTINCT` |

Wrapping makes the current select a derived table, `FROM (SELECT …) AS "t1"`, whose columns are the inner
projection's under module aliases `"c0"`, `"c1"`, … in projection order. A derived table passes each column through
with its original store type: the select-list casts of §3.10 apply only to the outermost select, and a parameter
inside or outside a derived table is cast against the store type of the model column it is compared with. The
translator records the ordinal of every column of the outermost projection, and every shaper, entity shapers
included, reads by those ordinals, never by name. When the inner select has
a limit or an offset, its orderings stay inside it and are repeated on the outer select, so the result keeps LINQ's
order. Any other `Queryable` method (`GroupBy`, `Join`, `SelectMany`, `Union`, `Last`, `ElementAt`, `Reverse`,
`OfType`, `Cast`, `DefaultIfEmpty`, …) throws `NotSupportedException` naming it (§3.8).

A query reaches one table: a `QueryRootExpression` or a queryable anywhere inside a lambda (a second set, a captured
`IQueryable`) throws `NotSupportedException` saying subqueries arrive with epic 17.

### 3.6 Expressions

What a lambda of `Where`, `OrderBy…`, `Select`, a predicate or a selector may contain; anything else throws
`NotSupportedException` naming the subexpression (§3.8).

- **Members:** a mapped property of the entity (a column), a member of a projection made earlier in the chain,
  `Nullable<T>.HasValue` and `.Value`, `string.Length`.
- **Values:** constants and any subtree that references no lambda parameter become parameters (§3.4, decision 7).
- **Comparison:** `==`, `!=`, `<`, `<=`, `>`, `>=` between two operands of one scalar kind, `Equals` between two values
  of one type, and `string.Equals(string, string)` (decision 10). `==` between `byte[]` operands is refused (C#
  compares references); `== null` and `!= null` on a `byte[]` are null checks.
- **Logic:** `&&`, `||`, `!`, a `bool` column or parameter as a predicate.
- **Null checks:** `== null`, `!= null`, `.HasValue`, `string.IsNullOrEmpty` (decision 10), `??` as `COALESCE`, `?:`
  as `CASE WHEN … THEN … ELSE … END` (decision 10).
- **Arithmetic:** `+`, `-`, `*`, `/`, `%` and unary `-` on numeric kinds, and the widening conversions C# inserts
  (decision 9); `+` on two strings as concatenation, each nullable operand wrapped in `COALESCE(x, '')` because C#
  concatenates null as empty.
- **Strings:** `Contains(string)`, `StartsWith(string)`, `EndsWith(string)`, `Length`, `ToLower()`, `ToUpper()`,
  `Trim()`. Overloads taking a `char`, a `StringComparison` or a `CultureInfo` are refused.
- **Collections:** `Contains(x)` where the collection is a value: `Enumerable.Contains`, an instance `Contains` of
  `List<T>`, `HashSet<T>` or another `ICollection<T>`, and `MemoryExtensions.Contains` over
  `ReadOnlySpan<T>.op_Implicit(array)`, which C# 14 emits for `array.Contains(x)` (Riskiest assumption). The
  collection travels as one array parameter (§3.10).
- **Enums:** C# compares an enum through a conversion to its underlying type (`Convert(c.Status, Int32) == 1`). The
  translator strips that conversion when one side is an enum column: the other side is written as the underlying
  integer for an integer column and as the member name for a text column. A value with no member name, written to a
  text column, throws `InvalidOperationException` before any I/O, naming the property as saving does (its value
  quoted only under sensitive data logging, context saving register row 13). Ordering comparisons on a text enum are
  refused (decision 11).

**Parameter types.** A parameter compared with, combined with or tested against a column takes that column's store
type, kind and enum conversion; a collection parameter takes its element's from the column of `x`. Any other
parameter takes its CLR type's kind and that kind's default store type. The dialect's cast rules (§3.10) read that
store type. A `DateTime` parameter whose column is `timestamp with time zone` must have `Kind` `Utc`, and one whose
column is `timestamp without time zone` must not have `Kind` `Utc`; otherwise the execution throws
`ArgumentException` naming the column and the required `Kind` before any I/O (architecture §3.15 row 13, as saving
does).

**Null semantics (decision 5).** Results equal LINQ to Objects':

- A comparison with a parameter whose value is null is written `IS NULL` or `IS NOT NULL` (the null pattern of §3.4
  picks the text).
- `a == b` where both may be NULL is written `(a = b OR (a IS NULL AND b IS NULL))`; `a != b` where either may be NULL
  is written `(a <> b OR a IS NULL OR b IS NULL)` with the terms for an operand that cannot be NULL left out, and
  `(a IS NULL AND b IS NULL)` added as `AND NOT` where both may be NULL. Comparisons come before `IS NULL` terms
  (architecture §3.15 row 13).
- Every predicate the translator writes is two-valued where its result is negated or used as a value: under `!`,
  in `All` (`NOT EXISTS (… WHERE NOT (p))`), in `?:` and in a projected `bool`, an operand that may be NULL gets the
  terms that turn unknown into C#'s `false`. A nullable column is "may be NULL" by the model's nullability; a
  parameter by the null pattern.
- `Contains` is two-valued: null elements are removed from the array and, when there were any, the text adds
  `OR x IS NULL`; a NULL `x` with no null element is false, not unknown.
- An ordering comparison (`<`) with a NULL operand is false, as C#'s lifted comparison is.

Differences from LINQ to Objects that remain, each stated in the README: arithmetic overflow and division by zero
raise the server's error (SQLSTATE 22003, 22012) where C# would wrap or throw `DivideByZeroException`; `Length`
counts characters where C# counts UTF-16 code units; `ToLower`/`ToUpper` follow the database's collation, not the
current culture; `StartsWith` and `EndsWith` compare ordinally where C# compares by the current culture; a null
argument to `Contains`, `StartsWith` or `EndsWith` matches no row where C# throws; `OrderBy` of strings follows the
database's collation; ordering of a text enum follows the text (decision 11); and, because every constant is a
parameter (decision 7), a statement the driver prepares may get PostgreSQL's generic plan after five executions,
which cannot use a partial index whose predicate names a constant (`WHERE NOT "IsDeleted"`) and estimates
`LIMIT $n` without its value; `plan_cache_mode = force_custom_plan` on the server or the role restores per-value
plans.

### 3.7 Projections, shaping and tracking

Every member of a projection translates to SQL, or the query throws `NotSupportedException` naming it (decision 3).
The shaper reads each row of the result:

| Result | Shaper |
|---|---|
| The entity (no `Select`, or `Select(c => c)`) | the entity materializer of epic 11 (`EntityMaterializer<T>`), given the ordinals the translator recorded through a new factory beside `For(type, reader)`, which finds them by name |
| A scalar of an R19 type or its nullable form, enums included | a typed getter per kind into `TResult`: no boxing |
| An initializer projection (`new Dto { A = c.A }`) at the top level | `ConstructorInvoker` and typed setters `Action<TResult, TProperty>`, created once per text with `MethodInfo.CreateDelegate` (programme spec §12) |
| A constructor projection (record, anonymous type, `new Dto(c.A)`) | `ConstructorInvoker` with boxed arguments (architecture §3.6) |
| A projection nested in another, or an entity inside a projection | the nested projection by constructor invoker, a nested initializer's setters through `MethodInvoker` with boxed arguments; an entity by its materializer, tracked as below |

Projection code uses only the members the tree references (architecture §3.5): the constructor and each
initializer's setter. A projected type is never created with `Activator`.

**NULL into a non-nullable target.** SQL yields NULL where C# would throw: `.Value` of a NULL, `.Length` or a string
method of a NULL string, a `?:` branch over them. Every shaper checks the column for NULL before it reads a value
whose target (a scalar `TResult`, a constructor argument, an initializer property) cannot hold null, and throws
`InvalidOperationException` naming the projection member and its source expression ("`Dto.Discount` from
`c.Discount.Value`: the column holds NULL and the target cannot"), as the entity materializer does for an entity
(`EntityMaterializer.cs`, `CheckNull`). No shaper returns `default` for a NULL.

**Initializer setters by property type.** A non-nullable enum property's setter binds as
`Action<TResult, TUnderlying>` over its underlying integer type, as epic 11's binders do; a nullable enum property,
whose delegate the runtime refuses (programme spec §12, Enums), is set through `MethodInvoker` with a boxed argument;
every other R19 type binds typed.

**Tracking.** By default every entity a query returns, at the top level or inside a projection, is tracked: for each
row the shaper reads the key first; when an instance with that key is tracked, the row returns it unchanged, whatever
its state, without reading the other columns into it (EF Core's identity resolution); otherwise it materializes the
row and tracks it as `Unchanged`. Under `AsNoTracking()` every row is a new untracked instance and the identity map is
neither read nor written. Tracking happens as rows arrive, so the entities of a failed query read before the failure
stay tracked, as with EF Core.

### 3.8 Terminal operators and failures

- `ToListAsync`, `ToArrayAsync`: every row, in order.
- `FirstAsync`, `FirstOrDefaultAsync`: `LIMIT 1`; `SingleAsync`, `SingleOrDefaultAsync`: `LIMIT 2`. An empty result
  throws `InvalidOperationException` ("Sequence contains no elements") for `First` and `Single`; a second row throws
  it ("Sequence contains more than one element") for both `Single` forms; the `OrDefault` forms return `default`.
- `AnyAsync`: `SELECT EXISTS (SELECT 1 FROM …)`; `AllAsync`: `SELECT NOT EXISTS (SELECT 1 FROM … WHERE NOT (p))` with
  `p` two-valued.
- `CountAsync`: `SELECT COUNT(*)` read as a 64-bit integer and converted to `int` with overflow checked, throwing
  `OverflowException` as LINQ does; `LongCountAsync` reads it as is.
- `SumAsync`: `COALESCE(SUM(x), 0)` cast to the result kind's written type, so an empty or all-NULL set sums to 0.
- `MinAsync`, `MaxAsync`, `AverageAsync`: the aggregate cast to the result kind's written type (`AVG` of an integer
  as `double precision`, of a `float` as `real`). An empty set throws `InvalidOperationException` ("Sequence contains
  no elements") for a non-nullable result and returns null for a nullable one. `MinAsync`/`MaxAsync` accept a
  numeric, `string`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset` or `TimeSpan` selector.

Failures, before any I/O and before a connection is rented:

- an untranslatable expression or operator: `NotSupportedException` whose message names the subexpression (its
  `ToString()`, which prints a captured variable as `value(…).name` and never its value) and the reason;
- an entity type not in the model: the existing `InvalidOperationException` of `DbSet<T>.GetEntityType`;
- a `DateTime` of the wrong `Kind` (§3.6): `ArgumentException`; an enum value with no member name for a text column:
  `InvalidOperationException`;
- a disposed context: `ObjectDisposedException`; a token already cancelled: `OperationCanceledException`.

During and after I/O the error model of architecture §3.8 applies: failures are `DatabaseException`s, classified and
wrapped as §3.9 says; cancellation is `OperationCanceledException`, never wrapped.

### 3.9 Execution on the context: concurrency, streaming, transactions, retries

- **Detector.** A buffered terminal operator enters the concurrency detector for its whole execution, as `FindAsync`
  does (context saving §3.8). A stream enters it for each `MoveNextAsync` and for its disposal.
- **Connection.** A buffered operator rents the context's connection and returns it when it ends, as `FindAsync`
  does; inside a user transaction it runs on the transaction's connection, and so sees the transaction's own
  uncommitted rows.
- **Stream.** `AsAsyncEnumerable()` returns an `IAsyncEnumerable<T>` whose enumerator, on its first `MoveNextAsync`,
  takes the context's `ConnectionHold`, rents the connection and executes; each `MoveNextAsync` reads one row and
  shapes it. Reaching the end or disposing the enumerator disposes the reader, returns the connection and releases
  the hold; then, after the `MoveNextAsync` or disposal scope has left the detector, it calls the context's
  `LeaveAsync`, so a context disposed while the stream was open completes its deferred release (context saving
  register row 18) whether the stream ended or was disposed early. A context disposed while a stream holds the
  connection logs a Warning naming the stream's operator: its connection returns only when the stream ends or is
  disposed. While the hold is taken, every operation that needs I/O throws
  `InvalidOperationException` naming the stream (context saving §3.8); tracking members, a `FindAsync` answered from
  the identity map and a save with nothing to write keep working.
- **Failure classification.** A query writes nothing, so a `DatabaseException` it meets is classified as
  `FindAsync`'s is, through `SaveOutcome.Classify(SavePhase.Find, …)` (`SaveOutcome.cs`): a broken connection, or a
  server that ended the session (`FATAL` 57P01 to 57P03), is transient with a known outcome. When the classification
  changes either flag, the caller receives a `DatabaseConnectionException` or `DatabaseTimeoutException` carrying the
  new flags, its message naming the operator, with the driver's exception as its inner exception, exactly as
  `FindAsync` wraps it (`DbSet.cs`); otherwise the driver's exception is rethrown unchanged.
- **Retries.** With `EnableRetryOnFailure`, a buffered terminal operator outside a user transaction and outside a
  strategy delegate runs through `RetryingExecutionStrategy.RetryOperationAsync` and is retried when the classified
  failure is transient and its outcome known, as `FindAsync` is. A stream is retried only while opening: a failure
  before it hands out its first row is retried, a failure after it propagates, classified the same way
  (decision 12).
- **Cancellation.** A buffered operator takes its token as its last parameter; a stream takes the token of
  `GetAsyncEnumerator` (`WithCancellation`). Cancellation surfaces as `OperationCanceledException` and returns the
  connection.
- **Logging.** The command goes through the context's wrapped connection, so its SQL is logged at `Information` and
  its parameter values only under sensitive data logging, as saving's are (context saving §3.10). A
  `DatabaseException` raised while rows are read, after the command was logged as executed, is logged once at
  `Error` through `ContextLog.FailedOnce`, as `FindAsync` does, by the buffered executor and by the stream. A limit or
  offset written without an ordering logs a Warning naming the operator once per cached text, as EF Core's
  `RowLimitingOperationWithoutOrderByWarning` does.

### 3.10 The PostgreSQL dialect

`SqlDialect.Generate(SelectExpression)` writes the SQL tree; `PostgresSqlDialect` supplies:

- identifiers and aliases in double quotes (`Quote`), aliases `"t0"`, `"t1"`, … generated by the module;
- placeholders `$1`, `$2`, … numbered in order of first appearance in the text. A placeholder is one use of a slot
  with one value transform (§3.4) and one store type (§3.6): two uses share a placeholder only when all three are
  equal, so in `c.Name == s || c.Name.StartsWith(s)` the raw `s` and its escaped pattern are `$1` and `$2`, and a value
  compared with an integer enum column and with a text enum column travels as two parameters;
- paging `LIMIT $n OFFSET $m` (`OFFSET` alone after `Skip` without `Take`);
- `Contains(string)` as `strpos(x, y) > 0`; `StartsWith`/`EndsWith` with a parameter argument as `x LIKE $n`, the
  parameter's `%`, `_` and `\` escaped with `\` (PostgreSQL's default `LIKE` escape) and `%` appended or prepended on
  the client; with a column argument as `starts_with(x, y)` and `right(x, length(y)) = y`; `Length` as `length(x)`;
  `ToLower`/`ToUpper` as `lower(x)`/`upper(x)`; `Trim()` as `btrim(x, $n)`, where `$n` is a parameter the module
  adds holding every character `char.IsWhiteSpace` accepts, so the trimmed set is C#'s;
- `collection.Contains(x)` as `x = ANY($n)`, the array cast `$n::<type>[]` when its element store type differs from
  the kind's written type;
- the casts of architecture §3.15 row 13, reusing `ParameterCast` and `SelectColumn`: a parameter whose store type
  (§3.6) is not its kind's written type is cast `$n::<unsized type>`; a `DateTime` parameter never is; a selected
  column whose store type its kind's codec does not read is cast to the kind's written type and aliased to its own
  name; an aggregate is cast to its result kind's written type (§3.8);
- the only literals: `0` (`COALESCE` of a sum), `1` (`LIMIT 1`, `SELECT 1`), `2` (`LIMIT 2`) and `''` (the empty
  string of concatenation and `IsNullOrEmpty`), plus the keywords `TRUE`, `FALSE` and `NULL` (decision 7).

### 3.11 Tests

- **Golden SQL** (`tests/Darkraise.Tests/Data/Query/`, no server): for every operator of §3.5, every form of §3.6
  and every terminal of §3.8, a test translates a query against a context whose source never connects and asserts
  the PostgreSQL text and its parameter order exactly; the wrapping cases of §3.5 and the null-semantics cases of
  §3.6 each have their own golden text, with the null pattern's variants (R26).
- **Execution on the server** (`tests/Darkraise.Data.Testing/Behaviour/Postgres/Querying*.cs`, in the behaviour suite,
  so the xUnit host and the NativeAOT app both run them): per operator group, a test seeds rows in its own schema
  (`SchemaScope`) and compares the query's result with the same operators applied to the seeded rows by LINQ to
  Objects (`Enumerable` over delegates, never `AsQueryable`, whose `EnumerableQuery` warns under NativeAOT). Every
  seeded row has a unique key; a query whose order is not total (no `OrderBy`, or ties) is compared as a multiset,
  and an unordered `First` or `Take` is checked only for count and membership; a test that checks order orders by a
  unique key last. Rows
  include NULLs in every nullable column, the strings `%`, `_`, `\`, tabs, newlines and U+3000, an enum stored as
  integer and one stored as text, and `decimal` values (R26).
- **Gate check** (data gates register row 9): over every golden case, each value of the query is replaced by a
  sentinel no SQL could contain, and the test asserts that no sentinel appears in the text, that every literal in the
  text is one of §3.10's, and that every identifier is a dialect-quoted model table or column or a module alias (`"t<n>"`, `"c<n>"`).
- **Projections under NativeAOT** (decision 14): constructor and record projections throughout the behaviour suite,
  plus one anonymous-type and one initializer projection test, each in its own method carrying
  `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = …)]`; the data test app's project guard keeps
  suppressions at method level, and its publish stays warning-free.
- **Without a server:** the cache (shapes, texts, counters, bound, eviction, no retained values), the shapers and
  their allocations, tracking and identity resolution, the stream and its hold, retries and cancellation run against
  the scripted test reader and source the earlier epics built (`TestRowReader`, the recording parameter writer).
- **Benchmarks** (data benchmark rows register row 9): `tests/Darkraise.Benchmarks/Rows/PostgresOrmRows.cs` registers
  runners for `orm.coldstart`, `orm.bykey`, `orm.list`, `orm.list-tracked`, `orm.page`, `orm.projection` and
  `orm.insert` with the queries of the benchmark rows spec §3.1, and `rows.json` drops their `"managed": "pending"`.
  The `orm.bykey` runner reads the cache's internal counts and fails the row when a timed pass records a cache miss:
  the benchmark row that shows R25. Recording the baselines stays with epic 15 (R28).

### 3.12 README, guards and handed-on rows

- `src/Darkraise/Data/README.md` gains a `## Queries` section: the operators and forms, the terminal operators,
  tracking and `AsNoTracking`, streaming and its hold, the differences of §3.6, the cache and its counters, and a
  sample checked by a test, as `ReadmeSaving.cs` checks saving's.
- Guards: G2 still names only `ParameterEvaluator`. G3's list gains the shapers that call `ConstructorInvoker.Invoke`
  and `MethodInvoker.Invoke`, each with its reason, and G3's member list gains `ConstructorInvoker.Invoke`; its fixture moves from architecture A3's near-neighbour
  list (not reported) to G3's reported fixtures, and the architecture spec gets a note saying so. G4's list
  stays empty. G5 checks the new types against the unchanged layer table.
- Rows for the porting guide (epic 15), added to the programme register's row 15 note: the terminal operators not
  offered (decision 4), synchronous execution, constants as parameters and their effect on generic plans (decision 7), narrowing conversions
  (decision 9), text enum ordering (decision 11), streams under retries (decision 12), and the differences of §3.6.

### 3.13 Delivery

One plan on `feat/data-linq-queries`, executed inline. Builds and filtered tests run on the dev host under the memory
cap, with the database containers of `tools/data/servers.py` for the behaviour suite; the benchmark rows are run once
on the dev host against those servers. CI runs once, on the branch pushed at the end of the epic; the branch is
merged into local `master` once that run is green (Finish).

## Acceptance

A1. [test, high] For every operator of §3.5, every form of §3.6 and every terminal operator of §3.8, a golden test asserts the exact PostgreSQL text and parameter order, including each null-pattern variant and each wrapping case.
A2. [test, high] For every operator group, a behaviour-suite test on PostgreSQL returns exactly the rows (and order, where the query orders) that the same operators give over the seeded rows in LINQ to Objects; the suite passes in both the xUnit host and the NativeAOT data test app.
A3. [test, high] Comparisons between two nullable columns (`==`, `!=`), comparisons with a null parameter, `!` over a comparison with a nullable column, `AllAsync` over rows with NULLs, `?:` with a nullable test and `!list.Contains(x)` with a null element and a NULL `x` all return the rows LINQ to Objects returns.
A4. [test, neg, high] A query whose predicate or projection calls a method the module does not translate, uses `GroupBy`, `Join` or `Last`, reaches a second set, or calls `string.Contains(string, StringComparison)` throws `NotSupportedException` naming the subexpression, and the test source records that no connection was opened.
A5. [test, neg, high] Over every golden case with each query value replaced by a sentinel, no sentinel appears in the SQL text, every literal in it is `0`, `1`, `2` or `''` (the keywords `TRUE`, `FALSE` and `NULL` aside), and every identifier is a quoted model table or column or a module alias (`"t<n>"`, `"c<n>"`).
A6. [test, high] Two executions of one query with different captured values translate once (one miss, then a hit, by the cache's counts); the same query with a captured value that is null adds one text (one more miss) and then hits; queries `c.A == x` and `c.B == x`, tracked and untracked forms, and the same chain with different operators produce different texts.
A7. [test, high] After more than 1,024 distinct texts have been executed against one model, the cache holds at most 1,024 texts and no shape without a text, and a text hit just before the overflow is still a hit afterwards.
A8. [test, neg, high] After a query that captured an object has run and every reference to the object and the context has been dropped, both are collected by a full garbage collection while the query's shape is still cached.
A9. [test, high] A tracking query returns its entities tracked as `Unchanged`; a row whose key is already tracked returns the tracked instance with its in-memory values untouched, whatever its state; under `AsNoTracking()` each execution returns new instances whose entries are `Detached`.
A10. [test, high] `Select(c => c.Discount.Value)`, `Select(c => c.Nickname.Length)` and a constructor DTO with an `int` argument over a NULL row throw `InvalidOperationException` naming the member and its source expression. Projections to an entity, a scalar of each R19 type and its nullable form (enums stored as integer and as text, and a named nullable enum, included), an anonymous type, a record, a constructor DTO, an initializer DTO (one with a nullable enum property included), a nested anonymous type and an entity inside an anonymous type return the values LINQ to Objects returns, and the entity inside a projection is tracked.
A11. [test, high] Shaping 1,000 rows from the test reader allocates, beyond the entities or results and the returned list, under 1 KiB for an untracked entity query and for an `int` scalar projection.
A12. [test, high] `First`/`Single` on an empty result and both `Single` forms on two rows throw `InvalidOperationException` with LINQ's messages; the `OrDefault` forms return `default`; `SumAsync` of an empty set is 0; `MinAsync`, `MaxAsync` and `AverageAsync` of an empty set throw for a non-nullable result and return null for a nullable one; `AverageAsync` of `int` equals LINQ's `double`.
A13. [test, high] `Distinct().CountAsync()`, `OrderBy(c => c.Id).Take(n).Where(…)`, `OrderBy(…).Skip(n).CountAsync()`, `Select(…).Distinct().OrderBy(…)`, `OrderBy(c => c.Id).Take(a).Skip(b)`, `OrderBy(c => c.Id).Skip(a).Skip(b)` and `OrderBy(c => c.Id).Take(n).FirstAsync()` return what LINQ to Objects returns, and their golden texts hold a derived table.
A14. [test, high] A stream hands out its first row before the test reader is asked for the second; between rows `Add`, `Remove` and `Entry` work, while `SaveChangesAsync` with changes, a `FindAsync` that needs the server and another query throw `InvalidOperationException` naming the stream; after the stream ends or is disposed early, they work and the connection is back in the source.
A15. [test, neg, high] A query started while a `ToListAsync` of the same context is in progress throws `InvalidOperationException` naming the operation in progress, and the first query completes with its rows.
A16. [test, high] A context disposed while a stream is open logs a Warning naming the stream, and has its transaction ended and its connection returned when the stream is disposed early, and likewise when the stream is read to its end (context saving register row 18).
A17. [test, neg, high] `ToList()`, `First()`, `Count()` and `foreach` over a set throw `NotSupportedException` naming `ToListAsync` (or `AsAsyncEnumerable`), `FirstAsync` and `CountAsync`, and open no connection.
A18. [test, neg, high] `ToListAsync` on `new List<T>().AsQueryable()` throws `InvalidOperationException` saying the source is not a query of a Darkraise context.
A19. [test, medium] With `EnableRetryOnFailure`, a transient failure before `ToListAsync` reads its first row is retried and the call returns the rows, and so is a `DatabaseConnectionException` the driver raised with `IsTransient` false and `OutcomeUnknown` true; a transient failure after a stream handed out its first row propagates without a retry; an `OutcomeUnknown` failure and any failure inside a user transaction are never retried. Q: should a stream under a retrying strategy keep streaming and be retried only until its first row (decision 12), or buffer every row first, as EF Core does?
A20. [test, high] A token cancelled before execution throws `OperationCanceledException` with no I/O; one cancelled while rows are read throws `OperationCanceledException`, unwrapped, and the connection returns to the source.
A21. [test, high] Inside a user transaction, a query runs on the transaction's connection and returns a row the transaction inserted and has not committed.
A22. [test, high] `Take(10).Where(c => c.Mood == m)` over a column of a PostgreSQL enum type returns the right rows on the server, the derived table passing the column uncast. A parameter compared with a `citext`, `jsonb` or `numeric`-mapped `int` column is cast `$n::<type>` and the query returns the right rows on the server; a `DateTime` parameter is never cast; a `DateTime` with the wrong `Kind` for a `timestamptz` or `timestamp` column throws `ArgumentException` naming the column before any I/O; a selected `numeric`-mapped integer, a text enum in a non-`text` column and a `date`-mapped `DateTime` are cast in the select list.
A23. [test, high] `c.Name == s || c.Name.StartsWith(s)` sends `s` as two parameters, raw and as an escaped pattern, and returns the rows LINQ to Objects returns. On the server, `Contains`, `StartsWith` and `EndsWith` with arguments holding `%`, `_` and `\` match them literally, and `Length`, `ToLower`, `ToUpper` and `Trim` (tabs, newlines and U+3000 included) return what LINQ to Objects returns over the seeded ASCII and whitespace rows.
A24. [test, high] `Contains` over an `int[]` (C# 14's span-bound form), a `List<T>`, a `HashSet<T>`, an `IEnumerable<T>`, a list of integer enums, a list of text enums, an empty collection and a collection holding null translates to `= ANY($n)` and returns the rows LINQ to Objects returns.
A25. [test, medium] Enum comparisons with captured and constant values return the right rows for enums stored as integer and as text; an ordering comparison on a text enum throws `NotSupportedException`; a text-enum comparison with a value that has no member name throws `InvalidOperationException` before any I/O. Q: should `<`, `<=`, `>`, `>=` on an enum stored as text throw (decision 11), or compare the stored text as EF Core does?
A26. [test, high] A query's SQL is logged through the context's `ISimpleLogger` at `Information`, its parameter values only when sensitive data logging is on; a `DatabaseException` raised while rows are read is logged once at `Error`; `Take(5)` with no `OrderBy` logs one Warning per cached text.
A27. [test, medium] A `MeterListener` sees `darkraise.data.query.cache_hits`, `cache_misses` and `cache_evictions` on the meter `Darkraise.Data`, tagged with the context type, matching the cache's own counts. Q: should the SQL cache counters be public `Meter` instruments like the pool's (decision 13), or internal counts read only by tests and the benchmark runner?
A28. [test, medium] The behaviour suite holds exactly one anonymous-type and one initializer projection with `IL2026` suppressed, each on its own method; the data test app publishes with NativeAOT with no warning; and CI's `Data runs agree` step passes. Q: should the behaviour suite carry the initializer projection's server test with a second method-level suppression (decision 14), or keep data AOT test app register row 9's single anonymous case and test the initializer form only without a server?
A29. [test, medium] `x + y` on strings (null as empty), `??`, `?:`, `string.IsNullOrEmpty` and `Equals` translate and return what LINQ to Objects returns. Q: should these five forms beyond R24's list be added now (decision 10), or left to the porting guide as unsupported?
A30. [test, neg, high] `Take(-1)` returns no rows and `Skip(-1)` skips none, as in LINQ to Objects, without a server error.
A31. [test, high] A `decimal` comparison (`c.Balance >= x`) returns the right rows in the NativeAOT data test app.
A32. [test, high] `rows.json` holds no `"managed": "pending"` on the seven `data.postgres.orm.*` rows, `darkraise-bench list` prints them, and the `orm.bykey` runner fails a row whose timed pass records a cache miss.
A33. [demo, high] On the dev host, `tools/benchmarks/run.py` with the `data.postgres.orm.*` rows against the local PostgreSQL 18 container completes every row on both sides with checksums equal to the dataset's, and the report's ratios are shown to the owner without a gate.
A34. [test, neg, high] The guards pass: no `Compile` outside `ParameterEvaluator`, no new suppression, the new types inside the layer table, G3's list holding exactly the named shapers, every new public member XML-documented and marked `[Experimental("DRDATA001")]`.
A35. [test, high] The README's query sample runs against the server in the behaviour suite and returns the rows the README states.
A36. [demo, high] The pool CI run of the pushed branch is green, its `data` and `data-aot` suites included.

## Riskiest assumption

That every form R24 names reaches the translator as a tree it can recognise by `MethodInfo` and member identity under
NativeAOT, with values it can extract without compiling a span. Evidence:

- The spike (programme spec §12, pool runs 46171852043 and 46172100010, 2026-11-29) composed `Where`,
  `OrderByDescending`, `ThenBy`, `Take` and `Select` over a custom `IQueryProvider`, read captured variables with
  `FieldInfo.GetValue`, materialized initializer, constructor and anonymous projections, and published with no
  warning beyond item 1's IL2026.
- A probe compiled on the dev host on 2026-12-03 (.NET 10 SDK, `LangVersion` latest, scratch project, not kept)
  printed the trees C# 14 emits: `arr.Contains(c.Id)` arrives as
  `MemoryExtensions.Contains(ReadOnlySpan<int>.op_Implicit(value(closure).arr), c.Id)`; `list.Contains(c.Id)` as
  `List<int>.Contains`; `c.S == s` as `Convert(c.S, Int32) == Convert(value(closure).s, Int32)`; `c.S == Status.B` as
  `Convert(c.S, Int32) == 1`; a nullable enum comparison through `Convert(…, Nullable<Status>)`; `c.Bal >= d` with
  method `op_GreaterThanOrEqual`; string `+` as `Add` with method `string.Concat`. §3.6 is written against these
  shapes.

Not yet shown: the span-bound `Contains` and the typed scalar getters for an enum `TResult` under NativeAOT.
Unverified — the plan's first task runs both in the NativeAOT data test app before the translator is built on them.

## Critic findings

Architecture critic, 2026-12-03 (`dforge:judge-opus`): 0 Blocker, 3 High, 9 Medium, 5 Nit. Every High finding is
fixed in the spec.

- [High, fixed] Query retries keyed on `IsTransient` alone never fire on a broken connection, which the driver reports
  as not transient with an unknown outcome; `FindAsync` reclassifies through `SaveOutcome.Classify(SavePhase.Find, …)`.
  §3.9 now classifies a query's failure the same way and wraps it as `FindAsync` does; §3.8's error line and A19
  follow.
- [High, fixed] One placeholder per slot cannot carry a raw value and its escaped `LIKE` pattern, or an enum's integer
  and its name. §3.10 makes a placeholder one (slot, transform, store type); A23 tests
  `c.Name == s || c.Name.StartsWith(s)`.
- [High, fixed] A NULL arriving for a non-nullable projected target was undefined. §3.7 makes every shaper check and
  throw `InvalidOperationException` naming the member and its source; A10 tests `.Value`, `.Length` and a constructor
  argument.
- [Medium, fixed] Entity shaping found columns by name, which breaks with duplicate or renamed columns: shapers read
  by recorded ordinals, through a new materializer factory (§3.5, §3.7).
- [Medium, fixed] Casts through a derived table: select-list casts only on the outermost select, derived tables pass
  columns through with their store types (§3.5); A22 adds a wrapped enum comparison.
- [Medium, fixed] A stream ending inside `MoveNextAsync` called `LeaveAsync` while holding the detector: `LeaveAsync`
  now runs after the scope leaves the detector (§3.9); A16 covers a stream read to its end.
- [Medium, answered] An abandoned stream holds its connection: context disposal now logs a Warning naming the stream
  (§3.9, A16). The design keeps the release with the stream, as context saving §3.4 does; marking the stream
  abandoned so disposal reclaims the connection would race a `MoveNextAsync` in flight, which the context cannot
  stop.
- [Medium, fixed] The LINQ to Objects oracle was not deterministic: unique keys, multiset comparison without a total
  order, membership checks for unordered `First`/`Take` (§3.11); A13's cases order by a unique key.
- [Medium, fixed] Decision 7's generic-plan effect is stated among §3.6's differences, with
  `plan_cache_mode`, and in §3.12's porting rows.
- [Medium, fixed] A5's identifier rule rejected derived-table member names: derived columns are module aliases
  `"c<n>"` (§3.5).
- [Medium, fixed] Initializer setters for nullable enums: bound through `MethodInvoker` with a boxed argument, plain
  enums through their underlying integer (§3.7); A10 includes such a DTO.
- [Medium, fixed] A failure while rows are read was not logged: `ContextLog.FailedOnce` from the executor and the
  stream (§3.9); A26 tests it.
- [Nit, fixed] Eviction sweeps the least recently used eighth at once (§3.4).
- [Nit, fixed] `ConstructorInvoker.Invoke`'s fixture moves from architecture A3's near-neighbour list to G3's
  reported fixtures (§3.12).
- [Nit, fixed] The counters have one source: observable instruments over the cache's own counts (§3.4).
- [Nit, fixed] A shape removed with its last text carries a removed mark, so a racing add re-looks it up (§3.4); A7
  checks no shape is left without a text.
- [Nit, fixed] Paging without an order logs a Warning once per cached text (§3.9); A26 tests it.
