# Data module — programme plan

**Asked:** 1. SQL Server dialect and provider (R36) 2. SQLite: storage engine, SQL front end, dialect and provider (R37-R39) 3. Migrations (R40) 4. Hardening: performance budget, fuzz campaigns and security review, stable API and documentation (R41-R43) 5. The review findings earlier data epics left open — what remains of the owner's 2026-11-28 request, "porting Current EF core to nativeAOT, support SQL server, SQlite, My SQL and postgres"
**Spec:** docs/dforge/specs/2026-11-28-data-module-design.md (requirements §6, epics §8, stage exits §9)
**Panel:** none for this tracker; each epic plan runs its own panel
**Approved:** 2026-12-17, decisions 1-5 as recommended

## What reading the code found (2026-12-17)

- Epics 1-22 are built and merged into `master` (8edf3bb4b, equal to `origin/master`): the ORM base, relationships, query depth, bulk statements, job storage, the PostgreSQL, MySQL and SQL Server drivers, and the PostgreSQL and MySQL providers. Eleven of them (11-14, 16-22) said `verify` in the frozen register; the owner closed them on 2026-12-17 (decision 1).
- Not started: the SQL Server provider, the three SQLite epics, migrations and the three hardening epics.
- The earlier handoff counted 54 open rows in two registers. The epic registers together hold 145. All are sorted under "Carried findings": 5 are fixed on `master`, 15 belong to other programmes, and 1 was closed by decision 3.
- `src/Darkraise/Data/Providers` has `Postgres` and `MySql` only. The MySQL provider is 1,165 lines because the SQL writer, saving, schema creation and bulk updates are shared. `Darkraise.Data.Drivers.SqlServer` is complete and its servers (2022, 2025, Express on Windows) already run in CI.
- The last nightly and publish runs on `master` are red on causes outside data: a cancelled osx-arm64 leg, the corpus job (nightly corpora and conformance), and WebP `A24_FuzzTargetRuns` on macOS. Gate 14 therefore holds every merge until a nightly is green on `master` or on the branch.
- Imaging's wave A is being built on `feat/imaging-wave-a` and changes `ci.yml` and `portable-tests.yml`, which the SQL Server provider changes too.
- dforge 6.6.0 has no registers, `next-step` or `handoff claim`; the cockpit reads only `docs/dforge/plans`.

## Design decisions

- D1: This plan replaces the programme register and the epic registers as the live tracker. They stay as frozen history, because rulings and two tests (`test_data_bench_acceptance.py`, `test_data_benchmark_rows_acceptance.py`) cite their rows.
- D2: Each epic is its own dforge 6 plan in `docs/dforge/plans/`, with its design inside it and no separate spec. Every one takes the full panel with the `risk` lens (owner 2026-11-29: no fast mode for data epics). An epic is done when its `<plan>.verify.md` is clean and it is merged.
- D3: One epic at a time, on a `feat/data-<slug>` branch in `../darkraise-framework-ef`. No parallel lanes: the rule is one worktree, and the host has 18 GB while each capped suite may take 6 GB and imaging builds beside it.
- D4: An epic may be built as an auto run, but an auto run never pushes or merges. Its CI part (push run, Windows, bench and nightly dispatches) and the merge into local `master` run in an attended session. `master` is pushed by the owner only.
- D5: Performance comes before the fuzz campaigns and the security review, the reverse of the old register: a source change voids a campaign, so the campaigns run on code that has stopped moving.
- D6: A carried finding is checked against the current code before anyone works on it; a row that no longer holds is closed with that evidence.
- Out of scope: the spec's non-goals and candidate rows, and `Darkraise.DataProvider.EFCore*` and `Darkraise.Jobs.EFCore` (R97 stays with the framework improvement programme).
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, `src/Darkraise/Data/README.md` (guards G1-G8). A ruling that gates.md sends to "the epic's register" goes into the epic plan's Log.

## Decisions for the owner

All five decided 2026-12-17 as recommended; what each changed is in the Log.

