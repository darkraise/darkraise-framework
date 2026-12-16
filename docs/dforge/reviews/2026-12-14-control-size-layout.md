# Review record: 2026-12-14-control-size-layout

Plan: docs/dforge/plans/2026-12-14-control-size-layout.md
Retained: 2026-12-15

Review depth: standard (spec,task-risk:3)
final review lens-skipped silent-failures reason=cap
Acceptance QA: complete — 16 pass, 0 fail, 0 flaky, 1 cannot-test, 6 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens ui-ux — 0 Critical, 1 Important, 0 Minor; fixed 0, rejected 1
final review lens test-quality — 0 Critical, 3 Important, 0 Minor; fixed 3, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-csharp=0,type-design=0,docs-comments=0
Test ratio: 3479 test / 448 code lines (8d0c2a2..406cc0d)
Final review: clean (commits 8d0c2a2..406cc0d)

## Amendments

## A1 — Task 1
Reason: the scene theory's class is in the `AnimationClock` collection, and xUnit sets a collection per class, so the theme test cannot carry `[Collection("ThemeManager")]` in the same class.
Cost if wrong: one extra class declaration.
### Old
````text
- `SizeLayoutPassCountTests.cs::Theme_change_runs_at_most_two_passes` (integration, `[Collection("ThemeManager")]`): given an arranged never-shown `Window` holding a `FindReplaceBar` and a `TagsInput` and one Dark to Light switch, asserts `PassCounter.Take()` equals the literal and is at most 2.
````
### New
````text
- `SizeLayoutPassCountTests.cs::SizeLayoutPassCountTests_ThemeChange.Theme_change_runs_at_most_two_passes` (integration; a second public class in the same file, `SizeLayoutPassCountTests_ThemeChange`, marked `[Collection("ThemeManager")]`, because a class holds one collection and `SizeLayoutPassCountTests` is in `AnimationClockCollectionDefinition.Name`; its name contains `SizeLayoutPassCountTests`, so the filter text of every later step still runs it): given an arranged never-shown `Window` holding a `FindReplaceBar` and a `TagsInput` and one Dark to Light switch, asserts `PassCounter.Take()` equals the literal and is at most 2.
````

## A2 — Task 1
Reason: the stop rule would stop the plan on scene rises that the step itself predicts at sites Tasks 4 to 6 move, and the revert misses the scene host's `TrialFlush()` in `SizeLayoutPassCountTests.cs`.
Cost if wrong: a real scene regression would be found at Task 7, where the literals and that task's stop rule still catch it.
### Old
````text
**Stop rule:** a count that rises at a site K6 and Appendix A do not name, the scratch geometry check failing, or a scene step count rising, stops the plan: revert the probe, write the finding to the ledger and ask the owner. Otherwise revert the probe: `git checkout -- src/Darkraise.Win32UI/Controls`, remove the `TrialFlush()` calls from `SizeLayoutTestHosts.cs` (and delete the scratch test), then confirm `git diff --stat -- src` prints nothing and `grep -rn TrialFlush tests src` prints nothing. (The harness files are new and untracked, so `git checkout` cannot restore them.)
````
### New
````text
**Stop rule:** a count that rises at a site K6 and Appendix A do not name (scene step counts included: for each scene step that rises, find the site that made the assignment and record it with the step in the ledger; a rise caused only by named sites is a predicted rise), or the scratch geometry check failing, stops the plan: revert the probe, write the finding to the ledger and ask the owner. Otherwise revert the probe: `git checkout -- src/Darkraise.Win32UI/Controls`, remove the `TrialFlush()` calls from `SizeLayoutTestHosts.cs` and from the scene host in `SizeLayoutPassCountTests.cs` (and delete the scratch test), then confirm `git diff --stat -- src` prints nothing and `grep -rn TrialFlush tests src` prints nothing. (The harness files are new and untracked, so `git checkout` cannot restore them.)
````

## A3 — Task 3
Reason: the test named for the base `PerformLayout` exercises `Window.ArrangeClientArea`, and no test shows the base-`PerformLayout` clearing point removing a recorded host.
Cost if wrong: one more small test.
### Old
````text
- `::A_pass_on_the_base_PerformLayout_absorbs_it` (unit): given a recorded never-shown `Window` and `ArrangeForHostTest(960, 640)` run again, asserts `PendingCount == 0` and the flush runs no pass (`PassCounter.Take()` after the flush reports 0).
````
### New
````text
- `::A_window_arrange_absorbs_it` (unit): given a recorded never-shown `Window` and `ArrangeForHostTest(960, 640)` run again (the `Window.ArrangeClientArea` clearing point), asserts `PendingCount == 0` and the flush runs no pass (`PassCounter.Take()` after the flush reports 0).
- `::A_pass_on_the_base_PerformLayout_absorbs_it` (unit): given a `BaseLayoutHost` recorded through `Request` on a direct child, then a direct `host.PerformLayout()` (the base `ContainerControl.PerformLayout` clearing point), asserts `IsPending(host)` is false, `PendingCount == 0`, and `scope.Flush()` then lays out nothing (`CountersForTest.Flushed` unchanged).
````

