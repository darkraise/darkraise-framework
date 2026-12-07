# Data grouping, set operations and subqueries — design

**DRAFT, 2026-12-07: not yet a spec.** The decisions, scope and design outline below are settled; the full section
text, `## Acceptance`, the self-review, Fable's review (depth standard, critic folded in) and the spec review with the
owner are still owed. A fresh session expands this file in place.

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

Proposed by the author (each to be stated where the design uses it, and shown to the owner at the spec review):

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
11. **Scalar `First`, `FirstOrDefault`, `Single`, `SingleOrDefault` inside a lambda are `(SELECT … LIMIT 1)`**, as EF
    Core writes them; `Single` does not check for a second row there (stated difference). `FirstOrDefault` of a
    non-nullable numeric or `bool` scalar is `COALESCE(…, 0)` / `COALESCE(…, FALSE)`; of any other non-nullable value
    type it is refused with a message asking for the nullable cast (`(Guid?)o.Id`).
12. **Inside an expression subquery (`EXISTS`, a scalar subquery) every operator order translates**, paging included: a
    derived table inside the subquery may refer to the outer row (probe P1). Only join positions (a `SelectMany`
    inner, an entity-valued `First`, a collection, per-group elements) need decision 5's `ROW_NUMBER()` form.
13. **A captured composed query is spliced before the shape lookup.** A value whose static type is an `IQueryable`
    other than `DbSet<T>` is evaluated with the pre-splice shape's cached evaluators, its `Expression` replaces it,
    and the spliced tree is looked up again (repeated, depth bound 32 against a query that captures itself). Its
    provider must be the executing context's, else `InvalidOperationException` before any I/O; an `IQueryable` this
    module did not make is refused. `DbSet<T>` slots keep today's cheaper path and are now accepted in every subquery
    position. `FromSql` written inside a lambda is refused: build it outside and capture it. `RawQueryRootExpression`
    gains the owner (register row 7).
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
16. **Collections and joined elements only in the final projection.** A collection (`c.Orders…ToList()`,
    `.ToArray()`, or bare), an entity-valued `First`/`FirstOrDefault`, and per-group elements appear only in the
    query's last `Select`, followed by a terminal; an operator after it is refused. Their source in a join position is
    a collection or skip navigation or a `GroupBy` group, composed with `Where`, `OrderBy`/`ThenBy`, `Skip`, `Take` and
    a `Select` to an entity or a scalar. A root that pages is wrapped before the joins (as Include does); rows are
    ordered by the query's orderings, the owner's identity, then each collection's order; two collections in one
    projection log the multiple-collection Warning; `AsSplitQuery` does not apply to them.
17. **Per-group elements replay the `GroupBy`'s source.** The grouped select becomes a derived table and is
    `LEFT JOIN`ed to the source translated a second time, numbered `ROW_NUMBER() OVER (PARTITION BY <key> ORDER BY …)`,
    on key equality with C# semantics (probe P7) and the row-number range. A scalar read off one element
    (`g.OrderBy(…).First().Total`) is a correlated scalar subquery over the replayed source instead.
18. **A `SelectMany` inner that orders without paging stays refused**: the ordering would not order the result.
19. **Entity equality compares keys.** `==`, `!=` and `Equals` between two entities of one type, or an entity and a
    captured entity value (its key parts become parameters; a null value is `IS NULL` on the foreign key or key);
    `Contains(entity)` over a navigation, a set or a subquery is `EXISTS`. Refused: an in-memory list of entities,
    entities of different types, `GroupBy` on an entity (candidate rows).
20. **Date and time members.** `Year`, `Month`, `Day`, `Hour`, `Minute`, `Second`, `DayOfYear`, `DayOfWeek`, `Date` on
    `DateTime` and `DateTimeOffset`; `Year`, `Month`, `Day`, `DayOfYear`, `DayOfWeek` on `DateOnly`; `Hour`, `Minute`,
    `Second` on `TimeOnly`; `DateOnly.FromDateTime`. PostgreSQL: `EXTRACT(<field> FROM x)::integer`, a
    `timestamp with time zone` operand first `AT TIME ZONE 'UTC'` so the result is the value C# reads (never the
    session time zone); seconds from `date_trunc('second', x)` so they truncate; `Date` is `date_trunc('day', x)` or
    `date_trunc('day', x, 'UTC')`. The text's literal list gains `'UTC'`, `'day'` and `'second'`. Methods (`AddDays`),
    `Millisecond`, `Ticks`, `TimeOfDay` and `TimeSpan` members stay candidate rows.
