# Gates declared — design

**Written 2026-11-29.** M1 epic #7 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R14). darkraise-framework at `4e3f5b0b`.

**Execution strategy:** sequential — inline execution; one plan on `feat/gates-declared` in the worktree
`../darkraise-framework-gates-declared`, cut from `master`. Each task is verified on the dev host under the memory cap,
and the branch is pushed for CI once, at the end of the epic (decision 8).

**Depth:** standard — interface

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-29).

1. **Process.** "Full dforge flow (Recommended)".
2. **Fuzz gate (R3 per target).** Asked: one clean hour per target, the full 24 CPU-hours before merge, or the target
   existing only. Context: the programme gives complete campaigns to M13 "Fuzz campaigns complete", M2's exit asks only
   that each target "runs", one dispatch is capped at 300 minutes, and the ledger restarts a target's sum when its code
   changes. Answer: **"1 clean hour (Recommended)"**: each target has its replay tests passing on push and at least
   3600 CPU-seconds with zero findings at its current code hash; the 24 hours wait for M13.
3. **Conformance pending marks (R5).** Asked: no pending marks, pending with an owner ruling, or pending allowed.
   Answer: **"No pending marks (Recommended)"**: the gate fails while a manifest of a format the change touches carries
   a `pending` mark, and the full-corpus dispatch (`corpus=true`) must be green.
4. **XML documentation (R7).** Asked: a per-folder build error, a reflection test, or review judgment only. Answer:
   **"Per-folder build error (Recommended)"**: drop core's assembly-wide `NoWarn` of CS1591, set CS1591 to `none` for
   core in `.editorconfig` and to `error` for the programme's folders (`Imaging/Codecs`, `Imaging/Pixels`, `IO`, and
   each later epic's module folder); to verify first that a per-path severity takes effect for this warning.
5. **R6 gate.** Asked whether to add a gate for R6, which R14 does not list. Answer: **"Add an R6 gate
   (Recommended)"**: a push-time test checks every file carrying an origin header, and that each origin it names is in
   `THIRD-PARTY-NOTICES.md`; whether an unmarked file was ported stays a review judgment.
6. **API compatibility (R7).** Asked: at patch releases, per merge with breaks recorded, or deferred to M13. Answer:
   **"At patch releases (Recommended)"**: `publish.yml` runs the SDK's package validation for a `v2.<n>.<p>` tag with
   `p > 0` against `v2.<n>.0`; merges between minor releases may change the API.
7. **Approach.** Asked: `gates.md` plus tested checker scripts and a dispatch-and-wait helper, `gates.md` alone with
   inline one-liners and judgment gates (the do-less option), or a `gates` job in `ci.yml`. Answer: **"1: gates.md +
   scripts (Recommended)"**.
8. **How tasks are verified.** Not asked here: the owner decided it for the media programme on 2026-11-29 (recorded in
   the session memory and in `2026-11-29-data-architecture-design.md` decision 10): "CI (push to `feat/**`,
   `tools/ci-wait.sh`) runs once per epic, at its end — not per task", and builds and tests may run on the dev host
   under a memory-capped scope (`systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%`, `dotnet build -m:2`, an
   explicit timeout, `dotnet build-server shutdown` afterwards). Programme constraint 3's wording predates it.

Asked at the spec review (2026-11-29):

9. **PNG `tbbn0g04`.** Asked: fix it in this epic, leave it to M2, or a per-case waiver. Answer: **"Fix it in this epic
   (Recommended)"** (§3.3).
10. **Gate scope.** Asked: the fuzz-floor and push-run gates apply on programme paths only, or on every branch. Answer:
    **"Programme paths only (Recommended)"** (§3.1).
11. **Pool flakes.** Asked: mark the eight tracked flakes `Category=Timing`, or keep them as `Known-flaky` with a rerun.
    Answer: **"Mark them Timing (Recommended)"** (§3.1).
12. **A16.** Asked whether a workflow-text test is acceptable until the `v2.0.1` tag runs package validation. Answer:
    **"Right"**.

Finish: keep

Worktree: worktree

Early CI: none — the uncovered platforms (Windows, macOS) run only on hosted runners, refused for billing.

(Finish and Worktree from CLAUDE.md: "End of a plan or phase: commit locally, keep the branch, no merge and no push unless told", and
"One worktree per project".)

## 1. Goal and scope

