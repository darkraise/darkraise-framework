# Verification: SQLite storage engine

**Plan:** `docs/dforge/work/2026-12-19-1346-data-sqlite-storage/plan.md` · **Branch:** `feat/data-sqlite-storage` · **Head:** `22ff3f6a8`; then `master` `9157dfb4a` (imaging metadata) merged in at `3befd3c55` · **Date:** 2026-12-22

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | A managed SQLite storage engine that reads and writes format-3 files with atomic commit; the reference `sqlite3` passes what it writes; a crash at any write leaves a valid database (R37) | done and checked, but for A5's campaigns | A1-A7 below |

| Line | Result | Evidence |
|---|---|---|
| A1 fixtures, recovery, super-journals, auto-vacuum | done and checked | `Sqlite.Reading`, `.Pager.JournalFixtureTests`, `.Wal.LogRecoveryTests`; `fixtures.py --check` exits 0 |
| A2 files the engine writes, against `sqlite3` 3.55.0 | done and checked | `Category=SqliteReference` in the push run's `sqlite-reference` job (261 run, 0 failed, 1 Windows-only skip) and in the Windows dispatch's `SQLite engine tests` (644 run, 0 failed, 6 skipped); the lock-byte page past 1 GiB in all four journal modes |
| A3 a crash or an error at every operation | done and checked | `Category=SqliteFaults`, 236 cases, locally on the last source change and in `sqlite-reference`; the exemptions are decision 4's directory-loss window, listed in each test's output |
| A4 locks, busy opens, read-only opens, one engine per path, concurrency | done and checked | `.Storage`, `.Pager`, `.Wal` on Linux and Windows; the wording about `File.Copy` on Linux corrected on the owner's word (2026-12-22) |
| A5 malformed input, and the two fuzz targets' campaigns | not verified: the two 61-minute campaigns had not finished when the branch was merged | `Sqlite.Malformed` passes, and every seed and repro of both targets; the campaigns run in nightly 50985884207, whose ledger lines are taken afterwards |
| A6 the native app with SQLite alone, the other builds free of it | done and checked | push run: `data-aot (sqlite)`, `data-agree`, `data-selection` |
| A7 README and origin headers | done and checked | `src/Darkraise/Data/README.md` §SQLite storage engine, read against D1-D9; `PortedFileHeaderTests`, `OriginHeaderTests` |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| Engine tests, Release, with the reference tool | the plan's filter in three processes | pass: 878 run, 0 failed, 1 Windows-only skip | 60 s |
| Guard, behaviour, porting, header and fuzz registry tests | `Darkraise.Tests.dll --filter …` | pass, 2 skipped without a server | 20 s |
| D14, alone, three runs | `--filter-class …Speed.SpeedTests` | pass: scan 1.09× to 1.13×, inserts 1.35× to 1.39× (bar 1.5×) | 30 s |
| 1, 2, 3, 12, 14 | `docs/dforge/gates.md` | pass | under 10 s |
| 4 Fuzz floor | nightly's campaigns, `fuzz_floor.py` | open: a sweep gate, not a merge gate; its campaigns run in nightly 50985884207 | |
| 5, 15, 16 | push run 50985885149 at `22ff3f6a8` | pass, green in every job | 30 min |
| 7 Untrusted input | by review | holds: the reviewer's table (`evidence/verify-findings.md`, part 5) names each check; its four open clauses are closed (P5-F1, P5-F4, P5-F8, P5-F12), the last two after the judge's round | - |
| 8 | - | not applicable: no public type | - |
| 9 Data review | by review | holds: no network, credential or SQL text; fixed messages; origin headers completed (P4-F7) | - |
| 11 Start gate | `start_gate.py` | not applicable: it lists only the data programme's own files, as for every data epic | - |
| 13 Scene budgets | `scene_budgets.py`, run 50973426965 at `6e921c039` | pass: within (only `portable-tests.yml` and `CLAUDE.md` changed since) | 12 min |
| Windows and macOS | dispatch 50973318388 at `6e921c039` | every SQLite and data step passes on Windows, every engine test on macOS; red for reasons outside the engine, below | 70 min |
| Nightly on the branch | run 50985884207 | running; 13 legs green and none red at 14:22 on 2026-12-22 | |
| 6, 10 | - | sweep gates, in the nightly | - |

