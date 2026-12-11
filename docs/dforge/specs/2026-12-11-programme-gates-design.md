# Programme gates declared — design

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

Epic M1 #7 of the framework improvement programme (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`),
requirement R8: "`docs/dforge/gates.md` declares this programme's merge gates: the budget gate and the ratchet gate."
Roadmap: `docs/dforge/roadmaps/framework-improvement.md`. Register: `docs/dforge/registers/2026-12-11-programme-gates.md`.
The budgets and `tools/scenes/budget.py` are the performance-budgets epic's
(`docs/dforge/specs/2026-12-10-performance-budgets-design.md`), the native-reference baseline is the ratchet epic's
(`docs/dforge/specs/2026-12-10-native-reference-ratchet-design.md`), and the `scenes=true` dispatch that fails over a
ceiling is the CI epic's (`docs/dforge/specs/2026-12-11-ci-scenes-ratchet-design.md`), which left gate 5's `Why` text
and the budget gate's rerun rule to this one.

## Decisions

Each line is a question asked on 2026-12-11 and the owner's answer, quoted.

- Process: architectural, depth standard (`gates.md` is read by every programme's gate runs; the handoff asked for a
  spec). No fast mode was offered, since the request was for a spec.
- The finished CI-for-scenes branch before this epic's branch is cut: "Merge into local master (Recommended)" —
  `auto/ci-scenes-ratchet-2` merged into local `master` as `5bc2c8263`, not pushed; this branch,
  `auto/programme-gates`, is cut from it.
- When the budget gate applies: "Scene-affecting paths (Recommended)". §3.2 turns that into a path list; it keeps
  `src/Darkraise.Win32UI/Automation/` in, because `CodeDisplay` uses the Automation namespaces, and leaves out only
  the media and data programmes' folders, which nothing the scenes run reaches (§3.2's guard).
- Reruns of the budget gate: "One rerun (Recommended)" — a first dispatch over a ceiling is dispatched once more;
  green only if the second is within; two over reports are red and go to the owner.
- What the ratchet gate adds: "No raised baselines (Recommended)" — a script compares the branch with its base and
  is red if a native-reference count or a budget ceiling rose; a rise needs the owner's ruling.
- At the review, how an owner-approved rise turns gate 12 green: "Committed rulings file (Recommended)" —
  `tools/gates/ratchet-rulings.txt`, one line per approved number; a covered rise prints `ruled:` and does not fail.
- At the review, whether gate 12 also flags a raised goal: "Yes, flag raised goals (Recommended)".

- At the spec review: early CI: "No early run (Recommended)"; where the run executes: "Work in place
  (Recommended)"; the spec: "Approve and run unattended".

Early CI: none

Worktree: in-place

Finish: keep

The finish follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch, no merge and no push
unless told).

## 1. Goal

`docs/dforge/gates.md` holds two more gates that every merge of every programme runs where they apply:

- **12. Ratchet held**: no change loosened the native-reference baseline, a scene ceiling or a scene goal without an
  owner ruling.
- **13. Scene budgets**: a `scenes=true` dispatch of the pushed branch is within every ceiling, with one rerun allowed
  for an over report.

Gate 5 applies to changes under `src/Darkraise.Win32UI/` as well, so the push run that holds the ratchet test is read
for the folder the test counts, and its `Why` names what that run enforces for this programme.

## 2. Scope

In scope:

- `docs/dforge/gates.md`: the header sentence, gate 5's `Applies` and `Why`, gates 12 and 13.
- `tools/gates/ratchet_held.py`, new: gate 12's check.
- `tools/gates/ratchet-rulings.txt`, new: the owner's rulings, holding only its header comment.
- `tools/gates/scene_budgets.py`, new: gate 13's dispatch with its rerun rule.
- Tests in `tools/tests`: `test_gates_manifest.py` extended, new `test_ratchet_held.py`,
  `test_scene_budgets_gate.py` and `test_programme_gates_acceptance.py`.
