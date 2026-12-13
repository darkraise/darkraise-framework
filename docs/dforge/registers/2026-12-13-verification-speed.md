# Verification speed — requirements

**Source:** owner, 2026-12-13 speed programme (register /root/repositories/darkraise-ai-plugins/docs/dforge/registers/2026-12-13-speed-programme.md row 1; roadmap docs/dforge/roadmaps/framework-improvement.md, M2 #8)
**Covers:** docs/dforge/specs/2026-12-13-verification-speed-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Design 1: the push run proves the integration check; Core suite and Tool tests gates carry CI: ci.yml | docs/dforge/plans/2026-12-13-verification-speed.md | A2 | planned | - |
| 2 | Design 2: the Linux push work runs as parallel jobs under 900 s, none over 12 minutes; ci.yml runs on auto/** | docs/dforge/plans/2026-12-13-verification-speed.md | A6, A7 | planned | - |
| 3 | Design 3: the Python tool tests run their files in parallel processes, local budget 120 s | docs/dforge/plans/2026-12-13-verification-speed.md | A8 | planned | - |
| 4 | Design 4: every gate has Tier and Budget, Paths where Applies limits it; 4, 6, 10 sweep; 7, 8, 9 Evidence: review | docs/dforge/plans/2026-12-13-verification-speed.md | A1, A3 | planned | - |
| 5 | Design 5: nightly.yml runs the corpus, the four NativeAOT legs and one 61-minute fuzz job per target | docs/dforge/plans/2026-12-13-verification-speed.md | A5 | planned | - |
| 6 | Design 6: gate 14 Last sweep green (tools/gates/sweep_green.py) | docs/dforge/plans/2026-12-13-verification-speed.md | A4 | planned | - |
| 7 | Design 7: linked worktrees share the compiler server; no per-run build-server shutdown | docs/dforge/plans/2026-12-13-verification-speed.md | A11, A12 | planned | - |
| 8 | Design 8: acceptance-named C# files move to Darkraise.Acceptance.Tests | docs/dforge/plans/2026-12-13-verification-speed.md | A14 | planned | - |
| 9 | Design 9: a full core run fetches commit-gate LFS assets; VerificationAssets.Path refuses pointer files | docs/dforge/plans/2026-12-13-verification-speed.md | A9, A10 | planned | - |
| 10 | Design 10: no pipelines inside tests, enforced by a guard test | docs/dforge/plans/2026-12-13-verification-speed.md | A13 | planned | - |
