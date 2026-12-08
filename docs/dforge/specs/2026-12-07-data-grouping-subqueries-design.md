# Data grouping, set operations and subqueries — design

**Written 2026-12-07.** Data programme epic 17 (`docs/dforge/registers/2026-11-28-data-programme.md` row 17; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R30), on the query pipeline of
`docs/dforge/specs/2026-12-03-data-linq-queries-design.md` and the relationships of
`docs/dforge/specs/2026-12-06-data-relationships-design.md`. darkraise-framework at `69a5ccb92`, branch
`feat/data-grouping-subqueries` in `../darkraise-framework-ef`. Requirement register:
`docs/dforge/registers/2026-12-07-data-grouping-subqueries.md`.

**Execution strategy:** sequential — inline execution

**Depth:** standard — interface

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-07).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29).
2. **Scope past R30.** Asked which extra forms the epic also builds (recommended: date/time members only). Answer:
   **"Date/time members (Recommended), Top-N per group, Entity equality"** — all three.
3. **Element types of a collection in a projection.** Asked: entities only (recommended), entities and scalars, probe
   DTO lists too, or no collections. Answer: **"Entities and scalars"**: lists of entities through the model's typed
   code, lists of scalars through a closed switch per scalar kind; no enums, no DTOs.
4. **How the translator grows.** Asked: extend the translator, a normalising pre-pass, or do less. Answer: **"Extend
   the translator (Recommended)"**: grouping is state of the current select, a set operation a source kind, a subquery
   a nested translation; `QueryTranslator.cs` (1,879 lines) is split into partial files by concern.
5. **A correlated inner sequence that orders and pages per outer row.** Asked: `ROW_NUMBER()` for navigations, `LATERAL`
   on PostgreSQL, or both. Answer: **"ROW_NUMBER, navigations (Recommended)"**: a numbered derived table partitioned by
   the foreign key, as filtered Include (relationships decision 14); a paged inner over a set correlated by an arbitrary
   predicate is refused in a join position.

Proposed by the author (each stated where the design uses it, and shown to the owner at the spec review):

6. **A final `GroupBy` that returns groups is refused.** `IGrouping<TKey, TElement>` cannot be built without
   `MakeGenericType` (guard G1); a `GroupBy` must be followed by operators that reduce each group to its key,
   aggregates or the per-group elements of decision 2.
7. **`Where` after `GroupBy` is `HAVING`**, before or after the grouped `Select`. `OrderBy`, `Skip`, `Take`, `Distinct`
   and a further `Select` apply to the grouped select; a join, `SelectMany`, a second `GroupBy`, a set operation, an
   aggregate terminal, `Any` and `All` wrap it as a derived table first.
8. **Filtered and distinct aggregates use the `CASE` form on every provider**: `COUNT(CASE WHEN p THEN 1 END)`,
   `SUM(CASE WHEN p THEN x END)`, `COUNT(DISTINCT x)`; no `FILTER (WHERE …)`. One golden form serves four providers.
9. **C# semantics for aggregates** (LINQ epic decision 5): `Sum` is `COALESCE(SUM(x), 0)`; `Average` of an integer is
   computed in double; `Count()` is `COUNT(*)::integer`; `Select(x).Distinct().Count()` over a nullable `x` adds
   `MAX(CASE WHEN x IS NULL THEN 1 ELSE 0 END)` because SQL's `COUNT(DISTINCT)` skips NULL and C# counts it once;
   `Min`, `Max` and `Average` over no row are NULL, so a non-nullable target fails in the shaper with the existing
   NULL-into-non-nullable `InvalidOperationException` and a predicate is false.
10. **`Contains` over a subquery is `EXISTS` with C# equality**, not `IN`: one node (`SqlExists`), and `NullSemantics`
    already expands the equality.
11. **Scalar `First` and `FirstOrDefault` inside a lambda are `(SELECT … LIMIT 1)`**, as EF Core writes them.
    `Single` and `SingleOrDefault` are the same subquery with no `LIMIT`, so the server fails with SQLSTATE 21000 on a
    second row, which is C#'s outcome (owner, 2026-12-07, asked at the spec review: **"Server fails (Recommended)"**;
    for epic 21: SQLite takes the first row silently). `FirstOrDefault` and `SingleOrDefault` of a non-nullable numeric
    or `bool` scalar are `COALESCE(…, 0)` / `COALESCE(…, FALSE)`; of any other non-nullable value type they are refused
    with a message asking for the nullable cast (`(Guid?)o.Id`).
12. **Inside an expression subquery (`EXISTS`, a scalar subquery) every operator order translates**, paging included: a
    derived table inside the subquery may refer to the outer row (probe P1). Only join positions (a `SelectMany`
    inner, an entity-valued `First`, a collection, per-group elements) need decision 5's `ROW_NUMBER()` form.
13. **A captured composed query is spliced before the shape lookup.** A value whose static type is an `IQueryable`
    other than `DbSet<T>` is evaluated with the pre-splice shape's cached evaluators, its `Expression` replaces it,
    and the spliced tree is looked up again (repeated, depth bound 32 against a query that captures itself). Its
    provider must be the executing context's, else `InvalidOperationException` before any I/O; an `IQueryable` this
    module did not make is refused. `DbSet<T>` slots keep today's cheaper path and are now accepted in every subquery
    position. `FromSql` written inside a lambda is refused: build it outside and capture it. `RawQueryRootExpression`
    gains the owner (register row 7). A query held in a variable of another static type (`IEnumerable<int>`) stays
    refused, with a message that says to type the variable `IQueryable<T>`.
14. **Sequences inside a lambda** start at a collection or skip navigation of an entity in scope, a `DbSet<T>` slot, a
    spliced query, a `GroupJoin` group (so a standalone `GroupJoin` whose result selector aggregates its group
    translates) or a `GroupBy` group, and compose the same operators through `Queryable` or `Enumerable`;
    `AsQueryable()` is transparent.
15. **Set operations are a source**: `SqlSetSource(left, right, kind)` read as a derived table whose operands are
    parenthesised selects with module column aliases (SQLite's provider will wrap operands instead). `Concat` is
    `UNION ALL`. Operands must have one shape: the same entity type, the same scalar kind and enum mapping, or the same
    constructed type part by part; differing store types are cast to the kind's written type. An operand's orderings
    are dropped unless it pages. `Include` applies after the operation, never to an operand; a second operand that is
    not a query of this context is refused. Comparer and `*By` overloads are refused.
16. **Collections and joined elements are carried by the projection and joined when the result is produced** (owner,
    2026-12-07, asked whether an operator after a `Select` that holds a collection is refused or translated:
    **"Translate by wrapping"**). A collection (`c.Orders…ToList()`, `.ToArray()`, or bare), an entity-valued
    `First`/`FirstOrDefault`, and per-group elements are members of a `Select`'s result. Their source in a join
    position is a collection or skip navigation or a `GroupBy` group, composed with `Where`, `OrderBy`/`ThenBy`, `Skip`,
    `Take` and a `Select` to an entity or a scalar. `Where`, `OrderBy`/`ThenBy`, `Skip`, `Take` and a further `Select`
    after that `Select` apply to the results; the select is wrapped as a derived table before the joins when it pages
    (as Include does), so a page counts results. Rows are ordered by the query's orderings, the owner's identity, then
    each collection's order; two collections in one projection log a Warning of their own; `AsSplitQuery` does not
    apply to them. An entity-valued `First()` over no row yields `null`, as `FirstOrDefault()` does (owner, 2026-12-07:
    **"null (Recommended)"**).
17. **Per-group elements replay the `GroupBy`'s source.** The grouped select becomes a derived table and is
    `LEFT JOIN`ed to the source translated a second time, numbered `ROW_NUMBER() OVER (PARTITION BY <key> ORDER BY …)`,
    on key equality with C# semantics (probe P7) and the row-number range. A scalar read off one element
    (`g.OrderBy(…).First().Total`) is a correlated scalar subquery over the replayed source instead, correlated on the
    derived table's key columns: PostgreSQL refuses a subquery of a grouped select that reads an ungrouped outer
    column, which a key that is an expression would need (probe Q2). A `GroupBy` whose source pages (`Skip`, `Take`)
    is refused when its groups' elements are read, because two readings of one page need not hold the same rows
    (owner, 2026-12-07: **"Refuse (Recommended)"**).
18. **A `SelectMany` inner that orders without paging stays refused**: the ordering would not order the result.
19. **Entity equality compares keys.** `==`, `!=` and `Equals` between two entities of one type, or an entity and a
    captured entity value (its key parts become parameters; a null value is `IS NULL` on the foreign key or key);
    `Contains(entity)` over a navigation, a set or a subquery is `EXISTS`. Refused: an in-memory list of entities,
    entities of different types, `GroupBy` on an entity (candidate rows).
20. **Date and time members.** `Year`, `Month`, `Day`, `Hour`, `Minute`, `Second`, `DayOfYear`, `DayOfWeek`, `Date` on
    `DateTime` and `DateTimeOffset`; `Year`, `Month`, `Day`, `DayOfYear`, `DayOfWeek` on `DateOnly`; `Hour`, `Minute`,
    `Second` on `TimeOnly`; `DateOnly.FromDateTime`. PostgreSQL: `EXTRACT(<field> FROM x)::integer`, a
    `timestamp with time zone` operand first `AT TIME ZONE 'UTC'` so the result is the value C# reads (never the
    session time zone); seconds from `date_trunc('second', x)` so they truncate; `Date` is `date_trunc('day', x)`,
    `date_trunc('day', x, 'UTC')` for a `DateTime` stored as `timestamp with time zone`, or
    `date_trunc('day', x AT TIME ZONE 'UTC')` for a `DateTimeOffset`, whose `Date` is a `DateTime` of unspecified kind
    (§3.11). The text's literal list gains `'UTC'`, `'day'` and `'second'`. Methods (`AddDays`), `Millisecond`,
    `Ticks`, `TimeOfDay` and `TimeSpan` members stay candidate rows.
