# Layout Margin and Padding Contract Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every Win32UI layout honours child margins with one rule, and every control that paints inside its content box and sizes from its content measures its own padding and border.

**Architecture:** A shared internal `MarginMath` helper carries the margin rule; `DockLayout`, `GridLayout`, `CanvasLayout` and the no-layout `ArrangeFill` path adopt it. A protected `Control.InflateByBoxInsets` carries the padding rule, reading the same resting border the renderer insets by; seven controls and two effect wrappers adopt it. A demo page, a before/after capture diff of the whole Win32UI Demo and the Showcase, and darkfoto's suites judge the result.

**Tech Stack:** .NET 10, C#, Darkraise.Win32UI (retained visual nodes, Direct2D), xUnit v3 on the Microsoft Testing Platform, Python 3 with Pillow for the scratch capture diff.

**Spec:** docs/superpowers/specs/2026-10-17-layout-margin-padding-contract-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repository's CLAUDE.md runs plans subagent-driven (`/next-phase`); two tasks are heavy (Assumptions explains the majority-rule warning).

**Plan review:** 2026-10-17 — dr-superpowers:judge-opus — executability 14 / coherence 17 / coverage 17 / assumptions 14 (round 1)

**Parallelism:** sequential — the spec's execution strategy: the layouts land before the control audit fixes, and the capture diff compares one whole state against another.

## Global Constraints

- Target `net10.0-windows` for `Darkraise.Win32UI` and `Darkraise.Imaging.Editor`. `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended` hold in both, so any new analyzer warning fails the build.
- No test creates a window handle. Layout tests call `ILayoutManager.Measure`/`Arrange` directly or arrange a container in visual-node mode (`IsVisualNode = true`, plus `ContainerControl.PropagateVisualMode(root)` for a deep tree).
- A test that reads `ThemeManager.Current` (directly, or through a control's measure or box style) is in `[Collection("ThemeManager")]` and calls `ThemeManager.Initialize()` in its constructor.
- Format every changed C# file with `csharpier format <files>` (the standalone CLI, printWidth 130), never `dotnet csharpier`.
- Run tests through `tools/test.sh` (`--project win32ui`, `--project editor`, `--project all`) with a plain filter text while iterating (the filter is a substring, not a regex). Build through `tools/build.sh`. Both kill leftover test processes and shut the build server down.
- Before any capture or demo rebuild, run `tools/app.sh demo stop`: a running demo locks its output and the stale binary keeps running.
- Process control from Git Bash: `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`, never `taskkill /F`. Kill only processes this task started.
- Comments follow the repository CLAUDE.md: none that explain WHAT, none that name a task, plan, spec or finding; keep every existing comment unless the code it describes is removed or it is now false.
- Negative margins are out of scope: no code special-cases them.
- Change only the files a task lists. Any other defect noticed is appended as one line to `.superpowers/run/layout-findings.txt` (`Task <N>: <file or symbol> — <the defect>`) and named in the task report; it is not fixed. Task 15 turns every line into a register row.
- **Suite gate.** A task that changes framework or editor code ends, before its commit, with a whole-suite run in the background (the Monitor tool waits on it): `tools/test.sh --project win32ui --timeout 1200` for a Win32UI change, `tools/test.sh --project editor --timeout 1800` for an editor change. Every failure must already be in `.superpowers/run/layout-before/tests-failing.txt`; a new failure is fixed in the task when its own change caused it, and reported `BLOCKED` otherwise.
- Commits are local only, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters, imperative). Never push. `docs/superpowers/` is git-ignored: a new file there needs `git add -f`.
- The scratch tree `.superpowers/run/` is git-ignored and never committed.

## Contracts

- **`MarginMath`** (`src/Darkraise.Win32UI/Layout/MarginMath.cs`, Task 2): `internal static class MarginMath` in namespace `Darkraise.Win32UI.Layout`.
  - `public static Size Shrink(Size available, Margin margin)` — each axis minus the margin's total on that axis, floored at 0; an axis at or above `int.MaxValue / 2` (an unbounded hug offer) is returned unchanged.
  - `public static Size Grow(Size size, Margin margin)` — each axis plus the margin's total on that axis, saturating at `int.MaxValue`.
  - `public static Rectangle Deflate(Rectangle slot, Margin margin)` — `X + Left`, `Y + Top`, width and height minus the margin's totals, each floored at 0.
  - `public static int Add(int extent, int inset)` — `extent + inset`, saturating at `int.MaxValue`.
