# Data basic LINQ queries and the PostgreSQL dialect — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 13, R24 to R26; architecture spec (docs/dforge/specs/2026-11-29-data-architecture-design.md) §3.5, §3.6, §3.14 and §3.15 row 13 with its notes of 2026-11-30 and 2026-12-02; register 2026-11-29-data-aot-test-app row 9; register 2026-11-29-data-gates row 9; register 2026-11-29-data-benchmark-rows row 9; register 2026-12-02-data-context-saving rows 8 and 18
**Covers:** docs/dforge/specs/2026-12-03-data-linq-queries-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R24 LINQ over a DbSet<T> translates to parameterized SQL: Where (comparison, logic, null checks, arithmetic, string Contains/StartsWith/EndsWith/Length/ToLower/ToUpper/Trim, and collection.Contains(x)), OrderBy/ThenBy and their descending forms, Skip, Take, Distinct, Select to an entity, a scalar, an anonymous type or a DTO, First/Single and their OrDefault forms, Any, All, Count, LongCount, Sum, Min, Max, Average, AsNoTracking, and the async terminal operators including ToListAsync and AsAsyncEnumerable, which streams rows. An expression that cannot be translated throws NotSupportedException naming it when the query is executed, before any I/O; nothing is evaluated on the client silently. | - | - | open | - |
| 2 | R25 Translated SQL is cached by expression shape, so a repeated query skips translation (shown by a benchmark row). | - | - | open | - |
| 3 | R26 The PostgreSQL dialect (identifier quoting, paging, RETURNING, type names, string functions) has a golden SQL test per translated operator and an execution test on the server. | - | - | open | - |
| 4 | Architecture §3.15 row 13: the two-level shape key, parameter delegates cached per shape, and the SQL cache beside the model (§3.6, §3.14); SQL cache counters | - | - | open | - |
| 5 | Architecture §3.15 row 13, note 2026-11-30: the PostgreSQL dialect's parameter casts, no cast on a DateTime parameter with the Kind checked before any I/O, column casts for kinds whose codec cannot read the store type, comparisons ordered before IS NULL, applied to queries | - | - | open | - |
| 6 | Data AOT test app register row 9: the data test app carries one anonymous-type projection with IL2026 suppressed on its method, and constructor projections elsewhere | - | - | open | - |
| 7 | Data gates register row 9: every value from LINQ is a parameter, and only dialect-quoted identifiers are spliced into SQL: machine checks | - | - | open | - |
| 8 | Data benchmark rows register row 9: the Darkraise side of data.postgres.orm.* (coldstart, bykey, list, list-tracked, page, projection, insert) | - | - | open | - |
| 9 | Context saving register row 8 / spec §3.8: a streaming query holds the context's connection from its first MoveNextAsync until disposed or ended; each query execution and each MoveNextAsync enters the concurrency detector | - | - | open | - |
| 10 | Context saving register row 18: ConnectionHold.Release does not run the release disposal deferred to the stream holding the connection | - | - | open | - |
