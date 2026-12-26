# Verification: Imaging wave A — one auto run over four epic plans

**Plan:** `docs/dforge/plans/2026-12-16-imaging-wave-a.md` · **Head:** the commit that adds this report, after
`56e7da6bf` · **Date:** 2026-12-18

The wave plan adds no work of its own (D2): its rows check that the four epic plans were built and verified, and its
gate and open rows are copied from the four epic reports (D6). No long gate was run again.

## Choices made for the owner

The wave plan's Log has no `Owner choice` line of its own; the run's 17 choices are in the epic plans' Logs and their
reports, which give each one's question, the options not taken and how to change it. Each was checked against the diff
in its epic's Verify.

| # | Epic | Choice | What it affected | To change it |
|---|---|---|---|---|
| 1 | AVIF 1 | libaom vectors nightly, not commit | asked 7: the libaom vectors (no stated licence) run only in `av1-streams-full` | rule their licence acceptable; `av1_vectors.py` moves the small streams to `av1-streams` |
| 2 | HEIC 1 | selector: length size and picture count | asked 6, `HevcStreamTarget` | change the selector, re-run its campaign |
| 3 | HEIC 2 | defer the public-sample nightly set | asked 1-4, D13, decision 4 (gap row below) | a follow-up epic pinning public HEIC samples with libheif as oracle |
| 4 | JPEG XL 1 | suite profiles compared tag by tag | A5, `JxlProfileTests` | regenerate the suite references with libjxl 0.11.2 |
| 5 | JPEG XL 2 | exact division, VarDCT peak 1e-4 | A1, `AREA_LIMITS` for `vardct`, `filters`, `features` | match djxl's `rcpps` reciprocal, tighten the limits |
| 6 | JPEG XL 3 | bike and progressive wait for patches | phases 7 and 9 | none needed: both pass |
| 7 | JPEG XL 4 | colour: twice measured peak and RMSE | A1, A5, 14 colour rows | as choice 5 |
| 8 | JPEG XL 5 | spot row joins phase 10's check | A4 | none needed: it passes |
| 9 | JPEG XL 6 | fuzz seeds copied into stores | A8, `ci.yml` seed lines | a recursive seed reader in `run.py`, then drop the copies |
| 10 | JPEG XL 7 | serving holds JPEG XL to 3 frames | A8, `ServingTarget.Limits` | raise serving's 64 MiB budget or stream frames |
| 11 | JPEG XL 8 | subsampled modular YCbCr built, unreferenced | A1 (gap row below) | add a row once an encoder writes such a frame |
| 12 | Shaping 1 | floor names the corpus's kern formats | asked 6: `kern` formats 2 and 3 have synthetic rows only | reference cases once a corpus holds those formats |
| 13 | Shaping 2 | a `*` case may hit a cap | asked 1, `ShapingConformanceTests` | return a partial run on a cap, against D11 |
| 14 | Shaping 3 | load fonts without outline tables | asked 1, public `FontFormat.NoOutlines` | remove `NoOutlines`, exclude the cases |
| 15 | Shaping 4 | load fonts without hhea or hmtx | asked 1, `SfntFace`, `FontFace.HasHorizontalMetrics` | refuse such fonts, exclude the case |
| 16 | Shaping 5 | skip over-long contexts, as HarfBuzz | A7's 65-glyph context row | throw past the context length |
| 17 | Shaping 6 | no glyph-count check in fuzz runs | A8, `TextRun.CheckRun` | add the check, accept the targets' failures |

Choices 3, 14 and 15 change public surface (an unbuilt nightly set; a new `FontFormat` member; fonts that used to be
refused now load), so they are the ones most worth the owner's look.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | Build the four plans in one auto run in the home worktree, in order | done and checked | `grep "^### Phase" docs/dforge/plans/2026-12-16-imaging-wave-a.md` → 51 phases, 51 `(done)`; the four epic plans: AVIF 11 of 11, HEIC 10 of 10, JPEG XL 13 of 13, shaping 13 of 13 `(done)`; all on `feat/imaging-wave-a` in `/root/repositories/darkraise-framework-imaging`, cut from `8edf3bb4b` (an ancestor of the head), 246 commits over `master`, nothing pushed or merged (D4) |
| 2 | Each epic delivers its plan's asked items and ends with its own report | done and checked; open epic rows below | the four reports exist and give every asked item a row: AVIF asked 1-12 (+ A13, A14), HEIC 1-10 (+ A12, D4), JPEG XL 1-6 and 7a-7g, shaping 1-6 and 7a-7d. Each report stays open until the owner accepts it; its open rows are copied below, not closed here |

