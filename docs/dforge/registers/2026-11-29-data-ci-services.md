# Data CI services and the provider behaviour suite — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 6, R11
**Covers:** docs/dforge/specs/2026-11-29-data-ci-services-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R11: PostgreSQL, MySQL and SQL Server servers are reachable from CI jobs on the pool, each run using its own database | - | A1, A2, A3, A4, A5, A11, A13, A14 | open | - |
| 2 | R11: the data tests are marked Category=Database, so the portable suite still passes where no server exists | - | A6, A7, A10 | open | - |
| 3 | R11: the ORM's behaviour tests are written once and run against every provider | - | A5, A8, A9, A12, A15 | open | - |
| 4 | R11: the servers are reachable from the Windows job | - | - | deferred | spec decision 4: GitHub refuses hosted jobs for billing (dispatch 46209387834, 2026-11-29) and a hosted Windows runner cannot run Linux containers; picked up when hosted runners are restored; the route: the Windows job starts servers installed natively on the runner and writes the servers file of §3.3 |