- **`LayoutProbe`** (`tests/Darkraise.Win32UI.Tests/Layout/LayoutProbe.cs`, Task 2): `internal sealed class LayoutProbe(int desiredWidth, int desiredHeight) : Control` in namespace `Darkraise.Win32UI.Tests.Layout`. `MeasureOverride` records its argument in `Size LastAvailable` and returns `(desiredWidth, desiredHeight)`; `ArrangeOverride` records its argument in `Rectangle ArrangedBounds` and does nothing else.
- **`Control.InflateByBoxInsets`** (`src/Darkraise.Win32UI/Controls/Control.cs`, Task 7): `protected Size InflateByBoxInsets(Size content)` returns `content` plus `Padding.Horizontal`/`Padding.Vertical` plus the resting style's `EffectiveBorderThickness`, each edge `MathF.Ceiling`ed, saturating through `MarginMath.Add`. `InflateByBoxInsets(Size.Empty)` is the insets alone. A control with `UsesBoxModel == false` contributes no border (its resting style is `BoxStyle.Default`).
- **`PaddingMeasureTests`** (`tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs`, Task 8): `[Collection("ThemeManager")] public class PaddingMeasureTests` in namespace `Darkraise.Win32UI.Tests.Layout`, with `private static Control Make(string kind)` (a `switch` on the kind name) and the theories `Padding_GrowsTheMeasureByItself(string kind)`, `ABorderOverride_GrowsTheMeasureByItsCeiledEdges(string kind)` and `AnExplicitSize_StillWins(string kind)`, each taking `[InlineData]` kind rows. Tasks 9 and 10 add `Make` cases, `[InlineData]` rows and facts.
- **The capture tree** (Task 1 produces, Task 14 consumes):
  - `.superpowers/run/layout-diff.py`, run as `python .superpowers/run/layout-diff.py <before root> <after root>`. It reads every `<root>/*/manifest.tsv`, keys a row on its columns before the `.png` column (prefixed `showcase` for the `showcase` subfolder, `demo` otherwise), and prints one line per pair that differs: `DIFF`, `SIZE`, `ONLY-BEFORE` or `ONLY-AFTER`, then `ERROR-BEFORE`/`ERROR-AFTER` lines for manifest errors and a final `SUMMARY` line.
  - `.superpowers/run/layout-before/` holds `demo-1` … `demo-N` (Win32UI Demo captures, one folder per page range), `showcase` (Showcase captures), `ranges.txt` (one line per demo folder: `demo-<k> <first index> <last index>`), `tests.log` and `tests-failing.txt` (the suite baseline), and `darkfoto-build.log`, `darkfoto-<suite>.log`, `darkfoto-failing.txt` (darkfoto's baseline).
  - `.superpowers/run/layout-noise/` has the same demo and showcase folders, captured a second time from the same build; `.superpowers/run/layout-noise.txt` is the diff of `layout-before` against `layout-noise`.
  - `.superpowers/run/layout-rulings.md` (Task 14 produces, Task 15 consumes): a table with one row per listed pair — key, ruling (`authored margin or padding now shows`, `noise`, or `regression`), and a one-line reason.
- **The findings file** (every task appends, Task 15 consumes): `.superpowers/run/layout-findings.txt`, one line per out-of-scope defect, `Task <N>: <file or symbol> — <the defect>`. Task 1 creates it empty.
- **The demo page** (Task 1): entry `"Margins & padding"` in `samples/Darkraise.Win32UIDemo/Demos/LayoutPrimitiveDemos.cs`, last in that file's `Entries()`.

## Audit verdicts (spec §4.1)

The audit ran while this plan was written (two read-only passes, 2026-10-17) so that each fixing task carries its exact code. Every one of the 41 files has one verdict.

| File | Verdict | Reason |
|---|---|---|
| `AlertDialog.cs` | Not applicable | A dialog; its body arranges labels from 0,0 |
| `AppBar.cs` | Not applicable | Fixed-height bar with its own `Tokens.SpacingMd` inset (token chrome) |
| `Animate.cs` | Container — fixed (Task 11) | Measures and arranges its child without `Padding` |
| `AvatarGroup.cs` | Not applicable (own row) | `AvatarAt`/`SlotBounds` hit geometry works from 0,0 |
| `CardHead.cs` | Container — OK | `base.MeasureOverride`, Panel's padding-aware path |
| `CascadeLevelRows.cs` | Not applicable (own row) | Row hit-testing from 0; chevron zone from `Width` |
| `CascadeOverlay.cs` | Not applicable | Internal popover content arranged at fixed row offsets (token chrome) |
| `CheckBox.cs` | Fix (Task 9) | Paints in `contentArea`, sizes from indicator and text, whole-control click |
| `CodeDisplay.cs` | Not applicable (own row) | `InnerBox()` and the caret mapping ignore `Padding` |
| `ColorPicker.cs` | Container — OK | `base.MeasureOverride` |
| `ColorPickerParts.cs` | Not applicable (own row) | `ColorSpectrum` pointer area is `(0,0,Width,Height)`; sliders map `x / Width`; `ColorSwatchButton` is a fixed `Diameter` |
| `Divider.cs` | Fix (Task 10) | Hairline centred in `contentArea`; no hit geometry; its 1px axis is content-sized |
| `DockPaneResizeGrip.cs` | Not applicable | Fixed `Thickness` grip |
| `DockPaneTrigger.cs` | Not applicable | Fixed `CollapsedExtent` rail with fixed offsets |
| `FindReplaceBar.cs` | Not applicable | Measures and arranges with its own `SpacingSm` insets (token chrome) |
| `NodeGraph/GraphZoomControls.cs` | Not applicable | Fixed cell grid arranged at `(0,0,Width,Height)` |
| `Icon.cs` | Fix (Task 10) | Glyph centred in `contentArea`; sizes from `IconSize`; no hit geometry |
| `Image.cs` | Fix (Task 10) | Fit applied to `contentArea`; sizes from its source; no hit geometry |
| `ImageView.cs` | Not applicable (own row) | Pan and zoom anchor use `Width`/`Height` |
| `InputGroup.cs` | Not applicable | Constant `Border`/`Pad` insets in measure and arrange (token chrome) |
| `InputOTP.cs` | Fix (Task 10) | Slot row painted centred in `contentArea`; no mouse geometry |
| `Label.cs` | Fix (Task 8) | Paints text in `contentArea`, sizes from text, whole-control click |
| `ListBox.cs` | Not applicable (own row) | `RowContentRect` builds rows from the border and `Width`, ignoring `Padding` |
| `MenuItemsView.cs` | Not applicable (own row) | Paints from `0,0,Width,Height`; `IndexAt` maps from `VerticalPad` |
| `Pagination.cs` | Not applicable (own row) | Paints from `contentArea.X` but hovers `x / stride` from 0 |
| `PickerTriggerStrip.cs` | Not applicable | `UsesBoxModel = false`; fixed size with its own token padding |
| `ProgressBar.cs` | Not applicable | No content; the track is the whole box |
| `RadioButton.cs` | Fix (Task 9) | Paints in `contentArea`, sizes from indicator and text, whole-control click |
| `ScrubField.cs` | Container — OK | Fixed `Cell*4 × FieldHeight`; measures no content |
| `SegmentedControl.cs` | Not applicable (own row) | Paints segments from 0,0; hit is `x / (Width / count)` |
| `SegmentedDateTimeField.cs` | Not applicable (own row) | Paints `BuildRuns(contentArea.X)` but hit-tests `BuildRuns(0)` |
| `NodeGraph/ShapeContent.cs` | Not applicable | Fixed geometry size; the host hit-tests |
| `SidebarCollapseButton.cs` | Container — OK | Fixed `Cell` square |
| `Slider.cs` | Not applicable (own row) | `UpdateValueFromPoint` maps `ThumbInset..Width-ThumbInset`, ignoring the inset |
| `SpacerControl.cs` | Not applicable | Spacer |
| `StatusBarItem.cs` | Not applicable | Its measure adds its own `SpacingSm * 2` (token padding) |
| `TagChip.cs` | Not applicable | Own token padding, fixed `CellSm` height; `XZoneHit` from `Width` |
| `Textarea.cs` | Not applicable (own row) | `CharIndexFromPoint`/`RepositionEditInWindow` use `(0,0,Width,Height)` |
| `ToggleSwitch.cs` | Not applicable (own row) | `InSwitchArea(x)` is `0 <= x < TrackWidth` |
| `ToolBarSpacer.cs` | Not applicable | Spacer |
| `Transition.cs` | Container — fixed (Task 11) | Measures and arranges its child without `Padding` |

"Token chrome" containers are the spec §4 size-ramp exclusion applied to containers: their insets are token-derived chrome, and a consumer `Padding` has no meaning there. No Fix control's border width varies with state, so no state setter gains a `RequestHostLayout()` call.

## Assumptions (evidence)

- Layout code is as quoted in each task: read 2026-10-17 at `src/Darkraise.Win32UI/Layout/DockLayout.cs:58-169`, `GridLayout.cs:32-210`, `CanvasLayout.cs:26-99`, `UniformGridLayout.cs:113-141`, `Controls/ContainerControl.cs:427-432`, `Controls/Control.cs:755-777`.
- The renderer insets every visual node by `CurrentBoxStyle.EffectiveBorderThickness`, per edge `MathF.Ceiling`, plus `Padding` (`Graphics/VisualTreeRenderer.cs:733-743`, reached from `RenderBoxModel` for every node, `:45-60`); a control with `UsesBoxModel == false` keeps `BoxStyle.Default` (`Control.cs:755`, `:770`), which has no border (`BoxStyle.cs:86`).
- Reading the resting style during measure adds no new theme dependency: Label, Icon and Divider compute `BoxStyle.Default` (`Label.cs:143`, `Icon.cs:92`, `Divider.cs:28`), Image a token-free `ClipContent` style (`Image.cs:231-232`), CheckBox and RadioButton read tokens that their measure already reads through `SizeMetrics()` (`CheckBox.cs:87-90`), and InputOTP has no box model. `ApplyBorderOverrides` reads `Tokens.Border` only when a consumer sets `BorderThickness` (`Control.cs:880-882`).
- `ArrangeFill` has five more callers than the spec names (`Border.cs:132`, `Card.cs:457,466`, `Carousel.cs:321`, `Drawer.cs:722`, `ModalDialog.cs:849`). `Border`'s measure already adds the child's margin (`Border.cs:96-97`), Card's no-layout measure falls back to the margin-aware base, and Carousel, Drawer and ModalDialog fill slots imposed by their parent, so bringing `ArrangeFill` under the rule makes all of them agree. The capture diff judges the visible result.
- Spec §5 places the demo sections in `LayoutPrimitiveDemos.cs`. The capture harness grabs only the window's client area (`samples/Darkraise.Win32UIDemo/CaptureHarness.cs:261-272`), so a section appended to a long page would fall below the fold and the diff would not see it. The plan adds one new page, `"Margins & padding"`, in that same file; it is added before the baseline, so both captures carry it and page indices agree between them.
- Spec §5 judges the Showcase by "one manual run". The Showcase has its own capture harness (`samples/Darkraise.Win32UIShowcase/ShowcaseCaptureHarness.cs:32-41`, `DRUI_CAPTURE_DIR`), so the plan captures it before and after and diffs it with the demo; that is a stricter form of the same check.
- Spec §5 puts each Fix control's tests "alongside its existing tests". The plan uses one table (`PaddingMeasureTests`), one row per control, per the writing-plans rule that a variant of a test is a row; only Image's rows go into `ImageControlTests.cs`, which owns the PNG source helper.
- `CanvasLayout`'s measured extent: the spec says Right/Bottom-anchored children "do not contribute, as today", but today every visible child contributes `(Left ?? 0) + width` (`CanvasLayout.cs:37-41`). The plan keeps today's formula exactly and adds the margin; nothing about which children contribute changes.
- `CheckBox` and `RadioButton` add their own `Margin` into their measured size (`CheckBox.cs:467,469`, `RadioButton.cs:304,306`) while every layout also reserves it, so a margined one is counted twice. Task 9 drops the self-margin as part of the margin rule. No code in this repository, the modder's references or darkfoto sets a margin on either (`rg`, 2026-10-17).
- No object initializer in this repository's `src` and `samples`, darkfoto's `src` or the modder's `src` sets `Padding` on an `Icon`, `Divider`, `Image` or `InputOTP` (`rg -U "new (Icon|Divider|Image|InputOTP)\b\s*(\(\))?\s*\{[^}]*?Padding"`, 2026-10-17, no match), so Task 10 changes nothing that renders today.
- An existing test pins the file list's geometry: `FileBrowserViewTests` derives `ListOriginY = 46` and `NewFolderRowRect = (2, 36, 486, 32)` from a list that "fills" its host (`tests/Darkraise.Win32UI.Tests/FileBrowserViewTests.cs:684-692`). Once `ArrangeFill` applies the list's `Margin(0, 4, 12, 4)` the list sits at `(170, 50, 478, 426)`, so Task 6 updates the constants with its own change.
- `InputOTP` has never honoured an explicit `Width`/`Height` (`InputOTP.cs:228`); that stays as it is and InputOTP has no explicit-size row.
- darkfoto's `CLAUDE.md` names no build entry point. Its latest release notes build with `dotnet build darkfoto.sln -c Release` (`../darkfoto/docs/v0.36-deferred-findings.md:22`), and its test projects are Microsoft Testing Platform executables under `tests/<Suite>/bin/Release/net10.0-windows/` (`../darkfoto/global.json`; `Darkfoto.App.Tests`, `Darkfoto.Engine.Native.Tests`, `Darkfoto.Verification.Tests`). darkfoto is on branch `feat/editor-features`, clean, 2026-10-17.
- Python 3.14.6 with Pillow 12.3.0 is installed (`python -c "import PIL"`, 2026-10-17).
- `tools/capture.sh` bounds one harness run at 300 seconds (`tools/capture.sh`, `timeout 300`), and `--all` covers about seventy pages plus every state of the pages with states. unverified that a range of 25 pages fits — Task 1 verifies it and splits any range that does not.
- The theme-literal analyzer (DRUI020) scans only `Controls/` and `Builder/` in `Darkraise.Win32UI` (`src/Darkraise.Win32UI.Generators/ThemeLiteralAnalyzer.cs:62-99`). The only new `Margin` literal in framework code is in `Dialogs/FileBrowserView.cs`, outside its scope.
- The Codex lane is off on this machine (`codex-gate usable=false reason=plugin-not-enabled lane=false`, 2026-10-17), so no task carries an `**Executor:**` line.
- The Execution line names `subagent` although only Tasks 6 and 7 are heavy: the repository's CLAUDE.md is the owner's standing rule that plans run subagent-driven. `plan-lint`'s majority-rule warning is expected.
- The editor suite's `FrameAnalysisTests.BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget` fails on master (about 4 ms against a 2 ms budget, `.superpowers/handoff/latest.md`); Task 1's suite baseline records it with any other pre-existing failure.

## Task index

1. Demo page and baselines
2. MarginMath and the layout probe
3. DockLayout honours child margins
4. GridLayout honours child margins
5. CanvasLayout honours child margins
6. ArrangeFill and UniformGrid share the margin rule
7. Control.InflateByBoxInsets
8. Label measures its padding and border
9. CheckBox and RadioButton measure their padding, not their margin
10. Icon, Divider, InputOTP and Image measure their padding
11. Animate and Transition pass their padding to their child
12. Dialog workarounds
13. Rail flyout row uses plain margins
14. After captures, diff rulings and the full suite
15. Consumers, changelog and register

---

### Task 1: Demo page and baselines

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Demos/LayoutPrimitiveDemos.cs:13-55` (the `Entries()` method) and the end of the class
- Create (scratch, not committed): `.superpowers/run/layout-diff.py`

**Interfaces:**
- Consumes: none
- Produces: the demo page and the capture tree (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

This task runs before any framework change. Every capture and baseline it takes is the "before" state the rest of the plan is judged against.

- [ ] **Step 1: Add the demo entry**

In `LayoutPrimitiveDemos.Entries()`, after the `"Label"` entry (the last `yield return`), add:

```csharp
        yield return new Entry(
            "Margins & padding",
            IconKind.SquareDashed,
            () =>
                Page(
                    "Margins & padding",
                    "Child margins in every layout, and a content-sized control's own padding and border in its measure.",
                    BuildMarginsAndPadding()
                )
        );
```

- [ ] **Step 2: Add the page builders**

Add these methods at the end of the `LayoutPrimitiveDemos` class (before its closing brace):

```csharp
    private static Control BuildMarginsAndPadding()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "DockPanel — docked and fill children with margins",
                """
                var dp = new DockPanel { Width = 520, Height = 180, Surface = SurfaceLevel.Surface1, ShowBorder = true };
                top.Margin = new Margin(8);             dp.Add(top);  dp.SetDock(top, DockPosition.Top);
                left.Margin = new Margin(8, 0, 8, 8);   dp.Add(left); dp.SetDock(left, DockPosition.Left);
                fill.Margin = new Margin(0, 0, 8, 8);   dp.Add(fill); // the last child fills
                """,
                BuildMarginDock()
            )
        );
        stack.Add(
            Section(
                "GridPanel — cell children with margins",
                """
                var g = new GridPanel { Width = 520, Height = 110, Surface = SurfaceLevel.Surface1, ShowBorder = true };
                g.AddColumn(GridDefinition.Star()); g.AddColumn(GridDefinition.Star()); g.AddRow(GridDefinition.Star());
                a.Margin = new Margin(8);      g.Add(a); g.SetCell(a, 0, 0);
                b.Margin = new Margin(16, 8);  g.Add(b); g.SetCell(b, 0, 1);
                """,
                BuildMarginGrid()
            )
        );
        stack.Add(
            Section(
                "CanvasLayout — anchored children with margins",
                """
                var canvas = new CanvasLayout();
                var host = new Panel { Width = 520, Height = 130, Layout = canvas };
                pinned.Margin = new Margin(12); host.Add(pinned); canvas.SetPosition(pinned, left: 0, top: 0);
                corner.Margin = new Margin(12); host.Add(corner); canvas.SetPosition(corner, right: 0, bottom: 0);
                """,
                BuildMarginCanvas()
            )
        );
        stack.Add(
            Section(
                "Panel without a layout — the filling child's margin",
                """
                var host = new Panel { Width = 520, Height = 76, Surface = SurfaceLevel.Surface1, ShowBorder = true };
                filled.Margin = new Margin(12);
                host.Add(filled); // no Layout: the child fills the host, inside its margin
                """,
                BuildMarginFill()
            )
        );
        stack.Add(
            Section(
                "Label — padding and border",
                """
                new Label { Text = "Padding 12, 6", Padding = new Padding(12, 6), BorderThickness = new BorderThickness(1) }
                new Label { Text = "Padding 4, semibold", Padding = new Padding(4), FontWeight = 600, BorderThickness = new BorderThickness(1) }
                new Label { Text = "...", Wrap = true, Width = 200, Padding = new Padding(12), BorderThickness = new BorderThickness(1) }
                """,
                BuildPaddedLabels()
            )
        );

        return stack;
    }

    private static Control BuildMarginDock()
    {
        var dp = new LPC.DockPanel
        {
            Width = 520,
            Height = 180,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
        };
        var top = RegionPanel("Top — Margin 8", SurfaceLevel.Surface3);
        top.Height = 48;
        top.Margin = new Margin(8);
        var left = RegionPanel("Left — Margin 8, 0, 8, 8", SurfaceLevel.Surface2, 170);
        left.Margin = new Margin(8, 0, 8, 8);
        var fill = RegionPanel("Fill — Margin 0, 0, 8, 8", SurfaceLevel.Surface2);
        fill.Margin = new Margin(0, 0, 8, 8);

        dp.Add(top);
        dp.SetDock(top, DockPosition.Top);
        dp.Add(left);
        dp.SetDock(left, DockPosition.Left);
        dp.Add(fill);
        return dp;
    }

    private static Control BuildMarginGrid()
    {
        var g = new LPC.GridPanel
        {
            Width = 520,
            Height = 110,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
        };
        g.AddColumn(GridDefinition.Star());
        g.AddColumn(GridDefinition.Star());
        g.AddRow(GridDefinition.Star());
        var a = RegionPanel("Margin 8", SurfaceLevel.Surface2);
        a.Margin = new Margin(8);
        var b = RegionPanel("Margin 16, 8", SurfaceLevel.Surface3);
        b.Margin = new Margin(16, 8);

        g.Add(a);
        g.SetCell(a, 0, 0);
        g.Add(b);
        g.SetCell(b, 0, 1);
        return g;
    }

    private static Control BuildMarginCanvas()
    {
        var canvas = new CanvasLayout();
        var host = new Panel
        {
            Width = 520,
            Height = 130,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Layout = canvas,
        };
        var pinned = RegionPanel("Left 0, Top 0 — Margin 12", SurfaceLevel.Surface2, 230);
        pinned.Margin = new Margin(12);
        var corner = RegionPanel("Right 0, Bottom 0 — Margin 12", SurfaceLevel.Surface3, 250);
        corner.Margin = new Margin(12);

        host.Add(pinned);
        canvas.SetPosition(pinned, left: 0, top: 0);
        host.Add(corner);
        canvas.SetPosition(corner, right: 0, bottom: 0);
        return host;
    }

    private static Control BuildMarginFill()
    {
        var host = new Panel
        {
            Width = 520,
            Height = 76,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
        };
        var filled = RegionPanel("Fills its host — Margin 12", SurfaceLevel.Surface2);
        filled.Margin = new Margin(12);
        host.Add(filled);
        return host;
    }

    private static Control BuildPaddedLabels()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        row.Add(
            new Label
            {
                Text = "Padding 12, 6",
                Padding = new Padding(12, 6),
                BorderThickness = new BorderThickness(1),
            }
        );
        row.Add(
            new Label
            {
                Text = "Padding 4, semibold",
                Padding = new Padding(4),
                FontWeight = 600,
                BorderThickness = new BorderThickness(1),
            }
        );
        row.Add(
            new Label
            {
                Text = "A wrapped label keeps every line inside its padding.",
                Wrap = true,
                Width = 200,
                Padding = new Padding(12),
                BorderThickness = new BorderThickness(1),
            }
        );
        return row;
    }
```

The file already has `using Darkraise.Win32UI.Graphics;` (for `BorderThickness`) and `using Darkraise.Win32UI.Layout;` (for `Margin`, `Padding`, `DockPosition`, `GridDefinition`, `CanvasLayout`, `StackAlign`).

- [ ] **Step 3: Build and look at the page**

Run: `csharpier format samples/Darkraise.Win32UIDemo/Demos/LayoutPrimitiveDemos.cs`, then `tools/app.sh demo stop`, then `tools/capture.sh --mode dark,light --size 1800x1300 "Margins & padding"`.
Expected: two PNG paths printed. Open both with the Read tool. Every section is visible inside the window. Today's state shows: the docked, gridded, canvas and filling children sit flush against their host's edges and each other (margins ignored), and the bordered labels clip their text (padding not measured). Describe what you saw in the report.

- [ ] **Step 4: Commit the page**

```bash
git add samples/Darkraise.Win32UIDemo/Demos/LayoutPrimitiveDemos.cs
git commit -m "feat(demo): add a margins and padding page"
```

- [ ] **Step 5: Write the diff script**

Create `.superpowers/run/layout-diff.py` (scratch, never committed):

```python
import sys
from pathlib import Path

from PIL import Image, ImageChops


def load(root):
    entries, errors = {}, []
    for manifest in sorted(Path(root).glob("*/manifest.tsv")):
        group = "showcase" if manifest.parent.name == "showcase" else "demo"
        for line in manifest.read_text(encoding="utf-8").splitlines():
            cols = line.split("\t")
            png = next((i for i, c in enumerate(cols) if c.endswith(".png")), None)
            if png is None:
                errors.append(f"{manifest.parent.name}\t{line}")
            else:
                entries[(group, *cols[:png])] = manifest.parent / cols[png]
    return entries, errors