21. **Shaping.** `IGroupingShaper` gains a completion step, so a result holding an array or a constructor-bound list is
    built when its rows end. Entity lists are built through the two-level model visitor; scalar lists through a closed
    switch over the scalar kinds and their nullable forms, as `List<T>`, `T[]` or the navigation's own collection type.
    A scalar list keeps the target's key as hidden columns to tell an absent row from a NULL element and to hold each
    element once.

Early CI: none

Finish: merge

Worktree: in-place

The `Early CI:` line is the owner's answer at the spec review (2026-12-07: **"No early run (Recommended)"**), which
keeps the rule of 2026-11-29 (CI once per epic); the spec was approved the same day (**"Approve and run
unattended"**). `Finish:`
and `Worktree:` follow the owner's rules of the same day (merge a green data branch into local `master`; data work only
in `../darkraise-framework-ef`).

## 1. Goal

LINQ queries that summarise and nest: `GroupBy` with aggregates and `HAVING`, the four set operations, and sequences
inside a lambda (a collection navigation, a set, a captured query, a group) as `EXISTS` and scalar subqueries, as
joined collections in a projection and as top-N-per-group; with entity equality and date and time members, so
a query can ask "orders per customer per month" or "each customer with its three latest orders" in one statement. Every
form is one parameterized PostgreSQL statement, returns what LINQ to Objects returns over the same rows (the stated
differences aside), publishes with NativeAOT at zero warnings and runs against PostgreSQL 14 and 18.

## 2. Scope

In (register rows 1 to 11):

- R30 (rows 1 to 3). `GroupBy` with one key or an anonymous composite key, the element-selector and result-selector
  overloads, and `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average` over a group, each optionally over `Where`,
  `Select` and `Distinct`; `HAVING`. `Union`, `Concat`, `Intersect`, `Except`. Subqueries in any lambda: `Any`, `All`,
  `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average`, `Contains`, scalar `First…`/`Single…`.
- Row 4: collection navigations in predicates and projections. Row 5: a `SelectMany` inner that pages. Row 6: captured
  composed queries. Row 7: the foreign-context check for `FromSql` roots.
- Rows 8 to 11 (decisions 2 and 3): date and time members; top-N per group; entity equality; collections of entities
  and of scalars in a projection.
- Golden SQL, behaviour-suite rows on postgres-14 and postgres-18 (under the JIT and in the NativeAOT app), the gate
  check's literal list, README and porting-guide text, the raised CI test floors.

Out (candidate rows, added when a consumer needs one):

- A final `GroupBy` returning groups (decision 6); `g.Any`, `g.All` and `g.Contains` over a `GroupBy` group; `GroupBy`
  on an entity; a `GroupBy` or set-operation overload taking a comparer; `DistinctBy`, `UnionBy` and the other `*By`
  operators; `Last`, `Reverse`, `ElementAt`, `SkipWhile`, `TakeWhile`, `Zip`, `Aggregate`.
- Register row 5's remainder: a `SelectMany` inner that orders without paging (decision 18: the ordering would not
  order the result), and a paged inner over a set or captured query correlated by a predicate, or whose own lambdas
  read the outer row (decision 5: both need `LATERAL`).
- Collections of DTOs or enums in a projection; a collection inside a collection or inside a nested object; a collection or an entity-valued
  `First` over a correlated set or a `GroupJoin` group instead of a navigation or a `GroupBy` group; after a projection
  that holds a collection, `Distinct`, `GroupBy`, a join, `SelectMany`, a set operation, and reading the carried
  collection as a sequence (`x.Orders.Any()`); `LATERAL`; an entity-valued `Single` in a projection; window
  functions beyond `ROW_NUMBER()`.
- An in-memory list of entities in `Contains`; equality of entities of different types or of keyless entities; an
  entity as a join key.
- Date and time methods (`AddDays`), `Millisecond`, `Ticks`, `TimeOfDay`, `TimeSpan` members.
- `ExecuteUpdateAsync`, `ExecuteDeleteAsync` and concurrency tokens (epic 18).
- The other providers. For epic 21: MySQL before 8.0.31 has no `INTERSECT` or `EXCEPT`; SQLite does not accept a
  parenthesised set operand (decision 15).

## 3. Design

### 3.1 The public surface

No public type or member is added. The epic changes which trees the existing surface translates: `Queryable` and
`Enumerable` operators composed on a set, and the terminal operators of `DataQueryableExtensions`. `IGrouping<TKey,
TElement>` appears only as the element type between a `GroupBy` and the operator that reduces it. Layer table and guard
rules G1 to G8 are unchanged; every new type is internal to `Darkraise.Data.Query` or `Darkraise.Data.Sql`.

### 3.2 The translator's structure

`QueryTranslator.cs` is split first, in one move-only commit that leaves every golden text byte-identical:
`QueryTranslator` and its nested `Translation` become `partial`, one file per concern (`QueryTranslator.cs` for the
entry point, the elements and the operator switch; `.Joins.cs`; `.Includes.cs`; `.Projections.cs`; `.Wrapping.cs`).
This epic adds `.Grouping.cs`, `.SetOperations.cs`, `.Subqueries.cs` and `.Collections.cs`.

`Translation` stays one select under construction (decision 4). It gains:

- **Grouping state**: the `GROUP BY` expressions and the `HAVING` predicate of the current select, beside its source,
  filter, orderings, paging and distinctness. `Wrap` writes both into the derived table and clears them.
- **Two elements.** `GroupingElement(Key, Rows, Source)`: the result of a `GroupBy` with no result selector, holding
  the key's element (a scalar, or a `NewElement` for a composite key), the element of the rows before grouping (after
  the element selector, when there is one), and the `GroupBy` call, whose source tree §3.8 translates again.
  `CollectionElement(Owner, Steps, Kind, ResultType)`: a collection or joined element a projection carries, holding the
  owner's key expressions and the sequence's steps, joined when the result is produced (§3.8).
- **Nested translations.** `InnerQuery` already runs a `Translation` that shares the parameter plans, the alias counter,
  the scope (outer lambda parameters and their elements) and the set slots. Subqueries, set operands and replayed
  sources use it; its restriction of a set slot to a `SelectMany` inner (`setRoots`) is removed: a `DbSet<T>` slot is a
  root in every nested position, and its value is checked at execution as today (`QueryText.SetSlots`).
- **Binding first.** `ExpressionTranslator.Visit` asks the translation's binder before it handles a node. The binder
  now also binds a subquery call (§3.6), a group aggregate (§3.4), an entity comparison (§3.10) and a `Contains` over a
  sequence, so `ExpressionTranslator` never sees one. `ExpressionTranslator.Translate` becomes re-entrant (it restores
  the binder it found instead of clearing it), because a subquery's lambdas are translated while the outer lambda is.
  `RefuseSubqueries`, `RefuseCollections` and the two messages naming epic 17 are deleted.

### 3.3 SQL tree and dialect

Additions to `Darkraise.Data.Sql`:

| Node | Text (PostgreSQL) |
|---|---|
| `SelectExpression.GroupBy`, `.Having` | `… WHERE … GROUP BY a, b HAVING p ORDER BY …` |
| `SqlAggregate.Filter`, `.Distinct` | `COUNT(CASE WHEN p THEN 1 END)`, `SUM(CASE WHEN p THEN x END)`, `COUNT(DISTINCT x)`, `SUM(DISTINCT x)`, `AVG(DISTINCT x)` |
| `SqlScalarSubquery(Select, Kind, StoreType, MayBeNull)` | `(SELECT … )` |
| `SqlSetSource(Left, Right, Kind, Alias)`, `Kind` `Union`, `UnionAll`, `Intersect`, `Except` | `((SELECT …) UNION (SELECT …)) AS "t2"` |
| `SqlDatePart(Field, Operand)` | `EXTRACT(YEAR FROM x)::integer`; `Second`: `EXTRACT(SECOND FROM date_trunc('second', x))::integer` |
| `SqlDateTruncate(Unit, Operand, Utc)` | `date_trunc('day', x)`; with `Utc`: `date_trunc('day', x, 'UTC')` |
| `SqlAtUtc(Operand)` | `x AT TIME ZONE 'UTC'` |

`SqlLiteralKind` is unchanged: the dialect writes `'UTC'`, `'day'` and `'second'` as part of the three date nodes'
text, as it writes the `0` of `COALESCE(SUM(x), 0)`, so no expression can hold one as a literal; the module's literal
list (LINQ spec §3.10, the README and the gate check) names the three. An aggregate with a filter keeps the
existing outer forms (`COALESCE(SUM(…), 0)` and its cast). A filtered `COUNT` writes the literal `1`; the NULL term of
decision 9 is built from existing nodes. `SqlDialect` gets one overridable member per new text form (the set-operation
keyword and operand form, the date part, the truncation, the UTC conversion); the PostgreSQL dialect implements them.

`NullSemantics` (§3.12) and `QueryPrinter` learn every new node. Aliases stay unique per statement: nested
translations share the counter.

### 3.4 Grouping and aggregates

**`GroupBy`.** The four overloads without a comparer translate. The key selector is a scalar expression or an anonymous
type or constructor call whose parts are scalars (`o => new { o.CustomerId, o.PlacedOn.Year }`); it is translated once,
its SQL expressions become the select's `GROUP BY` and the same expressions are what `g.Key` and `g.Key.Year` read, so
a value in a key is one placeholder in both places (probe P2b). A key part may read through a reference navigation
(`o.Customer.Name`, which joins) or be a value (`GroupBy(o => 1)`, probe Q1). A key that is an entity or holds one is
refused (decision 19). A select that pages, is distinct or is already grouped is wrapped before the `GroupBy`; its
orderings are dropped, as `Distinct` drops them.

