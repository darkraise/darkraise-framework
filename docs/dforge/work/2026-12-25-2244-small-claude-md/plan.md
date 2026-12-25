# A CLAUDE.md of 25 KB that stays small

**Panel:** requirements, design, feasibility, verification, then feasibility and verification again, by judge-fable; judge judge-opus; 24 confirmed and fixed, 0 refuted, and the judge's 3 Low findings on the fixes fixed
**Approved:** 2026-12-25, as recommended, all five; with one change: `tools/test.sh` never runs on this PC (D10)
**Branch:** feat/remote-claude-md
**Closed:** -
**Lands by:** keep

## Asked

1. `CLAUDE.md` holds only what every session needs, 25 KB at most; what belongs to one module or one kind of work is read only when that work is done, by the host's own means (a `CLAUDE.md` in the module's folder, which is loaded when a file there is read, or a page that the root file names in one line with when to read it).
2. No rule of the owner's and no fact that work relies on is lost: each line of today's file has a place, is said once elsewhere already, or is named as dropped with the reason.
3. What reads or writes `CLAUDE.md` today (tests, scripts, skills, hooks, test counts that every part has to update) goes on working or needs no update any more.
4. The size cannot grow back unseen.
5. Say how many tokens a session starts with before and after.
6. Other worktrees change `CLAUDE.md` on their branches too: say how a merge of theirs stays easy.

Also said: built on a branch `feat/remote-claude-md` in this checkout, as an auto run, after the CI time plan.

## Tokens at the start (asked 5)

| | Before, measured | After, expected |
|---|---|---|
| `CLAUDE.md` alone | 54,600 (126 KB) | about 8,700 (20,000 bytes at 0.43 a byte); never over 10,800, the limit of 25,000 bytes |
| A session here | about 101,000 | about 55,000 |
| An agent here | about 93,000 | about 47,000 |

- What is left, about 45,000, is the host, plugins, skills and MCP servers: a session in the home folder, with no `CLAUDE.md`, starts there. This plan does not touch it (`deferred.md`).
- Work in a module loads its guides on top: in Data the core's and Data's, at most 40 KB together, 17,000 tokens; mostly less.
- How it was measured: `evidence/measured-before.md`. Verify measures "after" on real sessions.

## What reading the code found

