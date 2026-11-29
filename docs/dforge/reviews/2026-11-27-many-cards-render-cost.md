# Review record: 2026-11-27-many-cards-render-cost

Plan: docs/dforge/plans/2026-11-27-many-cards-render-cost.md
Retained: 2026-11-27

Review depth: standard (spec,task-risk:2)
Acceptance QA: complete — 6 pass, 0 fail, 0 flaky, 0 cannot-test, 1 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 2 Important, 0 Minor; fixed 2, rejected 0
final review lens test-quality — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens code-quality — 0 Critical, 4 Important, 0 Minor; fixed 4, rejected 0; parts docs-comments=3,lang-bash=1,lang-csharp=0,type-design=0
Test ratio: 801 test / 45 code lines (65afb9d..7ed7cba)
Final review: clean (commits 65afb9d..7ed7cba)

## Amendments

## A1 — Task 4
Reason: Step 0 calls `auto-run stop` in a run the ledger rules interactive, and the fixture leaves the view-edge geometry open, so the culling assertions can fail spuriously.
Cost if wrong: one extra status call, and a fixed 80 px gap where any gap above the overscan would do.
### Old
````text
Read the `Verdict:` line of `docs/dforge/notes/2026-11-27-many-cards-lag.md`. On `Verdict: return-to-owner`, build nothing more: run `bash D:/Repositories/Personal/darkraise-ai-plugins/plugins/dforge/scripts/auto-run stop --reason "paint is under half the launch lag (Task 1); owner decides on B and C"`, then dforge:handoff, naming the note. On `Verdict: continue`, go on.

- [ ] **Step 1: Write the failing test**

Fixture (shared helper in the file): a `ScrollViewer` holding a `StackPanel` of `Card`s; each card holds two `Label`s and a `Button` and keeps its default shadowed style; the gap between neighbouring cards exceeds 32 px (the overscan for an unfocused card), and the viewer is sized and scrolled with `ScrollTo` so that exactly three whole cards lie inside it. "Draw calls" means `Rects.Count + Texts.Count + Shadows.Count + Images.Count + Gradients.Count` on a fresh `RecordingDrawingContext` after one `VisualTreeRenderer.Render(viewer, ctx, viewer.Width, viewer.Height, cullToClient: true)`.
````
### New
````text
Read the `Verdict:` line of `docs/dforge/notes/2026-11-27-many-cards-lag.md`. On `Verdict: return-to-owner`, build nothing more: when `bash D:/Repositories/Personal/darkraise-ai-plugins/plugins/dforge/scripts/auto-run status` exits 0 (an auto run is bound to this session), run `bash D:/Repositories/Personal/darkraise-ai-plugins/plugins/dforge/scripts/auto-run stop --reason "paint is under half the launch lag (Task 1); owner decides on B and C"`; in every case then run dforge:handoff, naming the note, and stop. On `Verdict: continue`, go on.

- [ ] **Step 1: Write the failing test**

Fixture (shared helper in the file): a `ScrollViewer` holding a `StackPanel` of `Card`s; each card holds two `Label`s and a `Button` and keeps its default shadowed style; the gap between neighbouring cards is 80 px (more than an unfocused card's overscan), the viewer's inner height is exactly three cards plus two gaps, and it is scrolled with `ScrollTo` so the first visible card's top edge meets the view's top edge — so exactly three whole cards lie inside it and each neighbour lies a full gap outside the view. "Draw calls" means `Rects.Count + Texts.Count + Shadows.Count + Images.Count + Gradients.Count` on a fresh `RecordingDrawingContext` after one `VisualTreeRenderer.Render(viewer, ctx, viewer.Width, viewer.Height, cullToClient: true)`; the baseline tree below is rendered the same way.
````

## A2 — Task 5
Reason: no step verifies that the window's two paint paths pass `cullToClient: true`, and neither has a headless test seam.
Cost if wrong: one redundant grep.
### Old
````text
Run: `tools/test.sh --project win32ui PaintCullingTests`
Expected: PASS
````
### New
````text
Run: `tools/test.sh --project win32ui PaintCullingTests`
Expected: PASS
Run: `grep -c 'cullToClient: true' src/Darkraise.Win32UI/Controls/Window.cs`
Expected: `2` — `HandleRetainedPaint` and `CaptureClient` both call the culling entry; neither path has a headless test seam, and the pixel comparison below cannot tell a window that culls from one that does not.
````
