# Panel round 1 — reviewer judge-fable (requirements, design, feasibility, verification, risk)

Probe code: /var/tmp/claude/claude-0/s/361052105951/scratchpad/probe and /fx (.NET 10.0.404, Python sqlite3 3.46.1), not kept.

F1 [High] [risk] D1, D2: the engine takes the lock bytes once at open and never checks them again, while on Linux any open of the file in the process drops them, even a refused one — a backup `File.Copy` or a second engine through a hard link leaves the engine unlocked for the rest of the process's life with a cache it never revalidates, so a second app instance or a native tool can then write the same file and both corrupt it; native SQLite limits this exposure to one transaction. Probe with the owner opened `FileShare.None`: "second open via hard link (FileShare.None): IOException", "File.Copy of the database: IOException", then "native write after those attempts: written". Re-taking the locks is a usable check on Linux: "re-lock while held: succeeded", and after a copy with a native reader in, "re-lock with a native reader: IOException". The plan has no re-take at each write transaction and checkpoint, no change-counter comparison, and no A4 test for a dropped lock.

F2 [High] [risk] D9, phase 6, A3: the fault model is crash-only; no test injects a failed write, a failed sync, a failed truncate (disk full, EIO) or a cancelled token in the middle of a commit, a spill, a checkpoint or a recovery — the shared engine keeps serving every connection after such a failure, and a wrong error path (cached pages kept, journal finalised) corrupts the file without any crash.

F3 [High] [verification] D9, decision 4, phase 6: the seam is one file with "read, write, truncate, size, sync, lock", and `FaultFile` "records each write and sync". Nothing models opening a sibling journal or WAL, an existence check, a delete, an unsynced truncate, or one write order across the database and its journal. The commit point of `DELETE` mode is the delete and of `TRUNCATE` the truncate, and decision 4 rests on a lost directory entry, so the matrix cannot fail for the hazards the plan itself names. The fuzz target's "optionally a WAL image" and phase 6's "written with its journal or WAL" need the same missing directory seam.

F4 [High] [verification] D8, A5, gate 7: the one fuzz target "opens the image read-only from memory", so hot-journal playback and the write path never see fuzzed bytes, and A5's list has no malformed journal or WAL case — spec R4 says "Each parser has a fuzz target" and gate 7 asks for "the registered fuzz target that reaches it". Unfuzzed parsers: journal header, record count, page numbers, sector size, initial size; on the write path, the freeblock list, balancing, freelist allocation and overflow freeing.

F5 [Medium] [design] D4: "a hot journal rolled back on open" omits SQLite's super-journal rule: a journal that names a super-journal which no longer exists is not hot, because that transaction committed. Rolling it back undoes a committed multi-database transaction on a file a native tool left (atomiccommit.html, "Hot Rollback Journals", quoted from memory). The zero-length and zeroed-header cases are also unstated.

F6 [Medium] [design] D4, D6, D8: a cache spill writes uncommitted pages to the database file, D6 lets readers run beside the writer, and D8 bounds the cache — unless a spill waits for the in-memory exclusive state, in-process readers read uncommitted pages; if it does wait, the bound cannot hold while a reader is active. The plan states neither rule and no test puts a reader beside a spilling writer.

F7 [Medium] [design] Interfaces and Out of scope: savepoints and statement rollback are neither in scope nor out of scope. In SQLite they are a pager feature (sub-journal, WAL undo). The module takes a savepoint per save (README line 696), so phases 5 and 6 must reopen the pager after its crash evidence was gathered.

F8 [Medium] [design] D1, D7, options "read-only": read-only opens are underspecified: on Linux a read-only handle takes shared locks, so native readers are not locked out and an open beside a native read transaction does not fail, contrary to A4 (probe: "native read : rows 1", "native write: ERROR database is locked", "read-only handle : locks taken, no conflict"); "the BCL cannot take a shared byte-range lock" is true on Windows only; a read-only open of a file with a hot journal has no stated behaviour; an auto-vacuum file that "opens read-only" has no rule for whether recovery and the close checkpoint may still write.

F9 [Medium] [verification] phase 6, A3: native recovery sees only "every crash image of the smallest workload of each mode" — multi-header journals from a cache spill and crashes during a checkpoint are judged only by the engine's own integrity check, which shares its reader with the engine. A seeded sample of every workload's images would close it.

