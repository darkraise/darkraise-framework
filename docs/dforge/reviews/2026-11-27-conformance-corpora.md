# Review record: 2026-11-27-conformance-corpora

Plan: docs/dforge/plans/2026-11-27-conformance-corpora.md
Retained: 2026-11-27

Review depth: full (spec)
Acceptance QA: complete — 0 pass, 0 fail, 0 flaky, 15 cannot-test, 5 demo
Final review: clean (commits f199deed..4b040956, 4 parked)

## Amendments

## A1 — Task 5
Reason: Task 1 already writes the job header this test pins, so it is green at Step 2.
Cost if wrong: one bullet's wording.
### Old
````text
- `test_references_job_runs_only_on_the_pool_from_a_dispatch` (new): the `references` job's `runs-on` names `self-hosted`, `homelab`, `darkraise-linux`, its `if:` is the Contracts condition, `timeout-minutes: 15`; fails today (no `timeout-minutes`/condition form).
````
### New
````text
- `test_references_job_runs_only_on_the_pool_from_a_dispatch` (new): the `references` job's `runs-on` names `self-hosted`, `homelab`, `darkraise-linux`, its `if:` is the Contracts condition, `timeout-minutes: 15`; passes today, because Task 1 wrote that header per Contracts: it pins the header against this task's edits, and Step 2 does not expect it to fail (the other four do).
````

## A2 — Task 9
Reason: Task 5 declares `ci.yml`'s `corpus` input; re-adding it is a YAML duplicate key.
Cost if wrong: one Files line.
### Old
````text
- Modify: `.github/workflows/ci.yml` (`corpus` input, `portable` job `with`)
````
### New
````text
- Modify: `.github/workflows/ci.yml` (`portable` job `with`: pass `corpus` per Contracts; the input itself is declared in Task 5)
````

