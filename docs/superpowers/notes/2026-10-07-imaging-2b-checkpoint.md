# Imaging phase 2b checkpoint (2026-10-07)

The editor moved into the framework as `Darkraise.Imaging.Editor`, with its testing library and tests, and darkfoto
builds on it. Plan: `docs/superpowers/plans/2026-10-07-imaging-2b-move.md`. Nothing is pushed or merged; the owner
merges, framework first.

## Heads

| Repository | Branch | Head | Baseline |
|---|---|---|---|
| darkraise-framework | `feat/imaging-editor` | `3dfe2248` (checkpoint note and register commit follows) | `master` at `ebf7383a` |
| darkfoto | `build/imaging-2b` | `db72bad4` | `main` at `6bb8ee86` |

Framework commits: `972e9fe3` move, `658913d3` format, `7d39a939` tests move, `d0d4a99a` fixture link, `3bf34713`
format, `3da0cd23` CI and runner, `3dfe2248` docs. darkfoto commits: `143fc6fb` rename, `10a868ea` drivers,
`d896e327` internals, `5fd9800d` row 42, `995b99ad` repoint, `8d61d6f9` using order, `01d70705` gates,
`db72bad4` changelog.

## Results

| Check | Result |
|---|---|
| darkfoto build | 0 errors |
| darkfoto App tests (list) | 1,110; sequence green. `Darkfoto.App.Tests.Desktop` failed inside the sequence (known foreground refusal, register row 41) and passed alone, 1 of 1 |
| darkfoto Native tests | total 29, failed 0, skipped 1 |
| darkfoto Verification tests | total 53, failed 0 |
| Recovery directory | 0 files, equal to the baseline `R0` of 0 |
| Framework `Darkraise.Tests` (`tools/test.sh`) | 13,454 passed, 1 skipped, 0 failed |
| Framework editor suite (`tools/test-imaging.sh --project editor`) | 1,890 tests in 11 shards, exit 0 |
| Framework imaging suite (`tools/test-imaging.sh`) | 2,738 tests in 27 shards, 2 failed, see below |
| Modder build and regression | build 0 errors; FAIL for exactly CONTENTSEARCHTEST, MODINFOCORPUSTEST, PALETTEKEYTEST, SAVEKEYTEST, SCRIPTEDITTEST (register row 8); every other suite PASS or SKIP-EXTERNAL |
| darkfoto gates | format, register, licenses, startup-path and `verify-aot.ps1` (NFR-12, publish and windowed smoke) all passed |
| GuiVerify, every check | 57/57 passed, exit 0 |
| `csharpier check` (framework editor, testing, tests) | no unformatted file |

The two imaging failures are `TextRenderTests.RenderPointText_IsDeterministic_AndMatchesBundledFontGolden` and
`TextRenderTests.RenderPointText_16Bit_IsDeterministic_AndMatchesGolden`. Both carry `[SystemFontDependent]` (pixels of a
Windows-shipped face, which differ between Windows builds; framework CI excludes them). This phase changes nothing
under `src/Darkraise.Imaging`, `tests/Darkraise.Imaging.Tests` or `tests/Darkraise.Imaging.Testing`
(`git diff --stat master..HEAD` is empty for them), so the same tests run the same code on `master`. They were not
re-run on a `master` checkout.

## Timing against the baseline (darkfoto `6bb8ee86` on framework `master`), alternating pairs

Allowance: within 5% of the baseline median, or the baseline's own spread when wider (spec §5.1). The benchmark host
reported non-reference hardware, so the `develop.scrub` targets are informational.

| Row | Baseline runs | Baseline median | Branch runs | Branch median | Allowance | Verdict |
|---|---|---|---|---|---|---|
| tab-switch median (ms) | 126.4, 125.1, 143.8 | 126.4 | 143.5, 124.8, 125.0 | 125.0 | 18.7 | within |
| develop.scrub | 87.034, 88.414, 83.847 | 87.034 | 83.929, 89.284, 97.144 | 89.284 | 4.567 | within |
| develop.scrub.detail | 161.501, 153.963, 158.215 | 158.215 | 162.461, 151.429, 153.205 | 153.205 | 7.911 | within |

## Cleanup

Both baseline worktrees were removed and pruned (`git worktree list` shows only the two working trees). Build servers
were shut down in both repositories and in the modder, and no `testhost`, `Darkfoto.*`, `Darkraise.Imaging*.Tests`,
`dfverify`, `Darkfoto.App` or `DarkraiseModder` process was left running.

## Deferred

A documentation build of `Darkraise.Imaging.Editor` reports 17 unresolved crefs (CS1574) and 23 other comment
warnings (CS0419, CS1587, CS1734). It is harmless while the editor generates no documentation file (neither does
`Darkraise.Imaging`); it is register row 43 (spec §12.4).
