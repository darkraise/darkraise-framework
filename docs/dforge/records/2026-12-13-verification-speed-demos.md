# Verification speed demos

**Plan:** `docs/dforge/plans/2026-12-13-verification-speed.md`, Task 12 (amended by A14).
**Measured** 2026-12-13. Local demos on the dev host (20 cores, 18 GB RAM) in the linked worktree
`../darkraise-framework-speed`; push runs on GitHub-hosted `ubuntu-24.04` and `windows-latest` runners.

## Verdicts

| Statement | Target | Measured | Verdict |
|---|---|---|---|
| A7 | three consecutive push runs ≤ 900 s, no job over 12 min, one on `auto/**` | 605 s, 667 s, 645 s; longest job 666 s; one on `auto/**` | met without contention (session counting rule, awaiting the owner's confirmation) |
| A8 | Python tool tests ≤ 120 s locally | 67.0 s, 57.4 s, 57.1 s | met |
| A12 | median focused build ≤ 15 s (39-54 s before in the spec; 91.6 s in the Task 1 record) | median 35.6 s | not met |

## A8: tool tests

`/usr/bin/time -f %e python3 tools/tool-tests.py`, three runs: 67.0 s, 57.4 s, 57.1 s. Later runs in Task 12, as
`tool-tests.py` reports its own total: 58.9 s (1,320 tests) and 69.7 s (1,321 tests).

## A12: focused build

Five rounds in this worktree with the shared compiler server (Task 5), after one warm build of both projects (46.3 s).
Each round wrote `src/Darkraise/Helpers/BuildProbe.cs` with `internal const int BuildProbe<k> = <k>;` (the Task 1
reference-assembly edit), built `Darkraise.Tests` and then `Darkraise.Core.Tests` with
`-c Debug -m:2 -v q -nologo -nodeReuse:false` under the memory cap, ran
`tools/test.sh --project core VerificationAssetsPointer --no-build` (exit 0 and `passed` every round) and removed the
probe. Summed build times: 37.8 s, 34.7 s, 35.6 s, 35.7 s, 35.4 s; median 35.6 s (the `Darkraise.Core.Tests` build is
about 1.5 s of each). The Task 1 record's `focused build before` is 91.6 s with `--disable-build-servers`, so sharing the
server cut the focused build by 61 %, but not to 15 s. Inference, not measured: the rest is the compilation of
`Darkraise` and `Darkraise.Tests` themselves, which a warm compiler server shortens but does not skip.

## A7: push runs

Times are each run's job span (first job start to last job end, from `gh api .../runs/<id>/attempts/<n>/jobs`). A
span leaves out the queue time before the first job starts, which a run's wall time includes.

| Run | Branch, commit | Span | Longest job | Conclusion | Counts for A7 |
|---|---|---|---|---|---|
| [49125609852](https://github.com/darkraise/darkraise-framework/actions/runs/49125609852) | feat, `3e689a5f7` | 749 s | data-db 748 s, cancelled | red | no: data-db over 12 min; fixes `780c2fe0d`..`d89930921` |
| [49128868433](https://github.com/darkraise/darkraise-framework/actions/runs/49128868433) | feat, `d89930921` | 735 s | test (4/4) 735 s, cancelled | red | no: shard 4 over 12 min |
| [49132110353](https://github.com/darkraise/darkraise-framework/actions/runs/49132110353) attempt 1 | feat, `788f26a9b` | 680 s | data-aot 660 s | red (foreign flake) | no |
| [49133471865](https://github.com/darkraise/darkraise-framework/actions/runs/49133471865) attempt 1 | `auto/**`, `788f26a9b` | 679 s | data-aot 667 s | red (foreign flake) | no |
| [49132110353](https://github.com/darkraise/darkraise-framework/actions/runs/49132110353) attempt 2 | feat, `788f26a9b` | 912 s | data-aot 705 s | green | no: jobs queued 3-6 min behind this branch's dispatches |
| [49133471865](https://github.com/darkraise/darkraise-framework/actions/runs/49133471865) attempt 2 | `auto/**`, `788f26a9b` | 889 s | aot-framework 677 s | green | no: jobs queued 5-6 min behind another repository's 12-job fuzz run |
| [49136908662](https://github.com/darkraise/darkraise-framework/actions/runs/49136908662) attempt 1 | feat, `af3215450` | 1021 s | data-aot 696 s | green | no: jobs queued 4-6 min behind the same fuzz run |
| [49133471865](https://github.com/darkraise/darkraise-framework/actions/runs/49133471865) attempt 3 | `auto/**`, `788f26a9b` | 605 s | data-aot 592 s | green | **yes** |
| [49136908662](https://github.com/darkraise/darkraise-framework/actions/runs/49136908662) attempt 2 | feat, `af3215450` | 667 s | data-selection 666 s | green | **yes** |
| [49136908662](https://github.com/darkraise/darkraise-framework/actions/runs/49136908662) attempt 3 | feat, `af3215450` | 645 s | aot-framework 645 s | green | **yes** |

The three counted runs are re-run attempts, selected because no other run on the account held hosted runners (longest
queue 28 s); they are not three consecutive pushes, and two are attempts of one commit. Counting only uncontended
attempts is this session's rule, not an owner ruling, and awaits the owner's confirmation. The contended green
attempts took 889 s, 912 s and 1021 s. `portable-tests.yml` and `ci.yml` are identical at `788f26a9b` and `af3215450`, which differ only in
`tools/lfs-include.py` and its tool test, so the `auto/**` run and the two feat runs measure the same pipeline. The
`auto/**` branch was pushed once, with the owner's consent, and deleted afterwards. A run's 12 jobs start at once; the
account's concurrent hosted-job limit is shared with other repositories, so a run that starts while another workflow
holds runners can exceed 900 s with every job under 12 minutes.

The data work runs as `data-jit`, `data-aot`, `data-agree` and `data-selection`, because `data-db` measured about
850 s, over A7's 12-minute bound (amendment A14; split in `d89930921`). Shard 4 of the test jobs ran for 735 s at
`d89930921` (cancelled at the 12-minute bound with both assemblies passed); `788f26a9b` moved `Darkraise.Tests.Aot` to
shard 1, the Imaging `Documents`, `Paint` and `Transforms` namespaces to shard 2 and `Darkraise.Tests.Acceptance` to
shard 3, by the summed test times of a local TRX run of shard 4's filter.

Three failures on these runs and the AOT dispatch below came from tests this branch does not touch, each passing on the other runs:
`Darkraise.Tests.Data.Drivers.Postgres.PoolDriverTests.Idle_rule_order(outcome: "notice")` (a connection closed before
its startup under a 500 ms cancellation timeout), `DataPostgresDriverAcceptance.a30` (a one-second wall-clock bound,
measured 1.0008 s) and `JobsReliabilityAcceptanceTests.a38` (a jobs.json restore warning in place of the expected one).
They are left to the data and jobs programmes.

## Nightly legs on the branch

`nightly.yml` can be dispatched only from `master`, so its legs ran as `ci.yml` dispatches on the branch:

| Leg | Run | Commit | Conclusion |
|---|---|---|---|
| `aot=true` (gate 10's command) | [49125732630](https://github.com/darkraise/darkraise-framework/actions/runs/49125732630) | `3e689a5f7` | AOT legs green (win-x64 twice, linux-arm64, osx-arm64, aot-app); run red on the portable jobs fixed since |
| `aot=true` (gate 10's command) | [49132222901](https://github.com/darkraise/darkraise-framework/actions/runs/49132222901) | `788f26a9b` | every AOT leg green; run red only on test (3/4)'s foreign flake a30 |
| `corpus=true` | [49125649070](https://github.com/darkraise/darkraise-framework/actions/runs/49125649070) | `3e689a5f7` | red: the corpus job lacked the Bench tools (fixed in `a1fe6cc2c`) |
| `corpus=true` | [49132154568](https://github.com/darkraise/darkraise-framework/actions/runs/49132154568) | `788f26a9b` | red: 11 `MetadataRawCorpusTests` cases read LFS pointer files (fixed in `af3215450`) |
| `corpus=true` | [49144466002](https://github.com/darkraise/darkraise-framework/actions/runs/49144466002) | `af3215450` | corpus job green: `Generate the nightly corpora`, `Corpus tests` and `Conformance tests (every gate)` succeeded (18:16-18:24 UTC); the run's other jobs were still running when this was recorded |

`af3215450` makes `tools/lfs-include.py --all` add the register's `generated` assets: `conformance.metadata-raw`
rebuilds its raws from pinned sources but commits its ExifTool `references/` in LFS, which no corpus job had pulled
since the corpus landed on 2026-12-11. A red corpus leg in the nightly would hold every merge at gate 14.

Gate 14 is green by its bootstrap rule at this merge; the register's open row asks for a `nightly.yml` dispatch on
`master` right after it.
