# Data benchmark rows and reference stack — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 9, R8; architecture spec §3.11 and §3.15; owner's answers of 2026-11-29 in this epic's brainstorm
**Covers:** docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R8: Benchmark rows exist per provider on the portable benchmark harness — cold start to first row, single row by key, 1,000-row list, 100-row batched insert, filtered and ordered page — each recorded beside the reference stack on the same server and machine, with allocations per operation | docs/dforge/plans/2026-11-29-data-benchmark-rows.md | A1, A4, A6, A7, A8, A9, A12, A16 | planned | - |
| 2 | Owner, 2026-11-29: All 4 providers, reference now (the Darkraise side is pending until each driver epic) | docs/dforge/plans/2026-11-29-data-benchmark-rows.md | A1, A4, A5, A16 | planned | - |
| 3 | Owner, 2026-11-29: Yes, add driver rows (single row by key, 1,000-row read, 100-row batched insert) | docs/dforge/plans/2026-11-29-data-benchmark-rows.md | A1 | planned | - |
| 4 | Owner, 2026-11-29: Add a projection row (constructor projection to a three-column record) | docs/dforge/plans/2026-11-29-data-benchmark-rows.md | A1 | planned | - |
| 5 | Owner, 2026-11-29: No tracking, plus one tracked row | docs/dforge/plans/2026-11-29-data-benchmark-rows.md | A1 | planned | - |
| 6 | Owner, 2026-11-29: Fix row 6, extend in place (BenchCommand row registry; run.py additive; PNG reports unchanged) | docs/dforge/plans/2026-11-29-data-benchmark-rows.md | A2, A3, A18 | planned | - |
| 7 | Owner, 2026-11-29: Same rule as PNG rows (x86-64-v3 binary and host check; media row 17 rules both) | docs/dforge/plans/2026-11-29-data-benchmark-rows.md | A14 | planned | - |
| 8 | Owner, 2026-11-29: A: reference tool as native (efcore-bench built on the runner, same protocol) | docs/dforge/plans/2026-11-29-data-benchmark-rows.md | A11, A13, A14, A15, A17, A19, A20 | planned | - |
| 9 | The Darkraise side of data.postgres.driver.* and data.postgres.orm.* | - | - | deferred | epic 10 (driver rows), epic 13 (ORM rows, insert after epic 12), recorded at epic 15 (R28); spec §3.12 |
| 10 | The Darkraise side of data.mysql.*, data.sqlserver.* and data.sqlite.* | - | - | deferred | epics 20-21, 22-23 and 24-26; spec §3.12 |
| 11 | Data rows gated against the bars of programme §3 | - | - | deferred | epic 29 (R42): gated true on every data row, or the owner's ruling per miss |
