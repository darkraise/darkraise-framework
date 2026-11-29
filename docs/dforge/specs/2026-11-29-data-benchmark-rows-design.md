# Data module: benchmark rows and reference stack — design

**Written 2026-11-29.** Data programme epic 9 (`docs/dforge/specs/2026-11-28-data-module-design.md`, R8), the last
D1 epic, after the data gates epic (`docs/dforge/specs/2026-11-29-data-gates-design.md`). darkraise-framework at
`1f1386693`, branch `feat/data-benchmark-rows` in the data worktree `../darkraise-framework-ef`.

**Execution strategy:** sequential — inline execution; one plan on `feat/data-benchmark-rows` (§3.11).

**Depth:** standard — interface

---

## Decisions

Inherited, not asked again:

1. **Process.** The full dforge flow (owner, 2026-11-29: every remaining data epic; no fast mode is offered).
2. **Where rows live** (architecture decision 5, "Build the small part now"): data rows register on the portable
   benchmark harness already on `master` (`tests/Darkraise.Benchmarks`, `tools/benchmarks/run.py`); architecture
   spec §3.11 hands this epic the harness extension (a database server in the bench job, an EF Core reference
   process, a same-work check over rows) and §3.15 the projection-row question.
3. **The bars** (programme spec §3): steady state at most 1.2x the reference stack (EF Core 10 on the vendor's
   driver, JIT), cold start at most 0.5x; a miss is ruled by the owner. Rows stay `gated: false` until R42 (D8).
4. **Builds, tests and CI** (programme constraint 5): builds and filtered tests on the dev host under the memory
   cap; the branch is pushed for one pool run at the epic's end.

Asked in this epic's brainstorm (2026-11-29), with the owner's answers quoted:

5. **Scope with no driver yet.** Asked what the epic delivers while no Darkraise driver exists. Answer: **"All 4
   providers, reference now (Recommended)"** — the harness is extended for data rows; R8's rows are declared for
   PostgreSQL, MySQL, SQL Server and SQLite; the EF Core reference side of all four runs and is recorded now; the
   Darkraise side of each row is `pending` and each driver epic fills it in.
6. **Driver-level rows.** Asked whether to declare rows that compare the Darkraise driver with the vendor's ADO.NET
   driver, no ORM on either side, so each driver epic measures early (programme risk "Driver speed"). Answer:
   **"Yes, add driver rows (Recommended)"** — single row by key, a 1,000-row read and a 100-row batched insert, bar
   1.2x.