def main(before_root, after_root):
    before, before_errors = load(before_root)
    after, after_errors = load(after_root)
    for error in before_errors:
        print(f"ERROR-BEFORE\t{error}")
    for error in after_errors:
        print(f"ERROR-AFTER\t{error}")
    listed = 0
    for key in sorted(before.keys() | after.keys()):
        name = "\t".join(key)
        if key not in after:
            print(f"ONLY-BEFORE\t{name}\t{before[key]}")
        elif key not in before:
            print(f"ONLY-AFTER\t{name}\t{after[key]}")
        else:
            a = Image.open(before[key]).convert("RGB")
            b = Image.open(after[key]).convert("RGB")
            if a.size != b.size:
                print(f"SIZE\t{name}\t{a.size}->{b.size}\t{before[key]}\t{after[key]}")
            elif (box := ImageChops.difference(a, b).getbbox()) is not None:
                print(f"DIFF\t{name}\tbbox={box}\t{before[key]}\t{after[key]}")
            else:
                continue
        listed += 1
    print(f"SUMMARY\tbefore={len(before)}\tafter={len(after)}\tlisted={listed}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
```

- [ ] **Step 6: Capture the demo baseline in page ranges**

The demo is built by Step 3. Run each range as its own command (each harness run is capped at 300 seconds):

```bash
R=.superpowers/run/layout-before
tools/capture.sh --no-build --mode dark --size 1800x1300 --out $R/demo-1 $(seq 0 24)
tools/capture.sh --no-build --mode dark --size 1800x1300 --out $R/demo-2 $(seq 25 49)
tools/capture.sh --no-build --mode dark --size 1800x1300 --out $R/demo-3 $(seq 50 74)
tools/capture.sh --no-build --mode dark --size 1800x1300 --out $R/demo-4 $(seq 75 199)
```

Expected: each prints `captured N page(s)`. Indices past the last page are ignored by the harness, so a last range that starts past the final page prints `no page matched` and exits 1: that is expected, delete its empty folder and leave it out of `ranges.txt`. If a run prints `no manifest written`, it hit the 300-second cap: delete that folder and capture the same range again as two halves into the next free `demo-<k>` folders. Then write `$R/ranges.txt`, one line per folder actually used, as `demo-<k> <first index> <last index>`. Report every `capture errors:` line the script printed.

- [ ] **Step 7: Capture the Showcase baseline**

```bash
R=.superpowers/run/layout-before
: > .superpowers/run/layout-findings.txt
tools/build.sh samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj
PRE=$(pwsh -NoProfile -Command "(Get-Process Darkraise.Win32UIShowcase -ErrorAction SilentlyContinue).Id -join ','")
DRUI_CAPTURE_DIR="$(cygpath -w "$R/showcase")" timeout 300 dotnet run --project samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj --no-build > "$R/showcase-run.log" 2>&1
cat "$R/showcase/manifest.tsv"
pwsh -NoProfile -Command "\$pre = '$PRE' -split ',' | Where-Object { \$_ }; Get-Process Darkraise.Win32UIShowcase -ErrorAction SilentlyContinue | Where-Object { \$pre -notcontains [string]\$_.Id } | Stop-Process -Force"
```

Expected: the manifest lists the launcher and each showcase app, dark and light, with no `ERROR:`. The last line stops only a Showcase process that was not running before this run (one the harness left behind), never one the owner started.

- [ ] **Step 8: Capture the noise run and diff it**

Repeat Steps 6 and 7 with `R=.superpowers/run/layout-noise` and the same ranges as `ranges.txt` (skip the `tools/build.sh` line; the build is current). Then:

Run: `python .superpowers/run/layout-diff.py .superpowers/run/layout-before .superpowers/run/layout-noise > .superpowers/run/layout-noise.txt; tail -1 .superpowers/run/layout-noise.txt`
Expected: a `SUMMARY` line. Every `DIFF` in this file differs between two captures of one build (animation, caret blink, timing): report the count and the pages it names.

- [ ] **Step 9: Record the suite baseline**

Run in the background with the Monitor tool waiting on it: `tools/test.sh --project all --timeout 2400 > .superpowers/run/layout-before/tests.log 2>&1`.
Then write every failing test's fully qualified name, one per line, to `.superpowers/run/layout-before/tests-failing.txt` (empty file when none fail). If the corpus tests fail because the Git LFS corpus is missing, rerun with `--exclude-trait Category=Corpus` and say so in the report. Report the per-suite pass and fail totals.

- [ ] **Step 10: Record darkfoto's baseline**

```bash
R="$PWD/.superpowers/run/layout-before"
cd ../darkfoto
git status --short | head
timeout 1800 dotnet build darkfoto.sln -c Release > "$R/darkfoto-build.log" 2>&1; echo "build exit $?"
for t in Darkfoto.App.Tests Darkfoto.Engine.Native.Tests Darkfoto.Verification.Tests; do
  timeout 1800 "tests/$t/bin/Release/net10.0-windows/$t.exe" > "$R/darkfoto-$t.log" 2>&1; echo "$t exit $?"
done
dotnet build-server shutdown
cd ../darkraise-framework
```

Expected: `git status` prints nothing (darkfoto is clean), the build exits 0, and each suite prints its summary. Write each failing test's name to `$R/darkfoto-failing.txt` (empty when none). If darkfoto's build fails here, stop and report `BLOCKED` with the first errors: the consumer check cannot be made, and darkfoto is not this plan's to fix.

- [ ] **Step 11: Report**

Report: the page description (Step 3), `ranges.txt`, the capture counts, the noise count and its pages, the suite totals and the failing-test lists for both repositories. Nothing else is committed.

### Task 2: MarginMath and the layout probe

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/MarginMath.cs`
- Create: `tests/Darkraise.Win32UI.Tests/Layout/LayoutProbe.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Layout/MarginMathTests.cs`

**Interfaces:**
- Consumes: none
- Produces: `MarginMath` and `LayoutProbe` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the probe and the failing tests**

Create `tests/Darkraise.Win32UI.Tests/Layout/LayoutProbe.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>A fixed-size child that records the space its layout offered it and the rectangle it was arranged into.</summary>
internal sealed class LayoutProbe(int desiredWidth, int desiredHeight) : Control
{
    public Size LastAvailable { get; private set; }

    public Rectangle ArrangedBounds { get; private set; }

    public override Size MeasureOverride(Size available)
    {
        LastAvailable = available;
        return new Size(desiredWidth, desiredHeight);
    }

    public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

    protected override string GetWindowClassName() => "LayoutProbe";
}
```

Create `tests/Darkraise.Win32UI.Tests/Layout/MarginMathTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Layout;

public class MarginMathTests
{
    private static readonly Margin Edges = new(1, 2, 3, 4);

    [Fact]
    public void Shrink_TakesEachAxisMarginOffTheOffer() =>
        Assert.Equal(new Size(96, 44), MarginMath.Shrink(new Size(100, 50), Edges));

    [Fact]
    public void Shrink_ClampsAtZero() => Assert.Equal(new Size(0, 50), MarginMath.Shrink(new Size(100, 50), new Margin(60, 0, 60, 0)));

    [Fact]
    public void Shrink_LeavesAnUnboundedAxisUnbounded() =>
        Assert.Equal(new Size(int.MaxValue, 40), MarginMath.Shrink(new Size(int.MaxValue, 50), new Margin(5)));

    [Fact]
    public void Grow_AddsEachAxisMargin() => Assert.Equal(new Size(14, 26), MarginMath.Grow(new Size(10, 20), Edges));

    [Fact]
    public void Grow_SaturatesInsteadOfWrapping() =>
        Assert.Equal(new Size(int.MaxValue, 10), MarginMath.Grow(new Size(int.MaxValue, 0), new Margin(5)));

    [Fact]
    public void Deflate_MovesTheOriginAndShrinksTheSize() =>
        Assert.Equal(new Rectangle(11, 22, 96, 44), MarginMath.Deflate(new Rectangle(10, 20, 100, 50), Edges));

    [Fact]
    public void Deflate_ClampsAnOversizedMarginToAnEmptyBox() =>
        Assert.Equal(new Rectangle(90, 20, 0, 50), MarginMath.Deflate(new Rectangle(10, 20, 100, 50), new Margin(80, 0, 40, 0)));

    [Fact]
    public void Deflate_ByNothing_IsTheSlot() =>
        Assert.Equal(new Rectangle(10, 20, 100, 50), MarginMath.Deflate(new Rectangle(10, 20, 100, 50), Margin.Zero));

    [Theory]
    [InlineData(10, 5, 15)]
    [InlineData(int.MaxValue - 1, 5, int.MaxValue)]
    public void Add_Saturates(int extent, int inset, int expected) => Assert.Equal(expected, MarginMath.Add(extent, inset));
}
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui MarginMathTests`
Expected: the build fails with CS0103 "The name 'MarginMath' does not exist in the current context".

- [ ] **Step 3: Write MarginMath**

Create `src/Darkraise.Win32UI/Layout/MarginMath.cs`:

```csharp
namespace Darkraise.Win32UI.Layout;

/// <summary>
/// The one margin rule every layout applies: a child is offered the space minus its margin, reserves its size plus its
/// margin, and is arranged into its slot deflated by its margin. Nothing goes below zero, and an unbounded (hug) offer
/// stays unbounded, so a child that tests for one still sees it.
/// </summary>
internal static class MarginMath
{
    public static Size Shrink(Size available, Margin margin) =>
        new(ShrinkAxis(available.Width, margin.Horizontal), ShrinkAxis(available.Height, margin.Vertical));

    public static Size Grow(Size size, Margin margin) => new(Add(size.Width, margin.Horizontal), Add(size.Height, margin.Vertical));

    public static Rectangle Deflate(Rectangle slot, Margin margin) =>
        new(
            slot.X + margin.Left,
            slot.Y + margin.Top,
            Math.Max(slot.Width - margin.Horizontal, 0),
            Math.Max(slot.Height - margin.Vertical, 0)
        );

    public static int Add(int extent, int inset) => (int)Math.Min((long)extent + inset, int.MaxValue);

    private static int ShrinkAxis(int extent, int margin) => extent >= int.MaxValue / 2 ? extent : Math.Max(extent - margin, 0);
}
```

- [ ] **Step 4: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Layout/MarginMath.cs tests/Darkraise.Win32UI.Tests/Layout/LayoutProbe.cs tests/Darkraise.Win32UI.Tests/Layout/MarginMathTests.cs`, then `tools/test.sh --project win32ui MarginMathTests`
Expected: 10 passed, 0 failed.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/MarginMath.cs tests/Darkraise.Win32UI.Tests/Layout/LayoutProbe.cs tests/Darkraise.Win32UI.Tests/Layout/MarginMathTests.cs
git commit -m "feat(win32ui): add the shared margin rule helper"
```

### Task 3: DockLayout honours child margins

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/DockLayout.cs:58-169` (`Measure` and `Arrange`)
- Test: `tests/Darkraise.Win32UI.Tests/Layout/DockLayoutMarginTests.cs`

**Interfaces:**
- Consumes: `MarginMath.Shrink`, `MarginMath.Grow`, `MarginMath.Deflate`, `LayoutProbe` (Contracts)
- Produces: none

**Items:** 36

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/Layout/DockLayoutMarginTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Layout;

public class DockLayoutMarginTests
{
    private static readonly Margin Edges = new(4, 6, 8, 10);
    private static readonly Rectangle Bounds = new(0, 0, 200, 100);

    private static (DockLayout Dock, LayoutProbe Docked, LayoutProbe Fill) Docked(DockPosition position)
    {
        var dock = new DockLayout();
        var docked = new LayoutProbe(50, 20) { Margin = Edges };
        var fill = new LayoutProbe(10, 10);
        dock.SetDockPosition(docked, position);
        dock.SetDockPosition(fill, DockPosition.Fill);
        return (dock, docked, fill);
    }

    [Theory]
    [InlineData(DockPosition.Top, 4, 6, 188, 20, 0, 36, 200, 64)]
    [InlineData(DockPosition.Bottom, 4, 70, 188, 20, 0, 0, 200, 64)]
    [InlineData(DockPosition.Left, 4, 6, 50, 84, 62, 0, 138, 100)]
    [InlineData(DockPosition.Right, 142, 6, 50, 84, 0, 0, 138, 100)]
    public void ADockedChild_SitsInsideItsMargin_AndConsumesItAlongItsEdge(
        DockPosition position,
        int x,
        int y,
        int w,
        int h,
        int fillX,
        int fillY,
        int fillW,
        int fillH
    )
    {
        var (dock, docked, fill) = Docked(position);

        dock.Arrange([docked, fill], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(x, y, w, h), docked.ArrangedBounds);
        Assert.Equal(new Rectangle(fillX, fillY, fillW, fillH), fill.ArrangedBounds);
    }

    [Fact]
    public void AFillChild_IsDeflatedByItsMargin()
    {
        var dock = new DockLayout();
        var fill = new LayoutProbe(10, 10) { Margin = Edges };

        dock.Arrange([fill], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(4, 6, 188, 84), fill.ArrangedBounds);
    }

    [Fact]
    public void Measure_OffersTheSpaceMinusTheMargin_AndReservesTheMargin()
    {
        var (dock, docked, _) = Docked(DockPosition.Top);

        var size = dock.Measure([docked], new Size(200, 100), Padding.Zero);

        Assert.Equal(new Size(188, 84), docked.LastAvailable);
        Assert.Equal(new Size(62, 36), size);
    }

    [Fact]
    public void Measure_StacksAFillBesideAMarginedSideBand()
    {
        var dock = new DockLayout();
        var left = new LayoutProbe(30, 40) { Margin = new Margin(5) };
        var fill = new LayoutProbe(50, 60) { Margin = new Margin(2) };
        dock.SetDockPosition(left, DockPosition.Left);
        dock.SetDockPosition(fill, DockPosition.Fill);

        var size = dock.Measure([left, fill], new Size(400, 300), Padding.Zero);

        Assert.Equal(new Size(356, 296), fill.LastAvailable);
        Assert.Equal(new Size(94, 64), size);
    }

    [Fact]
    public void AMarginLargerThanTheSpace_ClampsTheChildToNothing_NeverNegative()
    {
        var dock = new DockLayout();
        var top = new LayoutProbe(50, 20) { Margin = new Margin(0, 0, 0, 150) };
        var fill = new LayoutProbe(10, 10);
        dock.SetDockPosition(top, DockPosition.Top);
        dock.SetDockPosition(fill, DockPosition.Fill);

        dock.Arrange([top, fill], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(0, 0, 200, 0), top.ArrangedBounds);
        Assert.Equal(new Rectangle(0, 100, 200, 0), fill.ArrangedBounds);
    }

    [Fact]
    public void AHiddenChild_ReservesNothing_MarginIncluded()
    {
        var dock = new DockLayout();
        var hidden = new LayoutProbe(50, 20) { Margin = new Margin(10), Visible = false };
        var fill = new LayoutProbe(30, 30);
        dock.SetDockPosition(hidden, DockPosition.Top);
        dock.SetDockPosition(fill, DockPosition.Fill);

        Assert.Equal(new Size(30, 30), dock.Measure([hidden, fill], new Size(200, 100), Padding.Zero));
        dock.Arrange([hidden, fill], Bounds, Padding.Zero);
        Assert.Equal(Bounds, fill.ArrangedBounds);
    }
}
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui DockLayoutMarginTests`
Expected: every test except `AHiddenChild_ReservesNothing_MarginIncluded` fails (margins ignored; for example the Top row expects `(4, 6, 188, 20)` and gets `(0, 0, 200, 20)`).

- [ ] **Step 3: Apply the margin rule in Measure**

In `DockLayout.Measure`, replace the line

```csharp
            var desired = child.Measure(new Size(Math.Max(remainingW, 0), Math.Max(remainingH, 0)));
```

with

```csharp
            var margin = child.Margin;
            var offered = MarginMath.Shrink(new Size(Math.Max(remainingW, 0), Math.Max(remainingH, 0)), margin);
            var desired = MarginMath.Grow(child.Measure(offered), margin);
```

The `switch` below it is unchanged: every quantity it accumulates is now margin-inclusive.

- [ ] **Step 4: Apply the margin rule in Arrange**

In `DockLayout.Arrange`, replace everything from `var desired = child.Measure(new Size(remaining.Width, remaining.Height));` to the end of the `switch` statement with:

```csharp
            var margin = child.Margin;
            var slot = MarginMath.Deflate(remaining, margin);
            var desired = child.Measure(new Size(slot.Width, slot.Height));
            desired = new Size(Math.Min(desired.Width, slot.Width), Math.Min(desired.Height, slot.Height));
            int usedWidth = Math.Min(desired.Width + margin.Horizontal, remaining.Width);
            int usedHeight = Math.Min(desired.Height + margin.Vertical, remaining.Height);

            switch (dock)
            {
                case DockPosition.Top:
                    child.ArrangeOverride(new Rectangle(slot.X, slot.Y, slot.Width, desired.Height));
                    remaining = new Rectangle(remaining.X, remaining.Y + usedHeight, remaining.Width, remaining.Height - usedHeight);
                    break;

                case DockPosition.Bottom:
                    child.ArrangeOverride(new Rectangle(slot.X, slot.Bottom - desired.Height, slot.Width, desired.Height));
                    remaining = new Rectangle(remaining.X, remaining.Y, remaining.Width, remaining.Height - usedHeight);
                    break;

                case DockPosition.Left:
                    child.ArrangeOverride(new Rectangle(slot.X, slot.Y, desired.Width, slot.Height));
                    remaining = new Rectangle(remaining.X + usedWidth, remaining.Y, remaining.Width - usedWidth, remaining.Height);
                    break;

                case DockPosition.Right:
                    child.ArrangeOverride(new Rectangle(slot.Right - desired.Width, slot.Y, desired.Width, slot.Height));
                    remaining = new Rectangle(remaining.X, remaining.Y, remaining.Width - usedWidth, remaining.Height);
                    break;

                case DockPosition.Fill:
                    child.ArrangeOverride(slot);
                    break;
            }
```

Keep the existing clamp block and its comment above it (`if (remaining.Width <= 0 || remaining.Height <= 0) …`). With a zero margin, `slot` equals the clamped `remaining` and `usedWidth`/`usedHeight` equal the clamped desired size, so every existing arrangement is unchanged.

- [ ] **Step 5: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Layout/DockLayout.cs tests/Darkraise.Win32UI.Tests/Layout/DockLayoutMarginTests.cs`, then `tools/test.sh --project win32ui DockLayout`
Expected: `DockLayoutMarginTests` (9 tests), `DockLayoutTests` and `DockLayoutMeasureTests` all pass, 0 failed. Then run the suite gate (Global Constraints).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/DockLayout.cs tests/Darkraise.Win32UI.Tests/Layout/DockLayoutMarginTests.cs
git commit -m "fix(win32ui): honour child margins in DockLayout"
```

### Task 4: GridLayout honours child margins

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/GridLayout.cs:89` (arrange), `:161` (Auto measure), `:183` (unbounded Star measure)
- Test: `tests/Darkraise.Win32UI.Tests/Layout/GridLayoutMarginTests.cs`

**Interfaces:**
- Consumes: `MarginMath.Shrink`, `MarginMath.Grow`, `MarginMath.Deflate`, `LayoutProbe` (Contracts)
- Produces: none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

Span handling stays as it is: a child is still measured only for its start track, and no span distribution is added.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/Layout/GridLayoutMarginTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Layout;

public class GridLayoutMarginTests
{
    private static GridLayout AutoGrid(int columns)
    {
        var grid = new GridLayout();
        for (int i = 0; i < columns; i++)
            grid.ColumnDefinitions.Add(GridDefinition.Auto);
        grid.RowDefinitions.Add(GridDefinition.Auto);
        return grid;
    }

    [Fact]
    public void AnAutoCell_SizesToTheChildPlusItsMargin()
    {
        var grid = AutoGrid(1);
        var child = new LayoutProbe(40, 30) { Margin = new Margin(5, 6, 7, 8) };
        grid.SetPosition(child, 0, 0);

        var size = grid.Measure([child], new Size(400, 300), Padding.Zero);

        Assert.Equal(new Size(52, 44), size);
        Assert.Equal(new Size(40, 286), child.LastAvailable);
    }

    [Fact]
    public void AnAutoCell_PlacesTheChildInsideItsMargin()
    {
        var grid = AutoGrid(1);
        var child = new LayoutProbe(40, 30) { Margin = new Margin(5, 6, 7, 8) };
        grid.SetPosition(child, 0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 400, 300), Padding.Zero);

        Assert.Equal(new Rectangle(5, 6, 40, 30), child.ArrangedBounds);
    }

    [Fact]
    public void ASpannedChild_SizesItsStartTrack_AndSitsInsideItsMarginAcrossTheSpan()
    {
        var grid = AutoGrid(2);
        var child = new LayoutProbe(30, 10) { Margin = new Margin(10, 0, 10, 0) };
        grid.SetPosition(child, 0, 0, rowSpan: 1, colSpan: 2);

        var size = grid.Measure([child], new Size(400, 300), Padding.Zero);
        Assert.Equal(new Size(50, 10), size);
        Assert.Equal(new Size(30, 300), child.LastAvailable);

        grid.Arrange([child], new Rectangle(0, 0, 400, 300), Padding.Zero);
        Assert.Equal(new Rectangle(10, 0, 30, 10), child.ArrangedBounds);
    }

    [Fact]
    public void APixelCell_DeflatesItsChildByTheMargin()
    {
        var grid = new GridLayout();
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(100));
        grid.RowDefinitions.Add(GridDefinition.Pixel(50));
        var child = new LayoutProbe(10, 10) { Margin = new Margin(4) };
        grid.SetPosition(child, 0, 0);

        grid.Arrange([child], new Rectangle(0, 0, 100, 50), Padding.Zero);

        Assert.Equal(new Rectangle(4, 4, 92, 42), child.ArrangedBounds);
    }

    [Fact]
    public void AnUnboundedStarTrack_SizesToTheChildPlusItsMargin_AndStaysUnbounded()
    {
        var grid = new GridLayout();
        grid.ColumnDefinitions.Add(GridDefinition.Star());
        grid.RowDefinitions.Add(GridDefinition.Pixel(40));
        var child = new LayoutProbe(40, 30) { Margin = new Margin(5) };
        grid.SetPosition(child, 0, 0);

        var size = grid.Measure([child], new Size(int.MaxValue, 300), Padding.Zero);

        Assert.Equal(new Size(50, 40), size);
        Assert.Equal(new Size(int.MaxValue, 290), child.LastAvailable);
    }
}
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui GridLayoutMarginTests`
Expected: all 5 fail (for example the Auto cell measures `(40, 30)` instead of `(52, 44)`).

- [ ] **Step 3: Apply the margin rule to the Auto measure**

In `GridLayout.CalculateSizes`, `case GridSizeMode.Auto:`, replace

```csharp
                            var desired = child.Measure(constraint);
```

with

```csharp
                            var margin = child.Margin;
                            var desired = MarginMath.Grow(child.Measure(MarginMath.Shrink(constraint, margin)), margin);
```

- [ ] **Step 4: Apply the margin rule to the unbounded Star measure**

In `case GridSizeMode.Star:`, inside `if (unbounded)`, replace

```csharp
                                var desired = child.Measure(constraint);
```

with

```csharp
                                var margin = child.Margin;
                                var desired = MarginMath.Grow(child.Measure(MarginMath.Shrink(constraint, margin)), margin);
```

- [ ] **Step 5: Deflate the cell in Arrange**

In `GridLayout.Arrange`, replace

```csharp
            child.ArrangeOverride(new Rectangle(x, y, w, h));
```

with

```csharp
            child.ArrangeOverride(MarginMath.Deflate(new Rectangle(x, y, w, h), child.Margin));
```

- [ ] **Step 6: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Layout/GridLayout.cs tests/Darkraise.Win32UI.Tests/Layout/GridLayoutMarginTests.cs`, then `tools/test.sh --project win32ui GridLayout`
Expected: `GridLayoutMarginTests` (5) and `GridLayoutTests` all pass, 0 failed. Then run the suite gate (Global Constraints).

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/GridLayout.cs tests/Darkraise.Win32UI.Tests/Layout/GridLayoutMarginTests.cs
git commit -m "fix(win32ui): honour child margins in GridLayout"
```

### Task 5: CanvasLayout honours child margins

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/CanvasLayout.cs:26-99` (`Measure` and `Arrange`)
- Test: `tests/Darkraise.Win32UI.Tests/Layout/CanvasLayoutMarginTests.cs`

**Interfaces:**
- Consumes: `MarginMath.Shrink`, `MarginMath.Grow`, `LayoutProbe` (Contracts)
- Produces: none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/Layout/CanvasLayoutMarginTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Layout;

public class CanvasLayoutMarginTests
{
    private static readonly Margin Edges = new(1, 2, 3, 4);
    private static readonly Rectangle Bounds = new(0, 0, 200, 100);

    private static (CanvasLayout Canvas, LayoutProbe Child) Placed(float? left = null, float? top = null, float? right = null, float? bottom = null)
    {
        var canvas = new CanvasLayout();
        var child = new LayoutProbe(30, 40) { Margin = Edges };
        canvas.SetPosition(child, left, top, right, bottom);
        return (canvas, child);
    }

    [Fact]
    public void ALeftTopAnchor_LandsAtTheAnchorPlusTheLeadingMargin()
    {
        var (canvas, child) = Placed(left: 10, top: 20);

        canvas.Arrange([child], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(11, 22, 30, 40), child.ArrangedBounds);
        Assert.Equal(new Size(196, 94), child.LastAvailable);
    }

    [Fact]
    public void ARightBottomAnchor_MovesInwardByTheTrailingMargin()
    {
        var (canvas, child) = Placed(right: 10, bottom: 20);

        canvas.Arrange([child], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(157, 36, 30, 40), child.ArrangedBounds);
    }

    [Fact]
    public void AHorizontalStretch_IsDeflatedByTheMargin()
    {
        var (canvas, child) = Placed(left: 10, top: 0, right: 20);

        canvas.Arrange([child], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(11, 2, 166, 40), child.ArrangedBounds);
    }

    [Fact]
    public void AVerticalStretch_IsDeflatedByTheMargin()
    {
        var (canvas, child) = Placed(top: 5, bottom: 5);

        canvas.Arrange([child], Bounds, Padding.Zero);

        Assert.Equal(new Rectangle(1, 7, 30, 84), child.ArrangedBounds);
    }

    [Fact]
    public void TheMeasuredExtent_IncludesTheMargins()
    {
        var (canvas, child) = Placed(left: 10, top: 20);
        var corner = new LayoutProbe(5, 5);
        canvas.SetPosition(corner, right: 0, bottom: 0);

        var size = canvas.Measure([child, corner], new Size(200, 100), Padding.Zero);

        Assert.Equal(new Size(44, 66), size);
        Assert.Equal(new Size(int.MaxValue, int.MaxValue), child.LastAvailable);
    }
}
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui CanvasLayoutMarginTests`
Expected: all 5 fail (for example the Left/Top child lands at `(10, 20)` instead of `(11, 22)`).

- [ ] **Step 3: Add the margin to the measured extent**

In `CanvasLayout.Measure`, replace

```csharp
            var desired = child.Measure(new Size(int.MaxValue, int.MaxValue));
            var pos = GetPosition(child);
            int left = (int)(pos.Left ?? 0);
            int top = (int)(pos.Top ?? 0);
            extentW = Math.Max(extentW, left + desired.Width);
            extentH = Math.Max(extentH, top + desired.Height);
```

with

```csharp
            var desired = MarginMath.Grow(child.Measure(new Size(int.MaxValue, int.MaxValue)), child.Margin);
            var pos = GetPosition(child);
            int left = (int)(pos.Left ?? 0);
            int top = (int)(pos.Top ?? 0);
            extentW = Math.Max(extentW, left + desired.Width);
            extentH = Math.Max(extentH, top + desired.Height);
```

- [ ] **Step 4: Apply the margin in Arrange**

In `CanvasLayout.Arrange`, replace the loop body from `var desired = child.Measure(new Size(areaW, areaH));` to the end of the vertical `if`/`else` chain with:

```csharp
            var margin = child.Margin;
            var desired = child.Measure(MarginMath.Shrink(new Size(areaW, areaH), margin));
            var pos = GetPosition(child);

            int w = desired.Width;
            int h = desired.Height;
            int x;
            int y;

            if (pos.Left.HasValue && pos.Right.HasValue)
            {
                x = (int)pos.Left.Value + margin.Left;
                w = Math.Max(areaW - (int)pos.Left.Value - (int)pos.Right.Value - margin.Horizontal, 0);
            }
            else if (pos.Right.HasValue)
            {
                x = areaW - (int)pos.Right.Value - margin.Right - w;
            }
            else
            {
                x = (int)(pos.Left ?? 0) + margin.Left;
            }

            if (pos.Top.HasValue && pos.Bottom.HasValue)
            {
                y = (int)pos.Top.Value + margin.Top;
                h = Math.Max(areaH - (int)pos.Top.Value - (int)pos.Bottom.Value - margin.Vertical, 0);
            }
            else if (pos.Bottom.HasValue)
            {
                y = areaH - (int)pos.Bottom.Value - margin.Bottom - h;
            }
            else
            {
                y = (int)(pos.Top ?? 0) + margin.Top;
            }
```

The final `child.ArrangeOverride(new Rectangle(areaX + x, areaY + y, w, h));` stays.

- [ ] **Step 5: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Layout/CanvasLayout.cs tests/Darkraise.Win32UI.Tests/Layout/CanvasLayoutMarginTests.cs`, then `tools/test.sh --project win32ui Canvas`
Expected: `CanvasLayoutMarginTests` (5) pass and no other test matching `Canvas` fails. Then run the suite gate (Global Constraints).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Layout/CanvasLayout.cs tests/Darkraise.Win32UI.Tests/Layout/CanvasLayoutMarginTests.cs
git commit -m "fix(win32ui): honour child margins in CanvasLayout"
```

### Task 6: ArrangeFill and UniformGrid share the margin rule

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.cs:421-432` (`ArrangeFill` and its doc comment)
- Modify: `src/Darkraise.Win32UI/Layout/UniformGridLayout.cs:132-138`
- Test: `tests/Darkraise.Win32UI.Tests/Layout/SlotMarginTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/FileBrowserViewTests.cs:684-692` (constants pinned to the old geometry)

**Interfaces:**
- Consumes: `MarginMath.Deflate`, `LayoutProbe` (Contracts)
- Produces: none

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

`ArrangeFill` serves the no-layout paths of `ContainerControl` and `Panel`, and `Border`, `Card`, `Carousel`, `Drawer` and `ModalDialog` (Assumptions). Their measures already reserve the margin, or their slot is imposed.

- [ ] **Step 1: Write the tests**

Create `tests/Darkraise.Win32UI.Tests/Layout/SlotMarginTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>A child that fills a slot it did not choose (a container with no layout, a border, a uniform grid cell) sits inside its margin.</summary>
[Collection("ThemeManager")]
public class SlotMarginTests
{
    public SlotMarginTests() => ThemeManager.Initialize();

    private static readonly Margin Edges = new(4, 6, 8, 10);

    [Fact]
    public void AContainerWithoutALayout_DeflatesItsChildByTheMargin()
    {
        var child = new LayoutProbe(30, 20) { Margin = Edges };
        var host = new ContainerControl { IsVisualNode = true };
        host.Add(child);

        host.ArrangeOverride(new Rectangle(0, 0, 200, 100));

        Assert.Equal(new Rectangle(4, 6, 188, 84), child.ArrangedBounds);
    }

    [Fact]
    public void APanelWithoutALayout_DeflatesItsChildInsideItsPadding()
    {
        var child = new LayoutProbe(30, 20) { Margin = Edges };
        var panel = new Panel { IsVisualNode = true, Padding = new Padding(5) };
        panel.Add(child);

        panel.ArrangeOverride(new Rectangle(0, 0, 200, 100));

        Assert.Equal(new Rectangle(9, 11, 178, 74), child.ArrangedBounds);
    }

    [Fact]
    public void AnExplicitlySizedChild_KeepsItsWidth_AtTheDeflatedCorner()
    {
        var child = new LayoutProbe(30, 20) { Width = 50, Margin = Edges };
        var host = new ContainerControl { IsVisualNode = true };
        host.Add(child);

        host.ArrangeOverride(new Rectangle(0, 0, 200, 100));

        Assert.Equal(new Rectangle(4, 6, 50, 84), child.ArrangedBounds);
    }

    [Fact]
    public void ABorder_ArrangesTheMarginItMeasured()
    {
        var child = new LayoutProbe(20, 20) { Margin = new Margin(5) };
        var border = new Border { Child = child, IsVisualNode = true };

        var size = border.Measure(new Size(400, 400));
        border.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        Assert.Equal(new Rectangle(6, 6, 20, 20), child.ArrangedBounds);
    }

    [Fact]
    public void AUniformGridCell_DeflatesItsChildByTheMargin()
    {
        var grid = new UniformGridLayout { Rows = 1, Columns = 2 };
        var margined = new LayoutProbe(10, 10) { Margin = new Margin(3, 4, 5, 6) };
        var plain = new LayoutProbe(10, 10);

        grid.Arrange([margined, plain], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(new Rectangle(3, 4, 92, 90), margined.ArrangedBounds);
        Assert.Equal(new Rectangle(100, 0, 100, 100), plain.ArrangedBounds);
    }
}
```

- [ ] **Step 2: Run the tests**

Run: `tools/test.sh --project win32ui SlotMarginTests`
Expected: `AContainerWithoutALayout…`, `APanelWithoutALayout…`, `AnExplicitlySizedChild…` and `ABorder…` fail (the margin is ignored, so the Border child lands at `(1, 1, 30, 30)`); `AUniformGridCell…` passes already, guarding the swap below.

- [ ] **Step 3: Bring ArrangeFill under the rule**

In `ContainerControl.cs`, replace `ArrangeFill` and its doc comment with:

```csharp
    /// <summary>
    /// Arrange <paramref name="child"/> to fill <paramref name="slot"/> deflated by the child's
    /// <see cref="Control.Margin"/>, but never stretch an axis the child sized explicitly: a child with an
    /// explicit <see cref="Control.Width"/> or <see cref="Control.Height"/> keeps that size and is pinned to the
    /// deflated slot's top-left. Mirrors CSS — a definite size wins over a stretching parent.
    /// </summary>
    private protected static void ArrangeFill(Control child, Rectangle slot)
    {
        var box = MarginMath.Deflate(slot, child.Margin);
        int w = child.HasExplicitWidth ? child.Width : box.Width;
        int h = child.HasExplicitHeight ? child.Height : box.Height;
        child.ArrangeOverride(new Rectangle(box.X, box.Y, w, h));
    }
```

- [ ] **Step 4: Swap UniformGrid's arrange onto the helper**

In `UniformGridLayout.Arrange`, delete the line `var m = child.Margin;` and replace

```csharp
            child.ArrangeOverride(
                new Rectangle(cellX + m.Left, cellY + m.Top, Math.Max(cellW - m.Horizontal, 0), Math.Max(cellH - m.Vertical, 0))
            );
```

with

```csharp
            child.ArrangeOverride(MarginMath.Deflate(new Rectangle(cellX, cellY, cellW, cellH), child.Margin));
```

`StackLayout`, `FlowLayout` and `ToolBarLayout` keep their own margin arithmetic: none of their margin lines is a one-line equivalent of a `MarginMath` call.

- [ ] **Step 5: Move the file list's pinned geometry with its margin**

`FileBrowserView._list` carries `Margin(0, 4, 12, 4)` inside a no-layout host, so it now sits at `(170, 50, 478, 426)` instead of filling `(170, 46, 490, 434)`. Run `tools/test.sh --project win32ui FileBrowserView` first: expect `NewFolder_EditorOpensOverTheListsOwnRowRect_…` (and any test reading the same constants) to fail on the old values. In `FileBrowserViewTests.cs`, replace

```csharp
    // Absolute geometry of the new-folder row editor in a 900x600 Open-mode view, hand-derived from
    // the tokens and the dock order rather than read back from the value under test. Docking: top bar
    // 46, status bar CellSm 24, nav pane 170, preview pane 240, button row 56, name row 40 — so the
    // list host fills (170, 46, 490, 434) and the list, arranged by a Layout-less Panel, fills it. The
    // placeholder is row 1 (below ".."), and RowContentRect(1) on a borderless, non-overflowing list is
    // x = 2 (fill inset), y = 2 (top pad) + 1 * (Cell 32 + 2 stride), width = 490 - 2 * 2, height = Cell.
    private const int ListOriginX = 170;
    private const int ListOriginY = 46;
    private static readonly Rectangle NewFolderRowRect = new(2, 36, 486, 32);
```

with

```csharp
    // Absolute geometry of the new-folder row editor in a 900x600 Open-mode view, hand-derived from
    // the tokens and the dock order rather than read back from the value under test. Docking: top bar
    // 46, status bar CellSm 24, nav pane 170, preview pane 240, button row 56, name row 40 — so the
    // list host fills (170, 46, 490, 434) and the list, arranged by a Layout-less Panel inside its
    // Margin(0, 4, 12, 4), sits at (170, 50, 478, 426). The placeholder is row 1 (below ".."), and
    // RowContentRect(1) on a borderless, non-overflowing list is x = 2 (fill inset), y = 2 (top pad)
    // + 1 * (Cell 32 + 2 stride), width = 478 - 2 * 2, height = Cell.
    private const int ListOriginX = 170;
    private const int ListOriginY = 50;
    private static readonly Rectangle NewFolderRowRect = new(2, 36, 474, 32);
```

If a FileBrowserView test still fails afterwards, read it: a failure that the list's 4 px top and 12 px right inset explains is fixed the same way (its constant re-derived in its comment); any other failure is reported `BLOCKED`.

- [ ] **Step 6: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Controls/ContainerControl.cs src/Darkraise.Win32UI/Layout/UniformGridLayout.cs tests/Darkraise.Win32UI.Tests/Layout/SlotMarginTests.cs tests/Darkraise.Win32UI.Tests/FileBrowserViewTests.cs`, then `tools/test.sh --project win32ui SlotMarginTests`, then `tools/test.sh --project win32ui UniformGrid`, then `tools/test.sh --project win32ui Border`, then `tools/test.sh --project win32ui FileBrowserView`
Expected: all pass, 0 failed. Then run the suite gate (Global Constraints).

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/ContainerControl.cs src/Darkraise.Win32UI/Layout/UniformGridLayout.cs tests/Darkraise.Win32UI.Tests/Layout/SlotMarginTests.cs tests/Darkraise.Win32UI.Tests/FileBrowserViewTests.cs
git commit -m "fix(win32ui): deflate filled children by their margin"
```

### Task 7: Control.InflateByBoxInsets

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs:765-777` (`CurrentBoxStyle`) and add the helper after `ApplyBorderOverrides` (ends at `:893`)
- Test: `tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs`

**Interfaces:**
- Consumes: `MarginMath.Add` (Contracts)
- Produces: `Control.InflateByBoxInsets` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

The helper must agree with `VisualTreeRenderer.ComputeContentArea` exactly: same border source (the resting style built through `BuildBoxStyle`, so consumer `BorderThickness`/`BorderColor` overrides count), same per-edge `MathF.Ceiling`. It must never call `ComputeBoxStyle()` itself (that skips the overrides and allocates on every measure) and never read the live transition value.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BoxInsetsTests
{
    public BoxInsetsTests() => ThemeManager.Initialize();

    private sealed class Probe : Control
    {
        private readonly BoxStyle _style;

        public Probe(BoxStyle style, bool boxModel = true)
        {
            _style = style;
            UsesBoxModel = boxModel;
        }

        public int StyleBuilds { get; private set; }

        public Rectangle PaintedContent { get; private set; }

        public Size Inflate(Size content) => InflateByBoxInsets(content);

        protected override BoxStyle ComputeBoxStyle()
        {
            StyleBuilds++;
            return _style;
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => PaintedContent = contentArea;

        protected override string GetWindowClassName() => "BoxInsetsProbe";
    }

    private static readonly Size Content = new(10, 20);

    [Fact]
    public void Padding_AddsItsEdges() =>
        Assert.Equal(new Size(14, 26), new Probe(BoxStyle.Default) { Padding = new Padding(1, 2, 3, 4) }.Inflate(Content));

    [Fact]
    public void AFractionalBorder_RoundsUpOnEachEdge() =>
        Assert.Equal(new Size(14, 24), new Probe(new BoxStyle { BorderWidth = 1.5f }).Inflate(Content));

    [Fact]
    public void APerEdgeBorder_AddsEachEdge() =>
        Assert.Equal(new Size(14, 26), new Probe(new BoxStyle { BorderThickness = new BorderThickness(1, 2, 3, 4) }).Inflate(Content));

    [Fact]
    public void AConsumerBorderOverride_Counts()
    {
        var probe = new Probe(BoxStyle.Default) { BorderThickness = new BorderThickness(2f), Padding = new Padding(1) };

        Assert.Equal(new Size(16, 26), probe.Inflate(Content));
    }

    [Fact]
    public void AControlOffTheBoxModel_AddsOnlyItsPadding() =>
        Assert.Equal(
            new Size(12, 22),
            new Probe(new BoxStyle { BorderWidth = 3f }, boxModel: false) { Padding = new Padding(1) }.Inflate(Content)
        );

    [Fact]
    public void TheEmptyContent_IsTheInsetsAlone() =>
        Assert.Equal(new Size(6, 8), new Probe(new BoxStyle { BorderWidth = 1f }) { Padding = new Padding(2, 3) }.Inflate(Size.Empty));

    [Fact]
    public void TheInflatedBox_HoldsExactlyTheContentBoxTheRendererPaints()
    {
        var probe = new Probe(new BoxStyle { BorderWidth = 1.5f }) { Padding = new Padding(1, 2, 3, 4) };

        var size = probe.Inflate(new Size(40, 30));
        VisualTreeRenderer.Render(probe, new RecordingDrawingContext(), size.Width, size.Height);

        Assert.Equal(new Rectangle(3, 4, 40, 30), probe.PaintedContent);
    }

    [Fact]
    public void RepeatedMeasures_ReuseTheCachedStyle()
    {
        var probe = new Probe(new BoxStyle { BorderWidth = 1f });

        probe.Inflate(Content);
        probe.Inflate(Content);
        probe.Inflate(Content);

        Assert.Equal(1, probe.StyleBuilds);
    }
}
```

`RecordingDrawingContext` is the Win32UI test project's own fake (`tests/Darkraise.Win32UI.Tests/RecordingDrawingContext.cs`, namespace `Darkraise.Win32UI.Tests`, visible from this namespace). If its namespace differs, add the matching `using`.

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui BoxInsetsTests`
Expected: the build fails with CS0103 "The name 'InflateByBoxInsets' does not exist in the current context".

- [ ] **Step 3: Split the resting style out of CurrentBoxStyle**

In `Control.cs`, replace the `CurrentBoxStyle` property (its summary comment stays) with:

```csharp
    /// <summary>The style this control rests at: the last one built, which a running transition is heading for.</summary>
    private BoxStyle RestingBoxStyle
    {
        get
        {
            if (!_boxStyleInitialized && UsesBoxModel)
            {
                _currentBoxStyle = BuildBoxStyle();
                _boxStyleInitialized = true;
            }
            return _currentBoxStyle;
        }
    }

    /// <summary>The cached box style used by the renderer. Returns the transition's current value when animating.</summary>
    internal BoxStyle CurrentBoxStyle => BoxTransition is { IsAnimating: true } ? BoxTransition.Current : RestingBoxStyle;
```

- [ ] **Step 4: Add the helper**

In `Control.cs`, directly after the `ApplyBorderOverrides` method, add:

```csharp
    /// <summary>
    /// <paramref name="content"/> plus this control's <see cref="Padding"/> and the border the renderer insets
    /// <see cref="OnPaintContent"/> by, for a control that sizes itself from its content. The border comes from the
    /// resting style, consumer overrides included, rounded up per edge as <c>VisualTreeRenderer.ComputeContentArea</c>
    /// rounds it, so the measured box always holds the content box the renderer paints into and a running transition
    /// never changes the measure. <c>InflateByBoxInsets(Size.Empty)</c> is the insets alone.
    /// </summary>
    protected Size InflateByBoxInsets(Size content)
    {
        var border = RestingBoxStyle.EffectiveBorderThickness;
        int horizontal = (int)MathF.Ceiling(border.Left) + (int)MathF.Ceiling(border.Right) + Padding.Horizontal;
        int vertical = (int)MathF.Ceiling(border.Top) + (int)MathF.Ceiling(border.Bottom) + Padding.Vertical;
        return new Size(MarginMath.Add(content.Width, horizontal), MarginMath.Add(content.Height, vertical));
    }
```

`Control.cs` already has `using Darkraise.Win32UI.Layout;` (for `Size` and `MarginMath`).

- [ ] **Step 5: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs`, then `tools/test.sh --project win32ui BoxInsetsTests`, then `tools/test.sh --project win32ui BoxModel`, then `tools/test.sh --project win32ui Transition`
Expected: `BoxInsetsTests` (8) pass; the box-model renderer and transition tests still pass, 0 failed. Then run the suite gate (Global Constraints).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs
git commit -m "feat(win32ui): add Control.InflateByBoxInsets"
```

### Task 8: Label measures its padding and border

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Label.cs:173-197` (`MeasureOverride`)
- Test: `tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs`

**Interfaces:**
- Consumes: `Control.InflateByBoxInsets` (Contracts)
- Produces: `PaddingMeasureTests` (Contracts)

**Items:** 36

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A control that paints inside its content box and sizes from its content reports that content plus its own padding
/// and border, so the box it is arranged into holds what it paints.
/// </summary>
[Collection("ThemeManager")]
public class PaddingMeasureTests
{
    public PaddingMeasureTests() => ThemeManager.Initialize();

    private static readonly Size Offer = new(600, 400);

    private static Control Make(string kind) =>
        kind switch
        {
            "Label" => new Label { Text = "Padded label" },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    [Theory]
    [InlineData("Label")]
    public void Padding_GrowsTheMeasureByItself(string kind)
    {
        var plain = Make(kind).Measure(Offer);
        var padded = Make(kind);
        padded.Padding = new Padding(3, 5, 7, 11);

        Assert.Equal(new Size(plain.Width + 10, plain.Height + 16), padded.Measure(Offer));
    }

    [Theory]
    [InlineData("Label")]
    public void ABorderOverride_GrowsTheMeasureByItsCeiledEdges(string kind)
    {
        var plain = Make(kind).Measure(Offer);
        var bordered = Make(kind);
        bordered.Padding = new Padding(2);
        bordered.BorderThickness = new BorderThickness(1f, 1.5f, 2f, 0.5f);

        Assert.Equal(new Size(plain.Width + 4 + 3, plain.Height + 4 + 3), bordered.Measure(Offer));
    }

    [Theory]
    [InlineData("Label")]
    public void AnExplicitSize_StillWins(string kind)
    {
        var control = Make(kind);
        control.Width = 90;
        control.Height = 40;
        control.Padding = new Padding(10);

        Assert.Equal(new Size(90, 40), control.Measure(Offer));
    }

    [Fact]
    public void AWrappedLabel_WrapsInsideItsPadding()
    {
        const string text = "A wrapped label breaks its lines inside its padding, where it paints, and not at its outer edge.";
        var oneLine = new Label { Text = "A" }.Measure(Offer).Height;
        var plain = new Label { Text = text, Wrap = true }.Measure(new Size(160, 400));
        var padded = new Label
        {
            Text = text,
            Wrap = true,
            Padding = new Padding(20, 0),
        }.Measure(new Size(200, 400));

        Assert.True(plain.Height > oneLine, $"the text must wrap at 160 px to test anything ({plain.Height} px tall)");
        Assert.Equal(new Size(plain.Width + 40, plain.Height), padded);
    }

    [Fact]
    public void AnEmptyLabel_StillReservesItsPadding()
    {
        var plain = new Label().Measure(Offer);
        var padded = new Label { Padding = new Padding(4, 6) }.Measure(Offer);

        Assert.Equal(new Size(plain.Width + 8, plain.Height + 12), padded);
    }
}
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui PaddingMeasureTests`
Expected: `Padding_GrowsTheMeasureByItself`, `ABorderOverride_…`, `AWrappedLabel_…` and `AnEmptyLabel_…` fail (the padded label measures the same as the plain one); `AnExplicitSize_StillWins` passes.

- [ ] **Step 3: Measure the padding and border**

In `Label.cs`, replace `MeasureOverride` with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        var fontSize = ResolveFontSize(FontSizeKind);
        var insets = InflateByBoxInsets(Size.Empty);

        if (string.IsNullOrEmpty(Text))
            return new Size(insets.Width, (int)(fontSize + 4) + insets.Height);

        // Wrap at the explicit width when one is set — that is the width the label
        // will actually be arranged/rendered at, so the measured line count (and
        // height) matches what's drawn. Measuring at the parent's offered width
        // instead under-counts lines whenever the offered width exceeds the
        // explicit width, leaving the rendered text taller than its reserved box.
        // The text paints inside the padding and border, so it wraps there too.
        float maxWidth = Wrap ? Math.Max((HasExplicitWidth ? AuthoredWidth : available.Width) - insets.Width, 1) : 10000f;
        // Pass the real FontWeight — ThemeRenderer.MeasureText derives bold from a
        // weight (>=600), so handing it the 0/1 style flag would always measure
        // as regular and clip the wider bold glyphs on the trailing edge. The
        // family must match the draw for the same reason: measuring a mono label
        // with the proportional UI font under-measures the wider mono glyphs.
        var (tw, th) = ThemeRenderer.MeasureText(Text, ResolvedFontFamily, fontSize, FontWeight, maxWidth, wordWrap: Wrap);

        return new Size(
            HasExplicitWidth ? AuthoredWidth : Math.Min((int)Math.Ceiling(tw) + 2 + insets.Width, available.Width),
            HasExplicitHeight ? AuthoredHeight : Math.Max((int)Math.Ceiling(th) + 2, (int)(fontSize + 4)) + insets.Height
        );
    }
```

- [ ] **Step 4: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Label.cs tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs`, then `tools/test.sh --project win32ui PaddingMeasureTests`, then `tools/test.sh --project win32ui Label`
Expected: `PaddingMeasureTests` (5) pass; every other test matching `Label` still passes, 0 failed. Then run the suite gate (Global Constraints).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Label.cs tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs
git commit -m "fix(win32ui): measure a label's padding and border"
```

### Task 9: CheckBox and RadioButton measure their padding, not their margin

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/CheckBox.cs:463-472` (`MeasureOverride`)
- Modify: `src/Darkraise.Win32UI/Controls/RadioButton.cs:299-308` (`MeasureOverride`)
- Test: `tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs`

**Interfaces:**
- Consumes: `Control.InflateByBoxInsets`, `PaddingMeasureTests` (Contracts)
- Produces: none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

Both controls add their own `Margin` into their measured size while every layout also reserves it (Assumptions); the margin terms go.

- [ ] **Step 1: Add the rows and the margin test**

In `PaddingMeasureTests.cs`, add two cases to `Make` above the `_` arm:

```csharp
            "CheckBox" => new CheckBox { Text = "Padded check" },
            "RadioButton" => new RadioButton { Text = "Padded radio" },
```

Add `[InlineData("CheckBox")]` and `[InlineData("RadioButton")]` under the existing `[InlineData("Label")]` of all three theories, and add this theory to the class:

```csharp
    [Theory]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    public void AMargin_IsLeftToTheLayout(string kind)
    {
        var plain = Make(kind).Measure(Offer);
        var margined = Make(kind);
        margined.Margin = new Margin(9);

        Assert.Equal(plain, margined.Measure(Offer));
    }
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui PaddingMeasureTests`
Expected: the CheckBox and RadioButton rows of `Padding_GrowsTheMeasureByItself`, `ABorderOverride_…` and `AMargin_IsLeftToTheLayout` fail; the explicit-size rows and every Label test pass.

- [ ] **Step 3: Fix CheckBox**

In `CheckBox.cs`, replace the body of `MeasureOverride` with:

```csharp
        float fontSize = SizeMetrics().FontSize;
        int textWidth = string.IsNullOrEmpty(_text) ? 0 : (int)ThemeRenderer.MeasureText(_text, fontSize).Width;
        int contentWidth = IndicatorSize + (textWidth > 0 ? IndicatorGap + textWidth : 0);
        int textHeight = (int)(fontSize + 4);
        var box = InflateByBoxInsets(new Size(contentWidth, Math.Max(IndicatorSize, textHeight)));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
```

- [ ] **Step 4: Fix RadioButton**

In `RadioButton.cs`, replace the body of `MeasureOverride` with the same code:

```csharp
        float fontSize = SizeMetrics().FontSize;
        int textWidth = string.IsNullOrEmpty(_text) ? 0 : (int)ThemeRenderer.MeasureText(_text, fontSize).Width;
        int contentWidth = IndicatorSize + (textWidth > 0 ? IndicatorGap + textWidth : 0);
        int textHeight = (int)(fontSize + 4);
        var box = InflateByBoxInsets(new Size(contentWidth, Math.Max(IndicatorSize, textHeight)));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
```

- [ ] **Step 5: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Controls/CheckBox.cs src/Darkraise.Win32UI/Controls/RadioButton.cs tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs`, then `tools/test.sh --project win32ui PaddingMeasureTests`, then `tools/test.sh --project win32ui CheckBox`, then `tools/test.sh --project win32ui Radio`
Expected: all pass, 0 failed. Then run the suite gate (Global Constraints).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/CheckBox.cs src/Darkraise.Win32UI/Controls/RadioButton.cs tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs
git commit -m "fix(win32ui): measure check and radio padding"
```

### Task 10: Icon, Divider, InputOTP and Image measure their padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Icon.cs:157-161`
- Modify: `src/Darkraise.Win32UI/Controls/Divider.cs:50-59`
- Modify: `src/Darkraise.Win32UI/Controls/InputOTP.cs:228`
- Modify: `src/Darkraise.Win32UI/Controls/Image.cs:304-319`
- Test: `tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/ImageControlTests.cs`

**Interfaces:**
- Consumes: `Control.InflateByBoxInsets`, `PaddingMeasureTests` (Contracts)
- Produces: none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

No code in this repository, the modder or darkfoto sets padding on any of these four, so nothing that renders today changes.

- [ ] **Step 1: Add the rows and facts**

In `PaddingMeasureTests.cs`, add two cases to `Make` above the `_` arm:

```csharp
            "Icon" => new Icon { Kind = IconKind.SquareDashed, IconSize = 20 },
            "InputOTP" => new InputOTP { Length = 4 },
```

Add `[InlineData("Icon")]` to all three theories and `[InlineData("InputOTP")]` to `Padding_GrowsTheMeasureByItself` only: InputOTP has no box model, so the renderer gives it no border to inset by (and the helper adds none), and it has never honoured an explicit size (Assumptions). Add these facts to the class:

```csharp
    [Fact]
    public void AHorizontalDivider_GrowsOnlyItsHairlineAxis()
    {
        var plain = new Divider().Measure(Offer);
        var padded = new Divider { Padding = new Padding(0, 6) }.Measure(Offer);

        Assert.Equal(new Size(plain.Width, plain.Height + 12), padded);
    }

    [Fact]
    public void AVerticalDivider_GrowsOnlyItsHairlineAxis()
    {
        var plain = new Divider { Orientation = Orientation.Vertical }.Measure(Offer);
        var padded = new Divider { Orientation = Orientation.Vertical, Padding = new Padding(6, 0) }.Measure(Offer);

        Assert.Equal(new Size(plain.Width + 12, plain.Height), padded);
    }

    [Fact]
    public void ADividerWithAnExplicitSize_KeepsIt()
    {
        var divider = new Divider
        {
            Width = 90,
            Height = 9,
            Padding = new Padding(4),
        };

        Assert.Equal(new Size(90, 9), divider.Measure(Offer));
    }
```

`ADividerWithAnExplicitSize_KeepsIt` passes before the change too; it guards the explicit-size branches through the edit.

In `ImageControlTests.cs`, after `Measure_ExplicitHeightOnly_DerivesWidthFromAspect`, add:

```csharp
    [Fact]
    public void Measure_Padding_GrowsTheSourceSize()
    {
        using var source = ImageSource.FromBytes(SolidPng(16, 8))!;
        var size = new Image { Source = source, Padding = new Padding(2, 3) }.MeasureOverride(new Size(1000, 1000));

        Assert.Equal(new Size(20, 14), size);
    }

    [Fact]
    public void Measure_ExplicitWidthWithPadding_DerivesHeightFromTheContentBox()
    {
        using var source = ImageSource.FromBytes(SolidPng(4, 8))!; // H/W = 2
        var size = new Image
        {
            Width = 30,
            Padding = new Padding(5),
            Source = source,
        }.MeasureOverride(new Size(1000, 1000));

        Assert.Equal(new Size(30, 50), size); // a 20 px content box is 40 px tall, plus 10 px of padding
    }

    [Fact]
    public void Measure_ExplicitHeightWithPadding_DerivesWidthFromTheContentBox()
    {
        using var source = ImageSource.FromBytes(SolidPng(8, 4))!; // W/H = 2
        var size = new Image
        {
            Height = 30,
            Padding = new Padding(5),
            Source = source,
        }.MeasureOverride(new Size(1000, 1000));

        Assert.Equal(new Size(50, 30), size);
    }
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui PaddingMeasureTests`, then `tools/test.sh --project win32ui ImageControlTests`
Expected: the Icon rows of the padding and border theories, the InputOTP padding row, both Divider facts and the three new Image facts fail; every other test passes, the Icon explicit-size row included.

- [ ] **Step 3: Fix Icon**

In `Icon.cs`, replace `MeasureOverride`'s body with:

```csharp
        int s = (int)_iconSize;
        var box = InflateByBoxInsets(new Size(s, s));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
```

- [ ] **Step 4: Fix Divider**

In `Divider.cs`, replace `MeasureOverride`'s body (its comment stays) with:

```csharp
        // Under an unbounded constraint (e.g. inside a ScrollViewer) stretching would return int.MaxValue
        // and overflow the host's extent accumulation; fall back to a small finite length instead.
        int stretchW = available.Width < int.MaxValue / 2 ? available.Width : 24;
        int stretchH = available.Height < int.MaxValue / 2 ? available.Height : 24;
        var insets = InflateByBoxInsets(Size.Empty);
        return Orientation == Orientation.Horizontal
            ? new Size(HasExplicitWidth ? AuthoredWidth : stretchW, HasExplicitHeight ? AuthoredHeight : 1 + insets.Height)
            : new Size(HasExplicitWidth ? AuthoredWidth : 1 + insets.Width, HasExplicitHeight ? AuthoredHeight : stretchH);
```

The stretched axis is already the border-box slot, so only the 1 px hairline axis grows.

- [ ] **Step 5: Fix InputOTP**

In `InputOTP.cs`, replace the `MeasureOverride` line with:

```csharp
    public override Size MeasureOverride(Size available) =>
        InflateByBoxInsets(new Size(RowWidth, SlotH + (_isBusy ? Gap + StatusRowH : 0)));
```

- [ ] **Step 6: Fix Image**

In `Image.cs`, replace `MeasureOverride`'s body with:

```csharp
        bool hasSource = _source is not null;
        int imageWidth = _source?.Width ?? 0;
        int imageHeight = _source?.Height ?? 0;

        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);
        var insets = InflateByBoxInsets(Size.Empty);
        if (HasExplicitWidth)
        {
            int contentWidth = Math.Max(0, AuthoredWidth - insets.Width);
            return new Size(
                AuthoredWidth,
                hasSource ? (int)MathF.Round(contentWidth * imageHeight / (float)imageWidth) + insets.Height : 0
            );
        }
        if (HasExplicitHeight)
        {
            int contentHeight = Math.Max(0, AuthoredHeight - insets.Height);
            return new Size(
                hasSource ? (int)MathF.Round(contentHeight * imageWidth / (float)imageHeight) + insets.Width : 0,
                AuthoredHeight
            );
        }
        if (!hasSource)
            return new Size(0, 0);
        return new Size(Math.Min(imageWidth + insets.Width, available.Width), Math.Min(imageHeight + insets.Height, available.Height));
```

- [ ] **Step 7: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Icon.cs src/Darkraise.Win32UI/Controls/Divider.cs src/Darkraise.Win32UI/Controls/InputOTP.cs src/Darkraise.Win32UI/Controls/Image.cs tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs tests/Darkraise.Win32UI.Tests/ImageControlTests.cs`, then `tools/test.sh --project win32ui PaddingMeasureTests`, then `tools/test.sh --project win32ui ImageControlTests`, then `tools/test.sh --project win32ui Icon`, then `tools/test.sh --project win32ui Divider`, then `tools/test.sh --project win32ui InputO`
Expected: all pass, 0 failed. Then run the suite gate (Global Constraints).

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Icon.cs src/Darkraise.Win32UI/Controls/Divider.cs src/Darkraise.Win32UI/Controls/InputOTP.cs src/Darkraise.Win32UI/Controls/Image.cs tests/Darkraise.Win32UI.Tests/Layout/PaddingMeasureTests.cs tests/Darkraise.Win32UI.Tests/ImageControlTests.cs
git commit -m "fix(win32ui): measure icon, image and divider padding"
```

### Task 11: Animate and Transition pass their padding to their child

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Animate.cs:310-345` (`MeasureOverride`, `PerformLayout`)
- Modify: `src/Darkraise.Win32UI/Controls/Transition.cs:266-299` (`MeasureOverride`, `PerformLayout`)
- Test: `tests/Darkraise.Win32UI.Tests/Layout/EffectWrapperPaddingTests.cs`

**Interfaces:**
- Consumes: `LayoutProbe` (Contracts)
- Produces: none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Both wrappers hug one child at its measured size. Animate's transform pivots on `child.X + child.Width / 2` and Transition's slide travels `Child.Width`, so offsetting the child by the padding keeps both correct.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/Layout/EffectWrapperPaddingTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class EffectWrapperPaddingTests
{
    public EffectWrapperPaddingTests() => ThemeManager.Initialize();

    private static readonly Padding Edges = new(3, 5, 7, 11);

    private static ContainerControl Wrap(string kind, Control child) =>
        kind switch
        {
            "Animate" => new Animate { Child = child, Padding = Edges },
            "Transition" => new Transition { Child = child, Padding = Edges },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    [Theory]
    [InlineData("Animate")]
    [InlineData("Transition")]
    public void TheWrapper_MeasuresItsChildPlusItsPadding(string kind)
    {
        var child = new LayoutProbe(20, 30);
        var wrapper = Wrap(kind, child);

        Assert.Equal(new Size(30, 46), wrapper.Measure(new Size(300, 300)));
        Assert.Equal(new Size(290, 284), child.LastAvailable);
    }

    [Theory]
    [InlineData("Animate")]
    [InlineData("Transition")]
    public void TheWrapper_PlacesItsChildInsideItsPadding(string kind)
    {
        var child = new LayoutProbe(20, 30);
        var wrapper = Wrap(kind, child);
        wrapper.IsVisualNode = true;

        wrapper.ArrangeOverride(new Rectangle(0, 0, 30, 46));

        Assert.Equal(new Rectangle(3, 5, 20, 30), child.ArrangedBounds);
    }
}
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui EffectWrapperPaddingTests`
Expected: all 4 fail (each wrapper measures `(20, 30)` and arranges its child at `(0, 0)`).

- [ ] **Step 3: Fix Animate**

In `Animate.cs`, replace `MeasureOverride` with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        if (Child is null)
            return base.MeasureOverride(available);
        var childSize = Child.Measure(
            new Size(Math.Max(available.Width - Padding.Horizontal, 0), Math.Max(available.Height - Padding.Vertical, 0))
        );
        return new Size(
            HasExplicitWidth ? AuthoredWidth : childSize.Width + Padding.Horizontal,
            HasExplicitHeight ? AuthoredHeight : childSize.Height + Padding.Vertical
        );
    }
```

In `Animate.PerformLayout`, replace the last two lines with:

```csharp
        var desired = child.Measure(new Size(Math.Max(Width - Padding.Horizontal, 0), Math.Max(Height - Padding.Vertical, 0)));
        child.ArrangeOverride(new Rectangle(Padding.Left, Padding.Top, desired.Width, desired.Height));
```

The comment above `PerformLayout` stays.

- [ ] **Step 4: Fix Transition**

In `Transition.cs`, replace `MeasureOverride` with the same code as Animate's in Step 3, and replace the last two lines of `Transition.PerformLayout` with the same two lines as Animate's.

- [ ] **Step 5: Run the tests to see them pass**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Animate.cs src/Darkraise.Win32UI/Controls/Transition.cs tests/Darkraise.Win32UI.Tests/Layout/EffectWrapperPaddingTests.cs`, then `tools/test.sh --project win32ui EffectWrapperPaddingTests`, then `tools/test.sh --project win32ui Animate`, then `tools/test.sh --project win32ui Transition`
Expected: all pass, 0 failed. Then run the suite gate (Global Constraints).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Animate.cs src/Darkraise.Win32UI/Controls/Transition.cs tests/Darkraise.Win32UI.Tests/Layout/EffectWrapperPaddingTests.cs
git commit -m "fix(win32ui): pass wrapper padding to the child"
```

### Task 12: Dialog workarounds

**Files:**
- Modify: `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs:843-845`, `:1071`, `:1091-1094`
- Modify: `src/Darkraise.Win32UI/Controls/WindowDialog.cs:77-82`, `:97-99`, `:446-447`
- Modify: `src/Darkraise.Win32UI/Controls/Field.cs:268-269`
- Test: `tests/Darkraise.Win32UI.Tests/FileBrowserViewTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/WindowDialogTests.cs`

**Interfaces:**
- Consumes: the Dock and ArrangeFill margin rule (Tasks 3 and 6)
- Produces: none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

Rulings (spec §6), all of which used padding, so none double-spaces once margins apply:

| Site | Ruling | Why |
|---|---|---|
| `FileBrowserView` breadcrumb slot (`Padding(6, 0)`) | keep, comment rewritten | The slot also hosts the path box while the path is edited (`BeginPathEdit`), so it stays |
| `FileBrowserView` 8 px `nameGap` panel | convert to `Margin(8, 0, 0, 0)` on the filter combo | The spacer panel exists only because margins were ignored |
| `FileBrowserView` `_list` margin `(0, 4, 12, 4)` | no edit; now applies | The no-layout `listHost` arranges through `ArrangeFill` |
| `WindowDialog` message host `Padding` | keep, comments rewritten | Padding on the host is correct as it stands; no behaviour change wanted |
| `Field` trailing-control gap | keep, comment rewritten | The gap is the consumer's (a trailing control's `Width` or now its `Margin`) |
| `FileBrowserViewTests` comment | rewritten | It describes the old cause |

- [ ] **Step 1: Write the geometry tests**

In `FileBrowserViewTests.cs`, after `TopBar_BreadcrumbHasBreathingRoomFromUpButtonAndSearchBox`, add:

```csharp
    [Fact]
    public void TheFileList_SitsInsideItsMargin_WithinItsHost()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        var list = Descendants(view).OfType<ListBox>().Single(l => l.Margin == new Margin(0, 4, 12, 4));
        var host = list.Parent!;

        Assert.Equal(new Rectangle(0, 4, host.Width - 12, host.Height - 8), new Rectangle(list.X, list.Y, list.Width, list.Height));
    }

    [Fact]
    public void NameRow_KeepsAnEightPixelGapBeforeTheFilter()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        var nameBox = Descendants(view).OfType<TextBox>().Single(t => t.Placeholder == "File name");
        var filter = Descendants(view).OfType<ComboBox>().Single(c => c.Width == 150);
        var (nameX, _) = OriginWithin(view, nameBox);
        var (filterX, _) = OriginWithin(view, filter);

        Assert.Equal(8, filterX - (nameX + nameBox.Width));
    }