## A3 — Task 6
Reason: the LFS step must run before Tool tests so Task 7 Step 2's red push logs A15's line, and A15 needs a fallback when two runs land on different hosts.
Cost if wrong: one extra LFS fetch per red push, absorbed by the host cache.
### Old
````text
2. `portable-tests.yml` Linux job, after checkout: an `LFS objects` step — tool check for `git-lfs`; `git lfs install --local --skip-smudge`; `cache="${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}"`, `mkdir -p`, `git config lfs.storage "$cache"`; count files under `$cache/objects` (0 when absent); `include=` the Contracts include expression; when non-empty `git lfs pull --include "$include"`; count again and print the Contracts log line. The Test step gains the Contracts Pool gate `env`; `portable-tests.yml` declares the `corpus` input. The macOS job gets the same step (its git-lfs is the image's; the tool check passes there). The header comment says which LFS objects the pool fetches and that `publish.yml` inherits it.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(ci): fetch commit-gate LFS on the pool`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0; the job log shows `lfs: <n> objects downloaded into <cache> on <host>` with `corpus.dfp-premove`'s objects. Task 7's Step 2 push is the second run with the same commit-gate set: when its LFS line names the same host it reads `0 objects downloaded` (A15); a non-zero count on the same host stops the run for an owner host directory (spec Decision 8).
````
### New
````text
2. `portable-tests.yml` Linux job: an `LFS objects` step placed after `Host check` and before `Tool tests`, so a run whose tool tests fail still logs its LFS line — tool check for `git-lfs`; `git lfs install --local --skip-smudge`; `cache="${DARKRAISE_LFS_CACHE:-$HOME/.cache/darkraise-framework-lfs}"`, `mkdir -p`, `git config lfs.storage "$cache"`; count files under `$cache/objects` (0 when absent) with `find "$cache/objects" -type f | wc -l | tr -d ' '`; `include=` the Contracts include expression; when non-empty `git lfs pull --include "$include"`; count again and print the Contracts log line. The Test step gains the Contracts Pool gate `env`; `portable-tests.yml` declares the `corpus` input. The macOS job gets the same step directly after its checkout, and its Test step the same gate `env` (its git-lfs is the image's; the tool check passes there). The header comment says which LFS objects the pool fetches and that `publish.yml` inherits it.

- [ ] **Step 4: Run test to verify it passes**

Commit (`feat(ci): fetch commit-gate LFS on the pool`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0; the job log shows `lfs: <n> objects downloaded into <cache> on <host>` with `corpus.dfp-premove`'s objects. Task 7's Step 2 push is the second run with the same commit-gate set: when its LFS line names the same host it reads `0 objects downloaded` (A15); a non-zero count on the same host stops the run for an owner host directory (spec Decision 8). When it lands on the other host, record its line and take A15 from the first later pair of runs on one host whose commit-gate set did not change between them (any two pushes from Task 7 Step 4 on qualify); every task report from here to Task 10 records its runs' LFS lines, and the same stop rule applies to that pair. If no such pair has occurred by Task 10, the plan's report says A15 is unverified.
````

## A4 — Task 9
Reason: Task 6 already declares `portable-tests.yml`'s `corpus` input and writes the include and gate expressions; Task 9 adds only the corpus step.
Cost if wrong: Files and Interfaces wording only.
### Old
````text
- Modify: `.github/workflows/portable-tests.yml` (`corpus` input, LFS `--all`, all gates, corpus test step, Summary suite)
- Modify: `tools/tests/test_workflows.py`
- Modify: `docs/dforge/registers/2026-11-27-conformance-corpora.md`, `docs/dforge/registers/2026-11-24-codec-architecture.md` (row #7)

**Interfaces:**
- Consumes: the LFS setup step, `tools/lfs-include.py` (Contracts).
- Produces: the `corpus` input (Contracts).
````
### New
````text
- Modify: `.github/workflows/portable-tests.yml` (Build step `id: build`, corpus test step, Summary `--suite corpus=…`; the `corpus` input, the LFS `--all` include and the all-gates expression are already there from Task 6 and stay unchanged)
- Modify: `tools/tests/test_workflows.py`
- Modify: `docs/dforge/registers/2026-11-27-conformance-corpora.md`, `docs/dforge/registers/2026-11-24-codec-architecture.md` (row #7)

**Interfaces:**
- Consumes: the LFS setup step, `tools/lfs-include.py`, the `corpus` inputs of `ci.yml` (Task 5) and `portable-tests.yml` (Task 6) (Contracts).
- Produces: the `corpus` wiring from `ci.yml` to `portable-tests.yml` and the corpus test step (Contracts).
````

## A5 — Task 3
Reason: the pointer check of `reference` is untested, the `t1` row's mean bar is unspecified (a `meanDelta: 0` makes the `t1` case fail), and the mean-delta format is unstated.
Cost if wrong: one extra test and fixture wording.
### Old
````text
All in `ConformanceRunnerTests.cs` (unit, no LFS, no environment variable, no `Category=Corpus` trait). Fixture: a temp format directory with `cases/ok.png` (encoded with `PngFixture.Encode(2, 2, 8, 6, false, samples)`, 2×2 RGBA8 of four distinct pixels, one with alpha 0 and non-zero colour), `references/ok.pam` written from the same pixels as RGBA16 (`v * 257`), `references/off.pam` equal to `ok.pam` except pixel (1, 0) channel 2, one step higher, `cases/ptr.png` and `references/ptr.pam` holding the text `version https://git-lfs.github.com/spec/v1\n`; a temp `tolerances.json` with `conformance/t0` (max 0) and `conformance/t1` (max 1) at depth 16. Registries via `CodecRegistry.CreateDefault()` and via a builder over stub `IImageCodec`s that sniff any input and throw `MalformedFileException`, `IndexOutOfRangeException` or `IOException` from `Decode`.
- `Decode_row_matches_bit_exact` — `ok` row, `t0`, gates `All`: `Pass`; the same row against `off.pam`: `Fail` with exactly `sample differs at (1, 0) channel 2: <v> vs <v+1>; max delta 1, mean delta <1/16 formatted as ImageCompare's MeanDelta>` (the test computes `<v>` from the fixture); against `off.pam` with `t1`: `Pass`; a `decode` row with the `MalformedFileException` stub and no `pending`: `Fail` (A2).
````
### New
````text
All in `ConformanceRunnerTests.cs` (unit, no LFS, no environment variable, no `Category=Corpus` trait). Fixture: a temp format directory with `cases/ok.png` (encoded with `PngFixture.Encode(2, 2, 8, 6, false, samples)`, 2×2 RGBA8 of four distinct pixels, one with alpha 0 and non-zero colour, pixel (1, 0) channel 2 below 255), `references/ok.pam` written from the same pixels as RGBA16 (`v * 257`), `references/off.pam` equal to `ok.pam` except pixel (1, 0) channel 2, one step higher, `cases/ptr.png` and `references/ptr.pam` holding the text `version https://git-lfs.github.com/spec/v1\n`; a temp `tolerances.json` with `conformance/t0` (`maxPerChannelDelta` 0, `meanDelta` 0) and `conformance/t1` (`maxPerChannelDelta` 1, no `meanDelta`) at depth 16, basis `native`. Registries via `CodecRegistry.CreateDefault()` and via a builder (`CodecRegistry.CreateDefault().ToBuilder()` or an empty builder) over stub `IImageCodec`s that sniff any input and throw `MalformedFileException`, `IndexOutOfRangeException` or `IOException` from `Decode`.
- `Decode_row_matches_bit_exact` — `ok` row, `t0`, gates `All`: `Pass`; the same row against `off.pam`: `Fail` with exactly `sample differs at (1, 0) channel 2: <v> vs <v+1>; max delta 1, mean delta 0.0625` (the test computes `<v>` from the fixture; the runner formats every number in its messages with `CultureInfo.InvariantCulture`, and 0.0625 is one step over the 16 samples); against `off.pam` with `t1`: `Pass`; a `decode` row with the `MalformedFileException` stub and no `pending`: `Fail` (A2).
- `Reference_pointer_is_checked_too` — a `decode` row with input `cases/ok.png` and reference `references/ptr.pam`: with `Parse("commit")` and gate `Commit`, `Fail("LFS object missing: references/ptr.pam")`; with `Parse(null)`, `Skip("LFS object not fetched: references/ptr.pam")` (A4, A5).
````

## A6 — Task 4
Reason: Step 1 lists eight tests; Step 2 says seven.
Cost if wrong: one word.
### Old
````text
Expected: exit 1, the seven tests fail at the Tool tests step.
````
### New
````text
Expected: exit 1, the eight tests fail at the Tool tests step.
````

## A7 — Task 8
Reason: `ConformanceManifestCheck` is never implemented, Step 2's build breaks on the missing type so the theory rows Step 2 reads never run, and `MemberData` of `(format, id)` does not yield the `png/<id>` names A1 requires.
Cost if wrong: one temporary stub commit.
### Old
````text
- `ConformanceTests.cs::Case` (integration, trait `Category=Conformance`, `[Theory]` with `MemberData` of `(format, id)` over every manifest): calls `ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"))` once (static), `Evaluate` with `CodecRegistry.CreateDefault()`, `VerificationAssets.Locate().Tolerances` and the asset's gate, maps `Skip` to `Assert.Skip`, `Fail` to `Assert.Fail`; 176 rows named `png/<id>` (A1). Fails today (no theory).

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(conformance): run PngSuite against libpng`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 0 or 1. Read every failing `png/<id>` row from the Summary log and sort it: a mismatch or typed disagreement is a deviation; a `CodecFaultException` or a non-`FileFormatException` is a crash. If none fails, say so and go to Step 4.

- [ ] **Step 3: Implement**

````
### New
````text
- `ConformanceTests.cs::Case` (integration, trait `Category=Conformance`, `[Theory]` with `MemberData` returning `TheoryDataRow<string, string>` rows of `(format, id)` over every manifest, each with `TestDisplayName` set to `<format>/<id>`): calls `ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"))` once (static), `Evaluate` with `CodecRegistry.CreateDefault()`, `VerificationAssets.Locate().Tolerances` and the asset's gate, maps `Skip` to `Assert.Skip`, `Fail` to `Assert.Fail`; 176 rows named `png/<id>` (A1). Fails today (no theory).

- [ ] **Step 2: Run test to verify it fails**

Commit the three test-side files: `ConformanceTests.cs`, `ConformanceManifestTests.cs` and `ConformanceManifestCheck.cs` holding only the Contracts signature with a body returning `[]`, so the suite builds and the theory runs (`test(conformance): run PngSuite against libpng`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/conformance-corpora && tools/ci-wait.sh`
Expected: exit 1: `Manifest_guard_catches` fails on every row (the stub reports nothing). Read every failing `png/<id>` row from the Summary log and sort it: a mismatch or typed disagreement is a deviation; a `CodecFaultException` or a non-`FileFormatException` is a crash. If no `png/<id>` row fails, say so, do Step 3 items 0 and 3 only, then Step 4.

- [ ] **Step 3: Implement**

0. `ConformanceManifestCheck.Check` per Contracts: one problem per violated rule, each containing that rule's Contracts text; the repository root is the `repositoryRoot` argument. Commit it alone (`feat(imaging): check conformance manifests`) before the items below.
````