Every later epic of the programme, and the data programme's epic 8 (`2026-11-29-data-architecture-design.md` §3.11),
merges through `docs/dforge/gates.md`: dforge's running-gates skill reads it before the final review and before a merge,
runs the gates in order and stops at the first red. This epic writes that manifest for R1, R2, R3 (per target), R5, R6
and R7, and builds the tooling its mechanical gates need. The CI gates run once, at the end of an epic, on its pushed
`feat/**` branch; that push is the epic's integration check under decision 8.

In scope: the manifest; `tools/gates/fuzz_floor.py`, `tools/gates/conformance_pending.py` and
`tools/gates/src-projects.txt`; `tools/ci-dispatch.sh`, and `--event`, `--run` and the failed-log print on
`tools/ci-wait.sh`; `sourcePaths` in fuzz ledger lines and narrower `SourcePaths` on the four targets; the CS1591
configuration; the R6 header scan; package validation in `publish.yml`; the `a16` fix without which the corpus gate
cannot pass (§3.7); the PNG `tbbn0g04` fix (§3.3); the eight pool flakes moved to `Category=Timing` (§3.1); the four
targets brought to the floor (§3.4); a CLAUDE.md line for the new scripts.

Out of scope: the full R3 campaigns, R4 and complete R7 documentation (M13); the NativeAOT test app (epic #8, R58); the
hosted Windows and macOS legs, refused for billing since 2026-11-25 (`2026-11-25-ci-on-ghr.md` row 3), so no gate needs
them; the data programme's own gates.

## 2. Components

| Unit | Does | Depends on |
|---|---|---|
| `docs/dforge/gates.md` | Orders the gates; each has `Command`, `Green`, `Evidence`, `Applies`, `Why` | the units below |
| `tools/gates/src-projects.txt` | The committed list of projects under `src/` | — |
| `tools/gates/conformance_pending.py` | Lists `pending` marks of the formats a change touches | conformance manifests, git |
| `tools/gates/fuzz_floor.py` | Checks every registered fuzz target meets the one-hour floor at HEAD | `register.json`, `campaigns.jsonl`, `run.py`, git |
| `tools/ci-dispatch.sh` | Dispatches `ci.yml` on the pushed branch and waits for that run | `gh`, `tools/ci-wait.sh` |
| `tools/ci-wait.sh` | Gains `--event`, `--run`, and the failed log on a red run | `gh` |
| `tools/fuzz/run.py`, the four targets | Ledger lines carry `sourcePaths`; targets list only the files they run | — |
| `.editorconfig`, module `.editorconfig`s, `Darkraise.csproj` | CS1591 off for core, error in the programme's folders | Roslyn |
| `PortedFileHeaderTests` | Gains a scan of every origin header | `THIRD-PARTY-NOTICES.md` |
| `publish.yml` | Package validation on patch tags | .NET SDK |

## 3. Design

### 3.1 The manifest

`docs/dforge/gates.md` follows the running-gates format (H1, `## <n>. <title>`, `Field: value` lines). `docs/dforge/` is
git-ignored, so the file is added with `git add -f`. Every gate is `Tier: branch` (the default).

Its opening prose says three things. When the caller names a base, export `GATES_BASE=<sha|all>` before each `Command`.
The CI gates (5 and 6) are evaluated on a pushed `feat/**` branch whose tree is the merge result, which gate 1 enforces:
a branch waiting while another merges must merge `master`, push again and re-fuzz any target whose paths changed. A
milestone close runs the gates from a `feat/**` branch created at `master`'s commit, with `GATES_BASE=all`.

| # | Gate | Command | Green | Evidence | Applies | Enforces |
|---|---|---|---|---|---|---|
| 1 | Branch contains master | `git merge-base --is-ancestor master HEAD && echo "contains master"` | `contains master` | output | always | all |
| 2 | No new project | `git ls-files 'src/*.csproj' \| sort \| diff - tools/gates/src-projects.txt && echo "no new project"` | `no new project` | output | always | R1 |
| 3 | Conformance pending marks | `python3 tools/gates/conformance_pending.py` | `conformance pending: none` | output | always | R5 |
| 4 | Fuzz floor | `python3 tools/gates/fuzz_floor.py` | `fuzz floor: met` | output | programme paths | R2, R3 |
| 5 | Push run green | `tools/ci-wait.sh --event push` | exit 0 | exit | programme paths | R1, R2, R3, R5, R6, R7 |
| 6 | Full corpus | `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` | exit 0 | exit | corpus paths | R5 |
| 7 | Untrusted-input contract | `true` (review) | below | judgment | a parser or decoder of external input added or changed | R2 |
| 8 | Documentation | `true` (review) | below | judgment | a public type added | R7 |

Gates 1 to 4 read git and files only. Gate 2's `Why` says that a new line in `src-projects.txt` needs the owner's
ruling under constraint 1 (a module that needs a specific environment or a third-party library may live elsewhere),
recorded in the epic's register; a unit test pins the file's sort order.

**Programme paths** (gates 4 and 5; decision 10): changes under `src/Darkraise/`, `tests/`, `tools/`,
`.github/` or the root build files (`Directory.Build.props`, `Directory.Packages.props`, `global.json`,
`.editorconfig`, `Darkraise Framework.slnx`). A branch outside those, such as a Win32UI-only one, skips them.

**Corpus paths** (gate 6): `src/Darkraise/Imaging/`, `src/Darkraise/IO/`, `src/Darkraise/Games/DontStarve/`,
`tests/assets/verification/`, `tests/Darkraise.Imaging.Testing/`, `tests/Darkraise.Tests/Imaging/`,
`tests/Darkraise.Tests/Games/DontStarve/` (all 21 `Category=Corpus` classes live there and the push run excludes
them), `tools/conformance/`, `tools/lfs-include.py` and `.github/workflows/`.

Gate 5's `Why` lists what the push run enforces: the core build at zero warnings with CS1591 an error in the documented
folders (R1, R7), `CorePortabilityTests` (R1), the fuzz replay rows (R2, R3), the commit-gate conformance rows (R5) and
the header scan (R6). **Flakes** (decision 11): the eight pool timing flakes the registers track
(`RestClientBodyTimeoutTests` streaming body and header stall, `AskpassServerTests` pipe-creation retry,
`GitWriteSuppressionTests.A_queued_write_under_suppression_ends_in_one_full_refresh`,
`TileJobsTests.PreCancelledToken_ThrowsOceWithoutHanging`, the `EditorServerTests` pipe-instance test, the Sourced11
A17 grace-window test and the `CrawlClientTests` robots-budget test) are marked `Category=Timing`, which the pool
already excludes, so gates 5 and 6 carry no `Known-flaky`. A push that got no run is remedied by pushing an empty
commit; a red run's failed log is printed by `ci-wait.sh` (§3.5).

Gate 7's `Green`: for each parser or decoder the change adds or changes, the reviewer names the line where each declared
size (dimensions, pixel count, frame count, decompressed size, nesting depth) is checked against a caller-settable cap
before the allocation it sizes, the `CancellationToken` check in each row, block or object loop, and that malformed
input fails only with a `FileFormatException` subclass; and gate 4 covered the target that reaches it. Gate 8's `Green`:
each new public type is in a folder whose `.editorconfig` makes CS1591 an `error`, and each new module has a section in
its folder's `README.md` whose sample equals the test body between `// README:<name>` and `// README:end`, checked by a
test as `CodecDocumentationTests` does for `src/Darkraise/Imaging/README.md`.

A gate whose `Applies` does not hold is reported skipped with its reason, as running-gates requires.

### 3.2 Conformance pending check

`conformance_pending.py [--base <sha> | --all]`, also reading `GATES_BASE` (`all` or a sha) when neither flag is given.
Otherwise the base is `git merge-base master HEAD`. The change set is `git diff --name-only <base> HEAD` plus untracked
and modified files. A format `f` is a directory under `tests/assets/verification/conformance/` holding `manifest.json`;
it is touched when the change set has a path under `tests/assets/verification/conformance/<f>/` or under
`src/Darkraise/Imaging/Codecs/<F>/`, compared case-insensitively. `--all`, `GATES_BASE=all`, and a base equal to HEAD
with no flag or variable all touch every format, so an empty change set never passes unchecked.

For each touched format the script lists each case with a `pending` value as `<format>/<case id>: <pending>` and exits
1 when it listed any; otherwise it prints `conformance pending: none (<formats checked, or "no format touched">)` and
exits 0. Exit 2 for a manifest that does not parse, or a format directory with no folder of the same name
(case-insensitive) under `src/Darkraise/Imaging/Codecs/`. The gate's `Why` says a change to shared code (`Dct/`,
`IO/Compression/`, `Pixels/`) touches no format and is covered by gates 5 and 6; the epic that first breaks the naming
convention extends the mapping.