F10 [Medium] [verification] phase 2 integrity check: "cell order, key ranges between parents and children" on an index tree needs each column's collation and sort order, which live in the schema's SQL text that the plan puts out of scope — the check either reports valid native files with `NOCASE` or `DESC` indexes as broken, or skips index order, and it is A3's only judge for most images. Pointer-map pages of the auto-vacuum fixture and the lock-byte page also need a stated rule under "page used once".

F11 [Medium] [verification] D7: "the lock-byte page … never used" has no test; no fixture or workload reaches 1 GiB. SQLite tests this by moving the pending byte; the plan has no such test option.

F12 [Medium] [feasibility] phase 7, A6: the push run's `data-aot` legs build one provider each (`portable-tests.yml` line 678 `-p:DataDrivers=${{ matrix.provider }}`), and the plan does not say under which `DataDrivers` value the engine checks compile — unconditional, every single-driver build carries the SQLite engine, which R1 forbids and the selection check would miss (`tools/data/map_check.py` `MATCHERS` holds no `Sqlite` row); conditional, no AOT leg runs them (`Darkraise.Data.Testing.csproj` line 14 default "postgres,mysql,sqlserver").

F13 [Medium] [verification] Gates, phase 6: the full fault matrix is plain tests under `Darkraise.Tests.Data`, so it also runs in push shard 3 (`portable-tests.yml` line 115, `--timeout 600s`, `timeout-minutes: 11`) and in the Debug data gate, with no trait and no size estimate.

F14 [Medium] [verification] D11, A2-A4: reference tests "skip without it" — a failed fetch or an unset variable turns the `sqlite-reference` job green with every test skipped. No rule that a set variable with a missing tool fails, as `DARKRAISE_DATA_SERVERS` does, and no floor of tests that ran.

F15 [Medium] [feasibility] D11, A1: "`--check` regenerates and compares" cannot be a byte comparison — WAL salts and the journal nonce are random, and the header carries the generating SQLite's version (probe: WAL and journal bytes DIFFERENT across two runs; header version 3046001). The plan does not say what is compared or where the check runs.

F16 [Medium] [design] D10: every cursor step is a `ValueTask`, a cache miss goes through `RandomAccess.ReadAsync`, a sync is a blocking call, and the plan measures no speed — the 1.2x bar is first measured in programme phase 6, two epics after the interfaces are fixed; spec §10 "Each driver epic measures early and brings a miss to the owner".

F17 [Medium] [design] D4, D5: no synchronous level is stated — whether a returned commit survives power loss is undefined, although A3 assumes it. `TRUNCATE` needs a sync after the truncate or the journal can come back and roll the last commit back (native SQLite syncs there under FULL), and WAL needs a sync per commit.

F18 [Medium] [feasibility] phases 2, 3, 5 and A1: phase 2 delivers the uncheckpointed-WAL and hot-journal fixtures, their `Reading` tests and a fuzz target taking a WAL image, but the code that reads them is built in phases 3 and 5 — phase 2's check cannot pass for those two fixtures.

F19 [Low] [feasibility] phase 1: after phase 1 the namespace `Darkraise.Data.Drivers.Sqlite` exists with no `fuzz.data-sqlite-` asset, which `DriverFuzzGuardTests.Every_driver_namespace_has_a_fuzz_target` convicts until phase 2 registers it; phase 1's check does not run that guard.

F20 [Low] [verification] Gates: gate 13 applies because phase 7 changes `ci.yml`, and it is not listed; the Release gate command names no build step and no memory cap.

F21 [Low] [requirements] D8 `DatabaseFileException`: the architecture spec §3.8 already gives malformed file bytes to `DatabaseProtocolException` ("bytes from a server or a file are malformed or exceed a cap"); the plan adds a public type against it without a spec note or an owner decision.

F22 [Low] [risk] D3, decision 2: on macOS the engine cannot test the reserved lock, so it will treat a live native writer's journal as hot and roll it back; "without protection against native SQLite" understates that the engine actively damages the other process's transaction.

F23 [Low] [feasibility] D11, phases 2 and 5: sqlite.org publishes SHA3-256, not SHA-256 (its download page lists `2026/sqlite-tools-linux-x64-3550000.zip` and `sqlite-tools-win-x64-3550000.zip`); opening the hot-journal or WAL fixture in place rolls it back or checkpoints it, changing a committed asset.

Not checked: Windows and macOS lock behaviour; B-tree balancing and WAL checksum details; whether the official linux-x64 sqlite3 runs on the dev host and ubuntu-24.04; session sizing; `tools.tests.test_workflows` assertions; NFS/SMB; real sync calls.
