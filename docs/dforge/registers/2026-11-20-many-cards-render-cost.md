# Many-cards render cost

**Source:** darkunel register docs/dforge/registers/2026-11-19-win32ui-client-auto.md row 5, and the spec review's critic findings, 2026-11-20
**Covers:** docs/dforge/specs/2026-11-20-many-cards-render-cost-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | A toast moved by Position out of a hovered deck never auto-dismisses (adjacent existing bug, Controls/Toast.cs; found by the spec critic) | - | - | deferred | out of scope for the render-cost spec; owner to schedule |
| 2 | A4: paint culling — a scrolled ScrollViewer of 50 cards records no more draw calls than the three visible cards | - | - | deferred | owner dropped part B (Tasks 4-5) on 2026-11-27: paint is 0.40% of the launch lag |
| 3 | A5: paint culling still paints partly visible, overscan, effect/transform, opted-out and switch-off cases | - | - | deferred | owner dropped part B (Tasks 4-5) on 2026-11-27: paint is 0.40% of the launch lag |
