# Data relationships, Include and joins — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 16, R29; owner answers of 2026-12-06 (spec Decisions 2 to 5); architecture spec (docs/dforge/specs/2026-11-29-data-architecture-design.md) §12, its first "not yet shown" case
**Covers:** docs/dforge/specs/2026-12-06-data-relationships-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R29: Relationships: one-to-many, many-to-one and one-to-one with foreign keys | - | - | open | - |
| 2 | R29: navigation fix-up in a context | - | - | open | - |
| 3 | R29: Include/ThenInclude | - | - | open | - |
| 4 | R29: joins in LINQ | - | - | open | - |
| 5 | Owner 2026-12-06: Many-to-many (skip navigations with an implicit join table) | - | - | open | - |
| 6 | Owner 2026-12-06: Explicit loading (Entry(order).Reference(o => o.Customer).LoadAsync() and Entry(c).Collection(c => c.Orders).LoadAsync()) | - | - | open | - |
| 7 | Owner 2026-12-06: Filtered Include (Include(c => c.Orders.Where(...).OrderBy(...).Take(n))) | - | - | open | - |
| 8 | Owner 2026-12-06: Split queries (AsSplitQuery(): one statement per collection Include) | - | - | open | - |
| 9 | Owner 2026-12-06: shadow foreign keys: Support them | - | - | open | - |
| 10 | Owner 2026-12-06: Can we make the CTE way is default for postgres, and round trip is default for others? | - | - | open | - |
| 11 | Architecture spec §12, not yet shown: an entity type reachable only through a navigation property, which must also be named by Entity<T>() or a set | - | - | open | - |
