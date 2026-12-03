# Data module programme — epics

**Source:** owner's request, 2026-11-28: "porting Current EF core to nativeAOT, support SQL server, SQlite, My SQL and postgres ... include in Darkraise framework as a core data module and built-in support for above providers"; base first, advanced features later.
**Covers:** docs/dforge/specs/2026-11-28-data-module-design.md

| # | Item | Assigned | Acceptance | State | Note |
| 1 | D0: Programme brief approved | D0: Programme brief approved | owner approves spec sections 1-3 | done | owner approved the programme spec, 2026-11-29 |
| 2 | D0: Requirement list approved | D0: Requirement list approved | owner approves spec section 6 | done | owner approved the programme spec, 2026-11-29 |
| 3 | D0: Non-goals approved | D0: Non-goals approved | owner approves spec sections 4-5 | done | owner approved the programme spec, 2026-11-29 |
| 4 | D1: Architecture: module layout, driver contract, model and query pipeline | docs/dforge/specs/2026-11-29-data-architecture-design.md | R1, R2, R9 | done | owner closed on check, 2026-11-29; plan complete and merged; the six review rows are closed (pool run 46209852942); awaiting the owner's check of A10: src/Darkraise/Data/README.md and the Data entries of CLAUDE.md |
| 5 | D1: NativeAOT feasibility spike | branch feat/data-aot-spike (throwaway spike, no spec) | R10 | deferred | Linux half met and recorded in spec section 12; the projection IL2026 warnings were ruled by architecture decision 3 (support all, document it); the Windows half is still refused by GitHub billing (dispatch 46209387834, 2026-11-29) and is carried by epic 7's win-x64 job; the branch stays on origin, so the spike itself needs only gh workflow run ci.yml --ref feat/data-aot-spike -f windows=true; the Windows half of R10 closes with a win-x64 run of the data test app at or after epic 11 (register 2026-11-29-data-aot-test-app row 6) |
| 6 | D1: CI database services and the provider behaviour suite | docs/dforge/specs/2026-11-29-data-ci-services-design.md | R11 | done | owner closed on check, 2026-11-29; plan complete and merged (a7dbadb73); the three final re-review rows are closed (pool run 46227782243); the Windows job (its register row 4) is deferred until hosted runners return; QA recorded A12 and A13 as demos |
| 7 | D1: NativeAOT data test app | docs/dforge/specs/2026-11-29-data-aot-test-app-design.md | R3 | done | owner closed on check, 2026-11-29; plan complete and merged (3cee9a41c); R3 on linux-x64 passes in CI (pool run 46241534778, data and data-aot rows both 4 \ |
| 8 | D1: Data gates declared | docs/dforge/specs/2026-11-29-data-gates-design.md | R4, R5, R6, R7, R12 | done | owner closed on check, 2026-11-29; plan complete and merged (11e9f87ef); gates 2, 4, 5, 7, 8 and the new 9 of docs/dforge/gates.md; its deferred rows (register 2026-11-29-data-gates rows 6-10) are carried by epics 10, 13, 14 and the owner's first master publish |
| 9 | D1: Data benchmark rows and reference stack | docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md | R8 | done | checked 2026-12-02 at the owner's request: plan complete and merged (244890748); register 2026-11-29-data-benchmark-rows has every row resolved (rows 13, 15, 18 closed, pool run 46344528173 green); reference baseline ledger run 46326536191; the Darkraise side and gating stay with that register's deferred rows 9-12 |
| 10 | D2: PostgreSQL driver | docs/dforge/specs/2026-11-30-data-postgres-driver-design.md | R13, R14, R15, R16 | done | checked 2026-12-02 at the owner's request: driver and sweep plans complete and merged (d9bd122f2); register 2026-11-30-data-postgres-driver rows 1-14 (R13-R16 and the inherited AOT app rows 7, 8 and 10) done; its row 87 (Debug-build Idle_rule_cases timeout) is carried by epic 11; its deferred rows stay with D8 (row 28) and the owner |
| 11 | D2: Entity model and typed accessors | docs/dforge/specs/2026-12-02-data-entity-model-design.md | R17, R18, R19 | verify | plan complete and merged into local master (66722e91c); register 2026-12-02-data-entity-model rows 1-11 done, findings rows 12-41 recorded; owner check owed |
| 12 | D2: Context, change tracking and saving | docs/dforge/specs/2026-12-02-data-context-saving-design.md | R20, R21, R22, R23 | doing | 2026-11-30 (PostgreSQL driver spec §3.1, architecture §3.15 row 12): retry reads only `DatabaseException.IsTransient` (inside an explicit transaction it means the transaction is lost: replay the whole transaction); `OutcomeUnknown` (connection broken, or FATAL/PANIC read, after the command was written, a lost COMMIT among them) is never retried blindly |
| 13 | D2: Basic LINQ queries and the PostgreSQL dialect | docs/dforge/specs/2026-12-03-data-linq-queries-design.md | R24, R25, R26 | doing | inherits register 2026-11-29-data-aot-test-app row 9; 2026-11-30 (PostgreSQL driver spec §3.5, architecture §3.15 row 13): the dialect casts a parameter `$n::<store type>` (unsized names) when its column's store type is not the kind's written type, never casts a `DateTime` parameter (the ORM rejects a `Kind` that does not match `timestamptz`/`timestamp` before any I/O), casts a selected column the kind's codec does not read to the kind's written type, and orders comparisons before `IS NULL`; Note, 2026-12-02 (data context saving, spec 2026-12-02-data-context-saving-design §3.12): `SqlDialect` and its PostgreSQL cast rules exist (`src/Darkraise/Data/Sql/SqlDialect.cs`, `Providers/Postgres/PostgresSqlDialect.cs`) and write the statements of saving and `FindAsync`; the query epic builds on them. |
| 14 | D2: Raw SQL and schema creation | D2: Raw SQL and schema creation | R27 | open | - |
| 15 | D2: Base exit: sample app and EF Core porting guide | D2: Base exit: sample app and EF Core porting guide | R28 | open | - |
| 16 | D3: Relationships, Include and joins | D3: Relationships, Include and joins | R29 | open | - |
| 17 | D3: Grouping, set operations and subqueries | D3: Grouping, set operations and subqueries | R30 | open | - |
| 18 | D3: Bulk statements, concurrency tokens and savepoints | D3: Bulk statements, concurrency tokens and savepoints | R31 | open | - |
| 19 | D3: Job storage on the data module | D3: Job storage on the data module | R32 | open | - |
| 20 | D4: MySQL driver | D4: MySQL driver | R33 | open | - |
| 21 | D4: MySQL dialect and provider | D4: MySQL dialect and provider | R34 | open | - |
| 22 | D5: SQL Server driver (TDS) | D5: SQL Server driver (TDS) | R35 | open | - |
| 23 | D5: SQL Server dialect and provider | D5: SQL Server dialect and provider | R36 | open | - |
| 24 | D6: SQLite storage engine | D6: SQLite storage engine | R37 | open | - |
| 25 | D6: SQLite SQL front end | D6: SQLite SQL front end | R38 | open | - |
| 26 | D6: SQLite dialect and provider | D6: SQLite dialect and provider | R39 | open | - |
| 27 | D7: Migrations | D7: Migrations | R40 | open | - |
| 28 | D8: Fuzz campaigns and security review | D8: Fuzz campaigns and security review | R41 | open | - |
| 29 | D8: Performance budget met | D8: Performance budget met | R42 | open | - |
| 30 | D8: Stable API and documentation | D8: Stable API and documentation | R43 | open | - |