```

In `WindowDialogTests.cs`, add next to `Descendants`:

```csharp
    private static (int X, int Y) OriginWithin(Control root, Control child)
    {
        int x = 0,
            y = 0;
        for (Control? c = child; c is not null && c != root; c = c.Parent)
        {
            x += c.X;
            y += c.Y;
        }
        return (x, y);
    }
```

and after `ShortMessage_WithSemanticIcon_BodyDoesNotScroll`, add:

```csharp
    [Fact]
    public void SemanticMessage_SitsSpacingMdRightOfItsGlyph_AndTwoPixelsDown()
    {
        var d = new WindowDialog
        {
            Title = "Info",
            Message = "Just so you know.",
            Variant = SemanticVariant.Info,
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };
        ArrangeAsShown(d, d.MeasureDialog());

        var glyph = Descendants(d.ContentRoot).OfType<Icon>().Single(i => i.IconSize == 28);
        var message = Descendants(d.ContentRoot).OfType<Label>().Single(l => l.Text == "Just so you know.");
        var (glyphX, glyphY) = OriginWithin(d.ContentRoot, glyph);
        var (messageX, messageY) = OriginWithin(d.ContentRoot, message);

        Assert.Equal(ThemeManager.Current.SpacingMd, messageX - (glyphX + glyph.Width));
        Assert.Equal(2, messageY - glyphY);
    }