Red in the dispatch, none in the engine: `MySql.ReaderTests.Reading_rows_allocates_nothing_per_row(text: True)` on Windows (passed on the same driver code in this morning's dispatch 50956674985 and in the push run); `WebPCodecAcceptanceTests.A24_FuzzTargetRuns` on macOS (2,123 ms against a limit of 2,000); `data-selection` cancelled at its 12 minutes, because this branch gave it a fifth native publish: its bound is 15 minutes now (`442407701`).

## UI

No acceptance line is marked `UI`.

## Review

Six judge-fable reviewers read 80a190bee; judge-opus confirmed 58 of 59 findings and added one: 5 High, 17 Medium, 32 Low after merging, P3-F5 refuted (`evidence/verify-findings.md`, `evidence/verify-rulings.md`). Every High and Medium is fixed but P1-F4, the plan's wording, which the owner settled, and P5-F5, the campaigns. The judge's confirmation found five more, the worst a torn database after a crash in `PERSIST` mode behind another process's cold journal; all five are fixed (`evidence/verify-confirmation.md`). Those last fixes and the two for gate 7 were not reviewed again: they rest on the judge's reproductions run again, the full fault matrix, eleven mutants caught and five probes reached.

**Low, listed and not fixed (25):**

- Engine: P1-F7 `DatabaseStorage.cs:56` a failed path lookup leaves as a raw `IOException`; P1-F8 `SqliteEngineOptions.cs:49` `BusyTimeout` is not validated (infinite means "fail at once"); P1-F9 `OsFileSystem.cs:27` paths compare without case on every Windows and macOS volume; P1-F10 `SqliteFileSystem.cs:35` a read-only file on Windows is retried for 1.4 s before the read-only open; P1-F11 (with P2-F4) `WriteTransaction.cs:188` a cancelled commit keeps readers out until its transaction ends; P1-F12 `StorageErrors.cs:27` a wait inside the process names another process; P2-F5 `DatabaseHeader.cs:77` a file with write version 3 is written; P5-F6 `IntegrityReport.cs:10` `IsSound` ignores unchecked indexes; P5-F7 `IntegrityCheck.cs:196` a duplicate of the lowest rowid passes; P5-F16 `PageWriter.cs:86` a full database is reported as malformed.
- Tests: P1-F14 `DatabaseStorageTests.cs:55`; P3-F2 `MalformedLogTests.cs:157`; P3-F3 `ReferenceLogTests.cs:107`; P3-F4 `LogRecoveryTests.cs`; P4-F6 no reserved-bytes file on the write path; P5-F10 `SpeedTests.cs:76`; P5-F11 `MalformedJournalTests.cs:68`; P5-F13 `SqliteJournalTarget.cs` random salts in sealed logs; P5-F14 `RecordComparer` edge values; P6-F6 `FaultRecording.cs:195`; P6-F7 `FaultWorkload.cs:190`.
- CI, tools and documents: P6-F1 `publish.yml:91` runs the full fault matrix on Windows, where it has never run; P6-F4 `README.md` the journal's permissions sentence is true off Windows only; P6-F8 `.gitattributes:37` leaves journal and log fixtures to git's guess; P6-F10 `sqlite_reference.py:98` an installed tool is not hashed again.

## Not in scope, noticed

- The push run's `tools` job took 713, 604 and 700 s of its 720 s bound in the branch's last three push runs: `master`'s own tests fill it, and a slower runner will cancel it.
- A read-only engine beside a native writer reads that writer's uncommitted frames again at every read; it cannot cut a log it does not own.

## Next

1. **Recommended:** Take the two campaigns when nightly 50985884207 has ended, then close the plan — A5 is the only line left open · `Continue docs/dforge/work/2026-12-19-1346-data-sqlite-storage/handoff.md`
2. Finish the plan of the SQL front end — phase 5 of the data programme; its reading is done · `Continue docs/dforge/work/2026-12-22-1407-data-sqlite-sql/plan.md`