Open rows of the epic reports (copied; each report has the evidence and the owner's steps):

| Epic row | Result | What is missing |
|---|---|---|
| AVIF 6, HEIC 6, JPEG XL 7b, shaping 7b — fuzz targets | not verified | the 61-minute campaigns and their ledger lines (gate 4) run only from a nightly on the pushed branch; replay rows and peak-input tests pass locally |
| JPEG XL 7b — fuzz Timing test | not verified | `JxlDecodeTargetTests.Worst_seed_runs_within_the_bound` fails when run alone (about 4.5 s against its 4 s bound, the same before the Verify fixes; about 6 s in the shaping run); the owner decides the bound (a warm-up, a faster decode or 5 s) |
| AVIF 10, HEIC 10, JPEG XL 7f — Arm and four platforms | not verified | linux-x64 NativeAOT passes locally; gate 10 runs in the `aot=true` legs (M8 close or the branch nightly) |
| AVIF A13, HEIC A12 — serving memory | not verified | the `serving-memory` job of the push run |
| AVIF A14 — `avif.decode` bench row | not verified | a `bench=true bench_rows=avif.*` dispatch, result kept in `tests/Darkraise.Benchmarks/results.jsonl` |
| shaping 7c — corpus leg and shard time | not verified | gate 6 and the push run's `Test (4/4)` ≤ 281 s (D15) are measured on CI only |
| HEIC D4 — real-device files and the public-sample set | gap | no phone HEIC files exist (decision 4: the owner supplies three to five); the public-sample set is deferred (choice 3 above) |
| JPEG XL — subsampled modular YCbCr | gap | built, checked only through its parts; no encoder writes such a frame (choice 11 above) |

## Gates

Copied from the four epic reports (D6). Re-read on 2026-12-19 at `ab1736aa9` after the landing work (meter fix, PNG
row, a4 fix, tool-test bounds, the campaigns): gate 1 **fail**, the branch lacks 18 commits of local `master` (the data
merges of 2026-12-19) and 6 Win32UI commits of `origin/master` (`b828c6483`..`252920e67`); the run never merges (D4), the
owner does. Gate 4 **met**. Push run `50461145187` at `ab1736aa9`: red only on the inherited set below.

| Gate | Command | AVIF | HEIC | JPEG XL | Shaping |
|---|---|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | fail at its Verify (22 behind) | pass at its Verify | pass at its Verify | fail (28 behind) |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt` | pass | pass | on CI | pass |
| 3 Conformance pending | `python3 tools/gates/conformance_pending.py` | pass | pass | pass | pass |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass | pass | pass | pass |
| Test line (Release, commit and nightly corpora) | `tools/test.sh --project core -c Release "<epic filter>"` | pass: 40,479 of 40,479, framework 30 of 30 | pass, known failures only: 29,410 of 29,412, framework 11 of 11 | pass, known failures only: 25,805 of 25,811, framework 11 of 11; JPEG XL rows 296 of 296 at its head | pass, known failures only: 27,966 of 27,968, framework 14 of 14; fuzz harness acceptance 54 of 54 |
| NativeAOT (linux-x64, local) | `dotnet publish tests/Darkraise.AotTests …`; `darkraise-aot --expect v128` | pass, 35 (its modules) | pass, 194 | pass, 212 | pass, 217 |
| Tool tests touched | `python3 tools/tool-tests.py <files>` | — | pass, 82 | pass, 95 | pass, 83 |
| 7 Untrusted input | review | pass after fixes | fail in review, pass after fixes | fail in review, pass after fixes | fail in review, pass after fixes |
| 8 Documentation | review | pass | pass | pass | pass |
| 5 Push run (with 15, 16, `serving-memory`) | `tools/ci-wait.sh --event push` | run `50461145187` at `ab1736aa9`: `serving-memory`, `aot-app`, test shards 1-3, data and scenes jobs green; red only on the inherited set below (`test (4/4)`, `tools`, `aot-framework`) | same | same | same |
| 13 Scene budgets | `python3 tools/gates/scene_budgets.py` | push run `50461145187`: steps `Fixed scenes` and `Scene budgets` pass | same | same | same |
| 4 Fuzz floor | `tools/fuzz/run.py take`; `python3 tools/gates/fuzz_floor.py` | met: 54 targets, exit 0 at `ab1736aa9` (campaigns at `fuzz_minutes=61`, all clean) | met | met | met |
| 6, 14 Full corpus, sweep | `nightly.yml` on the branch | on CI | on CI | on CI | on CI |
| 10 Four platforms | `ci.yml` `aot=true` | at the M8 close | at the M8 close | on CI | on CI (milestone close) |
| Shard time (D15) | step `Test (4/4)` ≤ 281 s | — | — | — | pass: 238 s in run `50461145187` |

Inherited reds of push run `50461145187`, owned outside this wave (the same jobs fail on the `feat/data-orphans-at-save`
and `feat/webview-static` push runs of 2026-12-19):

- `test (4/4)`: `GltfConformanceTests` `SimpleMorph/glTF-Embedded` and `Win32UINativeReferenceTests` (Win32UI's
  baseline); no other failure in the four shards.
- `tools`: a17 (`test_programme_gates_acceptance.py`) and `test_scene_budgets_gate.py`'s excluded-namespace guard, both
  on Win32UI `Audio`/`Rendering` files; 1,521 of 1,523 pass.
- `aot-framework`: framework-host failures in Git, Audio, Games, Assets, Models and Settings tests (the NativeAOT host's
  type-initializer failures, one JIT `GraphBlockTests` and one `Ep08PageContentAcceptanceTests` failure), then the job
  hits its 12-minute bound; the wave changes none of those areas.

Known failures named by the epic reports: the first two are fixed on the branch (`7633f663b`, `698881b63`) and none
fails in the push run's shards (`Timing` excluded there):

- `ModuleGuardTests.Every_module_folder_has_a_check`: `Models/Editing` came from `master` without an AOT check; not this
  wave's code.
- `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`: expects a 22-byte sniff, the AVIF codec sniffs
  32. It started failing with the AVIF epic, whose report does not list it (the HEIC report found it); the fix is the
  test's expected read, and it is this wave's to own.
- `JxlDecodeTargetTests.Worst_seed_runs_within_the_bound` (Timing): the JPEG XL report's row 7b.

## UI

None: neither the wave plan nor any epic plan has a `UI` acceptance line.

## Review

The wave plan adds no code; it was not reviewed again. Each epic's diff had its own `dforge:judge-opus` panel and judge
in its Verify, and every confirmed High and Medium was fixed and confirmed:

| Epic | Findings (confirmed) | High / Medium fixed | Low listed, not fixed | Refuted |
|---|---|---|---|---|
| AVIF | 32 of 33 | 4 / 6, plus 5 Lows on the owner's word | 20 | 1 |
| HEIC | 35 | 4 / 5 (one Medium resolved by choice 3 above) | 26, plus N1 and A1 from the fix review | 0 |
| JPEG XL | 56 after merging (61 raw), plus N1-N5 from the confirmations | 5 / 14, and N1, N5 | 33, plus N2, N3, and P01-F1's missing test | 0 |
| Shaping | 54 (5 merged) | 5 / 9, plus the confirmation's 3 test gaps | 34, plus 2 found by the confirmation | 1 |

**Low, listed and not fixed:** listed one by one with file and evidence in the four epic reports' Review sections and
in `docs/dforge/plans/2026-12-16-jpeg-xl-decode.review.md` and `2026-12-16-text-shaping.review.md`. The two JPEG XL Lows
most likely to matter on real input: N2 (histogram charges are never released, so a long valid animation can exceed
serving's 64 MiB) and N3 (three entropy codes uncharged, up to about 6.7 MB for the ICC stream).

## Not in scope, noticed

- `master` moved during the run and the landing work; gate 1 holds until the owner merges `master` (local and
  `origin`) into the branch or merges the branch.
- The shaping report notes that a GSUB whose only script is `DFLT` sends Indic scripts and Syriac to the default shaper,
  as HarfBuzz does.