### 3.3 PNG `tbbn0g04`

PNG's `tbbn0g04` case is pending (`conformance-corpora.md` row 2): a tRNS-keyed gray pixel of 8 bits or fewer decodes
as gray 0, alpha 0, where libpng keeps its gray value under alpha 0. Gate 3 is red for it at M1's close
(`GATES_BASE=all`) and on any branch touching `Imaging/Codecs/Png/`, which this epic's CS1591 work may. This epic fixes
the decode (decision 9): a pixel that matches the tRNS key keeps its gray value with alpha 0, as libpng gives it. The
mark is removed and the row closed, and since `png-decode`'s source paths change, the fix lands before its campaign.

### 3.4 Fuzz floor

**Source paths.** Every target lists the whole `tests/Darkraise.Imaging.Testing/Fuzzing` directory today
(`PngDecodeTarget.cs:53`, `TiffIfdTarget.cs:37`, `RiffTarget.cs:35`, `IsoBmffTarget.cs:62`), so adding any target
changes every target's hash. Each target's entry is replaced by the files it runs: its own target file, `FuzzOracle.cs`,
`ContractSink.cs`, `FuzzTarget.cs`, `FuzzVerdict.cs`, and `PngCrcRepair.cs` for `png-decode` (the plan fixes the exact
list). `ContainerTargetTests` and step 1 of `fuzz/README.md` are updated to match.