7. **Projection row** (architecture §3.15, the owner's to add). Answer: **"Add a projection row (Recommended)"** —
   the 1,000-row list projected to a three-column record through its constructor, the zero-warning form the
   porting guide names.
8. **Tracking.** Answer: **"No tracking, plus one tracked row (Recommended)"** — the list and page rows use
   `AsNoTracking` on both sides; one 1,000-row tracked list row covers change tracking.
9. **Shared harness code.** Answer: **"Fix row 6, extend in place (Recommended)"** — `BenchCommand`'s two parallel
   lists become one row registry, which fixes media benchmark register row 6 (noted there as resolved by this
   epic), and `run.py`'s table grows additively so the PNG rows and their reports are unchanged. The other open
   media rows (4, 17 and the rest) stay with the media programme.
10. **Bench host.** Answer: **"Same rule as PNG rows (Recommended)"** — data rows run in the same x86-64-v3 binary
    under the same host check; a dispatch on the host without AVX2 fails with the existing harness error and is
    dispatched again; the owner's ruling on media row 17 covers both programmes.
11. **Approach.** Offered A (the reference as a native tool of the harness), B (declare only, nothing runs until
    epic 10; the do-less option) and C (a separate data harness or BenchmarkDotNet). Answer: **"A: reference tool
    as native (Recommended)"**. B fails decision 5's "recorded now"; C duplicates the statistics, report and ledger
    code against decision 2, and BenchmarkDotNet cannot time a NativeAOT process against a JIT one.

Recorded from standing owner rules, not asked:

Finish: merge

(owner, 2026-11-29: a green data branch is merged into local `master` by the session.)

Worktree: worktree

(owner, 2026-11-29, `CLAUDE.md`: every data epic runs in the one worktree `../darkraise-framework-ef`; this branch
is cut there and no other worktree is created.)

## 1. Goal

Every row R8 names, plus the driver, tracked-list and projection rows of decisions 6 to 8, exists for each of the
four providers on the portable harness; a bench dispatch runs their EF Core reference side against the CI database
servers on the pool and records a baseline in the ledger. When a driver epic lands, it adds the Darkraise side of
its rows and the harness reports their ratio against the bars of programme §3 with no further harness work.

## 2. Scope

In:

- 40 data rows in `tests/Darkraise.Benchmarks/rows.json` (§3.1), all with a `pending` Darkraise side.
- A deterministic dataset and its schema (§3.2).
- The reference tool `tools/benchmarks/efcore` (`efcore-bench`), a JIT console on EF Core 10 and the vendors'
  drivers (§3.3).
- The data-row protocol, the row checksum, cold-start timing and the allocation column (§3.4 to §3.6).
- `run.py`: pending rows, data rows, seeding, server pinning, row selection by prefix, report, summary and ledger
  fields (§3.7, §3.8).
- `BenchCommand`'s row registry (§3.9).
- The bench job: servers for the selected rows, a `bench_rows` input, LFS only for selected corpora (§3.10).
- One end-of-epic bench dispatch of every data row and its ledger line.

Out:

- Any Darkraise data code: `src/Darkraise/Data` keeps no types. The Darkraise side of every data row is added by a
  driver or ORM epic (§3.12).
- The R25 SQL-cache row (epic 13's) and any further row.
- Gating: every row stays `gated: false` (R42, D8).
- Media rows 4, 17 and the other open rows of `docs/dforge/registers/2026-11-27-portable-benchmark-harness.md`,
  except row 6 (decision 9).
- More than one server version per provider: rows run on the versions of `tools/data/compose.yml` (PostgreSQL 18,
  MySQL 8.4, SQL Server 2022).
- Windows: the bench job is linux-x64 only, as today.

## 3. Design

### 3.1 The rows

Row ids are `data.<provider>.<layer>.<operation>`, `<provider>` one of `postgres`, `mysql`, `sqlserver`,
`sqlite`. Each provider has the same ten rows:

| Operation | Layer | One pass | Options | Bar |
|---|---|---|---|---|
| `coldstart` | orm | one process launch: build the model, open a connection, read one entity by key; timed from process start to the first row (§3.5) | `{}` | 0.5 |
| `bykey` | orm | 1,000 single-entity reads by key, no tracking, a new context per read | `{"lookups":1000}` | 1.2 |
| `list` | orm | 20 queries of 1,000 entities ordered by key, no tracking | `{"rows":1000,"queries":20}` | 1.2 |
| `list-tracked` | orm | as `list`, tracked, a new context per query | `{"rows":1000,"queries":20}` | 1.2 |
| `page` | orm | 100 pages of 50: `country = @c AND is_active`, ordered by `created` descending then key, `Skip`/`Take` | `{"pageSize":50,"pages":100}` | 1.2 |
| `projection` | orm | as `list`, projected to `CustomerSummary(long Id, string Name, decimal Balance)` through its constructor | `{"rows":1000,"queries":20}` | 1.2 |
| `insert` | orm | 10 batches of 100 new entities, one `SaveChangesAsync` per batch, into an emptied table | `{"batch":100,"batches":10}` | 1.2 |
| `bykey` | driver | 1,000 parameterized single-row reads by key | `{"lookups":1000}` | 1.2 |
| `list` | driver | 20 reads of 1,000 rows ordered by key | `{"rows":1000,"queries":20}` | 1.2 |
| `insert` | driver | 10 multi-row `INSERT` statements of 100 parameterized rows (1,100 parameters, under SQL Server's 2,100) | `{"batch":100,"batches":10}` | 1.2 |

Shared rules for both sides:

- **Asynchronous calls only** on both sides (architecture decision 4).
- **Model and connections.** Options, model and data source or connection string are built once per process. A
  unit of work is one read by key, one query or one batch. A context is new per unit of work and is not pooled. Connections come from the provider's default pool, opened and
  closed per unit of work.
- **Fixed inputs.** Keys, countries and page offsets come from fixed sequences in the dataset generator (§3.2), the
  same on both sides.
- **Untimed setup.** `insert` empties its table before each pass, untimed: `BenchProtocol.Time` gains a per-pass
  setup action.

Every row carries `"managed": "pending"` (§3.7), `"native": "efcore"`, `"corpus": null`, `"compare": "exact"` and
`"gated": false`.

### 3.2 Dataset and schema

- **Tables.** `bench_customer` has 10,000 rows and `bench_insert` has the same columns and starts empty. The entity
  `BenchCustomer` has eleven properties, all R15 types: `long Id` (key, not store-generated), `string Name`
  (≤ 64), `string Email` (≤ 128), `string Country` (2), `bool IsActive`, `int Visits`, `decimal Balance` (18,2),
  `double Score`, `DateTime Created` (UTC, whole milliseconds, so that every provider stores it exactly), `Guid
  ExternalId` and `string? Notes` (null on every third row).
- **Generator.** Row *i* is a pure function of *i* and the fixed seed, through SplitMix64.
  `tests/Darkraise.Benchmarks/Data/BenchDataset.cs` holds the generator and the fixed key, country and offset
  sequences; the reference tool compiles the same file as a linked source, so both sides agree by construction.
- **Schema.** The schema is EF Core's own: the reference tool's `seed` command runs `EnsureDeletedAsync` and
  `EnsureCreatedAsync` on the reference model with the provider's default mappings, then inserts the rows in
  chunks of 1,000. The Darkraise side later reads those tables as they are.
- **When seeding runs.** Once per provider per dispatch, untimed, before that provider's first row. A failed seed
  fails every row of that provider and no other.
- **SQLite** uses a database file in the job's temporary directory and no server.

### 3.3 The reference tool

- **Project.** `tools/benchmarks/efcore/EfCoreBench.csproj` (`efcore-bench`, `net10.0`, JIT, Release). It is not in
  `Darkraise Framework.slnx`, not packed, and references no Darkraise project. It compiles `BenchDataset.cs` and
  `RowChecksum.cs` from `tests/Darkraise.Benchmarks/Data` as linked sources.
- **Packages,** pinned exactly as found on nuget.org on 2026-11-29:

  | Provider | Packages |
  |---|---|
  | all | `Microsoft.EntityFrameworkCore` 10.0.15 |
  | PostgreSQL | `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 |
  | MySQL | `MySql.EntityFrameworkCore` 10.0.12, Oracle's provider on Oracle's `MySql.Data`; Pomelo has no EF Core 10 release, its newest being 9.0.0 |
  | SQL Server | `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 |
  | SQLite | `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 |

  The driver rows use the ADO.NET driver each provider package brings: Npgsql, MySql.Data, Microsoft.Data.SqlClient
  and Microsoft.Data.Sqlite. No other driver is pinned.
- **Commands.** `efcore-bench seed <connection.json>` and `efcore-bench run <row> --warmup <w> --passes <p> --options
  <json> <connection.json>` (§3.4).
- **Build.** The tool builds on the runner only, through `natives.efcore` in `rows.json`: `source` is the project,
  and `build` is a `dotnet publish` to a directory with `{out}` linked to the tool's binary. Like libpng for
  `png_bench`, the packages are a CI-time reference: no shipped project references them, and no notice is added to
  `THIRD-PARTY-NOTICES.md`.

### 3.4 Data-row protocol

A data row's input is one file, `connection.json`, which `run.py` writes per provider from the servers file of
`tools/data/servers.py up`: `{"provider","host","port","user","password","database"}`, or
`{"provider":"sqlite","path"}`. Both sides take it in the `<file>...` slot of the existing command line, and the
row's `options` are passed to both sides unchanged.

Both sides print the existing keys (`row`, `side`, `passesMs`, `checksum`, `bytesOut: null`, `runtime`, `aot`,
`simd`) plus:

- `allocBytesPerOp`: the change in `GC.GetTotalAllocatedBytes(precise: true)` over the timed passes, divided by the
  operations they ran. It is null for `coldstart`.
- On the reference side only, `versions`: each package's name and informational version, as read from the loaded
  assemblies.

The reference side's `aot` is false. `run.py` requires `aot: true` only of the managed side, as today.

### 3.5 Same-work check and cold start

- **Row checksum.** `RowChecksum` is FNV-1a 64, the same function as `Checksum.Of`. It runs over every row a pass
  read, in result order, and over each column in declared order:
  - null is byte `0x00`; a present value is `0x01` followed by its encoding;
  - `long`, `int` and `bool` are an 8-byte big-endian `long`;
  - `double` is its IEEE 754 bits, big-endian;
  - `decimal` is its invariant `G` string;
  - `string` is a 4-byte big-endian length and then its UTF-8 bytes;
  - `DateTime` is its UTC ticks;
  - `Guid` is its 16 bytes in RFC 9562 order.

  The output is 16 lowercase hex digits. A read row checksums the last timed pass. An insert row reads its table
  back ordered by key after the last pass and checksums that. The checksum must be equal across every result of a
  row, both sides and every round. A difference fails the row (`compare: exact`).
- **Cold start.** For `coldstart`, a pass is one process launch. `run.py` times it from `Popen` to the moment it
  reads the line `first-row` on the child's stdout. After that line the child prints its JSON result, with an
  empty `passesMs` and the checksum of the one row, and exits. That tail is not timed. `run.py` fills the row's
  `passesMs` with its own launch times. `--warmup` launches are
  untimed and `--passes` launches are timed, all under the same `taskset` pinning.

### 3.6 Statistics

The existing protocol is unchanged: rounds alternate which side runs first, a whole pass is timed, and the report
gives medians, ratio and spread. A row with a pending side has no ratio. `allocBytesPerOp` is the median across a
side's rounds.

### 3.7 Pending rows

`managed` is a new optional row key, either `"pending"` or absent. For a pending row, `run.py`:

- **List check.** Leaves it out of the table-against-`list` comparison. A pending row that `darkraise-bench list`
  prints is a harness error ("row <id> is pending but darkraise-bench lists it"), so a driver epic cannot add a
  Darkraise side without also removing the mark.
- **Run.** Runs only the native side, for the same rounds.
- **Report.** Reports `managedMs`, `ratio` and `spread` as null and `pending: true`.
- **Summary and ledger.** The summary shows the row as `pending` beside its reference median. The ledger accepts a
  report whose only nulls are pending rows'.

### 3.8 `run.py`

The change is additive, and a run that selects only the PNG rows writes the same report, summary and ledger fields
as today. What it adds:

- **Table.**
  - The schema version stays 1.
  - A row may have `corpus: null` only when it names a `provider`.
  - A natives entry may name a project, which `run.py` builds like a C source, through its recipe.
- **Row selection.** `--rows` takes ids and prefixes ending in `*` (`data.postgres.*`). An unmatched id or prefix
  is bad arguments, with exit 2.
- **Servers.**
  - `--servers <file>` names the servers file; a selected server row with no servers file is a harness error.
  - `--compose-project <name>` names the Compose project of `tools/data/servers.py`. Before the first data row,
    `run.py` pins every container of that project to the job's CPUs other than `host.pinnedCpu`
    (`docker update --cpuset-cpus`), and records each server's id, version and CPU set under `host.servers`.
  - `--tools` adds `docker` to the tool line only when the table has a server row.
- **Seeding.** It runs §3.2's seed per provider of the selected rows.
- **Cold start.** It times `coldstart` rows as in §3.5.
- **Report.** Per row, `allocBytesPerOp {managed, native}` and `pending`. Per native, `versions`. For the host,
  `servers`. All of these appear only when a data row is selected.

### 3.9 `BenchCommand`

`BenchCommand` gets one registry, a table from row id to a runner that takes the parsed inputs, options, warmup and
passes. `list` prints its keys and `run` dispatches through it, so an id that is not in the registry is "unknown
row" (exit 2) and never runs `PngEncodeRow`. This is media row 6. The PNG rows keep their "takes no options" check
and their outputs. No data row is registered: each driver epic registers its own (§3.12).

### 3.10 The bench job

`ci.yml` gains the dispatch input `bench_rows` (a string; empty means every row), passed to `run.py --rows`. The
job then does three things:

- **LFS.** It fetches the corpus of each selected row that has one (through `tools/lfs-include.py --asset`), and
  nothing when no selected row has a corpus.
- **Servers.** When a selected row needs a server, it runs `python3 tools/data/servers.py up --project
  darkraise-bench --out "$RUNNER_TEMP/servers.json"` with only those providers' services, before the Benchmark
  step. It passes `--servers` and `--compose-project` to `run.py`. In an `if: always()` step it runs `servers.py
  down --project darkraise-bench`.
- **Timeout.** It keeps its 45-minute timeout unless the dev-host measurement of §3.11's first task shows that a
  full run does not fit; the plan then sets the new value from that measurement.

The job still refuses combined inputs and runs alone.

### 3.11 Delivery and testing

One plan on `feat/data-benchmark-rows` in `../darkraise-framework-ef`.

**First task: the dev-host stability probe.** Before anything is wired into `run.py`, the first task builds the
reference tool, brings up the three servers with `tools/data/servers.py`, and runs every row's reference side under
the protocol on the dev host, under the memory cap. It records:

- the round spread;
- whether any timed pass trends down across a round (JIT tiering not settled after one warmup pass);
- a full run's wall time.

If the spread or the trend misses A12, the warmup or the pass sizes of §3.1 change before the rest is built. A
change in pass size is the only change to §3.1 that the plan may make.

Tests, which extend the existing files:

- `tools/tests/test_bench_run.py`: pending rows, data-row table checks, selection by prefix, connection files,
  seed failure, cold-start timing through a fake child, container pinning through a fake `docker`, the new report,
  summary and ledger fields, and that a PNG-only report is unchanged.
- `tools/tests/test_workflows.py`: the `bench_rows` input, the conditional servers steps, `down` in `if: always()`,
  and the LFS step skipped for corpus-less selections.
- `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs`: the registry (media row 6).
- `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`: the 40 data rows' shape, and golden values of `RowChecksum`
  and `BenchDataset` (the checksum of the 10,000 generated rows).

`efcore-bench` has no test project of its own. Its shared sources are tested in the core suite, and the end-of-epic
dispatch runs it.

**End of the epic.** The branch is pushed. After its push run is green, `gh workflow run ci.yml --ref
feat/data-benchmark-rows -f bench=true -f bench_rows='data.*'` runs every data row. Its report is downloaded, and
its ledger line is committed to `tests/Darkraise.Benchmarks/results.jsonl`.

### 3.12 Handed to later epics

| Epic | Adds the Darkraise side of |
|---|---|
| 10 (PostgreSQL driver) | `data.postgres.driver.*` |
| 13 (basic LINQ), recorded at 15 (R28) | `data.postgres.orm.*` (`insert` needs epic 12) |
| 20, 21 (MySQL) | `data.mysql.driver.*`, then `data.mysql.orm.*` |
| 22, 23 (SQL Server) | `data.sqlserver.driver.*`, then `data.sqlserver.orm.*` |
| 24 to 26 (SQLite) | `data.sqlite.driver.*`, then `data.sqlite.orm.*` |
| 29 (R42) | `gated: true` on every data row, or the owner's ruling per miss |

For each of its rows, an epic registers a runner in `BenchCommand` that reads the `connection.json` of §3.4, and
removes the row's `managed` key. That is the whole harness change a driver epic makes.

## Acceptance

A1. [test, high] `rows.json` declares exactly the 40 rows of §3.1: ten per provider for `postgres`, `mysql`, `sqlserver` and `sqlite`, each with its options, bar (0.5 for `coldstart`, 1.2 otherwise), `"managed": "pending"`, `"native": "efcore"`, `"corpus": null` and `"gated": false`.
A2. [test, neg, high] `darkraise-bench run <id>` for an id that its registry does not hold exits 2 with "unknown row" and runs no row; `list` prints exactly the registry's ids (the two PNG rows today).
A3. [test, neg, high] A run selecting only `png.decode` and `png.encode` writes a report, summary and ledger line with exactly today's fields; no `servers`, `allocBytesPerOp`, `pending` or `versions` key appears.
A4. [test, high] For a pending row, `run.py` runs only the native side for every round and reports `managedMs`, `ratio` and `spread` null and `pending: true`; the ledger accepts the report.
A5. [test, neg, high] A pending row that `darkraise-bench list` prints is a harness error naming the row, and no row runs.
A6. [test, high] `RowChecksum` of a fixed set of rows covering null and every column type of §3.2 equals a golden value, and `BenchDataset`'s 10,000 rows checksum to a golden value; both values are pinned in `BenchRowsTests`.
A7. [test, neg, high] Results of one row whose checksums differ (between rounds or between sides) fail that row with a checksum error, and the other rows still run.
A8. [test, high] For a `coldstart` row, each timed pass is the time from launching the child to its `first-row` line; `--warmup` launches are untimed; the child's later output and exit are not in the time.
A9. [test, high] A steady-state data row reports `allocBytesPerOp.native` as a positive number, and a `coldstart` row reports it null.
A10. [test, high] `--rows` accepts ids and `*`-suffixed prefixes; `data.postgres.*` selects exactly the ten PostgreSQL rows; an id or prefix matching no row exits 2.
A11. [test, high] With a server row selected, `run.py` pins every container of the named Compose project to CPUs that exclude `host.pinnedCpu` before the first data row, and the report's `host.servers` lists each server's id, version and CPU set; a server row with no `--servers` is a harness error.
A12. [demo, medium] On the dev-host probe (§3.11) and on the end-of-epic dispatch, every steady-state data row's reference round medians lie within ±10% of their median, and no row's timed passes fall steadily within a round. Q: is ±10% the stability you want before a baseline is kept, or should it be tighter (±5%) or looser?
A13. [test, high] A seed failure for one provider fails every row of that provider with the seed's stderr kept, and the other providers' rows still run.
A14. [test, high] The bench job passes `bench_rows` to `run.py --rows`, starts `tools/data/servers.py up` only when a selected row needs a server and with only those services, runs `servers.py down` in an `if: always()` step, and skips the LFS pull when no selected row has a corpus.
A15. [test, neg, high] No project in `Darkraise Framework.slnx` references `tools/benchmarks/efcore` or a package it adds, and `src/Darkraise/Darkraise.csproj` still has no `PackageReference`.
A16. [demo, medium] The end-of-epic dispatch with `bench_rows='data.*'` finishes inside the bench job's timeout with every data row green and pending, each with a reference median, `allocBytesPerOp` and `versions`; its ledger line is committed. Q: if the probe shows a full data run takes longer than the 45-minute job timeout, should the plan raise the timeout (Recommended) or split the dispatch by provider?
A17. [demo, high] `tests/Darkraise.Benchmarks/README.md` documents data rows: the connection file, the dataset, the row checksum's encoding, cold-start timing, pending rows, `bench_rows`, and the two steps a driver epic takes (§3.12).
A18. [test, high] Media benchmark register row 6 reads `done` with a note naming this epic, and data programme register row 9 names this spec.

## Riskiest assumption

That a database row's timing on the pool is stable enough to compare against a 1.2x bar while the server runs on
the same host, and that the JIT reference reaches steady state within one warmup pass. If either is wrong, the
baselines this epic records measure noise or warm-up, and every later ratio inherits that. Evidence: none yet. The
PNG rows' spreads (`tests/Darkraise.Benchmarks/results.jsonl`: 1.44 to 1.52 around 1.48) come from CPU-only work.
**unverified — the plan's first task verifies it** on the dev host (§3.11) before `run.py` is changed, and the
end-of-epic dispatch confirms it on the pool (A12).
