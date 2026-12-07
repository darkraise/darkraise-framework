# Data bulk statements, concurrency tokens and savepoints — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 18, R31; the owner's answers of 2026-12-08 to the scope questions of this epic's brainstorm
**Covers:** docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R31: `ExecuteUpdateAsync`/`ExecuteDeleteAsync` | docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md | A1-A9, A35 | open | - |
| 2 | R31: concurrency tokens with a typed conflict exception | docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md | A10-A17, A36-A37 | open | - |
| 3 | R31: savepoints | docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md | A25-A29, A38 | open | - |
| 4 | Owner 2026-12-08: Both kinds: application-managed tokens (IsConcurrencyToken, [ConcurrencyCheck]: the old value goes into the WHERE, the app sets the new one) and the database-managed row version (IsRowVersion, [Timestamp] on a uint, mapped to PostgreSQL xmin as Npgsql does, read back after each write) | docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md | A10-A16, A36 | open | - |
| 5 | Owner 2026-12-08: EF Core full surface for resolving a conflict: the PropertyValues type with OriginalValues, CurrentValues, SetValues and ToObject, so EF Core documented resolution code ports unchanged; with ReloadAsync, GetDatabaseValuesAsync and a settable PropertyEntry.OriginalValue | docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md | A18-A24 | open | - |
| 6 | Owner 2026-12-08: Any query over one entity may end in ExecuteUpdateAsync or ExecuteDeleteAsync: a plain filter becomes UPDATE/DELETE ... WHERE directly; any other query whose element is still the entity is written through a keyed subquery joined back to the table; a projected join pair as the target is refused | docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md | A1-A8, A35 | open | - |