```

- [ ] **Step 2: Run the tests**

Run: `tools/test.sh --project win32ui FileBrowserViewTests`, then `tools/test.sh --project win32ui WindowDialogTests`
Expected: with Tasks 3 and 6 in place, all pass. `NameRow_…` and `SemanticMessage_…` guard the edits below (they pass before and after them); `TheFileList_…` proves the list's margin now applies.

- [ ] **Step 3: Convert the name-row gap**

In `FileBrowserView.BuildNameRow`, change `var filterCombo = new ComboBox { Width = 150 };` to

```csharp
        var filterCombo = new ComboBox { Width = 150, Margin = new Margin(8, 0, 0, 0) };
```

and delete these four lines further down:

```csharp
        // 8px gap between the file-name box and the filter dropdown (DockLayout ignores child margins).
        var nameGap = new Panel { Width = 8 };
        nameDock.SetDockPosition(nameGap, DockPosition.Right);
        nameRow.Add(nameGap);
```

- [ ] **Step 4: Rewrite the comments that became false**

In `FileBrowserView.BuildTopBar`, replace

```csharp
        // DockLayout ignores child margins and has no inter-child gap, so the field would
        // otherwise butt flush against the Up button and search box. A padded, unpainted
        // wrapper gives it breathing room without touching the chip's own 8px Pad.
