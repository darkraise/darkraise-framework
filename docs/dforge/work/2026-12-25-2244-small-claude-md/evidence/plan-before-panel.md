# A CLAUDE.md of 25 KB that stays small

**Panel:** -
**Approved:** -
**Closed:** -
**Lands by:** -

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
| `CLAUDE.md` alone | 54,600 (126 KB) | at most 10,800 (25,000 bytes at 0.43 a byte) |
| A session here | about 101,000 | about 57,000 |
| An agent here | about 93,000 | about 49,000 |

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
- Test counts stand in it four times (the suite size with the Data counts, `Darkraise.Core.Tests`, the CI floors), and every part of the Remote programme updated them. The floors themselves stand in `portable-tests.yml` and `ci.yml`, and `test_workflows.py` holds one of them (8150); the counts of a run are in its summary.
- `python3` is not installed on this PC; `python` is. CI has `python3`.
- Gate 11 reports any path under `src/Darkraise/Data/` or `src/Darkraise/Imaging/` as `owned:`, but applies only to a branch that changes the improvement roadmap, its registers or specs. This one does not; an epic of that programme must not be stacked on it before it is on master.
- Packages: only `README.md` is packed; a `CLAUDE.md` in a project folder reaches no package.
- Other worktrees: 13 of them have a `CLAUDE.md` equal to some version of master's; only `gamed-studio` (4 lines) and this checkout's Remote branches (21 lines) carry text of their own. Master has 14 new lines (Automation) that this checkout lacks.
- Not tried: that the host really loads a nested file here. A session started from this one is told not to read a folder's instructions, so it could not be shown: phase 1 tries it, before the rest is moved. If it fails, the map's "read it before" carries the load, and nothing else changes.
- Taken out or replaced: the test counts and floors, live on in the workflows and each run's summary (Decision 2). Everything else moves.

## Design decisions

- D1: **Where text goes.** The root keeps what binds every session. What belongs to one folder goes into that folder's `CLAUDE.md`, a kind of work that has no folder goes into a page under `docs/guides/`. Not `.claude/rules/` with `paths:`: it could cover a module's tests too, but it is one more place to look, and a reader outside the host would never find it.

  | File | What it takes from today's file | About |
  |---|---|---|
  | `CLAUDE.md` | the map of the guides; build, test, warnings, capture, app, orphans, csharpier, dispatch and tool-test commands in one line each; the memory cap, "CI once per epic"; Git workflow; Standing Rules; the testing rules that bind everywhere (no real HWND, trust the test run, one framework per project); design and engineering principles; one line per project | 20-24 KB |
  | `docs/guides/commands.md` | Build Commands, whole | 12 KB |
  | `docs/guides/ci.md` | CI, whole; the Start gate rule's procedure | 15 KB |
  | `docs/guides/projects.md` | External Dependency Projects, Tests & Samples | 12 KB |
  | `docs/guides/samples.md` | the samples of DI, Business, CQRS, REST, mail, HTML, Telegram, settings, proxies | 7 KB |
  | `docs/guides/README.md` | which old section went where, and the merge recipe | 3 KB |
  | `src/Darkraise/CLAUDE.md` | the core library's entries without the big modules; core namespaces | 12 KB |
  | `src/Darkraise/Data/`, `Remote/`, `Imaging/`, `Git/`, `Jobs/`, `Text/` `CLAUDE.md` | the module's entry, usage notes, worktree rule, its test and server commands' rules | 3-13 KB each |
  | `src/Darkraise.Win32UI/CLAUDE.md` | Win32UI Contracts, its architecture, namespaces | 11 KB |
  | `src/Darkraise.WpfEx/CLAUDE.md` | WPF conventions, samples, namespaces | 6 KB |
  | `src/Darkraise.Testing/CLAUDE.md` | Testing Framework | 3 KB |
  | `tests/CLAUDE.md` | Testing & Build Gotchas in full, HWND exceptions, traits | 8 KB |

