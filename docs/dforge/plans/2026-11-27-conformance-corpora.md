# Conformance corpora Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A conformance harness in the portable suite that decodes every case of a public corpus through `CodecRegistry` and compares it bit-exact with a native reference's output, proven on PngSuite against libpng, with the corpus in Git LFS fetched by the ghr pool into a host cache.

**Architecture:** Test-support types in `tests/Darkraise.Imaging.Testing` (`PamFile`, `ConformanceManifest`, `ConformanceGates`, `ConformanceRunner`) hold all verdict logic behind a seam; a thin xUnit theory in `tests/Darkraise.Tests` maps their verdicts. A Python generator (`tools/conformance/generate.py`) with a small libpng C program runs only on the pool from a `ci.yml` dispatch input and uploads an artifact that a session commits with git-lfs. The pool job fetches commit-gate LFS objects listed by `register.json` into a persistent cache; a second dispatch input triages the old corpora once.

**Tech Stack:** .NET 10, C#, xUnit v3 on Microsoft Testing Platform, System.Text.Json source generation, Python 3 standard library, C with libpng 1.6, Git LFS, GitHub Actions on the ghr pool.

**Spec:** docs/dforge/specs/2026-11-27-conformance-corpora-design.md

**Execution:** inline — `claude --model opus --effort high` — highest task total 7 (Tasks 1, 5, 6 and 8) needs the Opus row

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** the plan, the spec and both registers are committed on `master` in the primary checkout first (`git add -f`), so `git status --short` is empty there; then `git worktree add ../darkraise-framework-conformance-corpora -b feat/conformance-corpora master` (spec `Worktree: worktree`); nothing builds locally; Task 1 installs git-lfs on the host and runs `git lfs install --local --skip-smudge` inside this worktree

**Plan review:** 2026-11-27 — dforge:judge-opus — executability 12 / coherence 14 / coverage 18 / assumptions 13 (round 1)

## Global Constraints

