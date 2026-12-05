# Data raw SQL and schema creation — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 14, R27; register 2026-11-29-data-gates row 9 (raw SQL half); entity model spec (docs/dforge/specs/2026-12-02-data-entity-model-design.md) critic Nit on index names past 63 bytes
**Covers:** docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R27 FromSql, SqlQuery<T> and ExecuteSqlAsync take interpolated strings whose holes become parameters | docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md | A1, A2, A6, A7, A10, A20, A23, A24, A25, A26 | open | - |
| 2 | R27 raw SQL rows map to entities or to row types registered with the model | docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md | A1, A5, A8, A9, A21, A28, A30 | open | - |
| 3 | R27 Database.EnsureCreatedAsync and EnsureDeletedAsync create and drop tables, keys and indexes from the model | docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md | A11-A19, A22, A27, A29 | open | - |
| 4 | Data gates register row 9: every value from the raw SQL API is a parameter, and only dialect-quoted identifiers are spliced into SQL: machine checks | docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md | A3 | open | - |
| 5 | Entity model spec Nit: index names past 63 bytes: epic 14 shortens them | docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md | A19 | open | - |
