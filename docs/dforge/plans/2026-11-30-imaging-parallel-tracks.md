# Imaging parallel tracks Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Record the one-imaging-worktree rule and make the remaining media-stack epics runnable in parallel from it.

**Architecture:** Documents only: `CLAUDE.md` gains the imaging worktree paragraph, the programme spec gains the home + temporary-worktree execution model and a dependency map (Waits for, Wave) for its 66 remaining epics, pinned by one Python check, and the owner's memory notes follow.

**Tech Stack:** Markdown, Python 3 `unittest` (tools/tests), git worktrees, systemd scopes.

**Spec:** docs/dforge/specs/2026-11-30-imaging-parallel-tracks-design.md

**Execution:** inline — `claude --model opus --effort high` — Task 2's total is 6

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `python3 -m unittest discover -s tools/tests -t . -p 'test_*.py'`

**CI:** `.github/workflows/{ci,portable-tests,publish}.yml` — platforms: self-hosted Linux pool, windows-latest, macos-latest, ubuntu-24.04-arm — local: `python3 -m unittest discover -s tools/tests -t . -p 'test_*.py'` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-11-30 — dforge:judge-opus — executability 11 / coherence 15 / coverage 15 / assumptions 13 (round 1)

## Global Constraints

- The rule's scope (spec §2, A10): every plan and epic of the portable media stack roadmap M2-M14 and any change under `src/Darkraise/Imaging`, `src/Darkraise.Win32UI/Imaging`, `src/Darkraise.Imaging.Editor`, their test projects (`Darkraise.Imaging.*`, `tests/Darkraise.Tests/Imaging`, the Imaging folders of `Darkraise.Win32UI.Tests`) and the programme's tooling (`tools/conformance`, `tools/fuzz`, `tools/benchmarks`, `tests/Darkraise.Benchmarks`, `tests/Darkraise.Fuzzing`, `tests/Darkraise.AotTests`); not the data programme, the modder, sourced, automator and darkminal worktrees, or darkcloud.
- The home worktree is `../darkraise-framework-imaging`, idle detached at `master`; epic worktrees live under `../darkraise-framework-imaging/.claude/worktrees/` on `feat/<slug>` (or where Task 1's probe shows, if it amends §3.2: every later task follows the amended path).
- Epic start conditions: every epic in its Waits for cell merged into `master`; a darkcloud epic also needs the release tag it names (the owner pushes tags); H.264, HEVC and AAC parts need the owner's licensing ruling.
- Width (A11): at most three imaging epics in flight; builds and tests in `darkraise-build.slice`, capped once per boot with `systemctl set-property --runtime darkraise-build.slice MemoryMax=10G`, each command under `systemd-run --scope -q --slice=darkraise-build.slice -p MemoryMax=6G -p CPUQuota=800% -- …`.
- Merging (A12): the home session merges each green epic into local `master` in the primary checkout by itself, in completion order; the owner pushes `master` and tags.
- R56 (A13): "Engine on managed codecs" stays in M5 covering JPEG, PNG and APNG, GIF, WebP, the simple formats, TIFF and the PDF image filters; each later raster codec epic adds its own format to the engine.
- No edit to the data programme's paragraph in `CLAUDE.md`, the data specs or the data registers (A7).
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>`, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- The programme spec `docs/dforge/specs/2026-11-24-portable-media-stack-design.md` §8 table header is exactly `| Epic | Milestone | Requirements | Waits for | Wave |`; its Waits for and Wave cells for the 66 M2-M14 epics are those of the design spec's §4 table (`docs/dforge/specs/2026-11-30-imaging-parallel-tracks-design.md`). Task 2 writes them; its test reads them.

## Assumptions (evidence)

- The design spec's §4 table lists the same 66 M2-M14 epics as the programme spec's §8 table: the M2-M14 Epic cells of both tables, extracted with `awk -F'|'` between their section headings, sorted and compared with `diff`, printed nothing (2026-11-30).
- Every Waits for name resolves, there is no cycle, and every numeric wave is 1 + the highest wave it waits for: a Python check over the design spec's §4 table (the same resolution and wave rules as Task 2's test) reported 0 unknown names, 0 cycles and only the three "every other … epic" rows unchecked, whose waves 3, 3 and 5 were checked by hand (2026-11-30).
- A shared slice works on this host: `systemd-run --scope -q --slice=darkraise-probe.slice -p MemoryMax=1G -- true` succeeded and `systemctl set-property --runtime darkraise-probe.slice MemoryMax=2G` showed `LoadState=loaded` (2026-11-30, reverted).
- The harness's worktree isolation places worktrees under the session checkout's `.claude/worktrees/`, based at its HEAD, with dforge usable inside: unverified — Task 1 verifies it.
- Plan review round 1 scored executability 11 and assumptions 13 (borderline): its six Important findings (dependency-name resolution, no cell comparison, A3 self-conflict, register commands, sub-session probe, missing CLAUDE.md clauses) were fixed in place, and depth light caps the review at one round, so no second round runs.
- The change touches no C# and no file a .NET test reads, so the Integration check runs the Python tool suite, which holds the new check.

## Task index

1. Verify epic sub-session isolation and add the imaging worktree rule
2. Revise the programme spec for parallel tracks and pin its dependency map
3. Record the rule in the owner's memory and close the register

---

### Task 1: Verify epic sub-session isolation and add the imaging worktree rule

**Files:**
- Modify: `CLAUDE.md` (section `## Git Workflow`)
- Modify: `docs/dforge/specs/2026-11-30-imaging-parallel-tracks-design.md` (section `## Riskiest assumption`)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 1, 3

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because the probe is the verification and the paragraph is prose no script reads**

- [ ] **Step 2: Probe the isolation**

From `../darkraise-framework-imaging`, detached at `master` or on this plan's branch, start one `general-purpose` sub-agent (model `sonnet`) with `isolation: "worktree"`. Its prompt asks it to run and report verbatim: `pwd`, `git rev-parse HEAD`, `git branch --show-current`, `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.3.0/scripts/plan-worktree check; echo "exit $?"`, and whether a `Skill` tool is in its tool list; it changes no file. Expected: `pwd` under `/root/repositories/darkraise-framework-imaging/.claude/worktrees/`, HEAD equal to the home's HEAD, `exit 4`, Skill present. Afterwards `git worktree list` no longer lists it (an unchanged worktree is removed); remove it with `git worktree remove` if it remains.

Then probe a sub-session the way the home session starts one: from the home worktree run `timeout 600 claude -p -w probe-subsession --model sonnet "<the same report prompt>"`, record the same five facts, and remove its worktree with `git worktree remove` and its branch with `git branch -D` if they remain (the probe changes no file).

If either probe's `pwd` is elsewhere or its HEAD differs, the design's §3.2 path or base is wrong: take it up the ruling ladder (amend §3.2 and A2 to what the probe showed) before Step 3.

- [ ] **Step 3: Record the evidence**

Replace the Riskiest assumption's last sentence ("Base commit and Skill access: unverified …") with the probe's results and today's date.

- [ ] **Step 4: Write the rule**

In `CLAUDE.md` `## Git Workflow`, after the paragraph beginning "**Data module and Entity Framework work has one worktree", add a paragraph beginning "**Imaging work has one worktree: `../darkraise-framework-imaging`** (owner rule 2026-11-30)." that states, in this order: the scope (Global Constraints, first line); the home worktree idles detached at `master`; each epic runs as a sub-session or sub-agent with the harness's worktree isolation under `.claude/worktrees/` on `feat/<slug>` cut after a fresh `git switch --detach master`, never as a sibling worktree beside the primary checkout; sub-sessions start with `claude -w <name>` and sub-agents with the harness's `isolation: "worktree"`; an epic starts only when its start conditions hold (Global Constraints); a small change that is not an epic (a register sweep, a docs fix) may run in the home worktree on a branch cut from `master` with dforge's `plan-worktree cut` while no epic is being started; at most three in flight with builds in `darkraise-build.slice` (the two commands of Global Constraints); the sub-session pushes its branch for its one CI run; before the merge the sub-session merges `master` into its branch and reruns the gates of `docs/dforge/gates.md` that read changed paths when `master` moved; the home session merges it into local `master` in the primary checkout as soon as its gates pass, without asking, in completion order, then runs `git worktree remove` and `git branch -d`; milestones close in order through dforge:closing-a-milestone. In the "**One worktree per project.**" paragraph add the imaging worktree to the list of project worktrees.

- [ ] **Step 5: Verify**

Run: `rg -n 'darkraise-framework-imaging' CLAUDE.md`
Expected: lines in both edited paragraphs.
Run: `rg -n 'darkraise-framework-<slug>' CLAUDE.md`
Expected: nothing (A3, CLAUDE.md half).
Run: `git diff master -- CLAUDE.md | rg '^-' | rg -v '^---'`
Expected: exactly one removed line, the old line of the "**One worktree per project.**" paragraph that lists the project worktrees; no line of the data paragraph (A7).

- [ ] **Step 6: Commit**

```bash
git add CLAUDE.md && git add -f docs/dforge/specs/2026-11-30-imaging-parallel-tracks-design.md
git commit -m "docs(claude): one imaging worktree with temporary epic worktrees"
```

### Task 2: Revise the programme spec for parallel tracks and pin its dependency map

**Files:**
- Modify: `docs/dforge/specs/2026-11-24-portable-media-stack-design.md` (`**Execution strategy:**` line, §7 "Parallel tracks" bullet, §8 table, §9 "Epics of different milestones" sentence, §10 "ghr capacity" bullet)
- Test: `tools/tests/test_media_epic_dependencies.py`

**Interfaces:**
- Consumes: none
- Produces: Contracts, the §8 table

**Items:** 2

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

The test reads the programme spec's §8 table (the lines between `## 8. Epics` and `## 9.`); an epic row is one whose Milestone cell matches `M2`-`M14`. A Waits for cell is split on `;` and on `, ` only where the text after the comma does not continue a longer epic name: at each position the longest Epic name of the table that the remaining text starts with is taken. Parenthesised text is dropped first, and entries that begin `every`, `tag ` or `the ` are not names. Any other text that is not an Epic name of the table fails the test, naming the cell and the text.

- `tools/tests/test_media_epic_dependencies.py::test_remaining_epics_have_waits_for_and_wave` (unit): given the §8 table, asserts its header line is exactly `| Epic | Milestone | Requirements | Waits for | Wave |` and it has exactly 66 epic rows, each with a non-empty Waits for cell and a Wave cell that is a positive integer or `last`; fails today because the columns are missing.
- `tools/tests/test_media_epic_dependencies.py::test_waits_for_resolves_without_cycles` (unit): given the §8 table, asserts every matched name is an epic of the table, no epic reaches itself through Waits for, and each integer Wave equals 1 + the highest integer Wave among the epics it names, where a cell `every other <Mx> epic` (or `every other <Mx> and <My> epic`) names every other epic of those milestones (a Wave `last` among them is an error); fails today because the columns are missing.
- `tools/tests/test_media_epic_dependencies.py::test_cells_match_the_design_spec` (unit): given the programme spec's §8 table and the design spec's §4 table (`docs/dforge/specs/2026-11-30-imaging-parallel-tracks-design.md`, between `## 4. Epic dependencies` and `## 5.`), asserts that for each of the 66 epics the Waits for and Wave cells are equal as strings; fails today because §8 has no such cells.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_media_epic_dependencies -v`
Expected: 3 failures, each on the missing columns.

- [ ] **Step 3: Implement**

1. `**Execution strategy:**` line: parallel tracks from the one home worktree `../darkraise-framework-imaging`, each epic a sub-session or sub-agent in a temporary worktree under its `.claude/worktrees/`; builds and tests local under the memory cap, CI once per epic on the pool.
2. §7 "Parallel tracks" bullet: the design spec's §3 in short (home worktree, epic sub-sessions, width three and the shared slice, completion-order merges by the home session after the branch merges `master` and reruns the gates that read changed paths, worktree and branch removal); keep "Tracks never share a branch; a track needing an unmerged primitive waits for its merge."
3. §8 table: add the Waits for and Wave columns, copying each M2-M14 row's cells from the design spec's §4 table, exactly as written there, so `test_cells_match_the_design_spec` passes; M0 and M1 rows get `-` and `-`. Below the table add one paragraph: Waits for and Wave are defined as in the design spec §4, a session that finds a missing dependency adds it here as a ruling, and "Engine on managed codecs" covers the codecs merged by M5 while AVIF, HEIC, JPEG XL, DNG and vendor raw each add their format to the engine (A13).
4. §9 sentence "Epics of different milestones may run in parallel tracks; …": epics run in parallel as soon as their Waits for epics are merged, at most three in flight, merged in completion order; milestones close in order through dforge:closing-a-milestone.
5. §10 "ghr capacity" bullet: parallel tracks queue on the pool's two runners; the three-epic width bounds the queue.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools.tests.test_media_epic_dependencies -v`
Expected: 3 passed.
Run: `rg -n 'darkraise-framework-<slug>' docs/dforge/specs/2026-11-24-portable-media-stack-design.md`
Expected: nothing (A3).

- [ ] **Step 5: Commit**

```bash
git add tools/tests/test_media_epic_dependencies.py && git add -f docs/dforge/specs/2026-11-24-portable-media-stack-design.md
git commit -m "docs(specs): run media epics in parallel from one worktree"
```

### Task 3: Record the rule in the owner's memory and close the register

**Files:**
- Outside the repository, in the owner's memory directory `/root/.claude-alt/projects/-root-repositories-darkraise-framework/memory/`: new `imaging-work-single-worktree.md`; edited `MEMORY.md` and `media-plan-fast-track.md` (point 3)
- Modify: `docs/dforge/registers/2026-11-30-imaging-parallel-tracks.md`

**Interfaces:**
- Consumes: none
- Produces: none

**Depends on:** Task 1, Task 2

**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: No new test, because memory notes and register notes are read by no test; `scripts/register check` validates the register**

- [ ] **Step 2: Write the memory**

Create `imaging-work-single-worktree.md` with frontmatter in the shape of `data-work-single-worktree.md` (`name: imaging-work-single-worktree`, a quoted one-line `description: "owner 2026-11-30: imaging and media-stack work runs from ../darkraise-framework-imaging only; epics in parallel as sub-sessions in temporary worktrees under it"`, and `metadata:` holding `node_type: memory` and `type: feedback`); the body states the rule (Global Constraints lines 1-4), then `**Why:**` (the owner wants one imaging worktree like `-ef`; M1 left eight per-epic worktrees to clean up by hand) and `**How to apply:**` (when a plan or skill would create `../darkraise-framework-<slug>` for imaging work, start a sub-session or sub-agent with worktree isolation from the home worktree instead), linking `[[data-work-single-worktree]]` and `[[media-plan-fast-track]]`. Add `- [Imaging work in one worktree](imaging-work-single-worktree.md) — owner 2026-11-30: one home worktree, parallel epics in temporary worktrees under it` to `MEMORY.md`. In `media-plan-fast-track.md` replace point 3 with "3. Epics run in parallel, at most three at a time, as sub-sessions in temporary worktrees under ../darkraise-framework-imaging (replaces the per-epic worktrees, 2026-11-30; see [[imaging-work-single-worktree]])."

- [ ] **Step 3: Close the register**

Run, with `<t1>` and `<t2>` the short shas of Task 1's and Task 2's commits:
`bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.3.0/scripts/register set docs/dforge/registers/2026-11-30-imaging-parallel-tracks.md 1 done --note "<t1>: CLAUDE.md imaging paragraph"`
`bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.3.0/scripts/register set docs/dforge/registers/2026-11-30-imaging-parallel-tracks.md 2 done --note "<t2>: programme spec parallel tracks and dependency map"`
`bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.3.0/scripts/register set docs/dforge/registers/2026-11-30-imaging-parallel-tracks.md 3 done --note "<t1>: home and temporary epic worktrees"`

- [ ] **Step 4: Verify**

Run: `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.3.0/scripts/register check docs/dforge/registers/2026-11-30-imaging-parallel-tracks.md && rg -c 'imaging-work-single-worktree' /root/.claude-alt/projects/-root-repositories-darkraise-framework/memory/MEMORY.md /root/.claude-alt/projects/-root-repositories-darkraise-framework/memory/media-plan-fast-track.md`
Expected: `register: 0 errors`, and a count of 1 in each memory file (A8, A9).
Run: `git diff master -- 'docs/dforge/specs/*data*' 'docs/dforge/registers/*data*'`
Expected: nothing (A7).

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/registers/2026-11-30-imaging-parallel-tracks.md
git commit -m "docs(registers): close the imaging parallel tracks rows"
```