1. Close epics 11-14 and 16-22, whose only missing step is your check? — recommended: yes, on their recorded evidence, because every plan is complete and merged and their leftovers are listed below. **Decided 2026-12-17: yes, epics 11-14 and 16-22 are closed.**
2. Order after the SQL Server provider? — recommended: findings sweep, SQLite, migrations, hardening. The sweep first, because timing-dependent tests have repeatedly turned CI red; migrations after SQLite, because SQLite's limited `ALTER TABLE` forces table rebuilds that the migration design must allow for. The alternative is migrations before SQLite, if an app on a server database needs them sooner. **Decided 2026-12-17: findings sweep, SQLite, migrations, hardening.**
3. A raw `SET TRANSACTION ISOLATION LEVEL` survives SQL Server's connection reset. Should the driver restore it, at one round trip per affected return? — recommended: no, keep the limitation the README documents. Only a caller's own raw SQL causes it, and that caller can set `READ COMMITTED` again before returning the connection; until then the next renter's commands run at the leaked level. **Decided 2026-12-17: no restore; sqlserver 46 is closed as documented behaviour.**
4. Take the framework audit's data-cost findings (R98: P27-P33) into the performance epic? — recommended: yes, because they need the same benchmark rows as R42. **Decided 2026-12-17: yes, R98 (P27-P33) joins phase 8.**
5. Amend two relationship spec clauses to what was built, which is EF Core 10's behaviour? A nullable `int?` foreign key stays optional under a non-nullable navigation (A2), and removing a child from an optional cascade collection clears its key instead of deleting it (A10). — recommended: yes, because porting EF Core code is the goal. **Decided 2026-12-17: yes, both clauses amended in the relationships spec.**

## Phases

### Phase 1: Move the tracker to dforge 6 (done)
Delivers: all asks (tracking) · Changes: this plan, the data registers' headers, the programme spec
- Sort every open row, freeze the registers, point the spec here.
- Check: `python3 -m unittest tools.tests.test_data_bench_acceptance tools.tests.test_data_benchmark_rows_acceptance` gives the same result as on `master`.

### Phase 2: SQL Server dialect and provider (done)
Delivers: asked 1 · Changes: `Data/Providers/SqlServer`, `Data/Sql`, saving, schema and bulk paths, `Darkraise.Data.Testing`, the AOT app, the sample, benchmark rows, CI, README and PORTING
- Plan: `docs/dforge/plans/2026-12-17-data-sqlserver-provider.md`, written from "Inputs for phase 2".
- Check: the provider behaviour suite and the job storage contract pass on SQL Server 2022 and 2025, JIT and NativeAOT.

### Phase 3: Findings sweep (done)
Delivers: asked 5 · Changes: tests first, then the data module
- Plan: `docs/dforge/plans/2026-12-17-data-findings-sweep.md`, with every carried row's verdict in `2026-12-17-data-findings-sweep.rows.md`.
- Timing-dependent tests and test memory, then defects and credential hygiene, then test gaps.
- Check: every row under "Carried findings" assigned to this phase is fixed, or closed with its evidence.

### Phase 4: SQLite storage engine
Delivers: asked 2 (R37) · Changes: `Data/Drivers/Sqlite`
- The plan fixes the supported concurrency mode first (spec §10: the BCL has exclusive byte-range locks only, and none on macOS), because a mistake here loses user data.
- Check: `PRAGMA integrity_check` by the reference tool, and fault injection at every write.

### Phase 5: SQLite SQL front end
Delivers: asked 2 (R38) · Changes: `Data/Drivers/Sqlite`
- Check: the recorded statement corpus matches the reference `sqlite3`.

### Phase 6: SQLite dialect and provider
Delivers: asked 2 (R39) · Changes: `Data/Providers/Sqlite`, the job storage contract rows, `data.sqlite.*` benchmark rows
- Check: the provider behaviour suite passes on the managed engine.

### Phase 7: Migrations
Delivers: asked 3 · Changes: `Data/Migrations`, DDL for each provider
- Adopts a database `EnsureCreatedAsync` made, the job store's three tables included (their shape is frozen until then).
- Check: apply and revert on all four providers.