21. **Shaping.** `IGroupingShaper` gains a completion step, so a result holding an array or a constructor-bound list is
    built when its rows end. Entity lists are built through the two-level model visitor; scalar lists through a closed
    switch over the scalar kinds and their nullable forms, as `List<T>`, `T[]` or the navigation's own collection type.
    A scalar list keeps the target's key as hidden columns to tell an absent row from a NULL element and to hold each
    element once.

Early CI: none

Finish: merge

Worktree: in-place

The `Early CI:` line follows the owner's rule of 2026-11-29 (CI once per epic) until the spec review asks; `Finish:`
and `Worktree:` follow the owner's rules of the same day (merge a green data branch into local `master`; data work only
in `../darkraise-framework-ef`).

## Scope

In: register rows 1 to 11. `GroupBy` (one key, an anonymous composite key, the element-selector and result-selector
overloads) with `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average`, each optionally over `Where`, `Select` and
`Distinct`; `HAVING`; `Union`, `Concat`, `Intersect`, `Except`; subqueries in any lambda (`Any`, `All`, `Count`,
`LongCount`, `Sum`, `Min`, `Max`, `Average`, `Contains`, scalar `First…`/`Single…`); captured composed queries; collection
navigations in predicates and projections; the join-position forms of decisions 5, 16 and 17; entity equality; date
and time members; golden SQL, behaviour-suite rows on postgres-14 and postgres-18 (JIT and the NativeAOT app), the gate
check's literal list, README and porting-guide rows, the raised CI test floors.

Out (candidate rows): a final `GroupBy` returning groups; `g.Any`/`g.All`; DTO or enum element collections; a collection
over a correlated set instead of a navigation; composition after a projection that holds a collection; `LATERAL`;
`GroupBy` on an entity; in-memory entity lists; `Last`, `Reverse`, `ElementAt`, `DistinctBy` and the other `*By`
operators; date and time methods; window functions beyond `ROW_NUMBER()`. Epic 18 keeps `ExecuteUpdateAsync` and
`ExecuteDeleteAsync`. For epic 21: MySQL before 8.0.31 has no `INTERSECT` or `EXCEPT`.

## SQL tree additions (outline)

`SelectExpression` gains `GroupBy` and `Having`; `SqlAggregate` gains a filter and `Distinct`; new nodes
`SqlScalarSubquery`, `SqlSetSource`, `SqlDatePart`/`SqlDateTruncate`; `SqlLiteralKind` gains the three text literals of
decision 20. `NullSemantics` treats `HAVING` as a filter, a scalar subquery as nullable, and rewrites inside nested
selects.

## Riskiest assumption

That every form above is plain SQL PostgreSQL 14 and 18 accept without `LATERAL`: a correlated derived table inside a
scalar subquery, a `GROUP BY` expression holding a parameter that the select list repeats with the same placeholder,
the UTC date parts, parenthesised paged set operands read as a derived table, the `ROW_NUMBER()` joins, and the `CASE`
aggregates.

Evidence: probes P1 to P8, run 2026-12-07 with `psql` in the `postgres:14` (14.25) and `postgres:18` (18.7) containers
of `tools/data/servers.py up`, session time zone `Asia/Ho_Chi_Minh`; all gave the expected rows on both. P2b showed the
constraint behind decision 7's implementation: two different placeholders for one value in `GROUP BY` and the select
list fail with "must appear in the GROUP BY clause", so the key's SQL expression is translated once and reused. The
probe script is not kept; the plan's first task re-states the forms as golden and server tests.

Not yet shown: the grouping shaper's completion step and the scalar-list switch under NativeAOT (plain generic code
over statically named types, no new reflection); the plan's first task publishes the data test app with one of each.
