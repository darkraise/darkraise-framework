# Verification: Data findings sweep

**Plan:** `docs/dforge/plans/2026-12-17-data-findings-sweep.md` · **Source head:** `447b4e0fb` on `feat/data-findings-sweep`, pushed; the commits after it change one test, documents and the fuzz store, and are local · **Date:** 2026-12-17

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | Timing-dependent tests and test memory | done and checked | A1, A2: four runs of `tools/data/load_run.sh` at one and at half a CPU, 4,439 and 947 tests each, none failed, peaks of 0.79 to 1.31 GB against 2 GB. One data tool test, outside these rows, timed out once on CI (see CI) |
| 2 | Credentials left in buffers | done and checked | A8: `LoginTests` and `AuthenticationTests` of the three drivers |
| 3 | Defects | done and checked, one Medium open | A3 to A7 and A9 pass on every provider, JIT and native. Open: F1, an edit taken back after a refused save is saved anyway; it is on `master` too and has its own plan, `2026-12-17-data-refused-detection.md` |
| 4 | Test and tool gaps | gap | A11: the SQL Server pool test's message list, the two `ToString()` searches, `ResetProbe`'s 1205 and the key file without a length were never seen to fail; the Log gives the reason for each. Closing it: a break for each, where one exists |
| 5 | Every carried row is fixed, or closed with its evidence | done and checked | A10: `2026-12-17-data-findings-sweep.rows.md`, read by the reviewers; its last open row, the test count in `CLAUDE.md`, is set from the push run |

A3: 30 of its 86 cases already passed before the fix, so they are guards; the other 56 failed first.

## CI

- **Push run 50104214717: red, every data job green.** `data-jit` and `data-aot` pass on PostgreSQL 14 and 18, MySQL 8.4 and 9.7 and SQL Server 2022 and 2025, and `data-agree`, `data-selection`, `data-sample` and `aot-app` pass.
  - One failure is this branch's: imaging's `a25` did not know the data targets' seeds line in `ci.yml`. Fixed in `afe2c8ed8`; the test passes on the dev host and has not run on CI since.
  - Failed once: `test_an_interrupted_up_stops_what_it_started` waited 10 s in vain for `servers.py up` to end after a SIGINT. It passed in the Windows dispatch's `tools` job and in 45 repeats under three CPU quotas. The branch changes neither file. Cause unknown.
  - Failed once, not data: the Git test `a37` on the trace line; it passed in the Windows dispatch's run of the job.
  - Every other failure is in `master`'s run 50065195328 by the same name: three tool tests, `EncoderTableTests` (4 rows), A12, `ModuleGuardTests`, fuzz harness `a4`, A28, A26, `GltfConformanceTests`, the native-reference baseline, and 28 Audio, Assets and Models tests of the native framework host.
- **Windows dispatch 50104239862:** `Data tests` and `Data tests (NativeAOT)` 979 each, none failed; `Data runs agree`, `Data sample (win-x64)` and `Installed server unchanged` pass. `Core tests` and `Win32UI tests` are red with 22 failures, none of them a data test, `a25` among them. Its Linux jobs fail as in the push run, and on another Git test once, `The_300_lane_fixture_retains_at_most_128_bytes_per_row`.
- **Nightly 50104391871:** all eleven data campaigns ran 61 minutes with no finding and are in the ledger. `corpus` is red with nine failures, `a25` and eight that fail in the push run or beside it (fuzz harness `a4` in both forms). The native legs are red on the Audio, Assets and Models tests, and win-x64 also on `RestClientHandlerTests.A_default_client_still_talks_http`; macOS was cancelled. None is a data test. No campaign failed; four `games-` campaigns were still running at 20:03 UTC.
- **Scenes dispatch 50104492406:** green.

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| Data tests, four servers, Release | `Darkraise.Tests.dll`, `Darkraise.Tests.Data` without Timing | pass at `b7ccbc6ac`, 4,802, 12 skipped | about 5.5 min |
| Data acceptance tests | `Darkraise.Acceptance.Tests.dll`, `Darkraise.Tests.Data` | pass at `b7ccbc6ac`, 947, 3 skipped | about 2 min |
| 1, 2, 3, 12 | `docs/dforge/gates.md` | pass | under 10 s |
| 4 Fuzz floor | `fuzz_floor.py` | **fail**: all 11 `data-` targets meet it; 19 of 46 targets do not, all of other programmes. This branch changes none of their sources, so their lines are void on `master` too. Their 61-minute campaigns passed in the nightly 50104391871 at this source head and are not taken | about 2 min |
| Fuzz replay over the new corpora | `--filter FullyQualifiedName~FuzzReplay` | pass, 22,754 | 65 s |
| 5, 15, 16 | push run | fail: `a25`, fixed since, and the interrupted `up` once; the rest known on `master` | - |
| 6, 10 | nightly `corpus` and `aot` | fail, no data test; `a25` fixed since | - |
| 7, 8, 9 | by review | pass | - |
| 11 | `start_gate.py` | not applicable | - |
| 13 | scenes dispatch | pass | - |
| 14 | `sweep_green.py` | pass through `master`'s nightly 50011098053 of 2026-12-17 08:32 UTC, which holds 36 hours | - |

## Review

Two judge-fable reviewers and judge-opus, then the judge on each fix commit. At `b7ccbc6ac`: nothing of Medium or above that this branch introduced. The Log names each finding and its fix; every fix had its test fail first. Refuted: that deleting a settled dependent when its Added principal is detached under `Cascade` is wrong; EF Core does the same.

**Low, listed and not fixed:**

- `Relationships.cs:875` accepts any non-transient server error as the duplicate key.
- `data-mysql-driver.acceptance.cs:1198`, `a18`: three sessions must be counted before a 5 s idle timeout; D6 asks 20 s.
- `load_run.sh:71` prints an unreadable memory peak as 0 MB; `:62` the quota covers the test process and not the servers, which the header does not say.
- `DeleteBehaviorTests.cs:142` has no settled dependent under `Cascade`.
- `Cancellation.cs:422` (MySQL, older): after a kill that failed on the client side the batch's later waits have no bound.
- Neither the README nor the porting guide says that dependents follow an `Added` principal's changed key, as in EF Core.
- The Log's line "Lows of these commits": the cost of `FindJoinRow` and `TakeKeys`, the recursion of `Vacates`, a dependent that keeps a refused key by value, and earlier removals left out of the snapshots when a setter throws. The last one is fixed by the refused-detection plan (its row 2k).

## Not in scope, noticed

- Gate 4 is red on `master` for 19 imaging, asset and audio targets; `run.py take` on this nightly's artifacts would close it.
- `master`'s CI is red on the jobs named above. The merge would not change that.
- A severed dependent does not come back when the application puts it back, unlike in EF Core (decision 2 of the refused-detection plan).