### Phase 8: Performance budget
Delivers: asked 4 (R42; R98 by decision 4) · Changes: the data hot paths, benchmark rows and gating
- Settle the benchmark host's noise first: 29 of 36 steady reference rows missed the stability bar (benchmark register row 12), so no row can be gated yet.
- Job store candidates, only if a measurement asks for them: `SKIP LOCKED` claims, `LISTEN/NOTIFY`.
- Check: every row of every provider within spec §3's bars, or the miss ruled by the owner.

### Phase 9: Security review and fuzz campaigns
Delivers: asked 4 (R41) · Changes: driver authentication and TLS code, the fuzz ledger
- Review and fix first; the campaigns of 24 CPU-hours per target run last.
- Check: findings resolved or ruled; every target's campaign clean.

### Phase 10: Stable API and documentation
Delivers: asked 4 (R43) · Changes: the public API, README, PORTING
- Remove `[Experimental("DRDATA001")]`; the guide covers every provider.
- Check: no `DRDATA001` left; the sample passes on all four providers.

## Inputs for phase 2

Handed on by the SQL Server driver, MySQL provider and job storage epics:

- Parameters: cast one whose column's store type differs from its kind's declared type (`CAST(@pN AS datetime)`, `varchar(n)`, `decimal(p, s)`), and measure a store-type hint against the cast. A statement takes at most 2,098 parameters, which padded `collection.Contains` lists can reach.
- Generated values come back through `OUTPUT INSERTED.…`; `LastInsertId` is 0, and `SCOPE_IDENTITY()` is `numeric(38, 0)`, which `GetInt64` refuses. A table with triggers needs `OUTPUT … INTO` a table variable, and a trigger's counts join `RecordsAffected` unless it sets `NOCOUNT`.
- Savepoints are `SAVE TRANSACTION` and `ROLLBACK TRANSACTION <name>`, names at most 32 characters, with no release: a release produces no statement, and the save path skips the empty prefix in `StatementIndex`.
- `Snapshot` isolation needs `ALLOW_SNAPSHOT_ISOLATION`. The null raw-SQL hole declares `nvarchar(4000)` and fails against binary columns: a porting-guide row.
- Job storage: list `JobStorageContract.Cases` for the SQL Server servers, as `JobStoreContractRows` does; the store itself does not change.
- Benchmark: the `data.sqlserver.orm.*` rows.
- Carried rows: mysql-provider 17 (37 neutral behaviour rows compile only with the PostgreSQL driver, so a one-provider build drops them), mysql-provider 30 (split `DatabaseSchema`'s two modes now that a third provider arrives), sqlserver 20 (`Strict` against a server without TDS 8.0 is reported as transient, so a retrying strategy would retry it).

## Carried findings

Each name is a frozen register under `docs/dforge/registers/`: programme = 2026-11-28-data-programme, benchmark = 2026-11-29-data-benchmark-rows, pg-driver = 2026-11-30-data-postgres-driver, model = 2026-12-02-data-entity-model, saving = 2026-12-02-data-context-saving, linq = 2026-12-03-data-linq-queries, raw-sql = 2026-12-05-data-raw-sql-schema, base-exit = 2026-12-06-data-base-exit, relations = 2026-12-06-data-relationships, grouping = 2026-12-07-data-grouping-subqueries, bulk = 2026-12-08-data-bulk-concurrency, jobs = 2026-12-08-data-job-storage, mysql-driver = 2026-12-09-data-mysql-driver, mysql-provider = 2026-12-10-data-mysql-provider, sqlserver = 2026-12-12-data-sqlserver-driver.

Open rows:

- Closed by phase 2: mysql-provider 17, 30; sqlserver 20; the SQL Server half of benchmark 10
- Phase 3: every row it carried, phase 2's report included, is fixed or closed with its evidence in `docs/dforge/plans/2026-12-17-data-findings-sweep.rows.md`
- Closed by decision 3: sqlserver 46 (the README documents the limitation)
- Fixed on `master`, closed: grouping 13 (A18 now compares fixed commits); bulk 12, mysql-provider 34, sqlserver 45 (a27 no longer wraps `tools/test.sh`); jobs 15 (the Windows floor is now 705 and ran green)
- Other programmes, not worked here: the Git pipe tests of pg-driver 80; model 35, 37-41; base-exit 9-12; relations 75; grouping 19; mysql-driver 18, 19; mysql-provider 32

Deferred rows that come back (the other deferred rows are process records or accepted):

- Phase 6: benchmark 10 (only the `data.sqlite.*` rows remain)
- Phase 8: benchmark 11, 12
- Phase 9: pg-driver 16 (the pooled reset fails open), 75-79

## Sessions

Session 1: phase 1 · then each epic runs its own plan's sessions, the first of them writing that plan.

## Acceptance

- A1 (asked 1): stage D5's exit: the behaviour suite passes on SQL Server 2022 and 2025 — CI suites `data` and `data-aot`.
- A2 (asked 2): stage D6's exit: the suite passes on the managed engine, and files interchange with the reference `sqlite3`.
- A3 (asked 3): R40 is met on all four providers.
- A4 (asked 4): R41-R43 are met, or each miss is ruled by the owner.
- A5 (asked 5): no row under "Carried findings" is left without a fix, a closing reason or a named owner.

## Gates

- Per epic: the gates of `docs/dforge/gates.md` its files call for; gates 7-9 (untrusted input, documentation, data review) always.
- On CI: the push run (gates 5, 13, 15, 16) and the nightly sweep (4, 6, 10, 14). While `master`'s nightly is red for another programme, prove gate 14 with a nightly dispatched on the branch.
- On the dev host: filtered checks under the memory cap only. The core suite with MySQL announced peaks at 8.3 GB, over the cap, so it runs on CI.

## Log

- 2026-12-17, phase 1: rows sorted from their register text, with the code opened only for the five closed as fixed; D6 covers the rest.
- 2026-12-17, phase 1: tracked on `feat/data-sqlserver-provider`, the next epic's branch, so this plan reaches `master` with that epic.
- 2026-12-17, approval: the owner approved the plan with decisions 1-5 as recommended. Decision 5 is applied to `docs/dforge/specs/2026-12-06-data-relationships-design.md` (§3.2 step 5, §3.4, A2, A10), which closes relations 19 and 20.
- 2026-12-17, phase 2: built, verified and merged into `master` at c11cec5f8 on the owner's word; asked 1 and A1 are met. Phase 3 is next and has no plan yet.
- 2026-12-18, phase 3: merged into `master` at 5fd4604e3 on the owner's word, with its report's gap (A11's five tests never seen to fail) and `master`'s CI red outside the data jobs; gate 4 green after 20 imaging, asset and audio campaigns were taken. Its open Medium, F1, is `2026-12-17-data-refused-detection.md` on `feat/data-refused-detection`, approved 2026-12-18 with decisions 1-3 as recommended, before phase 4; bringing severed dependents back is a plan after it.
- 2026-12-18, F1: `2026-12-17-data-refused-detection.md` closed and merged into `master` on the owner's word; outside the data jobs its push run had a Git memory test fail once and pass on rerun, and `Framework coverage` cancelled at the job bound. Its Lows (F2-F5, an untested keep-notes rule) are listed in its report, not fixed. Bringing severed dependents back is the next plan, before phase 4.
- 2026-12-19, severed dependents: `docs/dforge/work/2026-12-19-0011-data-orphans-at-save/plan.md` (orphans deleted at the save) approved with decisions 1-3 as recommended, on `feat/data-orphans-at-save`, before phase 4.
- 2026-12-19, severed dependents: `docs/dforge/work/2026-12-19-0011-data-orphans-at-save/plan.md` closed and merged into `master` on the owner's word; every data job green on the push run and the Windows dispatch, the other failures `master`'s known ones plus Jobs A38 and PNG `a20` on Windows (outside the change, passing locally). Its Lows F3-F10 are listed in its report, not fixed; F8-F10 are README sentences. Phase 4 (SQLite storage engine) is next.
