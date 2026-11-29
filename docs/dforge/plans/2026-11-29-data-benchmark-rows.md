# Data benchmark rows and reference stack Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Declare the 40 data benchmark rows (R8, decisions 5-8) on the portable harness, run their EF Core reference side on the pool against the CI database servers, and record a baseline, with each Darkraise side `pending`.

**Architecture:** A JIT console `efcore-bench` (EF Core 10 and the vendors' drivers) is a new native of `tests/Darkraise.Benchmarks/rows.json`, built on the runner like `png_bench`, sharing the dataset, row checksum and async timing sources with `darkraise-bench`. `run.py` grows additively: data rows with a provider and a connection file, pending managed sides, seeding, cold-start launches, an allocation column, and (only if the probe asks) container pinning. The bench job starts the database servers only for selected data rows.

**Tech Stack:** C# 14 / .NET 10 (NativeAOT `darkraise-bench`, JIT `efcore-bench`), EF Core 10.0.15 with Npgsql, Oracle MySQL, SQL Server and SQLite providers, Python 3 (`run.py`, `unittest`), GitHub Actions on the ghr pool, Docker Compose through `tools/data/servers.py`.

**Spec:** docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7 (Tasks 6 and 8: `run.py`'s shared paths)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests -v`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `tools/test.sh --project core --exclude-trait Category=Corpus` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

## Global Constraints

- Work only in `/root/repositories/darkraise-framework-ef` on `feat/data-benchmark-rows` (owner rule 2026-11-29, `CLAUDE.md`); never create another worktree.
- Builds and filtered tests on the dev host run under the memory cap: `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800% <command>` with an explicit timeout, `-m:2`, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` do the shutdown).
- `src/Darkraise/Darkraise.csproj` and `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj` gain no `PackageReference`; `src/Darkraise/Data` gains no type.
- `tools/benchmarks/efcore/EfCoreBench.csproj` is not added to `Darkraise Framework.slnx`, not packed, references no Darkraise project.
- Reference packages exactly: `Microsoft.EntityFrameworkCore` 10.0.15, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4, `MySql.EntityFrameworkCore` 10.0.12, `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15, `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15.
- A run selecting only `png.decode` and `png.encode` writes today's report, summary and ledger fields exactly (A3): every new key appears only when a data row is selected.
- Every data row stays `"gated": false`; bars 0.5 for `orm.coldstart`, 1.2 otherwise.
- The data tests' servers are never touched: local runs use `servers.py up --project darkraise-bench --out <scratch>/servers.json` and `down` with the same flags; nothing issues `CREATE DATABASE` or `DROP DATABASE`.
- Commits are local; `feat/data-benchmark-rows` may be pushed for CI with `ALLOW_PUSH=1` (Task 13 only); `master` and tags are never pushed.
- C# style: file-scoped namespaces, nullable enabled, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`; format with `csharpier format <files>`.
- Windows Git Bash (uncovered): a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open — convert with `cygpath -m`.
- Windows Git Bash (uncovered): `/c/Users/x` and `C:/Users/x` never compare equal as strings — normalise with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash (uncovered): Windows tool output ends lines with `\r` — pipe through `tr -d '\r'` before comparing.
- Windows Git Bash (uncovered): `awk -v name=value` processes backslash escapes — pass the value in the environment.
- Windows Git Bash (uncovered): Node's `import()` of `D:/x/y.mjs` reads `d:` as a scheme — use `pathToFileURL(path).href`.
- macOS (uncovered): BSD `sed -i` needs a suffix argument — write a temporary file and `mv` it.
- macOS (uncovered): BSD `date` has no `-d` — use `date -r <epoch>` or compute in awk.

## Contracts

- **C1 `BenchCustomer`** (`tests/Darkraise.Benchmarks/Data/BenchCustomer.cs`, namespace `Darkraise.Benchmarks.Data`): a sealed class with settable properties in this order: `long Id`, `string Name`, `string Email`, `string Country`, `bool IsActive`, `int Visits`, `decimal Balance`, `double Score`, `DateTime Created`, `Guid ExternalId`, `string? Notes`; and `public sealed record CustomerSummary(long Id, string Name, decimal Balance)`.
- **C2 `BenchDataset`** (`tests/Darkraise.Benchmarks/Data/BenchDataset.cs`, static): `const int RowCount = 10_000`; `const int CountryCount = 10`; `static IReadOnlyList<string> Countries`; `static BenchCustomer Row(int index)` (index 0-based, `Id = index + 1`); `static long Key(int i)`; `static long Start(int i)`; `static (string Country, int Page) Page(int i)`; `static BenchCustomer InsertRow(int batch, int index)` (ids 1 to `batch * 100 + 100`, deterministic). Every `Key`, `Start`, `Page` is a pure function of `i`, valid for `i >= 0`.
- **C3 `RowChecksum`** (`tests/Darkraise.Benchmarks/Data/RowChecksum.cs`): a `struct` with `Add(long?)`, `Add(int?)`, `Add(bool?)`, `Add(double?)`, `Add(decimal?)`, `Add(string?)`, `Add(DateTime?)`, `Add(Guid?)`, `AddCustomer(BenchCustomer)` (11 columns in C1 order), `AddSummary(CustomerSummary)`, and `string ToHex()` (16 lowercase hex digits); encoding exactly spec §3.5; allocation-free except `ToHex`. `static string Expected(string operation, string optionsJson)` returns the dataset's expected checksum for an operation of spec §3.1.
- **C4 `BenchProtocol.TimeAsync`** (`tests/Darkraise.Benchmarks/BenchProtocol.cs`): `static Task<TimedPasses> TimeAsync(int warmup, int passes, Func<Task>? setup, Func<Task> pass, TimeSpan warmupFloor = default)`; `sealed record TimedPasses(double[] PassesMs, long AllocatedBytes)`; warm-up runs `setup` then `pass` until both `warmup` passes and `warmupFloor` wall time have elapsed; `AllocatedBytes` sums the `GC.GetTotalAllocatedBytes(precise: true)` difference around each timed `pass` only.
- **C5 operations**: `orm.coldstart`, `orm.bykey`, `orm.list`, `orm.list-tracked`, `orm.page`, `orm.projection`, `orm.insert`, `driver.bykey`, `driver.list`, `driver.insert`; options per spec §3.1 table; row id `data.<provider>.<operation>`, providers `postgres`, `mysql`, `sqlserver`, `sqlite`.
- **C6 connection file**: JSON `{"id","provider","host","port","user","password","database","tls"}` for server providers (`tls` is `"off"`), `{"provider":"sqlite","path"}` for SQLite; written mode 0600.
- **C7 `efcore-bench`**: argv `efcore-bench <operation> --warmup <w> --passes <p> --options <json> <connection.json>` and `efcore-bench seed <connection.json>`; exit 2 on bad arguments or an unhonourable `tls`; prints one JSON object with `row`, `side: "native"`, `passesMs`, `checksum`, `bytesOut: null`, `runtime`, `aot: false`, `simd`, `allocBytesPerOp`, `versions` (`{"packages": {name: version}, "build": {...}, "warmupFloorMs": n}`); `orm.coldstart` prints the line `first-row` (flushed) before its JSON; `seed` prints one JSON object `{"serverVersion": "<reported>"}`; a pass whose checksum differs from `RowChecksum.Expected` exits 1 with stderr `checksum differs from the dataset: expected <x>, got <y>`.
- **C8 `rows.json`**: optional row keys `provider` (one of C5's) and `managed` (`"pending"`); `corpus` may be null only with `provider`; top-level `"servers": {"postgres": "postgres-18", "mysql": "mysql-8.4", "sqlserver": "sqlserver-2022"}`; `natives.efcore` `{"source": "tools/benchmarks/efcore/EfCoreBench.csproj", "build": "<dotnet publish recipe>", "tools": []}`.
- **C9 `run.py` flags**: `--rows` ids or `*`-suffixed prefixes; `--plan` prints two lines `corpora: <ids space-separated>` and `services: <ids space-separated>` (empty after the colon when none) and exits 0; `--preflight` runs only the x86-64-v3 check, prints nothing and exits 0, or prints `host lacks x86-64-v3 CPU flags: <flags>` and exits 1; `--servers <file>`; `--compose-project <name>` (Task 10 only).
- **C10 report and ledger fields** (data rows only): per row `pending` (bool) and `allocBytesPerOp` `{"managed": n|null, "native": n|null}`; `toolchain.natives.efcore` `{"runtime", "versions"}`; `host.servers` list of `{"id","version","address","cpuset"}` (`cpuset` null without pinning); ledger rows add `pending` and `allocBytesPerOp`, the ledger line adds `servers`.
- **C11 error strings**: `row <id> is pending but darkraise-bench lists it`; `seed failed for <provider>`; `no --servers for server row <id>`; `unknown row <id>` (BenchCommand, exit 2).

## Assumptions (evidence)

- The riskiest assumption of the spec (database-row stability on a shared host; JIT steady state within the warm-up floor): unverified — Task 4 verifies it. Tasks 1 to 3 only add sources the probe needs and change no harness behaviour, so the spec's order (the probe before `run.py` changes) holds.
- `run.py` starts a native as `<binary> <operation> <common args>` (`tools/benchmarks/run.py`, `side_command`, read 2026-11-29), so C7's argv needs no special case.
- `run.py` compares the table's ids with `darkraise-bench list` (`tools/benchmarks/run.py`, the block after `missing_v3_flags()`, read 2026-11-29); pending rows must be excluded there.
- The `servers.py` servers file is a JSON list of `{id, provider, version, host, port, user, password, database}` (`tools/data/servers.py`, the `servers.append` block, read 2026-11-29); `version` is the label, not the reported version.
- The SQL Server login is `db_owner` of `darkraise_test` only (`tools/data/servers.py`, `_sqlserver_setup`, read 2026-11-29).
- `tools/tests` runs on every push (`.github/workflows/portable-tests.yml`, `python3 -m unittest discover -s tools/tests -v`, read 2026-11-29).
- Package versions: nuget.org flat-container index queried 2026-11-29 (newest stable 10.x as listed in Global Constraints; Pomelo's newest 9.0.0).

## Task index

1. Dataset and entity
2. Row checksum and async timing
3. Reference tool efcore-bench
4. Dev-host probe
5. BenchCommand row registry
6. Row table, selection, plan and preflight
7. Pending rows
8. Data-row runs: connection files, seeding, report and ledger
9. Cold-start launches
10. Container pinning and network path
11. Bench job
12. Documentation and registers
13. End-of-epic dispatch and baseline

---

### Task 1: Dataset and entity

**Files:**
- Create: `tests/Darkraise.Benchmarks/Data/BenchCustomer.cs`
- Create: `tests/Darkraise.Benchmarks/Data/BenchDataset.cs`
- Test: `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C1, C2

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs::BenchDataset`**

- `BenchRowsTests.cs::Dataset_rows_are_deterministic` (unit): given `BenchDataset.Row(i)` for every `i` in 0..9999 called twice, asserts every property pair equal and `Id == i + 1`; fails today because `BenchDataset` does not exist.
- `BenchRowsTests.cs::Dataset_values_meet_the_generator_rules` (unit): over all rows asserts `Name` 1-64 and `Email` 1-128 chars, `Country` in `Countries` (10 entries, each 2 chars), no leading/trailing space, every char `<= '\uFFFF'` and not a surrogate, `Score` finite and not negative zero, `Created.Kind == Utc` with `Ticks % TimeSpan.TicksPerMillisecond == 0`, `Balance` scale ≤ 2 and |value| < 10^16, `Notes` null exactly when `(i + 1) % 3 == 0` and otherwise ≤ 256 chars, and three quarters (7,500) `IsActive`.
- `BenchRowsTests.cs::Every_fixed_page_is_full` (unit): for `i` in 0..99, `Page(i)` names a country with at least `(page + 1) * 50` active rows; fails today (no generator).
- `BenchRowsTests.cs::Keys_and_starts_are_in_range` (unit): for `i` in 0..999, `1 <= Key(i) <= 10000`; for `i` in 0..19, `1 <= Start(i) <= 9001`; `InsertRow(b, k).Id == b * 100 + k + 1` for `b` 0..9, `k` 0..99.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800% timeout 900 tools/test.sh --project core BenchRows`
Expected: FAIL (compile error: `BenchDataset` not found)

- [ ] **Step 3: Implement**

1. `BenchCustomer` and `CustomerSummary` per C1.
2. `BenchDataset` per C2: SplitMix64 over `seed ^ (ulong)index` with a fixed `const ulong Seed`; `Countries` ten fixed ISO codes; `Created` = fixed UTC epoch plus whole milliseconds; `Balance` built from an integer of cents; `IsActive` false exactly when `index % 4 == 3`; `Key(i)` = `1 + (i * 7919L) % 10000`; `Start(i)` = `1 + (i * 450L) % 9001`; `Page(i)` = `(Countries[i % 10], (i / 10) % 15)`; `InsertRow` derives its values from `Row(index)` with the new id.
3. Nothing references any data package; the file compiles under `IsAotCompatible`.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800% timeout 900 tools/test.sh --project core BenchRows`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/Data tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs
git commit -m "test(bench): add the data benchmark dataset"
```

### Task 2: Row checksum and async timing

**Files:**
- Create: `tests/Darkraise.Benchmarks/Data/RowChecksum.cs`
- Modify: `tests/Darkraise.Benchmarks/BenchProtocol.cs` (add `TimeAsync` and `TimedPasses` beside `Time`)
- Test: `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`

**Interfaces:**
- Consumes: C1, C2
- Produces: C3, C4

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs::RowChecksum`**

- `BenchRowsTests.cs::Row_checksum_golden` (unit): a fixed sequence (null of each type, `long.MinValue`, `int` 7, `true`, `-0.25`, `1.50m`, `"ü€"`, a `DateTime` of ticks 638000000000000000, a fixed `Guid`) hashes to a pinned 16-hex value computed by hand from spec §3.5; fails today because `RowChecksum` does not exist.
- `BenchRowsTests.cs::Row_checksum_is_value_canonical` (unit): `Add(1.5m)` and `Add(1.50m)` give equal hashes; the same ticks with `Kind` `Utc`, `Local` and `Unspecified` give equal hashes; `Add((long?)null)` differs from `Add(0L)`.
- `BenchRowsTests.cs::Dataset_checksum_golden` (unit): `AddCustomer` over all 10,000 rows in id order equals a pinned value; `Expected(op, options)` for each of C5's ten operations with spec §3.1's options equals a pinned value (ten pins), and `Expected` for `orm.projection` differs from `orm.list`.
- `BenchRowsTests.cs::Row_checksum_does_not_allocate` (unit): `GC.GetAllocatedBytesForCurrentThread()` is unchanged across 1,000 `AddCustomer` calls on a pre-built row.
- `BenchRowsTests.cs::TimeAsync_counts_only_timed_passes` (unit): with `warmup 2, passes 3`, a setup that allocates 1 MB and a pass that allocates 1,000-byte arrays ten times, asserts 3 pass times, setup called 5 times, and `AllocatedBytes` between 30,000 and 40,000; with `warmupFloor` 200 ms and a 10 ms pass, asserts at least 200 ms elapsed before the first timed pass.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800% timeout 900 tools/test.sh --project core BenchRows`
Expected: FAIL (compile error: `RowChecksum` not found)

- [ ] **Step 3: Implement**

1. `RowChecksum` per C3 and spec §3.5: FNV-1a 64 with `Checksum.Of`'s constants; `decimal` normalised (trailing zeros removed) then sign byte, scale byte, 96-bit integer big-endian from `decimal.GetBits(value, Span<int>)`; `DateTime` as `Ticks`; `Guid` via `TryWriteBytes(span, bigEndian: true, out _)`; strings as length plus UTF-8 through a stack buffer chunked so no heap allocation occurs.
2. `Expected(operation, optionsJson)` reproduces what each operation of spec §3.1 reads (keys, starts, pages, projection columns, inserted batch rows) from `BenchDataset`, hashing in result order; `orm.coldstart` is the checksum of `Row(Key(0) - 1)`.
3. `TimeAsync` per C4; `Time` is unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800% timeout 900 tools/test.sh --project core Benchmarks`
Expected: PASS (all `Benchmarks` tests, PNG ones included)

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/Data/RowChecksum.cs tests/Darkraise.Benchmarks/BenchProtocol.cs tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs
git commit -m "test(bench): add the row checksum and async timing"
```

### Task 3: Reference tool efcore-bench

**Files:**
- Create: `tools/benchmarks/efcore/EfCoreBench.csproj`
- Create: `tools/benchmarks/efcore/Program.cs` (argv, connection file, JSON output)
- Create: `tools/benchmarks/efcore/BenchContext.cs` (model with spec §3.2's pinned store types and index, seed)
- Create: `tools/benchmarks/efcore/OrmRows.cs`
- Create: `tools/benchmarks/efcore/DriverRows.cs`

**Interfaces:**
- Consumes: C1, C2, C3, C4, C5, C6
- Produces: C7

**Items:** 1, 3, 4, 5, 8
**Depends on:** Task 2
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: No new test, because spec §3.11 gives `efcore-bench` no test project: its shared sources are tested by Tasks 1-2, and its behaviour is verified against live servers by Task 4's probe and Task 13's dispatch**

- [ ] **Step 2: Build**

Run: `cd tools/benchmarks/efcore && systemd-run --scope -p MemoryMax=6G -p CPUQuota=800% timeout 900 dotnet publish EfCoreBench.csproj -c Release -r linux-x64 -o "$SCRATCH/efcore-bench" -m:2 --disable-build-servers; dotnet build-server shutdown`
Expected: build succeeds with 0 warnings.

- [ ] **Step 3: Implement**

1. Project per spec §3.3: `net10.0`, `OutputType Exe`, `AssemblyName efcore-bench`, framework-dependent, `PublishReadyToRun false`, no trimming, `ServerGarbageCollector false`, `InvariantGlobalization false`, the five packages of Global Constraints exactly; `<Compile Include>` links `../../../tests/Darkraise.Benchmarks/Data/*.cs` and `../../../tests/Darkraise.Benchmarks/BenchProtocol.cs`.
2. `Program`: parse C7's argv; read C6; build provider options once (Npgsql `SSL Mode=Disable`; MySql.Data `SslMode=Disabled;AllowPublicKeyRetrieval=true`; SqlClient `Encrypt=false`; SQLite `Data Source=<path>`); a `tls` other than `"off"` exits 2; print C7's JSON with `versions` read from the loaded assemblies' `AssemblyInformationalVersionAttribute` plus the build settings and `warmupFloorMs` (a `const` the probe sets; start at 1000).
3. `BenchContext`: `bench_customer` and `bench_insert` with `HasColumnName` snake case and `HasColumnType` exactly spec §3.2's table per provider, `Id` `ValueGeneratedNever`, index `(country, created)`; `seed` drops the two tables if they exist and creates them through `IRelationalDatabaseCreator.CreateTablesAsync()` on a model holding only them, inserts `BenchDataset` rows in chunks of 1,000, and prints `{"serverVersion": ...}` (`SELECT version()`, `SELECT VERSION()`, `SELECT @@VERSION`, `SELECT sqlite_version()`); for SQLite deletes the file first. No `EnsureDeleted`, `EnsureCreated`, `CREATE DATABASE` or `DROP DATABASE` anywhere.
4. `OrmRows`: each `orm.*` operation exactly as spec §3.1, a new context per unit of work, no pooling, async only, hashing every row inline with `RowChecksum`; insert rows empty `bench_insert` in `setup`, read it back ordered by key after each pass untimed; compare each pass's checksum with `RowChecksum.Expected` and exit 1 with C7's message on a difference; time through `TimeAsync` with the warm-up floor; `orm.coldstart` reads one entity, writes and flushes `first-row`, then prints the JSON with empty `passesMs`.
5. `DriverRows`: `driver.*` as spec §3.1 through the provider's ADO.NET driver as shipped (decision 12): a new command per unit of work on a pooled connection, typed getters (`GetInt64`, `GetString`, `GetBoolean`, `GetInt32`, `GetDecimal`, `GetDouble`, `GetDateTime`, `GetGuid`, `IsDBNull`), no `PrepareAsync`; the dialect's limit form (`LIMIT 1000`, `TOP (1000)`); SQLite and MySQL `Guid`/`decimal`/`DateTime` read in the stored form of spec §3.2 and converted before hashing.

- [ ] **Step 4: Smoke run against SQLite**

Run: `"$SCRATCH/efcore-bench/efcore-bench" seed <scratch>/sqlite.json && "$SCRATCH/efcore-bench/efcore-bench" orm.bykey --warmup 1 --passes 2 --options '{"lookups":1000}' <scratch>/sqlite.json` with `sqlite.json` = `{"provider":"sqlite","path":"/dev/shm/darkraise-bench.db"}`
Expected: seed prints `{"serverVersion": "3...."}`; the run prints one JSON object with two `passesMs`, a checksum equal to `RowChecksum.Expected("orm.bykey", ...)` and a positive `allocBytesPerOp`.

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/efcore
git commit -m "feat(bench): add the EF Core reference tool"
```

### Task 4: Dev-host probe

**Files:**
- Modify: `tools/benchmarks/efcore/Program.cs` (the warm-up floor constant only)
- Modify: `docs/dforge/registers/2026-11-29-data-benchmark-rows.md` (row 1's note: the probe's figures)

**Interfaces:**
- Consumes: C6, C7
- Produces: the probe record that Tasks 9, 10 and 11 read (register row 1 note: `probe: spread <max>%, drift <max>%, floor <ms>, pinning <needed|not needed>, bridge <needed|not needed>, full both-sides projection <min> min`)

**Items:** 1
**Depends on:** Task 3
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: No new test, because this task measures and records; its acceptance is A12's demo, checked by the figures it records**

- [ ] **Step 2: Start the probe's own servers**

Run: `python3 tools/data/servers.py up --project darkraise-bench --out "$SCRATCH/servers.json"`
Expected: prints the servers file path and three `started` lines; the worktree's default project is untouched.

- [ ] **Step 3: Measure**

1. Write the three connection files (C6) from `$SCRATCH/servers.json` and one for SQLite under `/dev/shm`; seed each provider.
2. For each of the 40 rows run 5 rounds of `efcore-bench <operation> --warmup 1 --passes 5`, pinned with `taskset -c <highest CPU>`; record per row the round medians' spread around their median and the median of each round's first timed pass against its last (A12: ±10% and 5%).
3. If drift exceeds 5% anywhere, raise `warmupFloorMs` (and only then the pass sizes of spec §3.1) and repeat; record the final floor.
4. Measure `orm.bykey` and `orm.insert` for postgres with containers unpinned and pinned (`docker update --cpuset-cpus` excluding the client CPU); measure `data.postgres.driver.bykey` through `127.0.0.1:<published port>` and through the container's bridge address (`docker inspect`); record SQL Server's insert spread alone.
5. Record seconds per row and the projected wall time of a full run with both sides (twice the measuring time, plus set-up and floor).

- [ ] **Step 4: Record and stop the servers**

Run: `python3 tools/data/servers.py down --project darkraise-bench --out "$SCRATCH/servers.json"`; then write register row 1's note in the Produces form with `scripts/register set <register> 1 planned --note "<record>"`.
Expected: the note holds every figure; if any spread or drift still misses A12 after step 3, the auto run's ruling ladder decides before Task 5.

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/efcore/Program.cs docs/dforge/registers/2026-11-29-data-benchmark-rows.md
git commit -m "test(bench): record the dev-host data probe"
```

### Task 5: BenchCommand row registry

**Files:**
- Modify: `tests/Darkraise.Benchmarks/BenchCommand.cs` (`RowIds`, the dispatch in `RunRow`)
- Test: `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs`
- Modify: `docs/dforge/registers/2026-11-27-portable-benchmark-harness.md` (row 6)

**Interfaces:**
- Consumes: none
- Produces: the registry that epics 10 onward register runners in (spec §3.9, §3.12)

**Items:** 6
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs`**

- `BenchCommandTests.cs::A_registered_third_row_runs_its_own_runner` (unit): with a registry built for the test holding `png.decode`, `png.encode` and `test.third` whose runner records its call, `run test.third --warmup 0 --passes 1 --options {} <file>` calls that runner and never `PngEncodeRow`; fails today because any non-decode id runs `PngEncodeRow`.
- `BenchCommandTests.cs::Unknown_row_exits_2` (unit, existing behaviour kept): `run nope ...` exits 2, stderr `unknown row nope`, nothing on stdout; `list` prints exactly the registry's ids in order.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800% timeout 900 tools/test.sh --project core BenchCommand`
Expected: FAIL on `A_registered_third_row_runs_its_own_runner`

- [ ] **Step 3: Implement**

1. Replace `RowIds` and the ternary with one ordered registry from id to a runner delegate taking the parsed inputs, options JSON, warmup and passes and returning `RowResult`; `list` and `run` read only it; an internal overload of `Run` takes a registry so tests can inject one.
2. The PNG rows keep their "takes no options" refusal and their output bytes.
3. Set media register row 6 `done` with note `fixed by data epic 9 (docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md §3.9): one row registry`.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800% timeout 900 tools/test.sh --project core Benchmarks`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/BenchCommand.cs tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs docs/dforge/registers/2026-11-27-portable-benchmark-harness.md
git commit -m "fix(bench): dispatch rows through one registry"
```

### Task 6: Row table, selection, plan and preflight

**Files:**
- Modify: `tests/Darkraise.Benchmarks/rows.json`
- Modify: `tools/benchmarks/run.py` (`ROW_KEYS`, `load_table`, `parse`, the selection block, new `--plan` and `--preflight` modes)
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: C5
- Produces: C8, C9 (`--rows`, `--plan`, `--preflight`)

**Items:** 1, 2, 3, 4, 5
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Extend the test `tools/tests/test_bench_run.py::RowTableTests`**

- `RowTableTests::test_real_table_holds_the_png_and_data_rows` (unit, replaces `test_real_table_holds_the_two_png_rows`): the real table holds `png.decode`, `png.encode` and exactly the 40 ids `data.<p>.<op>` of C5, each data row with `operation` = `<op>`, `provider` = `<p>`, `native` `efcore`, `corpus` null, `managed` `pending`, `compare` `exact`, `gated` false, bar 0.5 for `orm.coldstart` and 1.2 otherwise, options exactly spec §3.1's; `servers` equals C8's map and each value is a service of `tools/data/compose.yml`; fails today (no data rows).
- `RowTableTests::test_table_rejects_bad_data_rows` (unit): `load_table` raises `ValueError` for `corpus: null` without `provider`, an unknown `provider`, `managed` other than `"pending"`, and a server provider missing from `servers`.
- `SelectionTests::test_prefix_selection` (unit): `--rows data.postgres.*` selects the ten postgres rows; `--rows png.decode,data.sqlite.orm.*` selects 8; `--rows data.nope.*` and `--rows nope` exit 2 with no report.
- `SelectionTests::test_plan_prints_corpora_and_services` (unit): `--plan --rows data.postgres.*,data.sqlite.*` prints `corpora: ` and `services: postgres-18`; `--plan --rows png.decode` prints `corpora: benchmark.png` and `services: `; `--plan` alone prints `corpora: benchmark.png` and `services: mysql-8.4 postgres-18 sqlserver-2022` (sorted).
- `InstructionSetTests::test_preflight_mode` (unit): with a fake cpuinfo lacking `avx2`, `--preflight` exits 1 printing `host lacks x86-64-v3 CPU flags: avx2`; with all flags it exits 0 printing nothing; it never starts `--managed`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p test_bench_run.py -v`
Expected: FAIL on the new tests

- [ ] **Step 3: Implement**

1. `rows.json` per C8: the `servers` map, `natives.efcore` (`build`: `dotnet publish {source} -c Release -r linux-x64 --disable-build-servers -o {out}.d && ln -sf {out}.d/efcore-bench {out}`, `tools: []`), and the 40 rows in provider order postgres, mysql, sqlserver, sqlite, operations in C5 order.
2. `load_table` validates C8's keys; `ROW_KEYS` is unchanged; `tools_line` adds nothing for `efcore`.
3. Selection accepts ids and `*`-suffixed prefixes, raising `BadArguments` for one matching nothing.
4. `--plan` and `--preflight` per C9; neither needs `--managed` or `--out`.
5. A PNG-only selection's report, summary and ledger are byte-identical in fields to today (A3): the existing `ReportTests`, `SummaryTests` and `LedgerTests` pass unmodified.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS (all tool tests)

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/rows.json tools/benchmarks/run.py tools/tests/test_bench_run.py
git commit -m "feat(bench): declare the data rows and select by prefix"
```

### Task 7: Pending rows

**Files:**
- Modify: `tools/benchmarks/run.py` (the list check, the row loop, `report_row`, `summary_lines`, `ledger`)
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: C8
- Produces: C10's `pending`, C11's pending-listed error

**Items:** 1, 2
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_bench_run.py::PendingTests::test_pending_row_runs_native_only` (unit): a fixture table with one PNG-style row and one pending row whose native is a fake tool, 3 rounds: the fake managed binary is never called with the pending id, the native runs 3 times, and the report row has `managedMs`, `ratio`, `spread` null and `pending: true`; fails today because pending rows are not handled.
- `PendingTests::test_pending_row_listed_is_a_harness_error` (unit): when the fake `list` prints the pending id, the report's errors hold `row <id> is pending but darkraise-bench lists it` and no row runs.
- `PendingTests::test_summary_shows_pending` (unit): the summary line of a pending row holds `pending` and the native median.
- `LedgerTests::test_ledger_null_checks` (unit): `ledger` appends a report whose only null `managedMs`/`ratio`/`spread` are on pending rows, and refuses (file unchanged) one where a non-pending row has `ratio: null`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p test_bench_run.py -v`
Expected: FAIL on the new tests

- [ ] **Step 3: Implement**

1. The list comparison skips pending rows and errors with C11's string when `list` prints one.
2. A pending row runs only `native` every round; statistics give null managed figures and ratio; the report row carries `pending: true` only for data rows (A3).
3. `summary_lines` prints `pending` in the ratio column; `ledger` checks the null rule and adds `pending` per data row.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/run.py tools/tests/test_bench_run.py
git commit -m "feat(bench): run pending rows on the native side only"
```

### Task 8: Data-row runs: connection files, seeding, report and ledger

**Files:**
- Modify: `tools/benchmarks/run.py` (`parse`, `run`, `run_side`, `report_row`, `finish`, `ledger`)
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: C6, C7, C8, C9
- Produces: C10, C11's seed and `--servers` errors

**Items:** 1, 2, 8
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_bench_run.py::DataRunTests::test_connection_files` (unit): given a servers file with `postgres-18`, a postgres row's native receives one input path whose file is mode 0600 and holds C6 with `id` `postgres-18` and `tls` `off`; a sqlite row's file holds `{"provider":"sqlite","path": <a /dev/shm path>}`; fails today because data rows get no input.
- `DataRunTests::test_missing_servers_is_a_harness_error` (unit): a selected postgres row without `--servers` reports `no --servers for server row data.postgres.orm.bykey` and runs nothing.
- `DataRunTests::test_seed_once_per_provider_and_failure_scoped` (unit): selecting two postgres rows and one sqlite row seeds each provider once before its first row; when the fake seed for postgres exits 1, both postgres rows fail with `seed failed for postgres` and its stderr kept, and the sqlite row still runs (A13).
- `DataRunTests::test_data_report_fields` (unit): a data row's report holds `allocBytesPerOp` `{"managed": null, "native": <the fake's value>}`, `toolchain.natives.efcore` `{"runtime", "versions"}` from the fake output, and `host.servers` `[{"id","version": <seed's serverVersion>,"address":"127.0.0.1:<port>","cpuset": null}]`; the ledger line carries `servers` and per row `pending` and `allocBytesPerOp`.
- `DataRunTests::test_report_written_after_each_row` (unit): with two rows where the fake second native sleeps past `--timeout`, the report file exists with the first row complete after the first row finishes.
- `ReportTests::test_png_only_report_unchanged` (unit): a PNG-only fixture run's report, summary and ledger line hold exactly today's key sets (no `servers`, `allocBytesPerOp`, `pending`, `versions`) (A3).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p test_bench_run.py -v`
Expected: FAIL on the new tests

- [ ] **Step 3: Implement**

1. `--servers` per C9; for each provider of the selection write C6 into the run's temporary directory with `os.open(..., 0o600)`, mapping provider → service id through C8's `servers`; SQLite path `/dev/shm/darkraise-bench-<pid>.db`.
2. Before a provider's first row run `<efcore> seed <connection.json>` (timeout `--timeout`); failure marks that provider's rows failed with C11's message and the kept stderr tail.
3. Data rows pass the connection file as their single input; `allocBytesPerOp` medians per side; `versions` and `runtime` from the native's output into `toolchain.natives.efcore`; `host.servers` from the servers file and the seed's `serverVersion`.
4. `finish`'s report write also runs after each row; ledger fields per C10, only when a data row is selected.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/run.py tools/tests/test_bench_run.py
git commit -m "feat(bench): run data rows against announced servers"
```

### Task 9: Cold-start launches

**Files:**
- Modify: `tools/benchmarks/run.py` (`run_side` and the `passesMs` validation)
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: C7 (`first-row`)
- Produces: cold-start `passesMs` filled by `run.py`

**Items:** 1
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_bench_run.py::ColdStartTests::test_launch_timing` (unit): a fake child that sleeps 50 ms, prints `first-row`, sleeps 300 ms, then prints valid JSON with empty `passesMs`: with `--warmup 1 --passes 3` the child is launched 4 times with `--warmup 0 --passes 1`, the row's `passesMs` holds 3 values each between 50 and 250 ms, and `allocBytesPerOp.native` is null; fails today because the child's own `passesMs` is required.
- `ColdStartTests::test_launch_failures` (unit): a child printing `hello` first, one exiting 3 after `first-row`, and one that never prints within `--timeout 1` each fail the row with its stderr kept; the hung child's process group is gone after the run.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p test_bench_run.py -v`
Expected: FAIL on the new tests

- [ ] **Step 3: Implement**

1. For `orm.coldstart` rows `run.py` launches the child itself under `taskset`, in a new session, `--warmup 0 --passes 1`, times from before `Popen` to reading `first-row` with a deadline, kills the group on timeout, then reads the JSON; warm-up launches untimed.
2. The `passesMs` length check requires an empty list from a cold-start child; `run.py` sets the row's passes to its launch times.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/run.py tools/tests/test_bench_run.py
git commit -m "feat(bench): time cold starts from launch to first row"
```

### Task 10: Container pinning and network path

**Files:**
- Modify: `tools/benchmarks/run.py` (`--compose-project`, pinning before the first data row, the connection address)
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: Task 4's probe record, C9, C10
- Produces: C9's `--compose-project`, `host.servers[].cpuset` and `address`

**Items:** 8
**Depends on:** Task 4, Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

When Task 4 recorded `pinning not needed` and `bridge not needed`, Step 1 to Step 4 are replaced by: register row 8's note gains `pinning and bridge address not built: probe <figures>`, and Task 12's README states the path includes Docker's userland proxy. Otherwise:

- `tools/tests/test_bench_run.py::PinningTests::test_pins_and_reads_back` (unit): with a fake `docker` on `PATH` listing two containers for label `com.docker.compose.project=p`, an affinity mask `0-3` and `pinnedCpu` 3, `--compose-project p` calls `docker update --cpuset-cpus 0-2` for both and records the `CpusetCpus` that `docker inspect` returns in `host.servers[].cpuset`; fails today because the flag does not exist.
- `PinningTests::test_pinning_failures` (unit): a non-zero `docker update`, an inspected value differing from `0-2`, and a one-CPU mask each stop the run with a harness error carrying docker's stderr and no row runs.
- `PinningTests::test_bridge_address` (unit, only if Task 4 recorded `bridge needed`): the connection file holds the container's inspected bridge IP and container port, and `host.servers[].address` matches.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p test_bench_run.py -v`
Expected: FAIL on the new tests

- [ ] **Step 3: Implement**

1. `--compose-project` per C9 and spec §3.8: select containers by the label, update, read back, refuse per the failure rules; nothing restored.
2. Bridge address only when the probe asked for it.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/run.py tools/tests/test_bench_run.py docs/dforge/registers/2026-11-29-data-benchmark-rows.md
git commit -m "feat(bench): pin database containers off the bench CPU"
```

### Task 11: Bench job

**Files:**
- Modify: `.github/workflows/ci.yml` (inputs, concurrency group, the `bench` job)
- Test: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: C9 (`--plan`, `--preflight`, `--rows`, `--servers`, `--compose-project` if built), Task 4's projection
- Produces: the `bench_rows` dispatch input Task 13 uses

**Items:** 7, 8
**Depends on:** Task 6, Task 8, Task 10
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py`**

- `test_workflows.py::BenchJobTests::test_bench_rows_input` (unit): `ci.yml` declares input `bench_rows` (string, default `''`), the concurrency group contains `inputs.bench_rows`, and no `run:` line of the bench job contains `${{ inputs.bench_rows }}`; a step reads it through `env:` and checks it against `^[a-z0-9.*,-]*$`; fails today (no input).
- `BenchJobTests::test_bench_step_order` (unit): the bench job's steps run, in order, checkout, a step running `run.py --preflight`, a step running `run.py --plan`, the LFS step (its `include` built from the plan's corpora, skipped when empty), .NET set-up, publish, `servers.py up` (with `--out "$RUNNER_TEMP/servers.json"`, the plan's services, no `--project`, guarded by a non-empty plan), Benchmark (passing `--rows` and `--servers`), upload, `servers.py down` with the same `--out` under `if: always()`, build-server shutdown.
- `BenchJobTests::test_timeout` (unit): `timeout-minutes` equals 45, or Task 4's projection when it is larger.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p test_workflows.py -v`
Expected: FAIL on the new tests

- [ ] **Step 3: Implement**

1. Add the input, the concurrency term and the steps of spec §3.10 in that order; pass `--compose-project "$COMPOSE_PROJECT_NAME"` and fail when it is unset only if Task 10 built pinning.
2. Set `timeout-minutes` from Task 4's projection when it exceeds 45 (decision 15).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/ci.yml tools/tests/test_workflows.py
git commit -m "ci(bench): run data rows against database servers"
```

### Task 12: Documentation and registers

**Files:**
- Modify: `tests/Darkraise.Benchmarks/README.md` (a `## Data rows` section)
- Modify: `CLAUDE.md` (the CI section's `bench=true` sentence)

**Interfaces:**
- Consumes: Tasks 3 to 11's behaviour
- Produces: none

**Items:** 6, 8
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: No new test, because the README and `CLAUDE.md` are prose no script reads (A17 is a demo)**

- [ ] **Step 2: Write the README section**

Cover, from spec §3: the connection file and TLS off; the two tables and the store-type table; the row checksum's encoding and the dataset check; cold-start timing with a warm page cache; the warm-up floor; pending rows; `bench_rows` with examples; the network path (userland proxy, or the bridge address if built); the reference build settings; that `MySql.Data` is not a porting source; and the two steps a driver epic takes (spec §3.12).

- [ ] **Step 3: Update `CLAUDE.md`**

Extend the CI section's `bench=true` sentence: `bench_rows=<ids or prefixes>` selects rows, and a selection with data rows starts the database servers in the bench job.

- [ ] **Step 4: Verify**

Run: `timeout 900 tools/test.sh --project core --exclude-trait Category=Corpus && timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/README.md CLAUDE.md
git commit -m "docs(bench): document the data benchmark rows"
```

### Task 13: End-of-epic dispatch and baseline

**Files:**
- Modify: `tests/Darkraise.Benchmarks/results.jsonl`

**Interfaces:**
- Consumes: Task 11's `bench_rows`
- Produces: the data baseline ledger line

**Items:** 1, 2
**Depends on:** Task 12
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: No new test, because this task runs the CI the earlier tasks built; A12 and A16 are its demos**

- [ ] **Step 2: Push and wait for the push run**

Run: `ALLOW_PUSH=1 git push -u origin feat/data-benchmark-rows && tools/ci-wait.sh --event push`
Expected: every job of the push run green.

- [ ] **Step 3: Dispatch the data rows**

Run: `gh workflow run ci.yml --ref feat/data-benchmark-rows -f bench=true -f bench_rows='data.*'`, then `tools/ci-wait.sh --event workflow_dispatch`; on the host-without-AVX2 harness error, dispatch again (decision 10). Download with `gh run download <run id> -n bench-report -D "$SCRATCH/bench"`.
Expected: all 40 data rows green and pending, each with a reference median, `allocBytesPerOp` and `versions`; every steady-state row's round medians within ±10% of their median and drift within 5% (A12).

- [ ] **Step 4: Record the baseline**

Run: `python3 tools/benchmarks/run.py ledger "$SCRATCH/bench/bench-report.json" tests/Darkraise.Benchmarks/results.jsonl`
Expected: one line appended. If Step 3 missed A12 (decision 13): append nothing, do not merge, and stop the run for the owner with the spreads and the options (longer passes, another host, a wider band).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/results.jsonl
git commit -m "test(bench): record the data reference baseline"
```
