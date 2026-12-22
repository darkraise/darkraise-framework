# Data CI services and the provider behaviour suite — requirements

**Frozen 2026-12-17:** the data programme is tracked in docs/dforge/plans/2026-12-17-data-programme.md (dforge 6); this file is history and is not updated.

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 6, R11
**Covers:** docs/dforge/specs/2026-11-29-data-ci-services-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R11: PostgreSQL, MySQL and SQL Server servers are reachable from CI jobs on the pool, each run using its own database | docs/dforge/plans/2026-11-29-data-ci-services.md | A1, A2, A3, A4, A5, A11, A13, A14 | done | - |
| 2 | R11: the data tests are marked Category=Database, so the portable suite still passes where no server exists | docs/dforge/plans/2026-11-29-data-ci-services.md | A6, A7, A10 | done | - |
| 3 | R11: the ORM's behaviour tests are written once and run against every provider | docs/dforge/plans/2026-11-29-data-ci-services.md | A5, A8, A9, A12, A15 | done | - |
| 4 | R11: the servers are reachable from the Windows job | - | - | deferred | MySQL 8.4 on Windows wired by epic data-mysql-provider (2026-12-11), run at its Task 27; SQL Server 2022 Express wired by epic data-sqlserver-driver (2026-12-12) as the integrated instance sqlserver-express (`Start SQL Server Express`), run at its Task 22 Windows dispatch |
| 5 | QA's A2 test does not assert the 40-line log tail or OOMKilled (final re-review, Minor) | - | - | done | the test feeds a 60-line log and expects exactly its last 40 lines, and OOMKilled reported true, on stderr; a 10-line tail and a state line without OOMKilled each turned it red (pool run 46227782243) |
| 6 | QA's A10 regex for database: true can match text of a later job (final re-review, Minor) | - | - | done | the check reads database: true only inside the with block of the job that calls portable-tests.yml; the old regex accepted the line in a later job, the new check refuses it (pool run 46227782243) |
| 7 | QA's A2 slow-pull test calls pull_images directly and is coupled to its signature (final re-review, Minor) | - | - | done | the test runs servers.py up with the new --pull-timeout option (default 600, the spec's bound) and checks exit 1, the pull named, nothing started and no servers file (pool run 46227782243) |
