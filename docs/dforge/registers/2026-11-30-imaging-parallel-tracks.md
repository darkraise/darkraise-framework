# Imaging parallel tracks — requirements

**Source:** owner request 2026-11-30 in the register sweep 4 session
**Covers:** docs/dforge/specs/2026-11-30-imaging-parallel-tracks-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | add the rule for framework imaging implementation and related plans: always use one worktree darkraise-framework-imaging as worktree | docs/dforge/plans/2026-11-30-imaging-parallel-tracks.md | A1-A3, A7, A10 | planned | - |
| 2 | Revise the remaining plans to make them can run parallel, dforge will run them in parallel via sub-session and sub-agent | docs/dforge/plans/2026-11-30-imaging-parallel-tracks.md | A4-A6, A11-A13 | planned | - |
| 3 | Home + temp worktrees (owner, 2026-11-30: darkraise-framework-imaging is the only persistent imaging worktree and runs the orchestrating session; each parallel epic runs as a sub-session or sub-agent in a temporary isolated worktree on its own feat/<slug> branch, created by the harness and removed after the merge) | docs/dforge/plans/2026-11-30-imaging-parallel-tracks.md | A2, A12 | planned | - |
