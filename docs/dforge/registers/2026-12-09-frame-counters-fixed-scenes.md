# Frame counters and fixed scenes — requirements

**Source:** framework improvement programme spec (docs/dforge/specs/2026-12-06-framework-improvement-design.md) R3, R4 and R63, epic M1 #3; the spec's own owner check and documentation gap (sections 3.3 and 4)
**Covers:** docs/dforge/specs/2026-12-09-frame-counters-fixed-scenes-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R3: Win32UI reports layout, record, paint and present time per frame through a permanent counter that costs nothing measurable when switched off. | - | A1, A2, A3, A4, A5, A6, A7, A20, A21 | open | - |
| 2 | R4: A script runs at least three fixed scenes (the 50-card worst case, a long-list scroll, a continuous animation) and prints median counters with their spread. | - | A8, A9, A10, A11, A12, A13, A14, A15, A16, A17, A18, A19, A22, A23, A24 | open | - |
| 3 | R63: The fixed scenes also cover an edit in a 10 MB CodeDisplay document and a sort of a 100,000-row DataGrid. | - | A8, A9, A17, A18 | open | - |
| 4 | Owner check (spec decision 2, section 3.3): the owner runs tools/scenes.sh --keep on his Windows machine, so results.jsonl holds the figures the R6 budgets are set from | - | - | open | an owner step after the epic, not an acceptance statement |
| 5 | Gate 8, first clause: Darkraise.Win32UI suppresses CS1591 (NoWarn), so no folder there makes it an error for the public types this epic adds (FrameTimings, Window.FrameTimed, MotionSettings.Override); A20 checks their XML documentation instead (spec section 4) | - | A20 | open | owner ruling wanted: accept until the roadmap's M15 documentation work, or lift NoWarn for Diagnostics in this epic |