- D2: **Lines move word for word**, one commit per move, so that a line can be found again and a merge has the same text to look for. Only the root's own lines are written shorter, and the full wording stands in the guide it points to.
- D3: **The map proves asked 2.** `evidence/line-map.tsv` has a row for every non-empty line of the old file: its number, `moved`, `reworded`, `elsewhere` or `dropped`, the file, the reason. `evidence/check_map.py` takes the old file from the commit the branch starts at, not today's, because the CI time plan and part 6 change it first. It fails on a line without a row; on a `moved` line that is not in its file word for word; on a `reworded` or `elsewhere` line of which a backticked name or a number is missing in the named file, unless the row names it as dropped; and on `dropped` without a reason.
- D4: **The guard for asked 4** is `tools/tests/test_guides.py`, in gate 16 and so in every push run. It is red when: what loads at the start (the root file, `.claude/CLAUDE.md`, rules without `paths:`) is over 25,000 bytes; the root holds an `@import`; another tracked `CLAUDE.md` is over 20,000 bytes; a guide the map names is missing, or a tracked guide is not in the map; a guide states a number of tests. Its message says where text belongs instead. Raising a limit is a change of that file, seen in a diff.
- D5: **At the desk too:** `tools/session-start.sh` prints one line when the root is over the limit, so that it is seen before a push. Nothing when it is not.
- D6: The tests that assert text read the guide that now holds it; the three root finders look for `Darkraise Framework.slnx`, as 22 others do. No assertion is weakened.
- D7: The two skills name the root's rules and `tests/CLAUDE.md`. The headings "Standing Rules" and "Testing & Build Gotchas" stay in the root, because old plans cite them.
- D8: **A merge of another branch (asked 6)**, as `docs/guides/README.md` will say it:
  1. In the branch: `git merge master`. On a conflict in `CLAUDE.md` take master's: `git checkout --theirs CLAUDE.md`.
  2. `git diff <old merge base> <old branch head> -- CLAUDE.md` shows the branch's own lines, conflict or not. The table there says which guide each old section became; put each line there.
  3. `python tools/tool-tests.py test_guides.py` is red when the old file came back.

  For the 13 worktrees that carry nothing of their own, step 1 is all. `gamed-studio` has 4 lines to place. Afterwards modules change different files, so two branches seldom meet in one.
