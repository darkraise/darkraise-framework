# Closeout plan 2 (Win32UI) followups

Written 2026-10-19 at the finish of `docs/superpowers/plans/2026-10-18-closeout-win32ui.md`, from the run's ledger, which is deleted with its workspace. One bullet per deferred minor finding, parked finding and non-empty `discovered:` field, with its task number. None blocks anything; closeout plans 3 to 5 pick up what they cover.

## Deferred minor findings
- Task 1: NumberInput.cs ArrangeOverride comment "Enabled isn't virtual" is stale now OnEnabledChanged syncs; the two sync lines are redundant — FIXED in the final-review fix wave (11de31b9)
- Task 2: CollapsibleSummaryTests never starts a summary control with IsHitTestTransparent=true, so that restore line is only checked against false
- Task 3: OnThemeChanged override in RichTip is untested (deleting it leaves tests green); bold weight not asserted after moving to ApplyTokens
- Task 4: TextBox.cs Tab branch reads InputState.IsKeyDown(VkShift) twice (plan-mandated shape); no test for WantsTabKey=false with WantsShiftTabKey=true
- Task 5: UniformGridLayoutTests exercises the cell cap on the width axis only and never combines an explicit size with a non-zero Margin
- Task 6: FilterChipGroupTests covers only the first-chip-selected-and-disabled case (no all-disabled, selected-not-first or RemoveChip-unsubscribe case); pre-existing: in non-single selection UpdateTabStops still sets Focusable=true on disabled chips (FilterChipGroup.cs ~154-160)
- Task 7: Slider.cs PaintStopsHairline draws 1 px outside the track bounds with no room check (fine at default sizes; tiny explicit Width/Height could clip)
- Task 8: OverlayCloseNowTests has unused VkEscape and using System (plan-mandated; Task 9 may use them); no test pins the explicit Teardown() call in MenuPopup.CloseNow; no second-CloseNow-on-disposed test
- Task 9: the Popover Esc-stack test has no precondition that the popover was on the stack; the Teardown branch of CloseNow is not exercised (Handle starts zero); CloseNow bypasses Tooltip.Close (hover-tick shim stays registered with the dying window's FrameScheduler) — final review should confirm nothing ticks a shim after WM_DESTROY
- Task 10: CloseOverlaysNow stops at the first overlay whose CloseNow throws and skips DisposeContentTree; no test pins CloseOverlaysNow-before-DisposeContentTree or a self-popping overlay — the throwing-overlay part FIXED in the final-review fix wave (ff90f554); the ordering and self-popping-overlay test gaps stand
- Task 11: landedOutside = hit != target counts a release over a hit-visible child of the armed control as outside (Task 12 must check its three controls for hit-visible children); DispatchMouseUp is not re-entrant on the same control
- Task 12: the Adjustments and ToolRail outside-release tests have no positive control (a normal right click after the outside release); covered by neighbouring tests
- Task 13: LocalContentBox clamp (Math.Max 0) is unexercised by a test and differs from ComputeContentArea for oversized borders; origin not clamped for negative Padding (contract-mandated)
- Task 14: AvatarGroup MeasureOverride doc comment still describes the footprint without the border/padding insets; no test for padding with the +N slot or the hit-test left/top edges
- Task 15: no test for the localX >= 0 guard (point in the left padding); Pagination.OnMouseMove still ignores y so top/bottom padding still hovers a cell (brief-mandated)
- Task 16: no test for an explicit Width/Height with Padding; InSwitchArea gates on x only so top/bottom padding still presses (brief-mandated)
- Task 17: pointer in the Padding zone clamps to the first/last segment (brief-mandated, untested); MaxItemWidth now measured even with explicit Width; no zero-Padding or Padding+border test
- Task 18: SegmentedDateTimeField.OnMouseDown ignores Y (pre-existing); the hit-test test uses left Padding only
- Task 19: no test for the vertical bounded-minimum branch or for Padding combined with ShowTicks/ShowTickLabels/ShowValueTooltip (the h - insets.Height ruler-reserve argument is untested); no capture of a padded slider (none required by the brief)
- Task 20: overflow AnchorRect Padding offset (Breadcrumb.cs:269) has no test; no empty-items measure assertion
- Task 21: measure test relies on fixed deltas only; no bordered-and-padded combination case
- Task 22: no test presses inside the Padding band to pin the clamp; report evidence is counts not quoted output
- Task 24: hover ignores x so left/right Padding still hovers a row and shows the hand cursor (ItemIndexAt takes only y; press-release already checks x)
- Task 25: measure and resize minimum add Padding.Vertical unconditionally though the TextBox HWND paint path (IsVisualNode false) ignores Padding; ContentOverflows/scrollbar under Padding untested
- Task 26: no fault check run for the Max setter case in TheBoundAndFormatSetters_Repaint
- Task 27: fault check 1 shows only the first spectrum gradient red; the second layer rides the same Assert.All unshown
- Task 28: clearing the summary asserts the text vanishes but not that a repaint was requested; expected strings hold literal U+200A characters (same as the neighbouring Caps test)
- Task 29: RichTooltip width assertion would also pass under the wrap fault; empty-cap test hard-codes width 12 and FontSizeSmall + 4; fault runs report failing test names only
- Task 30: DrawDropIndicator's own scrollbar reserve copy is unpinned (fault 2 targets only the RowBounds copy)
- Task 31: report quotes no fault-check failure messages (verification borderline 13); the spinner test does not dispose its Window (matches neighbours)
- Task 32: the degenerate-span theory omits a negative-length span, a start past the end, and a span wholly before the text (brief scoped three rows)
- Task 33: the vertical bubble test hard-codes the 8f thumb radius; the equal-range press test does not assert which thumb was grabbed; the brief does not map PC-21-3..8 to tests individually (Task 48 to confirm coverage)
- Task 34: ThePlaceholderFollowsTheActiveSource copies the Open helper body (brief-verbatim; a params overload would remove it); no Status assertion after Dispose
- Task 36: no boundary tests at exactly SecondStrokeTimeout; no HotkeyInput-level late OnKeyDown test (Value set, ValueChanged once)
- Task 37: InsideANonDismissibleDrawer_EscapeStopsAtTheDrawer does not assert Escape reached the inner probe; the window.IsVisualNode = true line in OpenDrawer has no why-comment
- Task 38: warnings sweep was run with the Controls/TextBox prefix, narrower than the brief's whole-project form (covered by the controller's standing whole-branch sweep); SwallowsEditChar still reads the live EDIT on the paste path (pre-existing)
- Task 39: the culture test hand-rolls the culture (brief-mandated; TestCulture helper cannot set a custom minus sign); report does not say which assertion each culture fault tripped
- Task 40: the report does not name the one skipped test or confirm it is pre-existing
- Task 41: TextBox.cs three-line // rationale sits between the /// summary and SwallowsEnterChar (brief-mandated placement); report quotes totals only, no raw command output
- Task 42: ModalDialogTests TallContentDialog(...).CardRectForTests call sites create a ModalDialog inline and never dispose it (outside the brief's local-variable scope); report quotes counts without raw output
- Task 43: report quotes counts without raw output and does not name the one skipped test
- Task 44: the guard test does not cover the per-item ReferenceEquals branch of SlotInputsMatch (an in-place items[i] replacement of equal count would not fail it); float != on available means a NaN width never hits the cache
- Task 45: report quotes counts without raw command output
- Task 46: SplitButton Text setter now coalesces null to "" (brief-mandated, no test pins the null case); report quotes counts without raw output; TimerTests.Every_FiresMultipleTimes is timing-flaky under full-suite load (pre-existing)
- Task 47: report gives counts without quoting failing lines; no direct test for an empty query or a surrogate character through the pre-scan (the shared comparison and the m == 0 early return cover them)
- Task 48: editor-redesign row 47 and closeout row 2 cite only dc8e2b63 for the ListBox fix, not Task 24's fix-round commit (the plan's subject lookup finds one commit per task); done rows replace the original per-control ruling notes with the generic fix text; row 116 "fixed in Task 7" has no hash (all brief-verbatim) — FIXED in the final-review fix wave (0dda87e9)