**Reading a group.** In a lambda over the groups (`g`), or the result selector's two parameters:

| C# | SQL |
|---|---|
| `g.Key`, a member of a composite key | the key expression |
| `g.Count()`, `g.LongCount()` | `COUNT(*)::integer`, `COUNT(*)` |
| `g.Count(p)`, `g.Where(p).Count()` | `COUNT(CASE WHEN p THEN 1 END)::integer` |
| `g.Sum(x => e)`, `g.Select(x => e).Sum()` | `COALESCE(SUM(e), 0)`, cast as today |
| `g.Min(…)`, `g.Max(…)` | `MIN(e)`, `MAX(e)` |
| `g.Average(…)` | `AVG(e)`, an integer operand cast to `double precision` first |
| `g.Where(p).Sum(x => e)` and the other aggregates over `Where` | the operand as `CASE WHEN p THEN e END` |
| `g.Select(x => e).Distinct().Count()` | `COUNT(DISTINCT e)::integer`; when `e` can be NULL, `(COUNT(DISTINCT e) + COALESCE(MAX(CASE WHEN e IS NULL THEN 1 ELSE 0 END), 0))::integer` |
| `g.Select(x => e).Distinct().Sum()`, `.Average()` | `SUM(DISTINCT e)`, `AVG(DISTINCT e)`; `Distinct` before `Min` or `Max` changes nothing and is dropped |

Several `Where` calls are one conjunction; a filter before `Distinct().Count()` goes into both terms. The chain between
`g` and its aggregate holds only `Where`, one `Select` and `Distinct`, in that order; anything else is refused naming
the three. `Distinct().Count()` over an element that is not one scalar is refused. `Min` and `Max` of an enum stay
refused, as for the terminals. Reading the elements of a group is §3.8.

**After the `GroupBy`** (decision 7). While the select is grouped and neither pages nor is distinct, `Where` adds to
`HAVING`, whether it reads the groups (`Where(g => g.Count() > 1)`) or the members of a grouped `Select`
(`Where(x => x.Total > t)`). `OrderBy`/`ThenBy`, `Skip`, `Take`, `Distinct` and a further `Select` apply to the grouped
select, with the existing wrapping rules after `Skip`, `Take` and `Distinct`. `Join`, `GroupJoin`, `SelectMany`, a second
`GroupBy`, the aggregate terminals, `AnyAsync` and `AllAsync` wrap the grouped select as a derived table first, so
`GroupBy(…).Select(…).CountAsync()` counts the groups; a set operation takes the grouped select whole as its
parenthesised operand (§3.5), which reads the same. The scalar terminals directly over the groups translate the same
way: `GroupBy(k).CountAsync()`, `LongCountAsync()`, `AnyAsync()` and `AllAsync(g => …)` read the derived table of key
columns, so `GroupBy(k).Where(g => g.Count() > 1).CountAsync()` counts the duplicated keys. A query that returns rows
(`ToListAsync`, `FirstAsync`, a stream) while its element is still a `GroupingElement` is refused (decision 6): "a
GroupBy must be followed by a Select of each group's Key, aggregates or elements."

**A subquery in a lambda over groups.** PostgreSQL refuses a subquery of a grouped select that reads an ungrouped
outer column (SQLSTATE 42803, probe Q2), which a key that is an expression needs (`GroupBy(o =>
o.PlacedOn.Year).Select(g => new { g.Key, N = db.Holidays.Count(h => h.Year == g.Key) })`). So a lambda over groups
that holds a subquery of §3.6 (anything but the aggregates of the table above) is translated in two steps, as §3.8
step 1 does for element reads: its aggregates go into the grouped select, the select is wrapped, and the lambda is
translated over the derived table's key and aggregate columns. A `Where` of that kind is then a plain filter over the
derived table, which selects the same groups as `HAVING` would.

**Differences from LINQ to Objects**, stated in the README: groups arrive in no order unless the query orders them
(LINQ to Objects yields them by first occurrence); `Min`, `Max` and `Average` over no row (possible only over `Where`)
are NULL, which a non-nullable target refuses with the shaper's NULL-into-non-nullable `InvalidOperationException`
where C# throws its own; a string key groups by the database's collation; `Count()` above `int.MaxValue` raises the
server's 22003.

### 3.5 Set operations

`Union`, `Concat`, `Intersect` and `Except` with two arguments translate (decision 15). The second argument is a tree:
`Queryable` inlines an `IQueryable` argument's expression, so a query of this context arrives as its operators and
root, and anything else (an in-memory collection) arrives as a value and is refused. A root of another context is
caught by the foreign-root check (§3.7).

The left operand is the select built so far, with its own filter, grouping, distinctness and paging; the right operand
is a nested translation of the second argument. Each is written in parentheses with the module's column aliases (`c0`,
`c1`, …), keeps its orderings only when it pages, and the pair becomes `SqlSetSource` under a new alias, which the
select that follows reads like any derived table. `Concat` is `UNION ALL`; the other three are SQL's distinct forms,
which match C#'s set semantics, NULLs equal included.

Operands must have one shape, compared part by part: two entities of one entity type (columns in model order); two
scalars of one `ScalarKind` and one enum mapping; two objects of one constructed type whose constructor arguments and
bound members pair up by parameter and by member (an initializer's bindings in another order are re-ordered; a member
bound on one side only is refused). Parts whose store types differ (`varchar(20)` and `text`) are cast on both sides to
the kind's written type. A result column can be NULL when either side's can. A mismatch is refused naming both parts.

`Include` written on an operand is refused ("Include applies after the set operation"); written after the operation it
includes into the result's entities as usual. An operand whose projection holds a collection or a joined element
(§3.8) is refused. `AsNoTracking` on either operand makes the query untracked, as anywhere in a tree today, and so
does a `Database.SqlQuery<T>` root as either operand, whose rows are never tracked (today's check follows the first
argument only and is widened to both).

Stated differences: the result has no order unless the query orders it after the operation; `Union`, `Intersect` and
`Except` compare strings by the database's collation; a column type with no equality (`json`) fails on the server
(SQLSTATE 42883).

### 3.6 Subqueries in a lambda

**Where a sequence starts** (decision 14), inside any lambda:

| Start | Reads |
|---|---|
| `c.Orders`, `p.Tags`: a collection or skip navigation of an entity in scope | the target's table (through the join table), filtered by the owner's key |
| a `DbSet<T>` slot (`db.Orders`) | the set's table; the value must be a set of the executing context |
| a spliced captured query (§3.7) | its tree |
| a `GroupJoin` group (`g` in the result selector, or carried in a projection) | the inner sequence, filtered by the key condition |
| a `GroupBy` group | §3.4 for aggregates, §3.8 for elements |

The operators composed on it may be `Queryable`'s or `Enumerable`'s (a navigation is an `IEnumerable<T>`);
`AsQueryable()` is transparent. The sequence is translated by a nested translation whose scope holds every outer lambda
parameter, so any of its lambdas may read the outer row.

**Expression positions.** A call that reduces the sequence to one value, anywhere a value or predicate may stand:

| C# | SQL |
|---|---|
| `s.Any()`, `s.Any(p)` | `EXISTS (SELECT 1 FROM … WHERE …)` |
| `s.All(p)` | `NOT EXISTS (SELECT 1 FROM … WHERE NOT p)`, `p` two-valued |
| `s.Contains(x)` | `EXISTS (SELECT 1 FROM … WHERE <element> = x)` with C# equality (decision 10); an entity `x` compares keys (§3.10) |
| `s.Count()`, `s.Count(p)`, `s.LongCount()` | `(SELECT COUNT(*)::integer FROM … WHERE …)` |
| `s.Sum(…)`, `s.Min(…)`, `s.Max(…)`, `s.Average(…)` | `(SELECT COALESCE(SUM(e), 0) FROM …)`, `(SELECT MIN(e) FROM …)`, … |
| `s.Select(o => o.Total).First()`, `s.First().Total`, with `FirstOrDefault`, each also taking a predicate | `(SELECT e FROM … ORDER BY … LIMIT 1)` |
| the same with `Single`, `SingleOrDefault` | `(SELECT e FROM … WHERE …)`: no `LIMIT`, orderings dropped |

Inside these, every operator and operator order of the outer level translates, paging, `Distinct`, joins, grouping and
set operations included, with the existing wrapping rules (decision 12, probes P1 and Q8); a sequence that ends in
`Count` after `Distinct` or paging counts the derived table. The existing `Contains` over a collection value keeps its
array form: it applies when the receiver is a value that is not a query.

