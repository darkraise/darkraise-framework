# Data MySQL driver — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 20, R33; the owner's answers of 2026-12-09 to this epic's brainstorm; rows handed on by earlier data epics
**Covers:** docs/dforge/specs/2026-12-09-data-mysql-driver-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R33: A MySQL driver (handshake, caching_sha2_password and mysql_native_password, TLS, binary protocol with prepared statements, pooling) meeting R4, R5 and the type list of R15 where MySQL has the type | docs/dforge/plans/2026-12-09-data-mysql-driver.md | A1-A47 except A10, A26, A27, A29 | doing | - |
| 2 | Owner 2026-12-09: the driver supports and CI tests MySQL 8.4 and 9.7 (8.0 is end-of-life since April 2026); R33 and the D4 stage exit are amended to read 8.4 and 9.7 | docs/dforge/plans/2026-12-09-data-mysql-driver.md | A1, A4, A25 | doing | - |
| 3 | Owner 2026-12-09: MySqlSource takes MySqlConnector's connection-string keywords and aliases, no URI form | docs/dforge/plans/2026-12-09-data-mysql-driver.md | A27 | doing | - |
| 4 | Owner 2026-12-09: a Guid is written as CHAR(36) text by default, with a GuidFormat option for BINARY(16); reading accepts both | docs/dforge/plans/2026-12-09-data-mysql-driver.md | A10 | doing | - |
| 5 | The Darkraise side of data.mysql.driver.bykey, .list and .insert (data-benchmark-rows register row 10; the data.mysql.orm rows stay with epic 21) | docs/dforge/plans/2026-12-09-data-mysql-driver.md | A29 | doing | - |
| 6 | The one-provider proof becomes selected one of two: an AOT app built for one driver holds no type of the other (PostgreSQL driver spec section 3.8) | docs/dforge/plans/2026-12-09-data-mysql-driver.md | A26 | doing | - |
| 7 | Owner 2026-12-09 (spec review, A39): every caller statement the server accepts is prepared and read through the binary protocol; COM_QUERY only for the driver's own statements, scripts and statements the server refuses to prepare | docs/dforge/plans/2026-12-09-data-mysql-driver.md | A39 | doing | - |
| 8 | Owner decision: three imaging acceptance bench-table pins (GifCodecQa a25, WebPCodecQa a25, SimpleFormatsQa a26) fail because Task 11 removed the managed key from the data.mysql.driver rows as contract C-10 requires; exempt those rows in the three tests or change C-10 | - | - | deferred | Fable ruling task12-suite-breaker condition 2; not edited by the auto run |
| 9 | Four tools tests pin the data.mysql.driver rows' removed managed key (C-10): test_bench_run RowTableTests real table, test_data_benchmark_rows_acceptance A1 and both A10 selection tests; exempt the rows or change C-10, as row 8 | - | - | deferred | found at Task 15's integration check; same cause as row 8; not edited by the auto run |
| 10 | A20: after a clean reset LAST_INSERT_ID() returns the previous session's value (spec A20's last clause) | - | - | deferred | final review: QA fail, rejection upheld by the scoped re-review — spec §3.5's fallback resets every rent with COM_RESET_CONNECTION (amendments A16, A18), so no clean reset exists; the README documents that LAST_INSERT_ID() does not carry over |

## Owner report: spec §3.5's fallback (2026-12-10)

- The server does not report four session changes a caller can make: `SELECT @v := 1`, `HANDLER … OPEN`, the one-shot `SET TRANSACTION ISOLATION LEVEL` and `session_track_state_change=OFF` (Task 10's probe on 8.4 and 9.7), so the clean reset was not built: every connection that ran anything is reset with `COM_RESET_CONNECTION` (plus the session setup, `COM_INIT_DB` and the role statement) in the same write as its next command, and the statement cache lives one rent.
- Task 11's fallback `bykey` ratio against mysql-8.4: 0.50 (reference 0.141 x 3.58 for the prepended reset), below the 2x stop; `bykey` 0.141 and `list` 0.082 without it. A29's bench dispatch (run 48367824469, 2026-12-10, mysql-8.4 8.4.13, kept in tests/Darkraise.Benchmarks/results.jsonl): `bykey` 0.453 (spread 0.431-0.461) with the per-rent reset, `list` 0.121, `insert` 0.270 against MySqlConnector, every row under its 1.2 bar.
- A19's one-round-trip clauses and A20's `LAST_INSERT_ID()` clause are replaced by `Resetting.Rent_costs` and `Resetting.Documented_carry_over`.

