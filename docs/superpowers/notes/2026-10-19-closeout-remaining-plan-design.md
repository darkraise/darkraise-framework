# Closeout remaining: one merged plan with parallel waves (design draft)

Status: design phase, 2026-10-19. No plan file written yet. This note is the authority for the next session.

## Request (owner, 2026-10-19)

"Merge all open items as one plan only, review and review them to utilize the parallel execution model." Closeout plans 1 to 3 (Parts D, A, E) are merged on `master` (HEAD 257b08a3 when this was written). Everything still open goes into one plan, executed through dr-superpowers parallel waves, reviewed to convergence (`/self-review`, `plan-lint`, plan-review rounds) before execution.

## Owner answers (2026-10-19, AskUserQuestion)

- Build XP-9 (Win32 interop dedupe, spec `docs/superpowers/specs/2026-10-19-win32-interop-dedupe-design.md`, revision 2) inside this plan.
- The public Automation `TrayIcon` is removed outright (spec revision 2), not marked obsolete first (this overrides OC-15's steer).
- Part B takes everything in spec section 6: defects (6.1), the editor test gaps and tidy items (6.2), the live-check pass (6.3), owner calls OC-2 to OC-12.
- Kept out as spec only or deferred: XP-10 managed JPEG/TIFF and XP-11 CoreText (specs await owner review), closeout row 33 ICC embedding (needs owner confirmation).

## Content to merge

| Source | Tasks | Notes |
|---|---|---|
| `docs/superpowers/plans/2026-10-19-closeout-engine-core.md` (Part C) | 29 | Its round-2 delta review has NOT run (round 1 had a Critical). Task 29 closes registers. |
| `docs/superpowers/plans/2026-10-19-closeout-menus.md` (Part F) | 41 | Uses contracts C1..Cn (37 uses outside code fences): namespace them on merge. Task 41 closes registers. Tasks 1, 3 to 6, 40 chain on `MenuPopup.cs` / `MenuPopupScrollTests.cs`. |
| `docs/superpowers/plans/2026-10-19-closeout-interlaced-png.md` (Part G) | 2 | Task 2 closes registers. |
| Part B, editor (plan 4) | NOT drafted | About 25 defects, 117 test gaps, 73 tidy items, 13 live-check items; triage note `docs/superpowers/notes/2026-10-18-framework-closeout-triage.md` (rows `ER-*`: 39 defect, 117 test-gap, 73 tidy, 29 owner, 174 close). Must also own `tools/drive.ps1` (live-check driver, SendInput only after confirming the foreground window is the demo's), `docs/superpowers/notes/2026-10-19-closeout-live-checks.md` (one line per check ID), plan 6's `CW-O-*` owed-check IDs, and closeout row 32. |
| XP-9 interop dedupe | NOT planned | From the spec above; drafted tasks go in the waves. |
| Closeout register rows still open | rows 3, 4, 9, 10, 11, 21, 26 to 29, 32 to 36 plus six deferred rows added at the end of plan 3 | Rows 9, 10 (XP-10, XP-11 specs) and 33 stay deferred with named blockers. Rows 34 to 36: second-mode Develop tool state and empty Surface combo (verify against the old commit), checkerboard-on-late-frame wait, compress capture PNGs with `ZLibStream` in both harness encoders. |

The three register-closing tasks (engine 29, menus 41, png 2) collapse into one final closing task in the merged plan (they all edit `docs/superpowers/registers/2026-10-18-framework-closeout.md` and `2026-10-09-cross-platform.md`).

## Facts established this session

- Parallel waves run each task in its own Agent worktree, at most 3 at once, merged per task with `scripts/wave merge`, then an integration check per wave (`~/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/reference/parallel-waves.md`). The plan header needs `**Parallelism:** waves`, `**Integration check:**`, `**Worktree setup:**`; every task needs `**Depends on:**`; no two tasks in a wave may share a file; risk-3 tasks, `**Executor:**` tasks and manifest/lockfile tasks run alone.
- The spec chose sequential because `tools/lib.sh` is not safe for concurrent checkouts: `kill_spawned_since` kills every process created after the stamp whose command line contains `darkraise` (it reaches sibling worktrees), and `build_server_shutdown` runs a machine-wide `dotnet build-server shutdown`. `tools/orphans.ps1` also lists every darkraise process. **Wave 1 must be a solo foundation task** that scopes kills and orphan listing to the task's own checkout path, stops the shared build-server shutdown when another checkout may be building (for example `--disable-build-servers` / no shared compilation under waves), and proves it by running two `tools/test.sh` runs at once in two worktrees.
- Captures park and move the real cursor, and the live-check pass drives the shared desktop: every task that runs `tools/capture.sh`, `tools/app.sh` or `drive.ps1` runs alone in its wave (treat the desktop as one shared file). The live-check pass and acceptance go last.
- Other shared resources to check in the foundation task: the demo's sample BMP in `%TEMP%/<process>`, a single-instance mutex in the demo (verify it is off for captures), `%LOCALAPPDATA%` test files.
- The existing plans are well partitioned by file: only 18 of 145 files are shared by more than one task (register files, the `MenuPopup.cs` chain, `TextBox.cs` m8/m13/m37, a few test files). The parser and per-task file table are in `.superpowers/plan-work/parse.py` and `tasks.json` (git-ignored scratch).
- Integration check cost: a full-suite check after every wave would be long (about 70 existing tasks give roughly 25 waves or more). Proposed: `tools/build.sh` plus `tools/test.sh --project core,win32ui,editor --exclude-trait Category=Corpus --exclude-trait Category=Timing`; the foundation task measures its duration and the plan records it. Decide before writing the header.
- Plan scope is too large to review in one pass: shard plan-review rounds by part (the merged plan will be well over 10,000 lines).

## Work remaining (in order)

1. Draft Part B tasks (shard the drafting across subagents by area: defects 6.1, test gaps, tidy, live-check with `drive.ps1`; read the triage rows and the editor code; follow the format of the existing plans: Files, Interfaces, Items, Triage, Implementer, Evaluation, full code and tests).
2. Draft the XP-9 tasks from its spec (TrayIcon removed outright).
3. Run the engine-core plan's owed round-2 delta review (workspace `.superpowers/sdd/2026-10-19-closeout-engine-core`, `plan-round-1.md` is the round-1 copy) or fold it into the merged review.
4. Write the foundation tooling task, the final closing/acceptance task, and merge everything into `docs/superpowers/plans/2026-10-19-closeout-remaining.md`: renumber tasks, namespace the menus contracts, merge Global Constraints and Contracts, add `**Depends on:**`, compute waves from the file table (max 3 wide, desktop tasks alone, foundation first, closing last), write the header lines. Set rows `planned` with `scripts/register set ... planned --assigned <plan>` and put `**Items:**` on tasks.
5. `scripts/plan-lint` to 0 errors, the self-review (`/self-review` to convergence per CLAUDE.md), plan-review rounds per `writing-plans`, then handoff for execution (`Execution: subagent`, `claude --model sonnet --effort high`).