- No build or test runs on the dev host (CLAUDE.md "CI"), the Python tool tests included. Every check is a push of `feat/conformance-corpora` or a dispatch on it, read with `tools/ci-wait.sh` (push runs; exit 0 green, 1 a job failed, 3 a hosted job, 2 no run) or the Dispatch wait of Contracts. A run's per-test failures are in the Summary step log: `gh api repos/{owner}/{repo}/actions/jobs/<job id>/logs`.
- Pushes go to `feat/**` only, each prefixed `ALLOW_PUSH=1`: `feat/conformance-corpora` and the throwaway `feat/lfs-upload-probe` (Task 1). A throwaway branch is cut from the plan branch's head, never merged, and deleted afterwards locally and with `ALLOW_PUSH=1 git push origin --delete <branch>`. Never push `master` or a tag. Never rewrite a pushed commit. Never set `lfs.allowincompletepush`.
- Every check is a push, so a task commits before each push: Step 2's push carries the test commit, Step 4's the implementation.
- The work happens in `../darkraise-framework-conformance-corpora` on `feat/conformance-corpora`; the primary checkout stays on `master` and is touched only at the merge (Finish: merge).
- The PngSuite pin: `http://www.schaik.com/pngsuite/PngSuite-2017jul19.tgz`, 68,521 bytes, SHA-256 `0294b244c95a8342c01b00010cf34abdcabc7c6a34fd0fe1bd963917537bfdc8`, 176 PNG files of which 14 are `x*`; licence "Permission to use, copy, modify and distribute these images for any purpose and without fee is hereby granted. (c) Willem van Schaik, 1996, 2011."
- No project references libpng or any native library; `png_reference.c` is compiled only by `generate.py` on a runner (spec A17). `src/Darkraise` is not changed except by a Task 8 `fix(png)` commit (spec §1).
- The push run keeps `--filter-not-trait "Category=Timing" --filter-not-trait "Category=Corpus"`, `--minimum-expected-tests 4000` and `--timeout 3600s`; no test is removed and no new exclusion trait is added.
- Every sample is compared, colour under zero alpha included; a deviation from libpng is a `pending` mark, never a mask or a tolerance (spec Decisions).
- `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended` hold in `Darkraise.Imaging.Testing`; JSON goes through `ImagingTestingJsonContext` (source generation, AOT-compatible project).
- Commit messages: `<type>(<scope>): <subject>`, type one of feat|fix|docs|style|refactor|test|chore|perf, subject ≤50 chars, imperative, no attribution lines. `docs/dforge/` is git-ignored: `git add -f` there.
- Comments only where the why is non-obvious; never reference the task, the row or the review.
- The spec's `## Review rulings` (Fable rounds 1 and 2) are binding where they refine §3.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>`, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Dispatch wait** — after `gh workflow run ci.yml --ref feat/conformance-corpora -f <input>=<value>`: wait 15 s, then `run=$(gh run list --workflow ci.yml --branch feat/conformance-corpora --event workflow_dispatch --limit 1 --json databaseId --jq '.[0].databaseId')` and `gh run watch "$run" --interval 30 --exit-status` (exit 0 green). Artifacts: `gh run download "$run" -n <name> -D <dir>`.
- **`tools/ci-tool-check.sh <spec>...`** — each `<spec>` is `<command>`, `<command>=<apt package>`, or `pkg:<module>=<apt package>` (checked with `pkg-config --exists <module>`). Exit 0 when all are present; for a missing one with `sudo -n true` succeeding it runs `sudo apt-get update` once and `sudo apt-get install -y --no-install-recommends <package>`, then re-checks; otherwise prints `::error::<command or module> is not installed on the runner host and the job cannot sudo; install it there once.` and exits 1 after checking every spec.
- **Persistence probe** — the cache directory `${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}`; marker file `<cache>/.persistence-marker` holding the run id; log line `persistence: marker from run <id> found on <hostname>` or `persistence: no earlier marker on <hostname>`.
- **`references` input** — `ci.yml` `workflow_dispatch` input, `type: string`, default `''`; value `<format>` or `<format>:verify`, matching `^[a-z0-9-]+(:verify)?$`, `<format>` naming `tests/assets/verification/conformance/<format>/source.json`; passed to steps only through `env: REFERENCES: ${{ inputs.references }}`. Job id `references`, `runs-on: [self-hosted, homelab, darkraise-linux]`, `timeout-minutes: 15`, `if: github.event_name == 'workflow_dispatch' && inputs.references != ''`. Artifact `conformance-<format>`.
- **`corpus` input** — `ci.yml` `workflow_dispatch` input, `type: boolean`, default `false` (declared in Task 5 with the concurrency group that names it; wired in Task 9), passed to `portable-tests.yml` as input `corpus` (`type: boolean`, default `false`) by `corpus: ${{ github.event_name == 'workflow_dispatch' && inputs.corpus && inputs.references == '' }}`; ignored when `references` is set.
- **Pool gate expressions** — `portable-tests.yml` Test step `env: DARKRAISE_CONFORMANCE_GATES: ${{ inputs.corpus && 'commit,nightly,milestone' || 'commit' }}`; LFS include `$(python3 tools/lfs-include.py ${{ inputs.corpus && '--all' || '--gate commit' }})`. Task 6 writes them with the `corpus` input of `portable-tests.yml` already declared (default `false`), so Task 9 adds only the `ci.yml` wiring and the corpus step.
- **Plugin scripts** — `scripts/register` is `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.2.0/scripts/register`.
- **Concurrency group** — `ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}`.
- **Portable skip** — `ci.yml`'s `portable` job: `if: github.event_name != 'workflow_dispatch' || inputs.references == ''`.
- **`source.json`** — `tests/assets/verification/conformance/<format>/source.json`: `{ "url", "sha256", "size", "version", "origin", "licence", "member": "<glob over archive member names>" }`. PNG: url and sha256 of the pin, size 68521, version `2017-07-19`, origin `PngSuite, Willem van Schaik`, member `*.png`.
- **`png_reference`** — `png_reference <in.png> <out.pam>`: exit 0 and a complete PAM written after `png_read_end`; exit 2 and libpng's message on stderr on `png_error`; `png_reference --version` prints `png_get_libpng_ver` and exits 0.
- **`generate.py`** — `tools/conformance/generate.py`; `def main(argv: list[str]) -> int` (the script ends `sys.exit(main(sys.argv[1:]))`; messages go to `sys.stdout`/`sys.stderr` so tests capture them with `contextlib.redirect_stdout`/`redirect_stderr`); formats table `FORMATS = {"png": {"source": "png_reference.c", "pkg_config": "libpng", "apt": "libpng-dev"}}`. `generate.py <format> --tools` prints `cc=gcc pkg-config=pkg-config pkg:<module>=<apt> python3 curl git-lfs` (one line, space-separated, the `tools/ci-tool-check.sh` spec form). `generate.py <format> <out-dir> [--carry-from <dir>] [--root <dir>] [--reference-tool <exe>]` exit 0 on success, 1 on a refused archive, an aborted case, or a failed fallback, with `<out-dir>` absent on failure; refusal message `archive sha256 <got> does not match the pin <want>`; abort message `::error::reference tool failed on <case>: exit <n>: <stderr>`. `<out-dir>` must not exist beforehand (exit 1 `out-dir exists: <path>`); the build tree is `tempfile.mkdtemp(dir=<out-dir's parent>)`, so the final `os.replace` stays on one filesystem. The archive cache file is `<cache>/<sha256>.<archive extension>`; its hash is checked on every read, and a cached file that fails the pin is deleted and fetched again. `generate.py <format> --verify <generated-dir> <committed-dir>` exit 0 when no strict difference, 1 listing `differs: <relative path or case id/field>` per strict difference; notices `::notice::<case id> referenceMessage differs` and `::notice::reference block differs: <field>`.
- **Manifest** — `tests/assets/verification/conformance/<format>/manifest.json`, schema of spec §3.2: `schemaVersion` 1, `format`, `toleranceId`, `reference` { `library`, `version`, `compiler`, `os`, `canonical` = `rgba16` }, `cases` [ { `id`, `input`, `sha256`, `outcome` = `decode`|`refuse`, `reference`? , `referenceMessage`?, `pending`? } ], cases sorted by `id`, JSON written with 2-space indent and a trailing newline.
- **PAM** — `P7\nWIDTH <w>\nHEIGHT <h>\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n` then big-endian 16-bit samples.
- **`PamFile.Read(string path)`** — `tests/Darkraise.Imaging.Testing/PamFile.cs`, `public static class PamFile`, returns the testing `PixelBuffer` (4 channels, `BitDepth.Sixteen`); throws `InvalidDataException` whose message names the offending field (`DEPTH`, `MAXVAL`, `TUPLTYPE`, `WIDTH`, `HEIGHT`, a missing `ENDHDR`, or a short sample block).
- **`ReferenceBasis.Native`** — new member of `ReferenceBasis`; `tolerances.json` basis string `native`.
- **`ConformanceManifest.Load(string path)`** — `tests/Darkraise.Imaging.Testing/ConformanceManifest.cs`: `public sealed record ConformanceManifest(int SchemaVersion, string Format, string ToleranceId, ConformanceReference Reference, IReadOnlyList<ConformanceCase> Cases)`, `public sealed record ConformanceCase(string Id, string Input, string Sha256, string Outcome, string? Reference, string? ReferenceMessage, string? Pending, string ToleranceId)` (the manifest's `toleranceId` copied into every case). Parsed through `ImagingTestingJsonContext`.
- **`ConformanceGates`** — `tests/Darkraise.Imaging.Testing/ConformanceGates.cs`: `public abstract record ConformanceGates` with `All`, `Only(IReadOnlySet<AssetGate> Gates)`, `Unknown(string Name)`; `static ConformanceGates Parse(string? value)` per spec §3.6.
- **`ConformanceManifestCheck.Check(string verificationRoot, string repositoryRoot)`** — `tests/Darkraise.Imaging.Testing/ConformanceManifestCheck.cs`, returns `IReadOnlyList<string>` problems (empty when clean), one per rule, each containing: `schemaVersion`, `duplicate id <id>`, `missing file <relative path>`, `unnamed file <relative path>`, `decode row <id> has no reference`, `refuse row <id> has a reference`, `no depth-16 tolerance row <toleranceId>`, `no register asset conformance.<format>`, `bad pending <value>`; it reads `<verificationRoot>/conformance/*/manifest.json`, `<verificationRoot>/tolerances.json`, `<verificationRoot>/register.json` and register files under `<repositoryRoot>/docs/dforge/registers`.
- **`ConformanceRunner.Evaluate(CodecRegistry registry, ConformanceCase row, string formatDirectory, ToleranceTable tolerances, AssetGate gate, ConformanceGates gates)`** — returns `ConformanceVerdict`: `public abstract record ConformanceVerdict` with `Pass`, `Skip(string Reason)`, `Fail(string Message)`. Messages: `unknown gate <name> in DARKRAISE_CONFORMANCE_GATES`; `gate <gate lower case> not selected`; `LFS object not fetched: <relative file>` (skip) and `LFS object missing: <relative file>` (fail); `size <w>x<h> differs from the reference's <w>x<h>`; `sample differs at (<x>, <y>) channel <c>: <actual> vs <expected>; max delta <m>, mean delta <d>`; `<case> now matches the reference: remove its pending mark and close <pending>`; skip `pending <pending>: <the failure message>`.
- **`tools/lfs-include.py [--register <path>] (--gate <g>)... | --all`** — prints one line: comma-joined `tests/assets/verification/<pathGlob>` of the matching `storage: lfs` assets in register order, or an empty line when none match; exit 0; exit 2 on bad usage.
- **LFS setup log line** — `lfs: <n> objects downloaded into <cache> on <hostname>`.
- **Env vars** — `DARKRAISE_CONFORMANCE_GATES` (set by workflows), `DARKRAISE_LFS_CACHE`, `DARKRAISE_CONFORMANCE_CACHE` (runner environment only, never set by a workflow).
- **Register rows** — this spec's register `docs/dforge/registers/2026-11-27-conformance-corpora.md`; a `pending` value is `docs/dforge/registers/2026-11-27-conformance-corpora.md#<row>`.

## Assumptions (evidence)

- GitHub's LFS batch API serves downloads for this repository despite the billing failure — download request for `lfs-smoke.bin` returned 200, object SHA-256 matched (2026-11-27).
- `origin/master`'s `ci.yml` declares `workflow_dispatch` — `git show origin/master:.github/workflows/ci.yml` (2026-11-27). Whether a dispatch with `--ref feat/conformance-corpora` accepts an input only the branch's `ci.yml` declares is unverified — Task 1 verifies it.
- The pool hosts have, or let a job install, git-lfs, cc, pkg-config and libpng headers — unverified — Task 1 verifies it.
- LFS uploads for this repository succeed while billing fails — unverified — Task 1 verifies it on `feat/lfs-upload-probe`.
- An artifact uploaded from the pool can be downloaded with `gh run download` while billing fails — unverified — Task 1 verifies it.
- The runners keep `$HOME` between jobs — unverified — Task 1's persistence probe and Task 6's two runs verify it (spec Decision 8: a miss stops the run for an owner host directory).
- `CodecRegistry` wraps a codec's non-format exception in `CodecFaultException` and passes `IOException` through — `src/Darkraise/Imaging/Codecs/CodecRegistry.cs:296-308` (read 2026-11-27).
- The testing `PixelBuffer` stores 16-bit samples low byte first — `tests/Darkraise.Imaging.Testing/PixelBuffer.cs:41-45` (Fable round 1, ruling 16).
- `ImagingAssemblyTests` runs `CheckCompleteness` over the real `register.json`, so a new asset needs a matching file in the same commit — `tests/Darkraise.Tests/Imaging/Architecture/ImagingAssemblyTests.cs:58`.
- The pool runs `python3 -m unittest discover -s tools/tests -v` before the build — `.github/workflows/portable-tests.yml` "Tool tests" step; git is on the pool (it checks out).
- `ConvertingSink`'s 8-to-16-bit widening is `v * 257` and leaves colour under zero alpha unchanged — `src/Darkraise/Imaging/Pixels/PixelConverter.cs:123` (`SampleDepth.Expand8To16`), `src/Darkraise/Imaging/Pixels/SampleDepth.cs:5` (read 2026-11-27).
- PngSuite's facts — fetched over HTTP 2026-11-27 (`sha256sum`, `tar -tzf | rg -c`).
- Plan review round 1 scored executability 12 and assumptions 13 (borderline): all 9 Important and 7 Minor findings are fixed in this plan; no second round runs, since no finding was Critical and no score was 8 or below.
- The full suite last passed in 344 s and 366 s (`.dforge/suites.tsv`, register-sweep-1), above the 300 s fast-suite bar, so the Task check is rule 4.

## Task index

1. Pool probe: tool check, dispatch input, artifact, cache and LFS upload
2. PAM reader and the native tolerance basis
3. Conformance runner with gates, manifest and verdicts
4. Reference generator for PngSuite
5. Generator job in CI
6. Commit-gate LFS on the pool
7. PngSuite corpus committed in LFS
8. Conformance theory over PngSuite
9. Verify dispatch and old-corpus triage
10. Conformance docs and the native-reference guard

---

### Task 1: Pool probe: tool check, dispatch input, artifact, cache and LFS upload

**Files:**
- Create: `tools/ci-tool-check.sh`
- Create: `tools/tests/test_ci_tool_check.py`
- Modify: `.github/workflows/ci.yml` (`on.workflow_dispatch.inputs`, new `references` job)

**Interfaces:**
- Produces: `tools/ci-tool-check.sh` (Contracts), the `references` input and job skeleton (Contracts), the Persistence probe (Contracts).

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_ci_tool_check.py::test_present_tools_exit_zero` (unit): given a temp `PATH` dir holding executable stubs `cc` and `pkg-config` (the latter exiting 0 for `--exists libpng`), runs `tools/ci-tool-check.sh cc=gcc pkg:libpng=libpng-dev` with that `PATH` plus `/usr/bin:/bin`, asserts exit 0 and no `::error::` line; fails today because the script does not exist.
- `tools/tests/test_ci_tool_check.py::test_missing_tool_without_sudo_errors` (unit): `PATH` with a `sudo` stub exiting 1 and no `zz-missing`, runs `ci-tool-check.sh zz-missing=zz-pkg`, asserts exit 1 and stdout contains exactly `::error::zz-missing is not installed on the runner host and the job cannot sudo; install it there once.`; fails today (no script).
- `tools/tests/test_ci_tool_check.py::test_missing_tool_with_sudo_installs` (unit): a `sudo` stub that appends its arguments to a log file, exits 0, and, when its arguments end with `zz-pkg`, creates an executable `zz-missing` in the stub dir (standing in for the install), asserts exit 0 and the log holds `apt-get install -y --no-install-recommends zz-pkg`; fails today (no script).

- [ ] **Step 2: Run test to verify it fails**

In the worktree: `apt-get install -y git-lfs` on the dev host (owner-approved, spec Decision 4), then `git lfs install --local --skip-smudge` (it writes this repository's shared `.git/config` and `.git/hooks` only; `git config --global --get filter.lfs.clean` stays empty); `git lfs version` prints a version. Commit (`test(ci): pin the runner tool check`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, the three `test_ci_tool_check` tests fail at the Tool tests step.

- [ ] **Step 3: Implement**

1. `tools/ci-tool-check.sh` per Contracts (`set -euo pipefail`, executable bit, `#!/usr/bin/env bash`, a usage line on no arguments with exit 2). It checks every spec before exiting, so one run names every missing tool.
2. `ci.yml`: add the `references` input (Contracts) and the `references` job (Contracts: runs-on, timeout, if). Steps for this task: checkout (`lfs: false`); validate `REFERENCES` from `env:` against `^[a-z0-9-]+(:verify)?$` (failing with `::error::bad references value`); `tools/ci-tool-check.sh cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev python3 curl git-lfs`; the Persistence probe (Contracts) — read and log the earlier marker, then write this run's id; write `probe.txt` holding the host name and `git lfs version` and upload it with `actions/upload-artifact@v4` as `conformance-probe` (`retention-days: 7`). The `source.json` directory check of the value lands in Task 5 with the first `source.json`.
3. The concurrency group and the portable skip are Task 5's; this task leaves the `portable` job and the group untouched.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(ci): add the runner tool check and probe`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0.
Then `gh workflow run ci.yml --ref feat/conformance-corpora -f references=png` and the Dispatch wait; expected exit 0, the job log shows the tool check passing (or installing) and a `persistence:` line; `gh run download "$run" -n conformance-probe -D <scratch>` yields `probe.txt`. Dispatch once more and expect `persistence: marker from run <first id> found on <host>` when the same host takes it (record both host names).
LFS upload probe: `git switch -c feat/lfs-upload-probe`; add one PngSuite case (download the pinned archive into the scratchpad, check its SHA-256, extract `basn0g01.png`) as `tests/assets/verification/conformance/png/cases/basn0g01.png` with a temporary `.gitattributes` line `tests/assets/verification/conformance/*/cases/** filter=lfs diff=lfs merge=lfs -text`; `git lfs ls-files` lists it; commit with the subject `test(lfs): probe an upload` and body `[skip ci]`; `ALLOW_PUSH=1 git push origin HEAD:feat/lfs-upload-probe`; expected: the push succeeds, and a batch API download request for the object's oid (as spec §2's `lfs-smoke.bin` check) returns 200 and a body whose SHA-256 is the oid. Then `git switch feat/conformance-corpora`, `git branch -D feat/lfs-upload-probe`, `ALLOW_PUSH=1 git push origin --delete feat/lfs-upload-probe`.
Stop rule: a refused dispatch input, a tool the job could not install, a refused artifact upload or download, or a refused LFS upload (report the pre-push hook's error text verbatim) stops the run for the owner; a missing persistence marker on a second run on the same host stops it for an owner host directory (spec Decision 8).

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4. Record in the task report: both run ids, the host names, the persistence lines, the LFS upload result.

### Task 2: PAM reader and the native tolerance basis

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/PamFile.cs`
- Modify: `tests/Darkraise.Imaging.Testing/ToleranceTable.cs` (`ReferenceBasis`)
- Create: `tests/Darkraise.Tests/Imaging/Conformance/PamFileTests.cs`

**Interfaces:**
- Produces: `PamFile.Read`, `ReferenceBasis.Native` (Contracts).

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

- `PamFileTests.cs::Reads_a_16_bit_RGB_ALPHA_file` (unit): given a 2×1 PAM written to a temp file with the Contracts header and samples `12 34 00 00 FF FF 00 01` then `00 02 00 03 00 04 00 05`, asserts `Width` 2, `Height` 1, `Channels` 4, `Depth` `BitDepth.Sixteen`, `SampleAt(0,0,0)` = 0x1234, `SampleAt(0,0,3)` = 0x0001, `SampleAt(1,0,3)` = 0x0005; fails today because `PamFile` does not exist.
- `PamFileTests.cs::Refuses_a_header_it_does_not_read` (unit, theory): rows `DEPTH 3`, `MAXVAL 255`, `TUPLTYPE RGB`, no `ENDHDR`, a sample block one byte short; asserts `InvalidDataException` whose message contains `DEPTH`, `MAXVAL`, `TUPLTYPE`, `ENDHDR` and `samples` respectively; fails today (no type).
- `PamFileTests.cs::Native_is_a_tolerance_basis` (unit): `ToleranceTable.Load` of a temp file with one row `{ "id": "conformance/x", "depth": 16, "basis": "native", "maxPerChannelDelta": 0, "meanDelta": 0 }` returns `For("conformance", "x", BitDepth.Sixteen).Basis` = `ReferenceBasis.Native`; fails today with `ArgumentException` from `Enum.Parse`.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(imaging): pin the PAM reader`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, the build fails on the missing `PamFile` (or, with a stub type, the three tests fail).

- [ ] **Step 3: Implement**

1. `PamFile.Read`: parse the header lines exactly as Contracts, in that order, requiring `DEPTH 4`, `MAXVAL 65535`, `TUPLTYPE RGB_ALPHA`, positive `WIDTH`/`HEIGHT`; read `w*h*8` bytes and store each big-endian sample into the testing `PixelBuffer` in its own byte order (`PixelBuffer.Allocate(w, h, 4, BitDepth.Sixteen)`). Messages name the field (`samples` for a short block).
2. `ReferenceBasis` gains `Native` after `Analytic`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(imaging): read PAM references`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 3: Conformance runner with gates, manifest and verdicts

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/ConformanceManifest.cs`
- Create: `tests/Darkraise.Imaging.Testing/ConformanceGates.cs`
- Create: `tests/Darkraise.Imaging.Testing/ConformanceRunner.cs`
- Modify: `tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs`
- Create: `tests/Darkraise.Tests/Imaging/Conformance/ConformanceRunnerTests.cs`

**Interfaces:**
- Consumes: `PamFile.Read`, `ReferenceBasis.Native` (Contracts).
- Produces: `ConformanceManifest.Load`, `ConformanceCase`, `ConformanceGates`, `ConformanceRunner.Evaluate`, `ConformanceVerdict` and its messages (Contracts).

**Items:** 1

**Depends on:** Task 2

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

All in `ConformanceRunnerTests.cs` (unit, no LFS, no environment variable, no `Category=Corpus` trait). Fixture: a temp format directory with `cases/ok.png` (encoded with `PngFixture.Encode(2, 2, 8, 6, false, samples)`, 2×2 RGBA8 of four distinct pixels, one with alpha 0 and non-zero colour), `references/ok.pam` written from the same pixels as RGBA16 (`v * 257`), `references/off.pam` equal to `ok.pam` except pixel (1, 0) channel 2, one step higher, `cases/ptr.png` and `references/ptr.pam` holding the text `version https://git-lfs.github.com/spec/v1\n`; a temp `tolerances.json` with `conformance/t0` (max 0) and `conformance/t1` (max 1) at depth 16. Registries via `CodecRegistry.CreateDefault()` and via a builder over stub `IImageCodec`s that sniff any input and throw `MalformedFileException`, `IndexOutOfRangeException` or `IOException` from `Decode`.
- `Decode_row_matches_bit_exact` — `ok` row, `t0`, gates `All`: `Pass`; the same row against `off.pam`: `Fail` with exactly `sample differs at (1, 0) channel 2: <v> vs <v+1>; max delta 1, mean delta <1/16 formatted as ImageCompare's MeanDelta>` (the test computes `<v>` from the fixture); against `off.pam` with `t1`: `Pass`; a `decode` row with the `MalformedFileException` stub and no `pending`: `Fail` (A2).
- `Colour_under_zero_alpha_is_compared` — a reference differing only in the colour of the alpha-0 pixel: `Fail` (A2).
- `Size_mismatch_names_both_sizes` — a 1×1 reference: `Fail("size 2x2 differs from the reference's 1x1")` (A2).
- `Missing_tolerance_row_fails` — `toleranceId` `conformance/none`: `Fail` (A2).
- `Refuse_row_passes_only_on_a_typed_refusal` — `refuse` row: `MalformedFileException` stub → `Pass`; default registry decoding `ok.png` → `Fail`; `IndexOutOfRangeException` stub (registry wraps as `CodecFaultException`) → `Fail`; `IOException` stub → `Fail` (A3).
- `Gates_select_and_fail_pointers` — `Parse("commit")` with gate `Commit` on the `ptr` row: `Fail("LFS object missing: cases/ptr.png")`; with gate `Nightly`: `Skip("gate nightly not selected")`; `Parse("comit")`: `Unknown`, every row `Fail("unknown gate comit in DARKRAISE_CONFORMANCE_GATES")`; `Parse("commit,")`: `Unknown("")` (A4).
- `No_gate_skips_pointers` — `Parse(null)` and `Parse("")` and `Parse("  ")` return `All`; the `ptr` row: `Skip("LFS object not fetched: cases/ptr.png")` (A5).
- `Pending_rows` — `ok` row with `pending` `docs/dforge/registers/x.md#5`: matching → `Fail` starting `ok now matches the reference`; against `off.pam` → `Skip` starting `pending docs/dforge/registers/x.md#5:`; `refuse`+pending with the default registry decoding → `Skip`; `decode`+pending with the `MalformedFileException` stub → `Skip` starting `pending docs/dforge/registers/x.md#5:`; `IndexOutOfRangeException` stub → `Fail`; `IOException` stub → `Fail`; a pending row whose reference is truncated PAM → `Fail` (A6).
- `Manifest_loads_cases_with_the_tolerance_id` — a temp manifest of two cases: `Load` returns them with `ToleranceId` copied into each (contract for Task 8).
Each fails today because the types do not exist.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(imaging): pin the conformance verdicts`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, build fails on the missing types.

- [ ] **Step 3: Implement**

1. `ConformanceManifest`: DTOs added to `ImagingTestingJsonContext` (`[JsonSerializable(typeof(ConformanceManifestFile))]`), `Load` maps them to the Contracts records; it throws `InvalidDataException` on a missing required field.
2. `ConformanceGates.Parse`: null/empty/whitespace → `All`; split on `,`, trim, exact lower-case names → `Only`; the first other element (empty included) → `Unknown(name)`.
3. `ConformanceRunner.Evaluate`, in the order of spec §3.6: unknown gate; gate not selected; pointer check of `input` and `reference` (fail with `Only`, skip with `All`); the decode, the only call inside the classifying `try`: `registry.DecodeToBuffer(ByteSource.FromFile(input), target: PixelFormat.Rgba16)` copied row by row into a testing `PixelBuffer`; reference read and tolerance lookup outside the `try` (any exception there → `Fail`); size check; `ImageCompare.Diff`; first differing sample found by the runner. Outcome table: decode row + match → `Pass`; mismatch, or a `FileFormatException` that is not `CodecFaultException` → disagreement; `refuse` row + such exception → `Pass`; `refuse` row + successful decode → disagreement; `CodecFaultException` or a non-`FileFormatException` → `Fail` always. A disagreement is `Fail` without `pending` and `Skip("pending <p>: <message>")` with it; a `Pass` with `pending` becomes the "now matches" `Fail`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(imaging): add the conformance runner`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 4: Reference generator for PngSuite

**Files:**
- Create: `tools/conformance/generate.py`
- Create: `tools/conformance/png_reference.c`
- Create: `tests/assets/verification/conformance/png/source.json`
- Create: `tools/tests/test_conformance_generate.py`

**Interfaces:**
- Produces: `generate.py`, `png_reference`, `source.json`, the Manifest (Contracts).

**Items:** 1

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

All in `tools/tests/test_conformance_generate.py` (unit). Fixture: a temp `--root` with `fx/source.json` naming a `file://` tgz built in the test holding `a.png`, `b.png`, `x.png` (arbitrary bytes), and a stub `--reference-tool` (a Python script) that writes a 1×1 PAM and exits 0 for `a`/`b`, prints `bad crc` to stderr and exits 2 for `x`, and answers `--version` with `9.9.9`; the tests import the module and call `generate.main([...])` with captured streams, after adding an `fx` entry to its `FORMATS` dict (`{"source": "unused.c", "pkg_config": "none", "apt": "none"}`); each test sets `DARKRAISE_CONFORMANCE_CACHE` to its own temp directory (`unittest.mock.patch.dict(os.environ, ...)`).
- `test_refuses_a_mismatched_archive` — `source.json` sha256 of other bytes: exit 1, stderr contains `does not match the pin`, `<out-dir>` absent (A9).
- `test_writes_a_sorted_manifest` — exit 0; `manifest.json` cases ids `a, b, x` in order, each `sha256` the hex of its input, `a` and `b` `outcome` `decode` with `reference` `references/<id>.pam`, `x` `refuse` with `referenceMessage` `bad crc`; `reference.version` `9.9.9`, `canonical` `rgba16`, `compiler` and `os` non-empty (A10).
- `test_carries_pending_marks` — `--carry-from` a dir whose manifest has `b` with `pending` `docs/dforge/registers/r.md#3` and a dropped id `z` with a mark: output keeps `b`'s mark and has no `z` (A10).
- `test_aborts_on_an_unexpected_exit` — the stub exits 139 for `b`: exit 1, stdout/stderr contains `::error::reference tool failed on b: exit 139`, `<out-dir>` absent (A10).
- `test_falls_back_to_committed_cases` — URL `file:///nonexistent`, `--carry-from` holding the three cases and a manifest with their hashes: exit 0 and a notice naming the fallback; one hash altered: exit 1 (A10).
- `test_verify_reports_strict_and_notice_differences` — two generated dirs equal but for one `referenceMessage` and the `reference.os`: exit 0 with two `::notice::` lines; one reference PAM byte changed: exit 1 listing `differs: references/a.pam` (A10).
- `test_cache_is_keyed_by_hash` — a cache file `<sha>.tgz` holding other bytes is replaced by a fresh fetch and the run succeeds; `<out-dir>` existing beforehand: exit 1 `out-dir exists`.
- `test_tools_line_for_png` — `main(["png", "--tools"])` prints exactly `cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev python3 curl git-lfs`.
Each fails today because `generate.py` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(conformance): pin the reference generator`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, the seven tests fail at the Tool tests step.

- [ ] **Step 3: Implement**

1. `png_reference.c` per Contracts: `png_create_read_struct` with a `setjmp` error path that prints libpng's message (the error callback stores it) and exits 2; `png_set_expand`, `png_set_expand_16`, `png_set_gray_to_rgb`, `png_set_add_alpha(png, 0xFFFF, PNG_FILLER_AFTER)`, `png_set_interlace_handling`, `png_read_update_info`, `png_read_image` into a malloc'd buffer, `png_read_end`, then write the PAM header and rows (already big-endian). A bad argument count prints usage and exits 64.
2. `generate.py`: `argparse` with the three Contracts forms; download with `curl --fail --max-time 120 -o` (or `urllib` for `file://`) into `${DARKRAISE_CONFORMANCE_CACHE:-$HOME/.cache/darkraise-conformance}`; SHA-256 and size check; `tarfile` extraction of members matching `member` (basename) into a `tempfile.mkdtemp(dir=<out-dir's parent>)` tree; compile `cc -O2 -o <tmp>/png_reference png_reference.c $(pkg-config --cflags --libs libpng)` unless `--reference-tool`; run per case with a 60 s timeout; manifest per Contracts (`compiler` = first line of `cc --version`, or `n/a` with `--reference-tool`; `os` = `PRETTY_NAME` of `/etc/os-release`); `os.replace` the temp tree onto `<out-dir>` at the end. `--verify` compares per Contracts.
3. `source.json` for PNG per Contracts.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(conformance): add the reference generator`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 5: Generator job in CI

**Files:**
- Modify: `.github/workflows/ci.yml` (`concurrency`, `portable` job `if`, `references` job steps)
- Modify: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: `tools/ci-tool-check.sh`, `generate.py`, the `references` input (Contracts).
- Produces: artifact `conformance-png` (Contracts), the Concurrency group and Portable skip (Contracts).

**Items:** 1

**Depends on:** Task 1, Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::WorkflowTests`**

- `test_concurrency_group_separates_events` (extended): the group equals the Contracts string exactly; fails today (group lacks the inputs).
- `test_references_job_runs_only_on_the_pool_from_a_dispatch` (new): the `references` job's `runs-on` names `self-hosted`, `homelab`, `darkraise-linux`, its `if:` is the Contracts condition, `timeout-minutes: 15`; fails today (no `timeout-minutes`/condition form).
- `test_references_value_only_through_env` (new): no `run:` line of the job contains `inputs.references`; an `env:` maps `REFERENCES: ${{ inputs.references }}`; a step validates the value against the Contracts pattern and the `source.json` directory; fails today (no directory check).
- `test_references_uploads_before_it_verifies` (new): the `upload-artifact` step precedes the step that runs `--verify`; that step fails only when the value ends `:verify` (its script exits non-zero only under a `*:verify` branch) and, with no committed manifest, fails for `:verify` and is skipped otherwise; the LFS fetch and `--carry-from` are conditioned on `manifest.json` existing; fails today (no such steps).
- `test_portable_is_skipped_in_a_references_dispatch` (new): the `portable` job's `if:` equals the Contracts Portable skip; fails today.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(ci): pin the reference generator job`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, the new and extended workflow tests fail.

- [ ] **Step 3: Implement**

1. Concurrency group and Portable skip per Contracts; declare the `corpus` input here (Contracts), unused until Task 9.
2. The `references` job, replacing Task 1's probe artifact (keep the Persistence probe step): validate `REFERENCES` (pattern and `tests/assets/verification/conformance/$format/source.json`); split `format` and `mode`; tool check over `python3 tools/conformance/generate.py "$format" --tools`; when `conformance/$format/manifest.json` exists: tool check for git-lfs, `git lfs install --local --skip-smudge`, the `lfs.storage` line of Contracts, `git lfs pull --include "tests/assets/verification/conformance/$format/**"`, else log `no committed corpus: first generation`; generate into `$RUNNER_TEMP/gen1` and `$RUNNER_TEMP/gen2` (with `--carry-from` the committed dir when it has a manifest), `diff -r` them; upload `gen1` as `conformance-$format`; then the verify step: with a committed manifest run `--verify` and, in plain mode, print its output as notices and exit 0, in `:verify` mode exit with its status; with none, exit 1 with `::error::no committed corpus to verify` in `:verify` mode only.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(ci): run the reference generator`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0.
Then `gh workflow run ci.yml --ref feat/conformance-corpora -f references=png` and the Dispatch wait: expected exit 0, log `no committed corpus: first generation`, the two generations identical, artifact `conformance-png` with 176 `cases/*.png`, a `references/<id>.pam` for each `decode` case, every `x*` case among the `refuse` rows (libpng may refuse others too), `manifest.json` naming libpng's version (A13 first half). An `x*` case libpng decodes is recorded as `decode` and accepted: the manifest follows libpng. Keep the run id for Task 7. A crash of `png_reference` on a case stops the run for the owner (it would be a harness or libpng fault, not a codec one).

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 6: Commit-gate LFS on the pool

**Files:**
- Create: `tools/lfs-include.py`
- Create: `tools/tests/test_lfs_include.py`
- Modify: `.github/workflows/portable-tests.yml` (Linux and macOS jobs: LFS setup, test step env)
- Modify: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: `tools/ci-tool-check.sh` (Contracts).
- Produces: `tools/lfs-include.py`, the LFS setup log line, `DARKRAISE_CONFORMANCE_GATES=commit` on the push run (Contracts).

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_lfs_include.py::test_commit_gate_globs` (unit): a fixture register of four assets (`git`/`commit`, `lfs`/`commit` glob `a/**`, `lfs`/`nightly` glob `b/*.psd`, `lfs`/`commit` glob `c/*.dfp`), `--register <fixture> --gate commit` prints `tests/assets/verification/a/**,tests/assets/verification/c/*.dfp`; `--gate commit --gate nightly` adds `b`'s in register order; `--all` prints all three LFS globs; a register with no match prints an empty line, exit 0; no `--gate` and no `--all`: exit 2 (A11). Fails today (no script).
- `tools/tests/test_workflows.py::test_push_run_fetches_the_commit_gate` (unit): the Linux job of `portable-tests.yml` keeps `lfs` unset or `false` on checkout, has a step running `tools/ci-tool-check.sh` with `git-lfs`, `git lfs install --local --skip-smudge`, the `lfs.storage` Contracts expression, `lfs-include.py --gate commit` (or `--all` under `inputs.corpus`), logs the Contracts LFS line, and its Test step's `env` sets `DARKRAISE_CONFORMANCE_GATES` to the Contracts Pool gate expression, the LFS step uses the Contracts include expression, `portable-tests.yml` declares the `corpus` input (default `false`), and the Test step still carries both `--filter-not-trait` options and `--minimum-expected-tests 4000` (A12). Fails today.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(ci): pin the commit-gate LFS fetch`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, the new tests fail.

- [ ] **Step 3: Implement**

1. `tools/lfs-include.py` per Contracts (`json`, `argparse`; default register `tests/assets/verification/register.json` relative to the repository root found from the script's path).
2. `portable-tests.yml` Linux job, after checkout: an `LFS objects` step — tool check for `git-lfs`; `git lfs install --local --skip-smudge`; `cache="${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}"`, `mkdir -p`, `git config lfs.storage "$cache"`; count files under `$cache/objects` (0 when absent); `include=` the Contracts include expression; when non-empty `git lfs pull --include "$include"`; count again and print the Contracts log line. The Test step gains the Contracts Pool gate `env`; `portable-tests.yml` declares the `corpus` input. The macOS job gets the same step (its git-lfs is the image's; the tool check passes there). The header comment says which LFS objects the pool fetches and that `publish.yml` inherits it.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(ci): fetch commit-gate LFS on the pool`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0; the job log shows `lfs: <n> objects downloaded into <cache> on <host>` with `corpus.dfp-premove`'s objects. Task 7's Step 2 push is the second run with the same commit-gate set: when its LFS line names the same host it reads `0 objects downloaded` (A15); a non-zero count on the same host stops the run for an owner host directory (spec Decision 8).

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 7: PngSuite corpus committed in LFS

**Files:**
- Modify: `.gitattributes`
- Create: `tests/assets/verification/conformance/png/manifest.json`, `cases/*.png`, `references/*.pam` (from the Task 5 artifact)
- Modify: `tests/assets/verification/register.json`
- Modify: `tests/assets/verification/tolerances.json`
- Modify: `THIRD-PARTY-NOTICES.md`
- Create: `tools/tests/test_conformance_attributes.py`

**Interfaces:**
- Consumes: artifact `conformance-png`, the Manifest (Contracts).
- Produces: the committed PNG corpus, register asset `conformance.png`, tolerance row `conformance/png` (Contracts).

**Items:** 1

**Depends on:** Task 5, Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_conformance_attributes.py::test_cases_and_references_are_lfs` (unit): for every `manifest.json` under `tests/assets/verification/conformance/*/`, for each case's `input` and `reference`, `git check-attr filter -- <path>` (run from the repository root) reports `filter: lfs`; for the `manifest.json`, `source.json` and `conformance/README.md` paths it reports `unspecified`; with no manifest at all the test fails with "no conformance manifest" (A19). Fails today because no manifest is committed.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(conformance): pin LFS storage of corpora`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, `test_cases_and_references_are_lfs` fails with "no conformance manifest".

- [ ] **Step 3: Implement**

1. `.gitattributes`: `tests/assets/verification/conformance/*/cases/** filter=lfs diff=lfs merge=lfs -text` and the same for `references/**`.
2. `gh run download <Task 5 run> -n conformance-png -D <scratch>/png`; copy its `cases/`, `references/` and `manifest.json` into `tests/assets/verification/conformance/png/` (no committed corpus exists yet, so nothing is deleted); `git lfs ls-files` lists 176 + the reference count.
3. `register.json`: asset `conformance.png` exactly as spec §3.1 (kind `corpus`, storage `lfs`, gate `commit`, pathGlob `conformance/png/**`, requirementIds `["R5","R9"]`, owningDoc `conformance/README.md`, provenance `PngSuite 2017-07-19, Willem van Schaik`, passCriteriaRef `conformance/png`). `tolerances.json`: `{ "id": "conformance/png", "depth": 16, "basis": "native", "maxPerChannelDelta": 0, "meanDelta": 0 }`.
4. `THIRD-PARTY-NOTICES.md`: a PngSuite section with origin, version, URL and the licence text verbatim.
This commit's push uploads the LFS objects; the pool's commit-gate fetch now includes `conformance/png/**`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`test(conformance): add the PngSuite corpus`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0; `ImagingAssemblyTests` passes `CheckCompleteness` with the new asset; the LFS log line counts the PngSuite objects (and, on a host that already ran Task 6, only those).

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 8: Conformance theory over PngSuite

**Files:**
- Create: `tests/Darkraise.Tests/Imaging/Conformance/ConformanceTests.cs`
- Create: `tests/Darkraise.Tests/Imaging/Conformance/ConformanceManifestTests.cs`
- Create: `tests/Darkraise.Imaging.Testing/ConformanceManifestCheck.cs`
- Modify: `tests/assets/verification/conformance/png/manifest.json` (`pending` marks only)
- Modify: `docs/dforge/registers/2026-11-27-conformance-corpora.md`, `docs/dforge/registers/2026-11-24-m2-web-formats-serving.md`

**Interfaces:**
- Consumes: `ConformanceRunner.Evaluate`, `ConformanceGates.Parse`, `ConformanceManifest.Load` (Contracts), the committed PNG corpus.
- Produces: the theory rows `png/<id>` and the `pending` marks.

**Items:** 1

**Depends on:** Task 3, Task 7

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ConformanceManifestTests.cs::Every_manifest_is_well_formed` (unit, trait `Category=Conformance`): `ConformanceManifestCheck.Check(VerificationAssets.LocateRoot(), <three directories above it>)` is empty, the check covering every `conformance/*/manifest.json` found from `VerificationAssets.LocateRoot()`, asserts schema 1, unique ids, every `input`/`reference` file exists (pointer or real), no file in `cases/` or `references/` unnamed by a row, `decode` rows have a reference and `refuse` rows none, the `toleranceId` has a depth-16 row in `tolerances.json`, `register.json` holds `conformance.<format>`, and every `pending` is `docs/dforge/registers/<file>.md#<n>` naming an existing file (from the repository root, three directories above `LocateRoot()`) holding a line starting `| <n> |` (A7). A companion theory `Manifest_guard_catches` builds a temp verification root and repository root, one manifest per rule violated, and asserts `Check` returns a problem containing that rule's Contracts text; fails today because `ConformanceManifestCheck` does not exist.
- `ConformanceTests.cs::Case` (integration, trait `Category=Conformance`, `[Theory]` with `MemberData` of `(format, id)` over every manifest): calls `ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"))` once (static), `Evaluate` with `CodecRegistry.CreateDefault()`, `VerificationAssets.Locate().Tolerances` and the asset's gate, maps `Skip` to `Assert.Skip`, `Fail` to `Assert.Fail`; 176 rows named `png/<id>` (A1). Fails today (no theory).

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(conformance): run PngSuite against libpng`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0 or 1. Read every failing `png/<id>` row from the Summary log and sort it: a mismatch or typed disagreement is a deviation; a `CodecFaultException` or a non-`FileFormatException` is a crash. If none fails, say so and go to Step 4.

- [ ] **Step 3: Implement**

1. Each deviation: `scripts/register add` (Contracts Plugin scripts) ` docs/dforge/registers/2026-11-27-conformance-corpora.md "PngSuite <id>: <the failure message>" --note "for M2's PNG and APNG epic (R17)"` (group cases sharing one cause, such as the keyed low-bit gray zeroing, into one row), then set the case's `pending` to `docs/dforge/registers/2026-11-27-conformance-corpora.md#<row>`; `git add -f` the register.
2. Each crash: one `fix(png)` commit in `src/Darkraise/Imaging/Codecs/Png/` turning it into a typed refusal (`MalformedFileException`), its corpus row the regression test; afterwards the row passes, or, where libpng decoded, is marked `pending` as in 1 (A20). A fix that changes the decoded output of any other case stops the run for the owner.
3. Add the row "PNG epic exit: no `pending` mark left in `conformance/png/manifest.json`" to `docs/dforge/registers/2026-11-24-m2-web-formats-serving.md` (`scripts/register add`), `git add -f`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`test(conformance): mark PngSuite deviations`, plus each `fix(png): <subject>`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0; the Summary lists 176 `png/` rows, each passed or skipped as `pending`, none failed (A1).

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 9: Verify dispatch and old-corpus triage

**Files:**
- Modify: `.github/workflows/ci.yml` (`corpus` input, `portable` job `with`)
- Modify: `.github/workflows/portable-tests.yml` (`corpus` input, LFS `--all`, all gates, corpus test step, Summary suite)
- Modify: `tools/tests/test_workflows.py`
- Modify: `docs/dforge/registers/2026-11-27-conformance-corpora.md`, `docs/dforge/registers/2026-11-24-codec-architecture.md` (row #7)

**Interfaces:**
- Consumes: the LFS setup step, `tools/lfs-include.py` (Contracts).
- Produces: the `corpus` input (Contracts).

**Items:** 1

**Depends on:** Task 6, Task 8

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::WorkflowTests`**

- `test_push_run_fetches_the_commit_gate` (Task 6's, unchanged: it already pins the Contracts Pool gate expressions) must keep passing.
- `test_corpus_dispatch_runs_every_corpus_test` (new): `ci.yml` declares `corpus` per Contracts and passes `corpus: ${{ github.event_name == 'workflow_dispatch' && inputs.corpus && inputs.references == '' }}`; `portable-tests.yml`'s Linux job has a step under `if: ${{ !cancelled() && inputs.corpus && steps.build.outcome == 'success' }}` running the dll with `--filter-trait "Category=Corpus" --filter-not-trait "Category=Timing" --minimum-expected-tests 1` into `test-results/corpus`, and the Summary passes `--suite corpus=test-results/corpus` when that directory exists (A12, A16). Fails today.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(ci): pin the corpus triage dispatch`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, `test_corpus_dispatch_runs_every_corpus_test` fails.

- [ ] **Step 3: Implement**

1. The `ci.yml` wiring and the corpus step per the test; the Build step gains `id: build`. Commit (`feat(ci): add the corpus triage dispatch`) and push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`, expected exit 0.
2. Then `gh workflow run ci.yml --ref feat/conformance-corpora -f references=png:verify` and the Dispatch wait: expected exit 0, `--verify` passes against the committed corpus (A13 second half).
3. `gh workflow run ci.yml --ref feat/conformance-corpora -f corpus=true` and the Dispatch wait (exit 0 or 1 both acceptable): for each failing class in the `corpus` suite, `scripts/register add docs/dforge/registers/2026-11-27-conformance-corpora.md "Corpus triage: <class> fails on the pool (run <id>): <first message>" --note "triage only (spec Decision 6)"`; set codec register row #7 (`RawReopenTests`) to `done` with the run id when it passed, or update its note with the run id and message when it failed (A16); `git add -f` both registers (Contracts Plugin scripts for `scripts/register`).

- [ ] **Step 4: Run test to verify it passes**

Commit (`docs(registers): record the corpus triage`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2-4.

### Task 10: Conformance docs and the native-reference guard

**Files:**
- Create: `tests/assets/verification/conformance/README.md`
- Modify: `CLAUDE.md` (Testing & Build Gotchas "Test traits" line, "CI" section)
- Create: `tools/tests/test_native_references.py`

**Interfaces:**
- Consumes: every Contracts name it documents.

**Items:** 1

**Depends on:** Task 9

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_native_references.py::test_no_project_names_libpng` (unit): over `git ls-files '*.csproj' '*.props' '*.targets'`, no file contains `libpng` (case-insensitive); over `git ls-files '*.cs'`, no line matching `DllImport|LibraryImport` contains `png` (case-insensitive); and both file lists are non-empty, so the scan is not vacuous (A17). It passes today only if nothing slipped in; to see it fail, Step 2 runs it once against a throwaway line.

- [ ] **Step 2: Run test to verify it fails**

Add the test plus a temporary `<!-- libpng -->` comment in `tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj`, commit (`test(conformance): guard against native references`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1, `test_no_project_names_libpng` names that csproj.

- [ ] **Step 3: Implement**

1. Remove the temporary comment.
2. `conformance/README.md` per spec §3.9: the layout, the manifest fields, the canonical form, `DARKRAISE_CONFORMANCE_GATES`, `pending` and its register rows, how to add a format (source.json, a reference tool C file and its `FORMATS` entry, register asset, tolerance row, `gh workflow run ci.yml --ref <branch> -f references=<format>`, download, commit with git-lfs, `git add -f` for register files), and `references=<format>:verify`.
3. `CLAUDE.md`: the Test traits line names `Category=Conformance` (the conformance theory and its guards, on every push) and `DARKRAISE_CONFORMANCE_GATES`; the CI section says the pool fetches commit-gate LFS objects (from `register.json`) into `${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}` and names the `references` and `corpus` dispatch inputs (A18).

- [ ] **Step 4: Run test to verify it passes**

Commit (`docs(conformance): document the corpus harness`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.
