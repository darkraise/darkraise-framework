# Framework verification speed — design

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

Epic 1 of the 2026-12-13 speed programme (register
`/root/repositories/darkraise-ai-plugins/docs/dforge/registers/2026-12-13-speed-programme.md`), implemented first.
Owner rules: no gate or test pipeline that blocks a merge runs longer than 30 minutes; dforge must speed development
up without weakening evidence; fuzz campaigns move to the nightly sweep (2026-12-13). Evidence: the Fable and Codex
speed reviews and Fable's spec review (`/root/repositories/darkraise-ai-plugins/.dforge/speed-review/`).

## Problem

- A plan's checks take 3 to 4 hours, 4.2 to 5.5 with the usual repeated pass. One milestone gate pass at `e07d37d`
  took 168 minutes. Gates 5, 6, 10 and 13 wait on CI one after another; gate 4 needs a 61-minute fuzz campaign per
  changed target (30 targets).
- The local full-suite pair is 32 to 37 minutes green: core 832 to 1,179 s, Python tool tests 970 to 1,054 s
  (improvement `suites.tsv` rows 112-144). Plans name a per-plan wrapper as their integration check, which matches
  no gate, so `ci-run` covers nothing and everything runs locally, at setup, in the heavy run and at finishing.
- The push run is one job, `portable / linux`, of 47 minutes (run 49080615076): `Test` 824 s, `Tool tests` 384 s,
  data tests 228 + 222 s, five NativeAOT publishes about 550 s, build 132 s.
- A focused local run is mostly build: across 1,351 runs of 1-20 tests the two builds took a median 39 s and the tests
  2 s. `Darkraise.Tests` (317k lines, 110k of them acceptance-named files) compiles on every run;
  `tools/lib.sh:31` builds linked worktrees with `--disable-build-servers`; `tools/lib.sh:112` shuts the build
  server down after every run in the primary checkout.
- About 2,350 imaging tests fail in a worktree whose commit-gate LFS assets are pointer files; sessions reran the
  suite anyway (13.8 of 18.9 recorded hours in the improvement worktree were red runs).
- Tests run whole pipelines: `gif-codec-qa.acceptance.cs:3340-3384`, `webp-codec-qa.acceptance.cs:3563-3578`,
  `test_jpeg_codec_acceptance.py:57-70` and `test_image_metadata_acceptance.py:62-63` run `fuzz_floor.py` (75-103 s
  each); `data-postgres-driver.acceptance.cs:2570` runs the behaviour suite twice (299 s);
  `testing-platform-tooling.acceptance.cs:312-372` runs nested test and NativeAOT steps.
- `ci.yml` runs on `feat/**` pushes only, so gate 5 can never pass on an auto run's `auto/**` branch.

## Design

1. **The push run proves the integration check.** Two new `branch` gates, "Core suite" (`tools/test.sh --project
   core --exclude-trait Category=Corpus`) and "Tool tests" (`python3 -m unittest discover tools/tests` as run
   today), each carry `CI: ci.yml`, the same value as gate 5. Framework plans name the Core suite command as their
   `**Integration check:**` and `ci.yml` on their `**CI:**` line, so dforge's `ci-run` prints them `covered:` and
   the pair does not run locally. The per-plan wrapper scripts stop. The framework CLAUDE.md says so.
2. **Push run split for speed (`.github/workflows/ci.yml`, `portable-tests.yml`).** The Linux push work runs as
   parallel jobs: the `Test` step in three or four namespace shards, `tools`, `aot` in two (AOT check app; framework
   tests JIT/NativeAOT/coverage/runs agree), `data` in two (database tests and NativeAOT app; driver selection and
   sample), each building what it needs. Every step the old job ran on a push runs in exactly one new job; the
   summary and macOS leg keep working. Targets: push run wall time at most 900 s, no job over 12 minutes. `ci.yml`
   also runs on `auto/**` pushes. The CLAUDE.md CI paragraph is rewritten to describe the jobs.
