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
   PostgreSQL rounds where C# truncates. A widened column that is a direct operand of a comparison within one
   PostgreSQL operator family is not cast, so its index stays usable (Fable R8).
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
16. **Where NULLs sort** (Fable U1, asked at the spec review). Asked: C# order, `NULLS FIRST` ascending and
    `NULLS LAST` descending on an ordering that may be NULL; or the database's order, stated as a difference.
    Answer: **"C# order (Recommended)"** (§3.5).

At the spec review the owner also confirmed decision 14 (**"Two suppressions (Recommended)"**, amending architecture
decision 3's single anonymous case) and decision 10 (**"All five (Recommended)"**).

Early CI: none

Finish: merge

Worktree: in-place

The `Early CI:` line follows the owner's rule of 2026-11-29 (CI once per epic, on the branch pushed at its end); the
first task's NativeAOT probes run on the dev host by publishing the data test app. The `Finish:` line follows the owner's rule of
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
  `EntityFrameworkQueryableExtensions` and with EF Core's method names and parameter order, each method that executes
  the query ending with `CancellationToken cancellationToken = default` (`AsNoTracking()` and `AsAsyncEnumerable()`
  take none; each `GetAsyncEnumerator` of the enumerable `AsAsyncEnumerable()` returns executes the query again):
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
  `IQueryProvider.Execute` (`First()`, `Count()`, …) names the operator with `Async` appended; an operator with no
  asynchronous counterpart here (`Last`, `Contains`, `ElementAt`) is named as unsupported instead.
- An extension method applied to a queryable that is not a query of a context of this module throws
  `InvalidOperationException` saying so, before anything else.

### 3.2 Layers and types

| Namespace | New types (internal unless stated) |
|---|---|
| `Darkraise.Data` | `DataQueryableExtensions` (public); `ContextQueryProvider` (`IQueryProvider`, holds the context, roots `decimal`'s operators with `[DynamicDependency(PublicMethods, typeof(decimal))]` on its constructor, architecture §3.5); `ContextQueryable<T>` (`IOrderedQueryable<T>`); `QueryExecutor` (runs a compiled query on the context: detector, hold, connection, retries, log) |
| `Darkraise.Data.Query` | `QueryRootExpression` (the root node); `ShapeKey` and its comparer; `ParameterEvaluator` (G2's one compiling type); `QueryTranslator`; `NullSemantics` (the rewrite of §3.6); `QueryCache` with `QueryShape` and `QueryText`; `QueryMetrics`; the shapers (`EntityShaper<T>`, `ScalarShaper<T>`, `ProjectionShaper<T>`) |
| `Darkraise.Data.Sql` | the SQL tree: `SqlExpression` and its nodes (column, parameter, literal, binary, unary, function, `LIKE`, `= ANY`, `CASE`, `COALESCE`, `EXISTS`, cast), `SelectExpression` with its sources (table, derived table), orderings, limit, offset and `DISTINCT`; `SqlDialect.Generate(SelectExpression)` |
| `Darkraise.Data.Providers.Postgres` | `PostgresSqlDialect` gains the function, `LIKE`, paging and cast forms of §3.10 |
| `Darkraise.Data.Metadata` | none: the entity shaper is built through the existing `RuntimeEntityType.Accept(IEntityTypeVisitor)` (§3.7) |

The layer table of architecture §3.1 is unchanged: `Query` references `Metadata`, `Sql`, `Drivers` and
`ChangeTracking`; `Darkraise.Data` references `Query` (decision 15). The model table's entry (`BuiltModel`) gains the
`QueryCache` beside the `StatementCache`; the model does not refer to it (architecture §3.14).

### 3.3 The query root and composition

- `DbSet<T>.Expression` is a `QueryRootExpression`: a node of type `ExpressionType.Extension` whose `Type` is
  `IQueryable<T>`, holding the entity's CLR type and nothing else. It is not reducible: it overrides `VisitChildren`
  to return itself (the default throws for a non-reducible extension node) and `ToString` to print the entity type's
  name. The context is reached only through the provider, never through the tree, so a cached tree cannot keep a
  context alive.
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
   operator, and collects the tree's values in walk order: each `ConstantExpression` occurrence's value, a captured
   closure object included. The hash finds candidate shapes in the model's `QueryCache`; a hit requires structural
   equality between the tree and the shape's stored key, compared node by node with every value position matched by
   type only. The comparer compares each node's kind and `Type`, its method (with its generic arguments), constructor,
   member, binding members and `IsLifted`, and matches lambda parameters by declaring lambda and position; a node kind
   it does not handle explicitly is never equal, so an unknown node is a miss, never a false hit. The stored key is a
   copy of the first tree seen with every value replaced by a typed slot (decision 8).
2. **Parameter values.** A parameter slot is one occurrence of a maximal subtree that references no lambda parameter
   of the query; two occurrences are always two slots, even when they read the same field of the same closure, so
   `q.Where(p).Where(p)` (one closure) and `q.Where(p1).Where(p2)` (two closures of one lambda) have the same key and
   bind their values separately. The shape holds one parameter plan per slot. A captured variable
   (`value(closure).field`) is read with `FieldInfo.GetValue`. Any other value expression that references no lambda
   parameter of the query (`request.CustomerId`, `DateTime.UtcNow`, `ids` behind `ReadOnlySpan<T>.op_Implicit`) is
   compiled once, when the shape is first built, by `ParameterEvaluator` into a delegate over the collected values,
   and invoked on each execution; under NativeAOT it runs in the expression interpreter (architecture §3.6). A
   `ReadOnlySpan<T>.op_Implicit` call is evaluated through its array operand, never as a span. A value plan may
   transform its value: the escaped `LIKE` pattern (§3.6), the clamp of a negative `Skip` or `Take` count to 0 (as
   LINQ to Objects treats it), an enum's underlying integer or member name. An exception thrown while a value
   expression is evaluated propagates unchanged.
3. **SQL text.** The values' null pattern (one bit per nullable slot, and one per collection slot that holds a null
   element) selects one `QueryText` within the shape: the SQL text, the order of its placeholders and the row shaper
   factory. A hit skips translation and generation (R25).
4. **Miss.** The tree is translated into a `SelectExpression` (§3.5), rewritten for null semantics with the null
   pattern known (§3.6), and generated as text by the provider's dialect (§3.10). A translation that fails is not
   cached.
5. **Execution:** `QueryExecutor` writes the parameters, runs the command and shapes the rows (§3.7, §3.9).

Bounds and counters:

- The cache holds at most 1,024 SQL texts per model, the default of architecture §3.6, counting texts, not shapes.
  When an insertion passes the limit, the least recently used eighth of the texts is evicted in one sweep, judged by
  a use stamp each hit updates; under concurrent use the order is approximate. A shape left with no text is removed
  with its last text; a shape carries a removed mark, and a text added to a shape marked removed meanwhile is
  re-added through a fresh lookup, so no text is held by a shape the table no longer lists.
- Concurrent first executions of one shape may each translate; one result is kept, and each execution uses a correct
  text either way.
- `QueryMetrics` publishes three counters on a `Meter` named `Darkraise.Data` (decision 13), one meter per
  `QueryCache` as each pool owns its own (`PoolMetrics`), never disposed because the model lives for the process:
  `darkraise.data.query.cache_hits` (a text found), `darkraise.data.query.cache_misses` (a text translated) and
  `darkraise.data.query.cache_evictions`, each tagged `db.context.type` with the context type's `FullName`. They are
  observable counters over the three counts the cache keeps; the tests read the counts, and the `orm.bykey` runner,
  which has no internals access, reads the instruments through a `MeterListener` (§3.11).

### 3.5 Translation: the SQL tree and the operator order

The translator walks the operator chain from the root outwards, keeping one `SelectExpression`: its source (the
entity's table under the alias `"t0"`, or a derived table), the predicate, the orderings, limit, offset, `DISTINCT`,
and a projection that maps each LINQ member (`x.Total` after `Select(c => new { Total = … })`) to a SQL expression,
so a later `Where` or `OrderBy` on a projected member translates to that expression.

| Operator | Applied to the current select | Wraps first (decision 2) when the select has |
|---|---|---|
| `Where` | `AND` into the predicate | a limit, an offset or `DISTINCT` |
| `OrderBy`, `OrderByDescending` | replaces the orderings | a limit, an offset or `DISTINCT` |
| `ThenBy`, `ThenByDescending` | appends an ordering; refused on a select with no ordering, or with a limit, an offset or `DISTINCT` | (follows an `OrderBy`, which already wrapped) |
| `Skip` | sets the offset | a limit or an offset |
| `Take` | sets the limit | a limit |
| `Distinct` | sets `DISTINCT`; orderings before it are dropped, as in EF Core | a limit or an offset |
| `Select` | replaces the projection | `DISTINCT` |
| a terminal: `First…` `Single…` | sets the limit to the literal 1 or 2 | a limit |
| a terminal: `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average`, `Any`, `All` | removes the select's orderings, then aggregates or tests it (orderings inside a derived table with a limit or offset stay) | a limit, an offset or `DISTINCT` |

Wrapping makes the current select a derived table, `FROM (SELECT …) AS "t1"`, whose columns are the inner
projection's under module aliases `"c0"`, `"c1"`, … in projection order. A derived table passes each column through
with its original store type: the select-list casts of §3.10 apply only to the outermost select, and a parameter
inside or outside a derived table is cast against the store type of the model column it is compared with. The
translator records the ordinal of every column of the outermost projection, and every shaper, entity shapers
included, reads by those ordinals, never by name. When the inner select has
a limit or an offset, its orderings stay inside it and are repeated on the outer select, so the result keeps LINQ's
order, unless the wrapping operator replaces or drops them (`OrderBy`, `Distinct`, the aggregate terminals, `Any`,
`All`). An ordering expression that is not a column of the inner projection (`OrderBy(c => c.Name).Select(c =>
c.Id).Take(a).Skip(b)`) and that is repeated on the outer select is added to the inner select list as an extra
module-aliased column; the outer `ORDER BY`
names that alias, and the outer select list does not select it, so no shaper reads it. An ordering whose expression
may be NULL (§3.6) is written `NULLS FIRST` ascending and `NULLS LAST` descending, so NULLs sort as LINQ to Objects
sorts them (decision 16); an ordering that cannot be NULL gets neither. Overloads of the listed
operators that take an index, a comparer or a `Range` are refused. Any other `Queryable` method (`GroupBy`, `Join`, `SelectMany`, `Union`, `Last`, `ElementAt`, `Reverse`,
`OfType`, `Cast`, `DefaultIfEmpty`, …) throws `NotSupportedException` naming it (§3.8).

A query reaches one table: a `QueryRootExpression` or a queryable anywhere inside a lambda (a second set, a captured
`IQueryable`) throws `NotSupportedException` saying subqueries arrive with epic 17.

### 3.6 Expressions

What a lambda of `Where`, `OrderBy…`, `Select`, a predicate or a selector may contain; anything else throws
`NotSupportedException` naming the subexpression (§3.8).

- **Members:** a mapped property of the entity (a column), a member of a projection made earlier in the chain,
  `Nullable<T>.HasValue` and `.Value`, `string.Length`.
- **Values:** constants and any subtree that references no lambda parameter become parameters (§3.4, decision 7).
- **Comparison:** `==`, `!=`, `<`, `<=`, `>`, `>=` between two operands of one scalar kind, and `Equals` (decision
  10): instance `T.Equals(T)`, `string.Equals(string)`, static `string.Equals(string, string)`, and
  `object.Equals(object)` when the argument's unconverted type is the receiver's; other overloads are refused. `==`
  between `byte[]` operands is refused (C# compares references); `== null` and `!= null` on a `byte[]` are null
  checks.
- **Logic:** `&&`, `||`, `!`, a `bool` column or parameter as a predicate.
- **Null checks:** `== null`, `!= null`, `.HasValue`, `string.IsNullOrEmpty` (decision 10), `??` as `COALESCE`, `?:`
  as `CASE WHEN … THEN … ELSE … END` (decision 10).
- **Arithmetic:** `+`, `-`, `*`, `/`, `%` and unary `-` on numeric kinds, except `%` on `float` and `double`, which
  is refused with `NotSupportedException` before any I/O: PostgreSQL has no remainder operator for `real` and
  `double precision`, and no built-in expression equals C#'s remainder for them; `+` on two strings as concatenation, each
  nullable operand wrapped in `COALESCE(x, '')` because C# concatenates null as empty.
- **Conversions (decision 9):** transparent: `Convert` to the `Nullable<T>` of the same type; an enum to and from its
  underlying type on an expression that carries an enum mapping (below); `Convert(…, object)` only as the argument of
  `Equals`. A cast: C#'s implicit numeric conversions (`short` to `int` to `long`, an integer to `float`, `double` or
  `decimal`, `float` to `double`), except that a widened column that is a direct operand of a comparison whose two
  kinds are in one PostgreSQL operator family (`smallint`/`integer`/`bigint`; `real`/`double precision`) is not cast,
  because the cross-type operator compares exactly and an index on the column stays usable; arithmetic and
  projections keep the cast. Refused, naming the node: every other `Convert`, `ConvertChecked` and `TypeAs`
  (narrowing, `(int)c.Status` on a text enum, `(Status)c.Number`, `decimal` to or from `double`).
- **Strings:** `Contains(string)`, `StartsWith(string)`, `EndsWith(string)`, `Length`, `ToLower()`, `ToUpper()`,
  `Trim()`. Overloads taking a `char`, a `StringComparison` or a `CultureInfo` are refused.
- **Collections:** `Contains(x)` where the collection is a value: `Enumerable.Contains<T>(IEnumerable<T>, T)`;
  `MemoryExtensions.Contains` over `ReadOnlySpan<T>.op_Implicit(array)`, which C# 14 emits for `array.Contains(x)`
  (Riskiest assumption), with a comparer argument only when it is the constant null; and an instance `Contains(T)`
  declared by `List<T>`, `HashSet<T>`, `SortedSet<T>`, `ICollection<T>`, `IReadOnlySet<T>`, `ImmutableArray<T>`,
  `ImmutableList<T>` or `ImmutableHashSet<T>`, matched by generic type definition (no interface map, which the
  trimmer warns about); any other is refused naming it. The value is enumerated through non-generic `IEnumerable` and
  written by a closed switch over the element kind to `ParameterWriter.AddArray<T>` (no `MakeGenericMethod`); it
  travels as one array parameter (§3.10). A null collection throws `InvalidOperationException` naming the expression
  before any I/O.
- **Enums:** C# compares an enum through a conversion to its underlying type (`Convert(c.Status, Int32) == 1`). The
  translator strips that conversion when one side carries an enum mapping (a column, or an expression typed from one,
  below): the other side is written as the underlying integer for an integer mapping and as the member name for a
  text mapping. An integer-stored enum compared with a text-stored enum is refused with `NotSupportedException`
  before any I/O. A value with no member name, written to a
  text column, throws `InvalidOperationException` before any I/O, naming the property as saving does (its value
  quoted only under sensitive data logging, context saving register row 13). Ordering comparisons on a text enum are
  refused (decision 11).

**Type mapping.** Every SQL expression carries a mapping: kind, store type and enum conversion. A column's mapping is
the model's, and passes through `COALESCE`, `CASE`, a derived-table column and a `Nullable` conversion; arithmetic
and functions carry their kind's written type after the operand casts of §3.10. A parameter takes the mapping of the
expression it is compared with, combined with (`??`, a `?:` branch, arithmetic) or tested against (`Contains`, where
a collection parameter takes its element's mapping from `x`), so `(c.Mood ?? Mood.Calm) == m` and a wrapped
`x.Mood == m` are typed as the bare column is. Any other parameter takes its CLR type's kind and that kind's default
store type; a parameter whose type has no scalar kind is refused. The dialect's cast rules (§3.10) read that store
type. A `DateTime` parameter compared with a column must have the `Kind` `SqlDialect.DateTimeKindOf(storeType)`
names, as saving checks it (`SaveCommandBuilder.CheckDateTime`): `Utc` for `timestamp with time zone`,
`Unspecified` for every other store type, `date` included; otherwise the execution throws `ArgumentException` naming
the column and the required `Kind` before any I/O (architecture §3.15 row 13). A `DateTime` parameter compared with
no column is written by its `Kind`, and a `Local` one fails with the driver's `ArgumentException`, still before any
I/O.

**Null semantics (decision 5).** Results equal LINQ to Objects':

- A comparison with a parameter whose value is null is written `IS NULL` or `IS NOT NULL` (the null pattern of §3.4
  picks the text).
- `a == b` where both may be NULL is written `(a = b OR (a IS NULL AND b IS NULL))` in a `WHERE` filter, where a NULL
  result drops the row as FALSE does, and `(COALESCE(a = b, FALSE) OR (a IS NULL AND b IS NULL))` where it must be
  two-valued (below), because `a = b` is NULL when exactly one operand is; where only one may be NULL, `a == b` is
  `a = b`, as `COALESCE(a = b, FALSE)` where it must be two-valued. `a != b` where either may be NULL
  is written `(a <> b OR a IS NULL OR b IS NULL)` with the terms for an operand that cannot be NULL left out, and
  `(a IS NULL AND b IS NULL)` added as `AND NOT` where both may be NULL. Comparisons come before `IS NULL` terms
  (architecture §3.15 row 13).
- Every SQL node carries "may be NULL", derived bottom-up: a column from the model's nullability; a parameter from
  the null pattern; arithmetic, a function, a cast and a comparison when any operand may; `COALESCE` when all may;
  `CASE` when any branch may; `IS NULL`, `EXISTS`, the two-valued `==` form and the expanded `!=` form never.
- Every predicate the translator writes is two-valued where its result is negated or used as a value: under `!`, in
  `All` (`NOT EXISTS (… WHERE NOT (p))`), in `?:`, in a projected `bool` and as an operand. There `==` and `!=` use
  the expansions above, and any other predicate that may be NULL (`LIKE`, `strpos(…) > 0`, `starts_with`, `= ANY`, a
  comparison over a function) is written `COALESCE(p, FALSE)`.
- A predicate over a parameter whose value is null where no `IS NULL` rewrite applies (`StartsWith(null)`,
  `x < null`) is the keyword `FALSE`.
- `Contains` is two-valued: null elements are removed from the array and, when there were any, the text adds
  `OR x IS NULL`; a NULL `x` with no null element is false, not unknown.
- An ordering comparison (`<`) with a NULL operand is false, as C#'s lifted comparison is.
- A member or method on a NULL receiver (`c.Nickname.Length`, `c.Nickname.StartsWith("a")`, `c.Discount.Value`) is
  NULL, so false in a predicate and true under `!`, where C# throws (a stated difference below).

Differences from LINQ to Objects that remain, each stated in the README: arithmetic overflow and division by zero
raise the server's error (SQLSTATE 22003, 22012) where C# would wrap or throw `DivideByZeroException`; `Length`
counts characters where C# counts UTF-16 code units; `ToLower`/`ToUpper` follow the database's collation, not the
current culture; `StartsWith` and `EndsWith` compare ordinally where C# compares by the current culture; a null
argument to `Contains`, `StartsWith` or `EndsWith` is false where C# throws (so under `!` it matches every row); a
member or method on a NULL receiver is NULL where C# throws; `OrderBy` of strings and `Min`/`Max` of strings follow
the database's collation; ordering of a text enum follows the text (decision 11); `Distinct` drops earlier
orderings, where LINQ to Objects keeps first-occurrence order; an ordinary index does not serve an ordering on a
nullable column, because of decision 16's `NULLS FIRST` (an index declared `NULLS FIRST` does); `NaN == NaN` is true in PostgreSQL; a subexpression
with no lambda parameter is evaluated once per execution, not per row (`Guid.NewGuid()` in a projection); decimal
division and decimal `Average` carry PostgreSQL's numeric scale (16 or more significant digits), not C#'s 28;
`float` and `double` sums depend on row order; a string function on a column whose store type has none (`length` of
`jsonb`) fails on the server with SQLSTATE 42883, an exception to "before any I/O"; `Trim()`'s whitespace parameter
needs a UTF-8 database; a query's server error inside a user transaction aborts that transaction (25P02 until
rollback), since no savepoint is taken for a query; and, because every constant is a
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

**Building the entity shaper.** The terminal operator's `TSource` is unannotated, and `EntityMaterializer<TEntity>`
needs `DynamicallyAccessedMembers` and `class`, so the shaper is never instantiated from `TSource` (IL2091) nor from a
runtime `Type` (G1). `Query` builds it through the existing `RuntimeEntityType.Accept(IEntityTypeVisitor)`, whose
`Visit<TEntity>` carries the annotation, as `EntityTracker`'s factory does, for the top level and for an entity inside
a projection alike, and casts it to the terminal's element type. The plan's first task runs this in the NativeAOT
app (Riskiest assumption).

**NULL into a non-nullable target.** SQL yields NULL where C# would throw: `.Value` of a NULL, `.Length` or a string
method of a NULL string, a `?:` branch over them. Every shaper checks the column for NULL before it reads a value
whose target (a scalar `TResult`, a constructor argument, an initializer property) is a non-nullable value type (a
`string` or `byte[]` target receives null), and throws
`InvalidOperationException` naming the projection member and its source expression ("`Dto.Discount` from
`c.Discount.Value`: the column holds NULL and the target cannot"), as the entity materializer does for an entity
(`EntityMaterializer.cs`, `CheckNull`). No shaper returns `default` for a NULL. The source expression is printed by
the module's own printer (§3.8), never with a value.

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
- `AverageAsync`: `AVG` cast to the result kind's written type; over an integer kind it is written
  `AVG(x::double precision)`, computed in double as C# does; of a `float` as `real`.
- `MinAsync`, `MaxAsync`: the aggregate keeps its operand's store type and follows the select-column rule of §3.10
  (cast only when the kind's codec does not read it), so `MAX` over a `timestamp` column is not shifted by the
  session time zone. They accept a numeric, `string`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset` or
  `TimeSpan` selector; an enum selector is refused.
- An empty set makes `MinAsync`, `MaxAsync` and `AverageAsync` throw `InvalidOperationException` ("Sequence contains
  no elements") for a non-nullable result and return null for a nullable one.

Failures, before any I/O and before a connection is rented:

- an untranslatable expression or operator: `NotSupportedException` whose message names the subexpression and the
  reason. Subexpressions are printed by the module's own printer, not `Expression.ToString()` (which prints a
  constant's value, and any object's overridden `ToString`): each constant as its type name, a captured variable as
  its member name, the value only under sensitive data logging. The same printer serves §3.7's NULL-target message
  and §3.9's Warnings, so a value from `Expression.Constant(userInput)` never reaches a message (R5, gate 9);
- an entity type not in the model: the existing `InvalidOperationException` of `DbSet<T>.GetEntityType`;
- a `DateTime` of the wrong `Kind` (§3.6): `ArgumentException`; an enum value with no member name for a text column:
  `InvalidOperationException`;
- a null collection in `Contains` (§3.6): `InvalidOperationException`; an integer-stored enum compared with a
  text-stored one: `NotSupportedException`;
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
  rents the connection, then takes the context's `ConnectionHold` (`ContextConnection.RentAsync` refuses while the
  hold is taken) and executes; each `MoveNextAsync` reads one row and shapes it. Reaching the end or disposing the enumerator disposes the reader, returns the connection and releases
  the hold; then, after the `MoveNextAsync` or disposal scope has left the detector, it calls the context's
  `LeaveAsync`, so a context disposed while the stream was open completes its deferred release (context saving
  register row 18) whether the stream ended or was disposed early. A context disposed while a stream holds the
  connection logs a Warning naming the stream's operator: its connection returns only when the stream ends or is
  disposed. A `MoveNextAsync` called after the context was disposed ends the stream (disposes the reader, returns
  the connection, releases the hold, leaves the detector, then calls `LeaveAsync`) and throws
  `ObjectDisposedException`; a first `MoveNextAsync` on a disposed context throws it with no I/O; a `MoveNextAsync`
  in flight when the context is disposed completes its row. A user transaction disposed while a stream holds its
  connection is handled as the context's disposal is: `ContextTransaction.DisposeAsync` checks the hold, logs the
  same Warning and defers its rollback and the connection's return to the stream's end, instead of sending
  `ROLLBACK` under an open reader; a deferral made while the stream's opening attempt holds the connection completes
  when that attempt fails. A rollback completed at the stream's end that fails is logged at Warning and not thrown, as
  the context's own disposal logs it. When a stream ends because of a failure and ending it (the reader's disposal, the
  connection's return, a deferred rollback) fails too, that second failure is logged at Warning and the first is the
  one thrown. While the hold is taken, every operation that needs I/O throws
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
  failure is transient and its outcome known, as `FindAsync` is, wherever it failed: each attempt builds a new
  result, and the entities a failed attempt tracked are returned again by identity resolution. A stream is retried
  only while opening: a failure
  before it hands out its first row is retried, a failure after it propagates, classified the same way
  (decision 12).
- **Cancellation.** A buffered operator takes its token as its last parameter; a stream takes the token of
  `GetAsyncEnumerator` (`WithCancellation`). Cancellation surfaces as `OperationCanceledException` and returns the
  connection.
- **Logging.** The command goes through the context's wrapped connection, so its SQL is logged at `Information` and
  its parameter values only under sensitive data logging, as saving's are (context saving §3.10). A
  `DatabaseException` raised while rows are read, after the command was logged as executed, is logged once at
  `Error` through `ContextLog.FailedOnce`, as `FindAsync` does, by the buffered executor and by the stream. A Warning
  naming the operator is logged once per cached text for `Skip` or `Take` without an ordering, and for
  `First`/`FirstOrDefault` with neither an ordering nor a predicate (EF Core's two warnings); never for
  `Single`/`SingleOrDefault` or for the module's own `LIMIT 1` and `LIMIT 2` otherwise.

### 3.10 The PostgreSQL dialect

`SqlDialect.Generate(SelectExpression)` writes the SQL tree; `PostgresSqlDialect` supplies:

- identifiers and aliases in double quotes (`Quote`), aliases `"t0"`, `"t1"`, … generated by the module;
- placeholders `$1`, `$2`, … numbered in order of first appearance in the text. A placeholder is one slot (§3.4)
  with one value transform and one store type (§3.6). Since two occurrences in the tree are always two slots, a
  placeholder is used twice only where the translator itself writes one slot twice with the same transform and store
  type (the repeated operand of an `IS NULL` expansion, `right(x, length(y)) = y`); so in
  `c.Name == s || c.Name.StartsWith(s)` the two occurrences of `s` are `$1` and `$2`. The module's own parameters
  (`Trim`'s whitespace set) are placeholders with no slot;
- paging `LIMIT $n OFFSET $m` (`OFFSET` alone after `Skip` without `Take`);
- `Contains(string)` as `strpos(x, y) > 0`; `StartsWith`/`EndsWith` with a parameter argument as `x LIKE $n`, the
  parameter's `%`, `_` and `\` escaped with `\` (PostgreSQL's default `LIKE` escape) and `%` appended or prepended on
  the client; with a column argument as `starts_with(x, y)` and `right(x, length(y)) = y`; `Length` as `length(x)`;
  `ToLower`/`ToUpper` as `lower(x)`/`upper(x)`; `Trim()` as `btrim(x, $n)`, where `$n` is a parameter the module
  adds holding every character `char.IsWhiteSpace` accepts, so the trimmed set is C#'s;
- `collection.Contains(x)` as `x = ANY($n)`, the array cast `$n::<type>[]` when its element store type differs from
  the kind's written type;
- the casts of architecture §3.15 row 13, reusing `ParameterCast` and `SelectColumn`: a parameter whose store type
  (§3.6) is not its kind's written type is cast `$n::<unsized type>`; a `DateTime` parameter never is; a column that
  is an operand of arithmetic and whose store type is not its kind's written type is cast to the written type first
  (`"N"::integer / $1`, since a `numeric`-mapped `int` divided as numeric gives 2.5 where C# gives 2); every
  expression of the outermost select list has a derived store type (a column: the model's; arithmetic and functions:
  the kind's written type after the operand casts; `COALESCE` and `CASE`: their branches') and is cast to the kind's
  written type, a column aliased to its own name, when the kind's codec does not read that store type; aggregates
  follow §3.8; a widened column compared within one operator family is not cast (§3.6);
- the only literals: `0` (`COALESCE` of a sum, `strpos(…) > 0`), `1` (`LIMIT 1`, `SELECT 1`), `2` (`LIMIT 2`) and
  `''` (the empty string of concatenation and `IsNullOrEmpty`), plus the keywords `TRUE`, `FALSE` and `NULL`
  (decision 7).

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
  unique key last. Because every nullable column is seeded with NULLs and LINQ to Objects would throw on a NULL
  receiver, the oracle delegates guard the receiver (`c.Nickname is not null && …`); floating results are compared
  within a stated tolerance or over exactly representable seeds. Rows
  include NULLs in every nullable column, the strings `%`, `_`, `\`, tabs, newlines and U+3000, an enum stored as
  integer and one stored as text, and `decimal` values (R26).
- **Gate check** (data gates register row 9): over every golden case, each value of the query is replaced by a
  sentinel no SQL could contain, and the test asserts that no sentinel appears in the text, that every literal in the
  text is one of §3.10's, and that every identifier is a dialect-quoted model table or column or a module alias (`"t<n>"`, `"c<n>"`).
- **Projections under NativeAOT** (decision 14): constructor and record projections throughout the behaviour suite,
  plus one anonymous-type and one initializer projection test, each in its own method carrying
  `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = …)]`: at most one suppressed method per form.
  A10's anonymous-family cases (the nested anonymous type, the entity inside an anonymous type) all sit in the
  anonymous method and its initializer cases (the nullable enum property included) in the initializer method, so the
  nested and `MethodInvoker` paths run natively. The data test app's project guard keeps suppressions at method
  level, and its publish stays warning-free.
- **Without a server:** the cache (shapes, texts, counters, bound, eviction, no retained values), the shapers and
  their allocations, tracking and identity resolution, the stream and its hold, retries and cancellation run against
  the scripted test reader and source the earlier epics built (`TestRowReader`, the recording parameter writer).
- **Benchmarks** (data benchmark rows register row 9): `tests/Darkraise.Benchmarks/Rows/PostgresOrmRows.cs` registers
  runners for `orm.coldstart`, `orm.bykey`, `orm.list`, `orm.list-tracked`, `orm.page`, `orm.projection` and
  `orm.insert` with the queries of the benchmark rows spec §3.1, and `rows.json` drops their `"managed": "pending"`.
  The `orm.bykey` runner reads the cache's counters through a `MeterListener` on the public instruments (§3.4; no
  new `InternalsVisibleTo`) and fails the row when a timed pass records a cache miss: the benchmark row that shows
  R25. Recording the baselines stays with epic 15 (R28).
- **CI counts:** the `--minimum-expected-tests` values of the `data` and `data-aot` CI steps rise by the rows added,
  as context saving §3.13 says.

### 3.12 README, guards and handed-on rows

- `src/Darkraise/Data/README.md` gains a `## Queries` section: the operators and forms, the terminal operators,
  tracking and `AsNoTracking`, streaming and its hold, the differences of §3.6, the cache and its counters, and a
  sample checked by a test, as `ReadmeSaving.cs` checks saving's.
- Guards: G2 still names only `ParameterEvaluator`. G3's list gains the shapers that call `ConstructorInvoker.Invoke`
  and `MethodInvoker.Invoke`, each with its reason, and G3's member list gains `ConstructorInvoker.Invoke` (the
  README's G3 row says so too); its fixture moves from architecture A3's near-neighbour
  list (not reported) to G3's reported fixtures, and the architecture spec gets a note saying so, and a second note
  that decision 14 adds the initializer projection's suppressed case to its decision 3. G4's list
  stays empty. G5 checks the new types against the unchanged layer table.
- R26's `RETURNING` and type-name parts are covered by epic 12's statement goldens, so requirement register row 3
  closes on this epic's query casts.
- Rows for the porting guide (epic 15), added to the programme register's row 15 note: the terminal operators not
  offered (decision 4), synchronous execution, constants as parameters and their effect on generic plans (decision 7), narrowing conversions
  (decision 9), text enum ordering (decision 11), streams under retries (decision 12), and the differences of §3.6.

### 3.13 Delivery

One plan on `feat/data-linq-queries`, executed inline. Builds and filtered tests run on the dev host under the memory
cap, with the database containers of `tools/data/servers.py` for the behaviour suite; the benchmark rows are run once
on the dev host against those servers. CI runs once, on the branch pushed at the end of the epic; the branch is
merged into local `master` once that run is green (Finish).

## Acceptance

A1. [test, high] For every operator of §3.5, every form of §3.6 and every terminal operator of §3.8, a golden test asserts the exact PostgreSQL text and parameter order, including each null-pattern variant, `NULLS FIRST`/`NULLS LAST` on nullable orderings only, and each wrapping case (the extra ordering column of `OrderBy(c => c.Name).Select(c => c.Id).Take(a).Skip(b)` and `…Take(n).Where(…)` included), the uncast cross-type comparison of a widened `short` column, a schema-qualified table and an identifier with an embedded quote.
A2. [test, high] For every operator group, a behaviour-suite test on PostgreSQL returns exactly the rows (and order, where the query orders) that the same operators give over the seeded rows in LINQ to Objects, the oracle guarding NULL receivers as §3.11 says; the suite passes in both the xUnit host and the NativeAOT data test app.
A3. [test, high] Comparisons between two nullable columns (`==`, `!=`), comparisons with a null parameter, `!` over a comparison with a nullable column, `AllAsync` over rows with NULLs, `?:` with a nullable test `!list.Contains(x)` with a null element and a NULL `x`, and `!list.Contains(x)` with no null element over a NULL `x` (the row is returned) all return the rows LINQ to Objects returns.
A4. [test, neg, high] A query whose predicate or projection calls a method the module does not translate, uses `GroupBy`, `Join` or `Last`, reaches a second set, or calls `string.Contains(string, StringComparison)` throws `NotSupportedException` naming the subexpression, and the test source records that no connection was opened; a refused query built with `Expression.Constant` of a sentinel has no sentinel in its message.
A5. [test, neg, high] Over every golden case with each query value replaced by a sentinel, no sentinel appears in the SQL text, every literal in it is `0`, `1`, `2` or `''` (the keywords `TRUE`, `FALSE` and `NULL` aside), and every identifier is a quoted model table or column or a module alias (`"t<n>"`, `"c<n>"`).
A6. [test, high] Two executions of one query with different captured values translate once (one miss, then a hit, by the cache's counts); the same query with a captured value that is null adds one text (one more miss) and then hits; queries `c.A == x` and `c.B == x`, tracked and untracked forms, and the same chain with different operators produce different texts; `q.Where(p).Where(p)` (one closure) followed by `q.Where(p1).Where(p2)` (two closures, different values) is a hit and both return LINQ to Objects' rows; the same lambda text over two entity types with a same-named property, an `int` value against a `long` one, and `FirstAsync` against `SingleAsync` are misses.
A7. [test, high] After more than 1,024 distinct texts have been executed against one model, the cache holds at most 1,024 texts and no shape without a text, and a text hit just before the overflow is still a hit afterwards.
A8. [test, neg, high] After a query that captured an object has run and every reference to the object and the context has been dropped, both are collected by a full garbage collection while the query's shape is still cached.
A9. [test, high] A tracking query returns its entities tracked as `Unchanged`; a row whose key is already tracked returns the tracked instance with its in-memory values untouched, whatever its state; under `AsNoTracking()` each execution returns new instances whose entries are `Detached`.
A10. [test, high] `Select(c => c.Discount.Value)`, `Select(c => c.Nickname.Length)` and a constructor DTO with an `int` argument over a NULL row throw `InvalidOperationException` naming the member and its source expression. Projections to an entity, a scalar of each R19 type and its nullable form (enums stored as integer and as text, and a named nullable enum, included), an anonymous type, a record, a constructor DTO, an initializer DTO (one with a nullable enum property included), a nested anonymous type and an entity inside an anonymous type return the values LINQ to Objects returns, and the entity inside a projection is tracked.
A11. [test, high] Shaping 1,000 rows from the test reader allocates, beyond what a hand-written loop filling the same list from the same reader allocates, under 1 KiB for an untracked entity query and for an `int` scalar projection.
A12. [test, high] `First`/`Single` on an empty result and both `Single` forms on two rows throw `InvalidOperationException` with LINQ's messages; the `OrDefault` forms return `default`; `SumAsync` of an empty set is 0; `MinAsync`, `MaxAsync` and `AverageAsync` of an empty set throw for a non-nullable result and return null for a nullable one; `AverageAsync` of `int` equals LINQ's `double`; `MaxAsync` over a `timestamp` column returns the stored value unshifted with `Kind` `Unspecified`; `MinAsync` with an enum selector throws `NotSupportedException`.
A13. [test, high] `Distinct().CountAsync()`, `OrderBy(c => c.Id).Take(n).Where(…)`, `OrderBy(…).Skip(n).CountAsync()`, `Select(…).Distinct().OrderBy(…)`, `OrderBy(c => c.Id).Take(a).Skip(b)`, `OrderBy(c => c.Id).Skip(a).Skip(b)` `OrderBy(c => c.Id).Take(n).FirstAsync()`, `OrderBy(c => c.Id).Select(c => c.Name).Take(a).Skip(b)` (order checked) and `OrderBy(c => c.Id).Select(c => c.Name).Take(n).Where(…)` return what LINQ to Objects returns, and their golden texts hold a derived table; `OrderBy(c => c.Name).CountAsync()` returns the count with no `ORDER BY` in its text.
A14. [test, high] A stream hands out its first row before the test reader is asked for the second; between rows `Add`, `Remove` and `Entry` work, while `SaveChangesAsync` with changes, a `FindAsync` that needs the server and another query throw `InvalidOperationException` naming the stream; after the stream ends or is disposed early, they work and the connection is back in the source.
A15. [test, neg, high] A query started while a `ToListAsync` of the same context is in progress throws `InvalidOperationException` naming the operation in progress, and the first query completes with its rows.
A16. [test, high] A context disposed while a stream is open logs a Warning naming the stream, and has its transaction ended and its connection returned when the stream is disposed early, and likewise when its next `MoveNextAsync` is called, which throws `ObjectDisposedException` (context saving register row 18); a user transaction disposed under an open stream logs the same Warning and rolls back and returns the connection when the stream is disposed.
A17. [test, neg, high] `ToList()`, `First()`, `Count()` and `foreach` over a set throw `NotSupportedException` naming `ToListAsync` (or `AsAsyncEnumerable`), `FirstAsync` and `CountAsync`, and open no connection.
A18. [test, neg, high] `ToListAsync` on `new List<T>().AsQueryable()` throws `InvalidOperationException` saying the source is not a query of a Darkraise context.
A19. [test, high] With `EnableRetryOnFailure`, a transient failure before `ToListAsync` reads its first row is retried and the call returns the rows, a transient failure after it read N rows is retried and returns each row once, a stream whose opening fails transiently is retried and yields its rows, and so is a `DatabaseConnectionException` the driver raised with `IsTransient` false and `OutcomeUnknown` true; a transient failure after a stream handed out its first row propagates without a retry; an `OutcomeUnknown` failure and any failure inside a user transaction are never retried.
A20. [test, high] A token cancelled before execution throws `OperationCanceledException` with no I/O; one cancelled while rows are read throws `OperationCanceledException`, unwrapped, and the connection returns to the source.
A21. [test, high] Inside a user transaction, a query runs on the transaction's connection and returns a row the transaction inserted and has not committed.
A22. [test, high] `Take(10).Where(c => c.Mood == m)` over a column of a PostgreSQL enum type returns the right rows on the server, the derived table passing the column uncast. A parameter compared with a `citext`, `jsonb` or `numeric`-mapped `int` column is cast `$n::<type>` and the query returns the right rows on the server; a `DateTime` parameter is never cast; a `DateTime` with the wrong `Kind` for a `timestamptz`, `timestamp` or `date`-mapped column (a `Local` value included) throws `ArgumentException` naming the column before any I/O; `Select(c => c.NumericInt / 2)` and `Where(c => c.NumericInt / 2 == 1)` return C#'s integer division on the server; a selected `numeric`-mapped integer, a text enum in a non-`text` column and a `date`-mapped `DateTime` are cast in the select list.
A23. [test, high] `c.Name == s || c.Name.StartsWith(s)` sends `s` as two parameters, raw and as an escaped pattern, and returns the rows LINQ to Objects returns. On the server, `Contains`, `StartsWith` and `EndsWith` with arguments holding `%`, `_` and `\` match them literally, and `Length`, `ToLower`, `ToUpper` and `Trim` (tabs, newlines and U+3000 included) return what LINQ to Objects returns over the seeded ASCII and whitespace rows, the oracle guarding NULL receivers.
A24. [test, high] `Contains` over an `int[]` (C# 14's span-bound form), a `List<T>`, a `HashSet<T>`, an `IEnumerable<T>`, a list of integer enums, a list of text enums, an empty collection and a collection holding null translates to `= ANY($n)` and returns the rows LINQ to Objects returns; an enum array and a nullable array do too, or, where the first task shows C# 14 does not bind them as §3.6 expects, the README names `Enumerable.Contains(array, x)` and that form is tested; a null collection throws `InvalidOperationException` before any I/O.
A25. [test, high] Enum comparisons with captured and constant values return the right rows for enums stored as integer and as text, `(c.TextStatus ?? Status.None) == value` included; an ordering comparison on a text enum throws `NotSupportedException`; a text-enum comparison with a value that has no member name throws `InvalidOperationException` before any I/O; comparing an integer-stored enum with a text-stored one throws `NotSupportedException` before any I/O.
A26. [test, high] A query's SQL is logged through the context's `ISimpleLogger` at `Information`, its parameter values only when sensitive data logging is on; a `DatabaseException` raised while rows are read is logged once at `Error`; `Take(5)` with no `OrderBy` logs one Warning per cached text, and `FirstOrDefaultAsync(predicate)` and `SingleAsync` log none.
A27. [test, high] A `MeterListener` sees `darkraise.data.query.cache_hits`, `cache_misses` and `cache_evictions` on the meter `Darkraise.Data`, tagged with the context type, matching the cache's own counts.
A28. [test, high] The behaviour suite holds at most one `IL2026`-suppressed method per projection form, one anonymous-type method (holding A10's anonymous-family cases) and one initializer method (holding its initializer cases); the data test app publishes with NativeAOT with no warning; and CI's `Data runs agree` step passes.
A29. [test, high] `x + y` on strings (null as empty), `??`, `?:`, `string.IsNullOrEmpty` and `Equals` translate and return what LINQ to Objects returns.
A30. [test, neg, high] `Take(-1)` returns no rows and `Skip(-1)` skips none, as in LINQ to Objects, without a server error.
A31. [test, high] A `decimal` comparison (`c.Balance >= x`) returns the right rows in the NativeAOT data test app.
A32. [test, high] `rows.json` holds no `"managed": "pending"` on the seven `data.postgres.orm.*` rows, `darkraise-bench list` prints them, and the `orm.bykey` runner reads the cache's counters and fails a row whose timed pass records a cache miss.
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

Not yet shown: the span-bound `Contains`, the typed scalar getters for an enum `TResult` and the entity shaper built
through `IEntityTypeVisitor` (§3.7) under NativeAOT, and the C# 14 trees of `Status[]`, `int?[]` and `string[]`
`.Contains(x)` (enums and `Nullable<T>` are not `IEquatable<T>`, so they may bind to another overload or not compile
inside an expression tree; the probe covered `int[]` only). Unverified — the plan's first task runs the first three
in the NativeAOT data test app and prints the three trees before the translator is built on them; a form that does
not bind as §3.6 expects is named in the README with `Enumerable.Contains(array, x)` as the form to write.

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

## Review rulings

Fable spec review, round 1, 2026-12-03 (`dforge:judge-fable`): 30 rulings, 3 items left to the owner (asked at the
spec review). Each ruling is applied in the section it names.

- R1 — every critic answer holds in the body; three are tightened by R2, R14 and R15 (Critic findings).
- R2 — a parameter slot is one occurrence of a maximal parameter-free subtree; two occurrences are two slots; a placeholder repeats only where the translator writes one slot twice (§3.4, §3.10, A6).
- R3 — an ordering not in the inner projection of a wrapped select becomes an extra aliased inner column the outer `ORDER BY` names and no shaper reads; orderings repeat unless the wrapping operator replaces or drops them (§3.5, A1, A13).
- R4 — aggregate and test terminals remove the select's orderings first (§3.5, A13).
- R5 — `MIN`/`MAX` keep the operand's store type; `AVG` of an integer is `AVG(x::double precision)`; numeric scale and float sums stated; `Min`/`Max` on an enum refused (§3.6, §3.8, §3.11, A12).
- R6 — "may be NULL" derived bottom-up; other two-valued predicates written `COALESCE(p, FALSE)`; a null parameter with no `IS NULL` rewrite is `FALSE`; NULL receivers stated; oracle guards receivers (§3.6, §3.11, A2, A3, A23).
- R7 — `DateTime` `Kind` follows `SqlDialect.DateTimeKindOf`, as saving checks it (§3.6, A22).
- R8 — conversions listed (transparent, cast, refused); no cast on a widened column compared within one operator family; `Equals` overloads named (decision 9, §3.6, A1).
- R9 — every SQL expression carries a mapping that passes through `COALESCE`, `CASE`, derived columns and `Nullable`; integer against text enum refused (§3.6, A25).
- R10 — arithmetic over a column stored off its written type casts the column first; every outermost select-list expression gets the select-list cast (§3.10, A22).
- R11 — the structural comparer's compared members stated; an unknown node kind is a miss (§3.4, A6).
- R12 — subexpressions printed by the module's own printer, constants as type names (§3.7, §3.8, A4).
- R13 — the paging Warning follows EF Core's two warnings; none for `Single` or a `First` with a predicate (§3.9, A26).
- R14 — a `MoveNextAsync` after the context's disposal ends the stream and throws `ObjectDisposedException` (§3.9, A16).
- R15 — the stream rents before taking the hold; a user transaction disposed under a stream defers like the context (§3.9, A16).
- R16 — the entity shaper is built through `RuntimeEntityType.Accept(IEntityTypeVisitor)` (applied as reuse of the existing visitor, which already carries the annotation); the first task runs it natively (§3.2, §3.7, Riskiest assumption).
- R17 — recognised `Contains` forms listed by generic type definition; closed switch to `AddArray<T>`; null collection refused; first task prints enum and nullable array trees (§3.6, Riskiest assumption, A24).
- R18 — A28 counts suppressed methods per form, A10's cases grouped into them (§3.11, A28).
- R19 — the `orm.bykey` runner reads the public instruments through a `MeterListener` (§3.4, §3.11, A32).
- R20 — a buffered retry builds a new result; a mid-read failure and a stream's opening failure are tested (§3.9, A19).
- R21 — decisions 7, 8 and 15 stand.
- R22 — decision 11 stands: ordering comparisons on a text enum throw; A25 rated high.
- R23 — decision 13 stands: public instruments, one meter per cache, tag `FullName`; A27 rated high (§3.4).
- R24 — decision 12 stands: a stream keeps streaming, retried only while opening; A19 rated high.
- R25 — Early CI stays `none` by the owner's rule of 2026-11-29 (Decisions).
- R26 — further differences stated: `Distinct` order, `NaN`, once-per-execution evaluation, string `Min`/`Max`, 42883, UTF-8 for `Trim`, 25P02 in a user transaction (§3.6).
- R27 — refusals named: sync operators with no async form, index/comparer/`Range` overloads, misplaced `ThenBy`, kindless parameters; failed translations not cached; evaluation exceptions propagate (§3.1, §3.4, §3.5, §3.6).
- R28 — `QueryRootExpression` overrides `VisitChildren` and `ToString` (§3.3).
- R29 — surface wording: which methods take a token, `GetAsyncEnumerator` re-executes, a non-nullable target is a value type (§3.1, §3.7).
- R30 — bookkeeping: register row 3's `RETURNING` part covered by epic 12; schema and quote goldens; CI minimum counts; README G3 row; literal `0` for `strpos`; A11's baseline (§3.10, §3.11, §3.12, A1, A11).

Round 2, 2026-12-03: R2, R3 and R16 hold. Three corrections applied: A13's server cases order by the unique key
`c.Id` so collation cannot change them (R3a); the extra inner column is added only for an ordering repeated outside
(R3b, §3.5); `Trim`'s whitespace parameter is a placeholder with no slot (R2a, §3.10). U1 to U3 go to the owner.

Owner answers at the spec review, 2026-12-03: U1 C# NULL order (decision 16), U2 two suppressions (decision 14),
U3 all five forms (decision 10).
