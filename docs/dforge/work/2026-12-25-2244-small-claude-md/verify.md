# Verification: A CLAUDE.md of 25 KB that stays small

**Plan:** docs/dforge/work/2026-12-25-2244-small-claude-md/plan.md · **Branch:** feat/remote-claude-md · **Head:** 11e973b · **Date:** 2026-12-26
**Took:** 2.8 hours · 4 sessions · builds, and the turn behind another project's heavy run

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | name the script and D10 together | What do the guides say about running tests, when their command is `tools/test.sh` and your rule forbids it on this PC: without the rule beside it every session here is sent to a forbidden command | the script alone | asked 2; phases 4, 5 and 6; `docs/guides/commands.md`, `tests/CLAUDE.md`, `CLAUDE.md` | take the rule's sentence out of those three files |

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | `CLAUDE.md` holds only what every session needs, 25 KB at most; the rest is read when that work is done | done and checked | `wc -c CLAUDE.md` → 15,760 bytes, before 129,424; `test_guides.py` passes, so its map names all 16 guides. A main session and an agent each opened one file of `src/Darkraise/Git`: both transcripts show the core's and Git's guides loaded right after it and not before (`evidence/verify-session.md`) |
| 2 | No rule and no fact is lost | not verified | item 2: `master` has 14 newer lines of its own, some of them your rules, that can be carried only when it is merged in; owner: at that merge `python tools/guides-carry.py <merge base> master` until it ends with exit 0, each line's place is in `evidence/carry.md`. For this branch's own file it is shown: `check_map.py --base e3ad7d54d` → 696 lines, 691 moved word for word, 5 reworded, 0 dropped, 0 errors. The reviewer read each owner rule of Git Workflow, Standing Rules, HWND and CI in the root: all there in full sense. The 5: lines 39, 61, 121 and 317 lost only test counts or floors and their dates (Decision 2), line 113 gained a sentence. |
| 3 | What reads or writes `CLAUDE.md` goes on working or needs no update | done and checked | The four test classes that read it pass (225 tests, 0 fail, 3 skipped as named). No reference outside `docs/dforge` names a section that is gone, and no guide states a test count any more |
| 4 | The size cannot grow back unseen | done and checked | `test_guides.py` has a red case for each way back, and is in the list every push run runs; `session-start.sh` prints its line at 25,001 bytes and none at 25,000 |
| 5 | Tokens a session starts with, before and after | done and checked | First call of a session started by the cockpit: 83,490 → 34,110. Of an agent: about 80,130 → 30,823. One run of each after. A session you start yourself has more lists in its first call: about 101,000 → about 51,500, reckoned with the same saving, not measured (`evidence/verify-session.md`) |
| 6 | A merge of other worktrees stays easy | done and checked | The recipe in `docs/guides/README.md` with a target for all 44 old headings; `test_guides_carry.py` passes (10 tests); replayed on `master` and `feat/gamed-studio`, each line has a place (`evidence/carry.md`) |

A1's one line of the root without a reason in the plan is `tools/remote-check.sh`. It stays: it is one line, and it keeps a
Remote session, the most frequent kind in this checkout, from starting the full build after its first change.

## Gates

| Gate | Command | Result | Time of budget |
|---|---|---|---|
| Map complete | `python docs/dforge/work/2026-12-25-2244-small-claude-md/evidence/check_map.py --base e3ad7d54d` | pass | 1 s of 10 s |
| Guide tests | `python tools/tool-tests.py test_guides.py test_guides_carry.py test_remote_ci_scope.py test_no_pipelines_in_tests.py` | pass (39 tests, 0 fail) | 30 s of 60 s |
| Tests that read the guides | `bash evidence/guides_gate.sh evidence/gates/verify`, through `heavy.mjs`; 3 skipped, the ones the gate names; output in `evidence/gates/verify-gate.txt` | pass (225 tests, 0 fail) | 360 s of 980 s, after its turn |
| Scripts 2, 3 and 12 | `bash -c 'git ls-files "src/*.csproj" \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'`; run on 8584bfc, the fixes after it touch nothing it reads | pass | 1 s of 10 s |
| Gates 8, 9, 18 and 19 of `docs/dforge/gates.md`, by the reviewer | read: nothing to name, only guides changed under `src/` | pass | - |
| Gate 5 | the push run | on CI, until its run is read | - |
| Gate 15 | the push run | on CI, until its run is read | - |
| Gate 16 | the push run | on CI, until its run is read | - |
| Gate 20 | a dispatch with `rest=true`; belongs to the landing of the Remote branches, its classes that this work edits passed above | on CI, until its run is read | - |

## UI

None: the work has no user interface.

**Demo list for the owner:** none

## Review

**Reviewed:** 11e973b by dforge:judge-opus; 9 confirmed, 0 refuted
**Confirmed and not fixed:** none
**Not confirmed by the review:** asked 5, and the host's loading in asked 1: both need live sessions, and `evidence/verify-session.md` has shown them since

Fixed in 11e973b; the judge read the fixes and says `gone` of each, and that no check asks less:

- F2, Medium: the guard on test counts let "12,680 portable tests" through. It now also takes one word before `tests`.
- F5, Medium: the merge recipe called `python3`, which this PC does not have.
- F6, Medium: `guides-carry.py` did not read a new guide before `git add`, so its recipe never came to an end.
- F3, Low: one count was left in `docs/guides/commands.md`; fixed because A6 forbids it.
- F4, Low: Owner choice 1 did not name `tests/CLAUDE.md`.

The reviewers did not check whether old facts that moved word for word are still true of the code.

**Low, listed and not fixed:**

- F1 `docs/guides/ci.md`:11: "as above" points at the 30-minute rule, which now stands only in the root.
- F7 `CLAUDE.md`:161: `Darkraise.Testing.*` is called fixtures, but `Darkraise.Testing.CodeFixes.Tests` is an xUnit test project.
- F8 `CLAUDE.md`:132: says that `docs/guides/projects.md` has every project in full; six are not in it, `Darkraise.Fuzzing` and `Darkraise.Win32UIShowcase` among them.
- F9 `tools/tests/test_guides.py`:29: the wider guard would also be red on a sentence such as "exit 75 when tests …". No guide has one, and its message names the line.

## Not in scope, noticed

- About 20 other files of `tools/tests` start plain `bash`, which from Python on this PC is the launcher of WSL: all tool tests together are red here, not on CI. Item 3.
- The next plan here will meet: starting a process stalls for up to 100 s now and then on this PC.

## Next

1. **Recommended:** Accept asked 2 as open until `master` is merged in — its 14 newer lines cannot be carried before that · `Continue docs/dforge/work/2026-12-25-2244-small-claude-md/plan.md`
2. Fix the four Low findings before it lands — F7 and F8 are wrong lines in the file every session reads · `Continue docs/dforge/work/2026-12-25-2244-small-claude-md/plan.md`
3. Finish the CI time plan — its Verify is still open, and the push run it shapes holds gates 5, 15 and 16 of this one · `Continue docs/dforge/work/2026-12-25-2243-remote-ci-time/plan.md`