**One element as a value** (decision 11). The sequence's element must be a scalar when `First…` or `Single…` is
reached, directly or through the members read from an entity (`s.First().Customer.Name` joins inside the subquery). The
subquery can be NULL when no row matches: in a predicate that is false, in a projection a nullable member is `null` and
a non-nullable one fails in the shaper with the NULL-into-non-nullable `InvalidOperationException`, which is also what
`First()` on no row deserves. `FirstOrDefault` and `SingleOrDefault` of a non-nullable numeric or `bool` scalar are
`COALESCE((SELECT …), 0)` and `COALESCE((SELECT …), FALSE)`; of another non-nullable value type (`Guid`, `DateTime`, an
enum) they are refused, asking for the nullable form (`Select(o => (Guid?)o.Id).FirstOrDefault()`). `Single` and
`SingleOrDefault` have no `LIMIT`: a second row makes the server fail the statement with SQLSTATE 21000 ("more than
one row returned by a subquery used as an expression"), surfaced as the driver's `DatabaseException` where C# throws
`InvalidOperationException`; the README and the porting guide say so. An
entity-valued `First` that is not followed by a member is a join position (§3.8) or an entity comparison (§3.10);
anywhere else it is refused.

**A standalone `GroupJoin`.** `customers.GroupJoin(orders, c => c.Id, o => o.CustomerId, (c, g) => new { c.Name, N =
g.Count() })` translates: each read of `g` is a correlated subquery over the inner sequence under the key condition,
and each read translates the inner sequence's tree again under aliases of its own (the `GroupElement` keeps the tree).
A group carried in a projection (`(c, g) => new { c, g }`) is read the same way by a later operator.
The `GroupJoin` + `SelectMany(… DefaultIfEmpty())` form keeps its `LEFT JOIN`. A group that reaches the query's result
unreduced stays refused.

**Includes, tracking.** An `Include` inside a sequence reduced to a value is ignored, as the scalar terminals ignore
one (relationships A29); in a set operand or a join position it is refused. `AsNoTracking`, `AsSplitQuery` and
`AsSingleQuery` stay query-wide wherever they are written, as `SlotWalker` reads them today and as EF Core does: a
captured query built with `AsNoTracking()` and used only in a predicate makes the outer query's entities untracked.
The README says so. `FromSql` called inside a lambda is refused ("build the FromSql query outside the lambda and
capture it"): its holes would mix with the lambda's parameters.

### 3.7 Captured queries, the cache and the foreign-context check

A captured query inside a lambda (`Where(c => recent.Any(o => o.CustomerId == c.Id))`, `recent` an
`IQueryable<Order>`) is a subtree with no lambda parameter, so `SlotWalker` makes it a value slot (decision 13).

- **Splice, a step of its own.** A `QuerySplicer` runs before the text lookup, called by `QueryExecutor.Prepare` and
  by the golden-SQL seam `ContextQueryProvider.StatementsForTest`; the cache only stores and finds shapes and texts.
  It finds or captures the tree's shape, which yields the slot values through the shape's cached evaluators. A shape
  that has slots whose static type is `IQueryable` (and not `DbSet<T>`) is a *splice shape*: it holds no text. For each
  such slot the checks below run, then the value's `Expression` replaces the slot's subtree in the live tree; the step
  repeats on the spliced tree until its shape has no such slot. `Prepare` then looks up the text of the final tree and
  runs the foreign-root walk over that final tree, on every execution, because roots compare by entity type only.
- **Checks, at each splice, before the spliced tree is looked up or translated**, in this order. A null value throws
  `InvalidOperationException`. A value that is not a query of this module (its `Provider` is no
  `ContextQueryProvider`: `list.AsQueryable()`) throws `NotSupportedException`. A query of this module whose `Provider`
  is not the executing context's throws `InvalidOperationException` (the existing "a query reads only the sets of the
  context that runs it" message), so a context of another model fails here and not with "the entity type is not in
  the model". More than 32 splices throws `InvalidOperationException` naming a query that captures itself.
- **Operators composed on a captured query inside the lambda** (`recent.Where(o => o.Total > t).Any(…)`): the whole
  call has no lambda parameter, so it is one slot; its evaluator runs `Queryable.Where` on each execution and the
  result's `Expression` is spliced. The values of the composed lambdas are parameters of the final text like any other.
- **A query behind another static type.** A value that is a query of this module at run time in a slot typed
  otherwise (`IEnumerable<int> ids = db.Customers.Select(c => c.Id)`) is not spliced. Today it fails when the null
  pattern enumerates it, with the "use ToListAsync" message; it now fails before any I/O with `NotSupportedException`
  saying to type the variable `IQueryable<T>`.
- **What is shared.** Two executions share a text exactly when their final trees have one shape, so two captured
  queries of different shapes never share a text, and the captured query's own values are parameters of the final
  text. A slot typed `IQueryable<T>` that holds a `DbSet<T>` splices to that set's root.
- **Cache bookkeeping.** A splice shape is listed in the cache's table when it is first captured, carries a stamp
  refreshed on each match, counts as one entry against the cache's capacity and is removed by the same eviction sweep
  as a text; `ShapeCount` and `TextsPerShape` document that a splice shape holds no text. The uncached path (a tree
  its own shape cannot match) splices too, capturing each level anew.
- **Cost.** One extra shape match and one tree rewrite per execution and per level of capture; a query with no
  captured query pays one type test per slot of a new shape and nothing per execution.
- **`FromSql` roots carry their owner** (register row 7). `RawQueryRootExpression.Create` sets `Owner`, for `FromSql`,
  `FromSqlRaw`, `SqlQuery` and `SqlQueryRaw`, so the foreign-root walk refuses
  `ctxA.Customers.Join(ctxB.Orders.FromSql(…), …)` and a raw root of another context inside a captured query of the
  executing context, with the same `InvalidOperationException`; its message names the root's origin (`FromSql`,
  `SqlQuery`) where it says `DbSet<T>` for a set.

### 3.8 Join positions: paged inner sequences, collections, one element, per-group elements

A join position is where the sequence's rows become rows of the statement. `LATERAL` is not used (decision 5).

**`SelectMany` with a paged inner** (register row 5).

| Inner | SQL |
|---|---|
| a navigation with `Where`, `OrderBy`/`ThenBy`, `Skip`, `Take` (`c.Orders.OrderBy(o => o.PlacedOn).Take(3)`) | `INNER JOIN` (`LEFT JOIN` with `DefaultIfEmpty`) to a derived table of the targets numbered `ROW_NUMBER() OVER (PARTITION BY <foreign key> ORDER BY <orderings, key>)`, `ON` the key and `rn > skip AND rn <= skip + take`, each a parameter: filtered Include's form (relationships §3.7) |
| an uncorrelated sequence that pages | `CROSS JOIN` to its derived table, as an uncorrelated inner today |
| a set or captured query correlated by a predicate that pages | refused: it needs `LATERAL` |
| any inner that orders and does not page | refused (decision 18): "order the result after the SelectMany" |

**One builder, and what a paged inner may read.** Every numbered derived table of this section (the paged `SelectMany`
inner, a composed collection, one element, a per-group replay) is built by filtered Include's builder (`Filtered`),
generalised to take the steps (`Where`, orderings, `Skip`, `Take`, the element `Select`) and the partition key. A
reference navigation read by one of the steps (`o.Product.Price`) joins inside the derived table. The steps of a paged
join position may read only the inner element and values: one that reads the outer row (`c.Orders.Where(o => o.Total >
c.MinTotal).Take(3)`, `g.Where(o => o.Total > g.Average(x => x.Total)).Take(2)`) is refused with the `LATERAL` reason,
because a derived table cannot see a sibling's columns and a filter moved to the `ON` would leave the row number
counting unfiltered rows.

**Collections in a projection** (register rows 4 and 11, decision 16). In a `Select`, a member (or the whole result)
may be a collection: a collection or skip navigation, bare or composed with `Where`,
`OrderBy`/`ThenBy`, `Skip`, `Take` and one `Select` to an entity or a scalar, optionally ended by `ToList()` or
`ToArray()`. It is a `LEFT JOIN`: to the target's table for a bare navigation, to the builder's derived table as soon
as the collection composes anything (numbered only when it pages; an unpaged step that reads the outer row puts its
predicate in the `ON`). The select then orders by the query's orderings, the result's identity, and each
collection's orderings followed by the target's key, so one result's rows are consecutive.

The result's identity is the root entity's key when the select reads one keyed entity and no join precedes the
collections, a distinct root included (distinct rows of one entity have distinct keys). Otherwise (a join, a keyless
root, a projected root) the select is first wrapped with a row number, the form Include uses for a repeated root
(relationships §3.7), and the number is the identity; a distinct select is wrapped once on its own and numbered in a
second derived table, because a row number beside `DISTINCT` would make every row distinct. A grouped result's
identity is the derived table's key columns, NULL equal to NULL, so the NULL-key group is one result. A root that
pages is wrapped before the collections join, so the page counts results; `FirstAsync` and `SingleAsync` over such a
projection limit results the same way.

**One element** (decision 16). `c.Orders.OrderByDescending(o => o.PlacedOn).First()` or `FirstOrDefault()` as a member
of a projection is a `LEFT JOIN` to the numbered derived table with `rn <= 1`, shaped as an optional entity:
`null` when there is none, for `First()` too (as a missing optional principal reads, relationships §3.6).

**Carried, then joined** (decision 16). The `Select` does not join: its element carries each collection and joined
element as a `CollectionElement`, with the owner's key expressions as hidden columns, the way an entity element carries
its includes. The operators after it apply to the select of the other members: `Where`, `OrderBy`/`ThenBy`, `Skip`,
`Take` (with the existing wrapping rules, the hidden columns riding through each wrap) and a further `Select`, which
may carry a collection member on as a member of its own result or drop it. When the result is produced the carried
collections are joined, after the select is wrapped if it pages, and the ordering of the paragraph above is written.
`CountAsync`, `AnyAsync` and the other scalar terminals drop the carried collections, as they ignore includes. Refused
after such a `Select`: `Distinct` (C# compares the list members by reference, so nothing would be removed), `GroupBy`,
`Join`, `GroupJoin`, `SelectMany`, a set operation, and a lambda that reads a carried collection as a sequence
(`Where(x => x.Orders.Any())`): "filter on the navigation before the Select".

**Per-group elements** (register row 9, decision 17). In a `Select` directly over the groups (or a result selector),
`g` may also be read as elements: `g.OrderBy(…).Take(n).ToList()`, `g.ToList()`, `g.Select(o => o.Total).ToArray()`,
`g.OrderByDescending(…).First()`, and one scalar of one element, `g.OrderBy(…).First().Total`. The translation:

1. The lambda's aggregates are translated into the grouped select, which is then wrapped: the derived table holds the
   key parts and each aggregate, one row per group.
2. For each element read, the `GroupBy`'s source tree is translated again by a nested translation (with the element
   selector, the read's own `Where` and `Select`), and the key selector over it gives the replay's key columns.
3. A list or an entity-valued `First` is a `LEFT JOIN` to the replay numbered `ROW_NUMBER() OVER (PARTITION BY <key
   columns> ORDER BY <the read's orderings, the element's key when it has one>)`, `ON` each key part equal with C#
   equality (two NULLs match, probes P7 and Q7) and the row-number range. The row number is the element's identity.
4. A scalar of one element is `(SELECT e FROM <replay> WHERE <key parts equal> ORDER BY … LIMIT 1)`, correlated on the
   derived table's columns (probe Q2).

After such a `Select` the query is no longer grouped: it is an ordinary select over the derived table, a later
`Where` is a plain filter, and lists and entity-valued `First`s are carried and joined like a navigation's (step 3's
join is written when the result is produced). Element
reads in a `Where` or `OrderBy` over the groups are refused ("read the element in the Select, then filter"). A `GroupBy`
whose source pages is refused when elements are read (decision 17). A raw SQL source is read twice in one statement, in
one snapshot; the README says a volatile function in it is evaluated twice.

**Rules common to collections and joined elements.** The element type is an entity or a scalar that is not an enum
(decision 3); a collection of objects, of enums or of collections is refused. They are
direct members of the result or the result itself: one inside a nested object (`new { c.Name, Inner = new { Orders =
… } }`) is refused. A conversion C# inserts around one (`List<Order>` to `IReadOnlyList<Order>`) is accepted.
`AsSplitQuery` does not split them. Two or more collections in one projection multiply rows; the context log writes a
Warning once per shape with a text of its own, naming the members and saying to load one collection per query, and
writes it whatever splitting behaviour is set, since the split does not apply. Entities in them are tracked and identity-resolved
like any entity of a result, or new objects under `AsNoTracking`; no navigation is marked loaded.

### 3.9 Shaping

**Plans.** `ProjectionPlan` gains `CollectionProjection(Element, Kind, ResultType, Identity)`: the element's plan (an
`EntityProjection` or a `ScalarProjection`), whether a list, an array or the navigation's collection type is built,
and the ordinals of the element's identity (the target's key columns, or the row number of a paged or per-group
collection), hidden columns when the element is a scalar. A plan that holds one records the ordinals of the result's
identity. Plans are made when the result is produced, after the carried collections are joined (§3.8), so a shaper
never sees a collection that a later `Select` dropped.

