# Frame counters and fixed scenes — requirements

**Source:** framework improvement programme spec (docs/dforge/specs/2026-12-06-framework-improvement-design.md) R3, R4 and R63, epic M1 #3; the spec's own owner check and documentation gap (sections 3.3 and 4)
**Covers:** docs/dforge/specs/2026-12-09-frame-counters-fixed-scenes-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R3: Win32UI reports layout, record, paint and present time per frame through a permanent counter that costs nothing measurable when switched off. | docs/dforge/plans/2026-12-09-frame-counters-fixed-scenes.md | A1, A2, A3, A4, A5, A6, A7, A20, A21, A25 | planned | - |
| 2 | R4: A script runs at least three fixed scenes (the 50-card worst case, a long-list scroll, a continuous animation) and prints median counters with their spread. | docs/dforge/plans/2026-12-09-frame-counters-fixed-scenes.md | A8, A9, A10, A11, A12, A13, A14, A15, A16, A17, A18, A19, A22, A23, A24 | planned | A18 is read with docs/dforge/ excluded from its last commit (ruling a18-bookkeeping-commits, Opus, 2026-12-09; plan Assumptions): dforge's own records are no input of the scenes run |
| 3 | R63: The fixed scenes also cover an edit in a 10 MB CodeDisplay document and a sort of a 100,000-row DataGrid. | docs/dforge/plans/2026-12-09-frame-counters-fixed-scenes.md | A8, A9, A17, A18 | planned | - |
| 4 | Owner check (spec decision 2, section 3.3): the owner runs tools/scenes.sh --keep on his Windows machine, so results.jsonl holds the figures the R6 budgets are set from | - | - | deferred | the owner's step after the epic: run tools/scenes.sh --keep --machine <name> on his Windows machine; the plan delivers the script (Task 13) and the hosted baseline (Task 16) |
| 5 | Gate 8, first clause: Darkraise.Win32UI suppresses CS1591 (NoWarn), so no folder there makes it an error for the public types this epic adds (FrameTimings, Window.FrameTimed, MotionSettings.Override); A20 checks their XML documentation instead (spec section 4) | docs/dforge/plans/2026-12-09-frame-counters-fixed-scenes.md | A20, A25 | planned | Owner 2026-12-09: meet it for Diagnostics in this epic (spec decision 11) |