**Ledger change.** `run.py`'s ledger line gains `sourcePaths`, the target's `SourcePaths` list from `darkraise-fuzz
list`, so a script can recompute a line's code hash without a build. Existing lines are not backfilled: after the
source-path change every one of them is stale, and rewriting lines in a `merge=union` file (`.gitattributes:17`) is how
duplicates appear.

**Check.** `fuzz_floor.py` reads every `fuzz.<id>` asset in `tests/assets/verification/register.json` and that target's
`campaigns.jsonl`. A line is valid at HEAD when it carries `sourcePaths`, every one of them exists at HEAD, and
`code_hash` over them at HEAD (imported from `run.py`) equals its `codeHash`. A target meets the floor when no valid line
has `findings` > 0 and its valid lines sum to at least 3600 `cpuSeconds`. Each `runId` counts once. The script prints one
line per target, `<id>: <seconds> s at <hash7>` or `<id>: below floor — <reason>`, the reasons being
`no valid ledger line`, `<n> s of 3600`, `findings at the current hash` and `<path> missing at HEAD` (that line does not
count). Exit codes: 0 with `fuzz floor: met (<n> targets)` when every target meets it; 1 when any is below; 2 when two
lines share a `runId` but differ in `codeHash`, `cpuSeconds` or `findings`, when a counted path has uncommitted changes,
or when the register has no `fuzz.<id>` asset or the register or a ledger cannot be read.

Every target is checked, not only the touched ones: an untouched target keeps its hash and passes, and one whose code a
shared change altered must be fuzzed again, which is what R3 means by "current code".

