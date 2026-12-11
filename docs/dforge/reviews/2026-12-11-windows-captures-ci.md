# Review record: 2026-12-11-windows-captures-ci

Plan: docs/dforge/plans/2026-12-11-windows-captures-ci.md
Retained: 2026-12-11

Review depth: standard (spec,task-risk:1)
Acceptance QA: complete — 14 pass, 0 fail, 0 flaky, 0 cannot-test, 3 demo
final review lenses: security, silent-failures, test-quality, code-quality ran (lens-floor important); none skipped
Final review: clean (commits c9f5535..295f225, 2 parked)

## Amendments

## A1 — Task 4
Reason: A14's 1400 by 900 cannot be reached on windows-latest without the C# change spec §2 excludes. Step 3 needs a check that tells "the runner limits the size" apart from "--size never arrives", and Step 5 needs to record the shortfall.
Cost if wrong: one extra dispatch, and a CLAUDE.md note whose observed size is a fact but whose stated cause (the runner's desktop) is an inference.
### Old
````text
**Files:**
- Modify: `docs/dforge/registers/2026-12-11-windows-captures-ci.md`

**Interfaces:**
- Consumes: Contracts **`tools/ci-capture.sh`**, **Job** (Tasks 1 and 2).
- Produces: nothing.

**Items:** 1

**Depends on:** Task 3

**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

- [ ] **Step 1: No new test, because A14 and A16 are demo statements a person checks by looking at the PNGs; every script path they exercise is covered by Task 2's tests**

- [ ] **Step 2: Push the branch**

Run: `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/windows-captures-ci`
Expected: the push succeeds (a fast-forward of the branch Task 1 pushed).

- [ ] **Step 3: Capture two pages with an option**

Run: `CI_DISPATCH_BRANCH=feat/windows-captures-ci timeout 3600 tools/ci-capture.sh --size 1400x900 Card "Margins & padding"`
Expected: exit 0, `captured 4 page(s):`, four local PNG paths; open each with the Read tool: Card and Margins & padding, dark and light, 1400 by 900.

- [ ] **Step 4: Capture the showcase**

Run: `CI_DISPATCH_BRANCH=feat/windows-captures-ci timeout 3600 tools/ci-capture.sh --showcase`
Expected: exit 0; the launcher and four apps in dark and light; open each PNG with the Read tool.

- [ ] **Step 5: Record and commit**

Record both run ids and what each PNG showed in the ledger, then note them on the register row (`scripts/register set docs/dforge/registers/2026-12-11-windows-captures-ci.md 1 doing --note "A14 run <id>, A16 run <id>: PNGs checked"`).
````
### New
````text
**Files:**
- Modify: `docs/dforge/registers/2026-12-11-windows-captures-ci.md`
- Modify: `CLAUDE.md` (only on Step 3's small-size outcome)

**Interfaces:**
- Consumes: Contracts **`tools/ci-capture.sh`**, **Job** (Tasks 1 and 2).
- Produces: nothing.

**Items:** 1

**Depends on:** Task 3

**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

- [ ] **Step 1: No new test, because A14 and A16 are demo statements a person checks by looking at the PNGs; every script path they exercise is covered by Task 2's tests**

- [ ] **Step 2: Push the branch**

Run: `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/windows-captures-ci`
Expected: the push succeeds (a fast-forward of the branch Task 1 pushed).

- [ ] **Step 3: Capture two pages with an option**

Run: `CI_DISPATCH_BRANCH=feat/windows-captures-ci timeout 3600 tools/ci-capture.sh --size 1400x900 Card "Margins & padding"`
Expected: exit 0, `captured 4 page(s):`, four local PNG paths; open each with the Read tool: Card and Margins & padding, dark and light. Record each PNG's pixel size in the ledger.
If the PNGs are smaller than 1400 by 900 (run 48712896611 gave 1008x712), run `CI_DISPATCH_BRANCH=feat/windows-captures-ci timeout 3600 tools/ci-capture.sh --out <new empty dir> --size 800x600 Card` and read the two PNGs' sizes:
- 800x600: `--size` reaches the window, and the hosted runner limits larger sizes. Record in the ledger: "A14 size clause unmet on windows-latest: 1400x900 gives 1008x712; --size honoured up to the runner's desktop (run <id> at 800x600)". Append to the `tools/ci-capture.sh` line under CLAUDE.md's Build Commands: `; on windows-latest a page capture is at most 1008x712 (observed 2026-12-11, the runner's desktop), so a larger --size comes back at that size`. Commit it on its own (`docs(claude): note the CI capture size limit`). Reaching a larger size (a runner resolution change or a harness change) is left to a later epic and noted in Step 5.
- Not 800x600: `--size` does not reach the demo. Follow `CAPTURES_ARGS` through the Captures step's log, capture.sh's `DRUI_WINDOW_SIZE` export and `capture-run.log` in the artifact. A fault in ci.yml, ci-capture.sh or capture.sh is fixed in this task, then both dispatches are repeated. A fault that only C# can fix stops the run: `scripts/auto-run stop --reason "captures ignore --size on windows-latest: <what failed>"`.

- [ ] **Step 4: Capture the showcase**

Run: `CI_DISPATCH_BRANCH=feat/windows-captures-ci timeout 3600 tools/ci-capture.sh --showcase`
Expected: exit 0; the launcher and four apps in dark and light; open each PNG with the Read tool.

- [ ] **Step 5: Record and commit**

Record both run ids and what each PNG showed in the ledger, then note them on the register row (`scripts/register set docs/dforge/registers/2026-12-11-windows-captures-ci.md 1 doing --note "A14 run <id>, A16 run <id>: PNGs checked"`). On Step 3's small-size outcome, use the note `"A14 run <id> (pages ok; 1400x900 unmet on windows-latest, 1008x712; --size 800x600 honoured, run <id>; larger sizes deferred to a later epic), A16 run <id>: PNGs checked"`.
````