- Left from before: the contract's search printed nothing open on this file. One old finding (`2026-12-22-0434-remote-land-foundation/verify.md`, R3.3) is about its text on refreshing a server, which has since been corrected.
- Where the bytes are: architecture lists 45 KB, samples and usage notes 28 KB (Git alone 11), CI 14, commands 12, testing rules 8, standing rules 4, Git workflow 2.4. The Data entry is one line of 7.9 KB, Remote's one of 4.3 KB.
- The host (code.claude.com/docs/en/memory): a folder's `CLAUDE.md` loads once Claude reads, writes or edits a file there, a `cat` or `head` of one file included; after a compaction it loads again on demand. The docs name no trigger for Grep, Glob or running a script. `@imports` in the root load at the start and save nothing. Files loaded on demand are cut at 40,000 characters on a 200K window.
- The guides load by folder, but a module's tests stand in another folder, and `sourced` tells its sessions to read `../darkraise-framework-sourced/CLAUDE.md` from outside. So the root's map says "read it before you work there" and does not rest on the loading alone.
- Two acceptance tests assert text of `CLAUDE.md`: `DataEntityModelAcceptanceTests.A21_the_claude_md_data_entries…` (13 names and the namespace line of Data) and `ReadmeResamplingColourTests.The_records_are_written` (the line `1a. ` and the line `- **Imaging/** - the image engine`).
- Three acceptance files find the repository root by the first `CLAUDE.md` above the binaries (`data-entity-model.acceptance.cs:3429`, `simple-formats-qa.acceptance.cs:561`, `resampling-colour.qa-acceptance.cs:3243`). A `tests/CLAUDE.md` would send the first two to `tests/`. The 22 other root finders look for `Darkraise Framework.slnx`.
- No script, workflow or hook reads the file. The skills `next-phase` and `self-review` name its sections "Standing Rules" and "Testing & Build Gotchas". dforge reads "the project's rules: its `CLAUDE.md`".
- Test counts stand in it four times (the suite size with the Data counts, `Darkraise.Core.Tests`, the CI floors), and every part of the Remote programme updated them. Row 16 of `docs/dforge/registers/2026-12-13-verification-speed.md`, open, asks to correct the suite-size line. The floors themselves stand in `portable-tests.yml` and `ci.yml`, and `test_workflows.py` holds one of them (8150); the counts of a run are in its summary.
- `python3` is not installed on this PC; `python` is. CI has `python3`.
- Gate 11 reports any path under `src/Darkraise/Data/` or `src/Darkraise/Imaging/` as `owned:`, but applies only to a branch that changes the improvement roadmap, its registers or specs. This one does not; an epic of that programme must not be stacked on it before it is on master.
- Packages: only `README.md` is packed; a `CLAUDE.md` in a project folder reaches no package.
- Other worktrees: 13 of them have a `CLAUDE.md` equal to some version of master's; only `gamed-studio` (4 lines) and this checkout's Remote branches (21 lines) carry text of their own. Master's file differs from this branch's base by 14 lines added and 10 removed: the HWND exceptions, the Automation list and the Win32UI namespace line.
- The CI time plan (`2026-12-25-2243-remote-ci-time`), built before this one, changes what a push of `feat/remote*` runs: only the Remote part. The classes on Data and Imaging run in its new gate 20 and on master, and each tool test file must stand in its list `remote` or `rest`, or `test_remote_ci_scope.py` is red.
- Not tried: that the host really loads a nested file here. A `claude` process started from a session is told not to read a folder's instructions, so my throwaway folders showed nothing. A session the cockpit starts, and the agents of its Agent tool, are not such processes: both had the root file in their first call (`evidence/measured-before.md`). Phase 1 tries both kinds and reads the answer from the transcript. If one does not load, the map's "read it before" carries it, and the report says so as a gap.
- Taken out or replaced: the test counts and floors, live on in the workflows and each run's summary (Decision 2). Everything else moves.

## Design decisions

- D1: **Where text goes.** The root keeps what binds every session. What belongs to one folder goes into that folder's `CLAUDE.md`, a kind of work that has no folder goes into a page under `docs/guides/`. Not `.claude/rules/` with `paths:`: it could cover a module's tests too, but it is one more place to look, and a reader outside the host would never find it.

  | File | What it takes from today's file | About |
  |---|---|---|
  | `CLAUDE.md` | the map of the guides; build, test, warnings, capture, app, orphans, csharpier, dispatch and tool-test commands in one line each; the rules of the CI section that bind every session, in full: 30 minutes at most, go on working and wait only in the background, one CI run per epic, the memory cap; Git workflow with the Data and Remote worktree rules in full, because a session picks its worktree before it reads a file there; Standing Rules; the testing rules that bind everywhere (no real HWND, trust the test run, one framework per project); design and engineering principles in short; one line per project | at most 20 KB |
  | `docs/guides/commands.md` | Build Commands, whole | 12 KB |
  | `docs/guides/ci.md` | CI, as the CI time plan leaves it, without the floors; the Start gate rule's procedure | 15 KB |
  | `docs/guides/projects.md` | External Dependency Projects, Tests & Samples | 12 KB |
  | `docs/guides/samples.md` | the samples of DI, Business, CQRS, REST, mail, HTML, Telegram, settings, proxies | 7 KB |
  | `docs/guides/README.md` | which old section went where, and the merge recipe | 3 KB |
  | `src/Darkraise/CLAUDE.md` | the core library's entries without the big modules; core namespaces | 12 KB |
  | `src/Darkraise/Data/`, `Remote/`, `Imaging/`, `Git/`, `Jobs/`, `Text/` `CLAUDE.md` | the module's entry, usage notes, its test and server rules | 3-13 KB each |
  | `src/Darkraise.Win32UI/CLAUDE.md` | Win32UI Contracts, its architecture, namespaces | 11 KB |
  | `src/Darkraise.WpfEx/CLAUDE.md` | WPF conventions, samples, namespaces | 6 KB |
  | `src/Darkraise.Testing/CLAUDE.md` | Testing Framework | 3 KB |
  | `tests/CLAUDE.md` | Testing & Build Gotchas without the suite counts, HWND exceptions, traits | 8 KB |

