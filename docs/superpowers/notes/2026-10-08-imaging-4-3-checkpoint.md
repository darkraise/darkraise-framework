# Imaging step 4-3 checkpoint — the engine benchmarks move into the framework

Plan: `docs/superpowers/plans/2026-10-08-imaging-4-3-benchmarks.md`. Register row 2.

## Branches and heads

| Repository | Branch | Base | Head |
|---|---|---|---|
| darkraise-framework | `feat/imaging-4-3-benchmarks` | `0d1e5a22` (master) | `6f7ae92d` before this note |
| darkfoto | `feat/imaging-4-3-benchmarks` | `9eca458c` (main) | `894e2f48` |

Framework commits: `5f519a30` harness library, `9473f2a2` harness tests, `27eb2289` targets from several files, `dac88ec8` engine rows, `fc1ad5ae` engine targets, `1dcb4dd7` row tests, `cefc12ce` runner and `tools/bench-imaging.sh`, `6f7ae92d` documentation, then this note.
darkfoto commits: `b9bb91e1` use the framework's harness, `894e2f48` split targets with the framework.

## `dfverify bench`, before and after

Both runs on this machine, which is not the reference machine, so every verdict is informational and both runs exit 0. Both print the same thirty rows in the same order (`diff` of the row ids printed `same rows`). Values are the rows' reported `Value`; the target is unchanged by this plan.

| Row | Target | Before | After | Verdict before | Verdict after |
|---|---|---|---|---|---|
| `blend.tile` | 3 | 0.335 | 0.368 | PASS | PASS |
| `open.jpeg24` | 1000 | 325.386 | 335.879 | PASS | PASS |
| `history.jump50` | 500 | 2.161 | 2.234 | PASS | PASS |
| `export.estimate` | 0.1 | 0.000 | 0.000 | PASS | PASS |
| `tab.switch` | 100 | 1.694 | 2.471 | PASS | PASS |
| `panzoom.frame` | 16.67 | 4.199 | 4.734 | PASS | PASS |
| `transform.preview` | 16.67 | 68.014 | 103.770 | FAIL | FAIL |
| `transform.preview.actual` | 16.67 | 56.541 | 61.233 | FAIL | FAIL |
| `transform.preview.perspective` | 16.67 | 26.813 | 29.509 | FAIL | FAIL |
| `inpaint.fill` | 5000 | 2875.691 | 2953.344 | PASS | PASS |
| `inpaint.spotheal` | 500 | 138.507 | 143.643 | PASS | PASS |
| `move.drag` | 16.67 | 19.308 | 18.953 | FAIL | FAIL |
| `recomposite.full` | 250 | 170.425 | 133.166 | PASS | PASS |
| `develop.scrub` | 88.55 | 48.545 | 66.283 | PASS | PASS |
| `develop.scrub.raw-profile` | 60 | 68.861 | 60.713 | FAIL | FAIL |
| `develop.scrub.curve-hsl` | 88.55 | 98.155 | 95.081 | FAIL | FAIL |
| `develop.scrub.detail` | 195.5 | 177.022 | 165.233 | PASS | PASS |
| `develop.scrub.detail.100pct` | 88.55 | 335.579 | 336.199 | FAIL | FAIL |
| `develop.scrub.detail.tone` | 88.55 | 74.103 | 76.570 | PASS | PASS |
| `develop.commit` | 10000 | 1707.676 | 1710.148 | PASS | PASS |
| `develop.commit.allocated` | 4096 | 111.378 | 111.378 | PASS | PASS |
| `develop.scrub.straightened` | 88.55 | 62.991 | 50.095 | PASS | PASS |
| `develop.crop.angle` | 88.55 | 31.820 | 27.153 | PASS | PASS |
| `thumbnail.storm` | 500 | 31.665 | 30.359 | PASS | PASS |
| `stroke.preview` | 16.67 | 2.695 | 2.752 | PASS | PASS |
| `clone.preview` | 16.67 | 3.600 | 2.537 | PASS | PASS |
| `heal.commit` | 100 | 4.877 | 5.040 | PASS | PASS |
| `heal.commit.worst` | 1000 | 1122.433 | 978.451 | FAIL | PASS |
| `panzoom.frame.quickmask` | 16.67 | 15.836 | 14.089 | PASS | PASS |
| `quickmask.stroke` | 100 | -4.828 | -3.788 | PASS | PASS |

One verdict differs: `heal.commit.worst` (ungated) failed before at 1122.433 and passed after at 978.451. Re-run alone twice (`dfverify.exe bench heal.commit.worst`), it failed both times, at 1088.841 and 1028.762, as at baseline, so the difference does not repeat and is not a finding. The row's code moved unchanged.

