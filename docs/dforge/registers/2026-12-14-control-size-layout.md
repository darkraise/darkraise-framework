# Control size changes reach layout

**Source:** Owner, 2026-12-14, on the finding of the December proof ("assigning `Control.Width` requests no layout, so a wrapped label keeps its old height until another layout pass"): "how can we fix that issue?", then "as your recommendation, ensure the performance and memory footprint", then the dialog answers "On the December branch", "Scenes, counts, allocations (Recommended)", "Both together", "Coalesced before next paint (Recommended)" and "Yes, boards (Recommended)". Row 5 comes from the call-site inventory of the same day.
**Covers:** docs/dforge/specs/2026-12-14-control-size-layout-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Assigning `Control.Width` requests no layout, so a wrapped label keeps its old height until another layout pass: "how can we fix that issue?" | docs/dforge/plans/2026-12-14-control-size-layout.md | A1, A2, A3, A4, A5, A6, A11, A20, A21, A23 | done | See UX-1 and UX-2. Coalesced before the next paint |
| 2 | "ensure the performance and memory footprint" | docs/dforge/plans/2026-12-14-control-size-layout.md | A10, A14, A15, A16, A17, A18 | done | See OP-3, OP-4 and OP-5. Scenes, counts, allocations |
| 3 | "Both together": move the framework's internal placement assignments off the public setters | docs/dforge/plans/2026-12-14-control-size-layout.md | A7, A8, A9, A19 | done | See UX-3 and Appendix A of the spec (31 placement sites) |
| 4 | "Yes, boards": annotated before-and-after state boards of the affected surfaces | docs/dforge/plans/2026-12-14-control-size-layout.md | A12, A13, A22 | done | See UI-1, UI-2, OP-1 and OP-2 |
| 5 | DataGrid header fit: `HeaderControlFit` measures a centre or right aligned header control at its previous placement, not at its natural size | - | - | deferred | DataGrid header fit: this plan preserves today's pixels; the fix waits for the owner's ruling |
| 6 | Three Postgres driver tests depend on timing and fail at times on a hosted runner: `DataPostgresDriverAcceptance.a30`, `DataPostgresSweepAcceptance.a3` and `PoolDriverTests.Idle_rule_order` | - | - | open | Found in Task 9; the owner ruled them runner flakes (2026-12-15); the fix belongs to the data worktree |
| 7 | `tools/gates/scene_budgets.py` (gate 13) cannot start `tools/ci-dispatch.sh` from Windows Python (WinError 193) | - | - | open | Found in the final review; the same dispatch was run through bash (run 49530028999) |
| 8 | The find-bar row of the painting test (`a7_painting_requests_nothing("code-find-bar")`) was not checked by mutation, so it is not shown that it can fail | - | - | open | Final review, Minor: put `ArrangeFindBar` back on the public setter and run the row |