- D2: **Lines move word for word**, one commit per move, copied by a script (`evidence/move.py`) from the old file by line number and not typed again, so that a line can be found again and a merge has the same text to look for. Only the root's own lines are written shorter, and the full wording stands in the guide it points to. The root is finished at 20,000 bytes or less, so that the next rules have 5,000 bytes of room.
- D3: **The map proves asked 2.** `evidence/line-map.tsv` has a row for every non-empty line of the old file, its number, the phase that moves it, `moved`, `reworded`, `elsewhere` or `dropped`, the file, the reason. `evidence/check_map.py` takes the old file from the commit the branch starts at, not today's, because the CI time plan and part 6 change it first. It fails on a line without a row; on a `moved` line that is not in its file word for word; on a `reworded` or `elsewhere` line of which a backticked name or a number is missing in the named file, unless the row names it as dropped; and on `dropped` without a reason. Of each `moved` line the file must hold at least as many as rows send there, so that a lost fence or brace shows. Phase 1 writes line, phase and planned file for all lines, down to single lines within Core Library, Testing & Build Gotchas and Namespace Conventions; the phase that moves a line writes the verdict. A row without a phase fails at once, one without a verdict fails its phase's check and the whole one.
- D4: **The guard for asked 4** is `tools/tests/test_guides.py`, entered in the list `remote` of the CI time plan's split, so that it runs in every push run of every branch. It is red when: what loads at the start (the root file, `.claude/CLAUDE.md`, rules without `paths:`) is over 25,000 bytes; the root holds an `@import`; another tracked `CLAUDE.md` is over 20,000 bytes; a guide the map names is missing, or a tracked guide is not in the map; a guide states a suite's size or floor: `--minimum-expected-tests` with a number, or a number before `tests` or `xUnit results`, or `on xUnit`, punctuation between them allowed, but for the exact phrase `20,000 empty tests` (a benchmark's input). One of its tests finds the file's own name in the list `remote`, so that it cannot slip into `rest`. Its message says where text belongs instead. Raising a limit is a change of that file, seen in a diff.
- D5: **At the desk too:** `tools/session-start.sh` prints one line when the root is over the limit, so that it is seen before a push. Nothing when it is not. Its test copies `session-start.sh` and `lib.sh` into a throwaway repository, because they find the root from their own place, ends each run after 30 s, and starts `shutil.which("bash")`, because plain `bash` from Python is the WSL launcher on this PC; it is not skipped on Windows.
- D6: The tests that assert text read the guide that now holds it; the three root finders look for `Darkraise Framework.slnx`, as 22 others do. No assertion is weakened.
- D7: The two skills name the root's rules and `tests/CLAUDE.md`. The headings "Standing Rules" and "Testing & Build Gotchas" stay in the root, because old plans cite them.
- D8: **A merge of another branch (asked 6).** One rule, as `docs/guides/README.md` will say it: the small file always wins, and the other side's own lines are carried over.
  1. Note the merge base and the branch's head, then `git merge master`, and `git checkout master -- CLAUDE.md`, conflict or not.
  2. `python tools/guides-carry.py <merge base> <branch head>` prints each line that side added to `CLAUDE.md` and that no guide holds, with the guide its old section became, and each line it removed that a guide still has. Put them where it says. A line both sides changed counts as held when all its backticked names and numbers stand in one guide.
  3. It ends with exit 0 when nothing is left, and `test_guides.py` is red when the big file came back.

  For the 13 worktrees that carry nothing of their own, step 1 is all. `gamed-studio` has 4 lines to place. Afterwards modules change different files, so two branches seldom meet in one.
- D9: **This branch's own merge of master** is the other way round: the small file is ours (`git checkout <our head before the merge> -- CLAUDE.md`), and the lines to carry are master's, `guides-carry.py <merge base> master`. It is done when the Remote branches land, not in the run, whose sessions merge nothing (`deferred.md` 2).
- D10: **`tools/test.sh` never runs on this PC** (owner, 2026-12-25). Tests run as one build through the queue `dq`, then the built test program with a filter, each with its own time limit (`--limit`) and, for the programs, an end of their own (`--timeout`). `dq` stands in `tools/dq/` once the CI time plan is built; it runs from Git Bash only. Its exit 75 means that nothing was run: start the same command again. Building the acceptance project builds `Darkraise.Tests` too.
- Interfaces: `line-map.tsv` is `line<TAB>phase<TAB>verdict<TAB>file<TAB>note`; `check_map.py --base <sha> [--phase <n>]`; `guides-carry.py <merge base> <other side>`, exit 1 while something is left; the root counts as a guide, empty lines do not count; the map in the root is a list with one line a guide, path first in backticks, then when to read it.
- Out of scope: shortening the READMEs; new rules; the 45,000 tokens of host and plugins; the `CLAUDE.md` of other repositories.
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`. One compiler at a time, in the queue.

## Decisions for the owner

1. How does the branch land after the report? — recommended: `keep`, because your standing rule keeps a finished branch local without a merge or a push, and gates 5, 15 and 16 need the push that only you give.
   - `pull request`: pushed, and a pull request opened that you merge
   - `keep`: nothing is merged or pushed
   - `merge` is not offered: gates run on CI
2. May the test counts and the CI floors leave the guides for good? — recommended: yes, because each part has to correct them, and the workflows and each run's summary hold the true ones.
3. Is 25 KB 25,000 bytes? — recommended: yes, the stricter reading of 25,000 or 25,600.
4. The branch stands on the Remote parts that have not landed (145 commits). So the small file reaches master and the other worktrees only with them; until then only sessions in this checkout start smaller. — recommended: yes, as you asked, because this is where the most sessions run now. The other way is a branch from master in a worktree of its own: sooner for everybody, but the CI and Remote lines would then be moved twice.
5. Needed before the build: the CI time plan is finished and nothing of another session is uncommitted here, and none works in it. Tried with `git status --short -- src tests tools docs .github CLAUDE.md`, which prints nothing, `git branch --show-current`, and `ls tools/dq/dq`.

## Approvals

None.

## Phases

### Phase 1: One guide as a trial (done)
Delivers: asked 1, 2, 3 · Needs: none · Changes: `src/Darkraise.WpfEx/CLAUDE.md`, `CLAUDE.md`, three acceptance files, `evidence/` · about 25 KB to read
- `git switch -c feat/remote-claude-md` from the head the CI time plan left; that commit is the base; commit this folder (`git add -f`)
- `evidence/check_map.py` and `evidence/move.py`; `line-map.tsv` with line, phase and planned file for every line, by section ranges from the headings; move the WPF lines
- The three root finders look for `Darkraise Framework.slnx`
- Trial: a fresh agent by Read and another by `cat` open a `.cs` file there. `evidence/nested-load.md` says for each whether its transcript has the guide after that call. This session does not count, because it wrote the guide itself; the main session is tried in Verify (A2)
- Check: `check_map.py --base <base> --phase 1`, and the same with one line taken out of the guide, which must fail

### Phase 2: The modules' guides (done)
Delivers: asked 1, 2, 3 · Needs: phase 1 · Changes: the `CLAUDE.md` of core, Data, Remote, Imaging, Text, Win32UI and Testing; the two tests that assert text · about 60 KB to read
- Move the architecture entries, namespaces, principle 1a and the Win32UI contracts, with their rows; repoint the two tests
- The gate "Tests that read the guides", in the background, one command after the other, each only when the one before ended with exit 0. It compiles the changed tests, and session 1 ends only when all three have passed:
  1. `tools/dq/dq --limit 560 dotnet build tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj -c Release -m:2 -nologo -v q`
  2. `tools/dq/dq --limit 300 tests/Darkraise.Acceptance.Tests/bin/Release/net10.0/Darkraise.Acceptance.Tests.exe --no-ansi --timeout 280s --minimum-expected-tests 222 --filter "FullyQualifiedName~DataEntityModelAcceptanceTests|FullyQualifiedName~SimpleFormatsQaAcceptanceTests|FullyQualifiedName~ResamplingColourQaAcceptanceTests"`
  3. `tools/dq/dq --limit 120 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.exe --no-ansi --timeout 100s --minimum-expected-tests 3 --filter "FullyQualifiedName~ReadmeResamplingColourTests"`
- Check: `check_map.py --base <base> --phase 2`

### Phase 3: Git, Jobs and the samples (done)
Delivers: asked 1, 2 · Needs: phase 1 · Changes: the guides of Git and Jobs, `docs/guides/samples.md` · about 50 KB to read and write
- Move them with their rows
- Check: `check_map.py --base <base> --phase 3`

### Phase 4: Commands and CI (done)
Delivers: asked 1, 2, 3 · Needs: phase 1 · Changes: `docs/guides/commands.md`, `docs/guides/ci.md` · about 55 KB to read and write
- Move them with their verdicts; leave the floors out by Decision 2
- Check: `check_map.py --base <base> --phase 4`

### Phase 5: Projects and testing rules (done)
Delivers: asked 1, 2, 3 · Needs: phase 1 · Changes: `docs/guides/projects.md`, `tests/CLAUDE.md`, row 16 of the register · about 45 KB to read and write
- Move them with their verdicts; leave the counts out by Decision 2, and close row 16 with that reason
- Check: `check_map.py --base <base> --phase 5`

### Phase 6: The root and its guard (done)
Delivers: asked 1, 2, 3, 4, 6 · Needs: phases 2, 3, 4, 5 · Changes: `CLAUDE.md`, `docs/guides/README.md`, `tools/tests/test_guides.py`, the list `remote` of the tool tests, `tools/guides-carry.py` with its test `test_guides_carry.py`, `tools/session-start.sh`, two skills · about 55 KB to read
- Write `test_guides.py` first and see it red on the root as it is; then the root by D1, with the rows of what stays
- The table of old sections and the recipe; replay `guides-carry.py`, which only reads, on `gamed-studio`'s 4 lines and on master's 14 added and 10 removed, and note in `evidence/carry.md` where each goes
- Check: `check_map.py --base <base>` over the whole file, and `python tools/tool-tests.py test_guides.py test_guides_carry.py test_remote_ci_scope.py`

## Sessions

Session 1: phases 1-2 · Session 2: phases 3-5 · Session 3: phase 6 · Session 4: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 1): the root is at most 20,000 bytes, and its map names every guide with when to read it — `python tools/tool-tests.py test_guides.py` and `wc -c CLAUDE.md`. The reviewer names each line of the root that a session on some other module could do without; each one named moves or gets its reason in the report
- A2 (asked 1): in Verify a main session and an agent each open one file of `src/Darkraise/Git` for another reason, and each transcript shows that guide loaded after it, and not before. A kind that does not load it is a gap in the report, not a pass
- A3 (asked 2): every non-empty line of the base's file has its row and passes D3's rules — `check_map.py --base <base>`; the reviewer reads all `reworded`, `elsewhere` and `dropped` rows against the old text, and the report lists every dropped line with its reason
- A4 (asked 2): each owner rule of Git Workflow, Standing Rules and the HWND rules is in the root in its full sense, the two worktree rules and the CI rules D1 names among them; only the exceptions to the HWND rule and the Start gate's procedure may stand in a guide that the root names in the same line — the reviewer, rule by rule
- A5 (asked 3): the four test classes pass — gate "Tests that read the guides"
- A6 (asked 3): `git grep -n 'CLAUDE\.md'` outside `docs/dforge` shows no reference to a section that is gone, and no guide states a test count — the reviewer, and `test_guides.py`
- A7 (asked 4): `test_guides.py` is red for each case of D4, each shown by a test on a fixture folder, the old texts `--minimum-expected-tests`: 8150 and `core 69,533 on xUnit` among them; it finds itself in the list `remote`; and `session-start.sh` prints its line for a root of 25,001 bytes and none for one of 25,000
- A8 (asked 5): the first call of the Verify session and of one agent it starts, read with `evidence/session-start.py`, beside the numbers above; the report gives both. Expected about 55,000 and 47,000. Like is compared with like: from both numbers of a pair the session's first message is taken off, and more than 5,000 above is a finding
- A9 (asked 6): `docs/guides/README.md` names a target for every heading of the old file, `evidence/carry.md` has a place for each line of both replays, and `test_guides_carry.py` shows on a fixture repository: a lost line, a line both sides changed, a removed line, a clean merge

## Gates

- Map complete: `python docs/dforge/work/2026-12-25-2244-small-claude-md/evidence/check_map.py --base <base>` — budget 10 s
- Guide tests: `python tools/tool-tests.py test_guides.py test_guides_carry.py test_remote_ci_scope.py test_no_pipelines_in_tests.py` — budget 60 s
- Tests that read the guides: `bash docs/dforge/work/2026-12-25-2244-small-claude-md/evidence/guides_gate.sh docs/dforge/work/2026-12-25-2244-small-claude-md/evidence/gates/verify` — budget 980 s, `heavy`
  Run it in the background: a build here took 83 to 533 s, and `dq` may wait up to 420 s before each part. It builds the acceptance project, then runs all 225 tests of the four classes side by side in one place of the queue (44 s), and is red on any other count, or a skip other than the three it names. Changed in phase 2, see the Log
- Scripts 2, 3 and 12: `bash -c 'git ls-files "src/*.csproj" | LC_ALL=C sort | diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` — budget 10 s
- Gates 8, 9, 18 and 19 of `docs/dforge/gates.md`, by the reviewer: their paths match the new guides; expected "nothing to name", as no type, kernel or picture changes
- On CI: gates 5, 15 and 16 by the push run after the owner's push, which holds the Remote part; gate 20, `rest=true`, holds the Data and Imaging classes this plan edits, which the third gate above has run here
- Known: gates 1, 13 and 20 belong to the landing of the Remote branches; 4, 6, 10 and 14 to the nightly

## Log

- 2026-12-26 · phase 1 · Built from e3ad7d5: `feat/remote-claude-md` was already made from the head the CI time plan left, so the build stays on it; that commit is the base of every check
- 2026-12-26 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 1 · The CI time plan is not finished (Decision 5): its run 51821351703 and its Verify are left, and its Log has the owner's word that this checkout is needed for another plan meanwhile. Nothing of it is uncommitted, so this build goes on
- 2026-12-26 · phase 1 · Both agents loaded the nested guide after their call, by Read and by `cat` (`evidence/nested-load.md`)
- 2026-12-26 · phase 1 · `move.py` writes each guide from `evidence/layouts/`, where `@@ 12-20` stands for lines of the base's file. Until phase 6 the root is the base without the lines already moved, plus the map so far, so that no commit has a text twice or a guide the root does not name
- 2026-12-26 · phase 1 · The engineering principles go in full to `src/Darkraise/CLAUDE.md`, which D1's table does not say: the root has them in short, D1 wants the full wording in a guide, and this is the one that every C# project's session can be sent to
- 2026-12-26 · phase 2 · The gate's first run: 221 of 222 without a failure (3 skipped: no database server, no generated corpus), `a29_no_project_and_no_native_import_are_added_and_the_core_is_strict` red (`evidence/gates/guides-phase2.txt`). Not by this work: it gave git the 3,544 paths of a fixed old range as arguments, 292,095 characters where Windows takes 32,767, so it never could pass on this PC. The test is changed: git lists all added files of the range and C# keeps those of the same paths, with `--no-renames`, so a project that was moved in counts too. It asks for no less; `a29_the_range_check_names_a_project_its_range_adds` shows that it still finds one
- 2026-12-26 · phase 2 · The gate's second run: all green, and yet exit 9 (`evidence/gates/guides-phase2-second.txt`), because the platform does not count a skipped test for `--minimum-expected-tests`, tried on two filters: the 222 of the plan is what the filter lists, and three of those skip here (two need a PostgreSQL server, one a corpus that is not generated). So the gate's command is changed, in the Gates too: `evidence/guides_tests.sh` holds the whole 222 and 3, a floor on those that run, and the names of the only three that may skip. That asks for more than before: a fourth skip was not named by the old one. It was seen red with a wrong count and with a wrong skip
- 2026-12-26 · phase 2 · The classes run side by side in one place of `dq`, the long one in four parts whose last is "all the others leave": 44 s for what took about 70 s one after the other. Last run: 225 tests, 222 passed, 3 skipped as named (`evidence/gates/phase2/`)
- 2026-12-26 · phase 4 · Only line 61 is written anew: its three floors are gone (Decision 2), and the line says that the workflow holds them. The introduction of `docs/guides/commands.md` says D10, because the page describes `tools/test.sh` whole
- 2026-12-26 · phase 4 · Owner choice 1 (name the script and D10 together): what the guides and the root say about running tests, when their command is `tools/test.sh` and D10 forbids it on this PC — because without it every session here is sent to a forbidden command, and D10 is the owner's own rule; not the script alone; affects asked 2, phases 4, 5 and 6, `docs/guides/commands.md`, `tests/CLAUDE.md`, `CLAUDE.md`
- 2026-12-26 · phase 5 · Lines 121 and 317 are written anew without their counts (Decision 2); line 121 keeps what is no count: the hosts, what each leaves out, which servers' counts differ, how to run. Row 16 of the register is `done` with that reason, since its register knows no state for "not needed any more". Gate 11 does not apply: the roadmap does not name this register
- 2026-12-26 · phase 6 · `test_guides.py` was seen red on the base's root in a fixture folder: 129,424 bytes, and the counts of lines 61, 121 and 317. The root is 15,760 bytes now
- 2026-12-26 · phase 6 · Line 113, the HWND rule, is `reworded`: it stands word for word, and after it one sentence names `tests/CLAUDE.md` for the exceptions, as A4 wants them named in the same line
- 2026-12-26 · phase 6 · `test_remote_ci_scope.py` was red on this PC, in `test_the_step_is_red_when_either_program_is` alone, and not by this work: it started plain `bash`, which from Python is the launcher of WSL here (D5). It starts `shutil.which("bash")` now, and asks for the same as before
- 2026-12-26 · phase 6 · `guides-carry.py` also prints a line that it counts as held by its names and numbers alone (D8), for a person to compare the words; its exit code stays as D8 says
- 2026-12-26 · phase 6 · Noticed: about 20 other files of `tools/tests` start plain `bash` too, so on this PC they run in WSL or fail; CI is not touched by it
- 2026-12-26 · Verify · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · Verify · The review confirmed three Medium findings, all fixed: the guard of D4 let "12,680 portable tests" through, one word between the number and `tests`, so its exemption for the benchmark's input was never used (F2; it asks for more now); the merge recipe called `python3`, which this PC lacks (F5); `guides-carry.py` did not read a new guide before `git add` (F6)
- 2026-12-26 · Verify · F3 was Low and is fixed too, because A6 says that no guide states a test count: line 39 of the old file, in `docs/guides/commands.md`, is `reworded` without its 13. F4, the same: Owner choice 1 names `tests/CLAUDE.md` and phase 5 now
- 2026-12-26 · Verify · The owner accepts asked 2 as open until `master` is merged in, and has the Low findings F1, F7, F8 and F9 fixed. For F9 the guard no longer takes a word such as "when", "the" or "run" between a number and `tests`; a compound such as "in-process" is still taken (F10, which the judge found in the first form of this fix)