```

with

```csharp
        // The slot holds the breadcrumb and, while the path is edited, the path box in its
        // place (BeginPathEdit). Its padding keeps both clear of the Up button and the search
        // box without touching the chip's own 8px Pad.
```

In `WindowDialog.cs`, replace the `MessagePadding` attribute

```csharp
    [ThemeExempt(
        "sub-token fine geometry beside the 28px body glyph: the 2px top offset optically aligns the first message "
            + "line and the zero sides are structural absence; the live metric is the SpacingMd left gap (modals.md:305). "
            + "Carried as the message host's Padding because DockLayout ignores child margins."
    )]
```

with

```csharp
    [ThemeExempt(
        "sub-token fine geometry beside the 28px body glyph: the 2px top offset optically aligns the first message "
            + "line and the zero sides are structural absence; the live metric is the SpacingMd left gap (modals.md:305)"
    )]
```

replace

```csharp
    // DockLayout body so the Content FILLS the dialog (and reflows on resize) rather than being
    // pinned to its natural/explicit size by a StackLayout. Padding sits on the container because
    // DockLayout ignores child margins.
```

with

```csharp
    // DockLayout body so the Content FILLS the dialog (and reflows on resize) rather than being
    // pinned to its natural/explicit size by a StackLayout. Padding sits on the container, so the
    // inset holds whatever Content a caller supplies.