3. **Tool tests in parallel.** The Python tool tests run their files in parallel processes (CPU count, at most
   eight) locally and in CI; local budget 120 s.
4. **Gate tiers, budgets and paths (`docs/dforge/gates.md`).** Every gate gets `Tier`, `Budget` and, where its
   `Applies:` prose limits it, `Paths:`:
   - `branch`: 1 Branch contains master 10s; 2 No new project 10s; 3 Conformance pending marks 60s; 5 Push run green
     900s with `CI: ci.yml`; Core suite and Tool tests with `CI: ci.yml`, covered by the same run; 11 Start gate 30s;
     12 Ratchet held 30s; 13 Scene budgets 720s (it may dispatch one rerun of about 354 s); 14 Last sweep green 30s.
     Gates 5 and 13 read one push run's jobs, so they wait together, not in turn. Budgets of the script gates are set
     from their measured time in the plan's first task, at most twice the measurement.
   - `Evidence: review` (judgment checks the final reviewer performs beside the review, not in the serial pass):
     7 Untrusted-input contract, 8 Documentation, 9 Data review.
   - `sweep`: 4 Fuzz floor, 6 Full corpus, 10 NativeAOT matrix, each `CI: nightly.yml`.
   - The header loses "re-fuzz any target whose source paths changed".
   Until the dforge release carrying the verification-timing epic is installed, these fields are declared but only
   partly enforced; that epic's scripts then check them.
5. **Nightly sweep (`.github/workflows/nightly.yml`, new).** Triggered by `schedule` (once a day, off the hour, on
   `master`) and `workflow_dispatch` (any ref), it calls `ci.yml` as a reusable workflow for the corpus run, the four
   NativeAOT legs and one fuzz job per registered `fuzz.` target at 61 minutes (the repository is public; hosted jobs
   run 20 at a time). One run, one conclusion. Campaign ledger lines are uploaded as an artifact; `fuzz_floor.py` is
   no longer a gate, and M13's 24-hour evidence is designed in M13's spec.
6. **Gate 14, Last sweep green (`tools/gates/sweep_green.py`).** Green when the newest `nightly.yml` run on
   `master` succeeded within 36 hours, or when a `nightly.yml` run dispatched on the branch at its head succeeded,
   so the merge that fixes a red sweep can prove itself. Otherwise it prints `sweep: red <reason> <url>` and exits 1.
   Gate 14 is deleted once the dforge verification-timing release checks sweep gates itself (register row).
