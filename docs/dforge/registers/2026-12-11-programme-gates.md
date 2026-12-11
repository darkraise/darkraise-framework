# Programme gates declared — requirements

**Source:** docs/dforge/specs/2026-12-06-framework-improvement-design.md R8 (roadmap docs/dforge/roadmaps/framework-improvement.md, M1 #7)
**Covers:** docs/dforge/specs/2026-12-11-programme-gates-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R8: docs/dforge/gates.md declares this programme's merge gates: the budget gate and the ratchet gate. | docs/dforge/plans/2026-12-11-programme-gates.md | A1-A19 | done | merged into local master 2026-12-11 (898419eb0) |
| 2 | Gate 5 push run for the epic: push the feat/** branch and run tools/ci-wait.sh --event push (the auto run never pushes) | - | - | deferred | owner: push and CI run at the epic's end |
| 3 | Gate 13 scenes dispatch for the epic: python3 tools/gates/scene_budgets.py at the pushed branch | - | - | deferred | owner: dispatch at the epic's end |