## Parked findings
- Task 3: wrapped-title demo hover check (dark and light) not run: no desktop control in any session — Ruling: owed to owner / closeout plan 4 live-check pass; tests pin Wrap, width, wrapped height and density; overlap and clipping need an eye — if wrong the chip overlap ships until plan 4, one more RichTooltip.cs commit
- Task 7: stops-track hairline visual check (dark and light) not run: capture window clamped near 1235 px, section below the fold, no desktop control in any session — Ruling: owed to owner / closeout plan 4 live-check pass (precedent Task 3 cv-3-1); no capture-tooling change in this plan (Part E/C scope) — if the outline antialiases badly it ships until plan 4, one more Slider.cs commit
- Task 10: Alt+F4 hand check on the demo with an open context menu not run: no desktop control in any session; the plan itself says the live path cannot be reached from a test — Ruling (controller, by analogy to the seat's cv-3-1 and cv-7-1 PARKs; not re-sent to the seat): owed to owner / closeout plan 4 live-check pass — if the live path still leaves a popup behind, XP-141 ships unfixed until plan 4
- Task 17: dark/light capture looked at for Filled/Outlined/Elevated/ElevatedOutline variants, Sizes Sm and Md rows and the tab strip (aligned, unclipped); NOT looked at: Sizes Lg row, "With icons", "Vertical Filled variant", "Vertical Outlined variant" and later sections (below the capture clamp; no desktop control) — Ruling (controller, by analogy to the seat's cv-3-1 and cv-7-1 PARKs; not re-sent): owed to owner / closeout plan 4 live-check pass — a vertical paint misalignment would ship until plan 4; the vertical paint path is pinned by unit tests

## From the final whole-branch review
- Final review (may stand): UniformGridLayout.AlignInCell re-measures the child during arrange with the cell size as the offer; a child that caches its desired size from the parent measure pass would see a different offer.
- Final review, fixed in the final-review fix wave and no longer open: a throwing overlay aborting WM_DESTROY (ff90f554); Collapsible.HeaderSummaryContent restoring flags on a disposed control (052aae60, which now detaches the old control instead of disposing it).

## Discovered during the run
- Task 6: disabled chips still Focusable in non-single selection (pre-existing) 
- Task 7: capture.sh cannot reach below-the-fold sections 
- Task 9: Tooltip.Close bypass noted 
- Task 46: TimerTests flake under load 
- Task 48: rg is only a shell function in Git Bash and needed export -f for the script
- Final review: Automation.TimerTests.Every_FiresMultipleTimes is wall-clock flaky under full-suite load (seen once in Task 46's full run; passes alone and in the final full run).

## Owed to the owner (no session had desktop control)
- Task 3: Win32UI Demo, "Rich tooltip" section, hover the fourth (Bandage) button >0.5 s in dark and light: title wraps inside 264 px, J chip beside it overlaps nothing, no clipped glyph, other three tooltips unchanged. Fold into closeout plan 4's live-check pass.
- Task 7: Win32UI Demo, Slider page, last section "Track stops and origin notch", dark then light: the Temperature, Tint and Tone ramp tracks each show one crisp continuous 1 px outline with rounded ends and no gap to the gradient; in light mode the outline bounds the white end of Tone and the pale E5E5E5 middle of Temperature/Tint; "Plain track with the notch" has no outline; notches and thumbs draw over it. Fold into closeout plan 4's live-check pass.
- Task 25 (when reached): same below-the-fold situation for the Textarea "Padding" section; park its capture check the same way.
- For plan 3 or 5: capture.sh cannot reach sections below the clamped window height (~1235 px); smallest fix is DRUI_CAPTURE_SCROLL=bottom in CaptureHarness.RunCell.
- Task 10: Win32UI Demo, open a context menu, press Alt+F4: the menu vanishes with the window and `pwsh -NoProfile -File tools/orphans.ps1` lists no leftover darkraise process (XP-141). Fold into closeout plan 4's live-check pass.
- Task 17: Win32UI Demo, SegmentedControl page, dark and light: the Sizes Lg row, "With icons", "Vertical Filled variant", "Vertical Outlined variant" (and anything below) are aligned like the visible rows: outer border, track fill, selected fill and separators together, nothing shifted or clipped at the left or top. Fold into closeout plan 4's live-check pass.
- Task 25: Win32UI Demo, Textarea page, new "Padding" section (above "Submit (Ctrl+Enter)"), dark then light: the padded Textarea paints, wraps and sizes its native EDIT inside the padding; a click and a drag-select land on the character under the pointer; the grip resizes from the painted grip. Drive the demo (tools/app.sh demo start|stop). Fold into closeout plan 4's live-check pass.
- Task 21: Win32UI Demo, CodeDisplay page, dark and light: in the "ShowBorder = false (full-bleed)" block the code line shows in full (no clipped glyph at the bottom or trailing edge) now that a borderless CodeDisplay measures 2 px smaller per axis, and the bordered C# block looks as before (that one was captured and is fine). Fold into closeout plan 4's live-check pass.