```

and replace

```csharp
            // Host carries the SpacingMd gap + 2px optical top offset that DockLayout would drop as a child
            // margin; the Label FILLS the host so it still wraps to a bounded width.
```

with

```csharp
            // Host carries the SpacingMd gap + 2px optical top offset; the Label FILLS the host so it still
            // wraps to a bounded width.
```

In `Field.cs`, in the `RebuildRow` summary, replace

```csharp
    /// entire rect, leaving the Right band nothing. DockLayout does not read Margin, so the gap between
    /// the input and the glyph rides in the trailing control's own Width.
```

with

```csharp
    /// entire rect, leaving the Right band nothing. The gap between the input and the glyph is the
    /// trailing control's own: its Margin, or its Width.
```

In `FileBrowserViewTests.TopBar_BreadcrumbHasBreathingRoomFromUpButtonAndSearchBox`, replace

```csharp
        // DockLayout has no inter-child gap and ignores child margins, so without a padded
        // wrapper around the BreadcrumbBar it butts flush against both dock neighbours.
```

with

```csharp
        // The BreadcrumbBar's padded slot keeps it clear of both dock neighbours.
```

- [ ] **Step 5: Run the tests again**

Run: `csharpier format src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs src/Darkraise.Win32UI/Controls/WindowDialog.cs src/Darkraise.Win32UI/Controls/Field.cs tests/Darkraise.Win32UI.Tests/FileBrowserViewTests.cs tests/Darkraise.Win32UI.Tests/WindowDialogTests.cs`, then `tools/test.sh --project win32ui FileBrowserView`, then `tools/test.sh --project win32ui WindowDialog`, then `tools/test.sh --project win32ui Field`
Expected: all pass, 0 failed. Then `rg -n "ignores child margins|does not read Margin|drop as a child" src tests` prints nothing. Then run the suite gate (Global Constraints).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs src/Darkraise.Win32UI/Controls/WindowDialog.cs src/Darkraise.Win32UI/Controls/Field.cs tests/Darkraise.Win32UI.Tests/FileBrowserViewTests.cs tests/Darkraise.Win32UI.Tests/WindowDialogTests.cs
git commit -m "refactor(win32ui): drop margin workarounds in dialogs"
```