**The completion step** (decision 21). `IGroupingShaper<T>` gains `T Complete(object state)`, and `ElementReader` takes
its result from it when a run of rows ends, instead of from `Begin`. `IncludeShaper` returns the root it already
built. A `NewShaper` whose plan holds a collection defers construction: `Begin` reads the row's other arguments and
bound values and starts each collection, `Continue` adds the row's element to each collection when the result's
identity is unchanged (and returns false, having read nothing, when it differs), and `Complete` builds each array and
invokes the constructor. A query whose whole result is one collection per row-run uses the same shaper. Results still
stream: one is complete when the next row starts another or the rows end.

**Elements.** A row adds an element when its identity columns are not NULL (a `LEFT JOIN` that found nothing adds
none) and differ from every identity the collection already holds, so two collections joined side by side each hold
their elements once, in first-occurrence order, which is each collection's own order. A scalar element is read from
its own column and may be `null`.

**Building the collections.** `List<TEntity>`, `TEntity[]` and the navigation's collection type are built inside the
element type's generic visit (`RuntimeEntityType<T>.Accept`, the two-level visitor of relationships §5), so no generic
type is made at run time. A scalar list is built by a closed switch over the `ScalarKind`s and their nullable forms
(`List<int>`, `List<int?>`, `List<string>`, `List<Guid>`, …): each case is written out, so NativeAOT compiles each
instantiation. A bare sequence member (`IEnumerable<decimal>`) receives a `List<T>`. Guard G1 keeps `MakeGenericType`
out; no entry is added to the G2, G3 or G4 allow lists.

### 3.10 Entity equality

Decision 19. The binder handles `==`, `!=`, `a.Equals(b)` and `Contains` when an operand resolves to an entity:

| C# | SQL |
|---|---|
| `o.Customer == other.Customer`, `a == b`: two entities of one entity type | each key part equal; a reference navigation on the dependent side is read as its foreign-key columns, with no join |
| `o.Customer == customer`, `customer` a captured value of the entity's type | each key part compared with a parameter read from the value through the key property's getter |
| the same with a null value | the existing null test: `IS NULL` on the foreign key or the key |
| `c.Orders.Contains(order)`, `db.Orders.Where(…).Contains(order)`, `s.Contains(o.Parent)` | `EXISTS (SELECT 1 FROM … WHERE <key parts equal>)` |

An optional entity's key columns can be NULL, so the comparison goes through `NullSemantics`: two absent entities are
equal, as two `null`s are. The parameter of a key part is one plan per part: `ParameterKey` gains a third member, the
part's index, beside the slot and the transform (a key part that is an enum needs both); its value is read when the
parameters are written, and logged only under sensitive data logging, like any value. Every key part has a getter: an
application type's key holds no shadow property (relationships §3.2). The foreign-key shortcut is always valid,
because every foreign key targets the primary key (`HasPrincipalKey` is out, relationships decision 8). A captured
value whose runtime type is not the entity type throws `InvalidOperationException` before any I/O. Refused: operands of
different entity types, a keyless entity type, a collection value of entities (`list.Contains(o.Customer)`), an entity
as a `GroupBy`, `OrderBy` or join key.

### 3.11 Date and time members

Decision 20. `ExpressionTranslator.Member` and `Call` gain, on a column or expression of the type (and through
`Nullable<T>.Value`):

| Type and store type | Members | SQL |
|---|---|---|
| `DateTime` on `timestamp`; `DateOnly` on `date` | `Year`, `Month`, `Day`, `DayOfYear`, `DayOfWeek`; `DateTime` also `Hour`, `Minute`, `Second` | `EXTRACT(YEAR FROM x)::integer`, `MONTH`, `DAY`, `DOY`, `DOW`, `HOUR`, `MINUTE`; `Second`: `EXTRACT(SECOND FROM date_trunc('second', x))::integer` |
| `DateTime` or `DateTimeOffset` on `timestamp with time zone` | the same | the same over `x AT TIME ZONE 'UTC'` |
| `TimeOnly` on `time` | `Hour`, `Minute`, `Second` | as above |
| `DateTime` on `timestamp` | `Date` | `date_trunc('day', x)` |
| `DateTime` on `timestamp with time zone` | `Date` | `date_trunc('day', x, 'UTC')`: an instant, read back with `Kind` `Utc` |
| `DateTimeOffset` | `Date` | `date_trunc('day', x AT TIME ZONE 'UTC')`: a `timestamp`, as C#'s `Date` is a `DateTime` of unspecified kind |
| `DateTime` | `DateOnly.FromDateTime(x)` | `x::date`, over `AT TIME ZONE 'UTC'` for `timestamp with time zone` |

`DayOfWeek` is typed `DayOfWeek` and mapped as its integer: PostgreSQL's `DOW` is 0 for Sunday, as the enum is (probe
Q9). The session's time zone never enters a result, because a `timestamp with time zone` is always converted with the
literal `'UTC'` (probes Q3, Q4 and Q12, run with the session zone `Asia/Ho_Chi_Minh`); the module reads a
`DateTimeOffset` with offset zero, so C#'s members see the same clock. A `DateTime` value compared with a `Date`
result is checked as against a column of the result's store type (`Kind` `Utc` for the `date_trunc('day', x, 'UTC')`
form, `Unspecified` for the two `timestamp` forms) and fails with the existing `ArgumentException` before any I/O
otherwise: an unchecked value of the other kind would compare a `timestamp` with a `timestamp with time zone`, which
the server converts in the session zone. A member in a predicate over a bare column is
not served by an ordinary index on that column; the README says so and names the range comparison as the alternative.
The members compose everywhere a value does: a `GroupBy` key (`o.PlacedOn.Year`, `o.PlacedOn.Date`), `Where`,
`OrderBy`, a projection.

### 3.12 Null semantics

`NullSemantics.Rewrite` treats `Having` and an aggregate's `Filter` as filters (NULL is false), `GroupBy` expressions
and date-node operands as values, and rewrites the selects inside `SqlScalarSubquery` and both operands of
`SqlSetSource`. A scalar subquery is nullable unless it is a `COUNT` or a coalesced `SUM`. The key equality of a
per-group join and of `Contains` is an ordinary `=` between nullable expressions, which the existing rule expands to
`a = b OR (a IS NULL AND b IS NULL)`. `All`'s negated predicate is two-valued, as `AllAsync`'s is.

### 3.13 Errors

| Situation | Exception | When |
|---|---|---|
| A form of §2 Out or a refusal of §3.4 to §3.11 | `NotSupportedException` naming the printed subexpression and the reason, with no value unless sensitive data logging is on | before a connection is rented |
| A captured query or `FromSql` root of another context; a null captured query; a query that captures itself | `InvalidOperationException` | before a connection is rented |
| NULL read into a non-nullable member (an aggregate or `First()` over no row) | `InvalidOperationException` naming the member (existing) | reading the row |
| An equality or aggregate the server lacks for a column type (`json` in a `UNION`, `SUM` of text); a second row under `Single` in a lambda (SQLSTATE 21000) | the driver's `DatabaseException` with the SQLSTATE | the statement |