**Satisfying it.** Per target: `gh workflow run ci.yml --ref <branch> -f fuzz=<id> -f fuzz_minutes=61` (61 because
`seconds` runs from libFuzzer's `INITED`, and the four one-hour lines today measure 3600.7 to 3601.0 s), then `run.py
take` on the downloaded artifact, then commit the ledger line. Committing a ledger line changes no source path. Every
change under a target's source paths, this epic's CS1591 documentation included, lands before its campaigns, and a later
fix under those paths repeats them. This epic brings `png-decode`, `tiff-ifd`, `riff` and `isobmff` to the floor at its
head: about four pool hours per pass, and a campaign holds half the pool.

### 3.5 Dispatch and wait

`tools/ci-wait.sh` gains `--event <push|workflow_dispatch>`, passed to `gh run list --event`, so gate 5 reads the push run
even when a newer dispatch run of the same commit exists, and `--run <id>` to wait for one run by id. On a red run it
prints `gh run view <id> --log-failed`, so a session can name the failure.

`tools/ci-dispatch.sh [--expect-step <name>] <input>=<value>...` refuses (exit 2) on a detached HEAD, or when HEAD is not
the remote tip of its branch (`git ls-remote`). It identifies its run without the local clock: by the run id
`gh workflow run` returns when the installed `gh` reports it (the plan verifies this on the dev host), otherwise by the
`workflow_dispatch` run of HEAD whose id was not in the list read before dispatching. It then waits with
`ci-wait.sh --run <id>` and exits as `ci-wait.sh` does, and with `--expect-step` exits 1 unless that step concluded
`success`. Both scripts' tests put a fake `gh` first on `PATH`; no test in `tools/tests` does this yet, and `ci-wait.sh`
has no tests today.

### 3.6 CS1591 and the R6 scan

`src/Darkraise/Darkraise.csproj` drops `CS1591` from `NoWarn`. The root `.editorconfig` sets
`dotnet_diagnostic.CS1591.severity = none` under `[src/Darkraise/**.cs]`. Each programme folder carries its own
`.editorconfig` with `[*.cs]` and `dotnet_diagnostic.CS1591.severity = error`: `src/Darkraise/Imaging/Codecs`,
`src/Darkraise/Imaging/Pixels` and `src/Darkraise/IO` now, each later epic's module folder when it lands, so parallel
epics never edit the same lines. Win32UI and WpfEx keep their `NoWarn`. The plan's first task proves the mechanism with
a throwaway probe built on the dev host: one undocumented public member in `IO` and one in `Imaging/Formats`, and the
build log shows exactly one CS1591, at the `IO` path. It then documents whatever the build reports in the three folders;
a crude count on 2026-11-29 found almost no undocumented public members there.

`PortedFileHeaderTests` keeps its fixed list (which pins the ported files and their origins) and gains a scan over
`src/`, `tools/`, `tests/` and `samples/` (skipping `bin` and `obj`), extensions `.cs`, `.c`, `.cc`, `.cpp` and `.h`,
of every file whose first line starts with `// Origin: `. Each such file must have the five-line header the existing test
checks: `// Version: `, then `// Licence: ` ending in `(THIRD-PARTY-NOTICES.md).`, then the two attestation lines
verbatim. `THIRD-PARTY-NOTICES.md` must contain the origin's project link, `https://github.com/<owner>/<repo>` for a
GitHub origin and otherwise the origin's first whitespace-delimited token, followed by a character that cannot continue
a URL path segment. All thirteen current headers pass both rules (checked 2026-11-29).

### 3.7 Corpus dispatch prerequisite

`DstAnimScmlAcceptance.a16_no_scml_path_starts_a_process` fails every corpus dispatch on the pool because the modder
checkout is absent (`2026-11-28-shared-codec-primitives.md` row 6, `2026-11-27-conformance-corpora.md` row 3); with gate
6 in place every codec branch would be red. The test first runs its scan of the framework's own
`src/Darkraise/Games/DontStarve/Anim/Scml` files, then follows the family's `no-corpus` convention (`DstCorpus.cs`): it
skips when the modder source is absent, and fails when `DARKRAISE_REQUIRE_CORPUS=1`.

### 3.8 Package validation

For a tag `v2.<n>.<p>` with `p > 0`, with or without a prerelease suffix, `publish.yml` passes
`-p:EnablePackageValidation=true -p:PackageValidationBaselineVersion=2.<n>.0` to a per-project `dotnet restore` before
`dotnet pack --no-build`, since `--no-build` skips restore and the baseline is fetched at restore. No other run sets
them. The first run is the `v2.0.1` tag, and no publish run is possible while hosted runners are refused; the register
carries a row for that first execution.

### 3.9 Testing

Each task runs its filtered suite on the dev host under the memory cap (decision 8). Python units in `tools/tests` (run
by the portable job's `python3 -m unittest discover -s tools/tests`): the manifest (contiguous numbering, `Command` and
`Green` on every gate, valid `Evidence` and `Tier` values, every `tools/...` path a `Command` names exists, each of R1,
R2, R3, R5, R6, R7 named in some gate's `Why`); `src-projects.txt` sorted; `fuzz_floor.py` and `conformance_pending.py`
against temporary repositories; `ci-dispatch.sh` and `ci-wait.sh` against a fake `gh`; `run.py`'s ledger line;
`publish.yml`. C#: the header scan and the `SourcePaths` test. The CS1591 probe runs on the dev host; the `a16` fix and
the gates' CI half are proven by the epic's push and corpus dispatch.

## Acceptance

A1. [test, high] `docs/dforge/gates.md` is tracked and declares gates numbered contiguously from 1, each with `Command` and `Green`, valid `Evidence` and `Tier` values, every `tools/...` path its commands name existing, and R1, R2, R3, R5, R6 and R7 each named in some gate's `Why`.
A2. [test, high] `conformance_pending.py` exits 1 and lists `<format>/<case id>: <pending>` for every pending case of a format whose conformance directory or `src/Darkraise/Imaging/Codecs/<Format>/` folder the change set touches.
A3. [test, neg, high] `conformance_pending.py` exits 0 printing `conformance pending: none` when only untouched formats carry pending marks.
A4. [test, high] `conformance_pending.py` checks every format with `--all`, with `GATES_BASE=all`, and when the base equals HEAD with neither given.
A5. [test, neg, high] `conformance_pending.py` exits 2 on a manifest that does not parse and on a format directory with no same-named folder under `src/Darkraise/Imaging/Codecs/`.
A6. [test, high] `fuzz_floor.py` exits 0 printing `fuzz floor: met` when every registered fuzz target's valid lines at HEAD sum to at least 3600 CPU-seconds with no findings.
A7. [test, neg, high] `fuzz_floor.py` exits 1 naming the target when its valid clean seconds are below 3600, when a source path changed after its campaigns, when any line at the current hash has findings, or when no line carries `sourcePaths`.
A8. [test, neg, high] `fuzz_floor.py` exits 2 when two lines share a `runId` but differ, when a counted source path has uncommitted changes, and when the register or a ledger cannot be read; and counts each `runId` once.
A9. [test, high] `run.py` writes the target's `sourcePaths` into every new ledger line.
A10. [test, high] Every non-self-test fuzz target has a `SourcePaths` entry that equals, or is a parent directory of, `tests/Darkraise.Imaging.Testing/Fuzzing/<declaring type of its Run method>.cs`, and none lists the whole `Fuzzing` directory.
A11. [test, high] `tools/ci-wait.sh --event push` reports the commit's push run when a newer dispatch run of the same commit exists, and prints the failed log of a red run.
A12. [test, high] `tools/ci-dispatch.sh corpus=true` waits for the run it started, not an older run nor a concurrent dispatch with other inputs, and exits as `ci-wait.sh` does; with `--expect-step` it exits 1 when that step did not succeed.
A13. [test, neg, high] `tools/ci-dispatch.sh` exits 2 without dispatching on a detached HEAD or when HEAD is not its branch's remote tip.
A14. [demo, high] A probe build on the dev host with one undocumented public member under `src/Darkraise/IO` and one under `src/Darkraise/Imaging/Formats` reports exactly one CS1591, at the `IO` path.
A15. [test, high] The header scan passes every current origin header and fails, naming the file, a header with a missing or reordered line or an origin whose project link `THIRD-PARTY-NOTICES.md` lacks or carries only as a prefix of a longer link.
A16. [test, confirmed] The `publish.yml` text sets package validation against `2.<n>.0` on the restore of a `v2.<n>.<p>` tag with `p > 0`, prerelease suffix or not, and on no other tag or dispatch.
A17. [demo, neg, high] On the epic's corpus dispatch, `DstAnimScmlAcceptance.a16` runs its framework-file scan and is skipped, not failed, without the modder source.
A18. [test, high] `tools/gates/src-projects.txt` lists every `src/*.csproj` tracked at the epic's head, sorted.
A20. [test, high] PNG's `tbbn0g04` decodes equal to its libpng reference under the PNG tolerance row, and `conformance/png/manifest.json` carries no `pending` mark.
A21. [test, high] The eight tracked pool flakes of §3.1 carry `Category=Timing`.
A19. [demo, high] At this epic's head, the four current fuzz targets meet the floor, and running-gates reports gates 1 to 6 green and gates 7 and 8 judged, or skipped with the reason their `Applies` does not hold.

## Riskiest assumption

That a per-path `.editorconfig` severity for CS1591 takes effect once core's `NoWarn` entry is gone, including from a
nested `.editorconfig` in a module folder: Roslyn reports CS1591 at the declaration, so path-scoped severity should
apply, but `NoWarn` and `TreatWarningsAsErrors` interact with editorconfig severities in ways this repository has not
exercised. unverified — the plan's first task verifies it, with the probe of A14, before any other work depends on it.
If it fails, decision 4's fallback is the reflection test the owner was offered.

## Review rulings

Fable, spec review round 1 (2026-11-29; report `.dforge/spec-review-2026-11-29-gates-declared-design-1-report.md`):

- Decisions 1, 4, 7 stand; one probe holding both members is enough.
- Each target's `SourcePaths` lists the files it runs, not the `Fuzzing` directory; lands before the campaigns.
- New first gate "Branch contains master"; CI gates run on a pushed branch holding the merge result.
- A ledger line counts when its own `sourcePaths` hash at HEAD equals its `codeHash`; no "newest line" rule.
- Any valid line with findings puts a target below the floor.
- Each `runId` counts once; conflicting duplicates exit 2.
- No backfill of existing ledger lines.
- `fuzz_floor.py`'s undefined cases and exit codes 0, 1, 2 defined.
- Campaign recipe `fuzz_minutes=61`; threshold stays 3600.
- A7 (now A10) restated against the declaring type's file.
- Gate "No new project" compares with a committed `tools/gates/src-projects.txt`.
- `GATES_BASE` carries a caller-named base; base equal to HEAD checks every format.
- `conformance_pending.py` exits 2 on a format without a same-named codec folder.
- Flakes: every tracked pool flake named and the failed log printed; the owner chose `Category=Timing` (decision 11).
- `ci-dispatch.sh` identifies its run without the local clock, gains `--expect-step`, checks the tip with `ls-remote`.
- Gate 6 `Applies` widened to every corpus path.
- Header scan widened to `tests/`, `samples/` and C/C++ headers; link must end at a segment boundary.
- Package validation on a per-project restore; prerelease patch tags included; A16 rated medium with a register row.
- A14 (now A17) settled: fix `a16` in this epic, following the `no-corpus` convention.
- A15 (now A19) allows gates 7 and 8 skipped with their reason.
- A16 settled and removed: module README with the `// README:<name>` marker test.
- Ordering: source-path changes land before the campaigns; later fixes repeat them.
- Undecided "task verification rule": settled by the owner's 2026-11-29 decision (decision 8), not asked.

## Critic findings

Folded into Fable's round 1: 0 Blocker, 2 High (both fixed), 13 Medium, 8 Nit.

- [High] Every target listed the whole `Fuzzing` directory, so adding a target re-fuzzed all — fixed by §3.4's source
  paths and gate 1.
- [High] A finding at the current hash still passed the floor — fixed: any valid line with findings fails.
- [Medium] Backfill and "newest line" do not survive a union-merged ledger — fixed (§3.4).
- [Medium] 60-minute campaigns clear 3600 s by under one second — fixed (`fuzz_minutes=61`).
- [Medium] Gate "No new project" vacuous after a merge, silent on failure, no allowed-exception path — fixed (committed
  list).
- [Medium] A caller-named base cannot reach the scripts — fixed (`GATES_BASE`).
- [Medium] Format-to-code mapping unenforced — fixed (exit 2; limit stated in `Why`).
- [Medium] Three flakes named of eight; gate 4's retry reread the same run — fixed (§3.1, §3.5; decision 11).
- [Medium] `ci-dispatch.sh` used the local clock and accepted any dispatch — fixed (§3.5).
- [Medium] CI gates cannot run on master; nothing ties them to the merged tree — fixed (gate 1, milestone procedure).
- [Medium] Gate 6 skipped for corpus-only changes — fixed (corpus paths).
- [Medium] Package validation at pack only, unexercisable before the release — fixed (restore) and recorded (A16).
- [Medium] Task-verification rule contradicted the owner's 2026-11-29 decision — fixed (decision 8).
- [Medium] Manifest designed only for programme epics — fixed (programme paths, decision 10).
- [Medium] PNG `tbbn0g04` makes gate 3 red at M1's close — fixed (§3.3, decision 9).
- [Nit] "Its own file is among its `SourcePaths`" uncheckable — fixed (A10).
- [Nit] Header scan narrower than decision 5; substring link match — fixed (§3.6).
- [Nit] Skipping all of `a16` dropped its framework half — fixed (§3.7).
- [Nit] A15 expected gate 7 judged on an epic with no public type — fixed (A19).
- [Nit] A16 was a question — fixed (removed; gate 8 names the README mechanism).
- [Nit] Every epic appends to the root `.editorconfig` — fixed (per-folder `.editorconfig`).
- [Nit] `fuzz_floor.py` undefined cases — fixed (§3.4).
- [Nit] "About four pool hours" assumed one pass — fixed (§3.4 ordering).
