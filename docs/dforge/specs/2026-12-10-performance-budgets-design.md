# Performance budgets — design

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

Epic M1 #5 of the framework improvement programme (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`),
requirement R6: "Each fixed scene has a numeric budget the owner set from R4's baseline." Roadmap:
`docs/dforge/roadmaps/framework-improvement.md`. Register: `docs/dforge/registers/2026-12-10-performance-budgets.md`.
The scenes, the runner, its JSON report and the kept baselines are those of the frame-counters epic
(`docs/dforge/specs/2026-12-09-frame-counters-fixed-scenes-design.md`, merged into master 2026-12-10).

## Decisions

Each line is a question asked on 2026-12-10 and the owner's answer, quoted.

- Process for this epic: "Full dforge flow (Recommended)".
- The finished native-reference ratchet branch before this epic's branch is cut: "Merge into local master
  (Recommended)" — merged as `05be44489`; this branch is cut from master at `4066ca4e4`.
- Where the budget numbers come from, given that the owner's Windows run (frame-counters register row 4) has not
  happened: "Hosted runner for now" — the budgets are set from the hosted `windows-latest` runner; the owner's
  machine gets its own set later.
- What a budget means: "Ceiling now, target later (Recommended)" — two numbers per budgeted counter: a ceiling just
  above today's figure, which a check enforces from now on, and a goal that M3 must meet (R15).
- Which counters carry a budget: "Frame and action medians (Recommended)" — the median frame time of every scene, and
  the median action time of `cards-50`, `code-edit-10mb` and `grid-sort-100k`.
- How the ceilings are derived: "Measure spread first (Recommended)" — the branch is pushed as
  `feat/performance-budgets` and `scenes=true` is dispatched three more times; each ceiling is the highest of the
  hosted medians plus 20 %, rounded up; the owner approves the numbers at this spec's review.