- `tests/Darkraise.Win32UI.Scenes/README.md`, `CLAUDE.md`'s `tools/gates/*.py` line.

Out of scope:

- Any change to `ci.yml`, the scenes, the runner, `tools/scenes/budget.py`, `budgets.json`, the native-reference test
  or its baseline.
- Judging a change to the ratchet test's counting rules: gate 12 names it in a `note:` line (§3.1) and the reviewer
  judges it.
- Renumbering gates 1 to 11: documents, tests and `CLAUDE.md` cite them by number.
- Windows captures (R62, M1 #8).

## 3. Design

### 3.1 Gate 12, Ratchet held

```
## 12. Ratchet held
Command: `python3 tools/gates/ratchet_held.py`
Green: a line beginning `ratchet: held`, and the reviewer has matched each `ruled:` line whose ruling the change adds
  to `tools/gates/ratchet-rulings.txt` with the owner's words in the epic's register, and accounted for each `note:`
  line
Evidence: output
Applies: always
Why: framework R5 and framework R6, no merge loosens the native-reference baseline, a scene ceiling or a scene goal without the
  owner's ruling; the ratchet test and the budget check pass against whatever the branch commits, so only a
  comparison with the base sees a raised number. A milestone close compares every successive version, so a number
  that fell in one epic and rose in a later one is seen too.
```

`python3 tools/gates/ratchet_held.py [--base <sha> | --all] [--repo <path>]`, `GATES_BASE=<sha|all>` when neither
flag is given, as `conformance_pending.py` reads it; `--repo` defaults to the working directory.

**Pairs compared.** For each of the two files, one or more pairs of versions (older, newer):

- `--base <sha>` or `GATES_BASE=<sha>`: one pair, the file at that commit and at `HEAD`. A base equal to `HEAD`
  exits 2.
- `--all` or `GATES_BASE=all`: every commit on `HEAD`'s first-parent history that changed the file
  (`git log --first-parent -- <path>`), oldest first, paired with the file at its first parent. Lines from these
  pairs end ` at <sha7>`, the commit that made the step.
- Neither: one pair at `git merge-base master HEAD`; when that is `HEAD` itself (an empty change set), as `--all`,
  so an empty change set is never passed unchecked.

A file absent from the older version of a pair is compared with nothing.

**Reading.** Each document is read by gate 12's own minimal shape, so a new scene, counter, kind or schema version
does not break the comparison of older versions; other keys are ignored. `CI` already refuses a malformed file at
`HEAD` on every push and dispatch.

- `tests/Darkraise.Tests/Portability/win32ui-native-references.json`: an object whose `files` is an object of file
  entries, each an object of kind to non-negative integer.
- `tests/Darkraise.Win32UI.Scenes/budgets.json`: an object whose `machines` is an object of machines; a machine may
  hold `goals` (scene to counter to positive number), `processors` (an object of sets) and `fallback` (a set); a set
  holds `ceilings` (scene to counter to positive number).

**Rules.** Each compares a pair over the older version's keys:

- Native references: for each kind in the older version, the total over every file entry. A newer total above the
  older one is a rise: `raised: native <kind> <older> -> <newer>`. Totals rather than per-file counts, so a renamed or
  split file, or a reference moved between files, is not a rise (the test itself holds each file to its own number).
  A kind only the newer version holds prints `note: new kind <kind>` and is not a rise.
- Ceilings: for each machine in the older version, each processor named in either version, and `fallback`, the
  effective set on each side is the processor's own set, else that side's `fallback`. For each scene and counter of
  the older effective set, the newer ceiling is a rise when it is higher, or when the newer side has none (the
  counter, the set, the fallback or the machine was removed):
  `raised: ceiling <machine> "<set>" <scene> <counter> <older> -> <newer|none>`, `<set>` being the processor string or
  `fallback`. A processor set new in the newer version is thereby compared with the older fallback.
- Goals: for each machine, scene and counter in the older version's `goals`, a higher newer goal, or none, is a rise:
  `raised: goal <machine> <scene> <counter> <older> -> <newer|none>`.
- `lines` and a machine only the newer version holds are not compared.

**Rulings.** `tools/gates/ratchet-rulings.txt` holds one ruling per line, fields separated by a tab:

```
native	<kind>	<value>	<YYYY-MM-DD>	<the owner's words>
ceiling	<machine>	<set>	<scene>	<counter>	<value|none>	<YYYY-MM-DD>	<the owner's words>
goal	<machine>	<scene>	<counter>	<value|none>	<YYYY-MM-DD>	<the owner's words>
```

Lines beginning `#` and blank lines are ignored. A rise is covered when a ruling names the same subject (kind; or
machine, set, scene and counter; or machine, scene and counter) and its value equals the rise's newer value, numbers
compared as numbers. A covered rise prints `ruled: <the raised text> (<date>)` and does not count. Keying by the
allowed value lets one ruling answer both an epic's base and every later milestone close. The rulings file is read at
`HEAD` only.

**Notes.** With a base (not under `--all`), each of `tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs`,
`Win32UINativeReferenceTests.cs` and `NativeReferenceBaseline.cs` in that folder that differs between the base and
`HEAD` prints `note: counting rules changed: <path>`: the counts and the baseline can fall together when a platform
folder is added. A note never changes the exit code.

**Output.** Notes first, then native, ceiling and goal lines, each group sorted by its subject fields; `ruled:` lines
sit among the `raised:` lines in the same order. Then the verdict:

- `ratchet: held (base <sha7>)`, or under `--all` `ratchet: held (<n> versions since <sha7>)`, `<n>` the number of
  pairs compared and `<sha7>` the oldest commit that added either file; exit 0;
- `ratchet: raised <n>`, `<n>` the uncovered rises; exit 1.

Exit 2, with `ratchet_held: <reason>` on stderr and no verdict: a file absent at `HEAD`, a document that does not
have the minimal shape (naming the file and the commit), a base git cannot resolve or equal to `HEAD`, a malformed
rulings line (naming its line number), a git failure.

### 3.2 Gate 13, Scene budgets

```
## 13. Scene budgets
Command: `python3 tools/gates/scene_budgets.py`
Green: a line `scene budgets: within` or `scene budgets: within on the rerun (first run over)`
Evidence: output
Applies: changes under `src/Darkraise.Win32UI/` outside `src/Darkraise.Win32UI/Imaging/`, under `src/Darkraise/`
  outside `src/Darkraise/Imaging/` and `src/Darkraise/Data/`, under `src/Darkraise.Win32UI.Generators/`,
  `tests/Darkraise.Win32UI.Scenes/` or `tools/scenes/`, and to `tools/scenes.sh`, `.github/workflows/ci.yml`,
  `Directory.Build.props`, `tests/Directory.Build.props` or `global.json`
Why: framework R6 and framework R7, no merge makes a fixed scene slower than its ceiling; a push only reports the verdict
  (gate 5 is green over a ceiling), so the gate dispatches; hosted runners' timings vary, so one over report is
  dispatched once more, and `scene budgets: over twice` is final for that commit: the gate is not run on it again
  without the owner's ruling (`tests/Darkraise.Win32UI.Scenes/README.md` §Budgets). The gate has no `Known-flaky`
  line, so the runner adds no rerun of its own.
```

`python3 tools/gates/scene_budgets.py [--repo <path>]`, run at a pushed `feat/**` branch; `--repo` defaults to the
working directory, and the environment passes through (a local branch pushed under another name dispatches through
`CI_DISPATCH_BRANCH`, as `tools/ci-dispatch.sh` reads it):

1. Runs `tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true` in the
   repository, passing each stdout line through to its own stdout as it arrives; stderr passes through unread.
2. Exit 0: prints `scene budgets: within` and exits 0.
3. Exit 1 with a stdout line containing a match of `budget: over [0-9]+` anywhere in it (the verdict `budget.py`
   prints; `ci-wait.sh` echoes it from the failed `Scene budgets` step's log behind a job, step or timestamp prefix):
   an over report. It prints `scene budgets: over on the first run, dispatching once more` and dispatches once more,
   the same way. That exit 0: prints `scene budgets: within on the rerun (first run over)` and exits 0. That exit 1
   with such a line: prints `scene budgets: over twice` and exits 1. Anything else: as step 4.
4. Any other exit (1 without such a line, 2, or a signal): prints `scene budgets: dispatch failed (exit <rc>)` and
   exits with that code (1 for a signal). No rerun: a failure that is not an over verdict (a publish, a window, a
   refused report) is the README's manual `gh run rerun` case, not the gate's.

It never dispatches a third time, and passes no input but `scenes=true`.

The excluded folders are excluded because nothing the scenes run reaches them. A guard test computes the namespaces
that reach the excluded code: `Darkraise.Imaging`, `Darkraise.Data` and `Darkraise.Win32UI.Imaging` (with their
sub-namespaces), then, repeated until nothing is added, the namespace of each `.cs` file under `src/Darkraise/`
outside `Imaging/` and `Data/` that names one of them. No `.cs` file under `src/Darkraise.Win32UI/` outside
`Imaging/`, and none under `tests/Darkraise.Win32UI.Scenes/`, may name a namespace of that set. On 2026-12-11 the set
also held `Darkraise.IO` and its sub-namespaces, `Darkraise.Jobs.Storage.Database` and namespaces under
`Darkraise.Games`, and no Win32UI or scene file named any of them (a Python scan of the tree).

### 3.3 Gates header and gate 5

The header's "Gates 5 and 6 are evaluated on a pushed `feat/**` branch" becomes "Gates 5, 6 and 13". Gate 5's
`Applies` gains `src/Darkraise.Win32UI/` and `src/Darkraise.Win32UI.Generators/` (an analyzer of the Win32UI build,
`src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`). Its `Why` gains a sentence: for this programme the run also holds
the native-reference ratchet test in the portable core suite (framework R5) and the scenes job's NativeAOT publish
and scene checks on `windows-latest` (framework R7), whose budget verdict a push only reports (gate 13 enforces it).

### 3.4 Documents

- `tests/Darkraise.Win32UI.Scenes/README.md`: §Budgets' "The merge gate's rerun rule is its own (R8)" names gate 13
  of `docs/dforge/gates.md` and its rule (one more dispatch after an over report; `over twice` is final for the
  commit and goes to the owner), and says that a ceiling or goal the owner raises gets a line in
  `tools/gates/ratchet-rulings.txt` (gate 12); §In CI's "The dispatch is what a gate runs" names gate 13 and
  `tools/gates/scene_budgets.py`.
- `CLAUDE.md`'s `tools/gates/*.py` line adds `ratchet_held.py (gate 12, rulings in ratchet-rulings.txt)` and
  `scene_budgets.py (gate 13)`.

### 3.5 Tests

- `tools/tests/test_gates_manifest.py`: `TITLES` gains `Ratchet held` and `Scene budgets`; the two gates' `Command`,
  `Applies` and `Evidence`, the absence of a `Known-flaky` line on gate 13, gate 5's new `Applies` paths and the
  §3.3 sentences are pinned.
- `tools/tests/test_ratchet_held.py`: temporary git repositories with the two files and a rulings file committed in
  successive commits, run through `--repo`, covering each rule of §3.1.
- `tools/tests/test_scene_budgets_gate.py`: a temporary repository holding a fake `tools/ci-dispatch.sh` that logs
  its arguments and replays a scripted exit and output per call; the guard of §3.2.
- `tools/tests/test_programme_gates_acceptance.py`: the statements that read the real repository (A10, A19), pinned
  to the epic's head and skipped when that commit is absent, as `tools/tests/test_ci_scenes_ratchet_acceptance.py`
  does.

## 4. Riskiest assumption

That an over verdict reaches `ci-dispatch.sh`'s stdout as a line containing `budget: over <n>`. Evidence: the
`Scene budgets` step runs `budget.py check` directly (`.github/workflows/ci.yml`, step `Scene budgets`), which prints
`budget: over <n>` on stdout (`tools/scenes/budget.py:169`, `:175`); `ci-wait.sh` prints a red run's failed-step logs
on stdout, through `gh run view --log-failed` or, when that is empty, the job log cut to each failed step's seconds
(`tools/ci-wait.sh:77-95`), and `ci-dispatch.sh` runs `ci-wait.sh` without redirecting it. No dispatch has yet been
over a ceiling, so it is unverified on a real run. Wrong, it fails safe: an over report without the line is treated as
a dispatch failure, red, and goes to the owner; it never turns red into green.

## Acceptance

A1. [test, high] `docs/dforge/gates.md` holds gates 1 to 13 in order, gates 1 to 11 with their titles and `Command`s unchanged, gate 12 `Ratchet held` with `Command` `python3 tools/gates/ratchet_held.py`, `Applies` `always` and `Evidence` `output`, and gate 13 `Scene budgets` with `Command` `python3 tools/gates/scene_budgets.py`, `Evidence` `output`, the `Applies` paths of §3.2 and no `Known-flaky` line.
A2. [test, high] The header names gates 5, 6 and 13 as evaluated on a pushed branch; gate 5's `Applies` names `src/Darkraise.Win32UI/` and `src/Darkraise.Win32UI.Generators/`, and its `Why` names the native-reference ratchet test (framework R5) and the scenes job (framework R7).
A3. [test, high] `ratchet_held.py` with a base, on a pair whose native-reference totals per kind, effective ceilings and goals are each equal or lower, prints `ratchet: held (base <sha7>)` and exits 0.
A4. [test, neg, high] A native-reference kind whose total rose prints `raised: native <kind> <a> -> <b>` and `ratchet: raised 1`, and exits 1; one raised ceiling, and one raised goal, each do the same with a `raised: ceiling` or `raised: goal` line.
A5. [test, high] A reference moved from one file entry to another, or a file entry renamed, with every total unchanged, is held; a kind only `HEAD` holds prints `note: new kind <kind>` and is held.
A6. [test, neg, high] A ceiling removed, a processor set removed whose ceiling is below the fallback's, a fallback removed, a goal removed and a machine removed each print a `-> none` or higher-value `raised:` line and exit 1.
A7. [test, high] A processor set new at `HEAD` is compared with the base's fallback: a ceiling above it is raised, all at or below it held; a machine, scene or counter new at `HEAD` is held; a change to `lines` alone is held; a document with a different `schema` or `schemaVersion`, or with extra keys, is still compared.
A8. [test, high] A rise matched by a ruling line with the same subject and the same newer value prints `ruled: <the raised text> (<date>)` and, with no other rise, `ratchet: held ...` and exit 0; a ruling with another value leaves the rise raised.
A9. [test, high] Under `--all` and `GATES_BASE=all` every first-parent step of each file is compared: a count lowered in one commit and raised in a later one prints that `raised:` line ending ` at <sha7>` of the later commit, and an all-held history prints `ratchet: held (<n> versions since <sha7>)`; with no base given and the merge base with `master` equal to `HEAD`, the same as `--all`; otherwise one pair at the merge base.
A10. [test, high] `ratchet_held.py` with `GATES_BASE=all` on the epic's last commit prints `ratchet: held (...)` and exits 0.
A11. [test, high] With a base, a change to `Win32UINativeReferences.cs`, `Win32UINativeReferenceTests.cs` or `NativeReferenceBaseline.cs` prints `note: counting rules changed: <path>` and leaves the exit code as the rises decide it.
A12. [test, neg, high] A file absent at `HEAD`, a document without the minimal shape on either side, an unresolvable base, a base equal to `HEAD` or a malformed rulings line exits 2 with `ratchet_held:` on stderr and prints no `ratchet:` verdict; a file absent from the older version of a pair is compared with nothing.
A13. [test, high] `scene_budgets.py` runs `tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true` once when it exits 0, passes its stdout through, prints `scene budgets: within` and exits 0.
A14. [test, high] A first dispatch exiting 1 with a stdout line containing `budget: over <n>` behind a prefix, then one exiting 0, makes exactly two dispatches with the same arguments, prints `scene budgets: over on the first run, dispatching once more` and `scene budgets: within on the rerun (first run over)`, and exits 0.
A15. [test, neg, high] Two dispatches over a ceiling print `scene budgets: over twice`, exit 1, and no third dispatch is made.
A16. [test, neg, high] A first dispatch exiting 1 without the over line, or exiting 2, makes no second dispatch, prints `scene budgets: dispatch failed (exit <rc>)` and exits with that code; `budget: over` printed only on stderr is not an over report.
A17. [test, neg, high] No `.cs` file under `src/Darkraise.Win32UI/` outside `Imaging/`, and none under `tests/Darkraise.Win32UI.Scenes/`, names a namespace of §3.2's computed set.
A18. [demo, high] The scenes README's §Budgets and §In CI name gate 13, its one-rerun rule and the rulings file, and `CLAUDE.md`'s `tools/gates/*.py` line names `ratchet_held.py (gate 12 ...)` and `scene_budgets.py (gate 13)`.
A19. [test, neg, high] `git diff 5bc2c8263 HEAD -- .github src tools/scenes tests/Darkraise.Tests/Portability tests/Darkraise.Win32UI.Scenes/budgets.json tests/Darkraise.Win32UI.Scenes/Scenes` prints nothing at the epic's last commit, and `tools/gates/ratchet-rulings.txt` holds no ruling line.

## Review rulings

Fable, round 1 of 1 (report `.dforge/spec-review-2026-12-11-programme-gates-design-1-report.md`):

- Gate 5's `Applies` did not cover `src/Darkraise.Win32UI/`, so a raised count with an unchanged baseline passed every gate (Blocker) — fixed: §3.3 adds the folder and the generators, A2.
- Gate 12's `Green` allowed an owner-ruled rise the script could not pass (High) — fixed with the owner's choice, the rulings file (§3.1, A8).
- Validating both sides with `budget.py`'s strict shape broke A6 and every later shape change (High) — fixed: gate 12 reads its own minimal shape and `budget.py` is untouched (§3.1, A7).
- The verdict named no base — fixed: `ratchet: held (base <sha7>)` and the `--all` form; a named base equal to `HEAD` exits 2.
- A milestone close could not see a number that fell and rose again — fixed: `--all` compares each first-parent step (A9).
- "Never a third dispatch" held per process only — fixed: `over twice` is final for the commit (gate `Why`, README), no `Known-flaky` line (A1), and a line before the rerun.
- The guard checked one hop — fixed: it computes the namespaces that reach the excluded code to a fixed point (A17).
- A counting-rule change could lower counts and baseline together unseen — fixed: `note: counting rules changed` (A11).
- Nits applied: gate 13's `Green` in full; the over match searches inside a stdout line only, stderr passes through, the environment is inherited; A10 and A19 live in a pinned acceptance test; `tests/Directory.Build.props` added and the absent `Directory.Packages.props` dropped from gate 13; `--repo` defaults stated.
- Totals per kind, a gate 13 script rather than `Known-flaky`, appending gates 12 and 13 and `Applies: always` for gate 12 stand as written.
- Undecided items settled by the owner: the rulings file, and raised goals flagged.