7. **Build reuse in worktrees (`tools/lib.sh`, `tools/test.sh`).** Linked worktrees share the C# compiler server
   and pass `-nodeReuse:false` only, instead of `--disable-build-servers`; no script shuts the build server down per
   run; a session runs `dotnet build-server shutdown` once when it ends. The CLAUDE.md line "After any `dotnet
   build`/`test`, run `dotnet build-server shutdown` (the scripts do)" changes to match.
8. **Acceptance tests in their own assembly.** Acceptance-named C# files move from `Darkraise.Tests` to a new
   `Darkraise.Acceptance.Tests` project, which `tools/test.sh --project core` and the CI unit shards also run, so a
   focused run of a unit test compiles about a third less.
9. **LFS assets.** A full core run fetches missing commit-gate LFS assets (`tools/lfs-include.py`'s list) before
   building and exits 1 within 10 s, naming `git lfs pull --include`, if pointers remain. A focused run skips the
   check; `VerificationAssets.Path` throws `asset not fetched: <path> — run git lfs pull --include <path>` when it
   meets a pointer file, so only tests that need an asset fail, at once and clearly.
10. **No pipelines inside tests.** A test may not run a gate script, `tools/test.sh`, `dotnet publish`, a whole suite
    or a fuzz campaign. Each listed test is deleted after the plan's ledger names the gate or CI step that fails for
    the same fault (the `data` job runs the behaviour suite on JIT and NativeAOT; the nightly owns fuzzing; the `aot`
    jobs own the publishes). A check no gate covers becomes a gate instead. A guard test enforces the rule from
    source.

## Decisions

- Fuzz, corpus and NativeAOT matrix leave the merge path for the nightly (owner, 2026-12-13); the push run keeps the
  fuzz replay rows.
- The push run, not the dev host, proves the core and tool suites; local runs are focused checks.
- A branch can clear a red sweep with its own dispatched sweep, so a red night never deadlocks merges.
- MSBuild node reuse stays off in worktrees; only the compiler server is shared.
- Not taken (evidence-losing, owner 2026-12-13): path-scoped push jobs, relaxing gate 1.

## Acceptance

A1. [test, high] `docs/dforge/gates.md` declares `Tier` and `Budget` on every gate; 4, 6 and 10 are `sweep` with `CI: nightly.yml`; 7, 8 and 9 carry `Evidence: review`; the `branch` budgets on the longest path, gates 5, 13 and the two suite gates counted once as one group at 900 s, sum to at most 1,800 s.
A2. [test, high] With the plan's integration check equal to the Core suite gate's command and `CI: ci.yml`, `ci-run` prints the Core suite and Tool tests gates `covered:` and runs neither locally.
A3. [test, neg, high] No `branch` gate dispatches a fuzz campaign, the corpus run or the NativeAOT matrix, and no plan header names a wrapper script as its integration check.
A4. [test, high] `sweep_green.py` exits 0 for a successful `master` nightly under 36 hours old and for a successful nightly dispatched at the branch head; it prints `sweep: red` with the reason and exits 1 for a failed, stale or missing run.
A5. [test, high] `nightly.yml` runs on `schedule` and `workflow_dispatch` and includes the corpus run, the four NativeAOT legs and one fuzz job per registered `fuzz.` target at 61 minutes; a push starts none of them.
A6. [test, neg, high] Every step name the 2026-12-13 `portable / linux` job runs on a push appears in exactly one job of the new push run; none is dropped.
A7. [demo, high] Three consecutive push runs each finish in at most 900 s wall time with no job over 12 minutes, one of them on an `auto/**` branch.
A8. [demo, high] The Python tool tests finish locally in at most 120 s.
A9. [test, high] A full `tools/test.sh --project core` with a commit-gate asset left as a pointer and the fetch failing exits 1 within 10 s naming `git lfs pull --include` and builds nothing.
A10. [test, high] A test reading a pointer-file asset through `VerificationAssets.Path` fails with `asset not fetched:` naming the path; a focused run of a test that reads no asset passes with assets unfetched.
A11. [test, neg, high] In a linked worktree `tools/test.sh` passes `-nodeReuse:false`, never `--disable-build-servers`, and never calls `dotnet build-server shutdown`.
A12. [demo, high] In a linked worktree, five focused runs of one unit test class, each after a one-line `src/` change, have a median build time at most 15 s, against 39-54 s before.
A13. [test, neg, high] The guard test fails when any file under `tests/` or `tools/tests/` invokes a `tools/gates/` script, `tools/test.sh`, `dotnet publish` or `tools/fuzz/run.py`, and passes on the tree after this epic.
A14. [test, high] No acceptance-named C# file remains in `Darkraise.Tests`, and `tools/test.sh --project core` runs both `Darkraise.Tests` and `Darkraise.Acceptance.Tests`.

## Riskiest assumption

Sharing the C# compiler server across concurrent worktrees is safe and, with the acceptance files moved out, brings a
focused build to about 15 s. unverified — the plan's first task verifies it: two lanes build at once with and without
`--disable-build-servers`, recording build times, outputs, failures and which systemd scope holds the server (the
6 GB cap of `tools/test.sh:82-88` may kill a server another lane started). If it is unsafe or saves under 25%, keep the
flag and drop design item 7's first sentence.
