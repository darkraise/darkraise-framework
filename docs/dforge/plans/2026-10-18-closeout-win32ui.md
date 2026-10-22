# Closeout plan 2: Win32UI defects, Padding and test gaps Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Resolve every Win32UI item of the framework closeout (spec Part A): fix its defects test-first, make every public control honour its own Padding through one content-box helper, filter right releases that land off the armed control, close the Win32UI test gaps and tidy items, apply owner call OC-1, and write the outcomes into the registers.

**Architecture:** A new `Control.LocalContentBox()` gives every control the rectangle the renderer paints it into, in local coordinates, so the Padding tasks map presses and lay out children from it while their measures grow through the existing `InflateByBoxInsets`. `InputRouter.HandleMouseUp` hands each release through `Control.DispatchMouseUp`, which tells the control whether the release landed outside it, and the three editor controls that raise right-clicks read that flag. `Window`'s `WM_DESTROY` closes every open overlay at once through a new `IDismissibleOverlay.CloseNow()` before it disposes its content. The remaining tasks are local: one control or one test file each.

**Tech Stack:** .NET 10, C# latest, Win32UI (Direct2D), xUnit v3 on Microsoft Testing Platform, `tools/build.sh`, `tools/test.sh`, `tools/capture.sh`, `tools/app.sh`, `csharpier`.

**Spec:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repo's standing rule and spec section 13 execute every closeout plan subagent-driven; one task of 48 is heavy (Task 11, the shared router change).

**Plan review:** 2026-10-18 — dr-superpowers:judge-opus — executability 16 / coherence 17 / coverage 17 / assumptions 15 (round 1)

**Parallelism:** sequential — the spec's execution strategy is sequential: `tools/test.sh` and `tools/capture.sh` kill each other's runs, and many tasks edit the same files in turn (`Control.cs`, `Slider.cs`, `Breadcrumb.cs`, `TextBox.cs`, `Window.cs`).

## Global Constraints

- Win32UI targets `net10.0-windows`; `Darkraise` (core) targets `net10.0` and stays portable (no native import, `CorePortabilityTests`). `TreatWarningsAsErrors` with `AnalysisLevel=latest-recommended` is on in `Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging.Editor`, and the Win32UI test project builds with `TreatWarningsAsErrors`: a task adds no warning and suppresses none (`tools/warnings.sh win32ui|core`).
- No test creates a real window or popup HWND: use the `*ForTest` seams and drive handlers directly (`CLAUDE.md`, Testing and Build Gotchas). Theme tests carry `[Collection("ThemeManager")]`.
- Win32UI contracts bind every change: a visual-state setter invalidates (`Invalidate()` paint-only, `InvalidateBoxStyle()` when it feeds `ComputeBoxStyle`, plus `RequestHostLayout()` when it changes the measured size); boolean `BoxStyle` toggles use `InvalidateBoxStyle(animate: false)`; explicit `Width`/`Height` beats a stretching parent; hit-testing returns the deepest hit-visible control and does not bubble.
- A tidy task changes no production behaviour and no assertion's meaning, and is committed on its own, never with a behaviour change.
- A test gap whose behaviour already holds on master is shown red against the deliberate one-line fault its task names, and the fault is reverted before the commit (spec goal 3).
- A visual change is looked at in dark and light captures (`tools/capture.sh --mode dark,light "<page>"`, then open the PNGs) before its task is done; a state a capture cannot reach is checked by driving the Win32UI Demo (`tools/app.sh demo start|stop`). A task that cannot drive the desktop says so in its report instead of claiming the check.
- Every new control, variant, size or state ships with a demo entry (`samples/Darkraise.Win32UIDemo/Demos/*Demos.cs`, `ComponentDemos.Section(heading, code, ...)`).
- No file in `../darkfoto` or `../darkraise-modder` is edited.
- Build and test only through `tools/build.sh` and `tools/test.sh` (they shut the build servers down and kill leftover test processes); any raw `dotnet` command is followed by `dotnet build-server shutdown`. Kill a running demo (`tools/app.sh demo stop`) before rebuilding it.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI, not `dotnet csharpier`) before committing.
- Execution runs on the branch `closeout-win32ui`, cut from `master` before Task 1 (plan 1's work is already merged: `completed.md` records `2026-10-18-closeout-analysis-worker.md` merged at `17ba6e5f`). Before Task 1 the controller runs `git switch -c closeout-win32ui master` in this checkout (an in-place branch, not a worktree: the modder builds against this checkout, `CLAUDE.md`) and confirms `git rev-parse --abbrev-ref HEAD` prints `closeout-win32ui`. Task 48 reads `git log master..HEAD`, so no task commits on `master`.
- Commits are local, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period), one per task, no push. Each task's commit step has exactly one `git commit -m "<subject>"` line, which Task 48 looks up by subject. Files under `docs/superpowers/` are git-ignored: add them with `git add -f`.
- Every task's `**Triage:**` line lists the triage IDs it discharges one by one (never as a range); Task 48 maps each ID to that task's commit.
- Comments explain why, never what; existing comments stay unless the code they describe changes.

## Contracts

- **C1 `Control.LocalContentBox()`** (Task 13; read by Tasks 14 to 25 and by Task 44) — in `src/Darkraise.Win32UI/Controls/Control.cs`, between `InflateByBoxInsets` and `RestingBorderInsets`:

  ```csharp
  /// <summary>
  /// The content box <see cref="OnPaintContent"/> receives, in this control's local coordinates: inside the resting
  /// border (as <see cref="InflateByBoxInsets"/> reads it) and <see cref="Padding"/>. Hit-testing, pointer mapping and
  /// child positions read it, so a press lands on what is painted.
  /// </summary>
  internal Layout.Rectangle LocalContentBox()
  {
      var (left, top, right, bottom) = RestingBorderInsets();
      return new Layout.Rectangle(
          left + Padding.Left,
          top + Padding.Top,
          Math.Max(0, Width - left - right - Padding.Horizontal),
          Math.Max(0, Height - top - bottom - Padding.Vertical)
      );
  }
  ```

  At rest it equals the `contentArea` the renderer passes to `OnPaintContent` (`VisualTreeRenderer.ComputeContentArea`); measure sides use the existing `protected Size InflateByBoxInsets(Size content)`.

- **C2 the right-release flag** (Task 11; read by Task 12) — in `src/Darkraise.Win32UI/Controls/Control.cs`:

  ```csharp
  /// <summary>
  /// True only while <see cref="OnMouseUp"/> runs for a release the router hands this control although the pointer
  /// is over another control (the press armed this control, or it holds capture). A right-click handler raises only
  /// when this is false; left clicks are already filtered by the router.
  /// </summary>
  protected bool ReleaseLandedOutside { get; private set; }

  internal void DispatchMouseUp(MouseButton button, int x, int y, bool landedOutside)
  {
      ReleaseLandedOutside = landedOutside;
      try
      {
          OnMouseUp(button, x, y);
      }
      finally
      {
          ReleaseLandedOutside = false;
      }
  }

  /// <summary>Test seam: runs <see cref="OnMouseUp"/> as the router would for a release that landed inside or outside.</summary>
  protected void MouseUpForTest(MouseButton button, int x, int y, bool landedOutside) =>
      DispatchMouseUp(button, x, y, landedOutside);
  ```

  `InputRouter.HandleMouseUp` calls `target.DispatchMouseUp(button, localX, localY, landedOutside: hit != target)` in place of `target.OnMouseUp(button, localX, localY)`. A direct `OnMouseUp` call reads the flag as false. `PresetThumbnailTile`, the Adjustments tile and `ToolRailView.RailButton` raise their right-click only when `!ReleaseLandedOutside`.

- **`IDismissibleOverlay.CloseNow()`** (Task 8; implemented by `MenuPopup` in Task 8 and `Popover` in Task 9; called by Task 10) — internal interface member with a default no-op body: close at once because the owner window is being destroyed, without the leave animation, the host dismiss callback or the router. **`InputRouter.CloseOverlaysNow()`** (Task 10) — internal; snapshots the open-overlay list, empties it, then calls `CloseNow()` on each, newest first; called only from `Window`'s `WM_DESTROY` before `DisposeContentTree()`.
- **`TextBox.TabMovesFocus(bool shift)`** (Task 4; read by Task 38) — the internal property `TabMovesFocus` becomes this internal method: `shift ? !WantsShiftTabKey : !WantsTabKey`.
- **`Control.InvalidateCountForTest`** (Task 26; read by Task 28, named in Task 41's comment) — `internal int InvalidateCountForTest { get; private set; }`, incremented by every `Invalidate()` call.
- **Breadcrumb slots** (Task 20; Task 44 caches them) — `private List<Slot> ComputeSlots(float available)` keeps laying slots out from x = 0; `CurrentSlots()` is `ComputeSlots(LocalContentBox().Width)`, and the content-box origin is applied at the call sites (`SlotAt`, activation, the overflow `AnchorRect`). After Task 44 every caller goes through `ComputeSlots`, never the uncached `LayOutSlots`.
- **Task 48's inputs:** the plan's first line starts `# Closeout plan 2`; every `**Triage:**` line and every `git commit -m` subject as written in this plan.

## Assumptions (evidence)

- The test runner, the build script and the capture script share one machine-wide cleanup: `tools/test.sh` and `tools/capture.sh` kill every darkraise process started since their run began (`tools/lib.sh`), which is why the plan is sequential (spec, Execution strategy).
- `LocalContentBox()` equals the renderer's content area at rest: `VisualTreeRenderer.ComputeContentArea` (`src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs:733-745`) and `RestingBorderInsets` (`src/Darkraise.Win32UI/Controls/Control.cs:951-960`) both ceil `EffectiveBorderThickness` per edge; the renderer reads `CurrentBoxStyle`, which is `RestingBoxStyle` unless a transition runs (`Control.cs:814`). On a non-box-model control (`SegmentedDateTimeField`, `Breadcrumb`) the resting style is `BoxStyle.Default`, so the box is Padding only, matching the renderer.
- `InputRouter` and `Control`'s internals are invisible to the editor and its tests (`src/Darkraise.Win32UI/Darkraise.Win32UI.csproj:30` grants internals to `Darkraise.Win32UI.Tests` only), so C2's test seam is `protected` and each editor control wraps it in its own internal `*ForTest` seam.
- C2 sets `landedOutside` from `hit != target`, so a release over a hit-visible child of the armed control counts as outside. The three editor controls paint their content and have no hit-visible children (Task 12 reads each).
- An HWND-free `Window` with `SetInputRouterForTest` accepts `SetFocus` and a direct `HandleMessage(WM_DESTROY)` (`FocusVisibleReconcileTests`, `TabForwardingTests`, `WindowFileDropTests.TeardownRevokesFileDrop_AndIsIdempotentAcrossCloseAndDestroy`). The live XP-141 path (a real unowned `WS_POPUP` holding capture at Alt+F4) cannot be reached from a test; Task 10 checks it by hand on the demo.
- UniformGrid (ER-D-T44-a): the spec says the child is aligned in its cell without saying where. Task 5 pins an explicitly sized child to the cell start, as `Grid` (`src/Darkraise.Win32UI/Layout/Grid.cs:214-216`) and `StackLayout` (`StackLayout.cs:164-168`) do. No consumer is affected (`AdjustmentsPanelView.cs:192-212`, `PropertiesPanelView.cs:656`, `LayersPanelView.cs:651`, `PanelLayoutDemos.cs:417-510`, `SettingsView.cs:289`, `OverviewView.cs:51`).
- The ColorPicker swatch: spec 5.2 asks `ColorSwatchButton.Active` to call `RequestHostLayout()`, but `ColorSwatchButton.MeasureOverride` returns `Diameter` whatever the border is (`ColorPickerParts.cs:364-365`), so the relayout would re-measure to the same size. Task 22 leaves the setter alone (YAGNI); a future inset-aware swatch measure would add the call with it.
- RichTooltip (ER-T04-4, ER-FR-04): `ThemeTokens.FontWeightBold` is the constant 600 for every theme (`ThemeManager.cs:436`) and `ThemePreset` has the single member `Default` (`ThemePreset.cs:8-12`), so only the density half of "follows theme and density" can fail today; Task 3 re-reads the weight too and pins the density half (`SpacingSm` Compact 7, Comfortable 8, Spacious 9, `DensityMetrics.cs:96-118`).
- FilterChipGroup (NEW-2): recomputing the tab stop on an enabled change alone would keep choosing a disabled selected chip, so Task 6 also stops a disabled chip from being the stop.
- Textarea (ERR-53): its measure counts the border through its own `Border` constant, so `InflateByBoxInsets` would count it twice; Task 25 adds Padding directly. Paint already insets the border twice, so every press was 1 px off even at zero Padding; Task 25 makes hit sites read the box paint reads.
- ListBox (ERR-47): plain rows already paint inside `contentArea` (`ListBox.cs:466-530`); hit-testing, row geometry, `ViewHeight` and measure ignore Padding, and the hover index uses its own formula without the border (`ListBox.cs:690`). `ShowBorder` is an auto-property that never rebuilds the box style (`ListBox.cs:156`); Task 24 gives it the boolean-toggle contract because the content box now reads that style.
- Slider (ERR-52): a bounded length axis keeps returning the offer (inflating the offer would overflow the parent); only the minimum and the unbounded default grow by the insets (Task 19).
- HotkeyRecorder (PC-21-13): `HotkeyRecorder.KeyDown` never compares `now` with the first stroke's time; only `Tick` enforces `SecondStrokeTimeout` (`HotkeyRecorder.cs:85-123`, `:148-157`), so a late second stroke before a frame tick joins the first chord. Task 36 fixes it test-first (`fix(hotkey)`); its "ChordRequired plus Sequence" sub-case is unreachable (`HotkeyInputMode` is a plain enum, `HotkeyInputMode.cs:4-14`, and a mode change cancels a recording) and closes.
- XP-156-2: the 0x0A branch lives in the static `EditSubclassProc`, keyed by a real EDIT HWND (`TextBox.cs:19`, `:813`), outside the `AutomationWindows` exception; Task 38 extracts the decision into `TextBox.SwallowsEditChar(int)`, the pattern the file already uses for `HandleEnterKeyDown`.
- XP-92-8: German integer text equals the invariant culture's, so Task 39 runs `BindableInt` under a de-DE clone with a different minus sign, which goes red if either path reads the current culture (`DramlSetter.cs:38`, `:156`).
- PC-22-7: `FileBrowserLogic` is an `internal static class` (`src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs:58`), so removing `CollapseBreadcrumb` changes no public surface; nothing in darkfoto or the modder calls it (`rg CollapseBreadcrumb ../darkfoto ../darkraise-modder`, 2026-10-18, no hits).
- XP-155-1: the write in `InputRouter.HandleEnter` is not redundant, because `TextBox.HandleEnterKey` (`TextBox.cs:589`) reaches `HandleEnter` without `HandleKeyDown`; Task 41 keeps it and gives its reason.
- XP-92-9: the original list of "two long doc crefs" is lost (row 92's source ledger was deleted); the only fully qualified long crefs spec 5 wrote are the four `ThemeRenderer.MeasureText(...)` crefs (`Slider.cs:302, 415, 1142`, `CascadeSelect.cs:180`, git blame `e86c0696`), which the spec 5 Fable review names (`docs/superpowers/notes/2026-10-11-cross-platform-5-fable-review.md` item 18); Task 40 shortens all four.
- Task 48 closes on Part A's own follow-ups lines the trivial close items of other areas (ER-T05-2, ER-T18-2, ER-T42-2, ER-D-T44-b), and leaves ER-T01-4, ER-T05-3 and ER-T58-6 to closeout plan 4 and Part C sub-items (XP-92-1, XP-92-3, XP-92-7, XP-157-1, XP-20-2, XP-34-2, XP-34-3, XP-118-m1, XP-118-m3, XP-118-d1, XP-136-m1) to closeout plan 5.
- The closeout register's `check` fails today with one error, the Covers-cell limitation recorded as its row 21 (`register check`, 2026-10-18); Task 48 expects exactly that error there.
- Found while drafting, outside Part A's items and filed as closeout register rows rather than built here: the single-line `TextBox` ignores its border and Padding in HWND-mode paint and `CharIndexFromPoint` (`TextBox.cs:1141`, `:1483`); `ImageView.MeasureOverride` applies the image aspect to the outer box, ignoring Padding (`ImageView.cs:573-581`); the public `TreeView.SelectedNodes` hands out its internal list (`TreeView.Selection.cs:15`).
- Every red step's expected failure was reasoned from the source at master `b9214727` (2026-10-18), not run: no task was built during planning. A task whose Step 2 does not fail as stated stops and reports, rather than adjusting the test to fail.
- The Execution line names `subagent` although only one task is heavy, which `plan-lint` may dispute: `CLAUDE.md` ("Plans are executed subagent-driven") and spec section 13 require it.

## Task index

1. NumberInput and ScrubField end an edit on disable and ignore horizontal scroll
2. A replaced Collapsible summary control gets its flags back
3. RichTooltip wraps a long title and reads its theme values at each open
4. TextBox gates Shift+Tab on WantsShiftTabKey
5. UniformGridLayout keeps an explicit Width or Height at the cell start
6. FilterChipGroup moves its tab stop when a chip's enabled state changes
7. Slider stop mode draws a BorderSubtle hairline around the track (OC-1)
8. IDismissibleOverlay.CloseNow, and a MenuPopup chain that disposes at once
9. Popover closes at once through CloseNow
10. Window WM_DESTROY closes every open overlay before disposing its content
11. The router tells a release whether it landed on the armed control (Contract C2)
12. The editor's tiles and rail slots ignore a right release that landed elsewhere
13. Add Control.LocalContentBox
14. AvatarGroup hit-tests and arranges inside Padding
15. Pagination hovers and measures inside Padding
16. ToggleSwitch hit gate and measure inside Padding
17. SegmentedControl paints, hits and measures inside Padding
18. SegmentedDateTimeField hits and measures inside Padding
19. Slider maps presses and measures inside Padding
20. Breadcrumb lays out, hits and measures inside Padding
21. CodeDisplay input layout and measure read the content box
22. ColorPicker parts map the pointer inside the content box
23. ImageView zoom anchor and CanPan read the content box
24. ListBox rows, hit-testing and measure read the content box
25. Textarea hit-testing, EDIT size and measure read the content box
26. Repaint seam, NumberInput bound setters, plain ScrubField states
27. ColorSpectrum gradient layers and the vertical origin notch
28. Collapsible header setters at runtime
29. RichTooltip wrapping height and Kbd cap size
30. TreeView drag hooks with overflow, checkboxes and an off-row pointer
31. FilterChip spinner ticks and FilterChipGroup arrows and events
32. Highlight span edge cases and the camel-case hump bonus
33. RangeSlider degenerate ranges, vertical input, ticks and Shift steps
34. CommandPalette session failures, Dispose and the placeholder
35. Breadcrumb overflow, SplitButton clicks and the Button latch
36. HotkeyRecorder late second stroke (defect) and sequence and input edge cases
37. Key-up yield in the window procedure and dialog keys through a real Drawer
38. Ctrl+Enter line-feed swallow through an EDIT-free seam
39. BindableInt culture and TabCollection Count
40. Correct the Slider, RichTooltip and key-routing docs
41. Correct stale prose and add the missing why-comments
42. Drop dead code and dispose the ModalDialog test locals
43. Tidy the TreeView drag-drop helpers
44. Cache the Breadcrumb slots
45. Share the RangeSlider bubble anchors
46. Remove the forwarders and split the test seams from production
47. Reject a non-subsequence before the fuzzy-match table
48. Close the Part A register rows

---

### Task 1: NumberInput and ScrubField end an edit on disable and ignore horizontal scroll

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NumberInput.cs:282-292` (wheel), `:382-389` (add two overrides after `ArrangeOverride`)
- Modify: `src/Darkraise.Win32UI/Controls/ScrubField.cs:363-368` (`OnDisabled`), `:407-416` (wheel)
- Test: `tests/Darkraise.Win32UI.Tests/NumberInputInteractionTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/ScrubFieldTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `ER-T01-2, ER-T01-3`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 1 = 3

Disable means cancel, as Esc does: the value and text go back to the snapshot taken when the field gained focus, and the field gives up focus, so a later blur cannot commit the typed text. `Control.Enabled` calls `OnDisabled()` and then `OnEnabledChanged()` (`Control.cs:420-422`); NumberInput gains both overrides, and ScrubField's existing `OnDisabled` (which already calls `base.OnDisabled()` first) also ends its edit mode for the case with no router. A horizontal scroll (tilt wheel, touchpad) returns `false` so it falls through to a scroller behind the field.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/NumberInputInteractionTests.cs`, add these three tests directly after `Wheel_MultiNotch_BatchesIntoOneStep` (it ends just before the `// ── (d) Repeat (NumberInputStepper standalone) ──` comment):

```csharp
    [Fact]
    public void Wheel_Horizontal_IsIgnored_EvenWhenFocused()
    {
        var ni = new NumberInput { Value = 5, Step1 = 1 };
        ni.InputBox.OnGotFocus();

        Assert.False(ni.HandleScroll(NativeConstants.WHEEL_DELTA, horizontal: true));
        Assert.Equal(5d, ni.Value);
    }

    // ── Disable mid-edit (ER-T01-2): cancel, never commit ──

    [Fact]
    public void DisablingMidEdit_RestoresTheStartValue_DisablesTheField_AndGivesUpFocus()
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var ni = new NumberInput { Value = 10 };
        window.Add(ni);
        ni.Focus();
        Assert.Same(ni.InputBox, router.FocusedControl); // precondition: the edit holds focus
        ni.InputBox.Text = "42";

        ni.Enabled = false;

        Assert.Null(router.FocusedControl);
        Assert.Equal(10d, ni.Value);
        Assert.Equal("10", ni.Text);
        Assert.False(ni.InputBox.Enabled);

        ni.Enabled = true;
        Assert.True(ni.InputBox.Enabled);
    }

    [Fact]
    public void ABlurAfterDisablingMidEdit_DoesNotCommitTheTypedText()
    {
        var ni = new NumberInput { Value = 10 };
        ni.InputBox.OnGotFocus();
        ni.InputBox.Text = "42";

        ni.Enabled = false;
        ni.InputBox.OnLostFocus();

        Assert.Equal(10d, ni.Value);
        Assert.Equal("10", ni.Text);
    }
```

In `tests/Darkraise.Win32UI.Tests/ScrubFieldTests.cs`, add these two tests directly after `TheWheelStepsOnlyWhileTheFieldHasFocus` (before the `// ── Paint ──` comment):

```csharp
    [Fact]
    public void AHorizontalScrollIsIgnored_InDisplayStateAndWhileEditing()
    {
        var field = NewField();
        IScrollable scrollable = field;
        field.IsFocused = true;

        Assert.False(scrollable.HandleScroll(120, horizontal: true));
        Assert.Equal(50, field.Value);

        field.KeyDownForTest(VirtualKeys.F2, shift: false);
        field.InputBox.OnGotFocus();

        Assert.False(scrollable.HandleScroll(120, horizontal: true));
        Assert.Equal(50, field.Value);
    }

    [Fact]
    public void DisablingTheFieldMidEdit_CancelsTheEdit_AndGivesUpFocus()
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var field = NewField();
        window.Add(field);
        var log = Log(field);
        field.KeyDownForTest(VirtualKeys.F2, shift: false);
        Assert.Same(field.InputBox, router.FocusedControl); // precondition: the edit took focus
        field.InputBox.Text = "75";

        field.Enabled = false;

        Assert.False(field.IsEditing);
        Assert.False(field.InputBox.Visible);
        Assert.False(field.InputBox.IsHitTestVisible);
        Assert.False(field.InputBox.Enabled);
        Assert.Null(router.FocusedControl);
        Assert.Equal(50, field.Value);
        Assert.Equal("50", field.Text);
        Assert.Empty(log);
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui NumberInputInteractionTests` and `tools/test.sh --project win32ui ScrubFieldTests`

Expected: FAIL in five tests. `Wheel_Horizontal_IsIgnored_EvenWhenFocused` and `AHorizontalScrollIsIgnored_InDisplayStateAndWhileEditing` fail on `Assert.False` (the horizontal scroll stepped the value). `DisablingMidEdit_RestoresTheStartValue_DisablesTheField_AndGivesUpFocus` fails on `Assert.Null(router.FocusedControl)` (the text box keeps focus). `ABlurAfterDisablingMidEdit_DoesNotCommitTheTypedText` fails with expected 10, actual 42 (the blur committed). `DisablingTheFieldMidEdit_CancelsTheEdit_AndGivesUpFocus` fails on `Assert.False(field.IsEditing)`. Every other test in both classes passes.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/NumberInput.cs`, replace the `HandleScroll` method and its doc comment (lines 282-290) with:

```csharp
    /// <summary>decision 3: mouse wheel steps only while the field holds focus (focus-gate — never
    /// change values under a scrolling pointer); multiple notches in one message batch into one step.
    /// A horizontal scroll (tilt wheel, touchpad) never steps: it falls through to the scroller behind.</summary>
    internal bool HandleScroll(int delta, bool horizontal)
    {
        if (horizontal || !_fieldFocused)
            return false;
        Step(Step1 * delta / NativeConstants.WHEEL_DELTA);
        return true;
    }
```

In the same file, directly after `ArrangeOverride` (which ends at line 389 with `base.ArrangeOverride(bounds);` and `}`), insert:

```csharp

    /// <summary>
    /// Disabling mid-edit cancels the edit, as Esc does: the value and text go back to where the edit started, and the
    /// field gives up focus, so a disabled field neither takes more keys nor commits what was typed on a later blur.
    /// </summary>
    protected override void OnDisabled()
    {
        base.OnDisabled();
        if (!_fieldFocused)
            return;
        RestoreSnapshot();
        if ((OwnerWindow ?? FindOwnerWindow())?.InputRouter is { } router && ReferenceEquals(router.FocusedControl, _input))
            router.SetFocus(null);
    }

    protected override void OnEnabledChanged()
    {
        base.OnEnabledChanged();
        _input.Enabled = Enabled;
        _stepper.Enabled = Enabled;
    }
```

In `src/Darkraise.Win32UI/Controls/ScrubField.cs`, replace `OnDisabled` (lines 363-368) with:

```csharp
    protected override void OnDisabled()
    {
        base.OnDisabled();
        CancelScrub();
        _armed = false;
        EndEdit(refocus: false);
    }
```

In the same file, replace the `IScrollable.HandleScroll` re-implementation (lines 407-416, the comment line stays) with:

```csharp
    // Re-implemented: NumberInput gates the wheel on its text box's focus, which display state never has.
    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (horizontal)
            return false;
        if (_editing)
            return HandleScroll(delta, horizontal);
        if (!IsFocused || !Enabled)
            return false;
        StepBy(Step1 * delta / NativeConstants.WHEEL_DELTA);
        return true;
    }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui NumberInput` (covers `NumberInputTests`, `NumberInputInteractionTests`, `NumberInputFormatTests`) and `tools/test.sh --project win32ui ScrubField` (covers `ScrubFieldTests`, `ScrubFieldBuilderTests`).

Expected: PASS, no failures. Then `tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/NumberInput.cs src/Darkraise.Win32UI/Controls/ScrubField.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NumberInput.cs src/Darkraise.Win32UI/Controls/ScrubField.cs tests/Darkraise.Win32UI.Tests/NumberInputInteractionTests.cs tests/Darkraise.Win32UI.Tests/ScrubFieldTests.cs
git add src/Darkraise.Win32UI/Controls/NumberInput.cs src/Darkraise.Win32UI/Controls/ScrubField.cs tests/Darkraise.Win32UI.Tests/NumberInputInteractionTests.cs tests/Darkraise.Win32UI.Tests/ScrubFieldTests.cs
git commit -m "fix(numberinput): end edit on disable, no hscroll"
```

### Task 2: A replaced Collapsible summary control gets its flags back

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Collapsible.cs:157-187`
- Test: `tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `ER-T03-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

The setter records the control's `Visible`, `IsHitTestVisible` and `IsHitTestTransparent` when it takes it, and puts all three back when the control is replaced or cleared. Today it only resets `IsHitTestTransparent` to `false`.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs`, add this test directly after `APressOnAChildOfTheSummaryContent_ReachesTheHeader_AndReplacingTheContentClearsTheFlag`:

```csharp
    [Fact]
    public void ReplacingTheSummaryContent_HandsTheOldControlBackAsItWasGiven()
    {
        var pane = new Collapsible { Title = "Color" }; // open, so the summary content is hidden
        var first = new Probe(10, 10);
        var keptOff = new Probe(10, 10) { IsHitTestVisible = false, Visible = false };

        pane.HeaderSummaryContent = first;
        Assert.False(first.Visible);
        Assert.False(first.IsHitTestVisible);

        pane.HeaderSummaryContent = keptOff;
        Assert.True(first.Visible);
        Assert.True(first.IsHitTestVisible);
        Assert.False(first.IsHitTestTransparent);

        pane.IsOpen = false;
        Assert.True(keptOff.Visible); // shown while collapsed

        pane.HeaderSummaryContent = null;
        Assert.False(keptOff.Visible);
        Assert.False(keptOff.IsHitTestVisible);
        Assert.False(keptOff.IsHitTestTransparent);
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui CollapsibleSummaryTests`

Expected: FAIL in `ReplacingTheSummaryContent_HandsTheOldControlBackAsItWasGiven` at `Assert.True(first.Visible)`: the replaced control is still hidden. Every other test passes.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Collapsible.cs`, replace lines 157-187 (from `private Control? _headerSummaryContent;` through the closing brace of the `HeaderSummaryContent` property) with:

```csharp
    private Control? _headerSummaryContent;
    private bool _summaryWasVisible;
    private bool _summaryWasHitTestVisible;
    private bool _summaryWasHitTestTransparent;

    /// <summary>
    /// A control shown in place of <see cref="HeaderSummary"/> (a swatch, a chip), seated at the trailing end of the
    /// header inboard of <see cref="HeaderActions"/>, visible only while collapsed. Display only: it is made
    /// hit-test-transparent, so a press on it toggles the header like any other press on the strip. Replacing or
    /// clearing it hands the old control back with the visibility and hit-test flags it had when it was set.
    /// </summary>
    public Control? HeaderSummaryContent
    {
        get => _headerSummaryContent;
        set
        {
            if (ReferenceEquals(_headerSummaryContent, value))
                return;
            if (_headerSummaryContent is { } old)
            {
                Remove(old);
                old.IsHitTestTransparent = _summaryWasHitTestTransparent;
                old.IsHitTestVisible = _summaryWasHitTestVisible;
                old.Visible = _summaryWasVisible;
            }
            _headerSummaryContent = value;
            if (value is not null)
            {
                _summaryWasVisible = value.Visible;
                _summaryWasHitTestVisible = value.IsHitTestVisible;
                _summaryWasHitTestTransparent = value.IsHitTestTransparent;
                value.IsHitTestVisible = false;
                value.IsHitTestTransparent = true;
                value.Visible = !_isOpen;
                Add(value);
            }
            RequestHostLayout();
            Invalidate();
        }
    }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui Collapsible`

Expected: PASS (every `Collapsible*` test class). `tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Collapsible.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Collapsible.cs tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs
git add src/Darkraise.Win32UI/Controls/Collapsible.cs tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs
git commit -m "fix(collapsible): restore replaced summary flags"
```

### Task 3: RichTooltip wraps a long title and reads its theme values at each open

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/RichTooltip.cs` (whole file, 86 lines)
- Test: `tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `ER-T04-3, ER-T04-4, ER-FR-04`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

`Attach` now returns a private `Tooltip` subclass that re-reads the insets (`SpacingSm`), the content width and the title's bold weight from `ThemeManager.Current` before every open (`Popover.Open` is `protected virtual`) and on every theme change, so a density change after attach reaches the next showing. The title `Label` gets `Wrap = true`. The return type stays `Tooltip`.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs`, add these tests at the end of the class (after `TheContentFillsTheWidthInsideTheInsets`):

```csharp
    [Fact]
    public void ALongTitleWrapsWithinTheContentWidth()
    {
        var tip = RichTooltip.Attach(new Button(), "Healing Brush that blends sampled texture into the target area", "J");
        var shortTip = RichTooltip.Attach(new Button(), "Healing Brush", "J");

        var header = Assert.IsType<DockPanel>(Root(tip).Children[0]);
        var title = Assert.Single(header.Children.OfType<Label>());
        Assert.True(title.Wrap);
        var size = tip.MeasurePopupContentForTest();
        Assert.Equal(RichTooltip.Width, size.Width);
        Assert.True(size.Height > shortTip.MeasurePopupContentForTest().Height, "a wrapped title takes a second line");
    }

    [Theory]
    [InlineData(Density.Compact)]
    [InlineData(Density.Spacious)]
    public void InsetsAndContentWidthFollowADensityChangeMadeAfterAttach(Density density)
    {
        var tip = RichTooltip.Attach(new Button(), "Move", "V");
        tip.HwndFreeOpenForTest = true;
        int before = ThemeManager.Current.SpacingSm;
        try
        {
            ThemeManager.SetDensity(density);
            int spacing = ThemeManager.Current.SpacingSm;
            Assert.NotEqual(before, spacing); // precondition: the density step changes the token

            tip.IsOpen = true;

            Assert.Equal(IntPtr.Zero, tip.Handle);
            Assert.Equal(new Padding(spacing), tip.ContentInsets);
            Assert.Equal(RichTooltip.Width - 2 * spacing, Root(tip).Width);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui RichTooltipTests`

Expected: FAIL in `ALongTitleWrapsWithinTheContentWidth` at `Assert.True(title.Wrap)`, and in both rows of `InsetsAndContentWidthFollowADensityChangeMadeAfterAttach` at the `ContentInsets` assertion (expected the new density's `SpacingSm`, actual the Comfortable value 8 read at attach). The five existing tests pass.

- [ ] **Step 3: Implement**

Replace the whole of `src/Darkraise.Win32UI/Controls/RichTooltip.cs` with:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Fills a plain <see cref="Tooltip"/> with a richer layout: a bold title with an optional shortcut chip, one line of
/// description and an optional illustration, at a fixed width. The tooltip keeps its own dwell, cursor anchoring,
/// warm chain and dismissal; this only builds what it shows.
/// </summary>
public static class RichTooltip
{
    /// <summary>The popup's outer width, insets included.</summary>
    public const int Width = 264;

    /// <summary>Attaches a rich tooltip to <paramref name="target"/> and returns it; the caller keeps the reference
    /// to retarget or detach it, exactly as with a plain <see cref="Tooltip"/>.</summary>
    public static Tooltip Attach(
        Control target,
        string title,
        string? shortcut = null,
        string? description = null,
        Control? illustration = null
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(title);

        var titleLabel = new Label
        {
            Text = title,
            FontSizeKind = FontSize.Sm,
            Wrap = true,
        };
        var tip = new RichTip(BuildContent(titleLabel, shortcut, description, illustration), titleLabel);
        tip.Target = target;
        return tip;
    }

    private static StackPanel BuildContent(Label title, string? shortcut, string? description, Control? illustration)
    {
        var root = new StackPanel { Gap = StackGap.Xs };

        var header = new DockPanel();
        if (!string.IsNullOrEmpty(shortcut))
        {
            var chip = new Kbd { Text = shortcut, Size = Kbd.KbdSize.Sm };
            header.Add(chip);
            header.SetDock(chip, DockPosition.Right);
        }
        header.Add(title);
        root.Add(header);

        if (!string.IsNullOrEmpty(description))
            root.Add(
                new Label
                {
                    Text = description,
                    FontSizeKind = FontSize.Sm,
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                }
            );

        if (illustration is not null)
            root.Add(illustration);

        return root;
    }

    /// <summary>
    /// The insets, the content width and the title weight come from the theme, so they are read again before every
    /// open and on every theme change: a density switch after <see cref="Attach"/> reaches the next showing.
    /// </summary>
    private sealed class RichTip : Tooltip
    {
        private readonly StackPanel _root;
        private readonly Label _title;

        public RichTip(StackPanel root, Label title)
        {
            _root = root;
            _title = title;
            MaxWidth = RichTooltip.Width;
            Content = root;
            ApplyTokens();
        }

        protected override void Open()
        {
            ApplyTokens();
            base.Open();
        }

        protected internal override void OnThemeChanged()
        {
            ApplyTokens();
            base.OnThemeChanged();
        }

        private void ApplyTokens()
        {
            var tokens = ThemeManager.Current;
            var insets = new Padding(tokens.SpacingSm);
            ContentInsets = insets;
            _root.Width = RichTooltip.Width - insets.Horizontal;
            _title.FontWeight = tokens.FontWeightBold;
        }
    }
}
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui Tooltip` (covers `RichTooltipTests` and the plain tooltip classes)

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/RichTooltip.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/RichTooltip.cs tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
git add src/Darkraise.Win32UI/Controls/RichTooltip.cs tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
git commit -m "fix(richtooltip): wrap the title, follow the theme"
```

### Task 4: TextBox gates Shift+Tab on WantsShiftTabKey

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs:124-132`, `:199`, `:251`
- Test: `tests/Darkraise.Win32UI.Tests/TabForwardingTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing (the internal `TabMovesFocus` property becomes the internal method `TabMovesFocus(bool shift)`; its only callers are in `TextBox.cs` and `TabForwardingTests.cs`)

**Triage:** `ER-T18-1, ER-D-T18`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

`InputRouter.HandleTabKey` already honours `WantsShiftTabKey` (`InputRouter.cs:609`); the native EDIT's subclass proc gates both Tab and Shift+Tab on `WantsTabKey` alone, so a field that keeps Tab but yields Shift+Tab has Shift+Tab swallowed by the EDIT. Step 1 turns the gate into a method that takes the Shift state but keeps today's answer, so the new test runs and fails for the real reason; Step 3 fixes the answer.

- [ ] **Step 1: Write the failing test (and give the gate its Shift input)**

In `src/Darkraise.Win32UI/Controls/TextBox.cs`, replace line 132:

```csharp
    internal bool TabMovesFocus => !WantsTabKey;
```

with (behaviour unchanged for now):

```csharp
    internal bool TabMovesFocus(bool shift) => !WantsTabKey;
```

Replace line 199:

```csharp
            else if (vk == VkTab && owner.TabMovesFocus)
```

with:

```csharp
            else if (vk == VkTab && owner.TabMovesFocus(InputState.IsKeyDown(VkShift)))
```

Replace line 251:

```csharp
            else if (ch == VkTab && charOwner.TabMovesFocus)
```

with:

```csharp
            else if (ch == VkTab && charOwner.TabMovesFocus(InputState.IsKeyDown(VkShift)))
```

In `tests/Darkraise.Win32UI.Tests/TabForwardingTests.cs`:

- line 121: `Assert.True(probe.TabMovesFocus);` becomes `Assert.True(probe.TabMovesFocus(shift: false));`
- line 130: `Assert.False(editor.TabMovesFocus);` becomes `Assert.False(editor.TabMovesFocus(shift: false));`
- line 136: `Assert.True(new TextBox().TabMovesFocus);` becomes `Assert.True(new TextBox().TabMovesFocus(shift: false));`

Add this nested class directly after `TabHungryBox` (after line 41):

```csharp

    /// <summary>Keeps Tab for its own use but yields Shift+Tab, the split <see cref="Control.WantsShiftTabKey"/> exists for.</summary>
    private sealed class ShiftTabYieldingBox : TextBox
    {
        protected internal override bool WantsTabKey => true;

        protected internal override bool WantsShiftTabKey => false;
    }
```

Add this test directly after `WantsTabKeyEditor_KeepsTab_NoForward_NoCharSwallow`:

```csharp
    [Fact]
    public void AnEditorThatKeepsTabButYieldsShiftTab_ForwardsOnlyShiftTab()
    {
        var editor = new ShiftTabYieldingBox();

        Assert.False(editor.TabMovesFocus(shift: false)); // Tab stays with the EDIT
        Assert.True(editor.TabMovesFocus(shift: true)); // Shift+Tab goes to the router
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui TabForwardingTests`

Expected: FAIL in `AnEditorThatKeepsTabButYieldsShiftTab_ForwardsOnlyShiftTab` at `Assert.True(editor.TabMovesFocus(shift: true))`: the gate reads `WantsTabKey` for Shift+Tab. Every other test passes.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/TextBox.cs`, replace the doc comment and the method (lines 124-132) with:

```csharp
    /// <summary>
    /// When true, Tab (or Shift+Tab when <paramref name="shift"/>) is yielded to focus navigation: a key-down
    /// forwards it to <see cref="InputRouter.HandleTabKey"/> (moving focus off the field) and the resulting 0x09
    /// <c>WM_CHAR</c> is swallowed so a multi-line <see cref="Textarea"/> never inserts a literal tab. An editor that
    /// keeps the key for its own use (<see cref="Control.WantsTabKey"/> for Tab, <see cref="Control.WantsShiftTabKey"/>
    /// for Shift+Tab, e.g. a hosted DataGrid cell editor indenting) yields nothing — the key stays with the native EDIT.
    /// Extracted like <see cref="EnterSubmits"/> so the gate is exercisable without a live EDIT.
    /// </summary>
    internal bool TabMovesFocus(bool shift) => shift ? !WantsShiftTabKey : !WantsTabKey;
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui TabForwardingTests` and `tools/test.sh --project win32ui TextBox`

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/TextBox.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/TabForwardingTests.cs
git add src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/TabForwardingTests.cs
git commit -m "fix(textbox): gate Shift+Tab on WantsShiftTabKey"
```

### Task 5: UniformGridLayout keeps an explicit Width or Height at the cell start

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/UniformGridLayout.cs:109-137`
- Test: `tests/Darkraise.Win32UI.Tests/UniformGridLayoutTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `ER-D-T44-a`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

On an axis where the child has an explicit size, the child keeps its measured size (capped at the cell) and sits at the cell's start; an axis without one still fills the cell. The start position matches the framework's other layouts, which pin an explicit cross size to the cell start (`Grid.cs:214-216`, `StackLayout.cs:164-168`). No consumer is affected today: the editor's adjustment tiles set `Height` but their grid is arranged at its measured height (equal to the tile height), and no sample grid child sets a size (`PanelLayoutDemos.cs:417-510`, `SettingsView.cs:289`, `OverviewView.cs:51`).

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/UniformGridLayoutTests.cs`, add this test directly after `Arrange_CellWidthZero_PreservesNearSquareDefault`:

```csharp
    [Fact]
    public void Arrange_AnExplicitSizeBeatsTheStretch_AtTheCellStart_AndCappedAtIt()
    {
        var grid = new UniformGridLayout { Columns = 3 };
        var tall = new TestControl(0, 40) { Height = 40 };
        var narrow = new TestControl(60, 0) { Width = 60 };
        var tooWide = new TestControl(150, 0) { Width = 150 };

        grid.Arrange([tall, narrow, tooWide], new Rectangle(0, 0, 300, 100), Padding.Zero);

        // Three 100 x 100 cells. Only the explicit axis keeps its size; the other still fills the cell.
        Assert.Equal(new Rectangle(0, 0, 100, 40), tall.ArrangedBounds);
        Assert.Equal(new Rectangle(100, 0, 60, 100), narrow.ArrangedBounds);
        Assert.Equal(new Rectangle(200, 0, 100, 100), tooWide.ArrangedBounds);
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui UniformGridLayoutTests`

Expected: FAIL in `Arrange_AnExplicitSizeBeatsTheStretch_AtTheCellStart_AndCappedAtIt`: expected `Rectangle { X = 0, Y = 0, Width = 100, Height = 40 }`, actual `Rectangle { X = 0, Y = 0, Width = 100, Height = 100 }`. The other tests pass.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Layout/UniformGridLayout.cs`, replace the `Arrange` method (lines 109-137) with:

```csharp
    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        int contentW = Math.Max(bounds.Width - padding.Horizontal, 0);
        var (rows, cols) = Resolve(CountVisible(children), contentW);

        int contentH = Math.Max(bounds.Height - padding.Vertical, 0);
        int cellW = cols > 0 ? (contentW - HSpacing * (cols - 1)) / cols : contentW;
        int cellH = rows > 0 ? (contentH - VSpacing * (rows - 1)) / rows : contentH;
        if (cellW < 0)
            cellW = 0;
        if (cellH < 0)
            cellH = 0;

        int index = Math.Max(FirstColumn, 0);
        foreach (var child in children)
        {
            if (!child.Visible)
                continue;

            int row = index / cols;
            int col = index % cols;
            index++;

            int cellX = bounds.X + padding.Left + col * (cellW + HSpacing);
            int cellY = bounds.Y + padding.Top + row * (cellH + VSpacing);

            var cell = MarginMath.Deflate(new Rectangle(cellX, cellY, cellW, cellH), child.Margin);
            child.ArrangeOverride(child.HasExplicitWidth || child.HasExplicitHeight ? AlignInCell(child, cell) : cell);
        }
    }

    /// <summary>
    /// Explicit Width/Height beats the stretch: that axis keeps the child's measured size, capped at the cell, at the
    /// cell's start, as Grid and StackLayout place it. An axis without one fills the cell.
    /// </summary>
    private static Rectangle AlignInCell(Controls.Control child, Rectangle cell)
    {
        var desired = child.Measure(new Size(cell.Width, cell.Height));
        int w = child.HasExplicitWidth ? Math.Min(desired.Width, cell.Width) : cell.Width;
        int h = child.HasExplicitHeight ? Math.Min(desired.Height, cell.Height) : cell.Height;
        return new Rectangle(cell.X, cell.Y, w, h);
    }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui UniformGrid` and `tools/test.sh --project editor AdjustmentsPanelViewTests` (the editor's tile grid, `AdjustmentsPanelViewTests` checks every tile keeps `EditorMetrics.AdjustmentTileHeight`).

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Layout/UniformGridLayout.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Layout/UniformGridLayout.cs tests/Darkraise.Win32UI.Tests/UniformGridLayoutTests.cs
git add src/Darkraise.Win32UI/Layout/UniformGridLayout.cs tests/Darkraise.Win32UI.Tests/UniformGridLayoutTests.cs
git commit -m "fix(layout): keep explicit sizes in UniformGrid"
```

### Task 6: FilterChipGroup moves its tab stop when a chip's enabled state changes

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/FilterChip.cs:196-197` (add an internal event and an override after `RemoveRequested`)
- Modify: `src/Darkraise.Win32UI/Controls/FilterChipGroup.cs:64`, `:93-94`, `:160`
- Test: `tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing (`FilterChip.EnabledChanged` is internal and used only by `FilterChipGroup`)

**Triage:** `NEW-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

In single selection the tab stop is now the selected chip only while it is enabled, otherwise the first enabled chip, and it is recomputed whenever a chip's `Enabled` changes. Today `UpdateTabStops` (`FilterChipGroup.cs:160`) picks `SelectedChip` even when it is disabled, and runs only on add, remove or select.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs`, add this test directly after `OnlyTheSelectedChipIsATabStop`:

```csharp
    [Fact]
    public void DisablingTheTabStopChip_MovesTheStopToTheFirstEnabledChip_AndEnablingItMovesItBack()
    {
        var (_, a, b, c) = Choice();

        a.Enabled = false;

        Assert.False(a.Focusable);
        Assert.True(b.Focusable);
        Assert.False(c.Focusable);
        Assert.True(a.IsSelected); // disabling moves the tab stop, not the selection

        a.Enabled = true;

        Assert.True(a.Focusable);
        Assert.False(b.Focusable);
        Assert.False(c.Focusable);
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui FilterChipGroupTests`

Expected: FAIL in `DisablingTheTabStopChip_MovesTheStopToTheFirstEnabledChip_AndEnablingItMovesItBack` at `Assert.False(a.Focusable)`: the disabled chip is still the group's only tab stop. The other tests pass.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/FilterChip.cs`, directly after line 197 (`public event Action? RemoveRequested;`), insert:

```csharp

    /// <summary>Raised after <see cref="Control.Enabled"/> changes, so a single-selection group can move its tab stop.</summary>
    internal event Action? EnabledChanged;

    /// <inheritdoc />
    protected override void OnEnabledChanged()
    {
        base.OnEnabledChanged();
        EnabledChanged?.Invoke();
    }
```

In `src/Darkraise.Win32UI/Controls/FilterChipGroup.cs`:

In `AddChip`, directly after line 64 (`chip.SelectedChanged += handler;`), insert:

```csharp
        chip.EnabledChanged += UpdateTabStops;
```

In `RemoveChip`, replace lines 93-94:

```csharp
        if (_handlers.Remove(chip, out var handler))
            chip.SelectedChanged -= handler;
```

with:

```csharp
        if (_handlers.Remove(chip, out var handler))
            chip.SelectedChanged -= handler;
        chip.EnabledChanged -= UpdateTabStops;
```

In `UpdateTabStops`, replace line 160:

```csharp
        var stop = SelectedChip ?? _chips.FirstOrDefault(chip => chip.Enabled);
```

with:

```csharp
        var stop = SelectedChip is { Enabled: true } selected ? selected : _chips.FirstOrDefault(chip => chip.Enabled);
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui FilterChip` (covers `FilterChipTests` and `FilterChipGroupTests`)

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/FilterChip.cs src/Darkraise.Win32UI/Controls/FilterChipGroup.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/FilterChip.cs src/Darkraise.Win32UI/Controls/FilterChipGroup.cs tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs
git add src/Darkraise.Win32UI/Controls/FilterChip.cs src/Darkraise.Win32UI/Controls/FilterChipGroup.cs tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs
git commit -m "fix(filterchip): move tab stop off disabled chips"
```

### Task 7: Slider stop mode draws a BorderSubtle hairline around the track (OC-1)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Slider.cs:530-541` (horizontal stops branch), `:603-614` (vertical stops branch), plus one new private method after `PaintTrackAndThumbVertical`
- Modify: `docs/win32ui/design/range-pickers.md:30-31` (Slider, Anatomy: a new bullet after **Fill**)
- Test: `tests/Darkraise.Win32UI.Tests/SliderTrackStopsTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `ER-T05-1` (owner call OC-1)

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

Only a `TrackStops` track gets the hairline; the plain rail keeps no border. `DrawRoundedRect` strokes inside its bounds (`IDrawingContext.cs:128-131`, `Direct2DDrawingContext.cs:499-512`), so the hairline is drawn on the track's bounds grown by 1 px on every side, which puts the 1 px ring just outside the gradient and leaves the gradient whole.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/SliderTrackStopsTests.cs`, add these tests directly after `AVerticalTrackRunsItsGradientFromMinAtTheBottomToMaxAtTheTop`:

```csharp
    [Theory]
    [InlineData(Orientation.Horizontal)]
    [InlineData(Orientation.Vertical)]
    public void AStopsTrackIsRingedByAOnePixelBorderSubtleHairline_JustOutsideIt(Orientation orientation)
    {
        var slider = new Slider { Orientation = orientation, TrackStops = Temperature };
        var area = orientation == Orientation.Horizontal ? Area : new Rectangle(0, 0, 32, 220);

        var ctx = Paint(slider, area);

        var track = Assert.Single(ctx.Gradients);
        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == ThemeManager.Current.BorderSubtle);
        Assert.Equal(1f, ring.Thickness);
        Assert.Equal(track.X - 1f, ring.X);
        Assert.Equal(track.Y - 1f, ring.Y);
        Assert.Equal(track.W + 2f, ring.W);
        Assert.Equal(track.H + 2f, ring.H);
        Assert.Equal(3f, ring.Radius); // the 4 px track's 2 px pill radius, one pixel further out
        Assert.True(ring.Sequence > track.Sequence, "the ring is drawn over the gradient's edge");
    }

    [Fact]
    public void APlainTrackHasNoHairline()
    {
        var ctx = Paint(new Slider { Value = 40 }, Area);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == ThemeManager.Current.BorderSubtle);
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui SliderTrackStopsTests`

Expected: FAIL in both rows of `AStopsTrackIsRingedByAOnePixelBorderSubtleHairline_JustOutsideIt` at `Assert.Single` (no `DrawRoundedRect` in `BorderSubtle` was recorded). `APlainTrackHasNoHairline` and the existing tests pass.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Slider.cs`, in `PaintTrackAndThumbHorizontal`, replace the stops branch (lines 530-541):

```csharp
        if (_trackStopArray is { } stops)
        {
            // The gradient IS the track's meaning, so it replaces both the rail and the accent fill.
            ctx.FillRoundedRectGradient(
                trackLeft,
                trackY,
                trackWidth,
                TrackHeight,
                new CornerRadius(trackRadius),
                new LinearGradient((0f, 0.5f), (1f, 0.5f), stops)
            );
        }
```

with:

```csharp
        if (_trackStopArray is { } stops)
        {
            // The gradient IS the track's meaning, so it replaces both the rail and the accent fill.
            ctx.FillRoundedRectGradient(
                trackLeft,
                trackY,
                trackWidth,
                TrackHeight,
                new CornerRadius(trackRadius),
                new LinearGradient((0f, 0.5f), (1f, 0.5f), stops)
            );
            PaintStopsHairline(ctx, trackLeft, trackY, trackWidth, TrackHeight, trackRadius);
        }
```

In `PaintTrackAndThumbVertical`, replace the stops branch (lines 603-614):

```csharp
        if (_trackStopArray is { } stops)
        {
            // Bottom is Min, so the gradient runs upward.
            ctx.FillRoundedRectGradient(
                trackX,
                trackTop,
                TrackHeight,
                trackLength,
                new CornerRadius(trackRadius),
                new LinearGradient((0.5f, 1f), (0.5f, 0f), stops)
            );
        }
```

with:

```csharp
        if (_trackStopArray is { } stops)
        {
            // Bottom is Min, so the gradient runs upward.
            ctx.FillRoundedRectGradient(
                trackX,
                trackTop,
                TrackHeight,
                trackLength,
                new CornerRadius(trackRadius),
                new LinearGradient((0.5f, 1f), (0.5f, 0f), stops)
            );
            PaintStopsHairline(ctx, trackX, trackTop, TrackHeight, trackLength, trackRadius);
        }
```

Directly after the closing brace of `PaintTrackAndThumbVertical` (before the `/// <summary>range-pickers.md States table (DR-9 absorbed)` doc comment of `ThumbColors`), insert:

```csharp
    // The rail needs no border because its host-step fill always clears 3:1 against the host. A ramp may end on the
    // host's own colour (white on a light surface), so a stops track is ringed instead. DrawRoundedRect strokes inside
    // its bounds, so the bounds grow by one pixel to put the ring just outside the gradient.
    private static void PaintStopsHairline(IDrawingContext ctx, float x, float y, float w, float h, float radius) =>
        ctx.DrawRoundedRect(x - 1f, y - 1f, w + 2f, h + 2f, radius + 1f, Tokens.BorderSubtle, 1f);
```

In `docs/win32ui/design/range-pickers.md`, in the `## Slider` section's `### Anatomy` list, insert this bullet directly after the **Fill** bullet (which ends "the thumb covers the seam at the other end.", line 31) and before the **Thumb** bullet:

```markdown
- **Stops track (optional)** — `TrackStops` paints the track as one gradient through its stops, in place of the rail
  and the fill, for a scale whose colours carry the meaning (temperature, tint, a tone ramp). The rail needs no border
  because its host-step fill always clears 3:1 against the host; a ramp can end on the host's own colour (white on a
  light surface, a pale neutral stop such as E5E5E5), which loses that guarantee. So a stops track, and only a stops
  track, is ringed by a 1px `BorderSubtle` hairline just outside its edge.
```

- [ ] **Step 4: Run the tests, then look at the captures**

Run: `tools/test.sh --project win32ui Slider` (every `Slider*` test class)

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Slider.cs` reports no warning.

Then run: `tools/capture.sh --mode dark,light --size 1400x2600 "Slider"` and open each printed PNG with the Read tool. The section "Track stops and origin notch" is the last one on the page; if it is cut off at the bottom of the PNG, rerun with a taller `--size`, and if the window will not grow that far, drive the demo instead (`tools/app.sh demo start`, open the Slider page, scroll to that section, look, `tools/app.sh demo stop`).

What must be visible, in both dark and light:
- The three gradient tracks (Temperature, Tint, Tone ramp) each have a thin 1 px outline hugging the 4 px track, with rounded ends; the gradient itself is unchanged inside it.
- In light mode the Tone ramp's white end, and the pale E5E5E5 middle of Temperature and Tint, are bounded by the outline and read as the end of the track instead of melting into the page.
- The last slider, "Plain track with the notch", has no outline: its rail looks exactly as before.
- The origin notches and the thumbs still sit on top of the tracks.

If any of these does not hold, fix it before committing.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Slider.cs tests/Darkraise.Win32UI.Tests/SliderTrackStopsTests.cs
git add src/Darkraise.Win32UI/Controls/Slider.cs tests/Darkraise.Win32UI.Tests/SliderTrackStopsTests.cs docs/win32ui/design/range-pickers.md
git commit -m "feat(slider): ring a stops track with a hairline"
```

### Task 8: IDismissibleOverlay.CloseNow, and a MenuPopup chain that disposes at once

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/IDismissibleOverlay.cs:12-21`
- Modify: `src/Darkraise.Win32UI/Controls/MenuPopup.cs:1012-1015` (insert after `IDismissibleOverlay.DismissForEscape`, before `// ── Test seams ──`)
- Create: `tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `IDismissibleOverlay.CloseNow()` (internal, with a default no-op body), consumed by Tasks 9 and 10

**Triage:** `XP-141` (part 1 of 3)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

`CloseNow` closes an overlay at once because its owner window is being destroyed. It has a default body that does nothing, so the five test doubles that implement the interface (`EscapeDismissalTests.FakeOverlay`, `RouterYieldTests.FakeOverlay`, `PopupCaptureArbiterTests.FakePopup`, `WindowDialogKeyTests.FakeOverlay`, `HotkeyInputTests.CharGrabbingMenu`) compile unchanged and keep doing nothing. MenuPopup's implementation tears down and disposes the whole chain, deepest submenu first. It deliberately does not go through `Dismiss` (the host callback) or `CloseAll` (the router pop and the leave animation, whose `WM_TIMER` never fires once the last window's `WM_DESTROY` has ended the message loop). `Teardown()` runs explicitly before `Dispose()` because `MenuPopup.OnDisposing` (`MenuPopup.cs:382-387`) skips it when there is no live window, and the capture-arbiter and popup-surface registrations must go either way.

- [ ] **Step 1: Write the failing tests (and add the interface member)**

In `src/Darkraise.Win32UI/Core/IDismissibleOverlay.cs`, replace the interface body (lines 12-21) with:

```csharp
internal interface IDismissibleOverlay
{
    /// <summary>
    /// Close one Esc-worth of this overlay: the whole thing for a Popover, or just the deepest
    /// open submenu for a MenuPopup chain (the chain itself only closes once no submenu remains
    /// open). Returns the control focus should move to, or <c>null</c> to leave focus where it is
    /// — a submenu-only close, or a trigger that isn't a valid focus target.
    /// </summary>
    Control? DismissForEscape();

    /// <summary>
    /// Close at once, with no leave animation, because the owner window is being destroyed: when this returns the
    /// overlay holds no window, render target or capture registration. The window walks a snapshot of its overlay
    /// stack and empties it, so an implementation may pop itself but must rely on nothing else the router does. The
    /// default does nothing, for an overlay with no window of its own.
    /// </summary>
    void CloseNow() { }
}
```

Create `tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// XP-141: a popup still open when its window is destroyed must go with it, at once. A MenuPopup is an unowned
/// WS_POPUP, so the OS does not take it down with the window, and its leave animation runs on a WM_TIMER that never
/// fires once the last window's WM_DESTROY has ended the message loop. Everything here is HWND-free: the popups are
/// opened through their test seams and closed through <see cref="IDismissibleOverlay.CloseNow"/>.
/// </summary>
[Collection("ThemeManager")]
public class OverlayCloseNowTests
{
    public OverlayCloseNowTests() => ThemeManager.Initialize();

    private const int VkEscape = 0x1B;

    private static Window NewWindow() => new() { Width = 800, Height = 600 };

    private static InputRouter Wire(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    private static MenuItem Leaf(string text) => new() { Text = text };

    // ── MenuPopup ──

    [Fact]
    public void MenuPopup_CloseNow_DisposesTheWholeChain_WithoutDismissingThroughItsHost()
    {
        int dismissals = 0;
        var root = new MenuPopup([Leaf("one")], () => dismissals++);
        var sub = new MenuPopup([Leaf("two")], onDismiss: null);
        var subSub = new MenuPopup([Leaf("three")], onDismiss: null);
        root.AttachSubmenuForTest(sub);
        sub.AttachSubmenuForTest(subSub);

        ((IDismissibleOverlay)root).CloseNow();

        Assert.True(root.IsDisposed);
        Assert.True(sub.IsDisposed);
        Assert.True(subSub.IsDisposed);
        Assert.Null(root.SubPopupForTest);
        Assert.Equal(0, dismissals);
    }

    [Fact]
    public void MenuPopup_CloseNow_LeavesTheRouterBeingDisposedAlone()
    {
        var window = NewWindow();
        var router = Wire(window);
        var root = new MenuPopup([Leaf("one")], onDismiss: null) { OwnerWindow = window };
        root.RunShowSequenceForTest();
        Assert.True(router.TopmostOverlayIsMenu); // precondition: the open chain is on the window's Esc stack

        ((IDismissibleOverlay)root).CloseNow();

        Assert.True(root.IsDisposed);
        Assert.True(router.TopmostOverlayIsMenu); // the window empties its own stack; the popup never reaches into it
    }
}
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui OverlayCloseNowTests`

Expected: FAIL in both tests at `Assert.True(root.IsDisposed)`: MenuPopup still runs the interface's empty default. The build succeeds (the default body keeps every implementer compiling).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/MenuPopup.cs`, directly after the closing brace of `Control? IDismissibleOverlay.DismissForEscape()` (line 1012) and before `// ── Test seams ──` (line 1015), insert:

```csharp

    /// <summary>
    /// The owner window is being destroyed, so the chain goes now, deepest submenu first. Not through
    /// <see cref="Dismiss"/> or <see cref="CloseAll"/>: the host callback and the router pop would reach into a window
    /// mid-teardown, and the leave animation runs on a WM_TIMER that never fires once the last window's WM_DESTROY has
    /// ended the message loop. <see cref="Teardown"/> runs before <see cref="Control.Dispose"/> because
    /// <see cref="OnDisposing"/> skips it without a live window, and the arbiter and surface registrations must go
    /// either way.
    /// </summary>
    void IDismissibleOverlay.CloseNow()
    {
        var sub = _subPopup;
        _subPopup = null;
        if (sub is not null)
            ((IDismissibleOverlay)sub).CloseNow();
        Teardown();
        Dispose();
    }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui OverlayCloseNowTests`, then `tools/test.sh --project win32ui Menu` and `tools/test.sh --project win32ui Escape` (the MenuPopup, Menu, ContextMenu and Esc-stack classes).

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Core/IDismissibleOverlay.cs src/Darkraise.Win32UI/Controls/MenuPopup.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Core/IDismissibleOverlay.cs src/Darkraise.Win32UI/Controls/MenuPopup.cs tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs
git add src/Darkraise.Win32UI/Core/IDismissibleOverlay.cs src/Darkraise.Win32UI/Controls/MenuPopup.cs tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs
git commit -m "feat(overlay): add CloseNow, dispose menu chains"
```

### Task 9: Popover closes at once through CloseNow

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Popover.cs:897-898` (insert after `IDismissibleOverlay.DismissForEscape`)
- Test: `tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`

**Interfaces:**
- Consumes: `IDismissibleOverlay.CloseNow()` (Task 8)
- Produces: nothing

**Triage:** `XP-141` (part 2 of 3)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Popover's `CloseNow` is its `OnDisposing` pattern (`Popover.cs:1807-1816`) without the dispose: `LogicalClose()` if open, then `Teardown()` if anything is left. It does not call `Close()`, which on a live window hands the teardown to the leave animation's `WM_TIMER`. `LogicalClose` pops the popover off its window's overlay stack; that is safe because the window walks a snapshot (Task 10). Tooltip, HoverCard and DropdownMenu inherit this implementation.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`, add at the end of the class:

```csharp

    // ── Popover ──

    [Fact]
    public void Popover_CloseNow_ClosesAtOnce_RaisesClosedOnce_AndIsSafeTwice()
    {
        var popover = new Popover { HwndFreeOpenForTest = true };
        int closed = 0;
        popover.Closed += () => closed++;
        popover.MarkOpenForTest();

        ((IDismissibleOverlay)popover).CloseNow();
        ((IDismissibleOverlay)popover).CloseNow();

        Assert.False(popover.IsOpen);
        Assert.Equal(1, closed);
        Assert.Equal(IntPtr.Zero, popover.Handle);
    }

    [Fact]
    public void Popover_CloseNow_TakesItselfOffItsWindowsEscStack()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest();

        ((IDismissibleOverlay)popover).CloseNow();

        Assert.False(popover.IsOpen);
        Assert.False(router.HandleKeyDown(VkEscape)); // nothing left on the stack for Esc to close
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui OverlayCloseNowTests`

Expected: FAIL in both new tests at `Assert.False(popover.IsOpen)`: Popover still runs the interface's empty default. The two MenuPopup tests pass.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Popover.cs`, directly after the closing brace of `Control? IDismissibleOverlay.DismissForEscape()` (line 897) and before the `// Forward in-menu navigation keys/chars to the content only when it is a menu target` comment, insert:

```csharp

    /// <summary>
    /// The owner window is being destroyed: close without the leave animation, as <see cref="OnDisposing"/> does.
    /// Not <see cref="Close"/>: on a live window that hands the teardown to the leave animation's WM_TIMER, which never
    /// fires once the message loop has ended. The router pop inside <see cref="LogicalClose"/> is safe, because the
    /// window walks a snapshot of its overlay stack.
    /// </summary>
    void IDismissibleOverlay.CloseNow()
    {
        if (_isOpen)
            LogicalClose();
        if (_leaving || Handle != IntPtr.Zero || _d2dManager is not null)
            Teardown();
    }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui OverlayCloseNowTests` and `tools/test.sh --project win32ui Popover`

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Popover.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Popover.cs tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs
git add src/Darkraise.Win32UI/Controls/Popover.cs tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs
git commit -m "feat(popover): close at once through CloseNow"
```

### Task 10: Window WM_DESTROY closes every open overlay before disposing its content

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/InputRouter.cs:589` (add a method after `PopOverlay`)
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs:1617-1630` (`WM_DESTROY` branch of `HandleMessage`)
- Test: `tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`

**Interfaces:**
- Consumes: `IDismissibleOverlay.CloseNow()` (Tasks 8 and 9)
- Produces: nothing (`InputRouter.CloseOverlaysNow()` is internal and called only by `Window`)

**Triage:** `XP-141` (part 3 of 3; this task discharges the item)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

`InputRouter.CloseOverlaysNow()` snapshots `_openOverlays`, empties it, and calls `CloseNow()` on each, newest first, so nested popups close top-down and an overlay that pops itself finds nothing to pop. `Window`'s `WM_DESTROY` calls it before `DisposeContentTree()`. `WindowDialog` reaches the same code through `base.HandleMessage` (`WindowDialog.cs:1093-1099`), and the `WM_CLOSE` path reaches it through `DestroyHandle`. No real HWND: the test drives `Window.HandleMessage(WM_DESTROY)` on a window that was never shown, as `WindowFileDropTests` does.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`, add this nested class directly after the `Leaf` helper:

```csharp

    /// <summary>Records the order the window closes its overlays in.</summary>
    private sealed class RecordingOverlay(string name, List<string> log) : IDismissibleOverlay
    {
        public Control? DismissForEscape() => null;

        public void CloseNow() => log.Add(name);
    }
```

and add this test at the end of the class:

```csharp

    // ── Window destruction ──

    [Fact]
    public void WindowDestroy_ClosesEveryOpenOverlayAtOnce_NewestFirst_AndEmptiesTheEscStack()
    {
        var window = NewWindow();
        var router = Wire(window);
        var log = new List<string>();
        router.PushOverlay(new RecordingOverlay("oldest", log));

        int dismissals = 0;
        var menu = new MenuPopup([Leaf("one")], () => dismissals++) { OwnerWindow = window };
        var sub = new MenuPopup([Leaf("two")], onDismiss: null);
        menu.RunShowSequenceForTest();
        menu.AttachSubmenuForTest(sub);

        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest();

        router.PushOverlay(new RecordingOverlay("newest", log));

        window.HandleMessage(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        Assert.Equal(["newest", "oldest"], log);
        Assert.True(menu.IsDisposed);
        Assert.True(sub.IsDisposed);
        Assert.Equal(0, dismissals);
        Assert.False(popover.IsOpen);
        Assert.False(router.HandleKeyDown(VkEscape));
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui OverlayCloseNowTests`

Expected: FAIL in `WindowDestroy_ClosesEveryOpenOverlayAtOnce_NewestFirst_AndEmptiesTheEscStack` at `Assert.Equal(["newest", "oldest"], log)` (actual: empty), because `WM_DESTROY` never touches the overlays. The four earlier tests pass.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Core/InputRouter.cs`, directly after line 589 (`internal void PopOverlay(IDismissibleOverlay overlay) => _openOverlays.Remove(overlay);`), insert:

```csharp

    /// <summary>
    /// Close every open overlay at once, newest first, and empty the Esc stack: the window is being destroyed, so
    /// nothing may wait for a leave animation. The stack is emptied before the walk, so an overlay that pops itself
    /// while closing finds nothing to pop.
    /// </summary>
    internal void CloseOverlaysNow()
    {
        var open = _openOverlays.ToArray();
        _openOverlays.Clear();
        for (int i = open.Length - 1; i >= 0; i--)
            open[i].CloseNow();
    }
```

In `src/Darkraise.Win32UI/Controls/Window.cs`, replace the `WM_DESTROY` branch (lines 1617-1630):

```csharp
        if (msg == NativeConstants.WM_DESTROY)
        {
            // Covers destruction that bypasses WM_CLOSE (e.g. an owner destroying owned windows),
            // so the teardown here must be idempotent with the WM_CLOSE path above. Not a veto point:
            // by WM_DESTROY the window is already going and nothing can call it back.
            UnsubscribeFromAmbientChanges();
            TeardownWindowResources();
            DisposeContentTree();
```

(the lines after `DisposeContentTree();` stay as they are) with:

```csharp
        if (msg == NativeConstants.WM_DESTROY)
        {
            // Covers destruction that bypasses WM_CLOSE (e.g. an owner destroying owned windows),
            // so the teardown here must be idempotent with the WM_CLOSE path above. Not a veto point:
            // by WM_DESTROY the window is already going and nothing can call it back.
            UnsubscribeFromAmbientChanges();
            TeardownWindowResources();
            // A MenuPopup is an unowned WS_POPUP, so the OS does not destroy it with this window, and a popup's leave
            // animation runs on a WM_TIMER that never fires once the last window's WM_DESTROY has ended the loop.
            _inputRouter?.CloseOverlaysNow();
            DisposeContentTree();
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui OverlayCloseNowTests`, then `tools/test.sh --project win32ui Window` (every `Window*` class, including `WindowFileDropTests` and `WindowDialogKeyTests`), then `tools/test.sh --project win32ui Escape`.

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Core/InputRouter.cs src/Darkraise.Win32UI/Controls/Window.cs` reports no warning.

Then check it by hand, because the live HWND path is not reachable from a test: `tools/app.sh demo start`, open any page with a context menu (right-click a TextBox), leave the menu open, press Alt+F4 on the demo window. The menu must vanish with the window, and `pwsh -NoProfile -File tools/orphans.ps1` must list no darkraise process left behind. `tools/app.sh demo stop` if the demo is still recorded as running.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Core/InputRouter.cs src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs
git add src/Darkraise.Win32UI/Core/InputRouter.cs src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs
git commit -m "fix(window): close open overlays on WM_DESTROY"
```

### Task 11: The router tells a release whether it landed on the armed control (Contract C2)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs:1366` (insert the C2 block after `OnMouseUp`)
- Modify: `src/Darkraise.Win32UI/Core/InputRouter.cs:372`
- Test: `tests/Darkraise.Win32UI.Tests/InputRouterCaptureTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: **C2** `Control.ReleaseLandedOutside`, `Control.DispatchMouseUp(MouseButton, int, int, bool landedOutside)`, `Control.MouseUpForTest(MouseButton, int, int, bool landedOutside)`, exactly as the plan header's Contracts give them

**Triage:** `ER-P-T50-b` (part 1 of 2)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Every mouse release in the framework goes through this path. A direct `OnMouseUp` call (existing tests, the HWND path in `Control.HandleMouseUp`, DataGrid's and the find bar's forwarding) reads the flag as `false`, so behaviour holds everywhere except where a handler opts in. Step 1 adds the C2 members with the router still calling `OnMouseUp`, so the router test compiles and fails for the real reason.

- [ ] **Step 1: Write the failing test (and add the C2 members)**

In `src/Darkraise.Win32UI/Controls/Control.cs`, directly after line 1366 (`protected internal virtual void OnMouseUp(MouseButton button, int x, int y) { }`), insert:

```csharp

    /// <summary>
    /// True only while <see cref="OnMouseUp"/> runs for a release the router hands this control although the pointer
    /// is over another control (the press armed this control, or it holds capture). A right-click handler raises only
    /// when this is false; left clicks are already filtered by the router.
    /// </summary>
    protected bool ReleaseLandedOutside { get; private set; }

    internal void DispatchMouseUp(MouseButton button, int x, int y, bool landedOutside)
    {
        ReleaseLandedOutside = landedOutside;
        try
        {
            OnMouseUp(button, x, y);
        }
        finally
        {
            ReleaseLandedOutside = false;
        }
    }

    /// <summary>Test seam: runs <see cref="OnMouseUp"/> as the router would for a release that landed inside or outside.</summary>
    protected void MouseUpForTest(MouseButton button, int x, int y, bool landedOutside) =>
        DispatchMouseUp(button, x, y, landedOutside);
```

In `tests/Darkraise.Win32UI.Tests/InputRouterCaptureTests.cs`, add this nested class directly after `GripProbe` (after line 28):

```csharp

    /// <summary>Raises a right-click the way the editor's tiles and rail slots do: only for a release that landed on it.</summary>
    private sealed class RightClickProbe : Control
    {
        public int RightClicks;
        public readonly List<bool> LandedOutside = [];

        public bool LandedOutsideNow => ReleaseLandedOutside;

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
        {
            LandedOutside.Add(ReleaseLandedOutside);
            if (button == MouseButton.Right && !ReleaseLandedOutside)
                RightClicks++;
        }
    }
```

and add this test directly after `PressedControl_WithoutCapture_TracksHoverWhileDragging`:

```csharp

    [Fact]
    public void ARightPressDraggedOffAndReleasedElsewhere_ReachesTheArmedControlAsLandedOutside_AndRaisesNoRightClick()
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new RightClickProbe { Width = 100, Height = 40 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 40));
        var router = new InputRouter(window);

        router.HandleMouseDown(MouseButton.Right, 50, 20);
        router.HandleMouseMove(300, 300);
        router.HandleMouseUp(MouseButton.Right, 300, 300);

        Assert.Equal([true], probe.LandedOutside); // the armed control still gets its release
        Assert.Equal(0, probe.RightClicks);
        Assert.False(probe.LandedOutsideNow); // the flag lives only for the dispatch

        router.HandleMouseDown(MouseButton.Right, 50, 20);
        router.HandleMouseUp(MouseButton.Right, 60, 20);

        Assert.Equal([true, false], probe.LandedOutside);
        Assert.Equal(1, probe.RightClicks);
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui InputRouterCaptureTests`

Expected: FAIL in `ARightPressDraggedOffAndReleasedElsewhere_ReachesTheArmedControlAsLandedOutside_AndRaisesNoRightClick` at `Assert.Equal([true], probe.LandedOutside)` (actual `[false]`): the router dispatches the off-control release as if it landed inside, so the probe raised its right-click. The other tests pass.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Core/InputRouter.cs`, in `HandleMouseUp`, replace line 372:

```csharp
            target.OnMouseUp(button, localX, localY);
```

with:

```csharp
            target.DispatchMouseUp(button, localX, localY, landedOutside: hit != target);
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui InputRouter` (every `InputRouter*` class), then the whole Win32UI suite in the background with a timeout: `tools/test.sh --project win32ui --timeout 1800`.

Expected: PASS, no failures. `tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Core/InputRouter.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Win32UI.Tests/InputRouterCaptureTests.cs
git add src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Win32UI.Tests/InputRouterCaptureTests.cs
git commit -m "fix(input): flag releases that land outside"
```

### Task 12: The editor's tiles and rail slots ignore a right release that landed elsewhere

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Controls/PresetThumbnailTile.cs:64`, `:70-75`
- Modify: `src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs:96`, `:115-121`
- Modify: `src/Darkraise.Imaging.Editor/ToolRailView.cs:452`, `:706-712`, `:757`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Controls/PresetThumbnailTileTests.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs`

**Interfaces:**
- Consumes: **C2** (`ReleaseLandedOutside`, `MouseUpForTest`, from Task 11)
- Produces: nothing (the seams `RightReleaseOutsideForTest()` on each control and `ToolRailView.RightReleaseSlotOutsideForTest(ToolRail, string)` are internal to the editor and its tests)

**Triage:** `ER-P-T50-b` (part 2 of 2; this task discharges the item)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

The same one-line guard in three controls, each with the C2 test seam and one test. Step 1 adds the seams and the tests, so they run and fail for the real reason before the guards go in.

- [ ] **Step 1: Write the failing tests (and add the seams)**

In `src/Darkraise.Imaging.Editor/Controls/PresetThumbnailTile.cs`, directly after line 64 (`internal void RightClickForTest() => OnMouseUp(MouseButton.Right, 0, 0);`), insert:

```csharp

    internal void RightReleaseOutsideForTest() => MouseUpForTest(MouseButton.Right, 0, 0, landedOutside: true);
```

In `src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs`, inside `AdjustmentTile`, directly after line 96 (`internal void RightClickForTest() => OnMouseUp(MouseButton.Right, 0, 0);`), insert:

```csharp

        internal void RightReleaseOutsideForTest() => MouseUpForTest(MouseButton.Right, 0, 0, landedOutside: true);
```

In `src/Darkraise.Imaging.Editor/ToolRailView.cs`, inside `RailButton`, directly after line 757 (`internal void RightClickForTest() => OnMouseUp(MouseButton.Right, 1, 1);`), insert:

```csharp

        internal void RightReleaseOutsideForTest() => MouseUpForTest(MouseButton.Right, 1, 1, landedOutside: true);
```

and directly after line 452 (`internal static void RightClickSlotForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).RightClickForTest();`), insert:

```csharp

    internal static void RightReleaseSlotOutsideForTest(ToolRail rail, string key) =>
        ((RailButton)rail.Slots[key]).RightReleaseOutsideForTest();
```

In `tests/Darkraise.Imaging.Editor.Tests/Controls/PresetThumbnailTileTests.cs`, add directly after `ALeftClickRaisesClick_AndARightClickRaisesOnlyRightClicked`:

```csharp

    [Fact]
    public void ARightReleaseOutsideTheTile_RaisesNoRightClicked()
    {
        var tile = new PresetThumbnailTile();
        int rightClicks = 0;
        tile.RightClicked += () => rightClicks++;

        tile.RightReleaseOutsideForTest();
        Assert.Equal(0, rightClicks);

        tile.RightClickForTest();
        Assert.Equal(1, rightClicks);
    }
```

In `tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs`, add directly after `RightClickingATile_ShowsThatKindsPresetsWithThumbnails`:

```csharp

    [Fact]
    public async Task ARightReleaseOutsideATile_ShowsNoPresets()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightReleaseOutsideForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }
```

In `tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs`, add directly after `RightClickingASlotWithVariants_OpensItsFlyoutBesideTheSlot`:

```csharp

    [Fact]
    public void ARightReleaseOutsideASlot_OpensNoFlyout()
    {
        var (_, rail, opened) = RailWithFlyouts();

        ToolRailView.RightReleaseSlotOutsideForTest(rail, "M");

        Assert.Empty(opened);
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project editor RightReleaseOutside`

Expected: FAIL in all three: `ARightReleaseOutsideTheTile_RaisesNoRightClicked` (expected 0, actual 1), `ARightReleaseOutsideATile_ShowsNoPresets` (the preset row is visible), `ARightReleaseOutsideASlot_OpensNoFlyout` (one flyout opened).

- [ ] **Step 3: Implement**

In `src/Darkraise.Imaging.Editor/Controls/PresetThumbnailTile.cs`, replace `OnMouseUp` (lines 70-75):

```csharp
    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Right)
            RightClicked?.Invoke();
    }
```

with:

```csharp
    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Right && !ReleaseLandedOutside)
            RightClicked?.Invoke();
    }
```

and change the event's doc comment (line 30) from `/// <summary>Raised on a right-button release over the tile.</summary>` to `/// <summary>Raised on a right-button release that lands on the tile.</summary>`.

In `src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs`, inside `AdjustmentTile`, replace `OnMouseUp` (lines 115-121):

```csharp
        protected override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            if (button == MouseButton.Right)
                RightClicked?.Invoke();
            else if (button == MouseButton.Left)
                EndPress();
        }
```

with:

```csharp
        protected override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            if (button == MouseButton.Right)
            {
                if (!ReleaseLandedOutside)
                    RightClicked?.Invoke();
            }
            else if (button == MouseButton.Left)
                EndPress();
        }
```

In `src/Darkraise.Imaging.Editor/ToolRailView.cs`, inside `RailButton`, replace `OnMouseUp` (lines 706-712):

```csharp
        protected override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            DisarmLongPress();
            if (button == MouseButton.Right && _hasVariants)
                FlyoutRequested?.Invoke();
        }
```

with:

```csharp
        protected override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            DisarmLongPress();
            if (button == MouseButton.Right && _hasVariants && !ReleaseLandedOutside)
                FlyoutRequested?.Invoke();
        }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project editor RightReleaseOutside`, then `tools/test.sh --project editor PresetThumbnailTileTests`, `tools/test.sh --project editor AdjustmentsPanelViewTests` and `tools/test.sh --project editor ToolRailViewTests`.

Expected: PASS, no failures (the existing `RightClickForTest` callers still open menus and flyouts, because a direct `OnMouseUp` reads the flag as false). Build the editor with `tools/build.sh src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj` and confirm it prints no warning (the editor builds with `TreatWarningsAsErrors`).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Controls/PresetThumbnailTile.cs src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs src/Darkraise.Imaging.Editor/ToolRailView.cs tests/Darkraise.Imaging.Editor.Tests/Controls/PresetThumbnailTileTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs
git add src/Darkraise.Imaging.Editor/Controls/PresetThumbnailTile.cs src/Darkraise.Imaging.Editor/Panels/AdjustmentsPanelView.cs src/Darkraise.Imaging.Editor/ToolRailView.cs tests/Darkraise.Imaging.Editor.Tests/Controls/PresetThumbnailTileTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs
git commit -m "fix(editor): drop right releases landing outside"
```

### Task 13: Add Control.LocalContentBox

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs:939-946` (insert after `InflateByBoxInsets`)
- Test: `tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: C1 `Control.LocalContentBox()`

**Triage:** none (creates Contract C1, which every Padding task reads)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs`, add this test directly after the existing test `TheInflatedBox_HoldsExactlyTheContentBoxTheRendererPaints` (it ends with `Assert.Equal(new Rectangle(3, 4, 40, 30), probe.PaintedContent);` and its closing `}`):

```csharp
    [Fact]
    public void TheLocalContentBox_IsTheContentBoxTheRendererPaints()
    {
        var ownBorder = new Probe(new BoxStyle { BorderThickness = new BorderThickness(1, 2, 3, 4) })
        {
            Padding = new Padding(5, 6, 7, 8),
            Width = 80,
            Height = 60,
        };
        var consumerBorder = new Probe(new BoxStyle { BorderWidth = 1.5f })
        {
            BorderThickness = new BorderThickness(2f),
            Padding = new Padding(3),
            Width = 50,
            Height = 40,
        };

        VisualTreeRenderer.Render(ownBorder, new RecordingDrawingContext(), ownBorder.Width, ownBorder.Height);
        VisualTreeRenderer.Render(consumerBorder, new RecordingDrawingContext(), consumerBorder.Width, consumerBorder.Height);

        Assert.Equal(new Rectangle(6, 8, 64, 40), ownBorder.PaintedContent);
        Assert.Equal(ownBorder.PaintedContent, ownBorder.LocalContentBox());
        Assert.Equal(new Rectangle(5, 5, 40, 30), consumerBorder.PaintedContent);
        Assert.Equal(consumerBorder.PaintedContent, consumerBorder.LocalContentBox());
    }
```

The file already has `using Darkraise.Win32UI.Graphics;` and `using Darkraise.Win32UI.Layout;`, and `Probe` already exposes `PaintedContent`. `LocalContentBox` is `internal` on `Control`; `Darkraise.Win32UI.Tests` sees internals (`src/Darkraise.Win32UI/Darkraise.Win32UI.csproj:30`).

- [ ] **Step 2: Run it and watch it fail**

Run: `tools/test.sh --project win32ui BoxInsetsTests`

Expected: the build fails with `error CS1061: 'BoxInsetsTests.Probe' does not contain a definition for 'LocalContentBox'`.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Control.cs`, find the end of `InflateByBoxInsets` and the start of the `RestingBorderInsets` doc comment:

```csharp
        return new Size(MarginMath.Add(content.Width, horizontal), MarginMath.Add(content.Height, vertical));
    }

    /// <summary>
    /// The border the renderer insets this control's content box by, per edge: the resting style's effective
```

Insert the new method between them, so the block reads:

```csharp
        return new Size(MarginMath.Add(content.Width, horizontal), MarginMath.Add(content.Height, vertical));
    }

    /// <summary>
    /// The content box <see cref="OnPaintContent"/> receives, in this control's local coordinates: inside the resting
    /// border (as <see cref="InflateByBoxInsets"/> reads it) and <see cref="Padding"/>. Hit-testing, pointer mapping and
    /// child positions read it, so a press lands on what is painted.
    /// </summary>
    internal Layout.Rectangle LocalContentBox()
    {
        var (left, top, right, bottom) = RestingBorderInsets();
        return new Layout.Rectangle(
            left + Padding.Left,
            top + Padding.Top,
            Math.Max(0, Width - left - right - Padding.Horizontal),
            Math.Max(0, Height - top - bottom - Padding.Vertical)
        );
    }

    /// <summary>
    /// The border the renderer insets this control's content box by, per edge: the resting style's effective
```

- [ ] **Step 4: Run it and watch it pass**

Run: `tools/test.sh --project win32ui BoxInsetsTests`

Expected: every `BoxInsetsTests` test passes, `TheLocalContentBox_IsTheContentBoxTheRendererPaints` included.

Run: `tools/warnings.sh win32ui`. Expected: no warning under `Controls/Control.cs` that was not there before.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs
git add src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs
git commit -m "feat(controls): add Control.LocalContentBox"
```

---

### Task 14: AvatarGroup hit-tests and arranges inside Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/AvatarGroup.cs:153-162` (`AvatarAt`), `:202-222` (`MeasureOverride`, `PerformLayout`)
- Test: `tests/Darkraise.Win32UI.Tests/AvatarGroupTests.cs`

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** `ERR-42`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/AvatarGroupTests.cs`, add these two tests directly after `Measure_EmptyGroup_IsZero` (the test that ends with `Assert.Equal(0, m.Height);` and its closing `}`):

```csharp
    // ── Padding: the discs paint inside the content box, so hit-test and arrange read the same box ──

    [Fact]
    public void Padding_APressOnThePaintedRightmostDisc_HitsIt_AndArrangeFollows()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        g.Padding = new Padding(6, 4, 3, 5);
        g.BorderThickness = new Darkraise.Win32UI.Graphics.BorderThickness(2f);
        g.Width = 200;
        g.Height = 60;
        var ctx = new RecordingDrawingContext();

        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(g, ctx, 200, 60);

        // Each ring is its disc grown by 2px per side; the rightmost ring belongs to the rightmost disc.
        var rings = ctx.Rects.Where(r => r.Op == "FillEllipse" && r.W == g.DiscSize + 4f).OrderBy(r => r.X).ToList();
        Assert.Equal(3, rings.Count);
        var rightmost = rings[^1];
        int x = (int)(rightmost.X + rightmost.W) - 4; // 2px inside the painted disc's right edge
        int y = (int)(rightmost.Y + rightmost.H / 2f);
        Assert.Same(g.Slots[2], g.AvatarAt(x, y));

        g.PerformLayout();
        Assert.Equal(8, g.Slots[0].X); // border 2 + Padding.Left 6
        Assert.Equal(6, g.Slots[0].Y); // border 2 + Padding.Top 4
    }

    [Fact]
    public void Padding_MeasureGrowsByTheInsets()
    {
        var plain = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF").MeasureOverride(new Size(0, 0));
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        g.Padding = new Padding(6, 4, 3, 5);
        g.BorderThickness = new Darkraise.Win32UI.Graphics.BorderThickness(2f);

        var padded = g.MeasureOverride(new Size(0, 0));

        Assert.Equal(plain.Width + 13, padded.Width); // 6 + 3 + 2 * 2
        Assert.Equal(plain.Height + 13, padded.Height); // 4 + 5 + 2 * 2
    }
```

The file already imports `System.Linq` and `Darkraise.Win32UI.Layout` (for `Padding`, `Size`); `BorderThickness` and `VisualTreeRenderer` live in `Darkraise.Win32UI.Graphics`, which this file does not import, hence the qualified names.

- [ ] **Step 2: Run them and watch them fail**

Run: `tools/test.sh --project win32ui AvatarGroupTests`

Expected: two failures.
- `Padding_APressOnThePaintedRightmostDisc_HitsIt_AndArrangeFollows`: `Assert.Same() Failure` with `Actual: null`. On master `AvatarAt` tests `SlotBounds(i)` from (0, 0), while paint translates by the content origin (8, 6), so a point 2px inside the painted rightmost disc's right edge lies past every slot.
- `Padding_MeasureGrowsByTheInsets`: `Assert.Equal() Failure` (the padded measure equals the plain one).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/AvatarGroup.cs`, replace `AvatarAt` (lines 148-162, doc comment included) with:

```csharp
    /// <summary>
    /// The topmost avatar under the given local point, or <see langword="null"/> if none. Walks the slots
    /// front-to-back (leftmost first) and returns the first disc whose bounds contain the point — the disc that
    /// <see cref="OnPaintContent"/> painted LAST there, so a click resolves to what the user actually sees.
    /// </summary>
    public Avatar? AvatarAt(int x, int y)
    {
        var box = LocalContentBox();
        int localX = x - box.X;
        int localY = y - box.Y;
        for (int i = 0; i < _slots.Count; i++)
        {
            var b = SlotBounds(i);
            if (localX >= b.X && localX < b.X + b.Width && localY >= b.Y && localY < b.Y + b.Height)
                return _slots[i];
        }
        return null;
    }
```

Replace `MeasureOverride` and `PerformLayout` (lines 202-222, from `public override Size MeasureOverride(Size available)` through the closing `}` of `PerformLayout`; keep both doc comments and the comment above `PerformLayout` as they are) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        // `new Size(0, 0)`, not `Size.Empty`: inside this class `Size` names the AvatarSize property.
        var content = _slots.Count == 0 ? new Size(0, 0) : new Size((_slots.Count - 1) * Step + DiscSize, DiscSize);
        var box = InflateByBoxInsets(content);
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }

    // Mirror each slot's geometry onto the avatar object so external introspection (and Avatar's own arrange
    // caps) stay in sync with SlotBounds. Paint and hit-test read SlotBounds directly, so they never depend on
    // this having run.
    public override void PerformLayout()
    {
        var box = LocalContentBox();
        for (int i = 0; i < _slots.Count; i++)
        {
            var b = SlotBounds(i);
            _slots[i].ArrangeOverride(new Rectangle(box.X + b.X, box.Y + b.Y, b.Width, b.Height));
        }
    }
```

`SlotBounds` stays content-relative (the existing `Overlap_EachDiscX_IsIndexTimesStep` pins that), and `OnPaintContent` already adds `contentArea.X/Y` to it.

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui AvatarGroup`

Expected: every test in `AvatarGroupTests` and `CompiledAvatarGroupTests` passes.

Run: `tools/warnings.sh win32ui`. Expected: no new warning under `Controls/AvatarGroup.cs`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/AvatarGroup.cs tests/Darkraise.Win32UI.Tests/AvatarGroupTests.cs
git add src/Darkraise.Win32UI/Controls/AvatarGroup.cs tests/Darkraise.Win32UI.Tests/AvatarGroupTests.cs
git commit -m "fix(controls): AvatarGroup hits inside Padding"
```

---

### Task 15: Pagination hovers and measures inside Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Pagination.cs:396-413` (`OnMouseMove`), `:470-483` (`MeasureOverride`)
- Create: `tests/Darkraise.Win32UI.Tests/PaginationTests.cs`

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** `ERR-49`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Pagination has no test file of its own today (its paint is pinned in `NavigationMarkerRecipeTests.cs` and `Wave1bHostStepSweepTests.cs`), so this task creates one. A press activates through `OnClick`, which reads the cell `OnMouseMove` hovered, so the hover mapping is the press path.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/PaginationTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PaginationTests
{
    public PaginationTests() => ThemeManager.Initialize();

    private static Pagination Padded() =>
        new()
        {
            TotalPages = 5,
            Padding = new Padding(40, 6, 4, 6),
            BorderThickness = new BorderThickness(2f),
        };

    [Fact]
    public void Padding_HoverAndClickOnThePaintedPage_SelectIt()
    {
        var p = Padded();
        p.ArrangeOverride(new Rectangle(0, 0, 600, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(p, ctx, 600, 60);

        var three = Assert.Single(ctx.Texts, t => t.Text == "3");
        p.OnMouseMove((int)(three.X + three.W / 2f), (int)(three.Y + three.H / 2f));
        p.OnClick();

        Assert.Equal(3, p.CurrentPage);
    }

    [Fact]
    public void Padding_MeasureGrowsByTheInsets()
    {
        var plain = new Pagination { TotalPages = 5 }.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        var padded = Padded().MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(plain.Width + 48, padded.Width); // 40 + 4 + 2 * 2
        Assert.Equal(plain.Height + 16, padded.Height); // 6 + 6 + 2 * 2
    }
}
```

- [ ] **Step 2: Run them and watch them fail**

Run: `tools/test.sh --project win32ui PaginationTests`

Expected: two failures.
- `Padding_HoverAndClickOnThePaintedPage_SelectIt`: `Assert.Equal() Failure: Expected: 3, Actual: 4`. Paint starts at `contentArea.X` (42), but `OnMouseMove` computes `x / stride` from 0, so the centre of the painted "3" maps one cell to the right (any cell size under 76px, the theme's is far smaller).
- `Padding_MeasureGrowsByTheInsets`: `Assert.Equal() Failure` (the padded measure equals the plain one).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Pagination.cs`, replace `OnMouseMove` (lines 396-413) with:

```csharp
    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_cells.Count == 0)
            return;

        int size = CellSize;
        int gap = CellGap;
        int stride = size + gap;
        // Integer division truncates toward zero, so a point in the left padding must be rejected before
        // dividing or it would map to cell 0.
        int localX = x - LocalContentBox().X;
        int index = stride > 0 && localX >= 0 ? localX / stride : -1;
        int newHover = index >= 0 && index < _cells.Count ? index : -1;

        if (newHover != _hoveredIndex)
        {
            _hoveredIndex = newHover;
            Invalidate();
        }
    }
```

Replace `MeasureOverride` (lines 470-483) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        int size = CellSize;
        int gap = CellGap;
        int totalW = _cells.Count > 0 ? _cells.Count * size + (_cells.Count - 1) * gap : size;
        var box = InflateByBoxInsets(new Size(totalW, size));

        return new Size(
            HasExplicitWidth ? AuthoredWidth : Math.Min(box.Width, available.Width),
            HasExplicitHeight ? AuthoredHeight : box.Height
        );
    }
```

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui Pagination`

Expected: `PaginationTests` passes in full. Then run `tools/test.sh --project win32ui NavigationMarkerRecipeTests` and `tools/test.sh --project win32ui Wave1bHostStepSweepTests`: both stay green (they paint Pagination with zero Padding and no border, where nothing moves).

Run: `tools/warnings.sh win32ui`. Expected: no new warning under `Controls/Pagination.cs`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Pagination.cs tests/Darkraise.Win32UI.Tests/PaginationTests.cs
git add src/Darkraise.Win32UI/Controls/Pagination.cs tests/Darkraise.Win32UI.Tests/PaginationTests.cs
git commit -m "fix(controls): Pagination hovers inside Padding"
```

---

### Task 16: ToggleSwitch hit gate and measure inside Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ToggleSwitch.cs:188-190` (`InSwitchArea`), `:406-414` (`MeasureOverride`)
- Test: `tests/Darkraise.Win32UI.Tests/ToggleSwitchTests.cs`

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** `ERR-54`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/ToggleSwitchTests.cs`, add these two tests directly after `PerSize_HitGate_TracksTrackWidth` (the theory whose last line is `Assert.True(toggle.IsOn, $"x={trackWidth + 4} should be outside the {size} switch column and not toggle");` and its closing `}`):

```csharp
    // ── Padding: the track paints at the content origin, so the hit gate must start there too ──

    [Fact]
    public void Padding_PressHitsThePaintedTrack_NotThePadding()
    {
        var toggle = new ToggleSwitch { Padding = new Padding(30, 6, 4, 6), BorderThickness = new BorderThickness(2f) };
        toggle.ArrangeOverride(new Rectangle(0, 0, 200, 50));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(toggle, ctx, 200, 50);

        var track = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == toggle.TrackWidth);
        Assert.Equal(32f, track.X); // border 2 + Padding.Left 30
        int midY = (int)(track.Y + track.H / 2f);

        toggle.OnMouseDown(MouseButton.Left, 10, midY); // in the left padding, left of the painted track
        toggle.OnClick();
        Assert.False(toggle.IsOn);

        toggle.OnMouseDown(MouseButton.Left, (int)(track.X + track.W) - 2, midY); // the painted track's right end
        toggle.OnClick();
        Assert.True(toggle.IsOn);
    }

    [Fact]
    public void Padding_MeasureGrowsByTheInsets()
    {
        var plain = new ToggleSwitch { Label = "Notifications" }.MeasureOverride(new Size(400, 400));
        var padded = new ToggleSwitch
        {
            Label = "Notifications",
            Padding = new Padding(30, 6, 4, 6),
            BorderThickness = new BorderThickness(2f),
        }.MeasureOverride(new Size(400, 400));

        Assert.Equal(plain.Width + 38, padded.Width); // 30 + 4 + 2 * 2
        Assert.Equal(plain.Height + 16, padded.Height); // 6 + 6 + 2 * 2
    }
```

The file already imports `Darkraise.Win32UI.Controls`, `Graphics`, `Layout` and `Theming`.

- [ ] **Step 2: Run them and watch them fail**

Run: `tools/test.sh --project win32ui ToggleSwitchTests`

Expected: two failures.
- `Padding_PressHitsThePaintedTrack_NotThePadding`: `Assert.False() Failure` on the padding press. On master `InSwitchArea` is `0 <= x < TrackWidth`, so x = 10 (padding) toggles while the painted track starts at 32.
- `Padding_MeasureGrowsByTheInsets`: `Assert.Equal() Failure` (the padded measure equals the plain one).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/ToggleSwitch.cs`, replace lines 188-190:

```csharp
    // The switch graphic occupies the left TrackWidth column at the content origin (no border/padding,
    // so a control-local x maps straight through). Only this column is interactive.
    private bool InSwitchArea(int x) => x >= 0 && x < TrackWidth;
```

with:

```csharp
    // The switch graphic occupies the left TrackWidth column of the content box, where OnPaintContent
    // draws it. Only this column is interactive.
    private bool InSwitchArea(int x)
    {
        int localX = x - LocalContentBox().X;
        return localX >= 0 && localX < TrackWidth;
    }
```

Replace `MeasureOverride` (lines 406-414) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        int contentW = TrackWidth;
        if (!string.IsNullOrEmpty(Label))
            contentW += Tokens.SpacingSm + (int)ThemeRenderer.MeasureText(Label, Tokens.FontSizeMd).Width;
        var box = InflateByBoxInsets(new Size(contentW, Tokens.ControlHeight));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }
```

With zero Padding and no border (the default) this measures exactly what the old body did, which the existing `PerSize_Measure_*` and `Measure_WithLabel_TracksPaintGapUnderSpaciousDensity` tests pin.

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui ToggleSwitchTests`

Expected: every test passes.

Run: `tools/warnings.sh win32ui`. Expected: no new warning under `Controls/ToggleSwitch.cs`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/ToggleSwitch.cs tests/Darkraise.Win32UI.Tests/ToggleSwitchTests.cs
git add src/Darkraise.Win32UI/Controls/ToggleSwitch.cs tests/Darkraise.Win32UI.Tests/ToggleSwitchTests.cs
git commit -m "fix(controls): ToggleSwitch hits inside Padding"
```

---

### Task 17: SegmentedControl paints, hits and measures inside Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/SegmentedControl.cs:133-136` (`OnPaintContent`), `:482-506` (`OnMouseMove`), `:560-581` (`MeasureOverride`)
- Test: `tests/Darkraise.Win32UI.Tests/SegmentedControlTests.cs`

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** `ERR-50`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

`PaintSegments` draws everything from (0, 0) with the content box's width and height, so on master the paint itself ignores the content origin; hover reads `Width / count` (or `Height / count`) from 0. A press activates through `OnClick`, which reads the segment `OnMouseMove` hovered.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/SegmentedControlTests.cs`, add these tests at the end of the class, directly before its final closing `}` (after the last test, which ends with `Assert.Null(seg.TooltipForTest?.Target);` and its `}`):

```csharp

    // ── Padding: segments paint inside the content box, and hover/press map within the same box ──

    private static SegmentedControl ThreeItems(Orientation orientation, Padding padding)
    {
        var seg = new SegmentedControl { Orientation = orientation, Padding = padding };
        seg.AddItem("A");
        seg.AddItem("B");
        seg.AddItem("C");
        return seg;
    }

    [Fact]
    public void Padding_Horizontal_PaintsAtTheContentOrigin_AndAPressOnBSelectsB()
    {
        var seg = ThreeItems(Orientation.Horizontal, new Padding(60, 4, 0, 4));
        var ctx = Render(seg, 300, 44); // content box (60, 4, 240, 36): 80px segments

        var b = Assert.Single(ctx.Texts, t => t.Text == "B");
        Assert.Equal(140f, b.X); // 60 + 1 * 80
        seg.OnMouseMove((int)b.X + 2, (int)(b.Y + b.H / 2f));
        seg.OnClick();

        Assert.Equal(1, seg.SelectedIndex);
    }

    [Fact]
    public void Padding_Vertical_PaintsAtTheContentOrigin_AndAPressOnBSelectsB()
    {
        var seg = ThreeItems(Orientation.Vertical, new Padding(4, 60, 4, 0));
        var ctx = Render(seg, 120, 300); // content box (4, 60, 112, 240): 80px segments

        var b = Assert.Single(ctx.Texts, t => t.Text == "B");
        Assert.Equal(140f, b.Y); // 60 + 1 * 80
        seg.OnMouseMove((int)(b.X + b.W / 2f), (int)b.Y + 2);
        seg.OnClick();

        Assert.Equal(1, seg.SelectedIndex);
    }

    [Theory]
    [InlineData(Orientation.Horizontal)]
    [InlineData(Orientation.Vertical)]
    public void Padding_MeasureGrowsByTheInsets(Orientation orientation)
    {
        var plain = ThreeItems(orientation, new Padding(0)).MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        var padded = ThreeItems(orientation, new Padding(60, 4, 0, 5)).MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(plain.Width + 60, padded.Width);
        Assert.Equal(plain.Height + 9, padded.Height);
    }
```

`Render` is the file's existing helper (`IsVisualNode = true`, `ArrangeOverride(0, 0, w, h)`, `VisualTreeRenderer.Render`).

- [ ] **Step 2: Run them and watch them fail**

Run: `tools/test.sh --project win32ui SegmentedControlTests`

Expected: four failures.
- `Padding_Horizontal_...`: `Assert.Equal() Failure: Expected: 140, Actual: 80` (paint ignores the content origin).
- `Padding_Vertical_...`: `Assert.Equal() Failure: Expected: 140, Actual: 80`.
- `Padding_MeasureGrowsByTheInsets` (both rows): `Assert.Equal() Failure` (the padded measure equals the plain one).

(Were the paint asserts removed, the presses would still fail: master hovers `82 / (300 / 3) = 0`, segment A.)

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/SegmentedControl.cs`, replace `OnPaintContent` (lines 133-136) with:

```csharp
    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // PaintSegments lays everything out from (0, 0); move that origin to the content box.
        uint state = ctx.SaveState();
        ctx.Translate(contentArea.X, contentArea.Y);
        PaintSegments(ctx, contentArea.Width, contentArea.Height);
        ctx.RestoreState(state);
    }
```

Replace `OnMouseMove` (lines 482-506) with:

```csharp
    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_items.Count == 0)
            return;

        var box = LocalContentBox();
        int newHover;
        if (Orientation == Orientation.Vertical)
        {
            int segH = box.Height / _items.Count;
            newHover = segH > 0 ? Math.Clamp((y - box.Y) / segH, 0, _items.Count - 1) : -1;
        }
        else
        {
            int segW = box.Width / _items.Count;
            newHover = segW > 0 ? Math.Clamp((x - box.X) / segW, 0, _items.Count - 1) : -1;
        }

        if (newHover != _hoveredIndex)
        {
            _hoveredIndex = newHover;
            SyncTooltip();
            Invalidate();
        }
    }
```

Replace `MeasureOverride` (lines 560-581) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        var segSize = GetSegmentHeight();
        var fontSize = GetFontSize();

        // Vertical: segments stack at equal height and full width, so the control must be at least as
        // wide as the widest item. Horizontal: segments share the width equally, so to keep the widest
        // label from clipping, min-content is maxItemWidth * count. Report that unclamped — a container
        // must cover its content even when the parent offers less (it overflows rather than clips).
        var content =
            Orientation == Orientation.Vertical
                ? new Size(MaxItemWidth(fontSize), segSize * _items.Count)
                : new Size(MaxItemWidth(fontSize) * _items.Count, segSize);
        var box = InflateByBoxInsets(content);
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }
```

With zero Padding (every existing consumer) the translate is (0, 0), the box is (0, 0, Width, Height) and the measure is unchanged, so nothing on screen moves.

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui SegmentedControl`

Expected: every `SegmentedControlTests` test passes. Then run `tools/test.sh --project win32ui AuthoredSizeMeasureTests`, `tools/test.sh --project win32ui RovingGroupKeyboardTests` and `tools/test.sh --project win32ui Wave1bHostStepSweepTests`: all stay green.

Run: `tools/warnings.sh win32ui`. Expected: no new warning under `Controls/SegmentedControl.cs`.

Captures (the paint path changed): `tools/capture.sh --mode dark,light "SegmentedControl"`, then open both printed PNGs with the Read tool. What must be visible in both modes: every segmented control on the page sits exactly as before, its outer rounded border, track fill, selected-segment fill and separators aligned with each other and with the control's box; no segment is shifted or clipped at the left or top edge.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/SegmentedControl.cs tests/Darkraise.Win32UI.Tests/SegmentedControlTests.cs
git add src/Darkraise.Win32UI/Controls/SegmentedControl.cs tests/Darkraise.Win32UI.Tests/SegmentedControlTests.cs
git commit -m "fix(controls): SegmentedControl honours Padding"
```

---

### Task 18: SegmentedDateTimeField hits and measures inside Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/SegmentedDateTimeField.cs:696-710` (`OnMouseDown`), `:908-918` (`MeasureOverride`), `:950-958` (`SegmentRectForTest`)
- Test: `tests/Darkraise.Win32UI.Tests/SegmentedDateTimeFieldTests.cs`

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** `ERR-51`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

The field is `internal`, has no box style of its own (`UsesBoxModel` is false; its border lives on the `DateInput` wrapper), so its content box is inset by Padding only. Paint lays the runs out with `BuildRuns(contentArea.X)`; hit-testing, the test seam and measure use `BuildRuns(0)`.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/SegmentedDateTimeFieldTests.cs`, add these tests at the end of the class, directly after `MouseDown_OutsideAnySegment_FocusesFirstEmpty` (which ends with `Assert.Equal(0, field.ActiveIndexForTest); // nothing filled — first empty is index 0` and its `}`):

```csharp

    [Fact]
    public void MouseDown_WithPadding_OnThePaintedSegment_SetsThatSegmentActive()
    {
        var (window, _) = WireWindow();
        var field = new SegmentedDateTimeField
        {
            IsVisualNode = true,
            Width = 300,
            Height = 32,
            Padding = new Padding(80, 0, 0, 0),
        };
        field.OwnerWindow = window;
        field.SetPattern("yyyy-MM-dd");
        field.SetDate(new DateOnly(2026, 3, 28));
        var ctx = new RecordingDrawingContext();

        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(field, ctx, field.Width, field.Height);

        var month = Assert.Single(ctx.Texts, t => t.Text == "03");
        Assert.Equal(month.X, field.SegmentRectForTest(1).X, 2);
        field.OnMouseDown(MouseButton.Left, (int)month.X + 2, 16);
        Assert.Equal(1, field.ActiveIndexForTest);
    }

    [Fact]
    public void Measure_WithPadding_GrowsByTheInsets()
    {
        var plain = new SegmentedDateTimeField().MeasureOverride(new Size(400, 100));

        var padded = new SegmentedDateTimeField { Padding = new Padding(80, 3, 5, 4) }.MeasureOverride(new Size(400, 100));

        Assert.Equal(plain.Width + 85, padded.Width);
        Assert.Equal(plain.Height + 7, padded.Height);
    }
```

The file already imports `System`, `Darkraise.Win32UI.Controls`, `Core` and `Layout`; `VisualTreeRenderer` is qualified because the file does not import `Darkraise.Win32UI.Graphics`.

- [ ] **Step 2: Run them and watch them fail**

Run: `tools/test.sh --project win32ui SegmentedDateTimeFieldTests`

Expected: two failures.
- `MouseDown_WithPadding_...`: `Assert.Equal() Failure` on the `SegmentRectForTest(1).X` check: the seam reports the month 80px left of where it is painted. (Past that check, master's `OnMouseDown` misses the month too: the 80px offset is wider than the month box and the separator after it.)
- `Measure_WithPadding_GrowsByTheInsets`: `Assert.Equal() Failure` (the padded measure equals the plain one).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/SegmentedDateTimeField.cs`, in `OnMouseDown` (lines 696-710) change the loop header:

```csharp
        foreach (var run in BuildRuns(0))
        {
            if (run.IsSegment && x >= run.X && x < run.X + run.Width)
```

to:

```csharp
        foreach (var run in BuildRuns(LocalContentBox().X))
        {
            if (run.IsSegment && x >= run.X && x < run.X + run.Width)
```

Replace `MeasureOverride` (lines 908-918) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        int w = 0;
        if (!HasExplicitWidth)
        {
            var runs = BuildRuns(0);
            float contentW = runs.Count > 0 ? runs[^1].X + runs[^1].Width : 0f;
            w = (int)MathF.Ceiling(contentW) + Tokens.SpacingMd;
        }
        var box = InflateByBoxInsets(new Size(w, Tokens.ControlHeight));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }
```

Replace `SegmentRectForTest` (lines 950-958) with:

```csharp
    internal (float X, float Width) SegmentRectForTest(int index)
    {
        foreach (var run in BuildRuns(LocalContentBox().X))
        {
            if (run.IsSegment && run.SegmentIndex == index)
                return (run.X, run.Width);
        }
        return (0f, 0f);
    }
```

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui SegmentedDateTimeFieldTests`

Expected: every test passes. Then run `tools/test.sh --project win32ui DateInput` and `tools/test.sh --project win32ui TimePicker`: both stay green (their fields have zero Padding).

Run: `tools/warnings.sh win32ui`. Expected: no new warning under `Controls/SegmentedDateTimeField.cs`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/SegmentedDateTimeField.cs tests/Darkraise.Win32UI.Tests/SegmentedDateTimeFieldTests.cs
git add src/Darkraise.Win32UI/Controls/SegmentedDateTimeField.cs tests/Darkraise.Win32UI.Tests/SegmentedDateTimeFieldTests.cs
git commit -m "fix(controls): date field hits inside Padding"
```

---

### Task 19: Slider maps presses and measures inside Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Slider.cs:1268-1324` (`UpdateValueFromPoint`, `MeasureOverride`)
- Test: `tests/Darkraise.Win32UI.Tests/SliderTests.cs`

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** `ERR-52`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Paint maps the track over `contentArea.X + ThumbInset .. contentArea.X + contentArea.Width - ThumbInset` (and the vertical equivalent); `UpdateValueFromPoint` maps over `ThumbInset .. Width - ThumbInset`. Measure: the length axis takes the offer (it is a fill control), so only its minimum and unbounded default grow by the insets; the cross axis grows by them unless it is explicit; the tooltip and ruler reserves stay as they are.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/SliderTests.cs`, add these tests at the end of the class, directly before its final closing `}` (after the last test, which ends with `Assert.Equal(0, completed);` and its `}`):

```csharp

    // ── Padding: the track paints inside the content box, so the press mapping reads the same box ──

    [Theory]
    [InlineData(Orientation.Horizontal)]
    [InlineData(Orientation.Vertical)]
    public void Padding_APressOnThePaintedThumb_LandsOnItsValue(Orientation orientation)
    {
        bool vertical = orientation == Orientation.Vertical;
        int width = vertical ? 40 : 300;
        int height = vertical ? 300 : 40;
        var slider = new Slider
        {
            Orientation = orientation,
            Min = 0,
            Max = 100,
            Step = 1,
            Value = 25,
            Padding = vertical ? new Padding(4, 40, 4, 20) : new Padding(40, 4, 20, 4),
            BorderThickness = new BorderThickness(2f),
        };
        slider.ArrangeOverride(new Rectangle(0, 0, width, height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(slider, ctx, width, height);

        var thumb = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).Last();
        int cx = (int)MathF.Round(thumb.X + thumb.W / 2f);
        int cy = (int)MathF.Round(thumb.Y + thumb.H / 2f);
        slider.Value = 0;

        slider.OnMouseDown(MouseButton.Left, cx, cy);

        Assert.Equal(25, slider.Value, 3);
    }

    [Theory]
    [InlineData(Orientation.Horizontal, 64, 12)]
    [InlineData(Orientation.Vertical, 12, 64)]
    public void Padding_UnboundedMeasureGrowsByTheInsets(Orientation orientation, int extraWidth, int extraHeight)
    {
        bool vertical = orientation == Orientation.Vertical;
        var plain = new Slider { Orientation = orientation }.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        var padded = new Slider
        {
            Orientation = orientation,
            Padding = vertical ? new Padding(4, 40, 4, 20) : new Padding(40, 4, 20, 4),
            BorderThickness = new BorderThickness(2f),
        }.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(plain.Width + extraWidth, padded.Width);
        Assert.Equal(plain.Height + extraHeight, padded.Height);
    }

    [Fact]
    public void Padding_BoundedMeasureStillTakesTheOffer_AndTheMinimumGrows()
    {
        var slider = new Slider { Padding = new Padding(40, 4, 20, 4), BorderThickness = new BorderThickness(2f) };

        Assert.Equal(300, slider.MeasureOverride(new Size(300, 40)).Width);
        Assert.Equal(120 + 64, slider.MeasureOverride(new Size(50, 40)).Width);
    }
```

The file already imports `System.Linq`, `Darkraise.Win32UI.Controls`, `Graphics` and `Layout`.

Geometry the first theory relies on: the content box is (42, 6, 236, 28) horizontally, so the painted track runs from 50 to 270 and the thumb at 25 sits at x = 105; the press maps back to (105 - 50) / 220 = 0.25. On master the mapping is (105 - 8) / 284, which snaps to 34. The vertical row mirrors this on the y axis (master snaps to 27).

- [ ] **Step 2: Run them and watch them fail**

Run: `tools/test.sh --project win32ui SliderTests`

Expected: five failures.
- `Padding_APressOnThePaintedThumb_LandsOnItsValue(Horizontal)`: `Assert.Equal() Failure: Expected: 25, Actual: 34`.
- `Padding_APressOnThePaintedThumb_LandsOnItsValue(Vertical)`: `Assert.Equal() Failure: Expected: 25, Actual: 27`.
- `Padding_UnboundedMeasureGrowsByTheInsets` (both rows): `Assert.Equal() Failure`.
- `Padding_BoundedMeasureStillTakesTheOffer_AndTheMinimumGrows`: `Assert.Equal() Failure: Expected: 184, Actual: 120` (the first assertion already holds on master).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Slider.cs`, replace `UpdateValueFromPoint` and `MeasureOverride` (from the line `/// <summary>Shared axis-parameterized hit mapper (replaces the old X-only UpdateValueFromX):` at 1268 through the closing `}` of `MeasureOverride` at 1324, leaving the class's final `}` in place) with:

```csharp
    /// <summary>Shared axis-parameterized hit mapper (replaces the old X-only UpdateValueFromX):
    /// horizontal maps left→right, vertical maps bottom→top (bottom = Min, range-pickers.md:44).
    /// The track spans the content box exactly as the paint pass lays it out.</summary>
    private void UpdateValueFromPoint(int x, int y)
    {
        var box = LocalContentBox();
        double fraction;
        if (Orientation == Orientation.Vertical)
        {
            var trackTop = box.Y + ThumbInset;
            var trackBottom = box.Y + box.Height - ThumbInset;
            var trackLength = trackBottom - trackTop;
            if (trackLength <= 0)
                return;
            fraction = Math.Clamp((double)(trackBottom - y) / trackLength, 0, 1);
        }
        else
        {
            var trackLeft = box.X + ThumbInset;
            var trackRight = box.X + box.Width - ThumbInset;
            var trackWidth = trackRight - trackLeft;
            if (trackWidth <= 0)
                return;
            fraction = Math.Clamp((double)(x - trackLeft) / trackWidth, 0, 1);
        }

        var rawValue = Min + fraction * (Max - Min);
        var stepped = Step > 0 ? Math.Round(rawValue / Step) * Step : rawValue;
        Value = Math.Clamp(stepped, Min, Max);
    }

    public override Size MeasureOverride(Size available)
    {
        // The length axis takes the offer as it stands; only its floor and its unbounded fallback are
        // content lengths that the insets sit outside of.
        var insets = InflateByBoxInsets(Size.Empty);
        if (Orientation == Orientation.Vertical)
        {
            var h =
                HasExplicitHeight ? AuthoredHeight
                : available.Height < int.MaxValue / 2 ? Math.Max(available.Height, MinLengthVertical + insets.Height)
                : DefaultLength + insets.Height;
            var w = HasExplicitWidth ? AuthoredWidth : Tokens.ControlHeight + insets.Width;
            if (ShowValueTooltip)
                w += VerticalTooltipReserve; // the bubble sits beside the thumb — cross axis is width here
            if (ShowTicks || ShowTickLabels)
                w += VerticalRulerReserve(h - insets.Height); // the ruler strip sits beside the rail too — cross axis is width here
            return new Size(w, h);
        }
        else
        {
            var w =
                HasExplicitWidth ? AuthoredWidth
                : available.Width < int.MaxValue / 2 ? Math.Max(available.Width, MinLengthHorizontal + insets.Width)
                : DefaultLength + insets.Width;
            var h = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeight + insets.Height;
            if (ShowValueTooltip)
                h += HorizontalTooltipReserve; // the bubble sits above the thumb — cross axis is height here
            if (ShowTicks || ShowTickLabels)
                h += HorizontalRulerReserve; // the ruler strip sits below the rail — cross axis is height here
            return new Size(w, h);
        }
    }
```

`VerticalRulerReserve` takes the content height because it derives the painted track length from it (`resolvedHeight - 2 * ThumbInset`, line 468), and the paint pass lays the track inside the content box.

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui Slider`

Expected: every test in `SliderTests`, `SliderTrackStopsTests`, `SliderRebuildTests`, `SliderMeasureStabilityTests`, `SliderFillOriginTests`, `RangeSliderTests` and `AngleSliderTests` passes.

Run: `tools/warnings.sh win32ui`. Expected: no new warning under `Controls/Slider.cs`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Slider.cs tests/Darkraise.Win32UI.Tests/SliderTests.cs
git add src/Darkraise.Win32UI/Controls/Slider.cs tests/Darkraise.Win32UI.Tests/SliderTests.cs
git commit -m "fix(controls): Slider maps presses inside Padding"
```

---

### Task 20: Breadcrumb lays out, hits and measures inside Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Breadcrumb.cs:164` (`CurrentSlots`), `:167-179` (`MeasureOverride`), `:268` (overflow `AnchorRect`), `:397-409` (`SlotAt`)
- Test: `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** `NEW-1`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Paint lays the slots out with `ComputeSlots(contentArea.Width)` and offsets them by `contentArea.X`; `CurrentSlots()`, which hit-testing, activation, focus and the keyboard read, lays them out with `ComputeSlots(Width)` from x = 0. `Breadcrumb` is not a box-model control, so its insets are Padding only. Keep `CurrentSlots()` a plain expression: a later tidy task caches `ComputeSlots` (PC-22-2) and will key that cache on the width this task passes.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`, add these tests directly after `AMousePressDraggedOntoAnotherSegmentActivatesNeither` (which ends with `Assert.Equal([1], clicked);` and its `}`):

```csharp
    [Fact]
    public void WithPaddingAPressOnThePaintedItemActivatesIt()
    {
        BreadcrumbItem[] items = [new("Home"), new("Docs"), new("Page")];
        var crumb = new Breadcrumb { Items = items, Padding = new Padding(120, 3, 5, 4) };
        BreadcrumbItem? clicked = null;
        crumb.ItemClicked += item => clicked = item;
        crumb.ArrangeOverride(new Rectangle(0, 0, 600, 40));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(crumb, ctx, 600, 40);

        var docs = Assert.Single(ctx.Texts, t => t.Text == "Docs");
        int x = (int)docs.X + 1;
        crumb.OnMouseDown(MouseButton.Left, x, 20);
        crumb.OnMouseUp(MouseButton.Left, x, 20);

        Assert.Same(items[1], clicked);
    }

    [Fact]
    public void WithPaddingTheMeasureGrowsByTheInsets()
    {
        var plain = Trail(3).MeasureOverride(new Size(4000, 200));
        var padded = Trail(3);
        padded.Padding = new Padding(120, 3, 5, 4);

        var size = padded.MeasureOverride(new Size(4000, 200));

        Assert.Equal(plain.Width + 125, size.Width);
        Assert.Equal(plain.Height + 7, size.Height);
    }
```

The file already imports `Darkraise.Win32UI.Controls`, `Core`, `Graphics` and `Layout`, and has the `Trail(int)` helper.

- [ ] **Step 2: Run them and watch them fail**

Run: `tools/test.sh --project win32ui BreadcrumbTests`

Expected: two failures.
- `WithPaddingAPressOnThePaintedItemActivatesIt`: `Assert.Same() Failure` with `Actual: null`. The painted "Docs" text starts 120px further right than `SlotAt` places the Docs slot, so the press lands past it (on the current item, which raises nothing, or on no slot).
- `WithPaddingTheMeasureGrowsByTheInsets`: `Assert.Equal() Failure` (the padded measure equals the plain one).

The existing `BreadcrumbBarTests` cover a different control (`Dialogs/BreadcrumbBar.cs`) and are untouched.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Breadcrumb.cs`, replace line 164:

```csharp
    private List<Slot> CurrentSlots() => ComputeSlots(Width);
```

with:

```csharp
    // The same layout OnPaintContent draws: the content box's width, with slot X relative to its left edge.
    private List<Slot> CurrentSlots() => ComputeSlots(LocalContentBox().Width);
```

Replace `MeasureOverride` (lines 166-179, from `/// <inheritdoc />` through its closing `}`) with:

```csharp
    /// <inheritdoc />
    public override Size MeasureOverride(Size available)
    {
        float natural = 0f;
        if (_items.Count > 0)
        {
            natural = (_items.Count - 1) * SeparatorWidth;
            for (int i = 0; i < _items.Count; i++)
                natural += NaturalWidth(i);
        }
        var box = InflateByBoxInsets(new Size((int)MathF.Ceiling(natural), RowHeight));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }
```

In `Activate`, replace line 268:

```csharp
            AnchorRect = new Rectangle((int)slot.X, 0, (int)MathF.Ceiling(slot.Width), Height),
```

with:

```csharp
            AnchorRect = new Rectangle(LocalContentBox().X + (int)slot.X, 0, (int)MathF.Ceiling(slot.Width), Height),
```

Replace `SlotAt` (lines 397-409) with:

```csharp
    private int SlotAt(int x)
    {
        var slots = CurrentSlots();
        int localX = x - LocalContentBox().X;
        for (int i = 0; i < slots.Count; i++)
        {
            if (localX >= slots[i].X && localX < slots[i].X + slots[i].Width)
                return i;
        }
        return -1;
    }
```

`SlotsForTest(int width)` stays content-relative (it is `ComputeSlots(width)`), which is what the existing tests read with zero Padding.

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui Breadcrumb`

Expected: every test in `BreadcrumbTests` and `BreadcrumbBarTests` passes.

Run: `tools/warnings.sh win32ui`. Expected: no new warning under `Controls/Breadcrumb.cs`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Breadcrumb.cs tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs
git add src/Darkraise.Win32UI/Controls/Breadcrumb.cs tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs
git commit -m "fix(controls): Breadcrumb hits inside Padding"
```

### Task 21: CodeDisplay input layout and measure read the content box

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs:26-32` (`EnsureInputLayout`)
- Modify: `src/Darkraise.Win32UI/Controls/CodeDisplay.cs:531-543` (`ShowBorder`), `:846-864` (`MeasureOverride`), `:874` (`InnerBox`, deleted)
- Test: `tests/Darkraise.Win32UI.Tests/CodeDisplayPaddingTests.cs` (create)

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** ERR-44

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

After the first paint, `CodeDisplay` maps input through `_contentRect`, which `UpdateLayout(contentArea)` sets from the padded content box. Before the first paint, `EnsureInputLayout` falls back to `InnerBox()`, a fixed 1px border with no Padding (and a border even when `ShowBorder` is false), so a press before the first paint lands on the wrong line and column. `MeasureOverride` adds `BorderW * 2` whatever `ShowBorder` says and never adds Padding. `ShowBorder` changes the measured size but does not ask the host to re-measure.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Win32UI.Tests/CodeDisplayPaddingTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Padding is part of <see cref="CodeDisplay"/>'s content box: the renderer paints the text inside it, so the
/// pre-paint input layout and the measure must read the same box.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayPaddingTests
{
    // Lines: 0 "line one" (len 8), 1 "  two" (len 5), 2 "third line here" (len 15)
    private const string Doc = "line one\n  two\nthird line here";

    public CodeDisplayPaddingTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(Padding padding) =>
        new()
        {
            Code = Doc,
            Width = 400,
            Height = 200,
            ReadOnly = false,
            Padding = padding,
        };

    private sealed class RelayoutSpyHost : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout() => LayoutCount++;
    }

    [Fact]
    public void APressBeforeTheFirstPaint_LandsWhereThePaddedTextIsPainted()
    {
        var padding = new Padding(48, 32, 0, 0);
        var painted = Editor(padding);
        VisualTreeRenderer.Render(painted, new RecordingDrawingContext(), painted.Width, painted.Height);
        var (x, y) = painted.PointAtForTest(1, 3);

        // Never painted, so its input runs on the pre-paint fallback layout.
        var fresh = Editor(padding);
        fresh.OnMouseDown(MouseButton.Left, x, y);
        fresh.OnMouseUp(MouseButton.Left, x, y);

        Assert.Equal((1, 3), (fresh.CaretLine, fresh.CaretColumn));
    }

    [Fact]
    public void TheMeasureAddsThePaddingAndTheBorderAroundTheContent()
    {
        var unbounded = new Size(int.MaxValue, int.MaxValue);
        var plain = new CodeDisplay { Code = Doc }.MeasureOverride(unbounded);
        var padded = new CodeDisplay { Code = Doc, Padding = new Padding(10, 6, 14, 8) }.MeasureOverride(unbounded);
        var borderless = new CodeDisplay { Code = Doc, ShowBorder = false }.MeasureOverride(unbounded);

        Assert.Equal((24, 14), (padded.Width - plain.Width, padded.Height - plain.Height));
        Assert.Equal((2, 2), (plain.Width - borderless.Width, plain.Height - borderless.Height));
    }

    [Fact]
    public void TogglingShowBorder_AsksTheHostToRelayout()
    {
        var host = new RelayoutSpyHost { IsVisualNode = false };
        var cd = new CodeDisplay { Code = Doc };
        host.Add(cd);
        int before = host.LayoutCount;

        cd.ShowBorder = false;

        Assert.True(host.LayoutCount > before, $"expected the host to re-measure, but PerformLayout stayed at {before}");
    }
}
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui CodeDisplayPaddingTests`

Expected: 3 FAIL.
- `APressBeforeTheFirstPaint_LandsWhereThePaddedTextIsPainted`: expected `(1, 3)`, actual a later line or column (the fallback layout starts the text 47px left and 31px above where it was painted).
- `TheMeasureAddsThePaddingAndTheBorderAroundTheContent`: expected `(24, 14)`, actual `(0, 0)`.
- `TogglingShowBorder_AsksTheHostToRelayout`: the assertion message reports `PerformLayout stayed at 0`.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs`, replace `EnsureInputLayout` (lines 26-32):

```csharp
    private void EnsureInputLayout()
    {
        EnsureMetrics();
        EnsureTokens();
        if (_contentRect.Width <= 0 || _contentRect.Height <= 0)
            UpdateLayout(LocalContentBox());
    }
```

In `src/Darkraise.Win32UI/Controls/CodeDisplay.cs`, replace the `ShowBorder` property (lines 532-543) with:

```csharp
    public bool ShowBorder
    {
        get => _showBorder;
        set
        {
            if (_showBorder == value)
                return;
            _showBorder = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
            RequestHostLayout();
        }
    }
```

In the same file, replace `MeasureOverride` (lines 846-864) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        EnsureMetrics();
        EnsureTokens();

        int gutterW = GutterWidth();
        var desired = InflateByBoxInsets(
            new Size(
                gutterW + TextLeftPad + (int)Math.Ceiling(_maxLineCols * _charWidth) + ScrollbarSize,
                VisibleRowCount() * _lineHeight + TopPad + BottomPad
            )
        );

        int w =
            HasExplicitWidth ? AuthoredWidth
            : available.Width is > 0 and < int.MaxValue / 2 ? Math.Min(desired.Width, available.Width)
            : desired.Width;
        int h =
            HasExplicitHeight ? AuthoredHeight
            : available.Height is > 0 and < int.MaxValue / 2 ? Math.Min(desired.Height, available.Height)
            : desired.Height;
        return new Size(w, h);
    }
```

In the same file, delete the line (line 874):

```csharp
    private Rectangle InnerBox() => new(BorderW, BorderW, Math.Max(0, Width - BorderW * 2), Math.Max(0, Height - BorderW * 2));
```

`BorderW` stays: `ComputeBoxStyle` still reads it.

- [ ] **Step 4: Run the tests, warnings and a capture**

Run: `tools/test.sh --project win32ui CodeDisplayPaddingTests` — expected: 3 PASS.
Run: `tools/test.sh --project win32ui CodeDisplay` — expected: every CodeDisplay test PASS.
Run: `csharpier format src/Darkraise.Win32UI/Controls/CodeDisplay.cs src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs tests/Darkraise.Win32UI.Tests/CodeDisplayPaddingTests.cs`
Run: `tools/warnings.sh win32ui Controls/CodeDisplay` — expected: no warning in the touched files.
Run: `tools/capture.sh --mode dark,light "CodeDisplay"` and open both printed PNGs with the Read tool. A borderless `CodeDisplay` now measures 2px smaller on each axis. In the "ShowBorder = false (full-bleed)" block, the code line must still show in full (no clipped glyph at the bottom or the trailing edge), and the bordered block next to it must look as before.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/CodeDisplay.cs src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs tests/Darkraise.Win32UI.Tests/CodeDisplayPaddingTests.cs
git commit -m "fix(codedisplay): map input inside Padding"
```

### Task 22: ColorPicker parts map the pointer inside the content box

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs:141-146` (`ColorSpectrum.MeasureOverride`), `:164` (`ContentAreaForPointer`), `:444-460` (`HueSlider.MeasureOverride`, `UpdateFromX`), `:655-666` (`AlphaSlider.MeasureOverride`, `UpdateFromX`)
- Test: `tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs` (insert before line 417, `// ── Default-off byte compatibility (acceptance criterion) ──`)

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** ERR-45

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

All three parts paint inside `contentArea`, but `ColorSpectrum.ContentAreaForPointer()` is `(0, 0, Width, Height)` and `HueSlider.UpdateFromX` and `AlphaSlider.UpdateFromX` divide `localX` by `Width`. With Padding, a press on the painted ring moves the value away from what the ring shows. The three measures ignore Padding. Spec 5.2 also asks `ColorSwatchButton.Active` to call `RequestHostLayout()` because its border widens from 1px to 2px; this plan does not, because `ColorSwatchButton.MeasureOverride` returns `Diameter` whatever the border is (`ColorPickerParts.cs:364-365`), so the relayout would re-measure to the same size (plan Assumptions).

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs`, insert this block directly above the line `    // ── Default-off byte compatibility (acceptance criterion) ──` (line 417):

```csharp
    // ── Padding: pointer mapping and measure read the content box (spec 5.2) ──

    private static (float X, float Y) PaintedRingCentre(Control part)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(part, ctx, part.Width, part.Height);
        var ring = Assert.Single(ctx.Rects, r => r.Op == "FillEllipse");
        return (ring.X + ring.W / 2f, ring.Y + ring.H / 2f);
    }

    [Fact]
    public void ColorSpectrum_PressOnThePaintedRing_KeepsItsSaturationAndValue_WithPadding()
    {
        var spectrum = new ColorSpectrum
        {
            Width = 240,
            Height = 160,
            Padding = new Padding(20),
            Saturation = 25,
            Value = 50,
        };
        var (cx, cy) = PaintedRingCentre(spectrum);
        spectrum.Saturation = 0;
        spectrum.Value = 0;

        spectrum.OnMouseDown(MouseButton.Left, (int)MathF.Round(cx), (int)MathF.Round(cy));

        Assert.Equal(25.0, spectrum.Saturation, 3);
        Assert.Equal(50.0, spectrum.Value, 3);
    }

    [Fact]
    public void HueSlider_PressOnThePaintedRing_KeepsItsHue_WithPadding()
    {
        var hue = new HueSlider
        {
            Width = 240,
            Height = 14,
            Padding = new Padding(20, 0),
            Hue = 90,
        };
        var (cx, cy) = PaintedRingCentre(hue);
        hue.Hue = 0;

        hue.OnMouseDown(MouseButton.Left, (int)MathF.Round(cx), (int)MathF.Round(cy));

        Assert.Equal(90.0, hue.Hue, 3);
    }

    [Fact]
    public void AlphaSlider_PressOnThePaintedRing_KeepsItsAlpha_WithPadding()
    {
        var slider = new AlphaSlider
        {
            Width = 240,
            Height = 14,
            Padding = new Padding(20, 0),
            Hue = 200,
            Alpha = 51,
        };
        var (cx, cy) = PaintedRingCentre(slider);
        slider.Alpha = 255;

        slider.OnMouseDown(MouseButton.Left, (int)MathF.Round(cx), (int)MathF.Round(cy));

        Assert.Equal(51, slider.Alpha);
    }

    [Fact]
    public void ColorParts_Unbounded_MeasureGrowsByThePadding()
    {
        var unbounded = new Size(int.MaxValue, int.MaxValue);
        var padding = new Padding(10, 6, 14, 8);

        Assert.Equal(new Size(264, 174), new ColorSpectrum { Padding = padding }.MeasureOverride(unbounded));
        Assert.Equal(new Size(264, 28), new HueSlider { Padding = padding }.MeasureOverride(unbounded));
        Assert.Equal(new Size(264, 28), new AlphaSlider { Padding = padding }.MeasureOverride(unbounded));
        // A bounded width still stretches: the parts fill their row.
        Assert.Equal(300, new HueSlider { Padding = padding }.MeasureOverride(new Size(300, 40)).Width);
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui ColorPickerTests`

Expected: 4 FAIL, every other `ColorPickerTests` test PASS.
- `ColorSpectrum_PressOnThePaintedRing_KeepsItsSaturationAndValue_WithPadding`: expected 25, actual about 29.167 (70 / 240 instead of 50 / 200).
- `HueSlider_PressOnThePaintedRing_KeepsItsHue_WithPadding`: expected 90, actual 105.
- `AlphaSlider_PressOnThePaintedRing_KeepsItsAlpha_WithPadding`: expected 51, actual 64.
- `ColorParts_Unbounded_MeasureGrowsByThePadding`: expected `Size { Width = 264, Height = 174 }`, actual `Size { Width = 240, Height = 160 }`.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs`:

Replace `ColorSpectrum.MeasureOverride` (lines 141-146) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        var natural = InflateByBoxInsets(new Size(240, SquareHeight));
        int w = HasExplicitWidth ? AuthoredWidth : (available.Width is > 0 and < int.MaxValue / 2 ? available.Width : natural.Width);
        int h = HasExplicitHeight ? AuthoredHeight : natural.Height;
        return new Size(w, h);
    }
```

Replace line 164:

```csharp
    private Rectangle ContentAreaForPointer() => new(0, 0, Width, Height);
```

with:

```csharp
    private Rectangle ContentAreaForPointer() => LocalContentBox();
```

Replace `HueSlider.MeasureOverride` and `HueSlider.UpdateFromX` (lines 444-460) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        var natural = InflateByBoxInsets(new Size(240, Thickness));
        int w = HasExplicitWidth ? AuthoredWidth : (available.Width is > 0 and < int.MaxValue / 2 ? available.Width : natural.Width);
        int h = HasExplicitHeight ? AuthoredHeight : natural.Height;
        return new Size(w, h);
    }

    private void UpdateFromX(int localX)
    {
        var area = LocalContentBox();
        float w = System.Math.Max(1, area.Width);
        double hue = System.Math.Clamp((localX - area.X) / w * 360.0, 0, 360);
        if (hue == _hue)
            return;
        _hue = hue;
        Invalidate();
        Changed?.Invoke();
    }
```

Replace `AlphaSlider.MeasureOverride` and `AlphaSlider.UpdateFromX` (lines 655-666) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        var natural = InflateByBoxInsets(new Size(240, Thickness));
        int w = HasExplicitWidth ? AuthoredWidth : (available.Width is > 0 and < int.MaxValue / 2 ? available.Width : natural.Width);
        int h = HasExplicitHeight ? AuthoredHeight : natural.Height;
        return new Size(w, h);
    }

    private void UpdateFromX(int localX)
    {
        var area = LocalContentBox();
        float w = System.Math.Max(1, area.Width);
        SetAlpha((localX - area.X) / w * 255.0);
    }
```

None of the three parts has a border, so at zero Padding every size and mapping is unchanged.

- [ ] **Step 4: Run the tests and warnings**

Run: `tools/test.sh --project win32ui ColorPickerTests` — expected: every test PASS.
Run: `csharpier format src/Darkraise.Win32UI/Controls/ColorPickerParts.cs tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs`
Run: `tools/warnings.sh win32ui Controls/ColorPickerParts.cs` — expected: no warning.

No capture: at zero Padding the parts paint and measure exactly as before.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/ColorPickerParts.cs tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs
git commit -m "fix(colorpicker): map pointer inside Padding"
```

### Task 23: ImageView zoom anchor and CanPan read the content box

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ImageView.cs:144-154` (`CanPan`), `:163-176` (`ZoomByAtWindowPoint`)
- Test: `tests/Darkraise.Win32UI.Tests/ImageViewZoomTests.cs:1-38` (theory rows), plus one new test

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** ERR-46

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Paint lays the image out inside `contentArea`, and pixel picking reads `_paintedRect`, so both already follow Padding. `ZoomByAtWindowPoint` anchors on `(Width / 2, Height / 2)` and `CanPan` fits the image to `(Width, Height)`. With an asymmetric Padding the zoom drifts the image point under the cursor, and an image that overflows only the padded box cannot be dragged.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/ImageViewZoomTests.cs`, add `using Darkraise.Win32UI.Layout;` after `using Darkraise.Win32UI.Graphics;`, then replace the theory head and the view construction (lines 12-27):

```csharp
    [Theory]
    [InlineData(ImageSizeMode.None)]
    [InlineData(ImageSizeMode.Fit)]
    [InlineData(ImageSizeMode.Fill)]
    public void WheelZoom_PreservesImagePoint_UnderOffsetWindowPoint(ImageSizeMode mode)
    {
        using var parent = new Panel { X = 100, Y = 60 };
        using var view = new ImageView
        {
            X = 17,
            Y = 11,
            Width = 200,
            Height = 120,
            SizeMode = mode,
        };
```

with:

```csharp
    [Theory]
    [InlineData(ImageSizeMode.None, 0, 0)]
    [InlineData(ImageSizeMode.Fit, 0, 0)]
    [InlineData(ImageSizeMode.Fill, 0, 0)]
    [InlineData(ImageSizeMode.None, 40, 20)]
    [InlineData(ImageSizeMode.Fit, 40, 20)]
    [InlineData(ImageSizeMode.Fill, 40, 20)]
    public void WheelZoom_PreservesImagePoint_UnderOffsetWindowPoint(ImageSizeMode mode, int padLeft, int padTop)
    {
        using var parent = new Panel { X = 100, Y = 60 };
        using var view = new ImageView
        {
            X = 17,
            Y = 11,
            Width = 200,
            Height = 120,
            SizeMode = mode,
            Padding = new Padding(padLeft, padTop, 0, 0),
        };
```

The rest of that test body stays as it is. Then insert this test after `ClampedZoom_DoesNotDrift_AndFitRecenters` (before `private static (float X, float Y) ImagePoint`):

```csharp
    [Fact]
    public void AnImageThatOverflowsOnlyThePaddedBox_StillPans()
    {
        // 180x100 at native size fits the 200x120 control but not its 160x80 content box.
        using var view = new ImageView
        {
            Width = 200,
            Height = 120,
            SizeMode = ImageSizeMode.None,
            Padding = new Padding(20),
        };
        view.SetImage(new byte[180 * 100 * 4], 180, 100);

        Assert.True(view.CanPan);
        view.OnMouseDown(MouseButton.Left, 100, 60);
        view.OnMouseMove(90, 55);
        view.OnMouseUp(MouseButton.Left, 90, 55);
        Assert.Equal((-10f, -5f), view.TestGetPanOffset());
    }

```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui ImageViewZoomTests`

Expected: 4 FAIL, 4 PASS.
- The three `WheelZoom_PreservesImagePoint_UnderOffsetWindowPoint` rows with `padLeft: 40, padTop: 20` fail on `Assert.Equal(before.X, after.X, 0.0001f)`: the anchor sits 20px left and 10px above the content box's centre, so the image point moves.
- `AnImageThatOverflowsOnlyThePaddedBox_StillPans` fails on `Assert.True(view.CanPan)`.
- The three zero-padding rows and `ClampedZoom_DoesNotDrift_AndFitRecenters` pass.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/ImageView.cs`, replace the `CanPan` property (lines 144-154) with:

```csharp
    public bool CanPan
    {
        get
        {
            if (!HasImage)
                return false;
            var box = LocalContentBox();
            if (box.Width <= 0 || box.Height <= 0)
                return false;
            var (dest, _) = ImageFit.Compute(SizeMode, _imgW, _imgH, box.Width, box.Height);
            float native = SizeMode == ImageSizeMode.None ? UiScale : 1f;
            return dest.Width * _zoom / native > box.Width + 0.5f || dest.Height * _zoom / native > box.Height + 0.5f;
        }
    }
```

Replace `ZoomByAtWindowPoint` (lines 163-176) with:

```csharp
    public void ZoomByAtWindowPoint(float factor, int windowX, int windowY)
    {
        var (x, y) = Core.CoordinateMapper.FromWindow(this, windowX, windowY);
        float previous = _zoom;
        float previousPanX = _panX;
        float previousPanY = _panY;
        ZoomBy(factor);
        if (_zoom == previous || !CanPan)
            return;
        float ratio = _zoom / previous;
        // ComputeDrawRect centres the image on the content box, so the anchor is measured from its centre.
        var box = LocalContentBox();
        _panX = previousPanX * ratio + (x - (box.X + box.Width / 2f)) * (1f - ratio);
        _panY = previousPanY * ratio + (y - (box.Y + box.Height / 2f)) * (1f - ratio);
        Invalidate();
    }
```

`ImageView` has no border of its own, so at zero Padding both members compute exactly what they did.

- [ ] **Step 4: Run the tests and warnings**

Run: `tools/test.sh --project win32ui ImageViewZoomTests` — expected: 8 PASS.
Run: `tools/test.sh --project win32ui ImageView` — expected: every ImageView test PASS.
Run: `csharpier format src/Darkraise.Win32UI/Controls/ImageView.cs tests/Darkraise.Win32UI.Tests/ImageViewZoomTests.cs`
Run: `tools/warnings.sh win32ui Controls/ImageView.cs` — expected: no warning.

No capture: zoom and pan state is not reachable by a capture, and nothing changes at zero Padding.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/ImageView.cs tests/Darkraise.Win32UI.Tests/ImageViewZoomTests.cs
git commit -m "fix(imageview): zoom and pan inside Padding"
```

### Task 24: ListBox rows, hit-testing and measure read the content box

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ListBox.cs:156` (`ShowBorder`), `:323` (`ViewHeight`), `:687-692` (hover index in `OnMouseMove`), `:1082-1098` (`MeasureOverride`), `:1110-1129` (`RowContentRect` and its summary), `:1159-1164` (`ItemIndexAt`)
- Modify (comments only): `tests/Darkraise.Win32UI.Tests/ListBoxHoverTests.cs:21,61,137-138`, `tests/Darkraise.Win32UI.Tests/ListBoxActivateTests.cs:18`, `tests/Darkraise.Win32UI.Tests/ListBoxSelectionTests.cs:61`
- Test: `tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs` (create)

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** ERR-47

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

Rule S: reducible 2, so the task stays whole. Risk is 2 because `RowContentRect` is read by the paint pass, the hosted-row hit path, `RowEditor` consumers (the file dialog's new-folder row) and the context menu.

The paint pass already lays the plain rows and their hover and selection fills out inside `contentArea` (`ListBox.cs:466-530`). Everything else reads the border only: `RowContentRect` (`border + fillInset`, `Width - ...`), `ItemIndexAt`, `ViewHeight` (`Height - 2`), and the hover index in `OnMouseMove`, which uses its own `(y - 2 + offset) / ItemStride` without even the border. Hosted rows (`HostedContentRect` derives from `RowContentRect`) therefore ignore Padding, and with Padding a hover or a right press lands on a different row from the one painted under the pointer. `MeasureOverride` ignores Padding. `ShowBorder` is an auto-property that never rebuilds the cached box style, so once the content box is read from that style a later `ShowBorder` change would leave the rows on the old border; the setter gets the Win32UI boolean-toggle contract (`InvalidateBoxStyle(animate: false)` plus `RequestHostLayout()`).

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Padding is part of <see cref="ListBox"/>'s content box. The paint pass lays the rows out inside the box the
/// renderer hands it, so <see cref="ListBox.RowContentRect"/>, the hover and press row and the measure must read
/// the same box (spec 5.2).
/// </summary>
[Collection("ThemeManager")]
public class ListBoxPaddingTests
{
    public ListBoxPaddingTests() => ThemeManager.Initialize();

    // ItemHeight 20 -> ItemStride 22.
    private static ListBox MakeList(Padding padding, int items, int height)
    {
        var list = new ListBox
        {
            Width = 200,
            Height = height,
            ItemHeight = 20,
            Padding = padding,
        };
        for (int i = 0; i < items; i++)
            list.Items.Add($"Item {i}");
        list.SelectedIndex = 1;
        return list;
    }

    /// <summary>The selection fill the real render pass paints behind row 1.</summary>
    private static RecordingDrawingContext.RecordedRect PaintedSelection(ListBox list)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(list, ctx, list.Width, list.Height);
        var accent = ThemeManager.Current.Primary.Base;
        return Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color.R == accent.R && r.Color.G == accent.G && r.Color.B == accent.B
        );
    }

    private static Rectangle AsRectangle(RecordingDrawingContext.RecordedRect r) => new((int)r.X, (int)r.Y, (int)r.W, (int)r.H);

    [Theory]
    [InlineData(30, 24, 10, 6, 3, 200)]
    // Eight rows (ContentHeight 178) fit the 180px bordered box but not the 160px padded one, so only the
    // padded box reserves the scrollbar strip.
    [InlineData(0, 10, 0, 10, 8, 182)]
    public void RowContentRect_IsTheRowThePaintPassFills(int left, int top, int right, int bottom, int items, int height)
    {
        var list = MakeList(new Padding(left, top, right, bottom), items, height);

        var fill = PaintedSelection(list);

        Assert.Equal(AsRectangle(fill), list.RowContentRect(1));
    }

    [Theory]
    [InlineData(30, 24, 10, 6)]
    [InlineData(8, 40, 8, 0)]
    public void AHoverAndAPressOnThePaintedRow_HitThatRow(int left, int top, int right, int bottom)
    {
        var list = MakeList(new Padding(left, top, right, bottom), items: 3, height: 200);
        var fill = PaintedSelection(list);
        int x = (int)(fill.X + fill.W / 2f);
        int y = (int)(fill.Y + fill.H / 2f);

        list.OnMouseMove(x, y);
        Assert.Equal(1, list.HoveredIndexForTest);

        list.OnMouseDown(MouseButton.Right, x, y);
        Assert.Equal(1, list.LastContextIndexForTest);
    }

    [Fact]
    public void TheMeasureAddsThePaddingToTheRowsAndTheDefaultWidth()
    {
        var available = new Size(400, 1000);
        var plain = new ListBox { ItemHeight = 20 };
        var padded = new ListBox { ItemHeight = 20, Padding = new Padding(10, 6, 14, 8) };
        plain.Items.AddRange(["A", "B", "C"]);
        padded.Items.AddRange(["A", "B", "C"]);

        var p = plain.MeasureOverride(available);
        var q = padded.MeasureOverride(available);

        Assert.Equal((24, 14), (q.Width - p.Width, q.Height - p.Height));
    }

    [Fact]
    public void ShowBorderTurnedOffAfterAPaint_MovesTheRowsOntoTheNewBox()
    {
        var list = MakeList(Padding.Zero, items: 3, height: 200);
        _ = PaintedSelection(list);

        list.ShowBorder = false;
        var fill = PaintedSelection(list);

        Assert.Equal(2f, fill.X); // the 2px fill inset alone: no border left
        Assert.Equal(AsRectangle(fill), list.RowContentRect(1));
    }
}
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui ListBoxPaddingTests`

Expected: 6 FAIL.
- `RowContentRect_IsTheRowThePaintPassFills` (both rows): the painted fill starts at X 33 and Y 49 (first row), or at Y 35 with the strip reserved (second row); `RowContentRect(1)` reports X 3 and Y 25 with the full 194px width.
- `AHoverAndAPressOnThePaintedRow_HitThatRow` (both rows): `HoveredIndexForTest` is 2 (first row) or -1 (second row), not 1.
- `TheMeasureAddsThePaddingToTheRowsAndTheDefaultWidth`: expected `(24, 14)`, actual `(0, 0)`.
- `ShowBorderTurnedOffAfterAPaint_MovesTheRowsOntoTheNewBox`: expected X 2, actual 3 (the stale cached style still carries the 1px border).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/ListBox.cs`:

Replace line 156:

```csharp
    public bool ShowBorder { get; set; } = true;
```

with:

```csharp
    public bool ShowBorder
    {
        get => _showBorder;
        set
        {
            if (_showBorder == value)
                return;
            _showBorder = value;
            InvalidateBoxStyle(animate: false);
            RequestHostLayout();
        }
    }

    private bool _showBorder = true;
```

Line 156 has no summary comment above it (line 155 is `SelectionMode`), so none moves.

Replace line 323:

```csharp
    private int ViewHeight => Height - (ShowBorder ? 2 : 0);
```

with:

```csharp
    private int ViewHeight => LocalContentBox().Height;
```

In `OnMouseMove`, replace lines 687-692:

```csharp
        int newHovered = -1;
        if (!_scrollbar.IsHovered)
        {
            var index = (y - 2 + _scroller.Offset) / ItemStride;
            newHovered = index >= 0 && index < _items.Count ? index : -1;
        }
```

with:

```csharp
        int newHovered = _scrollbar.IsHovered ? -1 : ItemIndexAt(y);
```

Replace `MeasureOverride` (lines 1082-1098) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        const int vertPad = 4;

        int h;
        if (HasExplicitHeight)
        {
            h = AuthoredHeight;
        }
        else
        {
            var visibleItems = Math.Min(_items.Count, 6);
            int rows = visibleItems * ItemStride - (visibleItems > 0 ? 2 : 0) + vertPad;
            h = InflateByBoxInsets(new Size(0, rows)).Height;
        }

        // 200 is the bordered default width; Padding widens it rather than narrowing the rows.
        var w = HasExplicitWidth ? AuthoredWidth : Math.Min(200 + Padding.Horizontal, available.Width);
        return new Size(w, h);
    }
```

Replace `RowContentRect` and its summary (lines 1110-1129) with:

```csharp
    /// <summary>
    /// The row's content rectangle in the list's own coordinates (the space of OnMouseDown's x/y),
    /// matching the render inset so hit-testing lands exactly where the content was drawn. The one
    /// source of row geometry: the paint pass, the hosted-control hit-test, <see cref="ItemIndexAt"/>
    /// (its inverse), and any <see cref="RowEditor"/> overlay all read it, so none of them can drift.
    /// Re-deriving it from <see cref="ItemHeight"/> would miss the +2 stride, the content box (border and
    /// <see cref="Control.Padding"/>), the top pad, the fill inset, and the scrollbar reserve.
    /// </summary>
    internal Layout.Rectangle RowContentRect(int index)
    {
        var box = LocalContentBox();
        int reserve = ContentHeight > box.Height ? ScrollbarPainter.StripWidth : 0;
        const int fillInset = 2;
        const int topPad = 2;
        int x = box.X + fillInset;
        int y = box.Y + topPad + index * ItemStride - _scroller.Offset;
        int width = Math.Max(0, box.Width - fillInset * 2 - reserve);
        return new Layout.Rectangle(x, y, width, ItemHeight);
    }
```

Before replacing, compare the current summary at lines 1110-1118 with the one above: only the sentence beginning "Re-deriving it" changes (it named "the border"; it now names the content box). If the current summary differs in any other sentence, keep that sentence as it is.

Replace `ItemIndexAt` (lines 1159-1164) with:

```csharp
    /// <summary>The row index under a control-local y, or -1 when outside the item set.</summary>
    private int ItemIndexAt(int y)
    {
        int index = (y - LocalContentBox().Y - 2 + _scroller.Offset) / ItemStride;
        return index >= 0 && index < _items.Count ? index : -1;
    }
```

The hover index now also counts the 1px border, so three test comments that spell out the old arithmetic are updated (comments only, no assertion changes):
- `tests/Darkraise.Win32UI.Tests/ListBoxHoverTests.cs:21`: `[2 + i*22, 2 + (i+1)*22)` becomes `[3 + i*22, 3 + (i+1)*22)`.
- `tests/Darkraise.Win32UI.Tests/ListBoxHoverTests.cs:61`: `// row 1 spans [24, 46)` becomes `// row 1 spans [25, 47)`.
- `tests/Darkraise.Win32UI.Tests/ListBoxHoverTests.cs:137-138`: `(y - 2 + offset) / ItemStride = (10 - 2 + 100) / 26 = 4` becomes `(y - 3 + offset) / ItemStride = (10 - 3 + 100) / 26 = 4`, and `(10 - 2) / 26 = 0` becomes `(10 - 3) / 26 = 0`.
- `tests/Darkraise.Win32UI.Tests/ListBoxActivateTests.cs:18` and `tests/Darkraise.Win32UI.Tests/ListBoxSelectionTests.cs:61`: `[2 + i*22, 2 + (i+1)*22)` becomes `[3 + i*22, 3 + (i+1)*22)`.

- [ ] **Step 4: Run the tests and warnings**

Run: `tools/test.sh --project win32ui ListBoxPaddingTests` — expected: 6 PASS.
Run: `tools/test.sh --project win32ui ListBox` — expected: every ListBox test PASS (hover, selection, activate, scrollbar, hosting, row editor, context menu).
Run: `tools/test.sh --project win32ui FileBrowser` — expected: PASS (the file dialog's row editor reads `RowContentRect`).
Run: `tools/test.sh --project win32ui ComboBox` — expected: PASS (dropdown lists are ListBoxes).
Run: `csharpier format src/Darkraise.Win32UI/Controls/ListBox.cs tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs tests/Darkraise.Win32UI.Tests/ListBoxHoverTests.cs tests/Darkraise.Win32UI.Tests/ListBoxActivateTests.cs tests/Darkraise.Win32UI.Tests/ListBoxSelectionTests.cs`
Run: `tools/warnings.sh win32ui Controls/ListBox` — expected: no warning.

No capture: at zero Padding the paint pass is unchanged (it already read `contentArea`), and the measure is unchanged; the hover index moves 1 px to match the painted rows, which the five edited test comments record.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/ListBox.cs tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs tests/Darkraise.Win32UI.Tests/ListBoxHoverTests.cs tests/Darkraise.Win32UI.Tests/ListBoxActivateTests.cs tests/Darkraise.Win32UI.Tests/ListBoxSelectionTests.cs
git commit -m "fix(listbox): lay rows out inside Padding"
```

### Task 25: Textarea hit-testing, EDIT size and measure read the content box

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Textarea.cs:244-268` (new `PaintedArea`, `ContentOverflows`), `:272-282` (`MeasureOverride`), `:296-307` (`RepositionEditInWindow`), `:546-552` (`CharIndexFromPoint`), `:574-579` (`OnMouseDown`), `:611-637` (`OnMouseMove`)
- Modify: `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs:912` (new "Padding" section before the "Submit (Ctrl+Enter)" section)
- Test: `tests/Darkraise.Win32UI.Tests/TextareaTests.cs` (append two tests; add one `using`)

**Interfaces:**
- Consumes: C1 `Control.LocalContentBox()`
- Produces: nothing

**Triage:** ERR-53

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Paint runs `TextRegion(contentArea)`, but six geometry sites build `new Rectangle(0, 0, Width, Height)`: `ContentOverflows`, `RepositionEditInWindow` (the native EDIT's size, which sets the wrap width), `CharIndexFromPoint`, and the grip and scrollbar tests in `OnMouseDown` and `OnMouseMove`. Even at zero Padding the box border makes them 1px off what is painted; with Padding a press on the painted resize grip misses it, a click maps to the wrong character, and the EDIT wraps wider than the painted text. In a window tree the renderer paints the field as a visual node and hands it the content box; `TextBox.OnPaint` (its own HWND path, `TextBox.cs:1131-1143`) hands it `(0, 0, w, h)`, so a private `PaintedArea()` returns whichever box paint receives. The measure counts the border through Textarea's own `Border` constant (TextRegion insets it inside the box), so routing it through `InflateByBoxInsets` would count the border twice; it adds Padding directly instead.

`CharIndexFromPoint` and `RepositionEditInWindow` need a live native EDIT, which no test may create, so Step 6 checks them by driving the Win32UI Demo. No demo page has a padded Textarea, so this task adds one (which also meets the demo-entry rule for the padded state).

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/TextareaTests.cs`, add `using Darkraise.Win32UI.Graphics;` after `using Darkraise.Win32UI.Core;`. Then add these two tests at the end of the class, just before its closing `}`:

```csharp
    // ── Padding: the content box drives hit-testing and measure (spec 5.2) ──

    [Fact]
    public void Padding_grows_the_measure()
    {
        var plain = Make().MeasureOverride(new Size(400, 1000));
        var padded = new Textarea { LineHeightOverrideForTest = Lh, Padding = new Padding(10, 6, 14, 8) }.MeasureOverride(
            new Size(400, 1000)
        );

        Assert.Equal((24, 14), (padded.Width - plain.Width, padded.Height - plain.Height));
    }

    [Fact]
    public void Resize_grip_press_lands_on_the_painted_grip_with_padding()
    {
        var spy = new RelayoutSpyHost { IsVisualNode = false };
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Width = 200,
            Height = 120,
            Resize = TextareaResize.Vertical,
            Padding = new Padding(0, 0, 24, 24),
        };
        spy.Add(ta);
        ta.IsVisualNode = true;
        ta.CursorScreenYForTests = 500;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(ta, ctx, ta.Width, ta.Height);
        var grip = ctx.Rects.Where(r => r.Op == "DrawLine" && r.Thickness == 1.5f).ToList();
        Assert.Equal(3, grip.Count);
        int right = (int)grip.Max(r => r.X + r.W);
        int bottom = (int)grip.Max(r => r.Y + r.H);

        ta.OnMouseDown(MouseButton.Left, right - 2, bottom - 2);
        ta.CursorScreenYForTests = 540;
        ta.OnMouseMove(right - 2, bottom + 38);
        ta.OnMouseUp(MouseButton.Left, right - 2, bottom + 38);

        Assert.Equal(160, ta.Height);
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui TextareaTests`

Expected: 2 FAIL, every other `TextareaTests` test PASS.
- `Padding_grows_the_measure`: expected `(24, 14)`, actual `(0, 0)`.
- `Resize_grip_press_lands_on_the_painted_grip_with_padding`: expected 160, actual 120 (the grip is painted at about (171, 91) while the press test looks at x 184-199, y 104-119).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Textarea.cs`:

Directly above the `TextRegion` summary (line 244, `/// <summary>The text region inside border/padding, above the counter strip.</summary>`), insert:

```csharp
    /// <summary>
    /// The box <see cref="OnPaintContent"/> receives: the content box when the renderer paints this field as a
    /// visual node, the whole client when <see cref="TextBox"/>'s own HWND paint path does.
    /// </summary>
    private Rectangle PaintedArea() => IsVisualNode ? LocalContentBox() : new Rectangle(0, 0, Width, Height);

```

Replace `ContentOverflows` (lines 263-268) with:

```csharp
    private bool ContentOverflows()
    {
        var (_, _, _, th) = TextRegion(PaintedArea());
        return LineCount * LineHeight > th + 0.5f;
    }
```

Replace `MeasureOverride` (lines 272-282) with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        // 360 is the bordered default width; Padding widens it rather than narrowing the text.
        int w = HasExplicitWidth ? AuthoredWidth : Math.Min(360 + Padding.Horizontal, available.Width);
        if (HasExplicitHeight)
            return new Size(w, AuthoredHeight);

        int rows = Math.Max(1, AutoGrow ? Math.Clamp(LineCount, MinRows, MaxRows) : Rows);
        _arrangedRows = rows;
        // The border is already counted by Border (TextRegion insets it), so only Padding is added here.
        float h = rows * LineHeight + 2 * Border + 2 * PadTop + CounterStripHeight + Padding.Vertical;
        return new Size(w, (int)Math.Ceiling(h));
    }
```

In `RepositionEditInWindow`, replace line 301:

```csharp
        var (_, _, w, h) = TextRegion(new Rectangle(0, 0, Width, Height));
```

with:

```csharp
        var (_, _, w, h) = TextRegion(PaintedArea());
```

In `CharIndexFromPoint`, replace line 551:

```csharp
        var area = new Rectangle(0, 0, Width, Height);
```

with:

```csharp
        var area = PaintedArea();
```

In `OnMouseDown`, replace line 578 (`            var area = new Rectangle(0, 0, Width, Height);`) with:

```csharp
            var area = PaintedArea();
```

In `OnMouseMove`, replace the minimum-height line (line 615):

```csharp
            int min = (int)(2 * LineHeight) + 2 * Border + 2 * PadTop + CounterStripHeight;
```

with:

```csharp
            int min = (int)(2 * LineHeight) + 2 * Border + 2 * PadTop + CounterStripHeight + Padding.Vertical;
```

then replace line 628 (`            var area = new Rectangle(0, 0, Width, Height);`, inside `if (_scrollDragging)`) with:

```csharp
            var area = PaintedArea();
```

and line 636 (`        var bounds = new Rectangle(0, 0, Width, Height);`) with:

```csharp
        var bounds = PaintedArea();
```

After these edits, `rg -n "new Rectangle\(0, 0, Width, Height\)" src/Darkraise.Win32UI/Controls/Textarea.cs` prints exactly one line: the fallback inside `PaintedArea`.

In `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs`, insert this section directly above the line `        stack.Add(Section("Submit (Ctrl+Enter)", SubmitDemoCode, BuildSubmitDemo()));` (line 912):

```csharp
        stack.Add(
            Section(
                "Padding",
                """
                new Textarea
                {
                    Width = 320,
                    Height = 120,
                    Padding = new Padding(16, 12, 16, 12),
                    Resize = TextareaResize.Vertical,
                    Text = "Padding insets the text, the caret, the wrap width and the grip.",
                }
                """,
                WrapRow(
                    LabelOver(
                        "Padding 16 x 12",
                        new Textarea
                        {
                            Width = 320,
                            Height = 120,
                            Padding = new Padding(16, 12, 16, 12),
                            Resize = TextareaResize.Vertical,
                            Text =
                                "Padding insets the text, the caret, the wrap width and the grip. Type past the end of this line: the wrap stays inside the padded box.",
                        }
                    )
                )
            )
        );

```

- [ ] **Step 4: Run the tests, warnings and a capture**

Run: `tools/test.sh --project win32ui TextareaTests` — expected: every test PASS.
Run: `tools/test.sh --project win32ui InputGroup` — expected: PASS (InputGroup hosts a flat Textarea, whose content box is the whole client).
Run: `csharpier format src/Darkraise.Win32UI/Controls/Textarea.cs tests/Darkraise.Win32UI.Tests/TextareaTests.cs samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs`
Run: `tools/warnings.sh win32ui Controls/Textarea.cs` — expected: no warning.
Run: `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj` — expected: 0 errors.
Run: `tools/capture.sh --mode dark,light "Textarea"` and open both printed PNGs with the Read tool. In the new "Padding" section the text must start 16px in from the left border and 12px below the top border, every wrapped line must end at least 16px before the right border (no glyph painted into the right padding or clipped by it), and the resize grip must sit inside the padded corner. The other sections must look as before.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Textarea.cs tests/Darkraise.Win32UI.Tests/TextareaTests.cs samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs
git commit -m "fix(textarea): hit-test and wrap inside Padding"
```

- [ ] **Step 6: Drive the Win32UI Demo (native EDIT position and caret mapping)**

This needs a desktop-control tool (screenshot, click, type). If your session has none, do not claim this step: report "Step 6 not run: no desktop control in this session" so the controller runs it.

1. Run `tools/app.sh demo start` (it builds first and prints the PID).
2. In the demo window, choose the sidebar entry "Textarea" and scroll to the "Padding" section.
3. Click once in the middle of the second wrapped line of the padded field. Expected: the caret appears at the character under the pointer, inside the padded inset, not one or more characters to the right or a line lower.
4. Press End, then type ` and a few more words typed live to force another wrap`. Expected: the typed text appears inside the padded box, wraps at the padded inner edge (never under the right padding), and each new line starts at the padded left inset.
5. Drag the grip in the padded field's bottom-right corner downward by about 40px. Expected: the field grows.
6. Take a screenshot showing the field and look at it; state in your report what it shows for checks 3 to 5.
7. Run `tools/app.sh demo stop`, then `pwsh -NoProfile -File tools/orphans.ps1`. Expected: no demo process left running.

### Task 26: Repaint seam, NumberInput bound setters, plain ScrubField states

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs:1650-1660` (`public void Invalidate()`)
- Test: `tests/Darkraise.Win32UI.Tests/NumberInputTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/ScrubFieldTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `internal int Control.InvalidateCountForTest { get; private set; }`, a count of `Invalidate()` calls on one control (consumed by Task 28)

**Triage:** ER-T01-1, ER-T58-4, ER-T58-5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/NumberInputTests.cs`, add `using System.Globalization;` below the existing `using Darkraise.Win32UI.Theming;` line, and add this test after `Well_FillsSurfaceSunken_NotPageBackground`:

```csharp
    [Theory]
    [InlineData("Min")]
    [InlineData("Max")]
    [InlineData("Format")]
    public void TheBoundAndFormatSetters_Repaint(string property)
    {
        var ni = new NumberInput { Value = 5 };
        int before = ni.InvalidateCountForTest;

        switch (property)
        {
            case "Min":
                ni.Min = 0;
                break;
            case "Max":
                ni.Max = 10;
                break;
            default:
                ni.Format = v => v.ToString("0", CultureInfo.InvariantCulture) + " px";
                break;
        }

        Assert.True(ni.InvalidateCountForTest > before, $"setting {property} must repaint the field");
    }
```

In `tests/Darkraise.Win32UI.Tests/ScrubFieldTests.cs`, add these two tests after `SettingIsPlainOnALiveField_ChangesItsBoxWithNoOtherTrigger` (the last test in the `// ── Plain ──` section):

```csharp
    [Fact]
    public void AFocusVisiblePlainField_ShowsTheRing_AndStaysBoxless()
    {
        var field = NewPlainField();

        field.IsFocusVisible = true;

        Assert.NotNull(field.CurrentBoxStyle.FocusRing);
        Assert.Null(field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(Color.Transparent, field.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ADisabledPlainField_ShowsNoRing_StaysBoxless_AndIgnoresAScrub()
    {
        var field = NewPlainField();
        field.IsFocusVisible = true;

        field.Enabled = false;
        Press(field);
        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);

        Assert.Null(field.CurrentBoxStyle.FocusRing);
        Assert.Null(field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(Color.Transparent, field.CurrentBoxStyle.BorderColor);
        Assert.Equal(50, field.Value);
    }
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui NumberInputTests`
Expected: the build fails with `CS1061: 'NumberInput' does not contain a definition for 'InvalidateCountForTest'` (the seam does not exist yet).

- [ ] **Step 3: Add the repaint seam**

In `src/Darkraise.Win32UI/Controls/Control.cs`, under `// ── Rendering helpers ──`, replace the method that reads:

```csharp
    public void Invalidate()
    {
        if (IsVisualNode)
        {
            InvalidateRenderHost();
        }
        else if (Handle != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
        }
    }
```

with:

```csharp
    /// <summary>
    /// Test seam: how many times <see cref="Invalidate"/> has run on this control. A repaint request has no other
    /// observable without a live HWND, so this is what lets a test pin that a paint-only setter repaints.
    /// </summary>
    internal int InvalidateCountForTest { get; private set; }

    public void Invalidate()
    {
        InvalidateCountForTest++;
        if (IsVisualNode)
        {
            InvalidateRenderHost();
        }
        else if (Handle != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
        }
    }
```

- [ ] **Step 4: Run the tests to see them pass, then the fault checks**

Run: `tools/test.sh --project win32ui NumberInputTests` then `tools/test.sh --project win32ui ScrubFieldTests`
Expected: both PASS (the ScrubField behaviour already holds on master; the new tests pin it).

Fault checks, one at a time: apply one fault, run the named test, confirm the named failure, revert the fault exactly, then apply the next:
1. `src/Darkraise.Win32UI/Controls/NumberInput.cs:74`, inside the `Min` setter: delete the line `            Invalidate();` that follows `RefreshStepperBounds();`. Run `tools/test.sh --project win32ui NumberInputTests`. Expected FAIL: `TheBoundAndFormatSetters_Repaint(property: "Min")` with `setting Min must repaint the field`. Revert.
2. `src/Darkraise.Win32UI/Controls/NumberInput.cs:159`, inside the `Format` setter: delete the line `            Invalidate();` that follows `_input.Text = FormatValue(_value);`. Same run. Expected FAIL: `TheBoundAndFormatSetters_Repaint(property: "Format")`. Revert.
3. `src/Darkraise.Win32UI/Controls/ScrubField.cs:167`: change `bool ring = Enabled && (IsFocusVisible || (_editing && InputBox.IsFocusVisible));` to `bool ring = !_plain && Enabled && (IsFocusVisible || (_editing && InputBox.IsFocusVisible));`. Run `tools/test.sh --project win32ui ScrubFieldTests`. Expected FAIL: `AFocusVisiblePlainField_ShowsTheRing_AndStaysBoxless` (`Assert.NotNull() Failure`). Revert.
4. Same line: change it to `bool ring = (IsFocusVisible || (_editing && InputBox.IsFocusVisible));`. Same run. Expected FAIL: `ADisabledPlainField_ShowsNoRing_StaysBoxless_AndIgnoresAScrub` (`Assert.Null() Failure`). Revert.

Then: `tools/warnings.sh win32ui` shows no new warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Win32UI.Tests/NumberInputTests.cs tests/Darkraise.Win32UI.Tests/ScrubFieldTests.cs
git add src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Win32UI.Tests/NumberInputTests.cs tests/Darkraise.Win32UI.Tests/ScrubFieldTests.cs
git commit -m "test(scrubfield): pin repaints and plain states"
```

### Task 27: ColorSpectrum gradient layers and the vertical origin notch

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs:243-269`
- Test: `tests/Darkraise.Win32UI.Tests/SliderTrackStopsTests.cs:120-138`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** ER-T02-1, ER-T02-3

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs`, replace the whole method `ColorSpectrum_Paint_ClipsOnceAndFillsFlat` with:

```csharp
    [Fact]
    public void ColorSpectrum_Paint_ClipsOnceAndFillsFlat()
    {
        var spectrum = new ColorSpectrum();
        var ctx = new RecordingDrawingContext();
        var area = new Rectangle(0, 0, 240, 160);

        spectrum.OnPaintContent(ctx, area);

        // Exactly one rounded clip, matching the content area — the sole source of the rounded corner.
        var clip = Assert.Single(ctx.RoundedClips);
        Assert.Equal(0f, clip.X);
        Assert.Equal(0f, clip.Y);
        Assert.Equal(240f, clip.W);
        Assert.Equal(160f, clip.H);
        Assert.True(clip.Radius > 0f, "spectrum clip must carry the theme's rounding");

        // Every rounded-rect fill left in the recording must be flat (radius 0) — any nonzero-radius
        // fill would reintroduce a second, mismatched AA edge inside the clip.
        Assert.All(ctx.Rects.Where(r => r.Op == "FillRoundedRect"), r => Assert.Equal(0f, r.Radius));

        // The saturation and value layers are gradients, which the recorder keeps apart from the rects:
        // both must be flat, cover the whole area and sit inside the clip bracket.
        int reset = Assert.Single(ctx.ResetClipSequences);
        Assert.Equal(2, ctx.Gradients.Count);
        Assert.All(
            ctx.Gradients,
            g =>
            {
                Assert.Equal(CornerRadius.Zero, g.Radius);
                Assert.Equal((0f, 0f, 240f, 160f), (g.X, g.Y, g.W, g.H));
                Assert.True(clip.Sequence < g.Sequence && g.Sequence < reset);
            }
        );

        // The clip is pushed before any background fill and popped again before painting returns.
        var backgroundFills = ctx.Rects.Where(r => r.Op is "FillRectangle" or "FillRoundedRect").ToList();
        Assert.NotEmpty(backgroundFills);
        Assert.All(backgroundFills, r => Assert.True(clip.Sequence < r.Sequence));
        Assert.Equal(0, ctx.ClipDepth);
    }
```

In `tests/Darkraise.Win32UI.Tests/SliderTrackStopsTests.cs`, replace the whole method `AVerticalNotchIsTenWideAndOnePixelTall` with:

```csharp
    [Fact]
    public void AVerticalNotchIsTenWideAndOnePixelTall()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = -100,
            Max = 100,
            FillOrigin = -50,
            ShowOriginNotch = true,
            TrackStops = Temperature,
        };

        var ctx = Paint(slider, new Rectangle(0, 0, 32, 220));

        var track = Assert.Single(ctx.Gradients);
        var notch = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.BorderHover);
        Assert.Equal(10f, notch.W);
        Assert.Equal(1f, notch.H);
        Assert.Equal(11f, notch.X);
        // -50 is a quarter of the way up from Min, so three quarters of the way down from the track's top.
        Assert.Equal(MathF.Round(track.Y + track.H * 0.75f), notch.Y);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui ColorPickerTests` then `tools/test.sh --project win32ui SliderTrackStopsTests`
Expected: both PASS (the behaviour holds on master).

Fault checks:
1. `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs:105` (the first of the two `Graphics.CornerRadius.Zero,` lines inside `ColorSpectrum.OnPaintContent`, the white saturation layer): change it to `new Graphics.CornerRadius(r),`. Run `tools/test.sh --project win32ui ColorPickerTests`. Expected FAIL: `ColorSpectrum_Paint_ClipsOnceAndFillsFlat` (`Assert.All() Failure` on the gradient radius). Revert.
2. `src/Darkraise.Win32UI/Controls/Slider.cs:649`, inside `PaintTrackAndThumbVertical`'s origin-notch `FillRectangle` call: change `MathF.Round(trackBottom - trackLength * OriginFraction(range)),` to `MathF.Round(trackTop + trackLength * OriginFraction(range)),`. Run `tools/test.sh --project win32ui SliderTrackStopsTests`. Expected FAIL: `AVerticalNotchIsTenWideAndOnePixelTall` (`Assert.Equal() Failure` on `notch.Y`). Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs tests/Darkraise.Win32UI.Tests/SliderTrackStopsTests.cs`

- [ ] **Step 4: Run both classes again**

Run: `tools/test.sh --project win32ui ColorPickerTests` then `tools/test.sh --project win32ui SliderTrackStopsTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs tests/Darkraise.Win32UI.Tests/SliderTrackStopsTests.cs
git commit -m "test(colorpicker): pin spectrum gradients, notch Y"
```

### Task 28: Collapsible header setters at runtime

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs`

**Interfaces:**
- Consumes: `Control.InvalidateCountForTest` (Task 26)
- Produces: nothing

**Triage:** ER-T03-2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs`, add these two tests after `StandardIsTheDefault_AndDrawsTheTitleAsBefore`:

```csharp
    [Fact]
    public void SettingHeaderStyleOnALivePane_RepaintsItAsCaps_AndTheSameValueDoesNot()
    {
        var pane = new Collapsible { IsVisualNode = true, Title = "Layers" };
        int before = pane.InvalidateCountForTest;

        pane.HeaderStyle = CollapsibleHeaderStyle.Caps;

        Assert.True(pane.InvalidateCountForTest > before, "a new header style must repaint the header");
        Assert.Equal("L A Y E R S", Assert.Single(PaintHeader(pane).Texts).Text);

        int settled = pane.InvalidateCountForTest;
        pane.HeaderStyle = CollapsibleHeaderStyle.Caps;
        Assert.Equal(settled, pane.InvalidateCountForTest);
    }

    [Fact]
    public void SettingHeaderSummaryOnALivePane_RepaintsItAndShowsIt_AndClearingItHidesIt()
    {
        var pane = new Collapsible
        {
            IsVisualNode = true,
            Title = "Layers",
            IsOpen = false,
        };
        int before = pane.InvalidateCountForTest;

        pane.HeaderSummary = "3 layers";

        Assert.True(pane.InvalidateCountForTest > before, "a new summary must repaint the header");
        Assert.Contains(PaintHeader(pane).Texts, t => t.Text == "3 layers");

        pane.HeaderSummary = null;

        Assert.DoesNotContain(PaintHeader(pane).Texts, t => t.Text == "3 layers");
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui CollapsibleSummaryTests`
Expected: PASS (both setters already repaint on master).

Fault checks:
1. `src/Darkraise.Win32UI/Controls/Collapsible.cs:134`, inside the `HeaderStyle` setter: delete the line `            Invalidate();` that follows `_headerStyle = value;`. Run the same command. Expected FAIL: `SettingHeaderStyleOnALivePane_RepaintsItAsCaps_AndTheSameValueDoesNot` with `a new header style must repaint the header`. Revert.
2. `src/Darkraise.Win32UI/Controls/Collapsible.cs:153`, inside the `HeaderSummary` setter: delete the line `            Invalidate();` that follows `_headerSummary = value;`. Same run. Expected FAIL: `SettingHeaderSummaryOnALivePane_RepaintsItAndShowsIt_AndClearingItHidesIt` with `a new summary must repaint the header`. Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs`

- [ ] **Step 4: Run the class again**

Run: `tools/test.sh --project win32ui CollapsibleSummaryTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs
git commit -m "test(collapsible): pin runtime header setters"
```

### Task 29: RichTooltip wrapping height and Kbd cap size

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/KbdCapPainterTests.cs:12-21`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** ER-T04-2, PC-21-18

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs`, add this test after `TheLayoutIsTitleWithShortcutChip_ThenDescription_ThenIllustration`:

```csharp
    [Fact]
    public void ALongDescriptionWrapsAt264Wide_AndGrowsThePopup()
    {
        var oneLine = RichTooltip.Attach(new Button(), "Brush", "B", "Paints.");
        var wrapped = RichTooltip.Attach(
            new Button(),
            "Brush",
            "B",
            "Paints with the foreground color. Hold Alt to sample a color from the canvas, and Shift to draw a straight line from the last point."
        );

        var (_, oneLineHeight) = oneLine.MeasurePopupContentForTest();
        var (wrappedWidth, wrappedHeight) = wrapped.MeasurePopupContentForTest();

        Assert.Equal(RichTooltip.Width, wrappedWidth);
        Assert.True(wrappedHeight > oneLineHeight, $"{wrappedHeight} <= {oneLineHeight}: the description must wrap onto more lines");
    }
```

In `tests/Darkraise.Win32UI.Tests/KbdCapPainterTests.cs`, replace the whole theory `MeasureMatchesTheKbdControl` (its three `[InlineData]` rows included) with:

```csharp
    [Theory]
    [InlineData(Kbd.KbdSize.Sm, 4, 1)]
    [InlineData(Kbd.KbdSize.Md, 6, 2)]
    [InlineData(Kbd.KbdSize.Lg, 8, 3)]
    public void ACapIsItsBoldMonospaceTextPlusTheSizesPadding(Kbd.KbdSize size, int padX, int padY)
    {
        var (textWidth, textHeight) = Graphics.ThemeRenderer.MeasureText(
            "Ctrl",
            ThemeTokens.FontFamilyMono,
            KbdCapPainter.FontSize(size),
            fontWeight: ThemeManager.Current.FontWeightBold
        );
        var expected = new Darkraise.Win32UI.Layout.Size(
            (int)Math.Ceiling(textWidth) + 2 * padX,
            (int)Math.Ceiling(textHeight) + 2 * padY
        );

        Assert.Equal(expected, KbdCapPainter.Measure("Ctrl", size));
        Assert.Equal(expected, new Kbd { Text = "Ctrl", Size = size }.Measure(new Darkraise.Win32UI.Layout.Size(400, 100)));
    }

    [Fact]
    public void AnEmptyCapIsThePaddingAroundOneLineOfTheCapFont() =>
        Assert.Equal(
            new Darkraise.Win32UI.Layout.Size(12, (int)ThemeManager.Current.FontSizeSmall + 4),
            KbdCapPainter.Measure("", Kbd.KbdSize.Md)
        );
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui RichTooltipTests` then `tools/test.sh --project win32ui KbdCapPainterTests`
Expected: both PASS (the behaviour holds on master).

Fault checks:
1. `src/Darkraise.Win32UI/Controls/RichTooltip.cs:77`, in the description `Label` initializer: change `Wrap = true,` to `Wrap = false,`. Run `tools/test.sh --project win32ui RichTooltipTests`. Expected FAIL: `ALongDescriptionWrapsAt264Wide_AndGrowsThePopup` (the `must wrap onto more lines` message; `TheLayoutIsTitleWithShortcutChip_ThenDescription_ThenIllustration` also fails). Revert.
2. `src/Darkraise.Win32UI/Controls/KbdCapPainter.cs:29`: change `Kbd.KbdSize.Md => (6, 2),` to `Kbd.KbdSize.Md => (5, 2),`. Run `tools/test.sh --project win32ui KbdCapPainterTests`. Expected FAIL: `ACapIsItsBoldMonospaceTextPlusTheSizesPadding(size: Md, ...)` and `AnEmptyCapIsThePaddingAroundOneLineOfTheCapFont`. (The replaced `MeasureMatchesTheKbdControl` passed under this fault, because `Kbd.MeasureOverride` returns `KbdCapPainter.Measure`.) Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs tests/Darkraise.Win32UI.Tests/KbdCapPainterTests.cs`

- [ ] **Step 4: Run both classes again**

Run: `tools/test.sh --project win32ui RichTooltipTests` then `tools/test.sh --project win32ui KbdCapPainterTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs tests/Darkraise.Win32UI.Tests/KbdCapPainterTests.cs
git commit -m "test(richtooltip): pin wrap height and cap sizes"
```

### Task 30: TreeView drag hooks with overflow, checkboxes and an off-row pointer

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** ER-T40-3, ER-T42-1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs`:

Add `using Darkraise.Win32UI.Controls.Scrolling;` below `using Darkraise.Win32UI.Controls;`.

Replace the helper `Tree<T>` (its comment line stays) with this version, which takes a row count:

```csharp
    // Row geometry, as TreeViewDragDropTests: border 1 + i * 24, centres 13, 37, 61, 85; x = 50 avoids the arrow.
    private static T Tree<T>(out List<TreeNode> nodes, int count = 4)
        where T : TreeView, new()
    {
        var tree = new T
        {
            Width = 200,
            Height = 300,
            NodeHeight = 24,
            AllowDragDrop = true,
        };
        nodes = [];
        for (int i = 0; i < count; i++)
        {
            var node = new TreeNode { Text = $"N{i}" };
            nodes.Add(node);
            tree.Nodes.Add(node);
        }
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 300));
        return tree;
    }
```

Add these four tests at the end of the class:

```csharp
    [Fact]
    public void APointerBelowTheLastRow_LeavesNoPendingDrop_AndPaintsNoIndicator()
    {
        var tree = Tree<HookTree>(out var nodes);
        tree.OnMouseDown(MouseButton.Left, 50, 12);
        tree.OnMouseMove(50, 61);
        Assert.Equal((nodes[2], TreeDropPosition.Into), tree.Drop);

        tree.OnMouseMove(50, 200);
        tree.OnPaintForeground(new RecordingDrawingContext(), new Rectangle(0, 0, 200, 300));

        Assert.True(tree.Dragging);
        Assert.Null(tree.Drop);
        Assert.Equal(0, tree.IndicatorPaints);
    }

    [Fact]
    public void RowBounds_LeavesTheScrollbarStrip_WhenTheTreeOverflows()
    {
        var tree = Tree<HookTree>(out var nodes, count: 20);
        var content = new Rectangle(1, 1, 198, 298);

        Assert.Equal(new Rectangle(1, 49, 198 - ScrollbarPainter.StripWidth, 24), tree.Row(nodes[2], content));
    }

    [Fact]
    public void RowContentBounds_IsWhatTheTemplateIsHanded_WithTheScrollbarStripAndTheCheckboxColumn()
    {
        var tree = Tree<HookTree>(out var nodes, count: 20);
        var content = new Rectangle(1, 1, 198, 298);
        var withoutBoxes = Assert.NotNull(tree.ContentRow(nodes[0], content));
        tree.ShowCheckBoxes = true;
        var seen = new Dictionary<TreeNode, Rectangle>();
        tree.ItemTemplate = (_, c) => seen[c.Node] = c.Bounds;

        tree.OnPaintContent(new RecordingDrawingContext(), content);

        Assert.Equal(seen[nodes[0]], tree.ContentRow(nodes[0], content));
        Assert.Equal(seen[nodes[1]], tree.ContentRow(nodes[1], content));
        Assert.True(seen[nodes[0]].X > withoutBoxes.X, "the checkbox column pushes the content right");
        // The trailing 4 px and the scrollbar strip both come off the right edge.
        Assert.Equal(1 + 198 - 4 - ScrollbarPainter.StripWidth, seen[nodes[0]].X + seen[nodes[0]].Width);
    }

    [Fact]
    public void ThePlainTree_OutlinesARowBeingDroppedInto()
    {
        var tree = Tree<TreeView>(out _);
        tree.OnMouseDown(MouseButton.Left, 50, 12);
        tree.OnMouseMove(50, 61); // the middle third of row 2: Into
        var ctx = new RecordingDrawingContext();

        tree.OnPaintForeground(ctx, new Rectangle(0, 0, 200, 300));

        var outline = Assert.Single(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Thickness == 2f);
        Assert.Equal(ThemeManager.Current.Primary.Base, outline.Color);
        Assert.Equal((0f, 48f, 200f, 24f), (outline.X, outline.Y, outline.W, outline.H));
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui TreeViewDragHooksTests`
Expected: PASS (the behaviour holds on master).

Fault checks, all in `src/Darkraise.Win32UI/Controls/TreeView.DragDrop.cs`, each followed by the same run:
1. Line 109, in `UpdateDrag`'s `else` branch (the one that also clears `_hoverExpandNode`): delete `            _dropTarget = null;`. Expected FAIL: `APointerBelowTheLastRow_LeavesNoPendingDrop_AndPaintsNoIndicator`. Revert.
2. Line 60, in `RowBounds` (not the identical line in `DrawDropIndicator`): change `int reserve = VisualContentHeight > contentArea.Height ? ScrollbarPainter.StripWidth : 0;` to `int reserve = 0;`. Expected FAIL: `RowBounds_LeavesTheScrollbarStrip_WhenTheTreeOverflows` and `RowContentBounds_IsWhatTheTemplateIsHanded_WithTheScrollbarStripAndTheCheckboxColumn`. Revert.
3. Line 69, in `RowContentBounds`: change `int x = NodeContentX(node);` to `int x = CheckBoxX(IndentFor(node.Level));`. Expected FAIL: `RowContentBounds_IsWhatTheTemplateIsHanded_WithTheScrollbarStripAndTheCheckboxColumn` (the existing `RowContentBounds_IsWhatTheItemTemplateIsHanded`, with no checkboxes, passes under it). Revert.
4. Line 257, in `DrawDropIndicator`: change `if (_dropPos == TreeDropPosition.Into)` to `if (_dropPos == TreeDropPosition.Before)`. Expected FAIL: `ThePlainTree_OutlinesARowBeingDroppedInto`. Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs`

- [ ] **Step 4: Run the class again**

Run: `tools/test.sh --project win32ui TreeViewDragHooksTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs
git commit -m "test(treeview): pin drag hooks under overflow"
```

### Task 31: FilterChip spinner ticks and FilterChipGroup arrows and events

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/FilterChipTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** PC-21-1, PC-21-11

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/FilterChipTests.cs`, add this test after `DenseBusyChipPaintsNoSpinner`:

```csharp
    [Fact]
    public void TheSpinnerTicksOnlyWhileBusyAndNotDense()
    {
        var window = new Window { Width = 200, Height = 200 };
        window.SetFrameSchedulerForTest(new Graphics.FrameScheduler(window));
        var scheduler = window.FrameScheduler!;
        var chip = new FilterChip
        {
            Text = "Images",
            IsVisualNode = true,
            OwnerWindow = window,
        };

        chip.IsBusy = true;
        Assert.True(scheduler.IsRegisteredContinuousForTest(chip));

        chip.Dense = true;
        Assert.False(scheduler.IsRegisteredContinuousForTest(chip));

        chip.Dense = false;
        Assert.True(scheduler.IsRegisteredContinuousForTest(chip));

        chip.IsBusy = false;
        Assert.False(scheduler.IsRegisteredContinuousForTest(chip));
    }
```

In `tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs`, add this test after `ArrowsMoveSelectionAndFocusTogether`:

```csharp
    [Fact]
    public void ArrowsSkipADisabledChip()
    {
        var (group, a, b, c) = Choice();
        b.Enabled = false;
        var router = Host(group);
        router.SetFocus(a);

        Assert.True(group.OnKeyDown(VirtualKeys.Right));

        Assert.False(b.IsSelected);
        Assert.True(c.IsSelected);
        Assert.False(a.IsSelected);
        Assert.Same(c, router.FocusedControl);
    }
```

and replace the whole method `MultiSelectionAllowsSeveral` with:

```csharp
    [Fact]
    public void MultiSelectionAllowsSeveral()
    {
        int changed = 0;
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "Mine" };
        var b = new FilterChip { Text = "Starred" };
        group.AddChip(a);
        group.AddChip(b);
        group.SelectionChanged += () => changed++;

        a.ActivateForTest();
        b.ActivateForTest();

        Assert.True(a.IsSelected);
        Assert.True(b.IsSelected);
        Assert.True(a.Focusable);
        Assert.True(b.Focusable);
        Assert.Equal(2, changed);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui FilterChipTests` then `tools/test.sh --project win32ui FilterChipGroupTests`
Expected: both PASS (the behaviour holds on master).

Fault checks:
1. `src/Darkraise.Win32UI/Controls/FilterChip.cs:412`: change `private bool SpinnerActive => IsBusy && !Dense;` to `private bool SpinnerActive => IsBusy;`. Run `tools/test.sh --project win32ui FilterChipTests`. Expected FAIL: `TheSpinnerTicksOnlyWhileBusyAndNotDense` (`Assert.False() Failure` after `Dense = true`). Revert.
2. `src/Darkraise.Win32UI/Controls/FilterChipGroup.cs:176`: change `while (next >= 0 && next < _chips.Count && !_chips[next].Enabled)` to `while (next >= 0 && next < _chips.Count && !_chips[next].Visible)`. Run `tools/test.sh --project win32ui FilterChipGroupTests`. Expected FAIL: `ArrowsSkipADisabledChip`. Revert.
3. `src/Darkraise.Win32UI/Controls/FilterChipGroup.cs`, in `OnChipSelectedChanged`: in the block

```csharp
        if (!_singleSelection)
        {
            SelectionChanged?.Invoke();
            return;
        }
```

delete the `SelectionChanged?.Invoke();` line (only this one; the method has two more). Same run. Expected FAIL: `MultiSelectionAllowsSeveral` (expected 2, actual 0). Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/FilterChipTests.cs tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs`

- [ ] **Step 4: Run both classes again**

Run: `tools/test.sh --project win32ui FilterChipTests` then `tools/test.sh --project win32ui FilterChipGroupTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/FilterChipTests.cs tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs
git commit -m "test(filterchip): pin spinner ticks and group keys"
```

### Task 32: Highlight span edge cases and the camel-case hump bonus

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs`
- Test: `tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs:34-41`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** PC-21-2, PC-21-16

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs`, add this theory after `OutOfRangeSpansAreClamped`:

```csharp
    [Theory]
    [InlineData(new[] { 1, 0 }, new[] { "abcdef" }, 0)] // a zero-length span paints nothing
    [InlineData(new[] { 4, 1, 0, 1 }, new[] { "a", "bcd", "e", "f" }, 2)] // unsorted spans paint in text order
    [InlineData(new[] { -2, 3 }, new[] { "a", "bcdef" }, 1)] // a span starting before the text keeps its visible part
    public void DegenerateSpansPaintOnlyTheirVisibleText(int[] spans, string[] runs, int pills)
    {
        var ranges = new MatchSpan[spans.Length / 2];
        for (int i = 0; i < ranges.Length; i++)
            ranges[i] = new MatchSpan(spans[2 * i], spans[2 * i + 1]);
        var highlight = new Highlight { Text = "abcdef", Ranges = ranges };

        var ctx = Paint(highlight);

        Assert.Equal(runs, ctx.Texts.Select(t => t.Text));
        Assert.Equal(pills, Pills(ctx));
    }
```

In `tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs`, replace the whole method `CamelCaseHumpsAreBoundaries` with:

```csharp
    [Fact]
    public void CamelCaseHumpsAreBoundaries()
    {
        // "gtd" also fits "getToDo" as g, t, D (0, 2, 5); only the hump bonus moves it onto T and D. In
        // "goToDefinition" 0, 2, 4 is the only alignment, so that candidate could not tell the two apart.
        var match = FuzzyMatcher.Match("gtd", "getToDo");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(0, 1), new MatchSpan(3, 1), new MatchSpan(5, 1)], match.Spans);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui HighlightRangesTests` then `tools/test.sh --project core FuzzyMatcherTests`
Expected: both PASS (the behaviour holds on master).

Fault checks, the first three in `src/Darkraise.Win32UI/Controls/HighlightPainter.cs`, each run with `tools/test.sh --project win32ui HighlightRangesTests`:
1. Line 67, in `Merge`: change `foreach (var span in spans.Where(s => s.Length > 0).OrderBy(s => s.Start))` to `foreach (var span in spans.Where(s => s.Length >= 0).OrderBy(s => s.Start))`. Expected FAIL: the zero-length row of `DegenerateSpansPaintOnlyTheirVisibleText`. Revert.
2. Same line: change it to `foreach (var span in spans.Where(s => s.Length > 0))`. Expected FAIL: the unsorted row. Revert.
3. Line 36, in `Paint`: change `int stop = Math.Clamp(span.Start + span.Length, start, text.Length);` to `int stop = Math.Clamp(span.Length, start, text.Length);`. Expected FAIL: the negative-start row. Revert.
4. `src/Darkraise/Text/Matching/FuzzyMatcher.cs:152`, in `IsBoundary`: change `|| (char.IsLower(previous) && char.IsUpper(current))` to `|| (char.IsUpper(previous) && char.IsUpper(current))`. Run `tools/test.sh --project core FuzzyMatcherTests`. Expected FAIL: `CamelCaseHumpsAreBoundaries` (spans 0, 2, 5). The replaced `goToDefinition` version passed under this fault. Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs`

- [ ] **Step 4: Run both classes again**

Run: `tools/test.sh --project win32ui HighlightRangesTests` then `tools/test.sh --project core FuzzyMatcherTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs
git commit -m "test(highlight): pin degenerate spans and humps"
```

### Task 33: RangeSlider degenerate ranges, vertical input, ticks and Shift steps

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/InputStateTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** PC-21-3, PC-21-4, PC-21-5, PC-21-6, PC-21-7, PC-21-8

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs`, add this helper after `Arranged`:

```csharp
    private static RangeSlider ArrangedVertical()
    {
        var slider = new RangeSlider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Step = 1,
            Low = 20,
            High = 80,
        };
        slider.ArrangeOverride(new Rectangle(0, 0, 32, 216));
        return slider;
    }
```

and add these tests after `VerticalPutsLowAtTheBottom`:

```csharp
    [Fact]
    public void MinEqualToMaxPinsBothEnds_AndNeverDividesByZero()
    {
        var slider = new RangeSlider { Min = 50, Max = 50 };
        slider.ArrangeOverride(new Rectangle(0, 0, 216, 32));

        Assert.Equal(8f, slider.ThumbPositionForTest(high: false));
        Assert.Equal(8f, slider.ThumbPositionForTest(high: true));

        slider.OnKeyDown(VirtualKeys.Right);
        slider.OnMouseDown(MouseButton.Left, 150, 16);
        slider.OnMouseUp(MouseButton.Left, 150, 16);

        Assert.Equal(50, slider.Low);
        Assert.Equal(50, slider.High);
    }

    [Fact]
    public void StepZeroKeepsUnroundedValues_KeysStepAHundredthOfTheRange_AndDrawsNoTicks()
    {
        var slider = new RangeSlider
        {
            Min = 0,
            Max = 200,
            Step = 0,
            Low = 12.5,
            High = 150,
            ShowTicks = true,
        };
        slider.ArrangeOverride(new Rectangle(0, 0, 216, 32));
        Assert.Equal(12.5, slider.Low);

        slider.OnKeyDown(VirtualKeys.Right);
        var ctx = new RecordingDrawingContext();
        slider.OnPaintContent(ctx, new Rectangle(0, 0, 216, 32));

        Assert.Equal(14.5, slider.Low);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillEllipse" && r.W == 4f);
    }

    [Fact]
    public void AMinGapWiderThanTheRangePinsTheBandToTheWholeTrack_AndNeverThrows()
    {
        var slider = new RangeSlider
        {
            Min = 0,
            Max = 10,
            MinGap = 50,
        };
        slider.ArrangeOverride(new Rectangle(0, 0, 216, 32));

        slider.Low = 5;
        slider.High = 5;
        slider.OnKeyDown(VirtualKeys.End);
        slider.OnKeyDown(VirtualKeys.Tab);
        slider.OnKeyDown(VirtualKeys.Home);

        Assert.Equal(0, slider.Low);
        Assert.Equal(10, slider.High);
    }

    [Fact]
    public void AVerticalTrackPressMapsUpwardFromMin()
    {
        var slider = ArrangedVertical();

        slider.OnMouseDown(MouseButton.Left, 16, slider.PositionForValueForTest(30));

        Assert.Equal(30, slider.Low);
        Assert.Equal(80, slider.High);
    }

    [Fact]
    public void AVerticalDragMovesTheGrabbedThumbUpward()
    {
        var slider = ArrangedVertical();
        int y = (int)slider.ThumbPositionForTest(high: true);

        slider.OnMouseDown(MouseButton.Left, 16, y);
        slider.OnMouseMove(16, slider.PositionForValueForTest(90));
        slider.OnMouseUp(MouseButton.Left, 16, slider.PositionForValueForTest(90));

        Assert.Equal(20, slider.Low);
        Assert.Equal(90, slider.High);
    }

    [Fact]
    public void AVerticalBubbleSitsBesideTheFocusedThumb()
    {
        var tokens = ThemeManager.Current;
        var slider = ArrangedVertical();
        slider.ShowValueTooltip = true;
        slider.IsFocusVisible = true;
        var ctx = new RecordingDrawingContext();

        slider.OnPaintForeground(ctx, new Rectangle(0, 0, 32, 216));

        var bubble = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SurfaceOverlay);
        Assert.Equal(slider.ThumbPositionForTest(high: false), bubble.Y + bubble.H / 2f, 3);
        Assert.Equal(tokens.Cell / 2f + 8f + tokens.SpacingXs, bubble.X, 3);
    }

    [Fact]
    public void TicksMarkEachInnerStep_InBandOnesInThePrimaryForeground()
    {
        var tokens = ThemeManager.Current;
        var slider = new RangeSlider
        {
            Min = 0,
            Max = 10,
            Step = 1,
            Low = 2,
            High = 6,
            ShowTicks = true,
        };
        slider.ArrangeOverride(new Rectangle(0, 0, 216, 32));
        var ctx = new RecordingDrawingContext();

        slider.OnPaintContent(ctx, new Rectangle(0, 0, 216, 32));

        var dots = ctx.Rects.Where(r => r.Op == "FillEllipse" && r.W == 4f).ToList();
        Assert.Equal(9, dots.Count);
        Assert.Equal(5, dots.Count(d => d.Color == tokens.Primary.Foreground));
        Assert.Equal(4, dots.Count(d => d.Color == tokens.ForegroundMuted));
    }

    [Fact]
    public void TicksAreDroppedPastSixtySteps()
    {
        var slider = new RangeSlider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            ShowTicks = true,
        };
        slider.ArrangeOverride(new Rectangle(0, 0, 216, 32));
        var ctx = new RecordingDrawingContext();

        slider.OnPaintContent(ctx, new Rectangle(0, 0, 216, 32));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillEllipse" && r.W == 4f);
    }
```

`RangeSliderTests.cs` already has `using System.Linq` through the implicit usings, and `using Darkraise.Win32UI.Core;`, `Layout` and `Theming`; no new using is needed.

In `tests/Darkraise.Win32UI.Tests/InputStateTests.cs` (collection `LiveInputState`, which runs alone because the override it sets is process-wide), add this test after `ShiftHeld_ReachesAControlsBigStepBranch`:

```csharp
    [Fact]
    public void ShiftHeld_StepsARangeSliderThumbTenSteps()
    {
        var slider = new RangeSlider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Low = 20,
            High = 80,
        };

        InputState.KeyDownOverrideForTest = vk => vk == VkShift;
        try
        {
            Assert.True(slider.OnKeyDown(VkRight));
            Assert.Equal(30, slider.Low);
            Assert.True(slider.OnKeyDown(VirtualKeys.Left));
            Assert.Equal(20, slider.Low);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui RangeSliderTests` then `tools/test.sh --project win32ui InputStateTests`
Expected: both PASS (the behaviour holds on master).

Fault checks, all in `src/Darkraise.Win32UI/Controls/RangeSlider.cs`; run `tools/test.sh --project win32ui RangeSliderTests` unless another command is named:
1. Line 474: change `private float Fraction(double value) => _max > _min ? (float)((value - _min) / (_max - _min)) : 0f;` to `private float Fraction(double value) => (float)((value - _min) / (_max - _min));`. Expected FAIL: `MinEqualToMaxPinsBothEnds_AndNeverDividesByZero` (NaN position). Revert.
2. Line 215, in `Snap`: change `if (_step > 0)` to `if (_step >= 0)`. Expected FAIL: `StepZeroKeepsUnroundedValues_KeysStepAHundredthOfTheRange_AndDrawsNoTicks` (NaN value). Revert.
3. Line 227, in `SetEnd`: change `? Math.Clamp(Snap(value), _min, Math.Max(_min, _high - _minGap))` to `? Math.Clamp(Snap(value), _min, _high - _minGap)`. Expected FAIL: `AMinGapWiderThanTheRangePinsTheBandToTheWholeTrack_AndNeverThrows` (`ArgumentException` from `Math.Clamp`). Revert.
4. Line 487, in `ValueAt`: change `t = 1f - t;` to `t = 1f * t;`. Expected FAIL: `AVerticalTrackPressMapsUpwardFromMin` and `AVerticalDragMovesTheGrabbedThumbUpward`. Revert.
5. Line 615, in `OnPaintForeground`: change `float lowY = vertical ? lowPos : centre;` to `float lowY = vertical ? centre : lowPos;`. Expected FAIL: `AVerticalBubbleSitsBesideTheFocusedThumb`. Revert.
6. Line 553: change `bool inBand = value >= _low && value <= _high;` to `bool inBand = value > _low && value <= _high;`. Expected FAIL: `TicksMarkEachInnerStep_InBandOnesInThePrimaryForeground`. Revert.
7. Line 546: change `<= 60)` at the end of `if (_showTicks && _step > 0 && (_max - _min) / _step <= 60)` to `<= 1000)`. Expected FAIL: `TicksAreDroppedPastSixtySteps`. Revert.
8. Line 282, in `OnKeyDown`: change `bool shift = InputState.IsKeyDown(0x10);` to `bool shift = false;`. Run `tools/test.sh --project win32ui InputStateTests`. Expected FAIL: `ShiftHeld_StepsARangeSliderThumbTenSteps` (expected 30, actual 21). Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs tests/Darkraise.Win32UI.Tests/InputStateTests.cs`

- [ ] **Step 4: Run both classes again**

Run: `tools/test.sh --project win32ui RangeSliderTests` then `tools/test.sh --project win32ui InputStateTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs tests/Darkraise.Win32UI.Tests/InputStateTests.cs
git commit -m "test(rangeslider): pin edge cases and ticks"
```

### Task 34: CommandPalette session failures, Dispose and the placeholder

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs:81-89`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** PC-21-9, PC-21-19

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs`, add this nested class after `FakeSource`:

```csharp
    private sealed class ThrowingSource : ICommandPaletteSource
    {
        public int Calls;
        public string? Prefix => null;
        public string Title => "Broken";
        public string Placeholder => "Search Broken";

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new InvalidOperationException("Source offline");
        }
    }
```

and add these tests after `CancelCancelsThePendingLoad`:

```csharp
    [Fact]
    public void ASourceThatThrowsBeforeReturningATask_ShowsItsMessage_AndIsNotAskedAgain()
    {
        var broken = new ThrowingSource();
        var session = Session(200, broken);

        session.SetQuery("x");
        session.SetQuery("xy");

        Assert.Equal("Source offline", session.Status);
        Assert.Empty(session.Rows);
        Assert.Equal(1, broken.Calls);
    }

    [Fact]
    public void DisposeCancelsThePendingLoad_AndDropsItsResult()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);
        session.SetQuery("x");
        var pending = files.Pending;

        session.Dispose();
        pending.SetResult([Item("x-file")]);

        Assert.True(files.LastToken.IsCancellationRequested);
        Assert.Empty(session.Rows);
    }
```

In `tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs`, add this nested class after `PendingSource`:

```csharp
    private sealed class PrefixedSource : ICommandPaletteSource
    {
        public string? Prefix => ">";
        public string Title => "Files";
        public string Placeholder => "Search files";

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CommandPaletteItem>>([]);
    }
```

and replace the whole method `ThePlaceholderFollowsTheActiveSource` with:

```csharp
    [Fact]
    public void ThePlaceholderFollowsTheActiveSource()
    {
        var window = new Window { IsVisualNode = true };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(new StaticSource(Items("Save")));
        palette.Sources.Add(new PrefixedSource());
        palette.Open(window);
        var overlay = palette.OverlayForTest!;
        overlay.ArrangeOverride(new Rectangle(0, 0, 1000, 700));

        Assert.Equal("Type a command", overlay.Search.Placeholder);
        Assert.Same(overlay.Search, router.FocusedControl);
        Assert.True(overlay.Search.PlaceholderVisible);

        Type(overlay, ">");
        Assert.Equal("Search files", overlay.Search.Placeholder);

        Type(overlay, "");
        Assert.Equal("Type a command", overlay.Search.Placeholder);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui CommandPaletteSessionTests` then `tools/test.sh --project win32ui CommandPaletteTests`
Expected: both PASS (the behaviour holds on master).

Fault checks:
1. `src/Darkraise.Win32UI/Controls/CommandPaletteSession.cs:100`, in `Load`'s `catch`: change `Finish(source, generation, null, ex);` to `Finish(source, generation - 1, null, ex);`. Run `tools/test.sh --project win32ui CommandPaletteSessionTests`. Expected FAIL: `ASourceThatThrowsBeforeReturningATask_ShowsItsMessage_AndIsNotAskedAgain` (status stays `Loading…`). Revert.
2. Same file, line 55: change `public void Dispose() => Cancel();` to `public void Dispose() { }`. Same run. Expected FAIL: `DisposeCancelsThePendingLoad_AndDropsItsResult`. Revert.
3. `src/Darkraise.Win32UI/Controls/CommandPaletteOverlay.cs:66`, in `OnSessionChanged`: change `Search.Placeholder = _session.ActiveSource?.Placeholder ?? "";` to `Search.Placeholder = Search.Placeholder.Length > 0 ? Search.Placeholder : _session.ActiveSource?.Placeholder ?? "";` (set once, never followed). Run `tools/test.sh --project win32ui CommandPaletteTests`. Expected FAIL: `ThePlaceholderFollowsTheActiveSource` at the `Search files` assertion (the replaced version passed under this fault). Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs`

- [ ] **Step 4: Run both classes again**

Run: `tools/test.sh --project win32ui CommandPaletteSessionTests` then `tools/test.sh --project win32ui CommandPaletteTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs
git commit -m "test(palette): pin load failures and placeholder"
```

### Task 35: Breadcrumb overflow, SplitButton clicks and the Button latch

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/EnabledChangedHookTests.cs:48-62`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** PC-21-10, PC-21-12, PC-21-17

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`, add these tests after `OverflowMenuListsExactlyTheHiddenItemsInOrder`:

```csharp
    [Fact]
    public void ChoosingAnOverflowRowRaisesItsItem()
    {
        BreadcrumbItem? clicked = null;
        var crumb = Trail(5);
        crumb.ItemClicked += item => clicked = item;
        crumb.ArrangeOverride(new Rectangle(0, 0, 1, 32));
        int ellipsis = crumb.SlotsForTest(1).ToList().FindIndex(s => s.ItemIndex == -1);
        crumb.ActivateSlotForTest(ellipsis);

        crumb.OverflowMenuForTest!.ItemsForTest[1].Command!.Execute(null);

        Assert.Equal(2, clicked?.Tag);
    }

    [Fact]
    public void ACollapsedTrailPaintsTheEllipsisBetweenTheRootAndTheCurrentItem()
    {
        var crumb = Trail(5);

        var ctx = Paint(crumb, width: 1);

        Assert.Equal(["Level 0", "…", "Level 4"], ctx.Texts.Select(t => t.Text));
        Assert.Equal(ThemeManager.Current.ForegroundMuted, Assert.Single(ctx.Texts, t => t.Text == "…").Color);
    }
```

In `tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs`, add these tests after `TheChevronOpensTheMenuAnchoredToTheWholeControl`:

```csharp
    [Fact]
    public void TheChevronRaisesNoClick()
    {
        int clicked = 0;
        var split = Make();
        split.Click += () => clicked++;

        split.ChevronForTest.PerformClick();

        Assert.True(split.Menu.IsOpen);
        Assert.Equal(0, clicked);
    }

    [Fact]
    public void ABusyActionRaisesNoClick()
    {
        int clicked = 0;
        var split = Make();
        split.Click += () => clicked++;
        split.IsBusy = true;

        split.ActionForTest.PerformClick();

        Assert.Equal(0, clicked);
    }
```

In `tests/Darkraise.Win32UI.Tests/EnabledChangedHookTests.cs`, replace the whole method `ReleasingTheLatchRestoresRest` with:

```csharp
    [Fact]
    public void ReleasingTheLatchRestoresRest()
    {
        var rest = new Button { Text = "Save", Variant = ButtonVariant.Primary };
        var button = new Button
        {
            Text = "Save",
            Variant = ButtonVariant.Primary,
            HoldsPressed = true,
        };
        // Read while latched, so the release has a cached pressed style to replace.
        Assert.NotEqual(rest.CurrentBoxStyle.Background, button.CurrentBoxStyle.Background);

        button.HoldsPressed = false;

        Assert.Equal(rest.CurrentBoxStyle.Background, button.CurrentBoxStyle.Background);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui BreadcrumbTests`, `tools/test.sh --project win32ui SplitButtonTests`, then `tools/test.sh --project win32ui EnabledChangedHookTests`
Expected: all PASS (the behaviour holds on master).

Fault checks:
1. `src/Darkraise.Win32UI/Controls/Breadcrumb.cs:276`, in `Activate`: change `menu.AddItem(item.Label, item.Icon, () => ItemClicked?.Invoke(item));` to `menu.AddItem(item.Label, item.Icon, () => ItemClicked?.Invoke(_items[0]));`. Run `tools/test.sh --project win32ui BreadcrumbTests`. Expected FAIL: `ChoosingAnOverflowRowRaisesItsItem` (expected 2, actual 0). Revert.
2. `src/Darkraise.Win32UI/Controls/Breadcrumb.cs:156`, in `ComputeSlots`: change `slots.Add(new Slot(index, x, w, index < 0 ? Ellipsis : Display(index)));` to `slots.Add(new Slot(index, x, w, index < 0 ? "" : Display(index)));`. Same run. Expected FAIL: `ACollapsedTrailPaintsTheEllipsisBetweenTheRootAndTheCurrentItem`. Revert.
3. `src/Darkraise.Win32UI/Controls/SplitButton.cs:49`: change `_chevron.Click += () => OpenMenu(keyboard: false);` to `_chevron.Click += () => { OpenMenu(keyboard: false); base.OnClick(); };`. Run `tools/test.sh --project win32ui SplitButtonTests`. Expected FAIL: `TheChevronRaisesNoClick`. Revert.
4. `src/Darkraise.Win32UI/Controls/Button.cs:569`, in `OnClick`: change `if (_isBusy)` to `if (_isBusy && Command is not null)`. Same run. Expected FAIL: `ABusyActionRaisesNoClick`. Revert.
5. `src/Darkraise.Win32UI/Controls/Button.cs:298`, in the `HoldsPressed` setter: delete `            InvalidateBoxStyle(animate: false);`. Run `tools/test.sh --project win32ui EnabledChangedHookTests`. Expected FAIL: `ReleasingTheLatchRestoresRest` (the replaced version passed under this fault). Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs tests/Darkraise.Win32UI.Tests/EnabledChangedHookTests.cs`

- [ ] **Step 4: Run the three classes again**

Run: `tools/test.sh --project win32ui BreadcrumbTests`, `tools/test.sh --project win32ui SplitButtonTests`, `tools/test.sh --project win32ui EnabledChangedHookTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs tests/Darkraise.Win32UI.Tests/EnabledChangedHookTests.cs
git commit -m "test(breadcrumb): pin overflow and button clicks"
```

### Task 36: HotkeyRecorder late second stroke (defect) and sequence and input edge cases

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs:84-88` (`KeyDown`)
- Test: `tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** PC-21-13, PC-21-15

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs`, add these tests after `ReleasingModifiersAfterTheFirstChordOfASequenceDoesNotCancel`:

```csharp
    [Fact]
    public void ASecondStrokeAfterTheTimeoutCommitsTheFirstChordAlone()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);
        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);

        // No Tick ran between the strokes, which is what a busy message loop does to the frame clock.
        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyS, true, false, false, TimeSpan.FromSeconds(2)));

        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false)), recorder.Result);
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void EscapeAsTheSecondStrokeCancelsTheWholeSequence()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);
        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);
        recorder.KeyUp(Ctrl, false, false, false);

        Assert.Equal(HotkeyRecordResult.Cancelled, recorder.KeyDown(VirtualKeys.Escape, false, false, false, T0));

        Assert.Null(recorder.Result);
        Assert.Null(recorder.PendingFirst);
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void TheSameChordTwiceIsATwoStrokeSequence()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);
        var ctrlK = new KeyChord(KeyK, true, false, false);
        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);

        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyK, true, false, false, T0));

        Assert.Equal(new KeySequence(ctrlK, ctrlK), recorder.Result);
    }
```

In `tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs`, add this test after `TheStartingEnterIsNotRecorded`:

```csharp
    [Fact]
    public void SpaceStartsRecording_AndItsReleaseIsNotRecorded()
    {
        var input = Make();

        input.OnKeyDown(VirtualKeys.Space);
        input.OnKeyUp(VirtualKeys.Space);

        Assert.True(input.IsRecording);
        Assert.Null(input.Value);
    }
```

replace the whole method `DeleteClearsAnIdleValue` with:

```csharp
    [Theory]
    [InlineData(VirtualKeys.Delete)]
    [InlineData(VirtualKeys.Back)]
    public void DeleteAndBackspaceClearAnIdleValue(int key)
    {
        int changed = 0;
        var input = Make();
        input.Value = CtrlS;
        input.ValueChanged += () => changed++;

        input.OnKeyDown(key);

        Assert.Null(input.Value);
        Assert.Equal(1, changed);
    }
```

and add this test after it:

```csharp
    [Fact]
    public void ClickingTheClearGlyphClearsTheValueWithoutRecording()
    {
        int changed = 0;
        var input = Make();
        input.Value = CtrlS;
        input.ValueChanged += () => changed++;
        input.ArrangeOverride(new Win32UI.Layout.Rectangle(0, 0, 200, 32));
        input.IsHovered = true;
        input.PaintForTest(new RecordingDrawingContext());
        // The 16 px clear slot sits SpacingSm in from the right edge, vertically centred.
        int glyphX = 200 - ThemeManager.Current.SpacingSm - 8;

        input.OnMouseDown(MouseButton.Left, glyphX, 16);

        Assert.Null(input.Value);
        Assert.False(input.IsRecording);
        Assert.Equal(1, changed);
    }
```

- [ ] **Step 2: Run the tests to see the defect fail**

Run: `tools/test.sh --project win32ui HotkeyRecorderTests`
Expected: FAIL in `ASecondStrokeAfterTheTimeoutCommitsTheFirstChordAlone` only (`Assert.Equal() Failure`: the result is the two-chord sequence Ctrl+K Ctrl+S, because `KeyDown` never checks the second-stroke timeout and only `Tick` does). `EscapeAsTheSecondStrokeCancelsTheWholeSequence` and `TheSameChordTwiceIsATwoStrokeSequence` PASS.

Run: `tools/test.sh --project win32ui HotkeyInputTests`
Expected: PASS (Space, Backspace and the clear glyph already behave on master).

- [ ] **Step 3: Honour the timeout on a late stroke**

In `src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs`, replace:

```csharp
    internal HotkeyRecordResult KeyDown(int vk, bool ctrl, bool shift, bool alt, TimeSpan now)
    {
        if (!IsRecording || IsIgnored(vk) || !_down.Add(vk))
            return HotkeyRecordResult.None;
```

with:

```csharp
    internal HotkeyRecordResult KeyDown(int vk, bool ctrl, bool shift, bool alt, TimeSpan now)
    {
        // The frame tick that commits a lone first chord may not have run yet; a stroke after the timeout must not
        // join that chord, so it commits the first chord exactly as the tick would have, and the stroke goes unrecorded.
        if (Tick(now) == HotkeyRecordResult.Committed)
            return HotkeyRecordResult.Committed;
        if (!IsRecording || IsIgnored(vk) || !_down.Add(vk))
            return HotkeyRecordResult.None;
```

- [ ] **Step 4: Run the tests to see them pass, then the fault checks**

Run: `tools/test.sh --project win32ui HotkeyRecorderTests` then `tools/test.sh --project win32ui HotkeyInputTests`
Expected: both PASS.

Fault checks:
1. `src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs`, in `KeyDown`: change `if (vk == VirtualKeys.Escape && !ctrl && !shift && !alt)` to `if (vk == VirtualKeys.Escape && !ctrl && !shift && !alt && _pendingFirst is null)`. Run `tools/test.sh --project win32ui HotkeyRecorderTests`. Expected FAIL: `EscapeAsTheSecondStrokeCancelsTheWholeSequence`. Revert by hand (the file also holds Step 3's change).
2. Same file, in `KeyUp`: delete the line `        _down.Remove(vk);` that directly follows `if (!IsRecording) return HotkeyRecordResult.None;` (not the one in `KeyDown`'s ChordRequired branch). Same run. Expected FAIL: `TheSameChordTwiceIsATwoStrokeSequence`. Revert by hand.
3. `src/Darkraise.Win32UI/Controls/HotkeyInput.cs:212`, in `OnKeyDown`: change `if (keyCode is VirtualKeys.Return or VirtualKeys.Space)` to `if (keyCode is VirtualKeys.Return)`. Run `tools/test.sh --project win32ui HotkeyInputTests`. Expected FAIL: `SpaceStartsRecording_AndItsReleaseIsNotRecorded`. Revert.
4. Same file, line 218: change `if (keyCode is VirtualKeys.Delete or VirtualKeys.Back && _value is not null)` to `if (keyCode is VirtualKeys.Delete && _value is not null)`. Same run. Expected FAIL: `DeleteAndBackspaceClearAnIdleValue(key: 8)`. Revert.
5. Same file, line 551, in `PaintSlot`: change `_clearRect = (slotX, slotY, SlotSize, SlotSize);` to `_clearRect = (slotX, slotY, 0f, 0f);`. Same run. Expected FAIL: `ClickingTheClearGlyphClearsTheValueWithoutRecording`. Revert.

Then: `tools/warnings.sh win32ui` shows no new warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs
git add src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs
git commit -m "fix(hotkey): honour the timeout on a late stroke"
```

### Task 37: Key-up yield in the window procedure and dialog keys through a real Drawer

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/WindowAltWiringTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** PC-21-14, XP-155-2, XP-157-2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/WindowAltWiringTests.cs`, add this nested class after the `AltUp`/`VkMenu` fields:

```csharp
    private sealed class Recorder : Control
    {
        public readonly List<int> KeyUps = [];

        public Recorder() => Focusable = true;

        internal override bool YieldsPreviewChords => true;

        protected internal override void OnKeyUp(int keyCode) => KeyUps.Add(keyCode);
    }
```

and add this theory at the end of the class:

```csharp
    [Theory]
    [InlineData(NativeConstants.WM_SYSKEYUP)]
    [InlineData(NativeConstants.WM_KEYUP)]
    public void ARecordingControlTakesTheAltRelease_AndTheMenuBarStaysShut(uint message)
    {
        var (window, router) = Wire();
        var recorder = new Recorder();
        window.Add(recorder);
        router.SetFocus(recorder);
        router.HandleSystemKeyDown(0x12, isRepeat: false, ctrlHeld: false);
        Assert.True(router.IsAltArmedForTest);

        var result = window.HandleMessageForTest(message, VkMenu, unchecked((nint)AltUp));

        Assert.Equal(IntPtr.Zero, result);
        Assert.False(router.IsAltArmedForTest);
        Assert.False(router.IsMenuBarActive);
        Assert.Equal([0x12], recorder.KeyUps);
    }
```

In `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`:

Add `using Darkraise.Win32UI.Layout;` below `using Darkraise.Win32UI.Core;`.

Replace the nested class `ProbeWindow` with:

```csharp
    private sealed class ProbeWindow : Window
    {
        public bool ShouldHandle;
        public readonly List<int> Keys = [];

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return ShouldHandle;
        }
    }
```

Replace the whole theory `WithNothingFocused_TheKeyReachesTheWindow` (its `[InlineData]` rows included) with:

```csharp
    [Theory]
    [InlineData(VkReturn, false)]
    [InlineData(VkEscape, false)]
    [InlineData(VkReturn, true)]
    [InlineData(VkEscape, true)]
    public void WithNothingFocused_TheKeyReachesTheWindow(int key, bool windowClaims)
    {
        var (window, router) = Wire();
        window.ShouldHandle = windowClaims;

        Assert.Equal(windowClaims, router.HandleKeyDown(key));

        Assert.Equal(new[] { key }, window.Keys);
    }
```

Add this helper after `OpenScope`:

```csharp
    private static (Drawer Drawer, KeyProbe Inner) OpenDrawer(ProbeWindow window, InputRouter router, bool dismissible)
    {
        var inner = new KeyProbe();
        var drawer = new Drawer { Dismissible = dismissible };
        drawer.OwnerWindow = window;
        drawer.IsVisualNode = true;
        drawer.Content = inner;
        window.Add(drawer);
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true; // pushes the drawer as the focus scope; no frame scheduler, so it opens at once
        router.SetFocus(inner);
        return (drawer, inner);
    }
```

and add these tests at the end of the class:

```csharp
    [Fact]
    public void InsideAnOpenDrawer_AnUnclaimedEnterStopsAtTheDrawer()
    {
        var (window, router) = Wire();
        var (drawer, inner) = OpenDrawer(window, router, dismissible: true);

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(new[] { VkReturn }, inner.Keys);
        Assert.Empty(window.Keys);
        Assert.True(drawer.IsOpen);
    }

    [Fact]
    public void InsideAnOpenDrawer_EscapeClosesIt_AndNeverReachesTheWindow()
    {
        var (window, router) = Wire();
        var (drawer, inner) = OpenDrawer(window, router, dismissible: true);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(new[] { VkEscape }, inner.Keys);
        Assert.False(drawer.IsOpen);
        Assert.Empty(window.Keys);
    }

    [Fact]
    public void InsideANonDismissibleDrawer_EscapeStopsAtTheDrawer()
    {
        var (window, router) = Wire();
        var (drawer, _) = OpenDrawer(window, router, dismissible: false);

        Assert.False(router.HandleKeyDown(VkEscape));

        Assert.True(drawer.IsOpen);
        Assert.Empty(window.Keys);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui WindowAltWiringTests` then `tools/test.sh --project win32ui DialogKeyScopeTests`
Expected: both PASS (the behaviour holds on master).

Fault checks:
1. `src/Darkraise.Win32UI/Controls/Window.cs:1495`, in `case NativeConstants.WM_SYSKEYUP:`, inside `if (FocusedControlYieldsKeys)`: delete `                        _inputRouter.DisarmAlt();`. Run `tools/test.sh --project win32ui WindowAltWiringTests`. Expected FAIL: `ARecordingControlTakesTheAltRelease_AndTheMenuBarStaysShut(message: 261)` (Alt stays armed). Revert.
2. `src/Darkraise.Win32UI/Controls/Window.cs:1512`, in `case NativeConstants.WM_KEYUP:`, inside `if (FocusedControlYieldsKeys)` (not the `HandleKeyUp` call ten lines lower): delete `                        _inputRouter.HandleKeyUp((int)wParam);`. Same run. Expected FAIL: `ARecordingControlTakesTheAltRelease_AndTheMenuBarStaysShut(message: 257)` (no key-up reached the recorder). Revert.
3. `src/Darkraise.Win32UI/Core/InputRouter.cs:569-570`, in `BubbleDialogKey`: change the `return true;` under `if (c.OnKeyDown(keyCode))` to `return false;`. Run `tools/test.sh --project win32ui DialogKeyScopeTests`. Expected FAIL: the two `windowClaims: True` rows of `WithNothingFocused_TheKeyReachesTheWindow` (the replaced theory discarded the return value and passed). Revert.
4. Same method, line 571: change `if (ReferenceEquals(c, scope))` to `if (ReferenceEquals(c, _window))`. Same run. Expected FAIL: `InsideAnOpenDrawer_AnUnclaimedEnterStopsAtTheDrawer` and `InsideANonDismissibleDrawer_EscapeStopsAtTheDrawer` (the key walks past the drawer to the window). Revert.
5. `src/Darkraise.Win32UI/Controls/Drawer.cs:853`, in `OnKeyDown`: change `if (keyCode == 0x1B && Dismissible) // VK_ESCAPE` to `if (keyCode == 0x1C && Dismissible) // VK_ESCAPE`. Same run. Expected FAIL: `InsideAnOpenDrawer_EscapeClosesIt_AndNeverReachesTheWindow`. Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/WindowAltWiringTests.cs tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`

- [ ] **Step 4: Run both classes again**

Run: `tools/test.sh --project win32ui WindowAltWiringTests` then `tools/test.sh --project win32ui DialogKeyScopeTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/WindowAltWiringTests.cs tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs
git commit -m "test(input): pin key-up yield and drawer keys"
```

### Task 38: Ctrl+Enter line-feed swallow through an EDIT-free seam

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs:223-263` (the `WM_CHAR` branch of `EditSubclassProc`) and `:630-631` (add a method after `SwallowsEnterChar`)
- Test: `tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs`

**Interfaces:**
- Consumes: nothing (runs after the plan's ER-T18-1 task, which may have edited the Tab line of this branch)
- Produces: nothing

**Triage:** XP-156-2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs`, add these tests after `ATextarea_KeepsAPlainEnter_AndForwardsCtrlEnter`:

```csharp
    [Fact]
    public void CtrlEnterInATextarea_SwallowsItsLineFeedCharacterOnce()
    {
        var (router, host) = Host();
        var area = Focused(router, host, new Textarea());

        Assert.True(area.HandleEnterKeyDown(shift: false, ctrl: true));

        Assert.True(area.SwallowsEditChar(0x0A));
        Assert.False(area.SwallowsEditChar(0x0A));
    }

    [Fact]
    public void ALineFeedWithNoHandledEnter_ReachesTheEdit()
    {
        var area = new Textarea();

        Assert.False(area.SwallowsEditChar(0x0A));
    }
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `tools/test.sh --project win32ui TextBoxEnterForwardingTests`
Expected: the build fails with `CS1061: 'Textarea' does not contain a definition for 'SwallowsEditChar'`.

- [ ] **Step 3: Move the WM_CHAR decision into an instance method**

This is a move, not a rewrite: the decision chain keeps every branch and its order. The only change in what runs is that the chain now reads its owner as `this`.

In `src/Darkraise.Win32UI/Controls/TextBox.cs`, in `EditSubclassProc`, replace the whole `WM_CHAR` branch, which starts with

```csharp
        else if (msg == NativeConstants.WM_CHAR && _editInstances.TryGetValue(hWnd, out var charOwner))
        {
            // Swallow the Enter/Esc character only when we handled it, so the EDIT does not beep.
```

and ends with the closing brace after the `RejectsCharacter(charOwner.CharacterFilter, (char)ch)` branch (master lines 223-263, directly above `return _editOrigProcs.TryGetValue(...)`), with:

```csharp
        else if (
            msg == NativeConstants.WM_CHAR
            && _editInstances.TryGetValue(hWnd, out var charOwner)
            && charOwner.SwallowsEditChar((int)wParam)
        )
        {
            return IntPtr.Zero;
        }
```

Then add this method directly after `SwallowsEnterChar` (master line 631):

```csharp
    /// <summary>
    /// The <c>WM_CHAR</c> branch of <see cref="EditSubclassProc"/>, extracted like <see cref="HandleEnterKeyDown"/> so it
    /// runs without a live EDIT: whether a character of <paramref name="ch"/> is dropped instead of reaching the EDIT.
    /// </summary>
    internal bool SwallowsEditChar(int ch)
    {
        // Swallow the Enter/Esc character only when we handled it, so the EDIT does not beep.
        // A multi-line field must still receive a plain Enter to insert the newline.
        if (ch == VkReturn)
        {
            if (SwallowsEnterChar(InputState.IsKeyDown(VkShift), InputState.IsKeyDown(VkControl)))
                return true;
        }
        else if (ch == VkLineFeed && TakePendingEnterCharSwallow())
        {
            return true;
        }
        else if (ch == VkEscape && Cancelled is not null)
        {
            return true;
        }
        else if (ch == VirtualKeys.Back && _pendingBackspaceCharSwallow)
        {
            _pendingBackspaceCharSwallow = false;
            return true;
        }
        else if (ch == VkPasteChar && TryConsumePaste(PasteInterceptor))
        {
            SyncAndInvalidate();
            return true;
        }
        else if (ch == VkTab && TabMovesFocus(InputState.IsKeyDown(VkShift)))
        {
            // Focus already moved on the key-down; drop the tab char so a multi-line field
            // never inserts a literal \t. (A single-line EDIT ignores it anyway — swallowing
            // keeps both paths symmetric with the Enter/Esc char handling above.)
            return true;
        }
        else if (RejectsCharacter(CharacterFilter, (char)ch))
        {
            return true;
        }
        return false;
    }
```

Before deleting the old branch, compare it with the method above line by line. Task 4 has already changed the Tab condition to `ch == VkTab && charOwner.TabMovesFocus(InputState.IsKeyDown(VkShift))` (Contracts, `TextBox.TabMovesFocus(bool shift)`); the method carries that condition without the `charOwner.` prefix. If any other condition in the branch differs from the method, keep the branch's condition; the method must make exactly the decisions the branch made.

- [ ] **Step 4: Run the tests to see them pass, then the fault check**

Run: `tools/test.sh --project win32ui TextBoxEnterForwardingTests`, then `tools/test.sh --project win32ui TextBox` (every class whose name contains `TextBox`), then `tools/test.sh --project win32ui Textarea`
Expected: all PASS.

Fault check: in the new `SwallowsEditChar`, change `else if (ch == VkLineFeed && TakePendingEnterCharSwallow())` to `else if (ch == VkLineFeed && _pendingEnterCharSwallow)`. Run `tools/test.sh --project win32ui TextBoxEnterForwardingTests`. Expected FAIL: `CtrlEnterInATextarea_SwallowsItsLineFeedCharacterOnce` (the second line feed is swallowed too, so a later Ctrl+J would vanish). Revert by hand.

Then: `tools/warnings.sh win32ui` shows no new warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs
git add src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/TextBoxEnterForwardingTests.cs
git commit -m "refactor(textbox): pin the Ctrl+Enter LF swallow"
```

### Task 39: BindableInt culture and TabCollection Count

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/Draml/DramlSetterCultureTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/TabCollectionTests.cs:17,41`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** XP-92-8, XP-116-m1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/Draml/DramlSetterCultureTests.cs`, add `using System.Globalization;` below `namespace Darkraise.Win32UI.Tests.Draml;`, and add this test after `BindableDouble_TextValue_IsReadCultureInvariant`:

```csharp
    [Fact]
    public void BindableInt_IsReadCultureInvariant()
    {
        int applied = 0;
        var setter = DramlSetter.BindableInt((_, value) => applied = value);
        var control = new Label();
        // German writes integers exactly as the invariant culture does, so it alone cannot tell an invariant read from
        // a current-culture one; German with another minus sign can.
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NegativeSign = "~";
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            setter.ApplyValue!(control, "-5");
            Assert.Equal(-5, applied);

            setter.ApplyText(control, "-7");
            Assert.Equal(-7, applied);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
```

In `tests/Darkraise.Win32UI.Tests/TabCollectionTests.cs`, in `Add_RaisesItemAdded_AndIncreasesCount` replace the line `        Assert.Single(coll);` (line 17) with:

```csharp
        Assert.Single(coll);
        // Assert.Single counts through the enumerator; the Count property is a separate member.
        int count = coll.Count;
        Assert.Equal(1, count);
```

and in `RemoveAt_RaisesItemRemoved_WithCorrectIndex` replace the line `        Assert.Single(coll);` (line 41) with:

```csharp
        Assert.Single(coll);
        int count = coll.Count;
        Assert.Equal(1, count);
```

(The local keeps xUnit2013, which the test project treats as an error, from flagging `Assert.Equal(1, coll.Count)`.)

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui DramlSetterCultureTests` then `tools/test.sh --project win32ui TabCollectionTests`
Expected: both PASS (the behaviour holds on master).

Fault checks:
1. `src/Darkraise.Win32UI/Draml/DramlSetter.cs:156`, in `BindableInt`: change `Convert.ToInt32(v ?? 0, System.Globalization.CultureInfo.InvariantCulture)` to `Convert.ToInt32(v ?? 0, System.Globalization.CultureInfo.CurrentCulture)`. Run `tools/test.sh --project win32ui DramlSetterCultureTests`. Expected FAIL: `BindableInt_IsReadCultureInvariant` (`FormatException`). Revert.
2. Same file, line 38, in `WholeNumber`: change `System.Globalization.CultureInfo.InvariantCulture,` to `System.Globalization.CultureInfo.CurrentCulture,`. Same run. Expected FAIL: `BindableInt_IsReadCultureInvariant` at the `ApplyText` step (`expected an integer, got '-7'`). Revert.
3. `src/Darkraise.Win32UI/Controls/Tabs/TabCollection.cs:10`: change `public int Count => _items.Count;` to `public int Count => _items.Count + 1;`. Run `tools/test.sh --project win32ui TabCollectionTests`. Expected FAIL: `Add_RaisesItemAdded_AndIncreasesCount` and `RemoveAt_RaisesItemRemoved_WithCorrectIndex`. Revert.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/Draml/DramlSetterCultureTests.cs tests/Darkraise.Win32UI.Tests/TabCollectionTests.cs`

- [ ] **Step 4: Run both classes again**

Run: `tools/test.sh --project win32ui DramlSetterCultureTests` then `tools/test.sh --project win32ui TabCollectionTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/Draml/DramlSetterCultureTests.cs tests/Darkraise.Win32UI.Tests/TabCollectionTests.cs
git commit -m "test(draml): pin BindableInt culture, tab Count"
```

### Task 40: Correct the Slider, RichTooltip and key-routing docs

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Slider.cs:107-111` (TrackStops summary), `:302`, `:415`, `:1141-1142` (MeasureText crefs)
- Modify: `src/Darkraise.Win32UI/Controls/SliderPainter.cs:9`, `:19`
- Modify: `src/Darkraise.Win32UI/Controls/RichTooltip.cs:7-11`
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs:1508-1513` (YieldsPreviewChords summary)
- Modify: `src/Darkraise.Win32UI/Controls/CascadeSelect.cs:180`
- Modify: `tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs:1`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `ER-T02-2, ER-T04-1, ER-T04-5, PC-22-10, PC-23-5, XP-92-9`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Record the warning baseline**

```bash
mkdir -p .superpowers/tmp
tools/warnings.sh win32ui Controls/Slider.cs Controls/SliderPainter.cs Controls/RichTooltip.cs Controls/Control.cs Controls/CascadeSelect.cs > .superpowers/tmp/y1-warn-before.txt; echo "exit $?"
```

Expected: `exit 0` or `exit 1` (a build error is exit 2: stop and report). Keep the file.

- [ ] **Step 2: Make the doc edits**

Each edit replaces the exact old text with the new text. Change nothing else.

(a) ER-T02-2, `src/Darkraise.Win32UI/Controls/Slider.cs`. Old:

```csharp
    /// <summary>
    /// Paints the track as one gradient through these stops (positions 0..1, Min to Max) instead of the rail and the
    /// accent fill, for a scale whose colours say what the value means (temperature, tint, a tone ramp). Null (the
    /// default) keeps the rail and the fill.
    /// </summary>
    public IReadOnlyList<GradientStop>? TrackStops
```

New:

```csharp
    /// <summary>
    /// Paints the track as one gradient through these stops (positions 0..1, Min to Max) instead of the rail and the
    /// accent fill, for a scale whose colours say what the value means (temperature, tint, a tone ramp). Null (the
    /// default) keeps the rail and the fill. The stops are copied when set, so editing the list afterwards changes
    /// nothing, and assigning the same list again is ignored: assign a new list to change the track.
    /// </summary>
    public IReadOnlyList<GradientStop>? TrackStops
```

(b) XP-92-9, the same file, three crefs. Old (one line):

```csharp
    /// the ctx-less <see cref="Darkraise.Win32UI.Graphics.ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload,
```

New:

```csharp
    /// the ctx-less <see cref="ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload,
```

Old (one line):

```csharp
    /// <see cref="Darkraise.Win32UI.Graphics.ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload — a process-wide
```

New:

```csharp
    /// <see cref="ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload — a process-wide
```

Old (two lines):

```csharp
    /// live render target), in which case the ctx-less <see
    /// cref="Darkraise.Win32UI.Graphics.ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload is used instead
```

New:

```csharp
    /// live render target), in which case the ctx-less
    /// <see cref="ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload is used instead
```

(`Slider.cs` already has `using Darkraise.Win32UI.Graphics;`, so the short cref resolves.)

(c) XP-92-9, `src/Darkraise.Win32UI/Controls/CascadeSelect.cs`. Old:

```csharp
    /// <see cref="Darkraise.Win32UI.Graphics.ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> API used to draw.
```

New:

```csharp
    /// <see cref="ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> API used to draw.
```

(d) PC-22-10, `src/Darkraise.Win32UI/Controls/SliderPainter.cs`. Old:

```csharp
    /// <summary>Fills a pill-shaped rail whose corner radius is half its shorter side. Painted immediately, during the caller's paint pass.</summary>
```

New:

```csharp
    /// <summary>
    /// Fills a pill-shaped rail whose corner radius is half its shorter side. Painted immediately, during the caller's
    /// paint pass.
    /// </summary>
```

Old:

```csharp
    /// <summary>Paints a round thumb as a border-coloured disc with a smaller fill-coloured disc inside it. Painted immediately, during the caller's paint pass.</summary>
```

New:

```csharp
    /// <summary>
    /// Paints a round thumb as a border-coloured disc with a smaller fill-coloured disc inside it. Painted immediately,
    /// during the caller's paint pass.
    /// </summary>
```

(e) ER-T04-1, `src/Darkraise.Win32UI/Controls/RichTooltip.cs`. Old:

```csharp
/// Fills a plain <see cref="Tooltip"/> with a richer layout: a bold title with an optional shortcut chip, one line of
/// description and an optional illustration, at a fixed width. The tooltip keeps its own dwell, cursor anchoring,
```

New:

```csharp
/// Fills a plain <see cref="Tooltip"/> with a richer layout: a bold title with an optional shortcut chip, a description
/// that wraps within the fixed width, and an optional illustration. The tooltip keeps its own dwell, cursor anchoring,
```

(f) PC-23-5, `src/Darkraise.Win32UI/Controls/Control.cs`. Old:

```csharp
    /// True while this control records raw keys (a listening HotkeyInput). The input router then hands it
    /// every key before its own Escape, Tab, Apps-key and menu handling, and the window skips its
    /// shortcut hooks and Alt menu handling, so a shortcut can be recorded instead of run.
    /// </summary>
    internal virtual bool YieldsPreviewChords => false;
```

New:

```csharp
    /// True while this control records raw keys (a listening HotkeyInput). The input router then hands it
    /// every key before its own Escape, Tab, Apps-key and menu handling, and the window skips its
    /// shortcut hooks and Alt menu handling, so a shortcut can be recorded instead of run. A key its
    /// <see cref="OnKeyDown"/> leaves unhandled goes no further: the router does not bubble it to the ancestors.
    /// </summary>
    internal virtual bool YieldsPreviewChords => false;
```

(g) ER-T04-5, `tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs`: delete the first line, which reads exactly

```csharp
// tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
```

so the file starts with `using Darkraise.Win32UI.Controls;`.

- [ ] **Step 3: Check nothing over 130 columns remains in the touched lines**

```bash
awk 'length > 130 && /MeasureText\(string, float\?/ {print FILENAME":"FNR}' src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Controls/CascadeSelect.cs
awk 'length > 130 {print FILENAME":"FNR}' src/Darkraise.Win32UI/Controls/SliderPainter.cs
head -1 tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
```

Expected: the two `awk` commands print nothing; `head` prints `using Darkraise.Win32UI.Controls;`.

- [ ] **Step 4: Build, run the suite and compare warnings**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Controls/SliderPainter.cs src/Darkraise.Win32UI/Controls/RichTooltip.cs src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/CascadeSelect.cs tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
tools/build.sh src/Darkraise.Win32UI/Darkraise.Win32UI.csproj
tools/test.sh --project win32ui
tools/warnings.sh win32ui Controls/Slider.cs Controls/SliderPainter.cs Controls/RichTooltip.cs Controls/Control.cs Controls/CascadeSelect.cs > .superpowers/tmp/y1-warn-after.txt; diff .superpowers/tmp/y1-warn-before.txt .superpowers/tmp/y1-warn-after.txt && echo SAME
```

Expected: the build reports 0 errors (an unresolved cref would be CS1574, an error under TreatWarningsAsErrors); the win32ui suite reports 0 failed; the last command prints `SAME`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Controls/SliderPainter.cs src/Darkraise.Win32UI/Controls/RichTooltip.cs src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/CascadeSelect.cs tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
git commit -m "docs(win32ui): fix slider, tooltip and key docs"
```

---

### Task 41: Correct stale prose and add the missing why-comments

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/MessageLoop.cs:107-108`
- Modify: `src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs:350-352`
- Modify: `src/Darkraise.Win32UI/Controls/TreeView.Selection.cs:5`
- Modify: `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs:257`, `:304`, `:1337`
- Modify: `src/Darkraise.Win32UI/Controls/Calendar.cs:209`, `:1383`
- Modify: `src/Darkraise.Win32UI/Controls/LayoutPrimitives/Inline.cs:16`
- Modify: `src/Darkraise.Win32UI/Controls/Card.cs:392`
- Modify: `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:259`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphObjectToolbar.cs:17`
- Modify: `src/Darkraise.Win32UI/Controls/AdornedInput.cs:162`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/LayoutOrderRepair.cs:19` (insert a summary)
- Modify: `src/Darkraise.Win32UI/Core/InputRouter.cs:551-554` (HandleEnter)
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs:629-631` (SwallowsEnterChar)
- Modify: `tests/Darkraise.Win32UI.Tests/InvalidationHygieneTests.cs:10-14` (class summary)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `XP-85, XP-92-2, XP-92-4, XP-92-10, XP-155-1, XP-156-1`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 3 - spec 0 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Record the warning baseline**

```bash
mkdir -p .superpowers/tmp
tools/warnings.sh win32ui Core/MessageLoop.cs Core/InputRouter.cs Controls/DataGrid.Selection.cs Controls/TreeView.Selection.cs Dialogs/FileBrowserView.cs Controls/Calendar.cs Controls/LayoutPrimitives/Inline.cs Controls/Card.cs Theming/ThemeTokens.cs Controls/NodeGraph/GraphObjectToolbar.cs Controls/AdornedInput.cs Layout/Graph/LayoutOrderRepair.cs Controls/TextBox.cs > .superpowers/tmp/y2-warn-before.txt; echo "exit $?"
```

Expected: `exit 0` or `exit 1` (exit 2 is a build error: stop and report).

- [ ] **Step 2: Make the edits**

Each edit replaces the exact old text with the new text. Only comments, doc comments and one attribute string change.

(a) XP-85, `src/Darkraise.Win32UI/Core/MessageLoop.cs`. Old:

```csharp
    // Test seam: returns the static loop to its never-initialized state, which nothing in production
    // can do, so a test of the Initialize lifecycle holds whichever test ran before it.
```

New:

```csharp
    // Test seam: clears the UI-thread id and the stopped flag, which nothing in production can do, so a
    // test of the Initialize lifecycle holds whichever test ran before it. The dispatcher HWND and the
    // calling thread's SynchronizationContext survive: the next Initialize reuses the HWND and installs a
    // new context, so this is not a return to the never-initialized state.
```

(b) XP-92-2, the selection enums are now `One` and the vertical primitive is `StackPanel`.

`src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs`, old:

```csharp
    /// <see cref="SelectionUnit"/>. <see cref="DataGridSelectionMode.Multiple"/> only — Single-mode
    /// grids leave the key unhandled. The checkbox CHECKED set is deliberately untouched (G9:
    /// checked ≠ selected; the select-all header owns that set).
```

new:

```csharp
    /// <see cref="SelectionUnit"/>. <see cref="DataGridSelectionMode.Multiple"/> only — a
    /// <see cref="DataGridSelectionMode.One"/> grid leaves the key unhandled. The checkbox CHECKED set
    /// is deliberately untouched (G9: checked ≠ selected; the select-all header owns that set).
```

`src/Darkraise.Win32UI/Controls/TreeView.Selection.cs`, old:

```csharp
    // All selected nodes (the primary is _selectedNode). In Single mode this never exceeds one.
```

new:

```csharp
    // All selected nodes (the primary is _selectedNode). With TreeSelectionMode.One this never exceeds one.
```

`src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`, three comment lines. Old:

```csharp
        // needed in its own right too: SelectedIndex's setter only reconciles SelectedIndices in Single
```

new:

```csharp
        // needed in its own right too: SelectedIndex's setter only reconciles SelectedIndices in One
```

Old:

```csharp
                // SelectedIndex's setter only reconciles SelectedIndices in Single mode (mirrors the
```

new:

```csharp
                // SelectedIndex's setter only reconciles SelectedIndices in One mode (mirrors the
```

Old:

```csharp
        // explicitly (SelectedIndex's setter alone only reconciles SelectedIndices in Single mode)
```

new:

```csharp
        // explicitly (SelectedIndex's setter alone only reconciles SelectedIndices in One mode)
```

`src/Darkraise.Win32UI/Controls/Calendar.cs`, old:

```csharp
    /// <summary>Selection behavior: Single (default), Range (two-press start/end machine), or None
```

new:

```csharp
    /// <summary>Selection behavior: One (default), Range (two-press start/end machine), or None
```

Old:

```csharp
    /// <summary>Enter/Space: select the focused day (Single/Range) or zoom into the focused tile.</summary>
```

new:

```csharp
    /// <summary>Enter/Space: select the focused day (One/Range) or zoom into the focused tile.</summary>
```

`src/Darkraise.Win32UI/Controls/LayoutPrimitives/Inline.cs`, old:

```csharp
        // (tighter) default gap rather than inheriting Stack's Density default.
```

new:

```csharp
        // (tighter) default gap rather than inheriting StackPanel's Density default.
```

`src/Darkraise.Win32UI/Controls/Card.cs`, old:

```csharp
        // follows base-first (see Stack/Grid/AdornedInput/Collapsible) — keep this one consistent.
```

new:

```csharp
        // follows base-first (see StackPanel/Grid/AdornedInput/Collapsible) — keep this one consistent.
```

`src/Darkraise.Win32UI/Theming/ThemeTokens.cs`, old:

```csharp
    /// <summary>Framework default gap between Stack children (the <c>StackGap.Density</c> value).</summary>
```

new:

```csharp
    /// <summary>Framework default gap between StackPanel children (the <c>StackGap.Density</c> value).</summary>
```

`src/Darkraise.Win32UI/Controls/NodeGraph/GraphObjectToolbar.cs`, old:

```csharp
        // Inline is the HORIZONTAL layout primitive (Stack is vertical, and its orientation is not
```

new:

```csharp
        // Inline is the HORIZONTAL layout primitive (StackPanel is vertical, and its orientation is not
```

(c) XP-92-4, `src/Darkraise.Win32UI/Controls/AdornedInput.cs` (the code reads the static `TextBox.InnerTextPadding`). Old:

```csharp
            + "is _input.InnerTextPadding, which is already token-driven"
```

new:

```csharp
            + "is TextBox.InnerTextPadding, which is already token-driven"
```

(d) XP-92-10, `src/Darkraise.Win32UI/Layout/Graph/LayoutOrderRepair.cs`. Old:

```csharp
public static class LayoutOrderRepair
{
    public static bool Apply<TKey>(
```

New:

```csharp
public static class LayoutOrderRepair
{
    /// <summary>
    /// Repairs <paramref name="positions"/> in place, in the caller's own integer coordinates, moving a node one unit at
    /// a time.
    /// </summary>
    /// <typeparam name="TKey">The node id type.</typeparam>
    /// <param name="positions">The positions to repair, keyed by node id; every moved node is written back.</param>
    /// <param name="constraints">The (before, after) order constraints; a pair naming a key that is not in
    /// <paramref name="positions"/> is skipped.</param>
    /// <param name="rank">Every key of <paramref name="positions"/> in rank order; an exact tie moves the later-ranked
    /// key.</param>
    /// <returns>True when the repair settled within the guard; false must be treated as a refusal.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">A key of <paramref name="positions"/> is not in <paramref name="rank"/>.</exception>
    public static bool Apply<TKey>(
```

(e) XP-155-1, `src/Darkraise.Win32UI/Core/InputRouter.cs`. The write in `HandleEnter` is redundant only on the `HandleKeyDown` path; `TextBox.HandleEnterKey` reaches `HandleEnter` without passing `HandleKeyDown`, so the write stays and gets its reason. Old:

```csharp
    internal bool HandleEnter(Control? bubbleStart)
    {
        _lastInputWasKeyboard = true;
```

New:

```csharp
    internal bool HandleEnter(Control? bubbleStart)
    {
        // HandleKeyDown has already set this; a native EDIT's forwarded Enter has not.
        _lastInputWasKeyboard = true;
```

(f) XP-156-1, `src/Darkraise.Win32UI/Controls/TextBox.cs`. Old:

```csharp
    /// <summary>Whether the WM_CHAR carriage return paired with an Enter key-down is dropped.</summary>
    internal bool SwallowsEnterChar(bool shift, bool ctrl) =>
```

New:

```csharp
    /// <summary>Whether the WM_CHAR carriage return paired with an Enter key-down is dropped.</summary>
    // Keep the Submitted fallback: a box with a Submitted handler must drop the carriage return even when no
    // swallow is pending, because a handler that runs a nested message loop can let a key-down on this EDIT
    // clear the pending swallow before this character arrives.
    internal bool SwallowsEnterChar(bool shift, bool ctrl) =>
```

(g) The class summary of `tests/Darkraise.Win32UI.Tests/InvalidationHygieneTests.cs`, which an earlier task made stale by adding `Control.InvalidateCountForTest`. Old:

```csharp
/// HWND-free contract is the host PerformLayout call (RequestHostLayout) and the cached-box-style
/// refresh (InvalidateBoxStyle); a plain Invalidate has no HWND-free observable, so pure-repaint
/// setters are pinned only via their same-value guard where a side effect exists.
```

New:

```csharp
/// HWND-free contract is the host PerformLayout call (RequestHostLayout) and the cached-box-style
/// refresh (InvalidateBoxStyle); a plain Invalidate is observable only through
/// Control.InvalidateCountForTest, which the setter tests of NumberInput and Collapsible read.
```

- [ ] **Step 3: Check the prose is gone**

```bash
rg -n "Single mode|Single-mode|Single \(default\)|\(Single/Range\)|Stack's Density|see Stack/|between Stack children|\(Stack is vertical|_input\.InnerTextPadding|never-initialized state" src/Darkraise.Win32UI
awk 'length > 130 {print FILENAME":"FNR}' src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs src/Darkraise.Win32UI/Layout/Graph/LayoutOrderRepair.cs
```

Expected: the `rg` prints nothing. The `awk` prints nothing for `LayoutOrderRepair.cs`; for `DataGrid.Selection.cs` it prints no line between 348 and 353.

- [ ] **Step 4: Build, run the suite and compare warnings**

```bash
csharpier format src/Darkraise.Win32UI/Core/MessageLoop.cs src/Darkraise.Win32UI/Core/InputRouter.cs src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs src/Darkraise.Win32UI/Controls/TreeView.Selection.cs src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs src/Darkraise.Win32UI/Controls/Calendar.cs src/Darkraise.Win32UI/Controls/LayoutPrimitives/Inline.cs src/Darkraise.Win32UI/Controls/Card.cs src/Darkraise.Win32UI/Theming/ThemeTokens.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphObjectToolbar.cs src/Darkraise.Win32UI/Controls/AdornedInput.cs src/Darkraise.Win32UI/Layout/Graph/LayoutOrderRepair.cs src/Darkraise.Win32UI/Controls/TextBox.cs
tools/build.sh src/Darkraise.Win32UI/Darkraise.Win32UI.csproj
tools/test.sh --project win32ui
tools/warnings.sh win32ui Core/MessageLoop.cs Core/InputRouter.cs Controls/DataGrid.Selection.cs Controls/TreeView.Selection.cs Dialogs/FileBrowserView.cs Controls/Calendar.cs Controls/LayoutPrimitives/Inline.cs Controls/Card.cs Theming/ThemeTokens.cs Controls/NodeGraph/GraphObjectToolbar.cs Controls/AdornedInput.cs Layout/Graph/LayoutOrderRepair.cs Controls/TextBox.cs > .superpowers/tmp/y2-warn-after.txt; diff .superpowers/tmp/y2-warn-before.txt .superpowers/tmp/y2-warn-after.txt && echo SAME
```

Expected: build 0 errors; win32ui suite 0 failed; `SAME`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Core/MessageLoop.cs src/Darkraise.Win32UI/Core/InputRouter.cs src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs src/Darkraise.Win32UI/Controls/TreeView.Selection.cs src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs src/Darkraise.Win32UI/Controls/Calendar.cs src/Darkraise.Win32UI/Controls/LayoutPrimitives/Inline.cs src/Darkraise.Win32UI/Controls/Card.cs src/Darkraise.Win32UI/Theming/ThemeTokens.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphObjectToolbar.cs src/Darkraise.Win32UI/Controls/AdornedInput.cs src/Darkraise.Win32UI/Layout/Graph/LayoutOrderRepair.cs src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/InvalidationHygieneTests.cs
git commit -m "docs(win32ui): correct stale comments and prose"
```

---

### Task 42: Drop dead code and dispose the ModalDialog test locals

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Animate.cs:127-132`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/TokenGalleryDemos.cs:222-225`
- Modify: `tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs` (lines 29, 30, 40, 41, 76, 93, 122, 136, 144, 152, 169, 227, 244, 266, 281, 299)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `XP-92-5, XP-92-6, XP-92-11`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Record the warning baseline and confirm the dead method has no caller**

```bash
mkdir -p .superpowers/tmp
tools/warnings.sh win32ui Controls/Animate.cs > .superpowers/tmp/y3-warn-before.txt; echo "exit $?"
rg -n "ApplyAnimationPostEffects" src tests samples
```

Expected: warnings `exit 0` or `exit 1`; `rg` prints only `src/Darkraise.Win32UI/Controls/Animate.cs` (the declaration). If any other file names it, stop and report.

- [ ] **Step 2: Make the edits**

(a) XP-92-5, `src/Darkraise.Win32UI/Controls/Animate.cs`: delete these lines and the blank line after them:

```csharp
    /// <summary>Apply opacity/scale effects AFTER children are painted.</summary>
    internal static void ApplyAnimationPostEffects(IDrawingContext ctx, float w, float h)
    {
        // No post-effects — Pulse and Ping now use transforms (opacity/scale), not overlays
    }
```

(b) XP-92-6, `samples/Darkraise.Win32UIDemo/Demos/TokenGalleryDemos.cs`. Old:

```csharp
            new TokenRow("ScrimOwnerDim", t => ThemeTokens.ScrimOwnerDim, Specimen.Overlay, "Owner blocked by its modal"),
            new TokenRow("ScrimModalBackdrop", t => ThemeTokens.ScrimModalBackdrop, Specimen.Overlay, "Modal-dialog backdrop"),
            new TokenRow("ScrimMediaHover", t => ThemeTokens.ScrimMediaHover, Specimen.Overlay, "Over-media plate, hovered"),
            new TokenRow("ScrimMediaRest", t => ThemeTokens.ScrimMediaRest, Specimen.Overlay, "Over-media plate at rest"),
```

New:

```csharp
            new TokenRow("ScrimOwnerDim", _ => ThemeTokens.ScrimOwnerDim, Specimen.Overlay, "Owner blocked by its modal"),
            new TokenRow("ScrimModalBackdrop", _ => ThemeTokens.ScrimModalBackdrop, Specimen.Overlay, "Modal-dialog backdrop"),
            new TokenRow("ScrimMediaHover", _ => ThemeTokens.ScrimMediaHover, Specimen.Overlay, "Over-media plate, hovered"),
            new TokenRow("ScrimMediaRest", _ => ThemeTokens.ScrimMediaRest, Specimen.Overlay, "Over-media plate at rest"),
```

(c) XP-92-11, `tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs`: every `ModalDialog` a test creates into a local is disposed. Run:

```bash
sed -i -E 's/^(\s+)var (dialog|withIcon|withPainter|bare|named) = new ModalDialog/\1using var \2 = new ModalDialog/' tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs
rg -c "using var (dialog|withIcon|withPainter|bare|named) = new ModalDialog" tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs
rg -n "^\s+var (dialog|withIcon|withPainter|bare|named) = new ModalDialog" tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs
```

Expected: the count prints `17` (sixteen changed lines plus the one at line 200 that already had `using`); the last `rg` prints nothing. `var dialog = Assert.IsType<ModalDialog>(...)` (the dialog the owner window holds) is not a `new ModalDialog` line and stays as it is.

- [ ] **Step 3: Build and run**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Animate.cs samples/Darkraise.Win32UIDemo/Demos/TokenGalleryDemos.cs tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs
tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj
tools/test.sh --project win32ui ModalDialogTests
```

Expected: the demo build (which builds Win32UI too) reports 0 errors; `ModalDialogTests` 0 failed.

- [ ] **Step 4: Run the suite and compare warnings**

```bash
tools/test.sh --project win32ui
tools/warnings.sh win32ui Controls/Animate.cs > .superpowers/tmp/y3-warn-after.txt; diff .superpowers/tmp/y3-warn-before.txt .superpowers/tmp/y3-warn-after.txt && echo SAME
```

Expected: 0 failed; `SAME`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Animate.cs samples/Darkraise.Win32UIDemo/Demos/TokenGalleryDemos.cs tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs
git commit -m "refactor(win32ui): drop dead code, dispose dialogs"
```

---

### Task 43: Tidy the TreeView drag-drop helpers

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TreeView.DragDrop.cs:1-6` (usings), `:19` (`_dragNodes`), `:122` (`BeginDrag`), `:175` (`EndDragState`), `:237-247` (`DrawDropIndicator`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `ER-T40-1, ER-T40-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

- [ ] **Step 1: Record the warning baseline**

```bash
mkdir -p .superpowers/tmp
tools/warnings.sh win32ui Controls/TreeView.DragDrop.cs > .superpowers/tmp/y4-warn-before.txt; echo "exit $?"
```

Expected: `exit 0` or `exit 1`.

- [ ] **Step 2: Make the edits in `src/Darkraise.Win32UI/Controls/TreeView.DragDrop.cs`**

(a) ER-T40-2: the drag list becomes a `ReadOnlyCollection`, so `DraggedNodes` (protected) and `TreeDragEventArgs.Dragged` no longer hand out a `List` a caller can cast back and mutate. Old usings:

```csharp
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
```

New:

```csharp
using System.Collections.ObjectModel;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
```

Old:

```csharp
    private List<TreeNode> _dragNodes = [];
```

New:

```csharp
    private ReadOnlyCollection<TreeNode> _dragNodes = ReadOnlyCollection<TreeNode>.Empty;
```

Old (in `BeginDrag`):

```csharp
        _dragNodes = _selected.Contains(pressNode) ? new List<TreeNode>(_selected) : [pressNode];
```

New:

```csharp
        List<TreeNode> carried = _selected.Contains(pressNode) ? new List<TreeNode>(_selected) : [pressNode];
        _dragNodes = carried.AsReadOnly();
```

Old (in `EndDragState`):

```csharp
        _dragNodes = [];
```

New:

```csharp
        _dragNodes = ReadOnlyCollection<TreeNode>.Empty;
```

`DraggedNodes => _dragNodes`, `var dragged = _dragNodes;`, `IsValidDrop(dragged, ...)` (takes `IReadOnlyList<TreeNode>`), `new TreeDragEventArgs(dragged, ...)` and `_dragNodes.Contains(target)` compile unchanged.

(b) ER-T40-1: `DrawDropIndicator` reads the row from `RowBounds` instead of repeating its arithmetic. `RowBounds(node, contentArea)` returns `(contentArea.X, top, contentArea.Width - reserve, itemHeight)` with the same `top` and `reserve` the old code computed, and null exactly when `IndexOfFlat` is negative. Old:

```csharp
    private void DrawDropIndicator(IDrawingContext ctx, Rectangle contentArea)
    {
        int index = IndexOfFlat(_dropTarget);
        if (index < 0)
            return;

        var itemHeight = ItemHeight;
        int top = contentArea.Y + _reveal.RowTop(index, itemHeight) - _scroller.Offset;
        int reserve = VisualContentHeight > contentArea.Height ? ScrollbarPainter.StripWidth : 0;
        int w = contentArea.Width - reserve;
        var color = Tokens.Primary.Base;
```

New:

```csharp
    private void DrawDropIndicator(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_dropTarget is null || RowBounds(_dropTarget, contentArea) is not { } row)
            return;

        int top = row.Y;
        int itemHeight = row.Height;
        int w = row.Width;
        var color = Tokens.Primary.Base;
```

The rest of the method (the clip, the `Into` outline and the `Before`/`After` line, which use `top`, `itemHeight` and `w`) stays as it is.

- [ ] **Step 3: Run the TreeView and editor layer tests**

```bash
csharpier format src/Darkraise.Win32UI/Controls/TreeView.DragDrop.cs
tools/test.sh --project win32ui TreeView
tools/test.sh --project editor --shard Darkraise.Imaging.Editor.Tests.Panels
```

Expected: both runs 0 failed (`LayersTreeView` in the editor reads `DraggedNodes.Contains` and `DraggedNodes[0]`).

- [ ] **Step 4: Run the suite and compare warnings**

```bash
tools/test.sh --project win32ui
tools/warnings.sh win32ui Controls/TreeView.DragDrop.cs > .superpowers/tmp/y4-warn-after.txt; diff .superpowers/tmp/y4-warn-before.txt .superpowers/tmp/y4-warn-after.txt && echo SAME
```

Expected: 0 failed; `SAME`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/TreeView.DragDrop.cs
git commit -m "refactor(treeview): tidy the drag-drop helpers"
```

---

### Task 44: Cache the Breadcrumb slots

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Breadcrumb.cs` (fields after `_overflowMenu`, `CurrentWeight`, `ComputeSlots`)
- Test: `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`

**Interfaces:**
- Consumes: the NEW-1 task's Breadcrumb change (slots laid out from the content box, Contract C1 `Control.LocalContentBox()`); this task relies on that change keeping `private List<Slot> ComputeSlots(float available)` with slots laid out from `x = 0`.
- Produces: nothing

**Triage:** `PC-22-2, PC-22-3`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Check the precondition and record the warning baseline**

```bash
rg -n "private List<Slot> ComputeSlots\(float available\)|float x = 0f;|CurrentWeight" src/Darkraise.Win32UI/Controls/Breadcrumb.cs
mkdir -p .superpowers/tmp
tools/warnings.sh win32ui Controls/Breadcrumb.cs > .superpowers/tmp/y5-warn-before.txt; echo "exit $?"
```

Expected: `rg` prints the `ComputeSlots(float available)` signature, one `float x = 0f;` line inside it, and the `CurrentWeight` lines. If the signature differs or `ComputeSlots` no longer starts its slots at `x = 0f` (the content-box origin moved inside it), stop and report BLOCKED: the cache key below would then miss the origin, which is a Padding input.

- [ ] **Step 2: Write the guard test**

In `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`, add this test as a new member of `BreadcrumbTests`, directly after the closing brace of `TheCurrentItemIsTruncatedWithTheEmphasisMeasure` (whose last lines are `ThemeRenderer.MeasureText(label, tokens.FontSizeEmphasis, tokens.FontWeightBold).Width <= Breadcrumb.MaxLabelWidth`, `        );`, `    }`):

```csharp

    [Fact]
    public void TheSlotsFollowTheItemsTheWidthTheSizeAndTheTheme()
    {
        var items = Enumerable.Range(0, 3).Select(i => new BreadcrumbItem($"Level {i}", Tag: i)).ToList();
        var crumb = new Breadcrumb { Items = items };

        Assert.Equal([0, 1, 2], crumb.SlotsForTest(4000).Select(s => s.ItemIndex));
        Assert.Equal([0, -1, 2], crumb.SlotsForTest(1).Select(s => s.ItemIndex));

        items.Add(new BreadcrumbItem("Level 3", Tag: 3));
        Assert.Equal([0, 1, 2, 3], crumb.SlotsForTest(4000).Select(s => s.ItemIndex));

        float mediumSecondX = crumb.SlotsForTest(4000)[1].X;
        crumb.Size = BreadcrumbSize.Sm;
        Assert.NotEqual(mediumSecondX, crumb.SlotsForTest(4000)[1].X);

        float firstWidth = crumb.SlotsForTest(4000)[0].Width;
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            Assert.NotEqual(firstWidth, crumb.SlotsForTest(4000)[0].Width);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }
```

Run: `tools/test.sh --project win32ui BreadcrumbTests`
Expected: PASS (the slots are recomputed on every call on master; this test guards the cache added next).

- [ ] **Step 3: Add the cache and rename CurrentWeight**

In `src/Darkraise.Win32UI/Controls/Breadcrumb.cs`:

(a) PC-22-3: replace every `CurrentWeight` with `CurrentItemWeight` (the declaration `private static int CurrentWeight => Tokens.FontWeightBold;` and its uses in `MeasureText` and `OnPaintContent`). Then `rg -c "CurrentWeight\b" src/Darkraise.Win32UI/Controls/Breadcrumb.cs` prints nothing and `rg -c CurrentItemWeight src/Darkraise.Win32UI/Controls/Breadcrumb.cs` prints `3`.

(b) PC-22-2: after the line `    private DropdownMenu? _overflowMenu;` add:

```csharp

    // The last layout and every input it was laid out from: paint, every pointer move, key and focus change read
    // the slots, and each layout measures every label.
    private List<Slot>? _slots;
    private float _slotsAvailable;
    private int _slotsThemeGeneration;
    private BreadcrumbSize _slotsSize;
    private BreadcrumbItem[] _slotsItems = [];
```

(c) Rename the existing method `private List<Slot> ComputeSlots(float available)` to `private List<Slot> LayOutSlots(float available)`. Change only its name; its body stays exactly as an earlier task left it. Then add these two methods directly above `LayOutSlots`:

```csharp
    private List<Slot> ComputeSlots(float available)
    {
        if (_slots is not null && SlotInputsMatch(available))
            return _slots;
        _slots = LayOutSlots(available);
        _slotsAvailable = available;
        _slotsThemeGeneration = ThemeManager.Generation;
        _slotsSize = _size;
        _slotsItems = [.. _items];
        return _slots;
    }

    // Items is compared item by item rather than by reference, because a caller may edit the list it handed over in
    // place; BreadcrumbItem is an immutable record, so reference equality per item is enough. Width and Padding reach
    // the key through the available width, and every theme or density change bumps the generation.
    private bool SlotInputsMatch(float available)
    {
        if (
            available != _slotsAvailable
            || _slotsThemeGeneration != ThemeManager.Generation
            || _slotsSize != _size
            || _slotsItems.Length != _items.Count
        )
            return false;
        for (int i = 0; i < _slotsItems.Length; i++)
        {
            if (!ReferenceEquals(_slotsItems[i], _items[i]))
                return false;
        }
        return true;
    }
```

Every caller (`CurrentSlots`, `OnPaintContent`, `SlotsForTest`) keeps calling `ComputeSlots`; none of them mutates the returned list.

- [ ] **Step 4: Show the guard catches a stale cache, then run**

Introduce this one-line fault in `SlotInputsMatch`: delete `            || _slotsThemeGeneration != ThemeManager.Generation`. Run `tools/test.sh --project win32ui BreadcrumbTests`. Expected: FAIL in `TheSlotsFollowTheItemsTheWidthTheSizeAndTheTheme` at the density assertion (`Assert.NotEqual` failure). Revert the fault (restore the deleted line exactly).

```bash
csharpier format src/Darkraise.Win32UI/Controls/Breadcrumb.cs tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs
tools/test.sh --project win32ui Breadcrumb
tools/test.sh --project win32ui --timeout 1800
tools/warnings.sh win32ui Controls/Breadcrumb.cs > .superpowers/tmp/y5-warn-after.txt; diff .superpowers/tmp/y5-warn-before.txt .superpowers/tmp/y5-warn-after.txt && echo SAME
```

Expected: `Breadcrumb` (BreadcrumbTests and BreadcrumbBarTests) 0 failed; the whole suite 0 failed; `SAME`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Breadcrumb.cs tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs
git commit -m "perf(breadcrumb): cache the laid-out slots"
```

---

### Task 45: Share the RangeSlider bubble anchors

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/RangeSlider.cs` (fields after `_mergeTarget`; `AxisPosition`; `MergedText`; `TooltipsOverlap`; the thumb loop in `OnPaintContent`; `OnPaintForeground`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `PC-22-4, PC-22-5`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

PC-22-5 is resolved by keeping the call where it is and saying why: the merge target depends on the bubble texts and the positions that frame paints (values, width, format and theme all feed it), and moving it to every setter that could change one of those would itself change when the merge starts. `SetMergeTarget` registers with the scheduler only while `_mergeT` differs from the target and no registration exists, on the UI thread.

- [ ] **Step 1: Record the warning baseline**

```bash
mkdir -p .superpowers/tmp
tools/warnings.sh win32ui Controls/RangeSlider.cs > .superpowers/tmp/y6-warn-before.txt; echo "exit $?"
```

- [ ] **Step 2: Make the edits in `src/Darkraise.Win32UI/Controls/RangeSlider.cs`**

(a) After the line `    private bool _mergeTarget;` add:

```csharp
    private static readonly Thumb[] BothThumbs = [Thumb.Low, Thumb.High];
```

(b) Old:

```csharp
    private float AxisPosition(int x, int y) => _orientation == Orientation.Vertical ? y : x;
```

New:

```csharp
    private float AxisPosition(int x, int y) => _orientation == Orientation.Vertical ? y : x;

    private (float X, float Y) Anchor(float along, float cross) =>
        _orientation == Orientation.Vertical ? (cross, along) : (along, cross);
```

(c) Old:

```csharp
    private string MergedText() => $"{Format(_low)} – {Format(_high)}";
```

New (the separator is the same space, en dash U+2013, space):

```csharp
    private string MergedText() => MergedText(Format(_low), Format(_high));

    private static string MergedText(string lowText, string highText) => $"{lowText} – {highText}";
```

(d) Old:

```csharp
    private bool TooltipsOverlap()
    {
        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);
        if (_orientation == Orientation.Vertical)
            return Math.Abs(lowPos - highPos) < TooltipBubbleHeight + Tokens.SpacingXs;
        float halfLow = BubbleWidth(Format(_low)) / 2f;
        float halfHigh = BubbleWidth(Format(_high)) / 2f;
        return highPos - halfHigh - (lowPos + halfLow) < Tokens.SpacingXs;
    }
```

New:

```csharp
    private bool TooltipsOverlap() => TooltipsOverlap(Format(_low), Format(_high));

    private bool TooltipsOverlap(string lowText, string highText)
    {
        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);
        if (_orientation == Orientation.Vertical)
            return Math.Abs(lowPos - highPos) < TooltipBubbleHeight + Tokens.SpacingXs;
        float halfLow = BubbleWidth(lowText) / 2f;
        float halfHigh = BubbleWidth(highText) / 2f;
        return highPos - halfHigh - (lowPos + halfLow) < Tokens.SpacingXs;
    }
```

(e) In `OnPaintContent`, old:

```csharp
        foreach (var thumb in new[] { Thumb.Low, Thumb.High })
        {
            float at = thumb == Thumb.Low ? lowPos : highPos;
            var fill =
                _active == thumb ? Tokens.Primary.Pressed
                : _hover == thumb ? Tokens.Primary.Hover
                : Tokens.Primary.Base;
            float cx = vertical ? centre : at;
            float cy = vertical ? at : centre;
            SliderPainter.PaintDisc(ctx, cx, cy, ThumbDiameter, 1f, fill, Tokens.Border);
        }
```

New:

```csharp
        foreach (var thumb in BothThumbs)
        {
            float at = thumb == Thumb.Low ? lowPos : highPos;
            var fill =
                _active == thumb ? Tokens.Primary.Pressed
                : _hover == thumb ? Tokens.Primary.Hover
                : Tokens.Primary.Base;
            var (cx, cy) = Anchor(at, centre);
            SliderPainter.PaintDisc(ctx, cx, cy, ThumbDiameter, 1f, fill, Tokens.Border);
        }
```

(f) Replace the whole `OnPaintForeground` method (from `    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)` through its closing brace, just before `    private void SetMergeTarget(bool merged)`) with:

```csharp
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        bool vertical = _orientation == Orientation.Vertical;
        float centre = CrossCentre;
        float radius = ThumbDiameter / 2f;

        if (IsFocusVisible)
        {
            var (cx, cy) = Anchor(PositionOf(GetEnd(_focus)), centre);
            var ring = FocusRing.Default(Tokens);
            VisualTreeRenderer.PaintFocusRingAt(
                ctx,
                cx - radius,
                cy - radius,
                ThumbDiameter,
                ThumbDiameter,
                new CornerRadius(radius),
                ring,
                ring.Width
            );
        }

        if (!_showValueTooltip)
            return;
        bool dragging = _active != Thumb.None;
        if (!dragging && !IsFocusVisible)
            return;

        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);
        var (lowX, lowY) = Anchor(lowPos, centre);
        var (highX, highY) = Anchor(highPos, centre);

        if (!dragging)
        {
            bool onHigh = _focus == Thumb.High;
            SliderPainter.PaintBubble(
                ctx,
                Format(GetEnd(_focus)),
                onHigh ? highX : lowX,
                onHigh ? highY : lowY,
                vertical,
                radius,
                Tokens.Foreground,
                1f
            );
            return;
        }

        string lowText = Format(_low);
        string highText = Format(_high);
        // Paint decides the merge because the overlap depends on the texts and positions this frame paints;
        // SetMergeTarget registers for frame ticks only while the merge has not reached its target.
        SetMergeTarget(TooltipsOverlap(lowText, highText));
        if (_mergeT < 1f)
        {
            float alpha = 1f - _mergeT;
            SliderPainter.PaintBubble(ctx, lowText, lowX, lowY, vertical, radius, Tokens.Foreground, alpha);
            SliderPainter.PaintBubble(ctx, highText, highX, highY, vertical, radius, Tokens.Foreground, alpha);
        }
        if (_mergeT > 0f)
        {
            var (midX, midY) = Anchor((lowPos + highPos) / 2f, centre);
            SliderPainter.PaintBubble(
                ctx,
                MergedText(lowText, highText),
                midX,
                midY,
                vertical,
                radius,
                Tokens.Foreground,
                _mergeT
            );
        }
    }
```

Every anchor equals the old `vertical ? centre : at` / `vertical ? at : centre` pair, and the strings are the same `Format` results, computed once per frame instead of twice.

- [ ] **Step 3: Run the RangeSlider tests**

```bash
csharpier format src/Darkraise.Win32UI/Controls/RangeSlider.cs
tools/test.sh --project win32ui RangeSlider
```

Expected: 0 failed.

- [ ] **Step 4: Run the suite and compare warnings**

```bash
tools/test.sh --project win32ui
tools/warnings.sh win32ui Controls/RangeSlider.cs > .superpowers/tmp/y6-warn-after.txt; diff .superpowers/tmp/y6-warn-before.txt .superpowers/tmp/y6-warn-after.txt && echo SAME
```

Expected: 0 failed; `SAME`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/RangeSlider.cs
git commit -m "refactor(rangeslider): share bubble anchors"
```

---

### Task 46: Remove the forwarders and split the test seams from production

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs:436-442` (add `DeliverYieldedKeyUp`), `:1491-1497` and `:1507-1513` (the two key-up cases)
- Modify: `src/Darkraise.Win32UI/Controls/Slider.cs` (`OnPaintForeground` call at `:241-242`, crefs at `:285`, `:296`, method at `:478-498`)
- Modify: `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs:231-237`
- Modify: `src/Darkraise.Win32UI/Dialogs/BreadcrumbBar.cs:12`, `:94`, `:103`
- Modify: `tests/Darkraise.Win32UI.Tests/FileBrowserLogicTests.cs` (usings, six calls from `:118`)
- Modify: `tests/Darkraise.Win32UI.Tests/BreadcrumbBarTests.cs:207`
- Modify: `src/Darkraise.Win32UI/Controls/SplitButton.cs:106-110`
- Modify: `src/Darkraise.Win32UI/Controls/EmptyState.cs:138-143`, `:161`
- Modify: `src/Darkraise.Win32UI/Controls/HotkeyInput.cs:323-330`

**Interfaces:**
- Consumes: nothing
- Produces: `internal void Window.DeliverYieldedKeyUp(int vk)` (task-local; Task 37's key-up test drives `Window.HandleMessageForTest` and stays valid after the extraction)

**Triage:** `PC-22-6, PC-22-7, PC-22-8, PC-22-9`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 3 - spec 0 - coupling 0 - risk 0 = 3

`FileBrowserLogic` is `internal static class` (`src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs:58`), so its `public static CollapseBreadcrumb` is not public surface: removing it changes no public API, and nothing outside this repository's Win32UI project and its tests calls it (`rg CollapseBreadcrumb` over src, tests, samples, `../darkfoto` and `../darkraise-modder`, 2026-10-18).

- [ ] **Step 1: Record the warning baseline**

```bash
mkdir -p .superpowers/tmp
tools/warnings.sh win32ui Controls/Window.cs Controls/Slider.cs Dialogs/FileBrowserLogic.cs Dialogs/BreadcrumbBar.cs Controls/SplitButton.cs Controls/EmptyState.cs Controls/HotkeyInput.cs > .superpowers/tmp/y7-warn-before.txt; echo "exit $?"
```

- [ ] **Step 2: PC-22-6, one key-up delivery in `src/Darkraise.Win32UI/Controls/Window.cs`**

Old:

```csharp
        _inputRouter?.DisarmAlt();
        _inputRouter?.HandleKeyDown(vk);
    }
```

(the end of `DeliverYieldedSystemKey`) new:

```csharp
        _inputRouter?.DisarmAlt();
        _inputRouter?.HandleKeyDown(vk);
    }

    /// <summary>Hands a key release to the yielding focused control, disarming Alt so the release opens no menu bar.</summary>
    internal void DeliverYieldedKeyUp(int vk)
    {
        _inputRouter?.DisarmAlt();
        _inputRouter?.HandleKeyUp(vk);
    }
```

Then, in `WndProc`, the `WM_SYSKEYUP` and `WM_KEYUP` cases each start with this identical block. Old (it occurs exactly twice; use the Edit tool with `replace_all: true`):

```csharp
                    if (FocusedControlYieldsKeys)
                    {
                        _inputRouter.DisarmAlt();
                        _inputRouter.HandleKeyUp((int)wParam);
                        return IntPtr.Zero;
                    }
```

New:

```csharp
                    if (FocusedControlYieldsKeys)
                    {
                        DeliverYieldedKeyUp((int)wParam);
                        return IntPtr.Zero;
                    }
```

Check: `rg -c "DeliverYieldedKeyUp\(\(int\)wParam\)" src/Darkraise.Win32UI/Controls/Window.cs` prints `2`, and `rg -n "_inputRouter.HandleKeyUp\(\(int\)wParam\)" src/Darkraise.Win32UI/Controls/Window.cs` prints exactly one line (the plain `WM_KEYUP` path after the TextBox branch).

- [ ] **Step 3: PC-22-7, the two forwarders**

(a) `src/Darkraise.Win32UI/Controls/Slider.cs`. Old (in `OnPaintForeground`):

```csharp
        if (ShowValueTooltip && (IsPressed || IsFocusVisible))
            PaintValueBubble(ctx, cx, cy);
```

New:

```csharp
        if (ShowValueTooltip && (IsPressed || IsFocusVisible))
            SliderPainter.PaintBubble(
                ctx,
                FormatValue(),
                cx,
                cy,
                Orientation == Orientation.Vertical,
                ThumbRadius,
                Tokens.Foreground,
                1f
            );
```

Delete the forwarder and its summary (the whole block below, including the blank line after it):

```csharp
    /// <summary>
    /// Paints the floating value bubble anchored at the thumb centre: above the thumb for
    /// <see cref="Orientation.Horizontal"/> (the room <see cref="MeasureOverride"/> reserves as
    /// extra height), beside it for <see cref="Orientation.Vertical"/> (reserved as extra width —
    /// range-pickers.md's "rotated 90°" anatomy applied to the tooltip too).
    /// </summary>
    private void PaintValueBubble(IDrawingContext ctx, float thumbCx, float thumbCy)
    {
        SliderPainter.PaintBubble(
            ctx,
            FormatValue(),
            thumbCx,
            thumbCy,
            Orientation == Orientation.Vertical,
            ThumbRadius,
            Tokens.Foreground,
            1f
        );
    }
```

Two doc comments name it. Old:

```csharp
    /// (<see cref="PaintValueBubble"/>), so only its own height needs reserving — its width grows
```

new:

```csharp
    /// (<see cref="SliderPainter.PaintBubble"/>), so only its own height needs reserving — its width grows
```

Old:

```csharp
    /// <see cref="ShowValueTooltip"/> is on. Unlike the horizontal case, <see cref="PaintValueBubble"/>
```

new:

```csharp
    /// <see cref="ShowValueTooltip"/> is on. Unlike the horizontal case, <see cref="SliderPainter.PaintBubble"/>
```

Check: `rg -n PaintValueBubble src tests` prints nothing.

(b) `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs`: delete this block and the blank line after it:

```csharp
    /// <summary>Decide which breadcrumb segments stay visible; see <see cref="Controls.BreadcrumbCollapse"/>.</summary>
    public static IReadOnlyList<int> CollapseBreadcrumb(
        IReadOnlyList<float> chipWidths,
        float separatorWidth,
        float ellipsisWidth,
        float available
    ) => Controls.BreadcrumbCollapse.Collapse(chipWidths, separatorWidth, ellipsisWidth, available);
```

`src/Darkraise.Win32UI/Dialogs/BreadcrumbBar.cs` (already `using Darkraise.Win32UI.Controls;`). Old:

```csharp
/// <see cref="FileBrowserLogic.CollapseBreadcrumb"/>), always keeping the root and the current
```

new:

```csharp
/// <see cref="BreadcrumbCollapse.Collapse"/>), always keeping the root and the current
```

Old:

```csharp
        var order = FileBrowserLogic.CollapseBreadcrumb(widths, sep, ell, available);
```

new:

```csharp
        var order = BreadcrumbCollapse.Collapse(widths, sep, ell, available);
```

Old:

```csharp
            // CollapseBreadcrumb's overflow branch ("root › … › current" when even that does not fit)
```

new:

```csharp
            // BreadcrumbCollapse.Collapse's overflow branch ("root › … › current" when even that does not fit)
```

`tests/Darkraise.Win32UI.Tests/FileBrowserLogicTests.cs`: old first line:

```csharp
using Darkraise.Win32UI.Dialogs;
```

new:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
```

Then replace every `FileBrowserLogic.CollapseBreadcrumb(` with `BreadcrumbCollapse.Collapse(` (six occurrences; the arguments and the assertions stay as they are; the test names stay):

```bash
sed -i 's/FileBrowserLogic\.CollapseBreadcrumb(/BreadcrumbCollapse.Collapse(/g' tests/Darkraise.Win32UI.Tests/FileBrowserLogicTests.cs
rg -c "BreadcrumbCollapse\.Collapse\(" tests/Darkraise.Win32UI.Tests/FileBrowserLogicTests.cs
```

Expected: `6`.

`tests/Darkraise.Win32UI.Tests/BreadcrumbBarTests.cs`, old:

```csharp
        // Precondition: this width forces CollapseBreadcrumb's overflow branch, whose "root › … ›
```

new:

```csharp
        // Precondition: this width forces BreadcrumbCollapse.Collapse's overflow branch, whose "root › … ›
```

Check: `rg -n "CollapseBreadcrumb\b" src` prints nothing (the test names `CollapseBreadcrumb_*` in `FileBrowserLogicTests.cs` remain and are fine).

- [ ] **Step 4: PC-22-8 and PC-22-9**

(a) `src/Darkraise.Win32UI/Controls/SplitButton.cs`. The getter maps a null `Tooltip.Text` to `""`; the setter now stores what the getter returns, so a value round-trips. Only a caller passing `null!` to this non-nullable property sees a difference (the tooltip gets empty text instead of none); no caller in this repository does. Old:

```csharp
    public string ChevronTooltip
    {
        get => _chevronTooltip.Text ?? "";
        set => _chevronTooltip.Text = value;
    }
```

New:

```csharp
    public string ChevronTooltip
    {
        get => _chevronTooltip.Text ?? "";
        set => _chevronTooltip.Text = value ?? "";
    }
```

(b) `src/Darkraise.Win32UI/Controls/EmptyState.cs`. Old:

```csharp
    internal void StartEnterForTest()
    {
        Opacity = 0f;
        _elapsedMs = 0f;
        _animating = true;
    }
```

New:

```csharp
    internal void StartEnterForTest() => StartEnter();
```

Old (in `ArrangeOverride`):

```csharp
        StartEnterForTest();
        TickScheduler = scheduler;
```

New:

```csharp
        StartEnter();
        TickScheduler = scheduler;
```

Old:

```csharp
    void IFrameTickable.OnFrameTick(float deltaMs) => Tick(deltaMs);
```

New:

```csharp
    void IFrameTickable.OnFrameTick(float deltaMs) => Tick(deltaMs);

    private void StartEnter()
    {
        Opacity = 0f;
        _elapsedMs = 0f;
        _animating = true;
    }
```

(c) `src/Darkraise.Win32UI/Controls/HotkeyInput.cs`. Old:

```csharp
    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _pulseMs = (_pulseMs + deltaMs) % PulseMs;
        TickForTest();
        Invalidate();
    }

    internal void TickForTest() => Apply(_recorder.Tick(Clock()));
```

New:

```csharp
    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _pulseMs = (_pulseMs + deltaMs) % PulseMs;
        TickRecorder();
        Invalidate();
    }

    internal void TickForTest() => TickRecorder();

    private void TickRecorder() => Apply(_recorder.Tick(Clock()));
```

Check: `rg -n "StartEnterForTest\(\)|TickForTest\(\)" src/Darkraise.Win32UI/Controls/EmptyState.cs src/Darkraise.Win32UI/Controls/HotkeyInput.cs` prints only the two seam declarations.

- [ ] **Step 5: Run, compare warnings and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Window.cs src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs src/Darkraise.Win32UI/Dialogs/BreadcrumbBar.cs tests/Darkraise.Win32UI.Tests/FileBrowserLogicTests.cs tests/Darkraise.Win32UI.Tests/BreadcrumbBarTests.cs src/Darkraise.Win32UI/Controls/SplitButton.cs src/Darkraise.Win32UI/Controls/EmptyState.cs src/Darkraise.Win32UI/Controls/HotkeyInput.cs
tools/build.sh src/Darkraise.Win32UI/Darkraise.Win32UI.csproj
tools/test.sh --project win32ui
tools/warnings.sh win32ui Controls/Window.cs Controls/Slider.cs Dialogs/FileBrowserLogic.cs Dialogs/BreadcrumbBar.cs Controls/SplitButton.cs Controls/EmptyState.cs Controls/HotkeyInput.cs > .superpowers/tmp/y7-warn-after.txt; diff .superpowers/tmp/y7-warn-before.txt .superpowers/tmp/y7-warn-after.txt && echo SAME
```

Expected: build 0 errors; win32ui 0 failed (in particular `WindowYieldTests`, `SliderTests`, `FileBrowserLogicTests`, `BreadcrumbBarTests`, `SplitButtonTests`, `EmptyStateTests`, `HotkeyInputTests`); `SAME`.

```bash
git add src/Darkraise.Win32UI/Controls/Window.cs src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs src/Darkraise.Win32UI/Dialogs/BreadcrumbBar.cs tests/Darkraise.Win32UI.Tests/FileBrowserLogicTests.cs tests/Darkraise.Win32UI.Tests/BreadcrumbBarTests.cs src/Darkraise.Win32UI/Controls/SplitButton.cs src/Darkraise.Win32UI/Controls/EmptyState.cs src/Darkraise.Win32UI/Controls/HotkeyInput.cs
git commit -m "refactor(win32ui): remove forwarders, split seams"
```

---

### Task 47: Reject a non-subsequence before the fuzzy-match table

**Files:**
- Modify: `src/Darkraise/Text/Matching/FuzzyMatcher.cs:37-38` (after `if (m > n) return null;`), and add a private method before `IsBoundary`
- Test: `tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Triage:** `PC-22-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

`FuzzyMatcher` is in core (`Darkraise`, portable, no native import). The alignment table reaches its last row exactly when the query is a case-insensitive (`char.ToLowerInvariant`) subsequence of the candidate: every match cell can take any earlier match cell of the row above as its predecessor (the diagonal for `j - 1`, the running best for every `k <= j - 2`), and no reachable score comes near `Unreachable`. So a linear pre-scan that returns null for a non-subsequence returns null exactly where the table did, and skips the two `m * n` arrays a palette row allocates for it.

- [ ] **Step 1: Write the guard test**

In `tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs`, directly after the closing brace of `UnmatchedCharacterReturnsNull`, add:

```csharp

    [Fact]
    public void OutOfOrderCharactersReturnNull_AndCaseDoesNotBreakASubsequence()
    {
        Assert.Null(FuzzyMatcher.Match("evas", "Save"));
        Assert.NotNull(FuzzyMatcher.Match("SV", "save"));
    }
```

Run: `tools/test.sh --project core FuzzyMatcher`
Expected: PASS on master (the table already returns these); it guards the pre-check below.

- [ ] **Step 2: Record the warning baseline**

```bash
mkdir -p .superpowers/tmp
tools/warnings.sh core Text/Matching/ > .superpowers/tmp/y8-warn-before.txt; echo "exit $?"
```

- [ ] **Step 3: Add the pre-check**

In `src/Darkraise/Text/Matching/FuzzyMatcher.cs`, old:

```csharp
        if (m > n)
            return null;

        var score = new int[m * n];
```

New:

```csharp
        if (m > n)
            return null;
        if (!IsSubsequence(query, candidate))
            return null;

        var score = new int[m * n];
```

Old:

```csharp
    private static bool IsBoundary(string text, int index)
```

New:

```csharp
    private static bool IsSubsequence(string query, string candidate)
    {
        int i = 0;
        for (int j = 0; j < candidate.Length && i < query.Length; j++)
        {
            if (char.ToLowerInvariant(candidate[j]) == char.ToLowerInvariant(query[i]))
                i++;
        }
        return i == query.Length;
    }

    private static bool IsBoundary(string text, int index)
```

- [ ] **Step 4: Show the guard catches a case-sensitive pre-check, then run**

Introduce this one-line fault in `IsSubsequence`: change `if (char.ToLowerInvariant(candidate[j]) == char.ToLowerInvariant(query[i]))` to `if (candidate[j] == query[i])`. Run `tools/test.sh --project core FuzzyMatcher`. Expected: FAIL in `OutOfOrderCharactersReturnNull_AndCaseDoesNotBreakASubsequence` (`Assert.NotNull` failure) and in `MatchingIgnoresCase`. Revert the fault.

```bash
csharpier format src/Darkraise/Text/Matching/FuzzyMatcher.cs tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs
tools/test.sh --project core FuzzyMatcher
tools/test.sh --project win32ui CommandPalette
tools/test.sh --project core
tools/warnings.sh core Text/Matching/ > .superpowers/tmp/y8-warn-after.txt; diff .superpowers/tmp/y8-warn-before.txt .superpowers/tmp/y8-warn-after.txt && echo SAME
```

Expected: every run 0 failed (add `--exclude-trait Category=Corpus` to the full core run if `tests/assets/verification/corpus` holds Git LFS pointer files instead of images); `SAME`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Text/Matching/FuzzyMatcher.cs tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs
git commit -m "perf(text): reject non-subsequences before the DP"
```

---

### Task 48: Close the Part A register rows

**Files:**
- Modify: `docs/superpowers/registers/2026-10-18-framework-closeout.md` (rows 2 and 11)
- Modify: `docs/superpowers/registers/2026-10-17-proposed-controls.md` (rows 21, 22, 23)
- Modify: `docs/superpowers/registers/2026-10-14-editor-redesign.md` (rows 42 to 54)
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (rows 20, 34, 85, 92, 116, 118, 136, 141, 155, 156, 157)
- Modify: `docs/superpowers/notes/2026-10-15-editor-redesign-followups.md` (seventeen lines, listed in Step 2)
- Create (git-ignored, not committed): `.superpowers/tmp/plan2-close.sh`, `.superpowers/tmp/plan2-items.tsv`, `.superpowers/tmp/plan2-commits.txt`

**Interfaces:**
- Consumes: every earlier task's `**Triage:**` line and its commit subject (the `git commit -m "..."` line of its commit step).
- Produces: nothing

**Items:** 2

**Triage:** none (register close-out for Part A: spec section 13; closeout register rows 2 and 11)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

How the commits are found: the script below reads this plan file (the one file under `docs/superpowers/plans/` whose first line starts `# Closeout plan 2`), takes each task's `**Triage:**` line and its `git commit -m "<subject>"` line, and looks the subject up in `git log --format='%h %s' master..HEAD`. Each item ID is then matched to the commit of the task whose **Triage:** line names it. Before it writes anything, it checks that every item listed below has a commit, and stops if one has none.

Items and where each outcome is written (the script does all of it; this list is what it covers):

| Target | Row or line | Items |
|---|---|---|
| closeout register | row 2 | Part A as a whole, and NEW-1, NEW-2, OC-1, which have no source row except this register and the triage note |
| closeout register | row 11 | stays open; note that Part A's share is written |
| proposed-controls register | row 21 | PC-21-1 to PC-21-19 |
| proposed-controls register | row 22 | PC-22-1 to PC-22-10 |
| proposed-controls register | row 23 | PC-23-1 to PC-23-7 (each parked ruling stands, spec 5.4; PC-23-5 documented) |
| editor-redesign register | rows 42, 44, 45, 46, 47, 49, 50, 51, 52, 53, 54 | ERR-42, ERR-44 to ERR-47, ERR-49 to ERR-54 (done) |
| editor-redesign register | rows 43, 48 | ERR-43, ERR-48 (n/a: internal, triage reason) |
| cross-platform register | row 85 | XP-85 (done) |
| cross-platform register | row 116 | XP-116-m1, XP-116-m2, XP-116-m3, XP-116-d1, XP-116-d2 (done) |
| cross-platform register | row 141 | XP-141 (done) |
| cross-platform register | row 155 | XP-155-1, XP-155-2 (done) |
| cross-platform register | row 156 | XP-156-1, XP-156-2 (done) |
| cross-platform register | row 92 | XP-92-2, -4, -5, -6, -8, -9, -10, -11 written; stays deferred for XP-92-1, -3, -7 (plan 5) |
| cross-platform register | row 157 | XP-157-2 written; stays deferred for XP-157-1 (plan 5) |
| cross-platform register | row 20 | XP-20-1 ruling; stays deferred for XP-20-2 (plan 5) |
| cross-platform register | row 34 | XP-34-1, XP-34-4 rulings; stays deferred for XP-34-2, XP-34-3 (plan 5) |
| cross-platform register | row 118 | XP-118-m2 ruling; stays deferred for XP-118-m1, -m3, -d1 (plan 5) |
| cross-platform register | row 136 | XP-136-d1 ruling; stays deferred for XP-136-m1 (plan 5) |
| followups note | `- Task 1: no test pins` | ER-T01-1, ER-T01-2, ER-T01-3, ER-T01-5 (ER-T01-4 left to plan 4) |
| followups note | `- Task 2: ColorPickerTests` | ER-T02-1, ER-T02-2, ER-T02-3 |
| followups note | `- Task 3: replaced HeaderSummaryContent` | ER-T03-1, ER-T03-2, ER-T03-3 |
| followups note | `- Task 4: doc comment says` | ER-T04-1 to ER-T04-5 |
| followups note | `- Task 5: light-theme tone ramp` | ER-T05-1 (OC-1), ER-T05-2 (close); ER-T05-3 left to plan 4 (owner call OC-2) |
| followups note | `- Task 18: TextBox.TabMovesFocus reads only WantsTabKey` | ER-T18-1, ER-T18-2 (close) |
| followups note | `- Task 40: RowBounds repeats` | ER-T40-1, ER-T40-2, ER-T40-3 |
| followups note | `- Task 42: RowContentBounds test` | ER-T42-1, ER-T42-2 (close) |
| followups note | `- Task 58: no test for a focus-visible plain ScrubField` | ER-T58-4, ER-T58-5 (ER-T58-6 left to plan 4) |
| followups note | `- Task 16: cannot-verify 16-c` | ER-P-T16-c (close) |
| followups note | `- Task 17: cannot-verify 17-b` | ER-P-T17-b (close) |
| followups note | `- Task 27: cannot-verify 27-c` | ER-P-T27-c (close) |
| followups note | `- Task 50: RightClicked fires on any right release` | ER-P-T50-b |
| followups note | `- Task 16: Collapsible ignores HeaderSummary` | ER-D-T16 (close) |
| followups note | `- Task 18: TextBox.TabMovesFocus ignores WantsShiftTabKey` | ER-D-T18 (= ER-T18-1) |
| followups note | `- Task 44: UniformGridLayout ignores a child explicit Height` | ER-D-T44-a, ER-D-T44-b (close) |
| followups note | `- RichTooltip theme values frozen at Attach` | ER-FR-04 (= ER-T04-4) |

- [ ] **Step 1: Write the close-out script**

Create `.superpowers/tmp/plan2-close.sh` with exactly this content (the quoted heredoc delimiter keeps every `$` literal until the script runs):

```bash
mkdir -p .superpowers/tmp
cat > .superpowers/tmp/plan2-close.sh <<'SCRIPT'
#!/usr/bin/env bash
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
PLAN=$(rg -l '^# Closeout plan 2' docs/superpowers/plans)
[ "$(printf '%s\n' "$PLAN" | wc -l)" -eq 1 ] || { echo "expected one plan file, got: $PLAN" >&2; exit 1; }
D=$(date +%F)
MAP=.superpowers/tmp/plan2-items.tsv
COMMITS=.superpowers/tmp/plan2-commits.txt
NOTE=docs/superpowers/notes/2026-10-15-editor-redesign-followups.md
CLOSEOUT=docs/superpowers/registers/2026-10-18-framework-closeout.md
PCREG=docs/superpowers/registers/2026-10-17-proposed-controls.md
ERREG=docs/superpowers/registers/2026-10-14-editor-redesign.md
XPREG=docs/superpowers/registers/2026-10-09-cross-platform.md

# 1. Item ID -> commit of the task whose **Triage:** line names it.
git log --format='%h %s' master..HEAD > "$COMMITS"
: > "$MAP"
items=""
while IFS= read -r line; do
  line=${line%$'\r'}
  case "$line" in
    '### Task '*) items="" ;;
    '**Triage:**'*) items=$(grep -oE '[A-Z]+(-[A-Za-z0-9]+)+' <<<"$line" | tr '\n' ' ' || true) ;;
    *'git commit -m "'*)
      subject=${line#*git commit -m \"}
      subject=${subject%%\"*}
      hash=$(awk -v s="$subject" 'substr($0, index($0, " ") + 1) == s { print $1; exit }' "$COMMITS")
      for id in $items; do printf '%s\t%s\n' "$id" "${hash:-MISSING}" >> "$MAP"; done
      ;;
  esac
done < "$PLAN"

# h ID [ID...]: the commits of the tasks naming any of these IDs, comma-separated.
h() { awk -F'\t' -v ids=" $* " 'index(ids, " " $1 " ") && !seen[$2]++ { out = out (out == "" ? "" : ", ") $2 } END { print out }' "$MAP"; }

# 2. Every Part A item with code must have a commit; stop before writing anything otherwise.
missing=0
for group in \
  ER-T01-1 ER-T01-2 ER-T01-3 ER-T02-1 ER-T02-2 ER-T02-3 ER-T03-1 ER-T03-2 \
  ER-T04-1 ER-T04-2 ER-T04-3 "ER-T04-4 ER-FR-04" ER-T04-5 "ER-T05-1 OC-1" "ER-T18-1 ER-D-T18" \
  ER-T40-1 ER-T40-2 ER-T40-3 ER-T42-1 ER-T58-4 ER-T58-5 ER-P-T50-b ER-D-T44-a NEW-1 NEW-2 XP-141 \
  ERR-42 ERR-44 ERR-45 ERR-46 ERR-47 ERR-49 ERR-50 ERR-51 ERR-52 ERR-53 ERR-54 \
  PC-21-1 PC-21-2 PC-21-3 PC-21-4 PC-21-5 PC-21-6 PC-21-7 PC-21-8 PC-21-9 PC-21-10 \
  PC-21-11 PC-21-12 PC-21-13 PC-21-14 PC-21-15 PC-21-16 PC-21-17 PC-21-18 PC-21-19 \
  PC-22-1 PC-22-2 PC-22-3 PC-22-4 PC-22-5 PC-22-6 PC-22-7 PC-22-8 PC-22-9 PC-22-10 PC-23-5 \
  XP-85 XP-92-2 XP-92-4 XP-92-5 XP-92-6 XP-92-8 XP-92-9 XP-92-10 XP-92-11 XP-116-m1 \
  XP-155-1 XP-155-2 XP-156-1 XP-156-2 XP-157-2; do
  # shellcheck disable=SC2086
  got=$(h $group)
  case "$got" in ""|*MISSING*) echo "no commit for: $group (got '$got')" >&2; missing=1 ;; esac
done
[ "$missing" -eq 0 ] || exit 1
if grep -q 'by closeout plan 2' "$NOTE"; then echo "the followups note already carries plan 2 closings" >&2; exit 1; fi

# 3. The followups note: append to the end of each named line.
append() {
  local hits
  hits=$(awk -v p="$1" '{ sub(/\r$/, "") } index($0, p) == 1' "$NOTE" | wc -l)
  [ "$hits" -eq 1 ] || { echo "line prefix matched $hits lines: $1" >&2; exit 1; }
  awk -v p="$1" -v s="$2" '{ sub(/\r$/, "") } index($0, p) == 1 { $0 = $0 s } { print }' "$NOTE" > "$NOTE.tmp"
  mv "$NOTE.tmp" "$NOTE"
}
C=" — **Closed $D** by closeout plan 2:"
append "- Task 1: no test pins" "$C ER-T01-1 the Invalidate calls are pinned ($(h ER-T01-1)); ER-T01-2 disabling ends the edit ($(h ER-T01-2)); ER-T01-3 a horizontal scroll is ignored ($(h ER-T01-3)); ER-T01-5 closed: ScrubField.MoveScrub re-anchors on the clamped Value, which is the plan's recorded incremental design, and reversing direction responds at once. ER-T01-4 is left to closeout plan 4's live-check pass."
append "- Task 2: ColorPickerTests" "$C ER-T02-1 the gradient layers are asserted ($(h ER-T02-1)); ER-T02-2 the TrackStops doc says the list is copied when set ($(h ER-T02-2)); ER-T02-3 the vertical notch Y is pinned ($(h ER-T02-3))."
append "- Task 3: replaced HeaderSummaryContent" "$C ER-T03-1 the setter restores both flags on the old control ($(h ER-T03-1)); ER-T03-2 the runtime setters are tested ($(h ER-T03-2)); ER-T03-3 closed: Collapsible.HairSpace is the literal U+200A, a report wording note, harmless."
append "- Task 4: doc comment says" "$C ER-T04-1 the summary is corrected and ER-T04-5 the path comment removed ($(h ER-T04-1 ER-T04-5)); ER-T04-2 the wrapped height is pinned ($(h ER-T04-2)); ER-T04-3 a long title wraps ($(h ER-T04-3)); ER-T04-4 the insets, width and weight follow theme and density ($(h ER-T04-4 ER-FR-04))."
append "- Task 5: light-theme tone ramp" "$C ER-T05-1 ruled by owner call OC-1, Slider stop mode draws a 1 px BorderSubtle hairline around the track ($(h ER-T05-1 OC-1)); ER-T05-2 closed: the code popovers show the plan-mandated demo code text. ER-T05-3 is left to closeout plan 4 (owner call OC-2)."
append "- Task 18: TextBox.TabMovesFocus reads only WantsTabKey" "$C ER-T18-1 Shift+Tab reads WantsShiftTabKey ($(h ER-T18-1 ER-D-T18)); ER-T18-2 closed: WantsShiftTabKeyTests pins exactly the default its name states, and the other tests in the file cover the router."
append "- Task 40: RowBounds repeats" "$C ER-T40-1 DrawDropIndicator reads RowBounds and ER-T40-2 DraggedNodes is a read-only collection ($(h ER-T40-1 ER-T40-2)); ER-T40-3 the three gaps are pinned by tests ($(h ER-T40-3))."
append "- Task 42: RowContentBounds test" "$C ER-T42-1 the reserve and checkbox terms are pinned ($(h ER-T42-1)); ER-T42-2 closed: Ruling 42-c is recorded nowhere on disk (the ledger was deleted at merge), so nothing is actionable."
append "- Task 58: no test for a focus-visible plain ScrubField" "$C ER-T58-4 and ER-T58-5 are pinned by tests ($(h ER-T58-4 ER-T58-5)). ER-T58-6 is left to closeout plan 4."
append "- Task 16: cannot-verify 16-c" "$C ER-P-T16-c closed: the Panel.BackgroundColor setter calls InvalidateHostSurfaces() and InvalidateBoxStyle()."
append "- Task 17: cannot-verify 17-b" "$C ER-P-T17-b closed: Escape goes through IDismissibleOverlay.DismissForEscape via PushOverlayRegistration and InputRouter.PushOverlay, independent of AttachTriggerEvents; Flyout.Closed += OnFlyoutClosed returns the panel (PanelIconStripTests.TheFlyoutClosingOnItsOwn_GivesThePanelBack)."
append "- Task 27: cannot-verify 27-c" "$C ER-P-T27-c closed: ContextMenu.Close calls MenuPopup.CloseAll, whose Teardown disposes the Direct2D resources and destroys the HWND, so skipping Dispose leaks nothing material; the second click of a double-click goes to the captured menu popup. The ruling stands."
append "- Task 50: RightClicked fires on any right release" "$C ER-P-T50-b fixed by one router-level check: the router tells the armed control whether the release landed outside it (Control.ReleaseLandedOutside), and the preset thumbnails, Adjustments tiles and rail slots raise their right-click only when it did not ($(h ER-P-T50-b))."
append "- Task 16: Collapsible ignores HeaderSummary" "$C ER-D-T16 closed: by design and documented, the Collapsible.HeaderSummary XML doc says it is ignored while HeaderSummaryContent is set."
append "- Task 18: TextBox.TabMovesFocus ignores WantsShiftTabKey" "$C ER-D-T18 is ER-T18-1, fixed ($(h ER-T18-1 ER-D-T18))."
append "- Task 44: UniformGridLayout ignores a child explicit Height" "$C ER-D-T44-a UniformGridLayout honours an explicit Width or Height and places the child at its cell start ($(h ER-D-T44-a)); ER-D-T44-b closed: a process note, already fixed."
append "- RichTooltip theme values frozen at Attach" "$C ER-FR-04 is ER-T04-4, fixed ($(h ER-T04-4 ER-FR-04))."

# 4. The closeout register.
bash "$REG" set "$CLOSEOUT" 2 done --assigned "$PLAN" --note "closeout plan 2 ($PLAN), closed $D: defects ER-T01-2, ER-T01-3, ER-T03-1, ER-T04-3, ER-T04-4 (= ER-FR-04), ER-T18-1 (= ER-D-T18), ER-D-T44-a, ER-P-T50-b right release ($(h ER-P-T50-b)), XP-141 ($(h XP-141)); Padding in every public control through Control.LocalContentBox, editor-redesign rows 42 to 54 ($(h ERR-42 ERR-44 ERR-45 ERR-46 ERR-47 ERR-49 ERR-50 ERR-51 ERR-52 ERR-53 ERR-54)); test gaps and tidy as written into each source row. NEW-1 (Breadcrumb Padding, $(h NEW-1)), NEW-2 (FilterChipGroup tab stop, $(h NEW-2)) and OC-1 (Slider stop-mode hairline, $(h ER-T05-1 OC-1)) have no source row except this register and the triage note, so this note is their record"
bash "$REG" set "$CLOSEOUT" 11 open --note "Part A's share written by closeout plan 2 ($PLAN) on $D: the followups-note lines of its ER items, proposed-controls rows 21 to 23, editor-redesign rows 42 to 54, cross-platform rows 20, 34, 85, 92, 116, 118, 136, 141 and 155 to 157; the other plans still write theirs"

# 5. The proposed-controls register.
n21="closed by closeout plan 2 ($PLAN) on $D, each gap pinned by a test:"
for i in $(seq 1 19); do n21="$n21 PC-21-$i ($(h PC-21-$i));"; done
n21="$n21 PC-21-13 also fixed a latent defect: HotkeyRecorder.KeyDown applies SecondStrokeTimeout itself, and its ChordRequired-plus-Sequence case closes as unreachable (the mode is one value, and a mode change cancels a recording);"
bash "$REG" set "$PCREG" 21 done --note "${n21%;}"
bash "$REG" set "$PCREG" 22 done --note "closed by closeout plan 2 ($PLAN) on $D, no behaviour change: PC-22-1 FuzzyMatcher rejects a non-subsequence before the alignment table ($(h PC-22-1)); PC-22-2 Breadcrumb caches its slots, keyed on the available width, the items, the size and the theme generation ($(h PC-22-2)); PC-22-3 CurrentWeight is CurrentItemWeight ($(h PC-22-3)); PC-22-4 the RangeSlider bubble anchors are shared and the thumb array is static ($(h PC-22-4)); PC-22-5 paint keeps setting the merge target, because the overlap depends on what that frame paints, and a comment says so ($(h PC-22-5)); PC-22-6 one Window.DeliverYieldedKeyUp serves WM_KEYUP and WM_SYSKEYUP ($(h PC-22-6)); PC-22-7 Slider.PaintValueBubble and FileBrowserLogic.CollapseBreadcrumb are removed, and FileBrowserLogic is internal, so no public surface changed ($(h PC-22-7)); PC-22-8 ChevronTooltip stores null as empty text, so it reads back what was set ($(h PC-22-8)); PC-22-9 EmptyState and HotkeyInput run a private method that their test seams forward to ($(h PC-22-9)); PC-22-10 the SliderPainter summaries wrap under 130 columns ($(h PC-22-10))"
bash "$REG" set "$PCREG" 23 done --note "closed by closeout plan 2 ($PLAN) on $D, every parked ruling stands (spec 5.4): PC-23-1 stands and is documented, FilterChipGroup.Chips is IReadOnlyList and selection.md says to add and remove through AddChip and RemoveChip; PC-23-2 stands, Slider and RangeSlider.OnPaintContent paint their own ticks, SliderPainter shares rail, disc and bubble only, and differing tick anatomies make sharing low value; PC-23-3 stands, CommandPaletteSession.Rebuild shows headers when ordered.Count > 1 over the matched groups, spec-conformant; PC-23-4 stands and is documented, selection.md says the group does not act on RemoveRequested, so the app wires it; PC-23-5 stands and is now documented in Control.YieldsPreviewChords: a key the recorder leaves unhandled is not bubbled ($(h PC-23-5)); PC-23-6 stands, a chevron press focuses the chevron (InputRouter.HandleMouseDown focuses a Focusable target) and Popover Esc restores the pushed scope's prior focus, matching actions.md, not re-driven live; PC-23-7 stands, the overlays.md CommandPalette states (load once per opening, Loading failed, reopen is retry, caret after prefill, Closed on Dispose, close on press) match CommandPalette.Open, Close and Dispose and CommandPaletteSession"

# 6. The editor-redesign register, rows 42 to 54.
for row in 42 44 45 46 47 49 50 51 52 53 54; do
  extra=""
  [ "$row" = 45 ] && extra="; the ColorSwatchButton.Active RequestHostLayout() that spec 5.2 asks for is not added, because the swatch measure returns Diameter whatever its border (ColorPickerParts.cs MeasureOverride), so the relayout would re-measure to the same size; an inset-aware swatch measure would add it"
  bash "$REG" set "$ERREG" "$row" done --note "fixed by closeout plan 2 ($PLAN) on $D: hit-testing, pointer mapping and child positions read Control.LocalContentBox and the measure adds the box insets; a Padding test per control ($(h ERR-$row))$extra"
done
bash "$REG" set "$ERREG" 43 n/a --note "Closed $D by closeout plan 2 ($PLAN): internal sealed, created only by CascadeOverlay (two sites), which never sets Padding; no host can reach it. If ever needed: row index from y - origin.Y, IsChevronZone from the content right edge"
bash "$REG" set "$ERREG" 48 n/a --note "Closed $D by closeout plan 2 ($PLAN): internal sealed, owned by the menu popup, which sets no Padding; VerticalPad is its own built-in inset. No host can reach it"

# 7. The cross-platform register.
bash "$REG" set "$XPREG" 85 done --note "fixed by closeout plan 2 ($PLAN) on $D: the ResetForTest comment says what it resets and that the dispatcher HWND and SynchronizationContext survive ($(h XP-85))"
bash "$REG" set "$XPREG" 116 done --note "closed by closeout plan 2 ($PLAN) on $D: XP-116-m1 the Count property is asserted ($(h XP-116-m1)); XP-116-m2 closed, the claim is wrong, xUnit's Assert.All collects every failing item (the line is now CodeDisplayCommandDispatchTests.cs:375); XP-116-m3 closed, the test projects run 64-bit only; XP-116-d1 closed, fixed in Task 7; XP-116-d2 closed, a process note. Full record: docs/superpowers/notes/2026-10-12-cross-platform-6-sweep-ledger.md"
bash "$REG" set "$XPREG" 141 done --note "fixed by closeout plan 2 ($PLAN) on $D: the window's WM_DESTROY closes every open overlay synchronously before DisposeContentTree, so no MenuPopup outlives its window ($(h XP-141))"
bash "$REG" set "$XPREG" 155 done --note "closed by closeout plan 2 ($PLAN) on $D: XP-155-1 the HandleEnter write stays, because TextBox.HandleEnterKey reaches HandleEnter without HandleKeyDown, and a comment says so ($(h XP-155-1)); XP-155-2 the test asserts HandleKeyDown's return value ($(h XP-155-2))"
bash "$REG" set "$XPREG" 156 done --note "closed by closeout plan 2 ($PLAN) on $D: XP-156-1 the Submitted fallback in SwallowsEnterChar carries its comment ($(h XP-156-1)); XP-156-2 the Ctrl+Enter line-feed WM_CHAR swallow is pinned by a test ($(h XP-156-2))"
bash "$REG" set "$XPREG" 92 deferred --note "minor deferred items from the spec 5 task reviews, none blocks anything; closeout plan 2 ($PLAN) closed on $D: XP-92-2 the Single and Stack prose, XP-92-4 the ThemeExempt text, XP-92-5 the dead ApplyAnimationPostEffects, XP-92-6 the lambda parameters, XP-92-9 the two long doc crefs (the fully qualified ThemeRenderer.MeasureText crefs in Slider.cs and CascadeSelect.cs), XP-92-10 the Apply summary and XP-92-11 the undisposed dialog locals ($(h XP-92-2 XP-92-4 XP-92-5 XP-92-6 XP-92-9 XP-92-10 XP-92-11)), and XP-92-8 the BindableInt culture test ($(h XP-92-8)); XP-92-1, XP-92-3 and XP-92-7 are left to closeout plan 5"
bash "$REG" set "$XPREG" 157 deferred --note "deferred from the dialog key-routing final review 2026-10-13; reviewer Minor, no one will do it unless it bites; closeout plan 2 ($PLAN) closed XP-157-2 on $D, router dialog-key tests drive a real Drawer or Popover ($(h XP-157-2)); XP-157-1 (the unnamed skip) is left to closeout plan 5"
bash "$REG" set "$XPREG" 20 deferred --note "cosmetic, no behaviour change; listed in the task 3 report; closeout plan 2 closed XP-20-1 on $D: most files have no BOM either, of the tracked src/*.cs files 2,028 start without one and 222 with one, and .editorconfig sets no charset; XP-20-2 is left to closeout plan 5"
bash "$REG" set "$XPREG" 34 deferred --note "ruling: deferred to plans 4b/4c, small cost; closeout plan 2 closed on $D XP-34-1: WindowsImageCodecs.Decode calls DecodeToSink, ReadBlocks, HasAnyBlocks and ExtractMetadataCarrier, each over the file, the measured cost is +2.1% and the gated open.jpeg24 row passes; and XP-34-4: deliberate, the DirectWriteTextLayout constructor calls CreateFactory(Shared) so that no factory is used from two threads, and a shared factory reuses the process-wide font cache; XP-34-2 and XP-34-3 are left to closeout plan 5"
bash "$REG" set "$XPREG" 118 deferred --note "minor: Rasterize has a guard but no after-dispose assertion in DirectWriteTextBackendTests; WindowsImageCodecs._disposed is a plain bool (matches the brief); WBUILD prints IL2026/IL3050 from the Win32UIDramlShowcase and Win32UIShowcase samples (counted in Task 28). discovered: the brief's WTEST filter text Imaging.Windows/Imaging.Text matches 0 tests, real namespace is Imaging.Tests.*. Full record: docs/superpowers/notes/2026-10-12-cross-platform-6-sweep-ledger.md; closeout plan 2 closed XP-118-m2 on $D: matches the brief, Dispose is not documented as thread-safe; XP-118-m1, XP-118-m3 and XP-118-d1 are left to closeout plan 5"
bash "$REG" set "$XPREG" 136 deferred --note "minor: row 111 is open with no plan or acceptance link — closing it depends on the owner looking at the live demo; the capture-limitation facts (master A/B, GetBitmap swallow) are controller-sourced. discovered: the headless capture draws no Image bitmaps at master either. Full record: docs/superpowers/notes/2026-10-12-cross-platform-6-sweep-ledger.md; closeout plan 2 closed XP-136-d1 on $D: row 111 made capture contexts refuse retained bitmaps, and Image draws through ImageSource.DrawUnretained; XP-136-m1 is left to closeout plan 5"
echo "plan 2 close-out written"
SCRIPT
bash -n .superpowers/tmp/plan2-close.sh && echo SYNTAX-OK
```

Expected: `SYNTAX-OK`.

- [ ] **Step 2: Run it**

```bash
bash .superpowers/tmp/plan2-close.sh
```

Expected: the last line is `plan 2 close-out written`. If it stops with `no commit for: <IDs>`, read `.superpowers/tmp/plan2-items.tsv` and the plan: either the task naming that ID has a different commit subject in the log than its `git commit -m` line (find the real commit with `git log --format='%h %s' master..HEAD`, report it, and stop), or no task names it (report BLOCKED with the ID). If it stops after it began writing (any other error), run `git checkout -- docs/superpowers/notes/2026-10-15-editor-redesign-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-17-proposed-controls.md docs/superpowers/registers/2026-10-14-editor-redesign.md docs/superpowers/registers/2026-10-09-cross-platform.md` before running it again.

- [ ] **Step 3: Verify**

```bash
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
rg -c 'by closeout plan 2' docs/superpowers/notes/2026-10-15-editor-redesign-followups.md
rg -n 'MISSING' docs/superpowers/notes/2026-10-15-editor-redesign-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-17-proposed-controls.md docs/superpowers/registers/2026-10-14-editor-redesign.md docs/superpowers/registers/2026-10-09-cross-platform.md
bash "$REG" check docs/superpowers/registers/2026-10-17-proposed-controls.md
bash "$REG" check docs/superpowers/registers/2026-10-14-editor-redesign.md
bash "$REG" check docs/superpowers/registers/2026-10-09-cross-platform.md
bash "$REG" check docs/superpowers/registers/2026-10-18-framework-closeout.md
rg -n '^\| (2|11) \|' docs/superpowers/registers/2026-10-18-framework-closeout.md
rg -n '^\| (21|22|23) \|' docs/superpowers/registers/2026-10-17-proposed-controls.md
rg -n '^\| (4[2-9]|5[0-4]) \|' docs/superpowers/registers/2026-10-14-editor-redesign.md
rg -n '^\| (20|34|85|92|116|118|136|141|155|156|157) \|' docs/superpowers/registers/2026-10-09-cross-platform.md
```

Expected:
- the first `rg` prints `17`; the `MISSING` search prints nothing;
- the proposed-controls, editor-redesign and cross-platform checks print `register: 0 errors`; the closeout check prints only `ERROR 1: Covers path does not exist: ...` (the known Covers-cell limitation recorded as closeout row 21) and `register: 1 errors`;
- closeout row 2 reads `done` with Assigned set to the plan path and a note naming NEW-1, NEW-2 and OC-1 with hashes; row 11 reads `open` with the Part A note;
- proposed-controls rows 21 to 23 read `done`; editor-redesign rows 43 and 48 read `n/a`, rows 42, 44 to 47 and 49 to 54 read `done`, each with a hash;
- cross-platform rows 85, 116, 141, 155 and 156 read `done`; rows 20, 34, 92, 118, 136 and 157 read `deferred` and their notes keep their old text and then name what plan 2 closed and what is left to plan 5.

- [ ] **Step 4: Commit**

```bash
git add -f docs/superpowers/notes/2026-10-15-editor-redesign-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-17-proposed-controls.md docs/superpowers/registers/2026-10-14-editor-redesign.md docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(registers): close closeout plan 2 rows"
```