- The three runs landed on three AMD processor models, with medians up to twice apart between models and within
  about 3 to 18 % on one model (§3.5). Asked how the hosted ceilings handle that: "Per processor + fallback
  (Recommended)" — the hosted set keeps ceilings per processor model, taken from the report's `processor` field, each
  from that model's runs plus 20 %; a report from a model not in the file is judged against a loose fallback ceiling
  (all runs' highest plus 20 %), and its lines say so; six more runs are dispatched so each model seen has at least
  two runs.
- Where the check runs: "Python beside keep.py (Recommended)" — `tools/scenes/budget.py` and a `tools/scenes.sh
  --budget` option, runnable on any system against a downloaded report.

- At the spec review: A4's goals "Right"; how a ceiling comes down after M3 speeds a scene up: "Re-baseline via
  --from-line (Recommended)" — `propose --from-line N` and a README paragraph (§3.3, §3.6); the ceilings of §3.5:
  "Approve (Recommended)"; early CI: "No early run (Recommended)".

Early CI: none

Worktree: in-place

Finish: keep

## 1. Goal

Give each of the five fixed scenes numbers the owner set, in a file a script can read, and a check that says
whether a scenes report is within them. A ceiling catches a regression wherever the check is run (nothing runs it by itself until R7's epic); a goal states what milestone M3
must reach. The later epics wire the check into CI: the job summary (R7, "CI for scenes and ratchet") and the merge
gate (R8, "Programme gates declared").

## 2. Scope

In scope:

- `tests/Darkraise.Win32UI.Scenes/budgets.json`, the budgets of the `hosted` machine.
- `tools/scenes/budget.py` with two commands, `check` and `propose` (with `--from-line`).
- `tools/scenes.sh --budget`, and `--from FILE` accepted with `--budget` as well as with `--keep` (one of them).
- Nine more hosted reports appended to `tests/Darkraise.Win32UI.Scenes/results.jsonl` (§3.5).
- Tests in `tools/tests/test_scenes.py`; the README of the runner and `CLAUDE.md`.

Out of scope:

- Any CI change: no workflow step, job summary or schedule (R7), no gate in `docs/dforge/gates.md` (R8).
- The owner's machine's budgets: they are added to the same file, under that machine's name, after the owner runs
  `tools/scenes.sh --keep --machine <name>` (frame-counters register row 4).
- Meeting a goal: a goal a scene misses today is reported, not fixed (M3, R15).
- Budgets for the layout, record, paint and present counters, and for the 10th and 90th percentiles.
- Choosing the processor a hosted run gets: GitHub assigns it.

## 3. Design

### 3.1 The budgets file

`tests/Darkraise.Win32UI.Scenes/budgets.json`, written from `propose`'s output (§3.3) with the goals added by hand.
Its shape, with one processor shown and the numbers left out:

```json
{
  "schema": 1,
  "machines": {
    "hosted": {
      "goals": {
        "cards-50": { "frame": 16.7, "action": 16.7 },
        "list-scroll": { "frame": 16.7 },
        "animation": { "frame": 16.7 },
        "code-edit-10mb": { "frame": 16.7, "action": 16.7 },
        "grid-sort-100k": { "frame": 16.7, "action": 100 }
      },
      "processors": {
        "AMD64 Family 25 Model 17 Stepping 1, AuthenticAMD": {
          "lines": [1, 2, 6, 10],
          "ceilings": { "cards-50": { "frame": 0, "action": 0 }, "...": {} }
        }
      },
      "fallback": {
        "lines": [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
        "ceilings": { "cards-50": { "frame": 0, "action": 0 }, "...": {} }
      }
    }
  }
}
```

Values are milliseconds and compare with the report's `median` of the same counter. A machine name is the report's
`machine` field (`hosted` for every GitHub runner); a processor name is the report's `processor` field, matched
exactly. `lines` names the 1-based lines of `tests/Darkraise.Win32UI.Scenes/results.jsonl` the ceilings came from,
in ascending order; `keep.py` only appends to that file, so a number keeps naming the same report, and the report's
commit is on that line. A ceiling changes only in a commit the owner approved (R6). No test compares the file with
`propose` over the whole results file, so keeping another report changes no ceiling.

`processorCount`, `windows` and `softwareRender` are not part of the key: all ten hosted lines hold 4,
`Microsoft Windows NT 10.0.26100.0` and `false`. A machine whose reports differ in one of them needs a second machine
name.

The budgeted counters are fixed in `budget.py` as `BUDGETED`: `frame` for every scene of the catalog, and `action`
also for `cards-50`, `code-edit-10mb` and `grid-sort-100k`. In `cards-50` the action is setting a label's text,
which lays out the 50 cards synchronously. In `code-edit-10mb` it is typing one character, and in `grid-sort-100k`
it is the sort itself. In `list-scroll` and `animation` the action takes a few microseconds and carries no budget.

A machine's set is valid when:

- `goals` and every `ceilings` object hold every scene of the catalog, with exactly the counters `BUDGETED` names,
  each a positive number;
- `processors` is an object, possibly empty, of processor names to `{lines, ceilings}`;
- `fallback` is absent or one `{lines, ceilings}`;
- every `lines` is a non-empty ascending list of distinct positive integers;
- nothing else appears at any level.

### 3.2 `budget.py check`

```
python3 tools/scenes/budget.py check <report.json> [--budgets FILE]
```

`--budgets` defaults to `tests/Darkraise.Win32UI.Scenes/budgets.json` under the repository root.

1. The report must pass `keep.py`'s `check` (imported, not copied): schema 1, a NativeAOT build, a named machine,
   every scene of the catalog with its default frame and warm-up counts, none failed. A partial, JIT or failed run
   cannot be judged. `keep.py` is not edited; its reason is printed unchanged after `budget refused: `, wording
   such as "only a NativeAOT build is kept" included.
2. Every budgeted counter of the report must hold a `median` that is a number and not negative, and `processor` must
   be a string that is not blank (the runner writes `""` when `PROCESSOR_IDENTIFIER` is not set); otherwise the
   report is refused.
3. The budgets file must be valid: schema 1 and every machine's set valid as §3.1 defines, not only the report's
   machine's. It must hold a set for the report's machine.
4. The ceilings are the set's `processors` entry for the report's `processor`; with none, its `fallback`; with
   neither, the report is refused. The first line of output is `ceilings: <processor>` or
   `ceilings: fallback (no set for <processor>)`.
5. For each scene in catalog order and each budgeted counter, one line:
   `<scene> <counter> median <m> ceiling <c> <within|over> goal <g> <met|missed>`, the median with three decimal
   places, as the report holds it, and the ceiling and the goal with one. Both verdicts compare the unrounded median;
   a median equal to its ceiling is within, and one equal to its goal is met.
6. A line `goals: met` or `goals: missed <n>`, then the last line, `budget: within` or `budget: over <n>`, where `n`
   counts the counters over their goal or ceiling; when the fallback's ceilings were used, the last line ends with
   ` (fallback)`.

Exit 0 when nothing is over, whatever the goals; 1 when a counter is over its ceiling; 2 for bad usage, and for a
refused report or budgets file, with one line `budget refused: <reason>` on standard error and nothing on standard
output. Any other error also exits 2, never 1: an uncaught Python exception exits 1, which is the over-ceiling code.

### 3.3 `budget.py propose`

```
python3 tools/scenes/budget.py propose <results.jsonl> --machine NAME [--from-line N]
```

Reads every line of the results file that passes `keep.py`'s `check`, holds the values §3.2 step 2 requires and
names the machine. A line that is not JSON or does not pass is skipped with one line on standard error,
`skipped line <n>: <reason>`; standard output holds only the JSON object. It prints a JSON object with `processors` and `fallback` as §3.1 shapes them, without `goals`,
which are the owner's:

- `processors` has an entry for each processor with at least two lines. Its ceilings come from those lines alone.
- `fallback` comes from every line read.

Each `{lines, ceilings}` it prints carries the numbers of the lines it used.

`--from-line N` reads only lines N onward; line numbers stay the file's. It is how a ceiling comes down: an M3 epic
that makes a scene faster ends with kept hosted runs of its last commit and a new set from `propose --from-line <the
first of them>`, which the owner approves before it replaces the old set. Without it, every line is read.

A ceiling is the highest median of its counter among its lines, multiplied by 1.2 and rounded up to the next 0.1 ms,
computed in decimal so that an exact product stays as it is (10.0 gives 12.0, not 12.1).
Exit 0; 2 for bad usage (an `N` below 1 included), an unreadable file or no line for the machine.

### 3.4 `tools/scenes.sh --budget`

`--budget` checks a report against the budgets with `budget.py check`: after the run, the run's own `scenes.json`,
or with `--from FILE` that file, on any system. `--from FILE` now needs exactly one of `--keep` and `--budget`.
`--keep` and `--budget` together are bad usage (exit 2, nothing kept), with or without `--from`: keeping first would
put an over-ceiling report among the baselines, and a report on disk can be given to each with `--from`. Without
`--from`, `--budget` is bad usage (exit 2, before any build) with scene ids, `--frames` or `--jit`, and outside CI
without `--machine NAME`: `check` refuses the report of such a run every time. The budgets file is
`tests/Darkraise.Win32UI.Scenes/budgets.json`, or the file `DARKRAISE_SCENES_BUDGETS` names, for the script's tests,
as `DARKRAISE_SCENES_RESULTS` is for `--keep`. `--budget` after a run whose runner exited
non-zero checks nothing and exits with the runner's code. `--budget` needs `python3` on the path, as `--keep` does.

### 3.5 The hosted baseline and the ceilings

The branch was pushed as `feat/performance-budgets` at `4066ca4e4`, and `scenes=true` was dispatched nine times in
turn (a newer dispatch with the same inputs cancels an older one). Each `scenes-report` was appended with
`tools/scenes.sh --keep --from`, so `results.jsonl` holds ten hosted lines: the frame-counters epic's at `6cd01e00a`
and these nine.

All ten runs had four processors, Windows NT 10.0.26100.0 and an AMD processor of one of three models, in
`results.jsonl` lines 1 to 10:

- Family 25 Model 17 Stepping 1 (Zen 4, by AMD's family numbering): lines 1, 2, 6 and 10.
- Family 26 Model 2 Stepping 1 (Zen 5): lines 3 and 5.
- Family 25 Model 1 Stepping 1 (Zen 3): lines 4, 7, 8 and 9.

The lowest and highest median of each budgeted counter per model, in milliseconds, and the ceiling §3.3's rule
gives (highest times 1.2, rounded up to 0.1 ms); these are the numbers `budgets.json` holds:

| Counter | Zen 4 (4 runs) | ceiling | Zen 5 (2 runs) | ceiling | Zen 3 (4 runs) | ceiling | fallback |
|---|---|---|---|---|---|---|---|
| cards-50 frame | 121.8–125.3 | 150.4 | 90.0–91.4 | 109.8 | 168.1–176.6 | 211.9 | 211.9 |
| cards-50 action | 112.4–115.7 | 138.8 | 82.2–83.8 | 100.6 | 156.3–164.4 | 197.3 | 197.3 |
| list-scroll frame | 3.11–3.66 | 4.4 | 1.94–2.11 | 2.6 | 3.77–4.21 | 5.1 | 5.1 |
| animation frame | 5.62–5.78 | 7.0 | 4.45–4.49 | 5.4 | 7.13–7.51 | 9.1 | 9.1 |
| code-edit-10mb frame | 24.4–27.9 | 33.5 | 20.2–20.7 | 24.9 | 29.9–30.6 | 36.8 | 36.8 |
| code-edit-10mb action | 8.43–10.76 | 13.0 | 6.74–7.07 | 8.5 | 10.4–11.0 | 13.3 | 13.3 |
| grid-sort-100k frame | 3.09–3.21 | 3.9 | 2.58–2.71 | 3.3 | 3.94–4.20 | 5.1 | 5.1 |
| grid-sort-100k action | 39.3–40.8 | 49.0 | 26.3–30.1 | 36.2 | 48.0–51.5 | 61.8 | 61.8 |

The fallback equals the Zen 3 ceilings because Zen 3 was the slowest model seen on every counter. Every frame
median is under the 16.7 ms goal except `cards-50` on all three models and `code-edit-10mb` on all three; the
`cards-50` action misses its goal on all three; the `grid-sort-100k` action meets its 100 ms goal on all three.

### 3.6 Documents

`tests/Darkraise.Win32UI.Scenes/README.md` gains a `Budgets` section: the file, the two counters, ceiling and goal,
per-processor ceilings and the fallback, `check` and `propose`, and how a new machine's or processor's set is added.
It also says: a report over its ceiling on code that did not change is dispatched again before anything else (GitHub
may assign another processor); an over report is not kept unless the owner rules it the new baseline, and a ceiling
is raised only by the owner; a processor with no set whose reports exceed the fallback gets a set from two reports
kept with `--keep --from` and `propose`, which the owner approves. How many reruns a gate allows is R8's. A last
paragraph says how a ceiling comes down after a scene gets faster (`propose --from-line`, §3.3).
`CLAUDE.md`'s `tools/scenes.sh` line names `--budget`.

## Acceptance

A1. [test, high] `budgets.json` holds `"schema": 1` and one machine set, `hosted`, valid as §3.1 defines, with a `fallback` whose `lines` are 1 to 10 and a `processors` entry for each of the three processor names of §3.5, whose `lines` are the ones §3.5 lists.
A2. [test, high] For every `{lines, ceilings}` of the committed `budgets.json`, each named line of the committed `results.jsonl` passes `keep.py`'s check, names the set's machine and, in a `processors` entry, that processor, and the ceilings equal §3.3's rule applied to those lines alone. Appending a line to `results.jsonl` changes no ceiling and fails no test.
A3. [test, high] The first ten lines of `results.jsonl` are `hosted` lines that pass `keep.py`'s check; lines 2 to 10 carry commit `4066ca4e4`.
A4. [demo, confirmed] The `hosted` goals are 16.7 ms for every frame median, 16.7 ms for the action medians of `cards-50` and `code-edit-10mb`, and 100 ms for the action median of `grid-sort-100k`.
A5. [test, high] `budget.py check` on a whole default NativeAOT `hosted` report from a processor with a set, whose every budgeted median is at or under its ceiling, prints `ceilings: <processor>`, one line per budgeted counter in catalog order as §3.2 step 5 gives it, a `goals:` line, then `budget: within`, and exits 0.
A6. [test, high] A report from a processor with no set is judged against `fallback`: the first line is `ceilings: fallback (no set for <processor>)`, the counter lines carry the fallback's ceilings, the last line is `budget: within (fallback)`, and with every median within them the exit code is 0.
A7. [test, neg, high] With one budgeted median above its ceiling, that counter's line says `over`, the last line is `budget: over 1` and the exit code is 1.
A8. [test, neg, high] A median above its goal but within its ceiling prints `missed` and `goals: missed 1` and does not change the exit code: 0.
A9. [test, neg, high] `check` exits 2 with one `budget refused: <reason>` line on standard error and nothing on standard output for: a JIT report; a report run with `--frames 3`; a report missing a scene; a report with a failed scene; a report from a machine with no set; a report whose processor has no set when the machine has no `fallback`; a report with no `processor` field; a report whose `processor` is an empty string; a report whose budgeted median is missing or not a number; an unreadable budgets file; a budgets file of another schema; and a set missing a scene, missing or adding a counter, holding a value that is not a positive number, or holding an unknown key.
A10. [test, high] `propose` reads only the lines of its machine that pass `keep.py`'s check and §3.2 step 2, reports each skipped line as `skipped line <n>: <reason>` on standard error, names the lines it used in each `lines`, gives a processor an entry only when it has at least two lines, builds `fallback` from every line, and makes each ceiling the highest median times 1.2 rounded up to the next 0.1 ms (a median of 10.0 gives 12.0, and one of 10.01 gives 12.1); it exits 2 when no line is left.
A11. [test, high] `BUDGETED`'s scene ids are the catalog's (`SceneCatalog.cs`, as `test_default_counts_match_the_catalog` reads it), so a new scene without a budget fails the suite.
A12. [test, high] `tools/scenes.sh --budget --from FILE` runs on Linux, builds nothing and exits with `check`'s code (0, 1 or 2); `--from FILE` without `--keep` or `--budget` exits 2; `--keep --budget` exits 2 and keeps nothing; `--budget` without `--from` and with `--jit`, `--frames` or scene ids exits 2 before any build; the script reads `DARKRAISE_SCENES_BUDGETS` in place of the committed file.
A13. [demo, neg, high] `git diff --stat 4066ca4e4 HEAD -- .github docs/dforge/gates.md` prints nothing at the epic's last commit: the CI wiring and the gate are R7's and R8's.
A14. [demo, high] The runner's README has a `Budgets` section and `CLAUDE.md`'s `tools/scenes.sh` line names `--budget`, as §3.6 says, the section's paragraph on an over report included.
A15. [test, high] `propose --from-line N` reads only lines N onward and its `lines` carry the file's numbers (with lines 1 to 10 and `--from-line 3`, the fallback's `lines` are 3 to 10); `--from-line 0` and an `N` past the last line of the machine exit 2.

## Review rulings

Fable, spec review round 1 (2026-12-10; `.dforge/spec-review-2026-12-10-performance-budgets-design-1-report.md`), 16 rulings, all applied:

- R1 Decisions and §3.5's numbers carried out as written; §3.5 recomputed from the ten lines and correct.
- R2 A set names its `results.jsonl` lines (`lines`), not commits: nine lines share one commit.
- R3 A1 to A3 stay true when a line is appended; a ceiling changes only in an owner-approved commit.
- R4 `--keep` with `--budget` is bad usage.
- R5 `--budget` refuses before a build a run whose report `check` would refuse.
- R6 `DARKRAISE_SCENES_BUDGETS` names the budgets file for the script's tests.
- R7 `check` refuses a missing or non-numeric median and a blank `processor`; any error exits 2, never 1.
- R8 Every machine's set is validated, not only the report's.
- R9 Medians print with three decimals; a `goals:` line; a ` (fallback)` suffix on the last line.
- R10 `propose` names each skipped line on standard error.
- R11 The README says what to do with an over report on unchanged code.
- R12 The riskiest assumption's evidence lists every spread and what the runs do not sample.
- R13 A13 is a demo statement checked with `git diff`.
- R14 §1 says nothing runs the check by itself until R7.
- R15 `keep.py` is not edited; its refusal reason is printed as is.
- R16 Processor count, Windows build and software rendering are not part of the key.

## Riskiest assumption

That two or more runs on one processor model bound that model's medians closely enough for a 20 % headroom, so a
later run of unchanged code on the same model stays within its ceiling, and that the fallback, built from every model
seen, holds a model not yet seen.

Evidence: the ten hosted runs of §3.5 (nine dispatched 2026-12-10 between 10:57 and 11:50 UTC, runs 48530407244
to 48538369562). On one model the highest median exceeds the lowest by 0.9 to 7.1 % for
18 of the 24 model and counter pairs; by 9.2 % (`list-scroll` frame, Zen 5), 11.8 % (`list-scroll` frame, Zen 3),
14.4 % (`code-edit-10mb` frame, Zen 4) and 14.4 % (`grid-sort-100k` action, Zen 5); by 17.6 % for the `list-scroll`
frame on Zen 4 (3.11 to 3.66 ms); and by 27.6 % for the `code-edit-10mb` action on Zen 4 (one run at 8.43 ms, the
other three 9.77 to 10.76 ms). The spread is mostly per run: line 2 holds seven of the eight Zen 4 maxima and line 4
six of the eight Zen 3 maxima, so a model's ceilings rest on as many machine states as it has runs. A ceiling built
from any two of a model's four runs holds the other two on Zen 3 and Zen 4 (the tightest case is the
`code-edit-10mb` action on Zen 4: 8.432 and 9.766 give 11.8 against 10.757), which is the evidence for Zen 5's
two-run set. Each ceiling is 20 % above its model's highest run, so no run seen
exceeds it. Across models the medians differ by up to 1.96 times (`cards-50` frame, 90.0 against 176.6 ms), which
the per-processor sets absorb.

Not verified: Zen 5 has two runs only, and no Intel processor appeared. Nine of the ten runs fall within 53 minutes
of one day, so variation between days, a new `windows-latest` image and a new toolchain on it (the runner is
compiled on the runner) are not sampled, and the report records neither. A model not yet seen and slower than Zen 3
would exceed the fallback; the check then fails, and the remedy is a set for that model
from its kept runs (`propose` after two of them). The later CI epic (R7) is where that becomes visible.
