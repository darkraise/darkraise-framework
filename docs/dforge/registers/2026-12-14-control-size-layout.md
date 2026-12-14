# Control size changes reach layout

**Source:** Owner, 2026-12-14, on the finding of the December proof ("assigning `Control.Width` requests no layout, so a wrapped label keeps its old height until another layout pass"): "how can we fix that issue?", then "as your recommendation, ensure the performance and memory footprint", then the dialog answers "On the December branch", "Scenes, counts, allocations (Recommended)", "Both together", "Coalesced before next paint (Recommended)" and "Yes, boards (Recommended)". Row 5 comes from the call-site inventory of the same day.
**Covers:** docs/dforge/specs/2026-12-14-control-size-layout-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Assigning `Control.Width` requests no layout, so a wrapped label keeps its old height until another layout pass: "how can we fix that issue?" | docs/dforge/plans/2026-12-14-control-size-layout.md | A1, A2, A3, A4, A5, A6, A11, A20, A21, A23 | planned | See UX-1 and UX-2. Coalesced before the next paint |
| 2 | "ensure the performance and memory footprint" | docs/dforge/plans/2026-12-14-control-size-layout.md | A10, A14, A15, A16, A17, A18 | planned | See OP-3, OP-4 and OP-5. Scenes, counts, allocations |
| 3 | "Both together": move the framework's internal placement assignments off the public setters | docs/dforge/plans/2026-12-14-control-size-layout.md | A7, A8, A9, A19 | planned | See UX-3 and Appendix A of the spec (31 placement sites) |
| 4 | "Yes, boards": annotated before-and-after state boards of the affected surfaces | docs/dforge/plans/2026-12-14-control-size-layout.md | A12, A13, A22 | planned | See UI-1, UI-2, OP-1 and OP-2 |
| 5 | DataGrid header fit: `HeaderControlFit` measures a centre or right aligned header control at its previous placement, not at its natural size | - | - | deferred | DataGrid header fit: this plan preserves today's pixels; the fix waits for the owner's ruling |
