# SDD ledger — plan: docs/superpowers/plans/2026-07-30-win32ui-controls-backlog-3-plan.md

Branch: feat/win32ui-framework. Baseline: e3d80eb0 (plan commit).
Budget: 394 warnings / 0 errors. Suite green at every commit. LOCAL only — never push.

Pre-flight scan:
- Fixed before execution: Task 11 declared `_searchCts` readonly then required
  reassigning it, and duplicated the flush-on-empty branch across Steps 4 and 8.
  Collapsed to one correct version. Committed as a plan amendment.
- Noted, not escalated: Task 10 Step 5 makes right-click select the row under the
  cursor for every ListBox in the framework, not just the file dialog. This is
  required for correctness of the feature requested (without it, "Delete" on a
  right-clicked-but-unselected row would act on the previous selection), and the
  plan carries the rationale in a code comment. A YAGNI-minded reviewer may flag
  it as scope; the ruling is that it is load-bearing for Task 12.