### Task 13: Rail flyout row uses plain margins

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/ToolRailView.cs:742-822` (`VariantRow` constructor and `GapsForTest`)

**Interfaces:**
- Consumes: the Dock margin rule (Task 3) and Label's padding measure (Task 8)
- Produces: none

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 1 = 2

`ToolRailViewTests.AFlyoutRow_SpacesItsGlyphNameAndChord` (`tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs:404`) keeps guarding the gaps: glyph to name exactly `SpacingSm`, name to chord at least `SpacingLg`.

- [ ] **Step 1: Run the guard before the change**

Run: `tools/test.sh --project editor ToolRailView`
Expected: all pass.

- [ ] **Step 2: Replace the padded wrapper with margins**

In the `VariantRow` constructor, replace everything from `glyph.IsHitTestVisible = false;` to `dock.SetDockPosition(name, DockPosition.Fill);` with:

```csharp
            glyph.IsHitTestVisible = false;
            glyph.Margin = new Margin(0, 0, Tokens.SpacingSm, 0);
            var key = new Label
            {
                Text = chord,
                TextColor = ThemeColor.Muted,
                VAlign = 1,
                IsHitTestVisible = false,
                Margin = new Margin(Tokens.SpacingLg, 0, 0, 0),
            };
            var name = new Label
            {
                Text = ToolName,
                VAlign = 1,
                IsHitTestVisible = false,
            };
            Add(glyph);
            dock.SetDockPosition(glyph, DockPosition.Left);
            Add(key);
            dock.SetDockPosition(key, DockPosition.Right);
            Add(name);
            dock.SetDockPosition(name, DockPosition.Fill);
```

The wrapper's explanatory comment goes with it.

- [ ] **Step 3: Measure the gaps on the label itself**

In `VariantRow.GapsForTest`, replace the lines from `var glyph = Children[0];` to the `return` with:

```csharp
            var glyph = Children[0];
            var key = Children[1];
            var name = Children[2];
            int textWidth = name.Measure(new Size(2000, 200)).Width;
            return (name.X - (glyph.X + glyph.Width), key.X - (name.X + textWidth), Tokens.SpacingSm, Tokens.SpacingLg);
```

- [ ] **Step 4: Run the guard after the change**

Run: `csharpier format src/Darkraise.Imaging.Editor/ToolRailView.cs`, then `tools/test.sh --project editor ToolRailView`
Expected: all pass, 0 failed, `AFlyoutRow_SpacesItsGlyphNameAndChord` included. Then run the suite gate (Global Constraints).

- [ ] **Step 5: Look at the flyout**

Run: `tools/app.sh demo stop`, then `tools/capture.sh --mode dark,light --size 1800x1300 --state rail-flyout "Image Editor: Surfaces"` (the page's `rail-flyout` state, `samples/Darkraise.Win32UIDemo/Demos/ImageEditorSurfacesDemo.cs:62`). Open the PNGs.
Expected: each flyout row shows glyph, name and chord with the same spacing as before the change, and the longest name is not clipped. Describe what you saw.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Imaging.Editor/ToolRailView.cs
git commit -m "refactor(editor): use plain margins in rail rows"
```

### Task 14: After captures, diff rulings and the full suite

**Files:**
- Create (scratch, not committed): `.superpowers/run/layout-after/`, `.superpowers/run/layout-diff.txt`, `.superpowers/run/layout-rulings.md`

**Interfaces:**
- Consumes: the capture tree (Contracts), every earlier task's change
- Produces: `.superpowers/run/layout-rulings.md`, read by Task 15

**Items:** 36

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Capture the demo after**

```bash
tools/app.sh demo stop
cat .superpowers/run/layout-before/ranges.txt
```

For each line `demo-<k> <first> <last>` of `ranges.txt`, run (building only on the first):

```bash
tools/capture.sh --mode dark --size 1800x1300 --out .superpowers/run/layout-after/demo-<k> $(seq <first> <last>)
```

with `--no-build` added from the second line on (a range Task 1 left out of `ranges.txt` is not captured). Expected: each prints `captured N page(s)` with the same N as the baseline folder of the same name. A run that prints `no manifest written` is rerun once; a second failure is reported.

- [ ] **Step 2: Capture the Showcase after**

```bash
R=.superpowers/run/layout-after
tools/build.sh samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj
PRE=$(pwsh -NoProfile -Command "(Get-Process Darkraise.Win32UIShowcase -ErrorAction SilentlyContinue).Id -join ','")
DRUI_CAPTURE_DIR="$(cygpath -w "$R/showcase")" timeout 300 dotnet run --project samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj --no-build > "$R/showcase-run.log" 2>&1
cat "$R/showcase/manifest.tsv"
pwsh -NoProfile -Command "\$pre = '$PRE' -split ',' | Where-Object { \$_ }; Get-Process Darkraise.Win32UIShowcase -ErrorAction SilentlyContinue | Where-Object { \$pre -notcontains [string]\$_.Id } | Stop-Process -Force"
```

- [ ] **Step 3: Diff**

Run: `python .superpowers/run/layout-diff.py .superpowers/run/layout-before .superpowers/run/layout-after > .superpowers/run/layout-diff.txt; cat .superpowers/run/layout-diff.txt`
Expected: `ERROR-*` lines only where the baseline had the same error, and a `SUMMARY` line.

- [ ] **Step 4: Rule every listed pair**

For every `DIFF`, `SIZE`, `ONLY-BEFORE` and `ONLY-AFTER` line, open the before and after PNGs with the Read tool and give it exactly one ruling, written as one row of `.superpowers/run/layout-rulings.md` (a table: key, ruling, one-line reason naming what moved):

- **authored margin or padding now shows** — the change is a margin or padding that some code sets and that used to be ignored (the `"Margins & padding"` page, the Showcase dashboard's donut card and settings rows, editor rows, and the like);
- **noise** — the same key appears as `DIFF` in `.superpowers/run/layout-noise.txt` and the after bbox lies inside the noise bbox;
- **regression** — anything else: something moved, clipped, overlapped or vanished that no authored margin or padding explains.

Expected changes include the `"Margins & padding"` page in both modes. Every other changed page needs its ruling and reason.

- [ ] **Step 5: Stop on a regression**

If any row is ruled **regression**, stop: report `BLOCKED` with each regression's key, both PNG paths, what moved, and the earlier task whose change you suspect. Do not fix it here. The controller adds a fix task, and this task's Steps 1 to 4 run again after it.

- [ ] **Step 6: Run the full suite**

Run in the background with the Monitor tool waiting on it: `tools/test.sh --project all --timeout 2400 > .superpowers/run/layout-after-tests.log 2>&1`, with the same `--exclude-trait Category=Corpus` choice as Task 1 Step 9.
Expected: every failure is in `.superpowers/run/layout-before/tests-failing.txt`. A new failure is reported as `BLOCKED` with its output, like a regression.

- [ ] **Step 7: Report**

Report the `SUMMARY` line, the rulings table (or its path and row counts per ruling), and the suite totals beside Task 1's. Nothing is committed.

### Task 15: Consumers, changelog and register

**Files:**
- Modify: `CHANGELOG.md` (`## [Unreleased]` → `### Changed`, line 152)
- Modify: `docs/superpowers/registers/2026-10-14-editor-redesign.md` (row 36 and new rows, through the register script)

**Interfaces:**
- Consumes: `.superpowers/run/layout-rulings.md`, the findings file and Task 1's darkfoto baseline (Contracts)
- Produces: none

**Items:** 36

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

`REG` below is `bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register`, and `F` is `docs/superpowers/registers/2026-10-14-editor-redesign.md`.

- [ ] **Step 1: Run darkfoto against the change**

```bash
R="$PWD/.superpowers/run/layout-after"
cd ../darkfoto
timeout 1800 dotnet build darkfoto.sln -c Release > "$R/darkfoto-build.log" 2>&1; echo "build exit $?"
for t in Darkfoto.App.Tests Darkfoto.Engine.Native.Tests Darkfoto.Verification.Tests; do
  timeout 1800 "tests/$t/bin/Release/net10.0-windows/$t.exe" > "$R/darkfoto-$t.log" 2>&1; echo "$t exit $?"
done
dotnet build-server shutdown
cd ../darkraise-framework
```

Expected: the build exits 0 and every failing test is in `.superpowers/run/layout-before/darkfoto-failing.txt`. A build error or a new failure is reported as `BLOCKED` with its output; darkfoto is not edited here.

- [ ] **Step 2: Write the changelog entry**

In `CHANGELOG.md`, under `## [Unreleased]` → `### Changed`, add as the first bullet:

```markdown
- Win32UI layout honours child margins everywhere: `DockLayout`, `GridLayout`, `CanvasLayout` and a container with no
  layout manager now offer a child the space minus its `Margin`, reserve the margin, and arrange the child inside it,
  as `StackLayout`, `FlowLayout`, `ToolBarLayout` and `UniformGridLayout` already did. A margin that was set and
  silently ignored now applies, `.drui` markup included (`DramlBuilder` maps `Margin`), so a docked, gridded or canvas
  child authored with a margin moves.
- Win32UI controls that paint inside their content box and size from their content now measure their own `Padding`
  and border: `Label` (a wrapped label wraps inside its padding), `CheckBox`, `RadioButton`, `Icon`, `Image`,
  `Divider` and `InputOTP`; `Animate` and `Transition` pass their padding to their child. The protected
  `Control.InflateByBoxInsets` is the shared rule for custom controls. `CheckBox` and `RadioButton` no longer add their
  own `Margin` to their measured size, which their layout already reserves.
```

- [ ] **Step 3: Log the findings as register rows**

Run each, one row per finding (the note names the evidence):

```bash
REG="bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register"
F=docs/superpowers/registers/2026-10-14-editor-redesign.md
$REG add $F "Win32UI Panel.BorderLayoutInset insets children by the BorderThickness override only, not by BorderWidth, unlike the renderer's content box" --note "Panel.cs BorderLayoutInset; found by the layout margin and padding spec"
$REG add $F "Win32UI Panel without a layout arranges its children at the padding origin, ignoring the border inset's left and top offset" --note "Panel.PerformLayout: inner = (ep.Left, ep.Top, ...) after bounds were deflated by the border"
$REG add $F "Win32UI Padding and BorderColor setters request no host layout, though content-sized controls now measure them" --note "Control.Padding is an auto-property; BorderColor calls only InvalidateBoxStyle"
$REG add $F "Win32UI SegmentedControl's explicit-width measure reads Width, not AuthoredWidth" --note "SegmentedControl.MeasureOverride; Control.cs documents the feedback this causes"
$REG add $F "Win32UI ContainerControl.MeasureOverride returns Width and Height, not the authored size, when both are explicit" --note "ContainerControl.MeasureOverride first branch"
```

Then one row per control whose own geometry ignores its padding (audit verdict "Not applicable (own row)"):

```bash
for c in "AvatarGroup: AvatarAt and SlotBounds hit geometry from 0,0" \
         "CascadeLevelRows: row hit-testing from 0, chevron zone from Width" \
         "CodeDisplay: InnerBox and the caret mapping ignore Padding" \
         "ColorPickerParts: ColorSpectrum pointer area and the hue and alpha sliders map from 0..Width" \
         "ImageView: pan and zoom anchor use Width and Height" \
         "ListBox: RowContentRect builds rows from the border and Width" \
         "MenuItemsView: paints from 0,0,Width,Height; IndexAt maps from VerticalPad" \
         "Pagination: paints from contentArea.X but hovers x / stride from 0" \
         "SegmentedControl: paints segments from 0,0; hit is x / (Width / count)" \
         "SegmentedDateTimeField: paints BuildRuns(contentArea.X) but hit-tests BuildRuns(0)" \
         "Slider: UpdateValueFromPoint maps ThumbInset..Width-ThumbInset" \
         "Textarea: CharIndexFromPoint and RepositionEditInWindow use (0,0,Width,Height)" \
         "ToggleSwitch: InSwitchArea is 0 <= x < TrackWidth"; do
  $REG add $F "Win32UI ${c%%:*} ignores its own Padding in its hit or row geometry, so it cannot measure padding yet" --note "${c#*: }"
done
```

Then read `.superpowers/run/layout-findings.txt` and add one `$REG add` row for each of its lines (padding or border misses among the 30 controls the audit skipped, or anything else out of scope), the line's defect as the item and its `Task <N>: <file or symbol>` part as the note. Report how many rows the file produced; an empty file produces none.

- [ ] **Step 4: Close row 36**

```bash
$REG set $F 36 done --note "Plan docs/superpowers/plans/2026-10-17-layout-margin-padding-contract.md: margin rule in Dock, Grid, Canvas and ArrangeFill; padding measured by Label, CheckBox, RadioButton, Icon, Image, Divider, InputOTP, Animate, Transition. Capture diff: <N> pairs listed, <a> authored margin or padding, <b> noise, 0 regressions; darkfoto build and suites as baseline."
$REG check $F
```

Fill `<N>`, `<a>` and `<b>` from `.superpowers/run/layout-rulings.md`. Expected: `register check` reports no errors.

- [ ] **Step 5: Commit**

```bash
git add CHANGELOG.md docs/superpowers/registers/2026-10-14-editor-redesign.md
git commit -m "docs: record the layout margin and padding contract"
```
