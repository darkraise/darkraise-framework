# win32ui-scenes

The fixed-scene runner of `Darkraise.Win32UI`. It opens one real window with a 960 by 640 client area, mounts each
scene in it, drives a fixed number of frames and prints, per scene, the median and the 10th and 90th percentile of
the layout, record, paint, present, frame and action times that `Window.FrameTimed` reports. It uses only the public
API of `Darkraise` and `Darkraise.Win32UI`.

Figures count only from a NativeAOT build run through `tools/scenes.sh`. A JIT build prints
`figures from a JIT build do not count` in its header.

## The keyboard and the pointer

The runner leaves both to whoever is using the machine. Its window is shown without activation, so it never takes
the keyboard focus, and the runner never moves the pointer. A scroll re-reads the real cursor
(`InputRouter.RefreshHoverAtCursor`), so a pointer inside the client area would put hover states into the frames:
when the pointer is inside the window as it opens, the runner moves the window to a screen edge clear of it (when the
screen has one), and a scene whose frame is painted with the pointer inside the client area fails with
`the pointer was over the window; keep it off the runner's window while it runs`. Keep the pointer off the window;
other windows may cover it. An attended run's figures come from a window that is not in the foreground, which Windows schedules
without the foreground boost, so they are not comparable with local runs kept before `0f1879225`, whose window was
activated; keep an attended baseline only beside attended ones.

A GitHub Actions run (`GITHUB_ACTIONS=true`) is unattended: its window is activated and the pointer is parked in a
screen corner outside it, as the `hosted` budgets' kept runs were, since the runner's 1024 by 768 desktop may have no
edge that clears the pointer.

## Command line

```
win32ui-scenes [--scene <id>[,<id>…]] [--frames N] [--warmup N] [--commit SHA] [--machine NAME] [--json FILE] [--list]
```

- `--scene`: the scenes to run, in catalog order when omitted.
- `--frames`: measured frames per scene (1 or more), replacing each scene's own count.
- `--warmup`: frames driven before the measured ones (0 or more, default 30).
- `--commit`, `--machine`: copied into the report header.
- `--json` writes the report as each scene ends. Each timing summary also includes nearest-rank
  `p95` and `p99` in milliseconds. Older reports omit them. Use at least 100 measured frames
  when comparing tails, since p99 for 50 frames is the slowest frame.
- `--list`: prints the scene ids, one per line, and opens nothing.

Exit codes: 0 when every chosen scene reported, 1 when a scene failed, 2 for a bad argument.

## Scenes

`cards-50`, `list-scroll`, `animation`, `code-edit-10mb` and `grid-sort-100k`.

## The header-only run

With `DARKRAISE_SCENES_HEADER_ONLY=1` the runner accepts its arguments, prints the header lines that need no window
and exits 0; it opens no window and writes no JSON, even with `--json`. `--list` and a bad argument behave as without
the variable. It exists for the suite's child-process test (`ScenesProcessTests`), which runs where no window can
open.

## Budgets

`budgets.json` holds a budget for each machine that keeps reports in `results.jsonl`; today that is only `hosted`,
the GitHub-hosted Windows runner. Each machine has `goals`, a set of ceilings per processor under `processors` (keyed by
the report's `processor` string), and a `fallback` set used when the report's processor has none. Two counters are
budgeted: the median `frame` time of every scene, and the median `action` time of `cards-50`, `code-edit-10mb` and
`grid-sort-100k`.

- A **ceiling** is enforced: a median above it fails the check. Each one is the highest median of that counter across
  the kept reports its set names, plus 20%, rounded up to 0.1 ms.
- A **goal** is reported, never enforced: 16.7 ms (one frame at 60 Hz) for every counter, and 100 ms for the
  `grid-sort-100k` action.
- `lines` names the lines of `results.jsonl` a set's ceilings came from, counted from 1. A set reads only its own
  lines, so a report appended later changes no ceiling.

`python3 tools/scenes/budget.py check <report.json> [--budgets FILE]` judges one report: it prints each counter's
median against its ceiling and goal, then `goals: met` or `goals: missed <n>` and `budget: within` or
`budget: over <n>`, and exits 0 within every ceiling, 1 over one or more, 2 for a refused report or budgets file.
`python3 tools/scenes/budget.py propose results.jsonl --machine NAME [--from-line N]` prints the sets the kept lines
of one machine give, from line N on: one per processor with at least two lines, and the fallback over every line.

`tools/scenes.sh --budget --machine NAME` runs every scene at its default frame count and checks the report;
`tools/scenes.sh --budget --from FILE` checks a downloaded `scenes-report` on any system.

**A new machine or processor.** Keep at least two whole default runs on it (`tools/scenes.sh --keep`), run `propose`,
and copy its set into `budgets.json` (with `goals` for a new machine) in a commit the owner approved. Until then a
known machine's report on a new processor is judged against the fallback.

**A report over its ceiling on unchanged code.** Dispatch the scenes again. An over report is not kept unless the
owner rules it the new baseline, and only the owner raises a ceiling. A processor whose reports exceed the fallback
gets its own set from two kept reports and `propose`, approved by the owner. The merge gate is gate 13 of
`docs/dforge/gates.md`: after an over report it dispatches once more, and `scene budgets: over twice` is final for the
commit and goes to the owner. A ceiling or goal the owner raises gets a line in `tools/gates/ratchet-rulings.txt`, which
gate 12 reads.

**A ceiling coming down.** After a scene gets faster, keep runs of the faster commit, run
`propose --from-line <the first of them>`, and lower the ceilings it gives in a commit the owner approved.

## In CI

The `scenes` job of `.github/workflows/ci.yml` runs on `windows-latest` in two ways:

- **A push to `feat/**`** runs it beside the other push jobs, every scene at its default frame count.
- **A `scenes=true` dispatch** runs it alone (any other input is refused); `scenes_args="<ids> --frames N"` narrows
  the run.

After `Fixed scenes` (`tools/scenes.sh --out "$RUNNER_TEMP/scenes"`) and before the `scenes-report` upload, the
`Scene budgets` step runs `budget.py check` on the report. It is skipped when `scenes_args` is set, since a partial
run cannot be judged. Its exit 1, a median over its ceiling, fails a dispatch; on a push it becomes a
`::warning::scene budgets:` annotation and the step passes. Any other failure (a refused report, a missing
`python`) fails the job on both. After the upload, the `Scenes summary` step (`tools/scenes/summary.py`, which never
fails the job) writes the run's header, one row per scene and the budget verdict to the job summary and to its own
log; on a push it adds `report only: a push run does not enforce the ceilings`.

A push's verdict is reported only. No step and no script reads `Scene budgets`' outcome or conclusion on a push:
there the step concludes `success` over a ceiling too, the job is green, `tools/ci-wait.sh --event push` exits 0 and
prints nothing about it, and the verdict is in the warning annotation, the `Scenes summary` log and the job summary
only. The dispatch is what a gate runs (gate 13, through `tools/gates/scene_budgets.py`):

```bash
tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true
```

which requires both steps to conclude `success`, so a dispatch over a ceiling, or one whose budget step was skipped,
fails it.

A push run whose scenes job failed for a reason outside the change (a runner that would not open the window, a
failed download) is rerun with `gh run rerun <run id> --failed`; `tools/ci-wait.sh --event push` then reads the new
attempt.
