# Data MySQL dialect and provider — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 21, R34; programme register row 21's note (job storage and the MySQL driver's hand-over, driver spec §3.11); rows handed on by earlier data epics
**Covers:** docs/dforge/specs/2026-12-10-data-mysql-provider-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R34: The MySQL dialect and provider pass the provider behaviour suite (MySQL 8.4 and 9.7) | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A2, A3 | planned | - |
| 2 | Job storage: list the storage contract's rows (JobStorageContract.Cases, as JobStoreContractRows does for postgres) for this provider's servers; the store names no provider and is not changed | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A31 | planned | - |
| 3 | Inside an explicit transaction statements after a failed one still run, and a lost transaction refuses ROLLBACK TO SAVEPOINT with InvalidOperationException until RollbackAsync, so the save path rolls the whole transaction back | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A16 | planned | - |
| 4 | Generated keys come from RowReader.LastInsertId (no RETURNING) | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A14 | planned | - |
| 5 | SUM and AVG over integer columns return DECIMAL, which GetInt64 refuses | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A21 | planned | - |
| 6 | collection.Contains becomes IN (?, …), whose varying length churns the 64-entry statement cache | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A18 | planned | - |
| 7 | Use Affected Rows=true breaks the row-count checks | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A40 | planned | - |
| 8 | DDL commits implicitly, so schema creation is not transactional | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A24, A25 | planned | - |
| 9 | DateTimeOffset belongs in a DATETIME column, and the server rounds fractional seconds on a narrower column | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A11 | planned | - |
| 10 | Every parameterless query takes a statement-cache slot, so a model with many distinct queries sizes Max Auto Prepare against max_prepared_stmt_count | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A37 | planned | - |
| 11 | A12's SaveChangesAsync case (no row of a failed save committed) | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A15 | planned | - |
| 12 | The map check's provider matcher for Darkraise.Data.Providers.MySql | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A32 | planned | - |
| 13 | Raw-sql-schema register row 19: K15's messages hard-code "over PostgreSQL's 63" in the provider-neutral root | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A28 | planned | - |
| 14 | Data-benchmark-rows register row 10: the Darkraise side of data.mysql.orm.* | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A34 | planned | - |
| 15 | MySQL driver register row 20 (Task 18 cv-2): Transactions.Deadlock_and_lost reproduces the SaveExecutor pattern because no MySQL provider exists yet; call SaveExecutor once epic 21 adds one | docs/dforge/plans/2026-12-10-data-mysql-provider.md | A39 | planned | - |