Values that moved without changing a verdict are run-to-run variance on this non-reference machine, read under spec §5's tolerance as "same verdict": `transform.preview`, for example, measured 68.014 then 103.770, and 249.227 in the `tools/bench-imaging.sh` run below; it is ungated and its code moved unchanged.

The plan's row-count pattern (`[0-9.]+`) prints 29 on both reports because `quickmask.stroke` reports a negative value; with `-?[0-9.]+` both print 30.

## `tools/bench-imaging.sh`

Built in Release with 0 warnings, exit 0, nineteen rows:

```
[non-reference hardware - informational]
  blend.tile          0.320 (target 3.000) PASS [worst 0.345]
  open.jpeg24       288.145 (target 1000.000) PASS [worst 333.691]
  history.jump50      3.280 (target 500.000) PASS
  export.estimate     0.000 (target 0.100) PASS
  panzoom.frame       3.269 (target 16.670) PASS [worst 3.305] [463.6 fps]
  transform.preview  249.227 (target 16.670) FAIL [worst 287.362] [25.4 fps]
  transform.preview.actual   58.463 (target 16.670) FAIL [worst 58.661] [19.0 fps]
  transform.preview.perspective   28.091 (target 16.670) FAIL [worst 32.429] [42.8 fps]
  inpaint.fill     2772.950 (target 5000.000) PASS [worst 2810.014]
  inpaint.spotheal  138.166 (target 500.000) PASS [worst 141.148]
  move.drag          16.096 (target 16.670) PASS [worst 16.136] [70.8 fps]
  recomposite.full  129.045 (target 250.000) PASS [worst 130.707] [8.4 fps]
  thumbnail.storm    29.286 (target 500.000) PASS [worst 38.406]
  stroke.preview      2.676 (target 16.670) PASS [worst 7.310] [1028.8 fps]
  clone.preview       2.349 (target 16.670) PASS [worst 7.375] [822.0 fps]
  heal.commit         5.025 (target 100.000) PASS [worst 5.305]
  heal.commit.worst 1008.613 (target 1000.000) FAIL [worst 1066.375]
  panzoom.frame.quickmask   17.990 (target 16.670) FAIL [worst 20.233] [76.2 fps]
  quickmask.stroke   -5.205 (target 100.000) PASS [worst 5.494]
```

The header was printed before the final fix wave replaced its em dash with an ASCII hyphen, which reads the same in a console and in redirected output.

## Baseline against now

| Check | Baseline | Now |
|---|---|---|
| `Darkraise.Tests` | 13485 passed, 0 failed, 1 skipped | 13485 passed, 0 failed, 1 skipped |
| Editor suite | 1975 in 11 shards, exit 0 | 1975 in 11 shards, exit 0 |
| Imaging suite | 2807 in 27 shards, exit 0 | 2850 in 29 shards, exit 0 (+43) |
| darkfoto build filter | empty | empty |
| App suite, root namespace | 20 | 21 (+1) |
| App suite, other 13 namespaces | unchanged | unchanged; `failed: 0` in all 14 |
| Verification suite | 52 passed | 16 passed (−36) |
| GuiVerify | 57/57 | 57/57 |
| Six darkfoto gates | passed (format checked 360 files) | passed (format checked 335 files) |
| Modder build | 0 errors, 0 warnings | 0 errors, 0 warnings |

Reconciliation against Task 1's moved-test counts (2/0, 23/2, 3/0, 1/0, 1/0, 4/0):

- Imaging +43, in the two new shards `Darkraise.Imaging.Tests.Benchmarks` (39) and `.Kernels` (4): 2 harness facts, 7 targets facts (3 moved, 4 new), 1 SIMD fact, 1 wiring fact (`ImagingBenchmarksTests`), 22 row facts and 5 cases of the 2 row theories (the 23 moved row facts less the tab-switch fact), 1 tile-blend row fact; 4 kernel facts.
- Verification −36: the 11 moved facts (2 + 3 + 1 + 1 + 4), and `BenchmarkHarnessRowsTests` from 23 facts and 5 theory cases to 3 facts (−25).
- App root +1: `DfverifyCommandTests.BenchRows_CoverEveryTargetInBothFiles`.
- Format gate −25 files: the 20 C# files deleted from `Darkfoto.Verification.Core` and 5 from `Darkfoto.Verification.Tests`.

## Rulings and amendments

- A1 (Task 10, from the ruling seat): `SpikeRowTests.ShippedBenchmarksJson_KeepsTheRowsThatAlreadyExisted` pinned four engine rows that the split moves out of darkfoto's file; it now loads both targets files, as `dfverify bench` does, and keeps all five pinned values.
- `BenchmarkRowsCollection` keeps its contract name with a file-local `#pragma warning disable CA1711`, as `VerificationHooksCollection` does.
- The targets file reaches darkfoto's outputs transitively; the linked fallback was not needed.

## Findings

None.

## Merge order on the owner's "merge it"

Framework first, then darkfoto.
