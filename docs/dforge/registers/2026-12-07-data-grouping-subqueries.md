# Data grouping, set operations and subqueries — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 17, R30; relationships spec (docs/dforge/specs/2026-12-06-data-relationships-design.md) decision 4, §2 Out and §3.6, which hand forms to epic 17; relationships register (docs/dforge/registers/2026-12-06-data-relationships.md) row 21
**Covers:** docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R30: `GroupBy` with aggregates | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A1-A5, A29, A35 | open | - |
| 2 | R30: set operations | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A6, A7 | open | - |
| 3 | R30: subqueries in LINQ | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A8-A13 | open | - |
| 4 | Owner 2026-12-06 (relationships decision 4): Collection navigations inside queries (`c.Orders.Any(…)`, `c.Orders.Count()`, `Select(c => c.Orders)`): Epic 17 | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A8, A18-A20 | open | - |
| 5 | Relationships spec §2 Out: `SelectMany` whose inner sequence pages or orders (it needs `LATERAL`; epic 17's subqueries) | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A16, A17 | open | - |
| 6 | Relationships spec §3.6: captured composed queries arrive with epic 17 | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A14, A15 | open | - |
| 7 | Relationships register row 21: the foreign-context check sees only DbSet roots; a FromSql root (RawQueryRootExpression.Create) carries no owner, so ctxA.Customers.Join(ctxB.Orders.FromSql(...)) runs unchecked | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A15 | open | - |
| 8 | Owner 2026-12-07: Date/time members: .Year, .Month, .Day, .Date, .Hour and similar on DateTime, DateOnly and DateTimeOffset columns, so a query can group by day or month | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A28, A29 | open | - |
| 9 | Owner 2026-12-07: Top-N per group: g.OrderBy(...).First(), g.Take(n) and g.ToList() inside a grouped Select | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A21, A23-A25 | open | - |
| 10 | Owner 2026-12-07: Entity equality: o.Customer == customer, c.Orders.Contains(order), comparing two entities by key | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A26, A27 | open | - |
| 11 | Owner 2026-12-07: collection projections hold entities and scalars (List<int>, List<string> and the other scalar kinds through a closed switch per kind; no enums, no DTOs) | docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md | A18, A19, A25, A32 | open | - |
