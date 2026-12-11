# Start gate — design

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

Epic M1 #1 of the framework improvement programme (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`),
requirement R1. Roadmap: `docs/dforge/roadmaps/framework-improvement.md`. Register:
`docs/dforge/registers/2026-12-10-start-gate.md`.

## Decisions

Each line is a question asked on 2026-12-10 and the owner's answer, quoted.

1. **Process.** "How should the Start gate epic … be run: fast mode, fast mode for this session, or the full dforge
   flow?" — "Full dforge flow (Recommended)".
2. **Approach.** "Where should R1's two checks live?" — "History-checking gate (Recommended)": one script,
   `tools/gates/start_gate.py`, declared as a merge gate, which checks from git history that each epic spec's first
   commit already held master, and that the branch changes no media- or data-owned folder; the only new step at epic
   start is "merge master before committing the spec", written in `CLAUDE.md`; no new file format. Rejected: a start
   script that writes a `Synced with master: <sha>` line into each spec (one more step and convention), and a
   session-start warning (checks nothing after the fact, so R1 would not be testable).
3. **Owned scope.** "Which folders count as owned by the media and data programmes for R1's second check?" —
   "src/ folders only (Recommended)": exactly the programme spec's §5 list. The shared fuzz harness and the Imaging
   test guards stay open to every programme (this programme's stack changes 14 files there today).
4. **Confirmation.** "How should the gate learn of your confirmation?" — "A confirmations file (Recommended)":
   `tools/gates/finished-programmes.txt`, empty at first, one line per finished programme with the date and the
   owner's words; a line is added only at the owner's request.
5. **At start.** "How should a miss be prevented at the moment an epic's spec is committed?" — "Rule plus start mode
   (Recommended)": `start_gate.py --start`, run under a `CLAUDE.md` standing rule right before a programme epic's
   spec is committed; nothing blocks a commit, and the merge gate catches a skipped run. Rejected: a commit hook in
   `tools/git-guard.sh`, which every worktree runs, so the media and data programmes' spec commits would be held to
   the rule too.
6. **Evidence source (ruled while writing the spec; asked at the spec review as A3's question).** Decision 2 said
   "every master commit dated before" the spec's commit. Master is mostly fast-forwarded (619 of the 660
   first-parent commits since 2026-11-20 have one parent), so a commit's date is not when it reached master: on the
   six epic specs so far the date rule reports five misses, two of them false. The gate reads master's reflog
   instead, which records each move of the ref with its local time and which every worktree shares; it reports
   three misses (Settings, Game formats, Frame counters), all real.
7. **Cutoff (ruled while writing the spec; narrowed by Fable's review).** A spec whose path is already in the tree of
   the commit that adds `start_gate.py` is not judged. The three earlier misses, and this epic's own spec, are not
   judged; register row 3 names the three misses so the M1 close sees them.

8. **A3.** "May the gate read master's local reflog, which is kept 90 days and exists only on this dev host, to learn
   what master held when a not-yet-merged epic spec was committed?" — "Right".
9. **Old misses.** "How should those three misses be recorded?" — "Register row (Recommended)".
10. **Early CI.** "Run CI early on the pushed branch?" — "No early run (Recommended)".

11. **Worktree.** "Where should the Start gate plan run?" — "Work in place on a new branch — leave this checkout
    alone until the run finishes".
12. **Approval.** "Approve the Start gate spec?" — "Approve and run unattended" (2026-12-10).

Early CI: none

Finish: keep

Worktree: in-place

## 1. Problem

R1 has two clauses. The first, "the workspace branch is synced with `master` before each epic starts", is checked
today only at merge time, by gate 1 (`docs/dforge/gates.md`: the branch contains `master`). Nothing records whether
an epic started from a branch that held `master`, and three of the six epic specs of this programme were committed
while master had a commit the branch lacked (decision 6). The second clause, "no epic that changes a folder owned by
the media or data programme (§5) starts before the owner confirms that programme has finished", is not checked at
all.

Epics of this programme stack: each is an `auto/<slug>` branch cut from the previous one, and an epic starts when
its spec is first committed. The stack merges into `master` as a whole, by the owner.

## 2. Design

Four pieces, one of them code.

### 2.1 `tools/gates/start_gate.py`

`start_gate.py [--start] [--repo <path>]`. Python standard library and `git` only, like the other gate scripts; every
`git` call has a timeout. It writes nothing: no file, ref or reflog changes. `master` means the local branch
`refs/heads/master`. `GATES_BASE` is not read: both modes always read the whole branch against `master`. The roadmap,
the registers and `tools/gates/finished-programmes.txt` are read from `HEAD` (`git show HEAD:<path>`), never from the
working tree (`docs/dforge/` is git-ignored and force-added, so the working tree can differ from the commit), and the
owned-folder check reads committed changes only.

**Programme epic specs.** The roadmap's `Register` column names one register per milestone. In each, every
`Assigned` cell that names a path under `docs/dforge/specs/` is an epic spec. A path in a `Covers` line, or in a
register the roadmap does not name, is not an epic spec.

**Spec check** (the first clause; default mode only). An epic spec is judged when both hold:

- its first commit is in `master..HEAD`: a spec already in `master` is not judged, so a branch at `master` (a
  milestone close) judges nothing;
- its path is not in the tree of the gate's first commit (the oldest commit in `HEAD`'s history that adds
  `tools/gates/start_gate.py`; `git cat-file -e <commit>:<path>`). When `HEAD`'s history has no such commit, nothing
  is skipped on this ground.

For a judged spec:

1. Its first commit is, among the commits in `master..HEAD` whose diff adds its path, the one with the earliest
   committer time. A renamed spec counts from the commit that gave it its current path.
2. Master at that moment is the newest entry of master's reflog strictly before that committer time; a move in the
   same second counts as after the commit.
3. The spec passes when that master commit is an ancestor of its first commit (or the commit itself).

The gate depends on this host: master's reflog is local, so a spec committed on another machine is not judged
correctly, and the gate runs on the dev host only.

**Owned-folder check** (the second clause; both modes): `git diff --no-renames --name-only <merge-base> HEAD`, with
`<merge-base>` from `git merge-base master HEAD`, so a file moved out of an owned folder is listed under its old path.
Each path is compared with the owned folders of the programme spec's §5:

| Programme | Folders (path prefixes) |
|---|---|
| media | `src/Darkraise/Imaging/`, `src/Darkraise.Win32UI/Imaging/`, `src/Darkraise.Imaging.Editor/` |
| data | `src/Darkraise/Data/`, `src/Darkraise.DataProvider.EFCore` (every `Darkraise.DataProvider.EFCore*` project), `src/Darkraise.Jobs.EFCore/` |

A changed path under a programme's folder fails unless `tools/gates/finished-programmes.txt` holds that programme's
line. Test folders are not owned (decision 3). At an epic's start (`--start`) the starting epic has changed nothing
yet, so this check can only report changes of earlier unmerged epics of the stack; the starting epic's own changes are
caught by the default mode at the merge gate.

**Modes and output.**

| Mode | Checks | Green (exit 0) | Red (exit 1), one stdout line per finding |
|---|---|---|---|
| default (merge gate) | spec check, owned-folder check | `start gate: met (<j> specs judged, <s> skipped, <p> changed paths)` | `spec <path>: first commit <sha> at <ISO time> lacks master <sha>, there since <ISO time>`; `owned: <path> (<programme>, not confirmed finished)` |
| `--start` | `HEAD` contains `master`, owned-folder check | `start gate: ready (<p> changed paths)` | `master <sha> is not in HEAD: merge master first`; the `owned:` line |

`--start` runs no spec check and reads no roadmap or register. Each confirmation a run relies on is printed in either
mode: `owned: <n> paths under <programme>, confirmed <date> "<words>"`. A run with findings of both kinds prints every
line and exits 1.

Exit 2 when the gate cannot judge, with the cause on stderr prefixed `start_gate:`, as `conformance_pending.py` and
`fuzz_floor.py` do. Exit 2 wins over exit 1, and the findings found before the cause are still printed. Causes, in
both modes: no `master` branch; `tools/gates/finished-programmes.txt` malformed; a `git` command fails or times out
(an ancestry check git cannot answer is never read as "not an ancestor"). In the default mode only: master's
reflog has no entry strictly before a judged spec's first commit (it is kept 90 days by default); the roadmap or a
register it names cannot be read, has no `Register` or `Assigned` column, or has an `Assigned` cell that mentions
`docs/dforge/specs/` but is not a bare spec path; the registers name no path under `docs/dforge/specs/` at all (after this epic at
least seven are named, so zero is a parse failure: `no epic spec named in the programme's registers`); an epic spec's
path is not in `HEAD`'s history.

### 2.2 `tools/gates/finished-programmes.txt`

Tracked, and holding only its comment header at this epic's end. Blank lines and lines starting with `#` are
ignored. Every other line is `<programme> <YYYY-MM-DD> "<the owner's words>"`, with programme `media` or `data`. An
unknown programme, a bad date, missing quotes, or a second line for the same programme is malformed. The header says
that a line is added only at the owner's request.

### 2.3 Gate 11 in `docs/dforge/gates.md`

```
## 11. Start gate
Command: `python3 tools/gates/start_gate.py`
Green: `start gate: met`
Evidence: output
Applies: changes to `docs/dforge/roadmaps/framework-improvement.md`, to a register it names, or to a spec named in
  such a register's `Assigned` cell
Why: framework R1, each epic spec is committed on a branch that held `master`, and no branch changes a folder of
  the media or data programme before the owner confirms that programme finished (`tools/gates/finished-programmes.txt`);
  run on the dev host: it reads `master`'s local reflog, and a spec committed on another machine is not judged
  correctly.
```

The `Applies` is a change-set condition, which is how dforge's running-gates selects a gate; it names the roadmap.
Gate 11 stays last, although it is the cheapest: renumbering would break the tests that pin gate 10
(`tools/tests/test_aot_matrix_acceptance.py`), so a start miss is reported after the CI gates.

The requirement-prefix paragraph of `gates.md` (its second paragraph) gains one sentence after the existing one:
`framework R<n>` are the framework improvement spec's (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`).
The existing sentence stays unchanged, because `tools/tests/test_data_gates_acceptance.py` (`PREFIX_LINE`) asserts it
as an exact substring.

The tests that pin the gate list are edited:

- `TITLES` in `tools/tests/test_gates_manifest.py` gains `"Start gate"`;
- in `tools/tests/test_data_gates_acceptance.py`, the number range becomes `range(1, 12)`, the title list gains
  `"Start gate"`, and the `Why` count becomes 11;
- the bare-requirement lookbehinds (`test_gates_manifest.py`, `test_gates_declared_acceptance.py` twice,
  `test_data_gates_acceptance.py`) gain `(?<!framework )`, so `framework R1` is not counted as the media spec's R1.

### 2.4 `CLAUDE.md`

A Standing Rules bullet for the start of a framework improvement epic:

- Before committing the epic's spec, run `python3 tools/gates/start_gate.py --start`. On `merge master first`, merge
  `master` into the branch and run it again. On an `owned:` line, stop and ask the owner. The `owned:` check sees only
  earlier epics of the stack; the epic's own changes are checked by gate 11 at the merge.
- The commit that first adds the spec also writes its path into the epic's `Assigned` cell of the milestone register
  the roadmap names, because the gate judges only specs a committed register names (A5). Right after that commit,
  run `python3 tools/gates/start_gate.py` and check that it counts the spec among `specs judged`. On a `spec` line
  for that spec, while the commit is the branch tip and unpushed, undo it with `git reset HEAD~1` (after a soft
  reset the staged spec makes git refuse the merge of a stacked branch), merge `master`, re-add the files with
  `git add -f` (`docs/dforge/` is git-ignored), and commit again.
- Run `--start` again before any amend or rebase that rewrites that commit, because the rewrite gives it a new
  committer time.
- A `spec` line that can no longer be repaired stops the session and goes to the owner; the owner's ruling is
  recorded in the epic's register row. There is no waiver file.

The Build Commands line for `tools/gates/*.py` names `start_gate.py (gate 11)`.

## 3. Testing

`tools/tests/test_start_gate.py`, beside the other gate tests (`test_conformance_pending.py`, `test_fuzz_floor.py`).
Each test builds a throwaway repository in a temporary directory with a roadmap, registers, specs and a `master`
branch, sets `GIT_COMMITTER_DATE` so commit and reflog times are controlled, and runs the script with `--repo`. The
CI `Tool tests` step (`portable-tests.yml`, ubuntu-24.04) runs them; they read no reflog of the real repository, so a
CI checkout without a local `master` does not matter. The gate's run on the programme branch itself is gate
evidence at merge time, not a test.

## 4. Out of scope

- Rewriting history for the three earlier misses (decision 7).
- Owned test folders (decision 3).
- Changing gate 1, which keeps checking that the branch holds `master` at merge time.
- The budget and ratchet gates (R8, epic M1 #7).
- Any change to the media or data programmes' worktrees or flows.
- An epic run in fast mode commits no spec, so its start is invisible to the first clause; only the second clause and
  gate 1 cover it.

## Acceptance

A1. [test, high] On a branch where each judged epic spec's first commit contains the master commit that master's reflog showed just before that commit's time, and that changes no owned folder, `start_gate.py` prints `start gate: met (<j> specs judged, <s> skipped, <p> changed paths)` with the true counts and exits 0.
A2. [test, neg, high] A judged epic spec whose first commit lacks the master commit the reflog showed strictly before that commit's time fails: exit 1 and a line naming the spec path, its first commit, the missing master commit and the time master reached it.
A3. [test, confirmed] A spec committed on a branch that held master passes even when master is later fast-forwarded to commits whose dates are earlier than the spec's commit: the gate reads master's reflog, not commit dates.
A4. [test, high] A spec whose path is in the tree of the commit that adds `tools/gates/start_gate.py` is not judged even when it lacked master; a spec first committed later, on a branch that lacks the gate's commit, is judged.
A5. [test, high] Epic specs are exactly the `docs/dforge/specs/` paths in the `Assigned` cells of the registers the roadmap's `Register` column names, read from `HEAD`; a spec named only in a `Covers` line, in a register the roadmap does not name, or only in the working tree's copy of a register, is not judged.
A6. [test, high] A spec whose first commit is in `master` is not judged, even when master's reflog has no entry at its time; with `HEAD` at `master` the gate prints `start gate: met` with zero specs judged.
A7. [test, high] A spec committed in the same second as a move of master's reflog is judged against the master before that move.
A8. [test, neg, high] A branch that changes a file under an owned folder of the §5 table, for a programme with no line in `tools/gates/finished-programmes.txt`, fails in both modes: exit 1 and a line naming the path and the programme. This includes a path under `src/Darkraise.DataProvider.EFCore.Sqlite/` and a file moved out of an owned folder.
A9. [test, high] With a valid line for that programme in the committed `tools/gates/finished-programmes.txt`, the same branch passes and the output names the confirmation; a line for the other programme, or a line present only in the working tree, does not make it pass.
A10. [test, high] A change under a test folder of the media or data programme (`tests/Darkraise.Tests/Imaging/`, `tests/Darkraise.Imaging.Testing/`, `tests/Darkraise.Tests/Data/`), or under `src/Darkraise/DataProvider/` or `src/Darkraise/Jobs/Storage/Database/`, does not fail the gate.
A11. [test, high] `--start` prints `start gate: ready` and exits 0 when `HEAD` contains `master` and no unconfirmed owned folder changed, and exits 1 with `master <sha> is not in HEAD: merge master first` when `master` has a commit `HEAD` lacks; it runs no spec check, so a branch whose only fault is a spec miss passes `--start`.
A12. [test, high] Setting `GATES_BASE` to a commit or to `all` does not change either mode's output or exit code.
A13. [test, neg, high] A run with both a spec miss and an unconfirmed owned path prints both lines and exits 1.
A14. [test, neg, high] Exit 2, with the cause on stderr prefixed `start_gate:` and earlier findings still printed, when: there is no `master` branch; `tools/gates/finished-programmes.txt` has an unknown programme, a bad date, missing quotes or a duplicate programme; and, in the default mode only, master's reflog has no entry strictly before a judged spec's first commit, the roadmap or a register it names cannot be read, the registers name no epic spec at all, or an epic spec's path is not in `HEAD`'s history.
A15. [test, neg, high] Neither mode changes the working tree, the index, any ref or master's reflog.
A16. [test, high] `docs/dforge/gates.md` declares gate 11, `Start gate`, with Command `python3 tools/gates/start_gate.py`, Green `start gate: met`, Evidence `output`, an Applies naming `docs/dforge/roadmaps/framework-improvement.md` and a Why naming `framework R1`; its requirement-prefix paragraph defines the `framework R<n>` prefix after the existing sentence; and `tools/tests/test_gates_manifest.py`, `test_gates_declared_acceptance.py` and `test_data_gates_acceptance.py` pass with gate 11 added and `framework R<n>` not counted as a bare requirement.
A17. [test, high] The tracked `tools/gates/finished-programmes.txt` parses without error under §2.2's rules.
A18. [demo, high] At this epic's end `tools/gates/finished-programmes.txt` holds only its comment header.
A19. [demo, high] `CLAUDE.md`'s Standing Rules carry the rules of §2.4 (run `--start` before committing a framework improvement epic's spec and merge `master` on `merge master first`; stop and ask on an `owned:` line; run the gate after the spec's first commit and redo an unpushed tip commit on a `spec` line; run `--start` again before rewriting that commit; take an unrepairable `spec` line to the owner), and its Build Commands line names `start_gate.py (gate 11)`.

## Riskiest assumption

Master's reflog records every move of `master` on this host with its local time, every worktree reads the same
reflog, and it reaches back to the first commit of the oldest unmerged epic spec the gate judges. Specs already in
`master` are not judged (§2.1), so the reflog needs to cover only an epic stack's unmerged life, not all history.

Evidence (commands run 2026-12-10 in the linked worktree `../darkraise-framework-improvement`):

- `git reflog show --date=iso-strict master` lists 149 entries from 2026-10-08 to 2026-12-09, each merge and
  fast-forward with its time (the merges of `feat/jobs-reliability` and `feat/data-job-storage` among them), so the
  linked worktree reads the primary checkout's reflog. Fable's review confirmed it is
  `../darkraise-framework/.git/logs/refs/heads/master`, that `core.logAllRefUpdates` is on, and that its first entry
  has a non-zero old value: the log does not reach the branch's creation, which is why a gap exits 2.
- `gc.reflogExpire` is unset, so reachable entries are kept 90 days, longer than any epic stack here has stayed
  unmerged (the M2 stack started 2026-12-06).
- Run over the six epic specs, the reflog rule reports Settings, Game formats and Frame counters as missing a master
  commit, and the date rule reports two more that the reflog shows were fast-forwards after the spec was committed.
  None of the six is judged once the gate lands: the five not yet in `master` are in the gate commit's tree.
- Owned-folder dry run: `git diff --no-renames --name-only $(git merge-base master HEAD) HEAD` over the six `src/`
  prefixes of §2.1 lists 0 paths, so gate 11 is green on the current stack.

If the reflog does not reach a judged spec, the gate exits 2 rather than guessing (A14).

## Review rulings

Fable's spec review, round 1 (`.dforge/spec-review-2026-12-10-start-gate-design-1-report.md`), all applied:

- Cutoff: skip a spec whose path is in the gate commit's tree, not one whose first commit lacks it (§2.1, A4).
- Judged set: only specs first committed in `master..HEAD`; `HEAD` at `master` judges nothing (§2.1, A6).
- First commit: the earliest-committed adding commit in `master..HEAD`; a rename counts from the rename (§2.1).
- Master at that moment: the newest reflog entry strictly before the commit's time (§2.1, A7).
- Inputs are read from `HEAD`; the owned-folder check reads committed changes (§2.1, A5, A9).
- Owned-folder diff uses `--no-renames` (§2.1, A8).
- `--start`'s owned-folder check sees only earlier epics of the stack; said in §2.1 and §2.4.
- Standing rule gains the post-commit run, the re-run before a rewrite, and the owner route for an unrepairable miss
  (§2.4, A19).
- Gate 11 `Applies` is a change-set condition (§2.3).
- Gate 11 `Why` states that it runs on the dev host (§2.3).
- The prefix sentence follows the existing one in the second paragraph (§2.3, A16).
- All pinned tests are named, with the `(?<!framework )` lookbehinds (§2.3, A16).
- Green lines carry counts, confirmations are echoed, and a red `spec` line carries the reflog time (§2.1, A1, A2, A9).
- No epic spec named at all exits 2 (§2.1, A14).
- Exit 2 goes to stderr, wins over exit 1, and `--start` has only two exit-2 causes (§2.1, A14).
- The old A13 is split into a parse test (A17) and an end-of-epic demo (A18).
- Acceptance added for `--start` skipping the spec check (A11), `GATES_BASE` (A12), `HEAD` at `master` (A6), near-miss
  and `EFCore*` prefixes and moved files (A8, A10), both findings at once (A13), and the Build Commands line (A19).
- Evidence and scope: the owned-folder dry run is recorded (Riskiest assumption); fast-mode epics are out of scope
  (§4); gate 11 stays last (§2.3).

## Critic findings

Folded into Fable's review: 0 Blocker, 2 High, 11 Medium, 5 Nit.

- [High] The cutoff skipped the stale branch the gate exists to catch: fixed by the tree-based cutoff (§2.1, A4).
- [High] Every spec was judged forever against a 90-day reflog: fixed by judging only `master..HEAD` (§2.1, A6).
- [Medium] `Applies` named a programme, not a change set: fixed (§2.3).
- [Medium] Three tests pin the gate list, and the prefix sentence was placed in the wrong paragraph: fixed (§2.3, A16).
- [Medium] A red `spec` line had no way forward, and an amend could cause one: fixed by the standing rule (§2.4).
- [Medium] A file moved out of an owned folder was not reported: fixed with `--no-renames` (§2.1, A8).
- [Medium] `--start`'s owned-folder check cannot see the starting epic: stated (§2.1, §2.4).
- [Medium] The tree the inputs are read from was not said: `HEAD` (§2.1).
- [Medium] The green line could not tell a pass from a run that judged nothing: counts and the zero-spec exit 2 (§2.1).
- [Medium] Old A13 as a permanent test would fail on the first confirmation: split into A17 and A18.
- [Medium] The single-host requirement was unstated where the gate is declared: in gate 11's `Why` (§2.3).
- [Medium] Acceptance missed several behaviours of §2: A6, A7, A10 to A13 added.
- [Medium] The gate's result on its own stack was not recorded: the dry run (Riskiest assumption).
- [Nit] "At or before" made a same-second move a miss: strictly before (A7).
- [Nit] Exit 2 had no channel, precedence or per-mode scope: fixed (§2.1).
- [Nit] "Oldest commit that adds its path" was undefined for two adds or a rename: fixed (§2.1).
- [Nit] Not every epic has a spec: §4.
- [Nit] The cheapest gate runs last: kept as gate 11, with the reason (§2.3).