- Interfaces: `line-map.tsv` is `line<TAB>verdict<TAB>file<TAB>note`; `check_map.py --base <sha>`; the map in the root is a list with one line a guide, path first in backticks, then when to read it.
- Out of scope: shortening the READMEs; new rules; the 45,000 tokens of host and plugins; the `CLAUDE.md` of other repositories.
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`. One compiler at a time, in the queue.

## Decisions for the owner

1. How does the branch land after the report? — recommended: `keep`, because your standing rule keeps a finished branch local without a merge or a push, and gates 5, 15 and 16 need the push that only you give.
   - `pull request`: pushed, and a pull request opened that you merge
   - `keep`: nothing is merged or pushed
   - `merge` is not offered: gates run on CI
2. May the test counts and the CI floors leave the guides for good? — recommended: yes, because each part has to correct them, and the workflows and each run's summary hold the true ones.
3. Is 25 KB 25,000 bytes? — recommended: yes, the stricter reading of 25,000 or 25,600.
4. Needed before the build: the CI time plan is finished and this checkout is clean; no other session works in it. Tried with `git status --short` and `git branch --show-current`. If master is not in the branch by then, gate 1 stays open for the landing, and D8's recipe carries master's 14 lines over.

## Approvals

None.

## Phases

### Phase 1: The map, and one guide as a trial
Delivers: asked 1, 2 · Needs: none · Changes: `src/Darkraise.WpfEx/CLAUDE.md`, `CLAUDE.md`, `evidence/` · about 30 KB to read
- `git switch -c feat/remote-claude-md` from the head the CI time plan left; note that commit as the base; commit this folder (`git add -f`)
- `evidence/check_map.py` and a `line-map.tsv` with a row for every line of the base's file, its place planned after D1
- Move the WPF text to `src/Darkraise.WpfEx/CLAUDE.md`
- Trial: two fresh agents, one reads a `.cs` file there with Read, one with `cat`; each says whether the WPF guide came into its context. The answers go to `evidence/nested-load.md`
- Check: `python <this folder>/evidence/check_map.py --base <base> --only src/Darkraise.WpfEx/CLAUDE.md`, and the same with one line taken out of the guide, which must fail

### Phase 2: The modules' guides
Delivers: asked 1, 2, 3 · Needs: phase 1 · Changes: the `CLAUDE.md` of core, Data, Remote, Imaging, Text, Win32UI and Testing; the four test files · about 65 KB to read
- Move the architecture entries, namespaces, principle 1a and the Win32UI contracts
- Repoint the two tests that assert text; change the three root finders
- Check: `check_map.py --base <base> --only` each of these guides

### Phase 3: Usage notes and pages
Delivers: asked 1, 2 · Needs: phase 1 · Changes: the guides of Git and Jobs, `tests/CLAUDE.md`, `docs/guides/` · about 70 KB to read
- Move Git and Jobs, the samples, commands, CI, projects and the testing rules; leave the counts and floors out by Decision 2
- Check: `check_map.py --base <base> --only` each of these files

### Phase 4: The root and its guard
Delivers: asked 1, 3, 4, 6 · Needs: phases 2, 3 · Changes: `CLAUDE.md`, `docs/guides/README.md`, `tools/tests/test_guides.py`, `tools/session-start.sh`, two skills · about 45 KB to read
- Write `test_guides.py` first and see it red on the root as it is; then the root by D1
- The table of old sections and the recipe; replay the recipe on `gamed-studio`'s four lines with `git diff` alone, in the scratchpad, and note where each goes
- Check: `check_map.py --base <base>` over the whole file, and `python tools/tool-tests.py test_guides.py`

## Sessions

Session 1: phases 1-2 · Session 2: phases 3-4 · Session 3: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 1): the root is at most 25,000 bytes, and its map names every guide with when to read it — `python tools/tool-tests.py test_guides.py`
- A2 (asked 1): a fresh agent that reads one file of `src/Darkraise/Git` can name a rule that stands only in that guide, and one that reads nothing there cannot — `evidence/nested-load.md`; where the host did not load it, the agent finds it by the map
- A3 (asked 2): every non-empty line of the base's file has its row and passes D3's rules — `check_map.py --base <base>`; the reviewer reads all `reworded`, `elsewhere` and `dropped` rows against the old text, and the report lists every dropped line with its reason
- A4 (asked 2): each owner rule of Git Workflow, Standing Rules and the HWND rules is in the root in its full sense, or the root says in one line when to read it — the reviewer, rule by rule
- A5 (asked 3): the four test classes pass — gate "Tests that read the guides"
- A6 (asked 3): `git grep -n 'CLAUDE\.md'` outside `docs/dforge` shows no reference to a section that is gone, and no guide states a test count — the reviewer, and `test_guides.py`
- A7 (asked 4): `test_guides.py` is red for each case of D4, each shown by a test on a fixture folder, and `session-start.sh` prints its line for a root of 25,001 bytes and none for one of 25,000
- A8 (asked 5): the first call of the Verify session and of one agent it starts, read with `evidence/session-start.py`, beside the numbers above; the report gives both. Expected about 57,000 and 49,000; more than 5,000 above is a finding
- A9 (asked 6): `docs/guides/README.md` names a target for every heading of the old file, and the replay of `gamed-studio`'s lines found a place for all four

## Gates

- Map complete: `python docs/dforge/work/2026-12-25-2244-small-claude-md/evidence/check_map.py --base <base>` — budget 10 s
- Guide tests: `python tools/tool-tests.py test_guides.py test_no_pipelines_in_tests.py` — budget 60 s
- Tests that read the guides: `tools/test.sh --project core "DataEntityModelAcceptanceTests|SimpleFormatsQaAcceptanceTests|ResamplingColourQaAcceptanceTests|ReadmeResamplingColourTests"` — budget 600 s, `heavy`
- Repository gates 2, 3 and 12: their commands in `docs/dforge/gates.md`, with `python` for `python3` — budget 30 s
- On CI: gates 5, 15 and 16 of `docs/dforge/gates.md`, by the push run after the owner's push
- Known: gate 1 while master is not in the branch; gates 4, 6, 10 and 14 are the nightly's

## Log