No refusal message names an epic any more. A translation that throws caches nothing, as today.

### 3.14 Documentation

- `src/Darkraise/Data/README.md`, `## Queries`: new subsections "Grouping and aggregates", "Set operations",
  "Subqueries, collections and captured queries", "Entity equality" and "Date and time members", with two samples held
  by tests between `// README:<name>` and `// README:end`: `grouping` (a monthly total with `HAVING`, and a top-N per
  group) and `subqueries` (`Any`, a count, a collection in a projection, a captured query). "Differences from LINQ to
  Objects" gains the differences stated in §3.4 to §3.8 and §3.11. The parameter paragraph's literal list gains the
  three text literals.
- `src/Darkraise/Data/PORTING.md`: "Navigations in queries" and "Out of scope" lose the forms this epic translates;
  "Behaviour that differs" gains rows for decision 6 (a final `GroupBy`), decision 11 (`Single` in a subquery),
  decision 16 (what composes after a collection `Select`; no split for projected collections), decision 18, the date
  members' UTC rule, and §2's Out list with reasons. The porting guard tests hold it to the inventory as today.
- `CLAUDE.md`: the data module's Architecture entry names grouping, set operations, subqueries and the new internal
  nodes.

### 3.15 Testing

- **Move-only split**: the commit that splits `QueryTranslator.cs` changes no test and no golden text.
- **Golden SQL** (`tests/Darkraise.Tests/Data/Query`, `…/Sql`): every row of the tables in §3.3 to §3.11, the wrapping
  cases of §3.4 (a grouped select under a terminal, a join, a second `GroupBy`, paging then `Where`), each set
  operation with paged, grouped and entity operands, and each join-position form. The golden texts of epics 13 to 16
  stay byte-identical.
- **Gate check** (`GateCheckTests`): every new golden case joins the sentinel run; the allowed literals gain `'UTC'`,
  `'day'` and `'second'` and nothing else; no sentinel reaches a text.
- **Cache and slots**: a captured query splices and its values are parameters; two captured queries of one shape share
  a text and of two shapes do not; a `DbSet<T>` slot in each subquery position; the three failures of §3.7; a `FromSql`
  root of another context in a `Join`, a set operation and a captured query; `TextsPerShape` shows a splice shape holds
  no text; a cache filled past its capacity evicts splice shapes; the golden seam (`StatementsForTest`) splices.
- **Shaping** (no server, over `TestRowReader`): completion with a list, an array and a constructor-bound list; two
  side-by-side collections; a NULL scalar element against an absent row; identity by key and by row number; each
  scalar kind's list.
- **Behaviour suite** (`tests/Darkraise.Data.Testing`, postgres-14 and postgres-18, under the JIT and in the NativeAOT
  app, whose counts `Data runs agree` compares), over a model added beside the shop (the shop's `Order.CustomerId` is
  required, and the existing rows keep it): orders with an optional customer, a second optional customer reference, an
  enum, a nullable string, a `Guid`, and date columns of each store type of §3.11. Each form is compared with LINQ to
  Objects over the same rows through the
  existing oracle pattern (`QueryOracle`, `JoinOracle`), compared as sets where the query does not order; NULL keys,
  empty groups after a filter, empty collections; the date members under a non-UTC session time zone; tracking and
  `AsNoTracking` for entities in collections and set operations.
- **Superseded refusals.** Relationships A16 and the LINQ epic's subquery refusals asserted that `c.Orders.Any()`,
  `c.Orders.Count()`, `Select(c => c.Orders)`, a `SelectMany` inner with `Take`, a captured composed query and
  `o.Customer == customer` throw. Their tests are edited: the forms this epic translates move to this epic's tests, the
  ones that stay refused stay, and no message is expected to name epic 17.
- **NativeAOT**: the data test app publishes warning-free with these behaviour tests in it; the plan's first task
  publishes it with one entity list, one scalar list and one array projection before the rest is built.
- **CI floors**: the `--minimum-expected-tests` values of the `Category=Database` and data-AOT steps in
  `portable-tests.yml` (309) and `ci.yml` (188) are raised to the totals the branch's runs report.
- **Guards**: G1 to G8 unchanged, no new allow-list entry; the layer table unchanged.

### 3.16 Gates and delivery

Gates 1, 2 and 3 always; 4 and 5 (programme paths); 6 (the workflow files change with the floors); 9 (data review: no
connection opened, no log call carries a value, every value of the new forms a parameter, the only spliced text an
identifier or one of the module's literals, nothing adapted from EF Core's source unless its origin header is added).
Gate 7 does not apply (no parser of external bytes changes), gate 8 has no new public type to check (§3.14's sections
are written anyway), gate 10 runs at the milestone close. Commits are local; the branch is pushed for CI once, at the
end (owner rule 2026-11-29), with Windows and macOS by dispatch.

**Delivery order and cut lines.** Each stage leaves the golden texts of the stages before it unchanged, and the epic
can stop after any stage with the later rows moved back to the register as open:

1. The probes as server tests (§5), then the move-only split of `QueryTranslator.cs`.
2. R30 with what it needs: grouping and aggregates, set operations, expression subqueries, captured queries and row 7
   (register rows 1 to 4's predicate half, 6 and 7).
3. Join positions and the shaper's completion step: the paged `SelectMany` inner, collections, one element, per-group
   elements (rows 4's projection half, 5, 9 and 11). Scalar collections are this stage's own cut (§5).
4. Entity equality and date and time members (rows 8 and 10), which depend on neither stage 2 nor 3 and may be built
   before them.

## 4. Acceptance

The model is the one §3.15 adds to the behaviour suite: customers (with a `MinTotal`); orders with an optional customer (`int? CustomerId`,
`Customer`), a second optional reference `Backup` to a customer, `Total`, `PlacedOn`, an enum `Status`, a nullable `Note`
and a `Guid Reference`; order lines; and the existing posts with tags. "Equals LINQ to Objects" means the same rows,
compared as a set unless the query orders its result, against postgres-14 and postgres-18.

A1. [test, high] `orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count(), Total = g.Sum(o => o.Total), Low = g.Min(o => o.Total), High = g.Max(o => o.Total), Mean = g.Average(o => o.Total) })` sends one statement with `GROUP BY` (golden SQL) and equals LINQ to Objects, the group whose key is NULL included.
A2. [test, high] A composite key `new { o.CustomerId, o.PlacedOn.Year }`, the element-selector overload, the result-selector overload and `GroupBy(o => 1)` each equal LINQ to Objects; a value inside a key is one placeholder in `GROUP BY` and in the select list (golden SQL). A key part read through a reference navigation (`GroupBy(o => o.Customer.Name)`) joins and equals LINQ to Objects over orders that have a customer.
A3. [test, high] `g.Count(p)`, `g.Where(p).Sum(x => e)`, `g.Select(x => e).Distinct().Count()` over a column holding NULLs and duplicates, and `g.Select(x => e).Distinct().Sum()` write the `CASE` and `DISTINCT` forms of §3.4 (golden SQL, no `FILTER`) and equal LINQ to Objects.
A4. [test, high] `Where(g => g.Count() > n)` before the grouped `Select` and `Where(x => x.Total > t)` after it both write `HAVING` with `n` and `t` as parameters; `OrderBy(x => x.Total).Skip(a).Take(b)` after it pages the groups; `GroupBy(…).Select(…).CountAsync()` counts the groups; each equals LINQ to Objects. `GroupBy(k).CountAsync()`, `LongCountAsync()`, `AnyAsync()` and `GroupBy(k).Where(g => g.Count() > 1).CountAsync()` translate and equal LINQ to Objects.
A5. [test, neg, high] A query that ends in `GroupBy(…)` with no reducing operator, a `GroupBy` with a comparer, a `GroupBy` on an entity, and `g.OrderBy(…).Take(2).Sum(…)` each throw `NotSupportedException` before a connection is rented.
A6. [test, high] `Union`, `Concat`, `Intersect` and `Except` over two queries of scalars, of entities and of one anonymous type equal LINQ to Objects, duplicates and NULLs included; an operand that pages keeps its own `ORDER BY … LIMIT` inside its parentheses and the operators after the operation read the derived table (golden SQL); entities from a `Union` are tracked once per key. `a.Union(b).Include(c => c.Orders)` loads the orders of the result's customers; a set operation with a `Database.SqlQuery<T>` root as either operand tracks nothing.
A7. [test, neg, high] A set operation whose operands differ in shape (an enum stored as text against the same enum stored as integer; two entity types through `Union<object>`; an entity against an object built with the entity's class, `db.Customers.Union(db.Customers.Select(c => new Customer { Id = c.Id }))`; two initializers of one DTO that bind different members), one with a comparer, one whose second operand is an in-memory list, one whose operand has an `Include`, and one whose second operand is a set of another context each fail before a connection is rented, the last with `InvalidOperationException` and the others with `NotSupportedException`.
A8. [test, high] `customers.Where(c => c.Orders.Any(o => o.Total > t))`, `c.Orders.All(…)`, `c.Orders.Count() > n`, `c.Orders.Sum(o => o.Total)`, `c.Orders.Max(o => o.Total)` in a predicate and in a projection, the same over a skip navigation (`p.Tags.Any(…)`), and over `db.Orders.Where(o => o.CustomerId == c.Id)` each write the `EXISTS` or scalar subquery of §3.6 (golden SQL) and equal LINQ to Objects for customers with and without orders, with `Max` over no order `null` in a nullable member. `Max`, `Min` or `Average` over no order read into a non-nullable member throws the shaper's `InvalidOperationException` when the row is read.
A9. [test, high] `ids.Contains(o.CustomerId)` over a subquery (`db.Customers.Where(…).Select(c => (int?)c.Id)`) writes `EXISTS` and matches a NULL `CustomerId` exactly when the subquery yields a NULL, as LINQ to Objects does; `Contains` over an array value keeps its `= ANY` text.
A10. [test, high] `c.Orders.OrderByDescending(o => o.PlacedOn).Select(o => o.Total).FirstOrDefault()` is `COALESCE((SELECT … LIMIT 1), 0)`; `c.Orders.OrderBy(…).First().Total` and `c.Orders.Select(o => (Guid?)o.Reference).FirstOrDefault()` are `(SELECT … LIMIT 1)`; `FirstOrDefault()` of a non-nullable `Guid` throws `NotSupportedException` naming the nullable cast; `First()` over no row read into a non-nullable member throws `InvalidOperationException` when the row is read.
A11. [test, confirmed] `c.Orders.Select(o => o.Total).Single()` inside a lambda is a scalar subquery with no `LIMIT` (golden SQL): it returns the value for a customer with one order, and the statement fails with the driver's `DatabaseException` carrying SQLSTATE 21000 when a customer has two; `SingleOrDefault()` over no order yields `0` (decision 11; owner 2026-12-07: "Server fails (Recommended)").
A12. [test, high] A subquery that pages, is distinct, joins, groups or holds a set operation while reading the outer row (`c.Orders.OrderBy(…).Skip(1).Take(2).Sum(o => o.Total)`, `c.Orders.Select(o => o.Status).Distinct().Count()`) equals LINQ to Objects.
A13. [test, high] `customers.GroupJoin(orders, c => c.Id, o => o.CustomerId, (c, g) => new { c.Name, N = g.Count(), Total = g.Sum(o => o.Total) })` equals LINQ to Objects; a `GroupJoin` group that reaches the result unreduced throws `NotSupportedException`. A group carried in a projection and reduced later (`GroupJoin(…, (c, g) => new { c, g }).Where(x => x.g.Any())`) equals LINQ to Objects.
A14. [test, high] With `IQueryable<Order> recent = db.Orders.Where(o => o.PlacedOn > since)`, `customers.Where(c => recent.Any(o => o.CustomerId == c.Id))` equals LINQ to Objects, sends `since` as a parameter, and its second execution with another `since` reuses the cached text; a captured query that itself captures a query translates; two captured queries of different shapes produce two texts. With operators composed on the captured query inside the lambda (`customers.Where(c => recent.Where(o => o.Total > t).Any(o => o.CustomerId == c.Id))`), the query equals LINQ to Objects under the JIT and in the NativeAOT app, `t` is a parameter and the second execution is a cache hit. A splice shape holds no text and is evicted by the cache's sweep like any entry.
A15. [test, neg, high] A captured query of another context instance, a null captured query, and a query that captures itself each throw `InvalidOperationException` before a connection is rented; `list.AsQueryable()` captured in a lambda and `db.Orders.FromSql(…)` written inside a lambda throw `NotSupportedException`; `ctxA.Customers.Join(ctxB.Orders.FromSql(…), …)` throws the foreign-set `InvalidOperationException` (register row 7). A captured query of the executing context whose own tree holds another context's set (`recent = ctxA.Orders.Join(ctxB.Customers, …)`, run on `ctxA`), and a `DbSet<T>` of another context in a subquery position (`ctxA.Customers.Where(c => ctxB.Orders.Any(o => o.CustomerId == c.Id))`), each throw the foreign-set `InvalidOperationException` before a connection is rented; a captured query of a context with another model fails with that message too, not with a model error; a query captured in a variable typed `IEnumerable<int>` throws `NotSupportedException` naming `IQueryable<T>`.
A16. [test, high] `customers.SelectMany(c => c.Orders.OrderByDescending(o => o.PlacedOn).Take(2))`, the same with `Skip(1)` and with `DefaultIfEmpty()`, and over a skip navigation, write the `ROW_NUMBER()` join with every count a parameter (golden SQL) and equal LINQ to Objects.
A17. [test, neg, high] A `SelectMany` inner that orders without paging, and one that pages a set correlated by a predicate (`db.Orders.Where(o => o.CustomerId == c.Id).Take(2)`), throw `NotSupportedException` before a connection is rented; the first message tells to order after the `SelectMany`. A paged navigation inner whose `Where` reads the outer row (`c.Orders.Where(o => o.Total > c.MinTotal).Take(3)`) throws `NotSupportedException` too.
A18. [test, high] `customers.OrderBy(c => c.Name).Select(c => new { c.Name, Orders = c.Orders.OrderBy(o => o.PlacedOn).ToList(), Totals = c.Orders.Select(o => o.Total).ToArray() })` sends one statement, returns one result per customer in name order with both collections in their own order and each element once, an empty list and an empty array for a customer with no order, and logs the multiple-collection Warning once; `ToListAsync` and `AsAsyncEnumerable` yield the same results.
A19. [test, high] `Select(c => c.Orders)` yields each customer's orders in the navigation's collection type; `Select(c => c.Orders.Where(o => o.Total > t).Select(o => o.Note))` yields lists that hold a `null` for an order whose note is NULL and nothing for a customer with no such order; a paged collection (`c.Orders.OrderBy(…).Skip(1).Take(2).ToList()`) equals LINQ to Objects; with `Take(3)` before the `Select` the three customers are the same as without the collection, and `FirstAsync` returns the first customer's whole result. A collection whose `Where` and `Select` read a reference navigation (`c.Orders.Where(o => o.Backup.Name == n).Select(o => o.Backup.Name)`), and a collection projected from a `Distinct()` root, equal LINQ to Objects with each distinct root once.
A20. [test, high] Under tracking, the orders in projected collections are tracked, one object per key across the result, and no navigation is marked loaded; under `AsNoTracking` the context tracks nothing afterwards. A captured query built with `AsNoTracking()` and used only in a predicate leaves the outer query's entities untracked, and `AsNoTracking()` written after a `Select` that holds a collection translates.
A21. [test, confirmed] `Select(c => new { c.Name, Latest = c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault() })` yields the latest order, or `null` for a customer with none, in one statement with `rn <= 1` (golden SQL); `First()` in its place yields `null` too (decision 16; owner 2026-12-07: "null (Recommended)").
A22. [test, confirmed] `customers.Select(c => new { c.Name, Orders = c.Orders.OrderBy(o => o.Id).ToList() })` followed by `Where(x => x.Name != n)`, `OrderBy(x => x.Name)`, `Skip(1).Take(2)` and a further `Select(x => new { x.Orders, Upper = x.Name.ToUpper() })` equals LINQ to Objects: the page holds two results with their whole collections, and the statement joins the collection after the page's derived table (golden SQL); `CountAsync()` after the `Select` counts customers with no join; `Distinct`, `GroupBy`, `Join`, a set operation and `Where(x => x.Orders.Any())` after it throw `NotSupportedException` before a connection is rented (decision 16; owner 2026-12-07: "Translate by wrapping").
A23. [test, high] `orders.GroupBy(o => o.CustomerId).Select(g => new { g.Key, N = g.Count(), Top = g.OrderByDescending(o => o.Total).Take(2).ToList(), Best = g.OrderByDescending(o => o.Total).First(), BestTotal = g.OrderByDescending(o => o.Total).First().Total })` sends one statement (golden SQL: the grouped derived table, the numbered replay, the correlated scalar subquery) and equals LINQ to Objects, the NULL-key group included; the same with the key `o.PlacedOn.Year` does too.
A24. [test, confirmed] `orders.OrderBy(o => o.Id).Take(100).GroupBy(o => o.CustomerId).Select(g => new { g.Key, Items = g.ToList() })` throws `NotSupportedException` naming the paged source, while the same query selecting only `g.Key` and `g.Count()` translates (decision 17; owner 2026-12-07: "Refuse (Recommended)").
A25. [test, neg, high] A collection of anonymous objects, of an enum, or of collections in a projection; a collection over `db.Orders.Where(o => o.CustomerId == c.Id)` or over a `GroupJoin` group; an element read of a group inside `Where(g => …)`; and an entity-valued `Single()` in a projection each throw `NotSupportedException` before a connection is rented. A collection inside a nested object of the projection, a paged collection or per-group read whose steps read the outer row or an aggregate of the group, and an `Include` inside a join-position sequence throw it too; an `Include` inside a sequence reduced to a value (`c.Orders.AsQueryable().Include(o => o.Lines).Count()`) is ignored.
A26. [test, high] `orders.Where(o => o.Customer == customer)` with a tracked or detached `customer` sends its key as a parameter; with a null `customer` it writes `IS NULL` on the foreign key; `o.Customer == o.Backup`, `!=` and `Equals` between two entities compare keys with two absent entities equal; `c.Orders.Contains(order)` and `db.Orders.Where(…).Contains(order)` write `EXISTS`; each equals LINQ to Objects over tracked instances.
A27. [test, neg, high] Comparing entities of two types, comparing keyless entities, and `list.Contains(o.Customer)` over an in-memory list of entities throw `NotSupportedException` before a connection is rented. An entity as an `OrderBy` key or a join key, and a captured entity value whose runtime type is not the entity type (`InvalidOperationException`), fail before a connection is rented too.
A28. [test, high] With the session time zone set to `Asia/Ho_Chi_Minh`, every member of §3.11 on a `timestamp`, a `timestamp with time zone` read as `DateTime` and as `DateTimeOffset`, a `date` and a `time` column returns what the C# member returns for the value the module reads, for instants on both sides of a UTC midnight and with fractional seconds; `DayOfWeek` of a Sunday is `DayOfWeek.Sunday`; the texts are the golden forms and hold no literal but `'UTC'`, `'day'` and `'second'`. Under that session zone, `o.PlacedOn.Date == value` returns LINQ to Objects' rows for a value of the kind the result's store type takes, and throws `ArgumentException` before a connection is rented for a value of the other kind.
A29. [test, high] `orders.GroupBy(o => new { o.PlacedOn.Year, o.PlacedOn.Month }).Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(o => o.Total) })` and `GroupBy(o => o.PlacedOn.Date)` equal LINQ to Objects.
A30. [test, neg, high] Over every golden case of this epic with each query value replaced by a sentinel, no sentinel appears in the SQL text, every string literal is `''`, `'UTC'`, `'day'` or `'second'`, every number literal is `0`, `1` or `2`, and every identifier is a quoted model name or a module alias (the gate check extended).
A31. [test, neg, high] The golden SQL of epics 13 to 16 is byte-identical after the translator's split and after the epic, apart from the tests of the superseded refusals (§3.15).
A32. [test, high] The NativeAOT data test app, published with zero warnings, runs every behaviour test of this epic with the same totals as the JIT suite (`Data runs agree`) on linux-x64, including an entity list, an array and a list of each scalar kind; no entry is added to the G2, G3 or G4 allow lists.
A33. [test, high] The README samples `grouping` and `subqueries` equal their test bodies, and the porting guard tests pass with the rows of §3.14.
A34. [test, neg, high] No refusal message of the module names an epic, and a refused query caches no text (`TextsPerShape` unchanged).
A35. [test, high] `orders.GroupBy(o => o.PlacedOn.Year).Select(g => new { g.Key, N = g.Count(), Others = db.Orders.Count(o => o.PlacedOn.Year == g.Key) })`, and the same subquery in a `Where` over the groups, send the wrapped form of §3.4 (golden SQL: the subquery reads the derived table's key column) and equal LINQ to Objects.

## 5. Riskiest assumption

That every form above is plain SQL PostgreSQL 14 and 18 accept without `LATERAL`, with C#'s results: a correlated
derived table inside a scalar subquery, a `GROUP BY` expression holding a parameter that the select list repeats with
the same placeholder, the UTC date parts, parenthesised paged set operands read as a derived table, the `ROW_NUMBER()`
joins, and the `CASE` aggregates. If one failed, its form would need `LATERAL` (PostgreSQL only) or leave the epic.

Evidence, both with `psql` in the `postgres:14` (14.25) and `postgres:18` (18.7) containers of
`tools/data/servers.py up`, session time zone `Asia/Ho_Chi_Minh`, the expected rows on both versions:

- Probes P1 to P8, 2026-12-07 (earlier session). P2b showed the constraint behind §3.4: two different placeholders for
  one value in `GROUP BY` and the select list fail with "must appear in the GROUP BY clause", so a key's SQL is
  translated once and reused.
- Probes Q1 to Q12, 2026-12-07 (this session; project `d17probe2`, stopped and removed): a parameter as the whole
  group key (Q1); a subquery of a grouped select reading the key expression's column fails with "subquery uses
  ungrouped column … from outer query", and correlates correctly once the grouped select is a derived table (Q2, the
  reason for §3.8 step 1); truncated seconds on `time`, `timestamp` and `timestamp with time zone` (Q3); the three
  `Date` forms and their result types (Q4); the filtered and distinct aggregates with the NULL term, in a group and in
  a scalar subquery over no row (Q5); `SELECT DISTINCT` with `GROUP BY`, `HAVING` on a parameter, an ordering on an
  aggregate and a limit (Q6); the per-group replay with a NULL key (Q7); a set operation with a paged operand inside
  a correlated `EXISTS` (Q8); `DOW` 0 for a Sunday (Q9); `COALESCE` around a scalar subquery (Q10); `INTERSECT` and
  `EXCEPT` as derived tables (Q11); grouping by the UTC day (Q12).

The probe scripts are not kept, so the plan's first task holds every P and Q form as a server test of the behaviour
suite before the translator is split, and adds the forms the spec review found unprobed: a subquery in a grouped
select reading an expression key through the wrapped form, a row number over a distinct select wrapped first, a
composed collection whose filter reads a reference navigation, and the scalar subquery with no `LIMIT` failing with
SQLSTATE 21000 on a second row (A11).

Not yet shown, and verified by the plan's first task: the grouping shaper's completion step and the scalar-list switch
under NativeAOT (plain generic code over statically named types, no new reflection). The first task publishes the data
test app with an entity list, a scalar list and an array projection; if a scalar instantiation could not be compiled,
scalar collections would leave the epic and entity collections stand.

## Critic findings

Folded into Fable's review, 2026-12-07 (`.dforge/spec-review-2026-12-07-data-grouping-subqueries-design-1-report.md`):
0 Blocker, 1 High (fixed), 9 Medium, 5 Nit.

- High, fixed: the splice lived in the cache, so the foreign-root walk never saw a spliced root — §3.7: the splice is
  a step of its own, `Prepare` walks the final tree, A15.
- Medium, fixed: a paged join position whose steps read the outer row had no defined outcome — §3.8 "One builder",
  A17, A25.
- Medium, fixed: a subquery in a grouped select fails on the server when a key is an expression — §3.4 "A subquery in
  a lambda over groups", A35.
- Medium, fixed: numbering a distinct root in one select returns the duplicates — §3.8 identity paragraph, A19.
- Medium, fixed: four builders of the numbered derived table, and "filters in the ON" cannot hold a navigation — §3.8
  "One builder", A19.
- Medium, fixed: a splice shape had no eviction — §3.7 "Cache bookkeeping", A14.
- Medium, fixed: a `Date` result compared with a `DateTime` value brought the session time zone back — §3.11, A28.
- Medium, fixed: an ignored `AsSplitQuery` and a query-wide `AsNoTracking` were silent — §3.6, §3.8 (the Warning), A20.
- Medium, fixed: one inline epic with one cut line — §3.16 "Delivery order and cut lines".
- Nit, fixed: `SqlLiteralKind` keeps its members; the dialect writes the three text literals (§3.3).
- Nit, fixed: `ParameterKey` gains a member for the key part (§3.10).
- Nit, fixed: the foreign-root message names a raw root's origin (§3.7).
- Nit, fixed: each read of a `GroupJoin` group translates the inner tree again (§3.6).
- Nit, fixed: the probes' SQL is held as the first task's server tests (§5).

## Review rulings

Fable, 2026-12-07, one round (depth standard): 32 rulings, 4 undecided, which the owner settled at the spec review
(2026-12-07): A11 the server fails on a second row; A21 `null`; A22 translate by carrying the collections; A24 refuse.

- §3.7 — the splice is its own step called by `Prepare` and the test seam; the foreign-root walk runs over the final tree.
- §3.7 — the null, module and context checks run at each splice, before the spliced tree is looked up or translated.
- §3.7 — a splice shape is listed, stamped, counted and evicted; the uncached path splices too.
- §3.7, decision 13 — a query behind a static type that is not `IQueryable` is refused naming `IQueryable<T>` (A15).
- A14 — operators composed on a captured query inside the lambda are held, under the JIT and NativeAOT.
- A15 — a same-context captured query holding a foreign set, and a foreign `DbSet<T>` in a subquery position, are held.
- §3.4, A4 — the scalar terminals directly over groups translate.
- §3.4, A35 — a lambda over groups that holds a subquery is translated after the grouped select is wrapped.
- A7 — the uncompilable `int` against `long` is replaced by the mismatches that compile.
- §3.5, A6 — `Include` after a set operation is held; a `SqlQuery` root as either operand untracks the result.
- §3.6, A20 — tracking and splitting operators stay query-wide inside a subquery or captured query, and the README says so.
- §3.8, A17, A25 — a paged join position's steps read only the inner element and values.
- §3.8, A19 — one builder for every join position; a reference navigation in a collection's steps joins inside it.
- §3.8, A19 — a distinct root keeps its key as identity, or is wrapped before it is numbered.
- §3.8 — a grouped result's identity is the derived table's key columns, NULL equal to NULL.
- Decision 16, §3.8 — tracking operators and a cast may follow the last `Select`; a collection in a nested object is refused; `First()` yielding `null` is recorded in the decision (A21 asked).
- §3.8 — projected collections have their own Warning, logged whatever the splitting behaviour.
- §3.10, A27 — key parts always have a getter; the foreign-key shortcut is always valid; a mistyped captured value fails; an entity as `OrderBy` or join key is held.
- §3.11, A28 — a value compared with a `Date` result takes the Kind check of the result's store type.
- §2 Out — register row 5's refused forms are listed with their reasons.
- A2, A8, A13, A25 — statements added for a navigation key part, an aggregate over no row into a non-nullable member, a carried `GroupJoin` group, and `Include` inside a nested sequence.
- A11 `Q:` — reworded with the third option (no `LIMIT`, SQLSTATE 21000).
- A22 `Q:` — stands.
- A24 `Q:` — reworded with the third option (append the source's key to the page's orderings).
- §5 — the assumption stands; the first task holds every probe as a server test, with the unprobed forms added.
- Decisions 6, 7, 8, 9, 10, 12, 14, 15, 17, 18, 20, 21 — stand.
- Decision 13 — stands with the §3.7 rulings; the cache key is sound.
- Decision 19 — stands with the §3.10 ruling.
- The spec's claims about the existing code — stand.
- Register rows 1 to 11 — covered, with the §2 change for row 5.
- Statements rated `high` — stand, except A21 (asked, then confirmed by the owner) and A7 (rewritten).
- §3.2 "Binding first", §3.3, §3.12 — stand.