## A4 — Task 6
Reason: `GraphMinimap`'s constructor sets its size through the public setters (`GraphMinimap.cs:25-26`), so after Drop the minimap stays explicitly sized and the test's "explicit false" assertion contradicts correct code.
Cost if wrong: if the minimap does turn out unsized, its assertion fails and the ledger shows it, with no damage to the code.
### Old
````text
- `::NodeGraph_chrome_is_placed_without_being_marked_explicit` (integration): given a `NodeGraph` under a never-shown `Window` arranged at 960x640 with a minimap, zoom controls, one selected node with a toolbar, one selected edge with a toolbar and a node label editor open, asserts the minimap, the overlay layer, each zoom toolbar button, both toolbars and the label editor report `HasExplicitWidth` and `HasExplicitHeight` false, and their bounds equal the literals measured at the base before the edit (minimap size, overlay size 960x640 less the graph's insets, toolbar measured sizes, label editor rectangle); fails today because every one of these sites uses the public setter.
````
### New
````text
- `::NodeGraph_chrome_is_placed_without_being_marked_explicit` (integration): given a `NodeGraph` under a never-shown `Window` arranged at 960x640 with a minimap, zoom controls, one selected node with a toolbar, one selected edge with a toolbar and a node label editor open, asserts the overlay layer, each zoom toolbar button, both toolbars and the label editor report `HasExplicitWidth` and `HasExplicitHeight` false. The minimap is the exception: its constructor sets its size (`GraphMinimap.cs:25-26`), and Drop no longer overwrites that, so the test asserts it reports both flags true. Any other target the implementer finds sized explicitly at construction is asserted the same way as the minimap and named in the ledger. Every target's bounds must equal the literals measured at the base before the edit (minimap size, overlay size 960x640 less the graph's insets, toolbar measured sizes, label editor rectangle). The test fails today because every one of these sites except the minimap uses the public setter and is marked explicit.
````

## A5 — Header
Reason: `ContainerControl.Insert` already marks each subtree as visual nodes under a parent that has an `OwnerWindow`. K4 leaves open when the hosts get that window, so fix it in the constructor and add a harness check, rather than a per-test `AttachSubtree()` call.
Cost if wrong: a test whose subtree skips `Insert` fails at its harness check, and the fix is one `PropagateVisualMode(host)` call.
### Old
````text
- **K4 — Pass-count harness.** `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPassCountTests.cs` holds the base counts as literals, measured in Task 1 at a tree whose `src` equals `102fb5a53`'s. `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutTestHosts.cs` holds `CountingHost` (a non-visual `Panel` whose `PerformLayout` override arranges its `Layout` against `ClientBounds`, counts calls in `LayoutCount`, and does not call base; `OwnerWindow` is set to a never-shown `Window`), `BaseLayoutHost` (a non-visual `Panel` that keeps the base `PerformLayout`, with `OwnerWindow` set the same way) and `PassCounter` (subscribes `Window.FrameTimed`; `int Take()` calls `TimeFrameForTest(false)` and returns that frame's `FrameTimings.LayoutPasses`).
````
### New
````text
- **K4 — Pass-count harness.** `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPassCountTests.cs` holds the base counts as literals, measured in Task 1 at a tree whose `src` equals `102fb5a53`'s. `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutTestHosts.cs` holds `CountingHost` (a non-visual `Panel` whose `PerformLayout` override arranges its `Layout` against `ClientBounds`, counts calls in `LayoutCount`, and does not call base; `OwnerWindow` is set to a never-shown `Window`), `BaseLayoutHost` (a non-visual `Panel` that keeps the base `PerformLayout`, with `OwnerWindow` set the same way) and `PassCounter` (subscribes `Window.FrameTimed`; `int Take()` calls `TimeFrameForTest(false)` and returns that frame's `FrameTimings.LayoutPasses`). Both hosts set `OwnerWindow` in their constructor, before anything can be added, and no test sets or clears it. With an owner window on the parent, `ContainerControl.Insert` marks each added child as a visual node and runs `PropagateVisualMode` over a container child's subtree, whether that subtree was built before the `Add` or grows after it. The host itself stays non-visual, so the walk in `RequestHostLayout` (and in K1's `Request`) climbs through a nested `StackPanel` or Draml `Stack` and stops at the host. If the window were set after the children, a nested container would stay non-visual, the walk would stop at it, and the request would be dropped as `DroppedNoHost`. Every test that puts a container between the host and the control it assigns (A1, A5, A11) asserts `IsVisualNode` on that control before its first assignment, as a harness check. If that check fails, the test calls `ContainerControl.PropagateVisualMode(host)` once after building, and the ledger names the build path that skipped `Insert`.
````
