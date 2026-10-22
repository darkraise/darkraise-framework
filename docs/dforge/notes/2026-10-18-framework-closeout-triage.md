# Framework closeout: per-item triage

Triage of every deferred or open framework item, read against the code at master 9d96bd35 on 2026-10-18 by four read-only passes (nothing was built or run during triage). The spec `docs/superpowers/specs/2026-10-18-framework-closeout-design.md` rules on these items; where the spec's section 3 corrects a disposition below (duplicates, promotions), the spec wins. Register: `docs/superpowers/registers/2026-10-18-framework-closeout.md`.

Dispositions: defect (wrong behaviour a user or host can hit, latent ones marked), test-gap, tidy (no behaviour change), close (no action, reason given), own-spec, owner (a live look or a product call), out-of-scope (another repository). Sizes: S under about 30 lines with its test, M, L.

ID prefixes: ER-T (editor-redesign follow-ups note, deferred minors, by task), ER-FR (its final-review deferrals), ER-P and ER-D (its Parked and Discovered sections), PC (proposed-controls register), ERR (editor-redesign register), ECO (editor-consumer-options register), IP (imaging-programme register), IS4 (imaging-step4 register), XP (cross-platform register; XP-n-m/p/d are sweep-row minor, parked, discovered sub-items).


---

## Editor redesign follow-ups triage: deferred minors, Tasks 1 to 50

Source: docs/superpowers/notes/2026-10-15-editor-redesign-followups.md, section "Deferred minors (per task review)". Checked against master on 2026-10-18. Bullets for Tasks 46 to 48 have no semicolons and were split at commas.

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| ER-T01-1 | No test pins the new NumberInput Min/Max/Format Invalidate() calls | holds | test-gap | tests | S | `NumberInput.Min`/`Max`/`Format` setters call `Invalidate()`; nothing in `ScrubFieldTests` or `NumberInput*Tests` observes the repaint |
| ER-T01-2 | OnDisabled does not end editing | holds | defect | win32ui | S | `ScrubField.OnDisabled` only cancels a scrub; NumberInput has no `OnEnabledChanged` mirroring, so disabling a field mid-edit leaves `InputBox` visible, focused and still accepting typing and commits |
| ER-T01-3 | Horizontal wheel steps the value | holds | defect | win32ui | S | `ScrubField` `IScrollable.HandleScroll` ignores `horizontal` (so does `NumberInput.HandleScroll`): a tilt-wheel or touchpad sideways scroll over a focused field changes the value |
| ER-T01-4 | Alt during a scrub may open the menu bar | cannot-tell | owner | win32ui | S | `ScrubField.OnMouseMove` reads Alt through `InputState`; whether the Alt release reaches the window as a menu activation needs a live check |
| ER-T01-5 | Scrub progress past a bound is discarded | holds | close | win32ui | - | `ScrubField.MoveScrub` re-anchors on the clamped `Value`; this is the plan's recorded incremental design, and reversing direction responds at once |
| ER-T02-1 | ColorPickerTests radius assertion no longer sees gradient layers | holds | test-gap | tests | S | `ColorPickerTests.ColorSpectrum_Paint_ClipsOnceAndFillsFlat` checks `ctx.Rects` only; `ColorSpectrum`'s two `FillRoundedRectGradient` calls land in `RecordingDrawingContext.Gradients`, unchecked |
| ER-T02-2 | TrackStops edited in place is ignored | holds | tidy | win32ui | S | `Slider.TrackStops` copies into `_trackStopArray` on set; the doc does not say the list is copied when set |
| ER-T02-3 | No vertical-notch Y test | holds | test-gap | tests | S | `SliderTrackStopsTests.AVerticalNotchIsTenWideAndOnePixelTall` asserts W, H and X only |
| ER-T03-1 | Replaced HeaderSummaryContent keeps hidden/non-hit flags | partly | defect | win32ui | S | `Collapsible.HeaderSummaryContent` setter now restores `IsHitTestTransparent` but leaves `IsHitTestVisible = false` and `Visible` on the old control, so a host that reuses it elsewhere gets an unclickable or invisible control |
| ER-T03-2 | No runtime setter test for HeaderStyle/HeaderSummary | holds | test-gap | tests | S | `CollapsibleSummaryTests` sets both only in object initializers |
| ER-T03-3 | HairSpace reported as an escape, source holds the literal | holds | close | win32ui | - | `Collapsible.HairSpace` is the literal U+200A; a report wording note, harmless |
| ER-T04-1 | Doc says "one line of description" but the label wraps | holds | tidy | win32ui | S | `RichTooltip` class summary vs the description `Label { Wrap = true }` in `BuildContent` |
| ER-T04-2 | No test that wrapping grows the height at 264 wide | holds | test-gap | tests | S | `RichTooltipTests.TheLayoutIsTitleWithShortcutChip_ThenDescription_ThenIllustration` asserts `description.Wrap` only |
| ER-T04-3 | Long title is clipped | holds | defect | win32ui | S | `RichTooltip.BuildContent` title `Label` has neither Wrap nor trim; a host title wider than the content width is cut off (editor titles are short, so low impact) |
| ER-T04-4 | Insets read at attach time | holds | defect | win32ui | S | `RichTooltip.Attach` captures `SpacingSm` insets and the content width once; `ThemeManager.SetDensity` at runtime leaves them stale |
| ER-T04-5 | Path comment atop the test file | holds | tidy | tests | S | `RichTooltipTests.cs` first line `// tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs` |
| ER-T05-1 | Light tone ramp white end and E5E5E5 stop nearly invisible | holds | owner | win32ui | S | `Slider.PaintTrackAndThumbHorizontal` gradient branch draws no outline; `DevelopPanelView.ToneTrack`; a visual judgment |
| ER-T05-2 | Code popovers show less than the section builds | holds | close | docs | - | plan-mandated demo code text |
| ER-T05-3 | Sm 22 vs Md 26 read similar | holds | owner | win32ui | S | `ScrubField.SmHeight`/`MdHeight`; product preference |
| ER-T06-1 | Px alias summaries not written | partly | tidy | editor | S | `ToolRailView.SlotSizePx`/`RailWidthPx`: the old comment is gone but the XML summaries Step 5 specified were never added |
| ER-T06-2 | ColorPanelView Diameter=18 literal | holds | tidy | editor | S | `ColorPanelView` recent swatch `new ColorSwatchButton { ..., Diameter = 18 }`; not an `EditorMetrics` member and outside the scan's regex shapes |
| ER-T06-3 | Capture label in the brief matches no page | holds | close | docs | - | process note about the brief |
| ER-T07-1 | Circle centres/radii pinned only via bounding-box corners | holds | test-gap | tests | S | `Fakes/RecordingDrawingContext.PointPath.AddEllipse` records two corners; `EditorGlyphsTests` whole-pixel check does not pin centre and radius on the 1.5 grid individually |
| ER-T07-2 | ArcTo/AddArc/AddRoundedRect record no points | holds | close | tests | - | `EditorGlyphs` uses none of these segments (only `Circle` and polylines); matters only if a future glyph does |
| ER-T07-3 | Size-24 theory checks only X | holds | test-gap | tests | S | `EditorGlyphsTests.TheStrokeScalesWithTheSlot` asserts the X range only |
| ER-T07-4 | For exhaustiveness checked one way | holds | test-gap | tests | S | `EveryTier1AdjustmentHasItsOwnGlyph_AndOtherKindsHaveNone` checks the throw for `Posterize` only |
| ER-T07-5 | Stale summary sentence in RecordingDrawingContext | holds | tidy | tests | S | editor `RecordingDrawingContext` summary still says recording the HistogramPainter and badge members "is enough" |
| ER-T08-1 | Toggle and CustomIcon IconOnly branches lack a negative case | holds | test-gap | tests | S | `SquareIconButtonTests.TheRuleReportsANonSquareIconButton` uses `Button` with `Icon` only |
| ER-T08-2 | Unused Color alias in RulerControl.cs | holds | tidy | editor | S | `Canvas/RulerControl.cs` has `using Color = ...` and no use of `Color` |
| ER-T08-3 | Compare badge and guides never seen on a capture | holds | owner | editor | S | no capture page shows them; needs a live look |
| ER-T08-4 | Strip loop not RED-proven | holds | close | tests | - | process note; the tool loop in `EveryIconOnlyButtonInTheWorkspaceIsSquare` is meaningful by reading |
| ER-T08-5 | Popovers, flyouts, unselected-tab panels outside the square scan | holds | test-gap | tests | M | `SquareIconButtonTests` scans the workspace view tree and dialogs only |
| ER-T09-1 | Corner-mark test samples only M and V | holds | test-gap | tests | S | `ToolRailViewTests.OnlySlotsWithVariants_CarryACornerMark` |
| ER-T09-2 | _suppressClick leaks to the next keyboard press | holds | defect | editor | S | `ToolRailView.RailButton`: `OnFrameTick` sets `_suppressClick`, cleared only in `OnMouseDown`/`OnClick`; a long press released off the slot swallows the next Enter/Space activation of that slot |
| ER-T09-3 | Flyout ContentInsets read once | holds | defect | editor | S | `ToolRailView.Build`: `new Popover { ContentInsets = new Padding(ThemeManager.Current.SpacingXs) }` never refreshed; stale after `SetDensity` |
| ER-T09-4 | Hairlines not discernible in captures | holds | owner | editor | S | visual check |
| ER-T09-5 | Flyout, hover fill, long-press, right-click never seen live | holds | owner | editor | S | live check |
| ER-T09-6 | Report miscounts added tests | holds | close | docs | - | report note |
| ER-T09-7 | Possibly orphaned using Darkraise.Mvvm | fixed | close | editor | - | not orphaned: `ToolRailView` foot buttons use `Darkraise.Mvvm.RelayCommand` |
| ER-T10-1 | Assert.Empty(opened) in the picker:false test cannot fail | holds | test-gap | tests | S | `ToolRailViewTests.WithoutAPicker_TheChipsStillShow_AndSwapAndResetStillRun`: `picker: false` passes no callback, so `opened` can never fill |
| ER-T10-2 | Paint test pins outline colours but not positions | holds | test-gap | tests | S | `TheChips_PaintTheBackgroundThenTheForeground_AtChipSize` checks `Outlines[i].Color` only |
| ER-T10-3 | Foreground chip left-edge mutation uncaught | holds | test-gap | tests | S | `TheChipOverlap_GoesToTheForeground_AndTheEdgesArePinned` never clicks x = 0 or y = 0 |
| ER-T10-4 | Rail command tasks discarded | holds | close | editor | - | `ImageEditorWorkspace` builds `CommandDispatcher` with an onError that calls `host.ReportError`, so a faulting handler is reported despite `_ = InvokeAsync` |
| ER-T10-5 | Develop hairline not discernible | holds | owner | editor | S | visual check |
| ER-T10-6 | AChip test: Pane.IsOpen may be open by default | holds | test-gap | tests | S | `RailWorkspaceTests.AChip_OpensTheColorPanelOnItsWell` closes `ColorGroup` but never `Pane`, so `Assert.True(Pane.IsOpen)` can pass by default |
| ER-T10-7 | Live view-switch relayout unverified | holds | owner | editor | S | needs a live demo check |
| ER-T11-1 | StripScrubWidth 112 and TypeMetricFieldWidth 48 unpinned | holds | close | editor | - | private layout constants in `ToolOptionsBarView` with justification comments; pinning literal widths adds no protection |
| ER-T11-2 | Focus return, Escape restore, parse rule, segment glyph/tooltips untested | holds | test-gap | tests | M | `ToolOptionsBarView.AddScrub` wires `CanvasFocus.ReturnFrom` on ScrubCompleted/Submitted/Cancelled and the `Parse` rule; `ToolOptionsBarViewTests` covers none of them |
| ER-T11-3 | Pencil hardness assertion matches by default | holds | test-gap | tests | S | `ToolOptionsBarViewTests` expects 1.0 when `!SupportsHardness`, which equals `BrushTipPreview`'s default hardness |
| ER-T11-4 | Stale comments (BrushTipPreview, MeasureStripHeight, TypeMetricFieldWidth) | partly | tidy | editor | S | `BrushTipPreview` summary is now correct; `ToolOptionsBarView` still says "Every slider is wired" and "the brush sliders" and keeps the `TypeMetricFieldWidth` history note |
| ER-T12-1 | Same-value Modifiers write not covered | holds | test-gap | tests | S | `EditorStatusTests.HintAndModifiersRaiseOnEveryWrite_EvenWhenUnchanged` writes `Modifiers` once |
| ER-T12-2 | Report summarises rather than quotes output | holds | close | docs | - | report note |
| ER-T13-1 | Editor fake DrawRoundedRect no-op, chip stroke untested | partly | test-gap | tests | S | tests/Darkraise.Imaging.Editor.Testing/Fakes/RecordingDrawingContext.cs `DrawRoundedRect` now records `RoundedOutlines`, but tests/Darkraise.Imaging.Editor.Tests/StatusLineViewTests.cs still asserts only the chip's `Outline` property, never the stroke call from `StatusLineView` chip `Paint` |
| ER-T13-2 | Hint feed detached after tools.Dispose | holds | close | editor | S | ImageEditorWorkspace teardown: `tools.Dispose()` precedes `hintFeedAttachment.Dispose()`; nothing raises `HintInputsChanged` during teardown, harmless ordering |
| ER-T13-3 | Ctrl+Shift / Ctrl+Alt in Free Transform show the Shift/Alt sentence | holds | tidy | editor | S | Tools/ToolHints.cs `Transform`: Ctrl+Shift reads "scale in proportion", Ctrl+Alt "scale from the center", but Tools/TransformHandles.cs `MatrixFor` skews whenever Ctrl is held on an edge; hint copy omits the edge skew |
| ER-T13-4 | Held-key chips stale until next canvas event | partly | close | editor | S | Canvas/CanvasControl.cs `RefreshHeldModifiers` now runs on key down/up, got/lost focus and every pointer event (`_keyboardElsewhere`); only window deactivation is left, plan-designed polling |
| ER-T14-1 | Open Layers header cannot collapse from strip empty area; hand cursor over dead space | holds | owner | editor | S | PanelRegionView.cs `PanelTabStrip.MeasureOverride` claims the whole actions width, `Cursor = Hand`, `OnMouseDown` presses `TabAt(x)` = -1 and does nothing; hit-testing does not bubble to the header. Plan-mandated, a product call |
| ER-T14-2 | TabAt measures from 0, paint from contentArea.X | holds | tidy | editor | S | PanelRegionView.cs `PanelTabStrip.TabAt` starts at `left = 0f`, `OnPaintContent` at `contentArea.X`; agree only while the strip has no padding (it has none) |
| ER-T14-3 | TabAt and OnMouseDown untested | holds | test-gap | tests | S | tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs uses `StripForTest.Press(i)` only; no `TabAt` or mouse-down test |
| ER-T14-4 | Tab-caption hover not drivable from a capture | holds | owner | editor | S | `PanelTabStrip.OnMouseMove` hover ink never seen; needs a live look |
| ER-T15-1 | ToggleTab ignores restriction | holds | defect | editor | S | ImageEditorWorkspace `ToggleTab` never reads `PanelTabGroup.IsRestricted`: in Develop (restricted to History) Window ▸ Layers calls `tabs.Select(Layers)`, persisting `ActiveTab` via `OnLayersTabChanged` while the screen still shows History; same for Window ▸ History when History is saved invisible |
| ER-T15-2 | OnHistoryGroupOpenChanged dead while pair shares a group | holds | close | editor | S | PanelRegionView `Build`: `shareLayersGroup` is false when the LayersPanel feature is off, and then HistoryGroup is its own group, so the handler is live in that configuration |
| ER-T15-3 | Arrange against a feature-disabled column untested | holds | test-gap | tests | S | PanelRegionTests: every `PanelLayoutController.Arrange` call uses a full `Build()`; feature-filtered builds (`Build(EditorFeatures...)`) are never arranged |
| ER-T15-4 | OnLayersTabChanged detach on dispose untested | holds | test-gap | tests | S | ImageEditorWorkspace `panelLayoutAttachment` removes `ActiveTabChanged`; no test raises a tab change after workspace dispose |
| ER-T16-1 | Summary integration test misses layer-tree, history-snapshot, selection paths | holds | test-gap | tests | M | tests/Darkraise.Imaging.Editor.Tests/PanelSummariesTests.cs `EachGroupSaysWhatItHolds_AndFollowsTheChanges` drives only `ToolColors.Foreground` and `LayersTabs.Select`; `OnLayersChangedForSummary`, `lastHistorySnapshot` update and selection change unexercised |
| ER-T16-2 | Properties summary truncates at 280 px | holds | owner | editor | S | `PanelSummaries.Properties` text in `Collapsible.HeaderSummary`; visual/product call on the default column width |
| ER-T16-3 | Black foreground swatch has no outline on dark surface | holds | owner | editor | S | ImageEditorWorkspace `colorSwatch` is a plain `Panel` with only `BackgroundColor`, no border; hex label carries the value. Product preference |
| ER-T16-4 | Pure PanelSummaries tests never failed first | holds | close | tests | S | Process note (TDD order), no code action |
| ER-T16-5 | Dark-theme #000000 swatch without outline (second bullet) | holds | close | editor | S | Duplicate of ER-T16-3 |
| ER-T17-1 | RebuildButtons creates and discards a Tooltip per button | holds | close | editor | S | PanelIconStripView.cs `RebuildButtons` `_ = new Tooltip { Target = button }`; the tooltip is reachable only through the button's events and is collected with it |
| ER-T17-2 | Restrict raises no ColumnChanged | holds | defect | editor | S | PanelRegionView.cs `PanelTabGroup.Restrict` (public) only calls `Refresh`; the icon strip (`PanelIconStrip.Refresh` on `ColumnChanged`) stays stale unless the caller follows with `UpdatePaneVisibility`, as `PanelLayoutController.ApplyViewMode` does; a host calling `Restrict` directly gets a wrong strip |
| ER-T17-3 | Every UpdatePaneVisibility rebuilds all icon buttons | holds | tidy | editor | S | `UpdatePaneVisibility` -> `NotifyColumnChanged` -> `PanelIconStrip.Refresh` -> `RebuildButtons` with no entries-equal check |
| ER-T17-4 | Selecting the History icon changes persisted ActiveTab | holds | close | editor | S | PanelIconStripView `Toggle` calls `tabs.Select(panelId)`; brief-mandated |
| ER-T17-5 | ToggleTab still ignores restriction | holds | close | editor | S | Duplicate of defect ER-T15-1 (`IsRestricted` exists, unused by `ToggleTab`) |
| ER-T18-1 | TextBox.TabMovesFocus reads only WantsTabKey | holds | defect | win32ui | S | src/Darkraise.Win32UI/Controls/TextBox.cs `TabMovesFocus => !WantsTabKey` gates both Tab and Shift+Tab; a public TextBox subclass with `WantsTabKey` true and `WantsShiftTabKey` false never forwards Shift+Tab (latent: no such subclass today) |
| ER-T18-2 | AControlThatDoesNotKeepTab_DoesNotKeepShiftTab asserts only a default | holds | close | tests | S | tests/Darkraise.Win32UI.Tests/WantsShiftTabKeyTests.cs: the test pins exactly the default its name states; router behaviour is covered by the other tests in the file |
| ER-T19-1 | Workspace summary omits IconStrip among host-docked parts | holds | tidy | docs | S | ImageEditorWorkspace class `<summary>` lists Canvas, rulers, Rail, Options, Panels only (also omits CanvasHost, see ER-T25-4) |
| ER-T19-2 | No test for hiding panels in icon mode with a flyout open, or leaving icon mode with one open | holds | test-gap | tests | S | ImageEditorWorkspace `ApplyChrome` calls `IconStrip.Close()`; ImageEditorWorkspaceTests icon-mode tests never open a flyout (`OpenPanelId` unused) |
| ER-T19-3 | Canvas-only in Develop has no in-app exit | holds | defect | editor | S | Input/ShortcutTable.cs binds F (`CycleScreenMode`) in the Tool scope, quiet in Develop; rail/options strip hidden; nothing resets `ScreenMode` on Develop entry. Reachable not only by a host but by Image ▸ Develop (`EnterDevelop`) while in canvas-only: the person is left with no way back except committing via Image ▸ Edit in Editor |
| ER-T19-4 | ToggleTab ignores IsRestricted; Restrict raises no ColumnChanged (carried) | holds | close | editor | S | Duplicate of ER-T15-1 and ER-T17-2 |
| ER-T20-1 | Tab branch reads HeldModifiers, tool path Modifiers.Current | holds | tidy | editor | S | Canvas/CanvasControl.cs `HandleKeyDown`: Tab check uses `HeldModifiers`, chord built from `Modifiers.Current` (same value after `RefreshHeldModifiers`) |
| ER-T20-2 | Holding Tab auto-repeats and flickers the panels | holds | defect | editor | S | `CanvasControl.OnKeyDown(int)` -> `HandleKeyDown` has no repeat flag or latch, so each WM_KEYDOWN auto-repeat calls `TogglePanels` and flips `PanelsHidden`; a held Tab strobes the column (fix: latch until `HandleKeyUp`) |
| ER-T20-3 | TogglePanels task discarded | holds | close | editor | S | Input/CommandDispatcher.cs `InvokeAsync` catches every handler exception and reports via `onError`; the discarded task cannot fault |
| ER-T21-1 | Layout name case handling inconsistent; Rename("Mine","mine") refused | holds | defect | editor | S | SavedLayouts.cs `NameError` compares OrdinalIgnoreCase against all `Names` including the layout being renamed, while `IsBuiltIn`/`Exists`/`Get` are ordinal; a person cannot change the case of their own layout's name |
| ER-T21-2 | ActiveLayout naming no layout not normalised | holds | tidy | editor | S | SavedLayouts.cs `CaptureActive` returns early when `!Exists(name)`, `Active` returns the raw string; only a hand-edited or host-written settings record reaches it |
| ER-T21-3 | Test gaps: Retouch index 0 only, Develop arrangement, 40-char boundary, rename onto existing | holds | test-gap | tests | S | tests/Darkraise.Imaging.Editor.Tests/SavedLayoutsTests.cs: `TheBuiltInOrders_LeadWithTheHistogram` checks `Order[0]` only; only the 41-char refusal is tested; `AnOwnLayout_CanBeRenamedAndDeleted` renames to a free name |
| ER-T21-4 | EditorSettings serialises "Layouts":{} and "ActiveLayout":"Painting" | holds | close | editor | S | Observation on host settings JSON; harmless, no .dfp involvement |
| ER-T22-1 | Delete-back-to-Painting test checks only the active name | holds | test-gap | tests | S | tests/Darkraise.Imaging.Editor.Tests/LayoutCommandTests.cs `AnOwnLayout_IsSaved_Reapplied_AndDeletedBackToPainting` ends asserting `ActiveLayout` only, not that Painting's arrangement is on screen |
| ER-T22-2 | RED run showed CS1061 only | holds | close | tests | S | Process note |
| ER-T23-1 | Rename/Save/Manage failures discarded (_ = RenameAsync) | holds | tidy | editor | S | LayoutMenuView.cs `rename.Click += () => _ = RenameAsync(name)`, `SaveCurrentAsync`, `ManageAsync` all discarded; the prompt validates with `NameError`, so `LayoutLibrary.Rename` throws only on a race the modal prompt prevents |
| ER-T23-2 | No automated test of the Rename path | holds | test-gap | tests | M | tests/Darkraise.Imaging.Editor.Tests/LayoutMenuViewTests.cs calls `BuildManageList(workspace, owner: null)` and only finds the button; needs a prompt seam |
| ER-T23-3 | Rename could finish after the Manage dialog is gone | holds | close | editor | S | `TextPromptDialog.ShowAsync` is modal over the owner, so the Manage dialog cannot close meanwhile |
| ER-T23-4 | ChordFor indexes LayoutCommands by BuiltInNames position | holds | tidy | editor | S | LayoutMenuView.cs `ChordFor` `LayoutCommands[index]`; a fifth built-in would throw IndexOutOfRange (latent) |
| ER-T24-1 | Capsule plate theme refresh untested | holds | test-gap | tests | S | Canvas/CanvasHostView.cs `ZoomCapsule.OnThemeChanged`; tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasHostViewTests.cs `ThePlateIsTheThemesOverlaySurface_SeenThrough` checks only the initial plate |
| ER-T24-2 | Anchoring test derives expectation from capsule's own Measure | holds | test-gap | tests | S | CanvasHostViewTests `AFloatingPiece_IsAnchoredToTheEdgesItNames_AndStaysClickable` uses `capsule.Measure(...)` for the expected X/Y; an empty capsule passes |
| ER-T24-3 | No boundary case 99.95 -> "100%" | holds | test-gap | tests | S | CanvasHostViewTests `ThePercentage_HasOneDecimalBelowAHundred` InlineData lacks 99.95 |
| ER-T24-4 | Path-label comments copied into both files | holds | tidy | editor | S | First line `// src/Darkraise.Imaging.Editor/Canvas/CanvasHostView.cs` and `// tests/.../CanvasHostViewTests.cs` |
| ER-T24-5 | Constructor reads ThemeManager.Current, ApplyPlate reads Tokens | holds | tidy | editor | S | `ZoomCapsule` ctor `var tokens = ThemeManager.Current` vs `ApplyPlate` `Tokens.SurfaceOverlay` |
| ER-T25-1 | Ruler test never uses a non-zero canvas offset in the host | holds | test-gap | tests | S | ImageEditorWorkspaceTests `TheRulers_MeasureFromTheCanvasInsideItsHost` asserts origin X 0 only |
| ER-T25-2 | Zoom Out and Fit never clicked in workspace tests | holds | test-gap | tests | S | ImageEditorWorkspaceTests `TheCapsulesButtons_ZoomTheCanvas_AndItsPercentageFollows` clicks ZoomIn and ActualPixels only (CanvasHostViewTests clicks all four against fake actions) |
| ER-T25-3 | No test that capsule hides on last document close or stops after Dispose | holds | test-gap | tests | S | ImageEditorWorkspace `zoomCapsule.Visible = incoming is not null` and `zoomCapsuleAttachment`; tests cover only hidden-before-open and shown-after-open |
| ER-T25-4 | Workspace summary does not mention CanvasHost | holds | tidy | docs | S | ImageEditorWorkspace class `<summary>` (fold with ER-T19-1); `CanvasHost` property doc does say `CreateView` docks it |
| ER-T25-5 | RED run never observed | holds | close | tests | S | Process note |
| ER-T26-1 | metrics-exempt comment dropped from CheckerSquarePx literals | holds | tidy | editor | S | `Canvas/CanvasControl.cs` `CheckerSquarePx` switch arms 4/16/8 carry no `// metrics-exempt:` reason; the scan in `EditorMetricsUsageTests` does not match switch-arm shapes, so nothing fails, but the convention used elsewhere (`RulerControl.ThicknessPx`, `ToolRailView.SlotSizePx`) is not followed |
| ER-T26-2 | Unknown CheckerSize falls to Small (4 px); per-square FillRectangle cost on 4K unmeasured | holds | owner | editor | M | `LenientEnumConverter.Read` returns `default(TEnum)` = `CheckerSize.Small` (property default is Medium); `CanvasControl.PaintCheckerboard` issues one `FillRectangle` per alternate square (about 260k fills per paint at 4K, DPI 1, Small). Needs a measurement before deciding on a pattern brush or reordering the enum |
| ER-T26-3 | Pixel-grid edge line at right/bottom extends one device pixel into the surround | holds | defect | editor | S | `CanvasControl.PaintPixelGrid` loops `x <= right` / `y <= bottom` and paints the light line at `at + line`, so the last pair's light line falls one device pixel outside the picture above 800% zoom |
| ER-T26-4 | DocumentRect not snapped to device pixels | holds | owner | editor | S | `CanvasControl.DocumentRect` returns fractional DIP edges (no `SnapToDevice`), so the checkerboard edge can antialias against the frame's letterbox at fractional zoom or DPI; whether it is visible needs a live look |
| ER-T26-5 | ViewOptions setter does not invalidate (Task 27 must repaint on change) | fixed | close | editor | S | The setter is assigned once with a `Func`; `ImageEditorWorkspace` `OnEditorSettingsChanged` posts `canvas.Invalidate()` whenever `Settings.Current.View` changes reference |
| ER-T26-6 | No test for pan-in-flight alignment or DPI other than 1 | holds | test-gap | tests | M | `tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasBackdropTests.cs` has seven tests, none at a non-unit DPI or mid-pan |
| ER-T27-1 | No tests for Free Transform keeping the right button, the no-hook passthrough, or the HandleLostFocus disarm | holds | test-gap | tests | S | `CanvasControl.HandleMouseDown` gates on `SurroundMenu is not null && ActiveGesture is null`; `HandleLostFocus` clears `_surroundMenuArmed`; `CanvasSurroundMenuTests` covers none of the three |
| ER-T27-2 | Workspace test does not assert a ViewSettings write repaints the canvas | holds | test-gap | tests | S | `CanvasSurroundMenuTests.TheWorkspace_PaintsTheCanvasFromTheHostsViewSettings_AndGivesItTheMenu` asserts only `Assert.Same(...ViewOptions!())` and a non-null menu |
| ER-T27-3 | Surround Color, OK and Cancel strings not covered by EditorSurfaceConsistencyTests | holds | test-gap | tests | S | `Dialogs/EditorSurfaceConsistencyTests` walks `DialogFixtures.All`, strips and panels; no fixture opens `CanvasSurroundMenu.PickCustomAsync` (strings currently comply) |
| ER-T28-1 | ClippingMask.Compute uses int `width*4` and `y*stride` while the length check is long | holds | close | engine | S | `Imaging/Adjustments/ClippingMask.Compute`: once the long checks pass, every int product is bounded by a span length (at most int.MaxValue), so no reachable overflow; an overflowing `width*4` still ends in the long `bgra` check |
| ER-T28-2 | No tests for negative/zero size, buffer short by the last row, inverted limits | holds | test-gap | tests | S | `tests/Darkraise.Tests/Imaging/Adjustments/ClippingTests.cs` covers too few flag bytes and a narrow stride only |
| ER-T29-1 | "No allocation" doc comment on the timing test not asserted | holds | test-gap | tests | S | `FrameAnalysisTests.BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget` measures time only; a `GC.GetAllocatedBytesForCurrentThread` delta would pin it |
| ER-T29-2 | Every Analyze test uses ClippingLimits.Default | holds | test-gap | tests | S | Every `FrameAnalyzer.Analyze` call in `FrameAnalysisTests` passes `ClippingLimits.Default`; no editor test constructs `new ClippingLimits(` (the pump also passes Default) |
| ER-T29-3 | Analyze writes Width/Height/bins before ClippingMask.Compute validates | holds | close | editor | S | `Canvas/FrameAnalysis.cs` `FrameAnalyzer.Analyze`; on a throw, `ViewportFramePump.Analyse` rethrows and the half-written result is never delivered or recycled, so no reader sees it |
| ER-T29-4 | int `y*stride` and `width*height` carried from Task 28 | holds | close | editor | S | `FrameAnalyzer.Analyze`/`Bin`: the pump derives `width = stride/4` and `height = len/stride`, so both products are bounded by the span length |
| ER-T30-1 | Rented result lost on Analyse's exception path and the late-frame-after-Dispose branch | holds | tidy | editor | S | `ViewportFramePump.Analyse` catch disposes the payload but does not `Recycle(result)`; the `_disposed` branch of `OnFrameAvailable` drops `analysis`. Garbage-collected only, so no behaviour impact |
| ER-T30-2 | ConcurrentMeasuredEmits test does not assert no result is delivered twice at once | holds | test-gap | tests | S | `FrameAnalysisDeliveryTests.ConcurrentMeasuredEmits_StillDisposeEveryPayloadExactlyOnce` asserts payload dispose counts only, and its apply callback never recycles, so pooling is not exercised |
| ER-T31-1 | Uniform fills only: cross-tile box averaging and half-alpha edge unpinned | holds | test-gap | tests | M | `tests/Darkraise.Tests/Imaging/Documents/CompositeThumbnailTests.cs` uses `BackgroundFill` documents only |
| ER-T31-2 | ACancelledRender_Throws passes an already-cancelled token | holds | test-gap | tests | S | `CompositeThumbnailTests.ACancelledRender_Throws` cancels before the call, so `Task.Run(..., ct)` throws and the in-loop `ct.ThrowIfCancellationRequested()` in `CompositeThumbnail.Render` is untested |
| ER-T31-3 | 16-bit path truncates with >> 8 | holds | close | engine | S | `CompositeThumbnail.Render` `row16[o] >> 8`: at most one 8-bit level of error in a Navigator thumbnail, not visible |
| ER-T32-1 | New IDocumentSurface member flush against Inpaint with no blank line | holds | tidy | editor | S | `Ports/IDocumentSurface.cs` `RenderCompositeThumbnailAsync` default body is followed directly by `IInpaintPort Inpaint { get; }` |
| ER-T32-2 | No test for a forwarded cancelled token or maxSize above the document size | holds | test-gap | tests | S | `Ports/CompositeThumbnailPortTests.cs` has two tests (64 px render and the null fake); `EngineAdapters` `RenderCompositeThumbnailAsync` forwarding of `ct` is unpinned |
| ER-T33-1 | Colour tests compare fills to the painter's own OverlapColor (tautological) | partly | test-gap | tests | S | `HistogramPainterTests` band tests assert `HistogramPainter.OverlapColor(...)`; `Rgb_ThePairColoursAreTheScreenOfTheirChannels` pins the pair maths but no test pins literal hues |
| ER-T33-2 | No light-theme test | holds | test-gap | tests | S | `HistogramPainter.OverlapColor` `LightHues` and light alphas (180/100) are never exercised; `HistogramPainterTests` never switches `ThemeManager.Theme` |
| ER-T33-3 | Luma line stroke colour, 1.5 width, preview alpha and fills-then-path order unasserted | holds | test-gap | tests | S | `HistogramPainterTests.Rgb_DrawsTheLumaAsOneLineOverTheAreas` checks `Filled`, point count and two Ys only |
| ER-T33-4 | Zero-size rect test asserts Fills but not Paths | holds | test-gap | tests | S | `HistogramPainterTests.Rgb_AZeroSizeRectPaintsNothing` (code returns before `LumaLine`, so correct today) |
| ER-T33-5 | Bins narrower than 1 px compound alpha below 256 px | fixed | close | editor | S | `HistogramPanelView` `PaintBins` and `DevelopHistogramView` fold bins with `HistogramPainter.MergeBins` when the plot is narrower than 256 px |
| ER-T34-1 | Missing edge tests: pointer over surround, picture smaller than viewport, non-zero host offset, HoverChanged detached | partly | test-gap | tests | S | `Canvas/CanvasHoverTests.cs` has `WithoutADocument_ThereIsNoHoverPoint` and `DetachingTheDocument_ClearsTheHoverPoint` (detached case covered); surround, small picture and host offset remain untested |
| ER-T34-2 | Report quotes counts but no raw output or warnings check | holds | close | docs | S | Process note about a past report; nothing in code to act on |
| ER-T35-1 | Superseded Navigator renders not cancelled; one can land after the tab leaves | holds | close | editor | S | `HistogramPanelView.ThrottledNavigatorAsync` serialises renders and `RefreshNavigatorAsync` discards a different surface; a late landing only sets a hidden thumbnail (harmless) |
| ER-T35-2 | Plot copies 4x256 bins on every analysis update even when not requested | holds | tidy | editor | S | `HistogramPanelView.OnAnalysisUpdated` calls `_plot.CopyFrom` (and `Invalidate`) unconditionally, including when another requester (Develop, clipping) drives the analysis |
| ER-T35-3 | Previous document's histogram stays until the next frame | fixed | close | editor | S | A document switch repoints `CanvasControl.Workspace`, whose `Release` calls `ClearAnalysis`, raising `AnalysisUpdated` with null, so `HistogramPlot.CopyFrom(null)` clears `HasData` |
| ER-T35-4 | Redundant Invalidate calls (OnViewChanged while hidden, PanTo) | holds | tidy | editor | S | `HistogramPanelView.OnViewChanged` invalidates the Navigator regardless of `NavigatorWanted`; `NavigatorView.PanTo` invalidates after `CenterOn`, which already raises `ViewChanged` |
| ER-T35-5 | ARenderOvertakenByADocumentSwitch cannot detect removal of the ReferenceEquals discard | holds | test-gap | tests | S | `HistogramPanelViewTests.ARenderOvertakenByADocumentSwitch_IsDiscardedAndTheNewDocumentRenders`: B's fake returns null, and the throttle loop re-renders B after A lands, so the final `Thumbnail` is null with or without the check |
| ER-T35-6 | DisposingMidDrag_ReleasesTheCapture cannot go red | holds | close | tests | S | `HistogramPanelViewTests.DisposingMidDrag_ReleasesTheCapture`; the real-router case needs an HWND, which tests may not create. The ruling to keep it as a contract pin stands |
| ER-T35-7 | ASurfaceWithNoEngineBehindIt_AnswersNull calls the fake's method, not the interface default | holds | test-gap | tests | S | `FakeDocumentSurface.RenderCompositeThumbnailAsync` implements the member, so the `IDocumentSurface` default body is untested; a minimal surface type in the test would reach it |
| ER-T35-8 | FakeDocumentSurface's new members lack XML docs | holds | tidy | tests | S | `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentSurface.cs` `CompositeRender`, `CompositeRenderCount` and `RenderCompositeThumbnailAsync` have no summaries, unlike neighbouring members |
| ER-T36-1 | Stale comments in PanelRegionView.Build ("Develop first", "five open groups") | holds | tidy | editor | S | `PanelRegionView.Build`: the "Develop first" comment now sits below the Histogram group line; the Adjustments comment still says five open groups (six now start open) |
| ER-T36-2 | Order doc comment runs ~165 chars | holds | tidy | editor | S | `PanelLayoutController.Order` summary is a single 168-character line (brief-verbatim) |
| ER-T36-3 | No Resolve test for a feature-filtered default order without LayersPanel | holds | test-gap | tests | S | `PanelLayoutController.Resolve`; `PanelRegionTests` order tests use `EveryPanel` (filtered-order tests cover view mode, not `Resolve`'s lead-prepend rule) |
| ER-T37-1 | README does not list TogglePanelHistogram among LayersPanel commands | fixed | close | docs | S | `src/Darkraise.Imaging.Editor/README.md` LayersPanel row now lists `TogglePanelHistogram` |
| ER-T37-2 | Report summarises test runs without raw output | holds | close | docs | S | Process note about a past report |
| ER-T38-1 | panelLayoutAttachment disposed in _teardown but never pushed on the constructor undo stack | holds | tidy | editor | S | `ImageEditorWorkspace` constructor creates `panelLayoutAttachment` with no `undo.Push`, unlike its neighbours; if the constructor throws later, the region's handlers stay attached to a dead workspace (no visible impact) |
| ER-T38-2 | IsPanelShowing ignores PaneSuppressed, so the canvas measures while the column is hidden | holds | defect | editor | M | `ImageEditorWorkspace` `IsPanelShowing` is `panels.Pane.IsOpen && group.IsOpen`; `ApplyChrome` sets `Panels.PaneSuppressed` without calling `SyncHistogramShowing`, so in canvas-only or icons mode the histogram analysis keeps running on every frame. The icons-mode flyout case needs care |
| ER-T38-3 | Misleading comment comparing the histogram attachment to the Adjustments one | holds | tidy | editor | S | `ImageEditorWorkspace` "Built once and following the active document itself, like the Adjustments panel": Adjustments reads the active document at call time and does not follow `ActiveChanged` |
| ER-T38-4 | PanelRegion 42/42 + 1 count unexplained | holds | close | docs | S | Report arithmetic note; nothing in code |
| ER-T39-1 | No test changes MaxSize mid-render and asserts the old-size delivery is dropped | holds | test-gap | editor | S | tests/Darkraise.Imaging.Editor.Tests/Panels/LayerThumbnailSizeTests.cs uses a synchronous SizeRecordingRenderer; LayerThumbnailQueueTests has gated renders but never touches MaxSize. Behaviour is sound: the setter re-requests every row and RenderAsync cancels the prior in-flight source for the same request |
| ER-T39-2 | ThumbnailMaxSize setter raises no change notification | holds | close | editor | S | LayersPanelViewModel.ThumbnailMaxSize sets the field without OnPropertyChanged; the only writers are ImageEditorWorkspace (document switch and OnLayerThumbnailSettingChanged), and nothing reads it reactively, so Tasks 42/43 shipped without needing it |
| ER-T39-3 | LayerThumbnailQueue.MaxSize accepts any value; only the view model validates | holds | tidy | editor | S | LayerThumbnailQueue.MaxSize setter and constructor take any int; LayersPanelViewModel.ThumbnailMaxSize has ThrowIfLessThan(value, 1). The queue is public but its only constructor caller is the view model, so a guard is defensive only |
| ER-T40-1 | RowBounds repeats the row-top and scrollbar-reserve arithmetic in DrawDropIndicator | holds | tidy | win32ui | S | src/Darkraise.Win32UI/Controls/TreeView.DragDrop.cs: RowBounds and DrawDropIndicator compute top/reserve identically; DrawDropIndicator could call RowBounds(_dropTarget) |
| ER-T40-2 | DraggedNodes hands out the internal List behind IReadOnlyList | holds | tidy | win32ui | S | TreeView.DragDrop.cs: protected IReadOnlyList<TreeNode> DraggedNodes => _dragNodes; a subclass can cast back to List and mutate (protected surface only) |
| ER-T40-3 | Test gaps: PendingDrop off any row, RowBounds with the scrollbar reserve, default Into outline through the hook | holds | test-gap | tests | S | tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs: four rows in a 300 px tree (no overflow), only a Before line asserted (ThePlainTree_StillDrawsItsLineBetweenRows), no pointer-below-last-row case |
| ER-T41-1 | Indicator line/ring/outline geometry and the focus-square and badge hit-zone guards unasserted | partly | test-gap | tests | S | LayersTreeViewDragTests.TheDropLine_PaintsOverTheLiftedRow asserts the line Y only; ring ellipse and Into outline rect unasserted; TheLiftedCopy_LeavesTheRealRowsHitZonesAlone checks only VisibilityRect, not the _paintingLifted guards for focus rects and RecordEffectBadgeRect |
| ER-T41-2 | No test asserts the new clip (editor recorder SetClipRoundedRect is a no-op) | holds | test-gap | tests | S | tests/Darkraise.Imaging.Editor.Testing/Fakes/RecordingDrawingContext.cs implements no SetClipRoundedRect recording (only SetClip/SetClipPath no-ops); LayersTreeView.PaintDropMark/PaintLifted clips unasserted |
| ER-T41-3 | PaintLifted draws before its try | holds | tidy | editor | S | src/Darkraise.Imaging.Editor/Panels/LayersTreeView.cs PaintLifted: SaveState, SetClipRoundedRect, DrawBoxShadow, FillRoundedRect precede the try whose finally restores state |
| ER-T41-4 | Lifted template call got full-row bounds while the real slot got inset bounds | fixed | close | editor | S | LayersTreeView.PaintLifted now hands the template RowContentBounds (Task 42); LayersTreeViewDragTests.TheLiftedCopy_LinesUpWithItsSlot pins equal text X |
| ER-T42-1 | RowContentBounds test has no overflow and no checkboxes, so reserve and checkbox terms are unverified | holds | test-gap | tests | S | TreeViewDragHooksTests.RowContentBounds_IsWhatTheItemTemplateIsHanded: 4-5 rows in 300 px, ShowCheckBoxes never set |
| ER-T42-2 | Other minors per Ruling 42-c | cannot-tell | close | docs | S | Ruling 42-c is not recorded anywhere on disk (ledger deleted at merge); nothing actionable to triage |
| ER-T43-1 | Settings Changed handler applies the size captured on the writer thread; concurrent writers could post out of order | holds | defect | editor | S | ImageEditorWorkspace.OnLayerThumbnailSettingChanged reads Current and writes appliedThumbnailSize unsynchronised on the writer thread, then posts a closure with the captured size; two settings writes from different threads could leave rows at the earlier size. Reading host.Settings.Current inside the posted closure converges |
| ER-T43-2 | Duplicated EditorHost/ImageEditorSession setup in two tests | holds | tidy | tests | S | LayerThumbnailSizeSettingTests: DisposingTheWorkspace_... and OnlyAChangedSize_IsPostedToTheUiThread repeat the same ~30-line host/session build |
| ER-T43-3 | Live Large/Small menu check not run | holds | owner | editor | S | Needs a live look at the running app; PickingASizeFromTheLayersMenu_WritesTheSetting covers the model path headlessly |
| ER-T44-1 | No test asserts the tile tooltips exist or carry the full kind name | holds | test-gap | tests | S | AdjustmentsPanelView builds Tooltip { Text = AdjustmentDefaults.NameFor(kind) }; tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs has no Tooltip reference |
| ER-T44-2 | Name and glyph assertions lack mutation evidence | holds | close | tests | S | Process/report note; EveryTileShowsItsKindsGlyphOverItsLabel asserts Name and Assert.Same glyph, which would fail on a wrong value |
| ER-T44-3 | Layout test arranges at the measured height, so UniformGridLayout stretch in a taller host is unpinned | holds | test-gap | tests | S | AdjustmentsPanelViewTests arranges the grid at desired.Height (Measure then Arrange with the same height) |
| ER-T44-4 | AdjustmentTileHeight placement splits the panel-size block | holds | tidy | editor | S | src/Darkraise.Imaging.Editor/EditorMetrics.cs: AdjustmentTileHeight and the preset/curve constants sit between PanelHeaderHeight and FieldHeight/DevelopRowHeight |
| ER-T45-1 | Gradient colours and selected-point ring unasserted | holds | test-gap | tests | S | CurveEditorControlAxisBarTests.AxisBars_PaintAlongTheLeftAndTheBottom asserts fill positions only; the selected ring colour/thickness in CurveEditorControl paint is unasserted (AnEndPointHeldAndSelected_PaintsWhollyInsideTheControl checks bounds only) |
| ER-T45-2 | SelectionChanged on removal/model swap, unbounded-width FillWidth fallback, six parked mutations | holds | test-gap | tests | S | CurveEditorControlTests.RemovingTheSelectedPoint_ClearsTheSelection and ANewModel_ClearsTheSelection assert SelectedPoint null, not the event; FillWidth with available.Width == int.MaxValue in MeasureOverride untested |
| ER-T46-1 | Single-Undo demo state | holds | close | docs | S | samples/Darkraise.Win32UIDemo/Demos/ImageEditorSurfacesDemo.cs undoes the Curves layer with one Undo; accepted by Ruling 46-b and works for the one layer it adds |
| ER-T46-2 | Input untyped | cannot-tell | close | tests | S | Referent unclear; PropertiesPanelView.CurveControlsForTest returns a typed ScrubField tuple; accepted by Ruling 46-b |
| ER-T46-3 | Settle uses six yields | holds | close | tests | S | PropertiesPanelCurvesTests.Settle loops Task.Yield six times; accepted by Ruling 46-b, tests are green |
| ER-T46-4 | About 215 lines of Curves-only code in PropertiesPanelView | holds | tidy | editor | M | src/Darkraise.Imaging.Editor/Panels/PropertiesPanelView.cs Attachment.BuildCurve, BuildCurveChannels, BuildPointFields, PointField, SyncPointFields, OnPointFieldChanged still inline (file is 1,094 lines) |
| ER-T46-5 | Clipped top-right end-point dot | fixed | close | editor | S | CurveEditorControlTests.AnEndPointHeldAndSelected_PaintsWhollyInsideTheControl theory pins the end points inside the control |
| ER-T46-6 | Histogram group open in panel-* captures | holds | close | docs | S | Capture setup per Task 47 instruction; no product behaviour |
| ER-T47-1 | No test covers the Dispose unsubscription of Layers.Changed | holds | test-gap | tests | S | PropertiesPanelView.Attachment.Dispose does layerFooter.Layers.Changed -= RefreshFooter; no test counts FakeLayerTreeSource subscribers (tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeLayerPorts.cs) |
| ER-T47-2 | Imported explicit identity curve defeats the Reset equality guard | holds | defect | editor | S | PropertiesPanelViewModel.ResetAsync uses Equals(_parameters, AdjustmentDefaults.For(kind)); defaults are CurvesParameters(null,null,null,null), so a PSD-imported explicit identity curve is not equal and Reset scrubs and releases a no-change history entry |
| ER-T47-3 | Delete enabled rule differs from Clip (no SelectedRow check) | holds | tidy | editor | S | PropertiesPanelView.Attachment.BuildFooter: Delete enabled = a.CanExecute(DeleteLayer), Clip also requires SelectedRow() is not null; both act on the Layers selection, which the panel shows |
| ER-T47-4 | Footer tooltip list never read until Task 88 | fixed | close | editor | S | Task 88 shipped; _footerTooltips holds EditorTooltips.Command/Rich tooltips for disposal and display |
| ER-T48-1 | No test pins the Layers.Changed detach on switch or teardown | holds | test-gap | tests | S | tests/Darkraise.Imaging.Editor.Tests/Panels/PropertiesFooterWiringTests.cs has no subscriber-count or post-teardown check |
| ER-T48-2 | Document-switch test uses one fixture twice so may not tell the documents apart | holds | close | tests | S | PropertiesFooterWiringTests.AfterADocumentSwitch_TheFooterActsOnTheIncomingDocument opens the same fixture twice, but asserts the second document's layer hid and the first's stayed visible, which discriminates |
| ER-T48-3 | LayerActions construction duplicated verbatim | holds | tidy | editor | S | ImageEditorWorkspace builds new LayerActions(id => _ = commands.InvokeAsync(id), commands.CanExecute, id => EditorFeatureMap.IsEnabled(id, features)) for LayersPanelView.Attach and PropertiesFooter |
| ER-T48-4 | tools/warnings.sh not run | holds | close | tooling | S | Process note; TreatWarningsAsErrors in the editor project fails the build on any new warning |
| ER-T49-1 | Stale comment calls ATransparentPixelStaysTransparentBlack the premultiplication proof | holds | tidy | tests | S | AdjustmentPresetsTests.ATransparentPixelStaysTransparentBlack summary still says "The premultiplication proof"; the half-transparent round-trip test is the real proof |
| ER-T49-2 | Early return in a theory for Black and White and Invert | holds | tidy | tests | S | AdjustmentPresetsTests.EveryKindsDefaultLeavesAnOpaquePictureAlone returns early, so those rows pass vacuously; filter the MemberData instead |
| ER-T49-3 | Rounding constants and a==255 shortcut unpinned | holds | test-gap | tests | S | AdjustmentPresetThumbnails premultiply (+127)/255 and un-premultiply (+a/2)/a and the a == 255 branch; AHalfTransparentPixelRoundTripsThroughAnIdentityAdjustment tolerates ±2 |
| ER-T49-4 | PresetsFor rebuilds the table per call | holds | close | editor | S | AdjustmentDefaults.PresetsFor builds per call, but AdjustmentsPanelView.ShowPresets and CommandSearchModel call it once per use; cost is trivial |
| ER-T50-1 | Enter/Space activation, Caption and Thumbnail setter Invalidate, Cursor Hand untested | holds | test-gap | tests | S | tests/Darkraise.Imaging.Editor.Tests/Controls/PresetThumbnailTileTests.cs has no Enter/Space, Cursor or invalidation assertion |
| ER-T50-2 | HoverRaisesEnterAndLeave exercises the base class only | holds | test-gap | tests | S | PresetThumbnailTileTests.HoverRaisesEnterAndLeave checks MouseEntered/Left events that Control raises; tile hover paint is pinned separately by TheOutlineIsSubtle_ThenHover_... |
| ER-T50-3 | No pressed-state paint | holds | close | editor | S | Brief specified none; PresetThumbnailTile.PaintTile has subtle/hover/focus outlines only, a design choice |
| ER-T50-4 | Zero-size HasContent bitmap would divide by zero in PaintTile | holds | defect | editor | S | PresetThumbnailTile.PaintTile divides area.Width / picture.Width; a ThumbnailBitmap with HasContent and Width or Height 0 (reachable only from a host's preset Thumbnail port) gives Infinity/NaN geometry to DrawImageData with a zero-size bitmap |

Counts: close 53, defect 18, owner 15, test-gap 66, tidy 40 (total 192).

## Defects worth attention

- ER-T01-2: Disabling a ScrubField while it is being edited leaves its text box visible, focused and still committing typed values.
- ER-T01-3: A horizontal wheel or touchpad scroll over a focused ScrubField (and NumberInput) steps the value as if it were a vertical notch.
- ER-T03-1: Replacing Collapsible.HeaderSummaryContent leaves the old control hidden and non-hit-testable, so a host that reuses it elsewhere sees nothing or cannot click it.
- ER-T04-3: A RichTooltip title wider than the 264 px popup is clipped with no wrap or ellipsis.
- ER-T04-4: RichTooltip insets and content width are captured at attach time and go stale after a runtime density change.
- ER-T09-2: After a long press on a rail slot released off the slot, the next Enter or Space activation of that slot is swallowed.
- ER-T09-3: The tool-rail flyout's padding is read once at build time and goes stale after a runtime density change.
- ER-T15-1: Window ▸ Layers in Develop (or Window ▸ History when History is saved invisible) selects and persists a tab that the restriction keeps off screen, so the menu command visibly does nothing but changes saved state.
- ER-T17-2: The public PanelTabGroup.Restrict raises no ColumnChanged, so a host calling it directly leaves the icon strip showing the wrong tab icons until some other column change.
- ER-T18-1: A TextBox subclass that keeps Tab but releases Shift+Tab never forwards Shift+Tab to the router because TabMovesFocus ignores WantsShiftTabKey (latent, no such subclass today).
- ER-T19-3: Entering Develop through Image ▸ Develop while in canvas-only mode leaves the person with F quiet and no rail or options strip, so there is no way back to Standard short of committing the develop.
- ER-T20-2: Holding Tab on the canvas auto-repeats TogglePanels and strobes the panel column, because the key-down path has no repeat flag or latch.
- ER-T21-1: Renaming one's own layout to a different letter case ("Mine" to "mine") is refused as a duplicate of itself.
- ER-T26-3: Above 800% zoom, the pixel grid's last light line is painted one device pixel outside the picture on the right and bottom edges (`PaintPixelGrid` loops to `right`/`bottom` inclusive and offsets the light line by one more pixel).
- ER-T38-2: The column histogram keeps requesting frame analysis in canvas-only and icon modes because `IsPanelShowing` ignores `PaneSuppressed` and `ApplyChrome` never re-syncs it, which wastes CPU on every presented frame.
- ER-T43-1: Concurrent settings writes from different threads can post thumbnail sizes out of order and leave layer rows at a stale size, because the handler captures the size on the writer thread.
- ER-T47-2: Reset on a Curves layer imported with an explicit identity curve is not recognised as already-default, so it records a history entry that changes nothing.
- ER-T50-4: A preset tile given a zero-size bitmap marked HasContent paints with NaN geometry and a zero-size image, which a host-supplied thumbnail port could trigger.

---

## Triage B: editor redesign follow-ups, Tasks 51-88 minors and the final-review bullets

Source: `docs/superpowers/notes/2026-10-15-editor-redesign-followups.md` (written 2026-10-16), checked against `master` at 9d96bd35 on 2026-10-18. Read-only: nothing was built, run or executed. The second "Task 58" bullet continues as ER-T58-4..6, and the second "Task 83" bullet as ER-T83-5.

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| ER-T51-1 | No test passes a null preset to the ThrowIfNull guard | holds | test-gap | tests | S | `AdjustmentCoordinator.CreateAsync(kind, preset, ct)` guards; `AdjustmentCoordinatorTests` has no null-preset case |
| ER-T51-2 | Default literal duplicates PresetsFor's default preset | holds | tidy | editor | S | `AdjustmentCoordinator.CreateAsync(kind, ct)` builds `new AdjustmentPreset("Default", For(kind))`; `AdjustmentDefaults.Default(kind)` is private and does the same |
| ER-T52-1 | Dispose test does not check the preset row leaves the host | holds | test-gap | tests | S | `AdjustmentsPanelViewTests.DisposingCancelsAPictureStillLoading` / `AfterDisposing_TheTilesNoLongerAskForPresets` never assert `_column` was removed (code does remove it in `Attachment.Dispose`) |
| ER-T52-2 | Long press released outside the tile swallows the next Enter/Space | holds | defect | editor | S | `AdjustmentTile.OnFrameTick` sets `_longPressed`; only `OnClick` clears it. A release off the tile fires no click (`InputRouter.HandleMouseUp` requires `hit == armed`), so the next keyboard `OnKeyDown`/`OnKeyUp` activation goes to `OnClick` and is eaten. A mouse press resets it, so only the keyboard is affected |
| ER-T52-3 | `Applying` overwritten by a second preset click | holds | close | editor | S | Test seam only (`PresetApplyForTest`); both applies still run and fault through `OnFault` |
| ER-T52-4 | No workspace-level test for the OnFault wiring | holds | test-gap | tests | M | `ImageEditorWorkspace` passes `OnFault: host.ReportError(...)`; no test in the workspace suites injects a coordinator fault |
| ER-T53-1 | WithoutDisabledSections test resets only Tone, Hsl, Effects | fixed | close | engine | S | Task 54's `ACompiledPlan_LeavesASwitchedOffSectionOut` (WB, Tone, Presence, ToneCurve, Hsl with a live companion), `ASwitchedOffNeighbourhoodSection_CompilesNoSpatialStage` (Detail) and `ASwitchedOffEffectsSection_CompilesNoVignette` now fail if any reset in `DevelopParameters.WithoutDisabledSections` is reverted, because `CompiledDevelopPlan.Compile` strips before compiling |
| ER-T53-2 | ParametersWrittenBeforeTheMemberExisted passes trivially while JsonIgnore | fixed | close | engine | S | `DevelopParameters.DisabledSections` is now on the wire (`JsonIgnore(WhenWritingDefault)` only), so the read-older-file test is meaningful |
| ER-T53-3 | IsIdentity short-circuits on switches before Task 54 compiles them | fixed | close | engine | S | `CompiledDevelopPlan.Compile` and `DevelopCompositeProvider.PlanFor` both call `WithoutDisabledSections` |
| ER-T53-4 | `(DevelopSections)127` hard-coded in tests | holds | tidy | tests | S | `DevelopParametersTests.AllSections`, and `0x7F` in `DevelopThumbnailRendererTests` |
| ER-T54-1 | Switch-back-on test does not exercise plan reuse between two compiled plans | holds | test-gap | tests | S | `DevelopCompositeProviderTests.SwitchingASectionBackOn_RendersItAgain` uses Tone alone, so both renders hit the passthrough or a single compile |
| ER-T54-2 | RenderedSections still lists Effects for the provider theory only | holds | close | tests | S | Observation; Effects is correctly in the provider theory and asserted separately by shape |
| ER-T55-1 | Stale "get-only" comment in KnownDevelopParameterMembers and test summary | holds | tidy | engine | S | `DfpDocumentSerializer.KnownDevelopParameterMembers` comment on "isIdentity" and the summary on `TheWireIsIdentity_DescribesTheStoredValues_NotTheSwitches` still say get-only; the member is `[JsonInclude] internal IsIdentityOnWire { get; init {} }` |
| ER-T55-2 | Empty init on IsIdentityOnWire ignores assignment | holds | close | engine | S | Required by the source generator, internal, and documented in place |
| ER-T55-3 | No test for an unknown flag name or out-of-range integer on read | holds | test-gap | tests | S | No test feeds `"disabledSections":"Future"` or `128`; per policy an unknown name drops the develop recipe with a warning (`DfpDocumentSerializer` catch of `JsonException`) |
| ER-T55-4 | Report did not say the full suite was rerun after the last revert | holds | close | docs | S | Process note |
| ER-T56-1 | Single-section switched-off thumbnail rows pass through the byte-copy shortcut | partly | close | tests | S | Still true of `DevelopThumbnailRendererTests.ASwitchedOffSection_DoesNotAppearInTheThumbnail`, but `DevelopThumbnailRenderer` compiles through `CompiledDevelopPlan.Compile`, whose strip is now pinned per section with a live companion (see ER-T53-1) |
| ER-T56-2 | Cancellation tested only before the call | holds | test-gap | tests | S | `ACancelledRequest_Throws_AndLeavesNothingBehind` cancels before `RenderAsync`; the per-row `ct.ThrowIfCancellationRequested` in `Develop` is unexercised |
| ER-T56-3 | Rotate90 asserts the axis swap but not direction; mirrors untested | holds | test-gap | tests | S | `AQuarterTurn_SwapsTheThumbnailAxes_AndRebuildsTheSource` is the only orientation test of `DevelopThumbnailRenderer.Orient` |
| ER-T56-4 | Source downsample runs while `_gate` is held | holds | close | engine | S | By design note; the only consumer loads thumbnails sequentially once per preset-list change (`DevelopPanelView.LoadThumbnailsAsync`) |
| ER-T57-1 | Reported cache mutation did not prove reuse | holds | close | docs | S | Report note; test sound by inspection |
| ER-T57-2 | Cancellation tested only before the call | holds | close | tests | S | Duplicate of ER-T56-2 (renderer-side mid-render cancel) |
| ER-T57-3 | Concurrent callers queue behind the first downsample | holds | close | editor | S | Consumers already issue thumbnails once per list change (`DevelopPanelView.RefreshPresets`), not per parameter change |
| ER-T57-4 | Brief's explanatory test comment dropped | holds | tidy | tests | S | Plan's "White, one stop down..." comment absent from `DocumentDevelopPortThumbnailTests` |
| ER-T58-1 | Parse, Step1, Width of ForSliderWithPlainValue lack revert-failing tests | holds | test-gap | tests | S | `ControlRow.ForSliderWithPlainValue`; no click-then-blur test on Radius in `DevelopPanelViewTests` |
| ER-T58-2 | ThePlainValueAndTheSliderMoveTogether was green in RED | holds | close | tests | S | Report observation; the coverage gap is ER-T58-1 |
| ER-T58-3 | ColourTracksStartGrey checks only end stops; tone track ends low contrast | holds | owner | editor | S | `DevelopPanelViewTests.ColourTracksStartGrey` asserts `stops[0]` and `stops[^1]` only; contrast of brief-fixed colours needs a live look |
| ER-T58-4 | No test for a focus-visible plain ScrubField | holds | test-gap | tests | S | `ScrubFieldTests` plain section has no `IsFocusVisible` case with `IsPlain = true` |
| ER-T58-5 | No test for a disabled plain ScrubField | holds | test-gap | tests | S | Same file, no `Enabled = false` plain case |
| ER-T58-6 | No test for a scrub crossing a slider bound in Develop | holds | test-gap | tests | S | `AValuePastTheEndOfASliderAlreadyAtItsBoundSnapsBack` sets `Value`, not a scrub drag |
| ER-T59-1 | No test that RestoreApplied/Reset raise DisabledSections | holds | test-gap | tests | S | `DevelopPanelViewModel.RaiseAll` includes `SectionsPropertyName`; no test asserts it |
| ER-T59-2 | readonly `_powerSwitches` after non-readonly `_aspectCombo` | holds | tidy | editor | S | `DevelopPanelView` field order |
| ER-T60-1 | Applied-to-session test cannot tell owner Session from port Current | holds | test-gap | tests | S | `DevelopPresetsViewModelTests.AThumbnailIsThePresetAppliedToTheSession_AtTheAskedSize` seeds both the same |
| ER-T60-2 | Expression-bodied ThumbnailAsync throws at the call | holds | close | editor | S | The only caller wraps the call in try (`DevelopPanelView.LoadThumbnailsAsync`), so a synchronous throw is caught |
| ER-T60-3 | Cancellation and no-picture tests pin only pass-through | holds | close | tests | S | Pass-through is all `ThumbnailAsync` does |
| ER-T61-1 | `catch (Exception)` in LoadThumbnailsAsync leaves no trace | holds | defect | editor | S | `DevelopPanelView.LoadThumbnailsAsync`: a renderer failure leaves blank tiles and the host's error reporter never hears of it |
| ER-T61-2 | DisposingThePanelMidLoad disposes re-entrantly in the port callback | holds | test-gap | tests | S | Test timing does not match a real mid-load dispose |
| ER-T61-3 | Right-click ShowAtControl path untested | holds | close | tests | S | Needs a popup HWND, which the test rules forbid |
| ER-T61-4 | Report test counts do not add up | holds | close | docs | S | Process note |
| ER-T62-1 | DevelopHistogramView.PaintBins repeats HistogramPanelView.PaintBins | holds | tidy | editor | S | Both `PaintBins` do the same MergeBins x4 plus `PaintRgb`; a `HistogramPainter` helper would remove the copy |
| ER-T62-2 | Assert.All W>=1 in the narrow-width test cannot fail | holds | tidy | tests | S | `DevelopHistogramViewTests.AHistogramNarrowerThan256_DrawsNoBinNarrowerThanAPixel`; the spacing loop carries it |
| ER-T62-3 | MergeBins test covers only 2:1 | holds | test-gap | tests | S | `HistogramPainterTests.MergeBins_SumsNeighbouringBinsIntoTheRequestedColumns` (256 to 128 only) |
| ER-T62-4 | Existing HistogramPanelView narrow test is vacuous | holds | test-gap | tests | S | `HistogramPanelViewTests.APlotNarrowerThan256_DrawsNoBinNarrowerThanAPixel` has no 0.99 px spacing assertion |
| ER-T63-1 | No test fails if `AnalysisUpdated -=` is dropped | holds | test-gap | tests | S | `DevelopSessionCoordinator.DetachPanel`; no test counts subscribers |
| ER-T63-2 | Column-open wiring test cannot fail on this diff | holds | close | tests | S | Plan-mandated; the withdrawal test covers the failure |
| ER-T63-3 | Info bit-depth assertion accepts 8 or 16 | holds | close | tests | S | Plan-mandated |
| ER-T63-4 | Info computed once in ShowPanel goes stale if oriented size changes | holds | close | editor | S | Unreachable: `DocumentDevelopPort.OrientedSize` is fixed when the port is built (`EngineAdapters`), and nothing in the editor changes orientation mid-session |
| ER-T63-5 | Develop histogram barely reads as sunken | holds | owner | editor | S | Live visual judgement (Task 91 / owner) |
| ER-T64-1 | Dispose and disable keep the cached pixel buffer (~33 MB at 4K) | holds | own-spec | editor | S | `CompareCapture.Stop`/`Dispose` never clear `_pixels`; the capture lives for the whole Develop session (`DevelopSessionCoordinator.ShowPanel`), so Single keeps the buffer. Dropping it changes the stale-frame-while-recapturing behaviour, so it needs a decision |
| ER-T64-2 | Last assertion of Settle_EndsACapture (HasFrame false) trivially true | holds | tidy | tests | S | `CompareCaptureTests.Settle_EndsACapture_AndCompletesOnceTheSessionIsOff` |
| ER-T64-3 | SettleDuringWaiting duplicates Settle_WithNothingInFlight | holds | tidy | tests | S | Both tests still present |
| ER-T64-4 | Non-cancel exception from the delay faults `_work` unobserved | holds | close | editor | S | `RunDebounceAsync` catches only OCE, but the production delay is `Task.Delay`, which only throws OCE |
| ER-T64-5 | Withhold assertion in ADisposedCapture_IgnoresEveryCall is weak | holds | test-gap | tests | S | `CompareCaptureTests.ADisposedCapture_IgnoresEveryCall` |
| ER-T65-1 | `Invalidate()` before `_pump ??=` in RespecViewport | holds | tidy | editor | S | `CanvasControl.RespecViewport`; not reachable today, moving the line costs nothing |
| ER-T65-2 | Test reads private `_pump` by reflection | holds | tidy | tests | S | `CanvasCompareCaptureTests` `GetField("_pump")` |
| ER-T65-3 | Mutation M10 survives: tests cannot create a RetainedBitmap | holds | test-gap | tests | M | Needs a retained-bitmap test seam |
| ER-T65-4 | Two added tests only characterise unchanged behaviour | holds | close | tests | S | Observation |
| ER-T66-1 | Tests drive ApplyFrame, `_model`, `_presets` by reflection | holds | tidy | tests | S | `DevelopCompareWiringTests` `GetMethod("ApplyFrame")`, `GetField("_model"/"_presets")` |
| ER-T66-2 | Workspace setter re-arms the old capture if the host repoints first | holds | tidy | editor | S | `CanvasControl.Workspace` setter calls `RespecViewport`, which calls `_compareCapture?.Invalidate()`; shipped order is coordinator first, and the detach cancels the debounce. Document the ordering or clear the capture in the setter |
| ER-T66-3 | Initial hold seed in ShowPanel untested | holds | test-gap | tests | S | `capture.Hold(port.CompareMode == Before)` in `DevelopSessionCoordinator.ShowPanel` |
| ER-T66-4 | One hold flag serves the person's Before and a running bake | holds | close | editor | S | Checked interleavings: compare is forced Off into a bake, and a backslash during a bake posts Before into a Committing session, which throws before `SetComparing(false)` can release the hold |
| ER-T66-5 | Last check of SwitchingTheActiveDocument needs a comment | holds | tidy | tests | S | Comment only |
| ER-T67-1 | Broad ObjectDisposedException catch; `_specViewport` set before the engine call | holds | tidy | editor | S | `CanvasControl.OnCompareLayoutChanged` catch; `RespecViewport` assigns `_specViewport` first, so a throw is never retried. No other ODE source known |
| ER-T67-2 | Capture setter releases the GPU bitmap where resetting the revision would do | holds | tidy | editor | S | `CanvasControl.CompareCapture` setter calls `ReleaseBeforeBitmap()` |
| ER-T67-3 | Gutter covers the after pane's first column (even width); odd-width gutter press lands 1 px past | holds | defect | editor | S | `CompareLayout.SideBySide`: even width gives `ViewportOffset == Divider`, and `ComparePainter.PaintChrome` paints `Max(afterLeft - divider, 1f)` over the after picture; odd width puts the gutter column in the left pane, so `ToViewportX` maps it to x == pane width, one past the viewport |
| ER-T67-4 | Divider hover can stay latched after Split goes to Single | holds | defect | editor | S | `_dividerHover` is cleared only by a move or `HandleMouseLeave`; a layout change with the pointer still on the canvas leaves `RefreshCursor` showing SizeWE until the next move. Cosmetic |
| ER-T67-5 | `if (!drawFrame) return` under an unrelated comment | partly | tidy | editor | S | `CanvasControl.PaintViewportContent` now has one line about side by side, appended to the device-loss comment block |
| ER-T67-6 | Canvas tests only at DPI scale 1 | partly | test-gap | tests | M | `CompareLayoutTests.TheSplitDivider_IsDrawnAtTheLayoutsDivider_InsideTheArea_AtAnyDpi` covers the painter; `ToViewportX`/`Dip` paths are DPI 1 only |
| ER-T67-7 | CanvasControl gained ~280 lines of compare state | holds | tidy | editor | M | `CanvasControl.cs` is 2,394 lines; a `CanvasControl.Compare.cs` partial would split it |
| ER-T68-1 | Fact never drives Split from the control | holds | test-gap | tests | S | `ToolOptionsBarViewTests.TheCompareSegments_ShowInDevelopOnly_AndFollowTheDocument` sets index 2 only |
| ER-T68-2 | Compare segments' accessible names and tooltips untested | holds | test-gap | tests | S | No assertion on the segment names or tips |
| ER-T68-3 | Strip writes back on a document-driven update | holds | close | editor | S | Harmless: `Set(ref)` no-ops |
| ER-T69-1 | Per-document test uses one document | holds | test-gap | tests | S | `ClippingOverlayCommandTests.TheOverlayFlag_IsPerDocument_OffByDefault_AndNotifies` |
| ER-T69-2 | Registrar comment true only after Task 72 | fixed | close | editor | S | `DevelopSessionCoordinator.SyncClippingDisplay` now carries the flag, so `BindToggleClipping`'s comment is accurate |
| ER-T69-3 | No test that O stays live while a commit bakes | holds | test-gap | tests | S | `BindToggleClipping` predicate omits `IsCommitting`; untested |
| ER-T70-1 | ClippingDisplay setter does not invalidate | holds | close | editor | S | Deliberate: the coordinator repaints after setting it (`SyncClippingDisplay`), and `DetachPanel` sets Off without a repaint on purpose |
| ER-T70-2 | No test drives the clipping paint path | holds | test-gap | tests | M | `ClippingDisplayTests` stands in for the paint with `ClipSourceForTest`; needs a RetainedBitmap seam |
| ER-T71-1 | No test for a right-button press or a disabled slider raising no map | holds | test-gap | tests | S | Low value; the slider's own gates apply |
| ER-T71-2 | Slider with both Sharpening preview and the map untested | holds | close | tests | S | No such slider exists |
| ER-T72-1 | No paint test with OverlayOn = true for the two SelectionFill plates | holds | test-gap | tests | S | `DevelopHistogramView` plates (`tokens.SelectionFill`); no test reads them |
| ER-T72-2 | Report described the capture as an empty canvas | holds | close | docs | S | Report note |
| ER-T73-1 | ReadoutPlate metrics are literals, not EditorMetrics | holds | tidy | editor | S | `ReadoutPlate.FontSize/LineHeight/PadX/PadY/ColumnGap/CursorGap/Radius` in `Tools/CanvasReadout.cs` |
| ER-T73-2 | Paint test checks text, not plate fill, rect or position | holds | test-gap | tests | S | `PaintingDrawsEveryLabelAndEveryValue` |
| ER-T73-3 | `Fixed` does not guard NaN or infinity | holds | close | editor | S | No reachable source: `FreeTransformController.PercentOf` guards a zero source; other values are finite lengths and angles |
| ER-T74-1 | SideBySide readout drag in the left pane paints the plate in the right pane | holds | close | editor | S | Unreachable today: side by side exists only in Develop, where the drivers (Hand, Zoom, `DevelopCropController`) have no `Readout` |
| ER-T74-2 | No test for the hadReadout clause in HandleMouseLeave | holds | test-gap | tests | S | `CanvasControl.HandleMouseLeave` |
| ER-T74-3 | HandleMouseUp does not refresh `_pointer` | holds | close | editor | S | Release point equals the last move point; readouts end with the drag |
| ER-T74-4 | Report gives counts without literal output | holds | close | docs | S | Process note |
| ER-T75-1 | Scale press shows 100.0% before movement; flip shows negative % | holds | test-gap | tests | S | `FreeTransformController.Readout`; `ToolReadoutTests` has neither case |
| ER-T75-2 | Diagonal Shift line rounding checked for one value | holds | test-gap | tests | S | `ALineDragReadsTheExtentOfTheLineTheEngineDraws` only |
| ER-T76-1 | No test for the stuck-flag sequence | partly | test-gap | tests | S | `BrushRightGestureTests.ANewPressEndsAGestureWhoseReleaseWasLost` (def46490) covers a lost release; the full double-click, left, right sequence is still untested |
| ER-T76-2 | Hover and outline stay at the pre-press position during the heads-up | holds | close | editor | S | Brief-mandated; owner live check carried to Task 89/91 |
| ER-T77-1 | Picker stays bound to the previous tool's options after a tool change | holds | defect | editor | S | `ImageEditorWorkspace.OnActiveToolChanged` does not close `brushPicker`; if a tool chord reaches the window while the popover is open, the picker keeps editing the old tool's `BrushOptionsViewModel`. Whether the popover passes keys to the window was not verified |
| ER-T77-2 | Last picker's subscription survives a light dismiss | holds | close | editor | S | Bounded to one picker; released on the next open or Dispose |
| ER-T77-3 | Workspace picker release on Dispose untested | holds | test-gap | tests | S | `ReleaseBrushPicker` in `ImageEditorWorkspace` |
| ER-T77-4 | BrushTipSwatch 3f inset and alpha 70 literals | holds | tidy | editor | S | `BrushPickerView` swatch paint uses `- 3f` and `WithAlpha(70)` beside the named `HaloAlpha = 70` |
| ER-T78-1 | Cancel-only-press test asserts flags, not HitTestEngine | holds | close | tests | S | `HitTestEngine` is internal to Win32UI |
| ER-T78-2 | 96-alpha logic duplicated; CancelButtonFor/LineWidth on the overlay | holds | tidy | editor | S | `OperationProgressView.cs` declares `UnknownFractionAlpha = 96` twice; the cell and bar call `OperationProgressOverlay.CancelButtonFor`/`LineWidth` |
| ER-T78-3 | LineRect has no doc comment | holds | tidy | editor | S | `OperationProgressOverlay.LineRect` |
| ER-T78-4 | Whether CanvasHost.Overlay clips the content-pass progress line | cannot-tell | owner | editor | S | Needs the operation-progress capture or a live look |
| ER-T79-1 | Undo-stack disposal of progressAttachment untested | holds | test-gap | tests | S | `FaultBeforeAttachForTest` exists (`ImageEditorWorkspaceTests`) but no progress assertion |
| ER-T79-2 | No workspace-level test with DrawOperationProgress = false | holds | test-gap | tests | S | `OperationProgressWiringTests` covers only the default |
| ER-T80-1 | Dispose test does not prove the tracker-side `_source.Stop()` | holds | test-gap | tests | S | `OperationProgressStatusLineTests` |
| ER-T80-2 | No test for CreateView twice or DrawOperationProgress = false | holds | test-gap | tests | S | Same file |
| ER-T80-3 | Detach skipped if `_teardown` throws | holds | close | editor | S | Brief-mandated order |
| ER-T81-1 | RaiseClick duplicated across test classes | holds | tidy | tests | S | Existing pattern |
| ER-T82-1 | ShowContextBar default-on not pinned by a JSON test | fixed | close | tests | S | `ContextBarTests.ASettingsFileWithoutTheMember_ReadsAsOn` (611d412f) |
| ER-T82-2 | IconOnlyActionsAreSquare never asserts Width == Height | holds | test-gap | tests | S | `ContextBarTests.IconOnlyActionsAreSquare_AndTheRestCarryText` |
| ER-T82-3 | MoreButton.Enabled and ShowMore untested | holds | test-gap | tests | S | `Enabled` is testable without a popup (`ContextBar.Update` sets it); `ShowMore` needs an HWND |
| ER-T82-4 | No assertion that MoreButton is null without the selection feature | holds | test-gap | tests | S | `ContextBar` constructor |
| ER-T82-5 | Banker's rounding at the centre | holds | close | editor | S | Harmless half-pixel |
| ER-T83-1 | Re-entrant layout when Update flips Root.Visible from Arrange | holds | close | editor | S | Cannot loop; cost is one extra layout at drag start or end |
| ER-T83-2 | `showContextBar` in the settings handler unsynchronised | holds | close | editor | S | Worst case one missed or extra post, healed by the next trigger |
| ER-T83-3 | OutlinePayload and Square duplicated across two test files | holds | tidy | tests | S | Test helpers |
| ER-T83-4 | HandleLostFocus raises unconditionally | holds | close | editor | S | Brief-mandated |
| ER-T83-5 | QuickMaskHidesTheBar calls RefreshAvailability manually | holds | test-gap | tests | S | Guards the clause, not the quick-mask-toggle trigger |
| ER-T84-1 | Host command titles reach the session untested | fixed | close | tests | S | `CommandSearchViewTests.AHostsCommandAppears_WhenTheHostTitlesIt` |
| ER-T84-2 | Redundant `Assert.Equal(10, MaxRecentCommands)` | holds | tidy | tests | S | `CommandSearchShortcutTests` |
| ER-T84-3 | `"RecentCommands": null` fails the whole EditorSettings load | holds | defect | editor | S | `EditorSettings.RecentCommands` is `ImmutableArray<string>` (a struct) with a plain `init` and no converter. System.Text.Json passes a null token to the collection converter for a value type, and that converter requires StartArray, so it throws `JsonException` before the `init` normaliser runs. The whole `EditorSettings` object fails (with `SettingsStore`'s per-section fallback, every editor setting reverts to defaults). `Layouts` survives null only because it is a reference type. Fix: a null-tolerant converter plus a JSON test. Concluded from STJ semantics, not executed |
| ER-T85-1 | A repeated query word re-matches the used word at +3 | holds | close | editor | S | `CommandSearchModel.Match` falls through to `IndexOf`; the entry is still correct, no user harm |
| ER-T85-2 | Whole-title bonus lost for a double-spaced query | holds | defect | editor | S | `Match` compares `title` with `query.Trim()`, so "hue  saturation" misses the +20 exact-title bonus and can rank below a partial match. Minor |
| ER-T85-3 | A menu row beats a host title | holds | close | editor | S | By design: `Collect` prefers the menu's own wording, which is what the person sees |
| ER-T85-4 | Rank with a whitespace query or a default recent array untested | holds | test-gap | tests | S | `CommandSearchModelTests` has neither |
| ER-T86-1 | CA1001 justification false after teardown | holds | defect | editor | S | `CommandSearchView` suppression says the overlay disposes the field and list, but the workspace teardown removes `commandSearch.Root` from the overlay without disposing it, so the card (native EDIT included) outlives a disposed workspace |
| ER-T86-2 | Teardown moves focus to the canvas being torn down | holds | defect | editor | S | Teardown calls `commandSearch.Close()`, whose `_returnFocus` is `canvas.TakeFocus`; a host disposing a workspace with the card open sends focus to a dying control. Minor |
| ER-T86-3 | Card positioned once at open, not re-centred on resize | holds | defect | editor | S | Position is set only in the `CommandId.CommandSearch` handler; resizing the window with the card open leaves it off-centre or overflowing. Minor |
| ER-T86-4 | Centring test may run on a zero-width card | holds | test-gap | tests | S | Window-less fixture |
| ER-T86-5 | Reflection helper on Win32UI internals is brittle | holds | close | tests | S | Fails loudly on a rename |
| ER-T87-1 | Retouch-drawing test checks existence, not which drawing | holds | test-gap | tests | S | `EditorTooltipsTests.TheRetouchToolsCarryADrawing` |
| ER-T87-2 | EachDrawingPaintsItsTwoWells cannot tell drawings apart | holds | test-gap | tests | S | Same file |
| ER-T87-3 | DrawingWidth 248 / DrawingHeight 56 literals | holds | tidy | editor | S | `EditorTooltips` private consts, guarded by `TheDrawingFitsInsideTheTooltip` |
| ER-T88-1 | Layers footer's local Add hardcodes the adjustment description | holds | tidy | editor | S | `LayersPanelView.BuildFooter` `Add` passes a fixed string; `PropertiesPanelView` takes a `description` parameter |
| ER-T88-2 | No test for the Quick Mask rich tooltip or its Q chord | holds | test-gap | tests | S | `ToolRailView` sets `tooltips["Q"]`; no test reads it |
| ER-T88-3 | Report quotes no raw RED output | holds | close | docs | S | Process note |
| ER-FR-01 | Origin notch uses BorderHover | holds | owner | win32ui | S | `Slider` notch paint uses `Tokens.BorderHover`; spec-mandated, owner's colour call |
| ER-FR-02 | Capture palette not restored when capture.sh kills a run | holds | defect | tooling | S | `CaptureHarness` applies `ThemeManager.SetSurface` (which the demo persists) and restores `_surfaceAtStart` only at its normal end; `tools/capture.sh` runs under `timeout 300` and `kill_spawned_since`, so a killed `--surface` run leaves the demo on the wrong palette |
| ER-FR-03 | Navigator thumbnail reads level 0 | holds | defect | engine | M | `CompositeThumbnail.Render` calls `ReadCompositeRegion(..., level: 0, ...)` for every tile, a full-resolution composite for a ~256 px thumbnail on each refresh; it also feeds the adjustment-preset source (`ImageEditorWorkspace.PresetSourceAsync`). Slow on large documents |
| ER-FR-04 | RichTooltip theme values frozen at Attach | holds | defect | win32ui | S | `RichTooltip.Attach` reads `ThemeManager.Current` once for `SpacingSm` insets and `FontWeightBold`; colours are live `ThemeColor`s, but a preset switch keeps old spacing and weight. Minor |
| ER-FR-05 | readonly struct ScreenPoint wording | holds | tidy | tooling | S | `ImageEditorSurfacesDemo.ScreenPoint` is `readonly record struct` but passed `ref`/`out` to `ClientToScreen`/`GetCursorPos`, which write it |
| ER-FR-06 | Compare badge hardcoded font and padding | holds | tidy | editor | S | `ComparePainter.BadgeFont/BadgeFontSize/BadgePadX/BadgePadY/BadgeMargin/BadgeRadius` in `CompareLayout.cs` |
| ER-FR-07 | Checkerboard per-square fills at the Small setting | holds | defect | editor | M | `CanvasControl.PaintCheckerboard` issues one `FillRectangle` per alternate square; at Small (4 px) a 4K document area costs a few hundred thousand fills per paint. A cached pattern bitmap would fix it |
| ER-FR-08 | CanvasHostView "centred" comment | holds | tidy | editor | S | `ZoomCapsule`: `HAlign = 1, // centred` (magic number explained by a comment) |
| ER-FR-09 | Develop preset thumbnails render while the grid is hidden | holds | defect | editor | S | `DevelopPanelView.RefreshPresets` always starts `LoadThumbnailsAsync`, whether or not the presets group is visible or expanded. Wasted render work only |
| ER-FR-10 | StripScrubWidth and TypeMetricFieldWidth outside EditorMetrics | holds | tidy | editor | S | `ToolOptionsBarView` private consts 112 and 48 |
| ER-FR-11 | Curves axis-bar colours vs HistogramPainter hues | holds | owner | editor | S | `CurveChannelColors.For` (FF3030 / 30E030 / 4060FF) differs from `HistogramPainter` `DarkHues`/`LightHues`; whether they should match is a visual call |
| ER-FR-12 | LayersPanelView group second-line recount | holds | tidy | editor | S | `LayersPanelView.SecondLine` scans `_model.Rows` per group row per paint (O(rows x groups)); the count itself is correct |
| ER-FR-13 | darkfoto driver and SlotSizePx notes | cannot-tell | owner | docs | S | `ToolRailView.SlotSizePx` moved 32 to 30 (plan C7/Task 6) and darkfoto reads it; the follow-up lives in the darkfoto repo |

## Defects worth attention

Listed most significant first.

- **ER-T84-3**: A hand-edited settings file with `"RecentCommands": null` throws `JsonException` for the whole `EditorSettings` object, because `ImmutableArray<string>` is a struct with no null-tolerant converter. Every editor setting falls back to defaults (or the host's load fails). This is concluded from System.Text.Json semantics and was not executed.
- **ER-FR-03**: The Navigator thumbnail and the adjustment-preset source composite the whole document at pyramid level 0, which is slow on large documents.
- **ER-FR-07**: The canvas checkerboard draws one rectangle per square, so the Small setting on a large viewport issues hundreds of thousands of fills per paint.
- **ER-T52-2**: After a long press on an adjustment tile is released outside the tile, the next Enter or Space activation of that tile is silently swallowed.
- **ER-FR-02**: A `capture.sh --surface` run that is killed by its timeout leaves the demo's persisted surface palette changed.
- **ER-T86-1**: When a workspace is torn down, the command-search card (including its native EDIT) is removed but never disposed, contrary to its CA1001 justification.
- **ER-T77-1**: The brush picker keeps editing the previous tool's options if the active tool changes while it is open. It is unverified whether a key can reach the window while the popover is open.
- **ER-T61-1**: A Develop preset thumbnail renderer failure is swallowed, so the host is never told why the tiles are blank.
- **ER-T67-3**: In side-by-side compare, the gutter paints over the first column of the after picture at even widths, and at odd widths a press on the gutter lands one pixel past the viewport.
- **ER-T86-3**: The command-search card is placed once when it opens and is not re-centred when the window is resized.
- **ER-T86-2**: Tearing down a workspace while the search card is open hands focus to the canvas that is being destroyed.
- **ER-T85-2**: A query typed with a double space loses the exact-title ranking bonus.
- **ER-T67-4**: The divider's resize cursor can stay latched after the compare view leaves Split, until the next mouse move.
- **ER-FR-04**: `RichTooltip` keeps the spacing and bold weight it read when attached, so they do not follow a later theme-preset switch.
- **ER-FR-09**: Develop preset thumbnails are rendered even while the presets grid is hidden or collapsed.

---

## Triage C: editor-redesign follow-ups, proposed-controls rows 21-23, redesign register rows 42-56 and 69, consumer-options row 8

Read-only triage against master at 9d96bd35 (2026-10-18). Nothing was built or run. Status describes whether the concern still holds in current code. The editor-redesign `handoff.md` that carried the Task 91 live checks no longer exists, so register row 1 of docs/superpowers/registers/2026-10-14-editor-redesign.md (closed by the owner 2026-10-17) and the screenshots in `.superpowers/run/row1/` are the only record of what was seen live.

Duplicates across sources: ER-P-T29-b, ER-P-T70-gate, ER-D-T29 and ERR-69 are one issue (the 2 ms frame-analysis gate); ER-D-T83-a and ER-D-T91-a are one defect; ER-P-T70-b, ER-D-T70 and ER-D-T91-c are ECO-8.

| Disposition | Count |
|---|---|
| close | 84 |
| test-gap | 23 |
| defect | 17 rows (16 distinct; 11 of them are the latent Padding rows ERR-42 to ERR-54) |
| tidy | 12 |
| owner | 9 |
| own-spec | 2 |
| total | 147 |

### 1. docs/superpowers/notes/2026-10-15-editor-redesign-followups.md, Parked

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| ER-P-T09 | Rail flyout has no keyboard opener or focusable rows | holds | close | editor | M | `ToolRailView.RailButton.FlyoutRequested` fires only from right-click or long press; `VariantRow` is a clickable Panel, not a tab stop. Ruling stands: spec 5.1 names only pointer openers and chords cycle variants (`ToolManager.SelectGroup`); belongs to a future accessibility pass |
| ER-P-T14-a | Develop shows no History; test vacuous on detached HistoryGroup | fixed | close | editor | S | `PanelLayoutController.ApplyViewMode` calls `tabs.Restrict(HistoryPanelId)` in Develop; `PanelRegionTests.InTheDevelopView_HistoryAndColorStay_AndThePaneStaysVisible` asserts `LayersGroup.Visible`, `ShownTab == HistoryPanelId`, `ShowsTabs` false |
| ER-P-T14-b | History toggle, collapsed restore, ApplyViewMode wired to detached HistoryGroup | fixed | close | editor | S | `ImageEditorWorkspace` `TogglePanelHistory` goes through `ToggleTab`; `OnHistoryGroupOpenChanged` stays subscribed but is needed when `LayersTabs` is null (pair not shared), so it is not dead code |
| ER-P-T15-a | Develop header shows the shown tab's title with no captions | fixed | close | editor | S | `PanelTabGroup.Refresh` sets `Group.Title` to the shown tab and hides the strip while restricted; register row 62 captured panel-Develop dark and light |
| ER-P-T16-b | Every selection/history/tab/toggle path reaches RefreshAvailability | fixed | close | editor | S | Paths traced in ruling still present: group `OpenChanged` handlers call `RefreshAvailability`; `DevelopSessionCoordinator.RestoreAvailabilityChanged += RefreshAvailability` (`ImageEditorWorkspace.cs` ~1221). No lag reported in the live pass |
| ER-P-T16-c | Panel.BackgroundColor invalidates | fixed | close | win32ui | S | `Panel.BackgroundColor` setter calls `InvalidateHostSurfaces()` and `InvalidateBoxStyle()` |
| ER-P-T17-a | Re-click on open strip icon closes flyout and does not reopen it | fixed | close | editor | S | `Popover` WndProc (WM_LBUTTONDOWN, outside popup, on trigger) closes and consumes the press under its own capture, so the strip button never sees a press and `PanelIconStrip.Toggle` is not re-entered; `DismissOnTriggerClick` still defaults true; strip flyout seen live (`l-strip-fly.png`, row 1 "Compact icon strip, flyout") |
| ER-P-T17-b | Escape closes flyout with AttachTriggerEvents false | fixed | close | win32ui | S | Escape goes through `IDismissibleOverlay.DismissForEscape` via `PushOverlayRegistration` / `InputRouter.PushOverlay`, independent of `AttachTriggerEvents`; `Flyout.Closed += OnFlyoutClosed` returns the panel (`PanelIconStripTests.TheFlyoutClosingOnItsOwn_GivesThePanelBack`) |
| ER-P-T19-a | Folded chrome strands the Develop view | fixed | close | editor | S | Premise wrong per ruling: strip lists Develop/History/Color in Develop (`PanelIconStrip.PanelIdOf`); owner closed row 1 on 2026-10-17 after seeing the Compact strip live. Owner preference alternative (one-line `ApplyChrome` change) was not requested |
| ER-P-T20-a | Router hands plain Tab to canvas, Shift+Tab to traversal | holds | test-gap | tests | S | Pieces pinned separately (`CanvasControl.WantsTabKey`/`WantsShiftTabKey => false`, `OnKeyDown => HandleKeyDown`, `CanvasControlTests` ~411, Win32UI `WantsShiftTabKeyTests`), but no editor test drives `InputRouter.HandleTabKey` with the canvas focused; one canvas test closes the seam |
| ER-P-T21-a | CaptureActive guard vs Delete/Reset/Activate | fixed | close | editor | S | `ImageEditorWorkspace` captures only when `PanelLayout` is a new record and `!applyingLayout`; `PutLayoutOnScreen` sets `applyingLayout` and rebases `capturedPanelLayout`; `LayoutLibrary.Reset`/`Delete` write only Layouts/ActiveLayout |
| ER-P-T21-b | Arrange with a partial Order | fixed | close | editor | S | Ruling's tests still pin it (`Arrange_PutsTheGroupsInTheSavedOrder_WithUnsavedPanelsAfter`); ruling stands |
| ER-P-T21-c | darkfoto persists Layouts/ActiveLayout; ActiveLayout naming a missing layout | holds | close | editor | S | `LayoutLibrary.CaptureActive` returns early when `!Exists(name)`, no crash; persistence is darkfoto's own settings follow-up (spec 9 and 15), not framework work |
| ER-P-T22-b | Delete/Reset leave PanelLayout alone; Changed synchronous | fixed | close | editor | S | `LayoutLibrary.Reset` and `Delete` touch only Layouts/ActiveLayout; synchronous `Changed` is the documented `IEditorSettingsStore` contract, an async host store is that host's bug |
| ER-P-T22-c | Alt+n in Develop untested; layout applied while panels Tab-hidden | holds | test-gap | tests | S | `PanelLayoutController.Arrange` ends with `ApplyViewMode(region, _mode)` so Develop is re-applied, but no test applies a layout in Develop (`LayoutCommandTests` ~194 is the Develop *layout*, not view mode); row 1 records no "Alt+2 in Develop" live check. Whether Alt+n should reveal Tab-hidden panels is an unasked owner preference |
| ER-P-T23-a | Save/Rename prompts and Manage layouts dialog need a live host | partly | owner | editor | S | Layouts menu seen live (`l-layouts.png`, row 1 "layouts menus"); no record of the Save/Rename prompts or Manage layouts dialog being driven. Owner live check |
| ER-P-T24-a | "1:1" label fits the 24 px capsule button | fixed | close | editor | S | Live screenshot `.superpowers/run/row1/l-layouts.png` (2026-10-17) shows "1:1" whole and centred in the zoom capsule |
| ER-P-T24-b | No-new-warnings claim | fixed | close | editor | S | Editor csproj sets TreatWarningsAsErrors; build gates it |
| ER-P-T25-a | Overlay hit-testing reaches canvas and capsule buttons live | fixed | close | editor | S | Row 1 live pass: marquee drag and readouts, zoom capsule (156% in `l-layouts.png`), triangles on a loaded picture all worked under the overlay |
| ER-P-T25-b | Canvas focus and Tab inside the host | cannot-tell | owner | editor | S | Code path as ruled (`CanvasControl.WantsTabKey`, `HandleKeyDown`); row 1's live list does not mention Tab toggling panels or Shift+Tab leaving the canvas. Owner live check (also covered by ER-P-T20-a's test) |
| ER-P-T25-c | Ruler zero against the picture edge | fixed | close | editor | S | `l-layouts.png` live at 156%: horizontal ruler 0 sits at the picture's left edge, vertical 0 at its top. Test limitation (non-zero canvas offset) remains but no overlay moves the canvas |
| ER-P-T26-a | Checkerboard and pixel grid sized from Surface.CanvasSize under pending crop / side-by-side | holds | close | editor | S | `CanvasControl.DocumentRect` and `PaintPixelGrid` still read `workspace.Surface.CanvasSize`; per ruling it is stale only between publish and frame (same as pans); cosmetic, ruling stands |
| ER-P-T27-b | Surround menu look/position, Surround Color dialog Closed handler, Rulers check | fixed | close | editor | S | Row 1 lists "surround and layouts menus" seen live (`l-surround.png`, `l-surround2.png`); `CanvasSurroundMenu.ShowAtPointer` |
| ER-P-T27-c | ContextMenu not disposed per right-click; right double-click on surround | holds | close | win32ui | S | `ContextMenu.Close` -> `MenuPopup.CloseAll` -> `Teardown` disposes D2D and destroys the HWND, so skipping `Dispose` leaks nothing material; second click of a double-click goes to the captured menu popup. Ruling stands |


| ER-P-T28-a | Warnings, test-count and XML-doc claims rest on the report | fixed | close | engine | S | src/Darkraise/Darkraise.csproj sets TreatWarningsAsErrors, AnalysisLevel latest-recommended and GenerateDocumentationFile; a new warning or missing doc fails the build |
| ER-P-T29-b | Spec 6.1 worker fallback before Task 30? | holds | owner | engine | M | No worker fallback exists: ViewportFramePump.Analyse still calls FrameAnalyzer.Analyze synchronously on the engine thread (src/Darkraise.Imaging.Editor/Canvas/ViewportFramePump.cs). Same decision as row 69; needs the reference-machine measurement |
| ER-P-T30-b | RequestAnalysis only on the UI thread, no assert | holds | close | editor | S | CanvasControl.RequestAnalysis callers are HistogramPanelView, DevelopSessionCoordinator and the ClippingDisplay setter, all UI-thread; ruling (no speculative assert) stands |
| ER-P-T31-a | Clean TreatWarningsAsErrors build claim | fixed | close | engine | S | Darkraise.csproj TreatWarningsAsErrors; same as T28-a |
| ER-P-T32-a | Usings resolve, warning-free build claim | fixed | close | editor | S | src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj TreatWarningsAsErrors; compile proves it |
| ER-P-T33-a | Histogram RGB areas and luma line never looked at | fixed | close | editor | S | Looked at in Task 35/38 captures and live in row 1 (dark and light); the remaining light-palette concern is T38 |
| ER-P-T34-b | VisibleDocumentRect not clipped to the document | holds | close | editor | S | Only consumer NavigatorView.ViewRect clamps all four edges (Panels/HistogramPanelView.cs); ruling that the source must report the real view stands |
| ER-P-T34-c | Hover not cleared on lost focus; HoverChanged during Dispose | holds | close | editor | S | CanvasControl.HandleMouseLeave and Release both null _hoverLocal and SetHover(null); clearing on focus loss would be wrong, ruling stands |
| ER-P-T35-e | Navigator mouse mapping vs painting; SynchronizationContext | holds | close | editor | S | NavigatorView has no Padding/border (constructed with Height only), so PanTo's (0,0,W,H) equals contentArea; MessageLoop.Initialize installs Win32UISynchronizationContext. Latent same class as rows 42-54 if Padding is ever set |
| ER-P-T38 | Light-mode RGB overlap colours low contrast; ~0.98 px bins at 250 px | partly | owner | editor | S | Bins fixed: HistogramPainter.MergeBins (c80ebc9f) used by HistogramPanelView.PaintBins and DevelopHistogramView. LightHues/OverlapColor alpha unchanged since bd91f5b1; no recorded owner judgement of the light palette |
| ER-P-T41 | Only DraggedNodes[0] lifted while every dragged slot dims | holds | close | editor | S | LayersTreeView.OnPaintForeground PaintLifted(DraggedNodes[0]); spec 6.3 says the dragged row lifts (singular) |
| ER-P-T50-b | RightClicked fires on any right release routed to the armed control | holds | defect | win32ui | M | InputRouter.HandleMouseUp routes OnMouseUp to the armed control regardless of hit; PresetThumbnailTile.OnMouseUp, AdjustmentsPanelView tile OnMouseUp and ToolRailView RailButton.OnMouseUp raise on any right release with no bounds check |
| ER-P-T70-gate | 2 ms frame-analyser gate fails (4.18 ms) on a non-reference machine | holds | owner | engine | M | Same as row 69: analysis still synchronous on the render lane (ViewportFramePump.Analyse, CanvasControl.PublishAnalysis); reference-machine measurement still not recorded |
| ER-P-T70-b | Brief's "Develop canvas shows the picture" capture bullet | holds | close | editor | S | Headless limitation is ECO-8 (Window.CaptureClient); live check done in row 1 (triangles and Alt map on a loaded picture) |
| ER-P-T72-b | Slider Alt release after detach calls ShowClippingMap(false) | holds | close | editor | S | DevelopSessionCoordinator.SyncClippingDisplay returns early when _histogram is null and ShowPanel resets _clippingMap; ruling stands |
| ER-P-T76-c | Live brush disc, ring, plate and picker anchor | fixed | close | editor | S | Row 1 live check lists the brush picker seen working, 2026-10-17 |
| ER-P-T81 | Content-Aware Fill predicate parity with Fill untested | holds | test-gap | tests | M | ImageEditorWorkspace ContentAwareFill CanExecute matches Fill's clauses; ContentAwareFillCommandTests covers only no-selection, Develop, feature-off; live transform, running inpaint, quick mask and zero/several selected layers have no test |
| ER-P-T83-c | No context-bar refresh at construction | holds | close | editor | S | Bar starts hidden and the first ShowActiveDocument ends in RefreshAvailability; ruling stands |


### 2. docs/superpowers/notes/2026-10-15-editor-redesign-followups.md, Discovered during tasks

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| ER-D-T09 | FlyoutRows brief test replaced; J-row glyph assumption | fixed | close | tests | S | Process note: the brief test was replaced during the task. |
| ER-D-T10 | Color alias moved below namespace (CS0118) | fixed | close | tests | S | Process note, compile fix made at the time. |
| ER-D-T11 | MeasureStripHeight probe; Leading/Tracking narrowed 56 to 48 for the 1196 px fit | fixed | close | editor | S | Deviation adopted during the task; register row 1 closed after the owner's live look on 2026-10-17. |
| ER-D-T13 | Feed and status-line detach only on undo (leaked on Dispose) | fixed | close | editor | S | Fixed in the task with a test (both added to _teardown). |
| ER-D-T14 | CA1001 suppression on PanelTabGroup; [^1] kept as Children[Count - 1] | holds | close | editor | S | PanelRegionView.cs PanelTabGroup carries a justified SuppressMessage; the index form is cosmetic. |
| ER-D-T16 | Collapsible ignores HeaderSummary while HeaderSummaryContent is set | holds | close | win32ui | S | By design and documented: Collapsible.HeaderSummary XML doc says "Ignored while HeaderSummaryContent is set". |
| ER-D-T17-a | ToggleTab ignores restriction (also Task 19) | holds | defect | editor | S | ImageEditorWorkspace.cs local ToggleTab: in Develop (tabs.Restrict(History)), View ▸ Layers sees IsTabShowing false, opens the group and calls tabs.Select(Layers); ShownTab stays History, so nothing visible changes, yet ActiveTabChanged → OnLayersTabChanged persists Layers via panelLayout.SetActiveTab. The command is only feature-gated (EditorFeatureMap), not disabled in Develop. Same when a layout hides History (restricted to Layers) and History is toggled. |
| ER-D-T17-b | Restrict raises no ColumnChanged (also Task 19) | holds | close | editor | S | PanelTabGroup.Restrict raises nothing, but its only caller PanelLayoutController.ApplyViewMode ends with PanelRegionView.UpdatePaneVisibility, which raises NotifyColumnChanged. |
| ER-D-T18 | TextBox.TabMovesFocus ignores WantsShiftTabKey | holds | defect | win32ui | S | TextBox.cs TabMovesFocus => !WantsTabKey gates both Tab and Shift+Tab, while InputRouter.HandleTabKey honours WantsShiftTabKey. Latent: no in-repo TextBox/Textarea subclass overrides either; a host subclass that keeps Tab but yields Shift+Tab would have Shift+Tab swallowed by the EDIT. |
| ER-D-T29 | Banking the bins is slower on this machine | holds | close | engine | S | Tracked as editor-redesign register row 69 (2 ms frame-analysis gate). |
| ER-D-T34 | DPI change without a view change does not refresh hover | holds | close | editor | S | CanvasControl only re-maps _hoverLocal in ApplyView; no DPI hook. Practically unreachable: moving a window across monitors or changing scale takes the pointer off the canvas (HandleMouseLeave clears hover), and the next move refreshes it. |
| ER-D-T37 | README lists LayersPanel commands without the new id | fixed | close | docs | S | src/Darkraise.Imaging.Editor/README.md LayersPanel row lists TogglePanelHistogram, matching EditorFeatureMap. |
| ER-D-T38 | FeatureGatingTests.PanelOf gained a HistogramPanelId arm | fixed | close | tests | S | Process note. |
| ER-D-T39 | ThumbnailMaxSize not synchronized, UI thread only | holds | close | editor | S | LayersPanelViewModel.ThumbnailMaxSize; every writer runs on the UI thread (the settings handler in ImageEditorWorkspace posts through postToUi). |
| ER-D-T43 | Settings re-save writes LayerThumbnailSize Medium | holds | close | editor | S | Observation matching ActiveLayout and the round-trip test; no wrong behaviour. |
| ER-D-T44-a | UniformGridLayout ignores a child's explicit Height, stretches tiles in a taller host | holds | defect | win32ui | S | UniformGridLayout.Arrange gives every child the full cellH; it never reads HasExplicitHeight/HasExplicitWidth, breaking the framework rule "explicit Width/Height beats a stretching parent". A host that docks a UniformGrid taller than its measure (or Fill) gets stretched fixed-height tiles; editor consumers (AdjustmentsPanelView, PropertiesPanelView, LayersPanelView) are arranged at measured height, so latent there. |
| ER-D-T44-b | Layout test arranges at measured height | fixed | close | tests | S | Process note. |
| ER-D-T46 | ReselectingACurvesLayer cannot reach SyncPointFields; param renamed | fixed | close | tests | S | ReloadingTheActiveCurve test added at the time. |
| ER-D-T47 | Ruling 46-b Histogram instruction did not trigger; selected-point ring unconfirmed | fixed | close | editor | S | Register row 1 live check (2026-10-17) lists "Curves channels and point editing" seen working. |
| ER-D-T48 | Properties footer eye, clip, Reset and bin clicks not exercised live | cannot-tell | owner | editor | S | Row 1's live list does not name the footer buttons; only a pointer-driven check in the running demo can confirm. |
| ER-D-T49 | Brief transparent-pixel test did not guard premultiplication | fixed | close | tests | S | Round-trip test added during the task. |
| ER-D-T52 | Adjustment tile right-click, long press, click-to-apply not exercised live | cannot-tell | owner | editor | S | Row 1 names "tile hover" only; needs a live check in the demo. |
| ER-D-T53 | Derived isIdentity wire member follows the switches | holds | close | engine | S | Recorded Task 55 decision. |
| ER-D-T58 | Brief premise about ScrubField no-Min/Max was false | fixed | close | editor | S | Process note. |
| ER-D-T61 | Demo ships no starter Develop presets | holds | owner | editor | S | ImageEditorDemos.cs creates DevelopPresetStore over an empty scratch folder; whether the demo seeds starter presets is a product choice. |
| ER-D-T62 | Vacuous existing plot test | holds | test-gap | tests | S | HistogramPanelViewTests.APlotNarrowerThan256_DrawsNoBinNarrowerThanAPixel still asserts only f.W >= 1, which painting clamps; needs the bin-spacing assertion. |
| ER-D-T63 | DevelopHost had no layout | fixed | close | editor | S | PanelRegionView.Build: developHost = new StackPanel { Gap = StackGap.Md }. |
| ER-D-T64 | Port drops Off while a Before post is pending | fixed | close | editor | S | Fixed in CompareCapture during the task. |
| ER-D-T65 | Stale ApplyFrame anchor; Assert.NotNull-as-value | fixed | close | tests | S | Process note. |
| ER-D-T66 | Frame-driven tests use reflection on ApplyFrame | holds | tidy | tests | S | DevelopCompareWiringTests.cs GetMethod("ApplyFrame", NonPublic); an internal ForTest seam (tests have InternalsVisibleTo) would survive renames. |
| ER-D-T67 | Setter threw ObjectDisposedException on a closed document | fixed | close | editor | S | Caught and tested during the task. |
| ER-D-T68 | View-switch test narrowed past the compare control | fixed | close | tests | S | Process note; tooltips/hover unseen headlessly were covered by the row 1 live check. |
| ER-D-T70 | Headless panel-Develop capture shows no picture | holds | close | tooling | S | Duplicate of consumer-options register row 8 (ECO-8: Window.CaptureClient has no render target manager). |
| ER-D-T71 | Brief miscounted Attach arguments | fixed | close | tests | S | Process note. |
| ER-D-T72 | Workspace passes postToUi to CanvasControl (ruling 72-c) | holds | close | editor | S | Recorded ruling, intended wiring. |
| ER-D-T76 | ModifierProbe already existed, duplicate dropped | fixed | close | editor | S | Process note. |
| ER-D-T82 | Context bar only as fresh as its last Update; AvailabilityChanged not raised on a marquee alone | fixed | close | editor | S | ImageEditorWorkspace subscribes the bar to canvas.ChromeInvalidated, which CanvasControl.SyncAnts raises whenever the ants rebuild (every selection change). |
| ER-D-T83-a | SelectionVersion restarts at 1 after Deselect: fast Ctrl+D then Ctrl+A leaves stale marching ants (also Task 91) | holds | defect | engine | S | GlobalSelectionCommands.cs SelectionVersion.Next returns Active.Version + 1, or 1 when nothing is active. AntsModel.Sync skips a rebuild when outline.SelectionVersion equals the cached version; if the coalescing ViewportFramePump drops the frame that carried the null outline, the new selection (version 1 again) keeps the old ants path. Fix: a monotonic per-document counter, plus a test. |
| ER-D-T83-b | Settings handler posts only when ShowContextBar changes | holds | close | editor | S | Intended (OnContextBarSettings); fixed a broken test at the time. |
| ER-D-T84 | ShowAbout baseline or-chain; CommandSearch arm placement | fixed | close | editor | S | Process note. |
| ER-D-T85 | Presets sharing a menu path flooded results | fixed | close | editor | S | Fixed as 85-b. |
| ER-D-T86-a | Canvas click gives OnGotFocus twice | holds | close | editor | S | Benign; focus handling is idempotent. |
| ER-D-T86-b | Open command-search card not seen painted | fixed | close | editor | S | Register row 1 live check saw command search hover, Enter, Escape, groups and chords. |
| ER-D-T86-c | Unregister of CommandSearch added to the attachment | fixed | close | editor | S | Process note. |
| ER-D-T89-a | Brush size and stroke leaked between capture states | fixed | close | tooling | S | ImageEditorSurfacesDemo.cs ResetViewStateAsync calls RestoreBrush and undoes _addedStroke. |
| ER-D-T89-b | CanvasControl.cs:827 anchor stale | holds | close | docs | S | The anchor exists only in the completed plan docs/superpowers/plans/2026-10-15-editor-redesign.md; no code or live doc cites it. |
| ER-D-T89-c | ResetViewStateAsync not exception-safe midway | holds | close | tooling | S | Demo capture harness only; a throw fails that capture state loudly, and the next state's reset re-runs the same steps. |
| ER-D-T90 | LF to CRLF git warning on the editor README | holds | close | docs | S | Git line-ending notice, no content effect. |
| ER-D-T91-a | SelectionVersion.Next restarts at 1 (stale ants) | holds | defect | engine | S | Same item as ER-D-T83-a. |
| ER-D-T91-b | Brush tip presets square and speckle not shipped | holds | close | editor | S | Owner ruling recorded. |
| ER-D-T91-c | Develop canvas headless shows only the checkerboard | holds | close | tooling | S | Duplicate of ECO-8. |
| ER-D-T91-d | Corpus exclusion applied without checking the LFS checkout | holds | close | tests | S | Process note about how the run was invoked. |


### 3. docs/superpowers/registers/2026-10-17-proposed-controls.md, rows 21 to 23

Row 21 is split per control group, with the RangeSlider list split into its six slash cases and each named weak test on its own row; rows 22 and 23 are split on their semicolons. PC-22-1 (FuzzyMatcher) lives in core (src/Darkraise/Text/Matching), filed under win32ui because its only consumer is CommandPalette.

## Row 21: test-coverage gaps

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| PC-21-1 | FilterChip Dense/busy frame ticks | holds | test-gap | tests | S | FilterChipTests only checks paint (DenseBusyChipPaintsNoSpinner, BusyIconlessDropdownReservesTheSpinnerSlot); nothing asserts that SyncSpinnerTicks/SettleTicksIfIdle (FilterChip.SpinnerActive = IsBusy && !Dense) registers and unregisters the scheduler. Code reads correct |
| PC-21-2 | Highlight span edge cases | holds | test-gap | tests | S | HighlightRangesTests covers adjacent/overlap, right-edge clip, over-long clamp; not zero-length, unsorted or negative-start spans (HighlightPainter.Merge filters Length > 0 and sorts; Paint clamps). Cosmetic note: the pill starts at x - 2, so a match at index 0 paints 2 px left of contentArea |
| PC-21-3 | RangeSlider Min == Max | holds | test-gap | tests | S | No test. Read: Fraction guards _max > _min, KeyStep becomes 0, tick count 0; no divide-by-zero or Math.Clamp throw (RangeSlider.Fraction, KeyStep, SetEnd) |
| PC-21-4 | RangeSlider Step == 0 | holds | test-gap | tests | S | No test. Read: Snap skips rounding, KeyStep = range/100, ticks guarded by _step > 0 (RangeSlider.Snap, OnPaintContent) |
| PC-21-5 | RangeSlider MinGap > range | holds | test-gap | tests | S | No test. Read: Normalize pins the band to Min..Max (gap silently unmet), SetEnd clamp bounds stay ordered so Math.Clamp cannot throw (RangeSlider.Normalize, SetEnd) |
| PC-21-6 | RangeSlider vertical | partly | test-gap | tests | S | VerticalPutsLowAtTheBottom and VerticalMeasureDoesNotDependOnTheValues exist; no vertical press/drag through ValueAt's inverted axis or vertical bubble placement |
| PC-21-7 | RangeSlider ticks | holds | test-gap | tests | S | No ShowTicks test; RangeSlider.OnPaintContent tick loop (<= 60 steps, in-band colour) unpinned |
| PC-21-8 | RangeSlider Shift+arrow | holds | test-gap | tests | S | No test; OnKeyDown reads InputState.IsKeyDown(0x10), and InputState.KeyDownOverrideForTest makes it testable |
| PC-21-9 | CommandPaletteSession sync-throw and Dispose | holds | test-gap | tests | S | FakeSource in CommandPaletteSessionTests never throws synchronously (only SetException/SetCanceled); Load's catch path (Finish with the exception) and Dispose (= Cancel) are untested; CancelCancelsThePendingLoad covers Cancel only |
| PC-21-10 | Breadcrumb overflow ItemClicked and paint | holds | test-gap | tests | S | BreadcrumbTests checks menu contents and toggle, never invokes a menu row to assert ItemClicked (Breadcrumb.Activate menu.AddItem callback) nor paints a collapsed trail (ellipsis slot) |
| PC-21-11 | FilterChipGroup disabled-skip and multi-selection events | holds | test-gap | tests | S | No test arrows past a disabled chip (FilterChipGroup.OnKeyDown while-loop); MultiSelectionAllowsSeveral asserts IsSelected only, not SelectionChanged. See adjacent defect below |
| PC-21-12 | SplitButton chevron/busy Click | holds | test-gap | tests | S | SplitButtonTests: no assertion that a chevron click raises no SplitButton.Click, nor that a busy action raises none (Button suppresses Click while IsBusy) |
| PC-21-13 | HotkeyRecorder Sequence edge cases | holds | test-gap | tests | S | Only SequenceTakesTwoChords, timeout and modifier release; untested: Escape as second stroke (cancels the whole sequence), ChordRequired + Sequence, same chord twice, second stroke arriving after the timeout before a Tick (KeyDown does not check the timeout itself) |
| PC-21-14 | Key-up yield path | holds | test-gap | tests | S | Window.WndProc WM_KEYUP/WM_SYSKEYUP FocusedControlYieldsKeys branch (DisarmAlt + HandleKeyUp) has no test; RouterYieldTests covers key-downs only |
| PC-21-15 | HotkeyInput clear/pulse/Space/Backspace | partly | test-gap | tests | S | Pulse covered (TheRecordDotPulsesOnlyWithMotion), Delete covered (DeleteClearsAnIdleValue); Space start, Backspace clear and clear-glyph click (HotkeyInput.InClear in OnMouseDown) untested |
| PC-21-16 | Weak: CamelCaseHumpsAreBoundaries | holds | test-gap | tests | S | tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs: in "goToDefinition" the only possible alignment of "gtd" is 0,2,4, so the test cannot tell the boundary bonus from no bonus; needs a candidate with a competing non-hump alignment |
| PC-21-17 | Weak: ReleasingTheLatchRestoresRest | holds | test-gap | tests | S | EnabledChangedHookTests: sets HoldsPressed true then false before any style read, so it passes even if the setter never invalidates; read CurrentBoxStyle while latched first (HoldsPressedPaintsThePressedFill partly backs it) |
| PC-21-18 | Self-referential: MeasureMatchesTheKbdControl | holds | test-gap | tests | S | KbdCapPainterTests compares Kbd.Measure with KbdCapPainter.Measure, but Kbd.MeasureOverride returns KbdCapPainter.Measure; tautological, pin absolute sizes instead |
| PC-21-19 | Weak: ThePlaceholderFollowsTheActiveSource | holds | test-gap | tests | S | CommandPaletteTests: asserts only the default "Type a command"; never types a prefix to see the placeholder follow the source |

## Row 22: code tidy

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| PC-22-1 | FuzzyMatcher non-subsequence pre-check | holds | tidy | win32ui | S | src/Darkraise/Text/Matching/FuzzyMatcher.Match (core) allocates two m*n int arrays before rejecting a non-subsequence; a linear pre-scan would skip that per palette row. Perf only |
| PC-22-2 | Cache Breadcrumb ComputeSlots | holds | tidy | win32ui | S | Breadcrumb.CurrentSlots/ComputeSlots re-measures every item on each paint, mouse move (SlotAt), key and focus; cache invalidated on Items, Size, Width and theme |
| PC-22-3 | CurrentWeight misnomer | holds | tidy | win32ui | S | Breadcrumb.CurrentWeight (=> FontWeightBold) reads as "the weight now" rather than "the current item's weight" |
| PC-22-4 | RangeSlider bubble geometry duplication and per-frame allocation | holds | tidy | win32ui | S | RangeSlider.OnPaintForeground recomputes low/high anchor pairs per branch; OnPaintContent allocates new[] { Thumb.Low, Thumb.High } each paint, plus Format/MergedText strings per frame |
| PC-22-5 | SetMergeTarget registers the scheduler from paint | holds | tidy | win32ui | S | RangeSlider.OnPaintForeground calls SetMergeTarget, which RegisterContinuous-es; works (UI thread) but couples paint to scheduling |
| PC-22-6 | Key-up yield block duplicated | holds | tidy | win32ui | S | Window.cs WM_SYSKEYUP and WM_KEYUP cases both carry the identical FocusedControlYieldsKeys block (DisarmAlt + HandleKeyUp) |
| PC-22-7 | Slider PaintValueBubble and CollapseBreadcrumb forwarders | holds | tidy | win32ui | S | Slider.PaintValueBubble is a private one-caller forwarder to SliderPainter.PaintBubble; FileBrowserLogic.CollapseBreadcrumb is a public static forwarder to BreadcrumbCollapse.Collapse used by BreadcrumbBar (removing it changes public surface) |
| PC-22-8 | ChevronTooltip getter/setter asymmetry | holds | tidy | win32ui | S | SplitButton.ChevronTooltip getter maps null to "", the setter passes null through to Tooltip.Text |
| PC-22-9 | StartEnterForTest doubles as production start | holds | tidy | win32ui | S | EmptyState.ArrangeOverride calls StartEnterForTest; HotkeyInput.OnFrameTick likewise calls TickForTest (same pattern) |
| PC-22-10 | SliderPainter summaries over 130 columns | holds | tidy | docs | S | SliderPainter.cs lines 9 (150 cols) and 19 (171 cols), FillRail and PaintDisc summaries |

## Row 23: parked rulings kept by design

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| PC-23-1 | Read-only Chips with AddChip/RemoveChip (preflight-6) | holds | close | win32ui | S | Ruling stands and is documented: FilterChipGroup.Chips is IReadOnlyList; docs/win32ui/design/selection.md says to add/remove through AddChip/RemoveChip |
| PC-23-2 | Step-dot painting per control (preflight-9) | holds | close | win32ui | S | Ruling stands: Slider and RangeSlider.OnPaintContent paint their own ticks; SliderPainter shares rail/disc/bubble only; differing tick anatomies make sharing low value |
| PC-23-3 | Group header counts matched groups (pc-8-2) | holds | close | win32ui | S | Ruling stands: CommandPaletteSession.Rebuild headers = ordered.Count > 1 over matched groups; spec-conformant |
| PC-23-4 | Group does not wire RemoveRequested (pc-10-2) | holds | close | win32ui | S | Ruling stands and is documented: selection.md "The group does not act on RemoveRequested, so the app wires it" |
| PC-23-5 | False return from a yielding control skips the ancestor bubble, undocumented (pc-23-2) | holds | tidy | win32ui | S | InputRouter.HandleKeyDown returns recorder.OnKeyDown(keyCode) directly; Control.YieldsPreviewChords XML doc still does not say an unhandled key is not bubbled. Internal, sole user HotkeyInput; add one sentence |
| PC-23-6 | Esc focus return after a mouse open (cv-17-2) | holds | close | win32ui | S | Ruling stands: a chevron press focuses the chevron (InputRouter.HandleMouseDown focuses a Focusable target), Popover Esc restores the pushed scope's prior focus, matching actions.md "Esc closes the menu and returns focus to the chevron"; not re-driven live (row 18 drove chevron toggle, not Esc) |
| PC-23-7 | Palette doc claims match the Task 14 code (cv-20-2) | holds | close | docs | S | overlays.md CommandPalette states (load once per opening, error/"Loading failed", reopen is retry, caret after prefill, Closed on Dispose, close on press) match CommandPalette.Open/Close/Dispose and CommandPaletteSession |


### 4 and 5. Registers

## Editor redesign register (docs/superpowers/registers/2026-10-14-editor-redesign.md), rows 42 to 56 and 69

Rows 42 to 54 share one prerequisite: there is no shared helper giving a control its local content box. `Control.InflateByBoxInsets` (src/Darkraise.Win32UI/Controls/Control.cs) covers the measure side and `RestingBorderInsets` the border, but each control's hit geometry needs a `LocalContentBox()` equivalent (resting border insets plus `Padding`, mirroring `VisualTreeRenderer.ComputeContentArea`), about 10 lines once in `Control`. A fresh search (multi-line initializers in src, samples and ../darkfoto/src, plus the builders) found no consumer that sets `Padding` on any of these controls, so the 2026-10-17 "latent" ruling is still accurate. Public controls are marked defect (a host that sets `Padding` gets presses that miss what is painted); the two internal controls are closed because no host can reach their `Padding`.

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| ERR-42 | AvatarGroup ignores Padding in hit geometry | holds | defect | win32ui | S | Latent. `AvatarGroup.OnPaintContent` translates by `contentArea.X/Y + SlotBounds(i)`, but `AvatarAt` tests `SlotBounds(i)` from 0,0. Change: subtract the content origin in `AvatarAt`, wrap `MeasureOverride` in `InflateByBoxInsets`, one test |
| ERR-43 | CascadeLevelRows ignores Padding | holds | close | win32ui | S | `internal sealed`, created only by `CascadeOverlay` (two sites), which never sets Padding; no host can reach it. If ever needed: row index from `y - origin.Y`, `IsChevronZone` from the content right edge |
| ERR-44 | CodeDisplay InnerBox and caret mapping ignore Padding | partly | defect | win32ui | S | Latent. After the first paint, input reads `_contentRect`, which `UpdateLayout(contentArea)` sets from the padded content box, so caret mapping already follows Padding. Still wrong: `InnerBox()` (pre-paint fallback in `EnsureInputLayout`) uses a fixed `BorderW` even when `ShowBorder` is false, and `MeasureOverride` adds `BorderW * 2` without Padding. Change: InnerBox from the content-box helper, `InflateByBoxInsets` in measure, `RequestHostLayout()` in the `ShowBorder` setter (spec 4) |
| ERR-45 | ColorPickerParts (spectrum, hue, alpha) map pointer from 0..Width | holds | defect | win32ui | M | Latent. `ColorSpectrum.ContentAreaForPointer()` is `(0,0,Width,Height)`; `HueSlider.UpdateFromX` and `AlphaSlider.UpdateFromX` use `Width`; all three paint inside `contentArea`. Three classes, three measures, plus the swatch whose `BorderWidth = _active ? 2f : 1f` needs `RequestHostLayout()` per spec 4 |
| ERR-46 | ImageView pan and zoom anchor use Width/Height | partly | defect | win32ui | S | Latent. Pixel picking already uses `_paintedRect` (computed from `contentArea`), so it is padding-aware. Only `ZoomByAtWindowPoint` (`x - Width / 2f`) and `CanPan` (`ImageFit.Compute(..., Width, Height)`) ignore the content box |
| ERR-47 | ListBox RowContentRect builds rows from border and Width | holds | defect | win32ui | M | Latent, consistent rather than misaligned: paint, `ItemIndexAt`, `HostedContentRect`, `RowEditor` and the scrollbar strip all derive from `RowContentRect` (`border + fillInset`, `Width - ...`), so Padding has no effect at all. Change touches every derived site plus `ViewHeight` and measure; several tests |
| ERR-48 | MenuItemsView paints and hit-tests from 0,0 | holds | close | win32ui | S | `internal sealed`, owned by the menu popup, which sets no Padding; `VerticalPad` is its own built-in inset. No host can reach it |
| ERR-49 | Pagination hover is x / stride from 0 | holds | defect | win32ui | S | Latent. Paint starts at `contentArea.X`; `Pagination.OnMouseMove` computes `x / stride`. Change: subtract the origin there and in the press path, measure with `InflateByBoxInsets` |
| ERR-50 | SegmentedControl paints from 0,0; hit is x / (Width / count) | holds | defect | win32ui | S | Latent. `OnPaintContent` calls `PaintSegments(ctx, contentArea.Width, contentArea.Height)` without the origin, so paint itself is also off; hover and press use `Width / _items.Count` (and `Height` when vertical). Change: translate paint by the origin, hit from the content box, measure |
| ERR-51 | SegmentedDateTimeField paints BuildRuns(contentArea.X), hit-tests BuildRuns(0) | holds | defect | win32ui | S | Latent: the field has no box style of its own (the border lives on the `DateInput` wrapper), so `contentArea.X` is 0 today. Change: `OnMouseDown`, `SegmentRectForTest` and measure use the content origin |
| ERR-52 | Slider maps ThumbInset..Width-ThumbInset | holds | defect | win32ui | S | Latent. Paint uses `contentArea.X + ThumbInset`; `UpdateValueFromPoint` uses `ThumbInset..Width - ThumbInset` (and the vertical equivalent). Change: map within the content box; measure already reserves bubble room, add insets |
| ERR-53 | Textarea CharIndexFromPoint and RepositionEditInWindow use (0,0,Width,Height) | holds | defect | win32ui | M | Latent. Five sites build `new Rectangle(0, 0, Width, Height)` (`CharIndexFromPoint`, `RepositionEditInWindow`, selection and caret helpers) while paint uses `contentArea`; the native EDIT child's position follows `RepositionEditInWindow`, so a live-window check is needed |
| ERR-54 | ToggleSwitch InSwitchArea is 0 <= x < TrackWidth | holds | defect | win32ui | S | Latent. Paint starts at `contentArea.X`; `ToggleSwitch.InSwitchArea` (comment: "no border/padding") tests from 0. Change: offset by the content origin, one test |
| ERR-55 | Surfaces demo rail-flyout state captures nothing (headless harness renders no popup) | holds | close | tooling | S | `ImageEditorSurfacesDemo` "rail-flyout" right-clicks a rail slot and sets `_popupOpened`; popups are separate HWNDs that `Window.CaptureClient` never renders. The flyout was verified by driving the demo (register row 1, 2026-10-17: right-click, long press, hover, pick). The state still serves live driving |
| ERR-56 | Capture runs differ by hover highlight and Busy spinner phase | holds | own-spec | tooling | M | No pointer parking and no spinner-phase freeze in `samples/Darkraise.Win32UIDemo/CaptureHarness.cs`, `ShowcaseCaptureHarness.cs` or `tools/capture.sh`. Ruled into the next capture-diff programme; freezing the phase needs a clock seam in Win32UI |
| ERR-69 | FrameAnalysisTests.BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget fails locally (63-76 ms vs 2 ms) | holds | owner | tests | S | `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTests.cs`: gated only by `[Trait("Category","Timing")]` and a Debug skip; no reference-machine check and no non-parallel collection. Spec 6.1's worker fallback was never built (`ViewportFramePump.Analyse` calls `FrameAnalyzer.Analyze` synchronously). The test side (S) is bounded; the budget and fallback need the owner's reference-machine ruling. See "Row 69 findings" |

## Consumer-options register (docs/superpowers/registers/2026-10-13-editor-consumer-options.md), row 8

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| ECO-8 | Canvas pixels never appear in a demo capture (CaptureClient has no render target manager) | holds | own-spec | editor | M | `Window.CaptureClient` builds `new Direct2DDrawingContext(dcRt, dcDeviceContext, renderTargetManager: null)` on purpose, so retained bitmaps cannot outlive the DC target. `CanvasControl.PaintViewportContent` then either skips (a live-owned `_bitmap` fails `CanDrawRetainedBitmap`) or catches `NotSupportedException` from `CreateRetainedBitmap` and returns; because `RequestFullFrame()` is only called after a successful allocation, a capture-only run never even requests a frame. A fix needs a design choice: keep a CPU copy of the last presented frame (about 8 MB at 1080p) and draw it through `IDrawingContext.DrawImageData` when the context cannot draw the retained bitmap, plus a harness wait until a frame has arrived. Not a user-facing defect (live paint is unaffected) |

### Defects worth attention

- ER-P-T50-b (win32ui and editor, M): if a user right-presses an adjustment tile, a preset thumbnail or a rail slot, drags off and releases elsewhere, the menu or flyout still opens, because `InputRouter.HandleMouseUp` hands the release to the armed control and none of the three `OnMouseUp` handlers checks the release point. The fix belongs in the router.
- ER-D-T17-a (editor, S): in Develop, View > Layers (or toggling History while a layout restricts it away) changes nothing on screen but quietly persists the hidden tab as active, because `ToggleTab` in `ImageEditorWorkspace` ignores the tab restriction. Leaving Develop then shows a tab the user never picked.
- ER-D-T83-a / ER-D-T91-a (engine, S): after a quick Ctrl+D followed by a new selection, the old marching ants can stay on screen. `SelectionVersion.Next` (GlobalSelectionCommands.cs) restarts at 1 when nothing is active, and `AntsModel.Sync` treats an equal version as unchanged when the pump coalesced away the no-selection frame. The fix is a monotonic per-document counter.
- ER-D-T44-a (win32ui, S, latent): `UniformGridLayout.Arrange` stretches a child that has an explicit Height to the full cell, which breaks the explicit-size contract for any host that arranges the grid taller than its measure.
- ER-D-T18 (win32ui, S, latent): `TextBox.TabMovesFocus` ignores `WantsShiftTabKey`, so a host subclass that keeps Tab but yields Shift+Tab has Shift+Tab swallowed by the EDIT.
- ERR-42 to ERR-54 (win32ui, eleven public controls, mostly S, latent): a host that sets `Padding` on AvatarGroup, CodeDisplay (pre-paint only), the colour picker parts, ImageView (zoom anchor), ListBox, Pagination, SegmentedControl, SegmentedDateTimeField, Slider, Textarea or ToggleSwitch gets presses that miss the painted geometry or no padding at all. No consumer does this today, and a shared local content-box helper in `Control` should come first.
- Adjacent, outside the listed items (found while reading, not register rows): Breadcrumb has the same Padding hit-geometry bug (`SlotAt` and `Activate` use `ComputeSlots(Width)` from x = 0) but is missing from rows 42 to 54. In single-selection mode FilterChipGroup recomputes its one tab stop only on add, remove or select, so disabling the tab-stop chip leaves the group unreachable by Tab (M). The `Collapsible.HeaderSummaryContent` setter restores `IsHitTestTransparent` on a replaced control but leaves its `IsHitTestVisible` false.

### Row 69 findings

`BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget` (tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisTests.cs) has only two gates. It carries `[Trait("Category", "Timing")]`, which ci.yml, publish.yml and portable-tests.yml exclude but `tools/test.sh` does not by default. It also skips when the editor assembly is JIT-unoptimised (Debug). It has no reference-hardware check: the benchmark harness's `HardwareFingerprint.Matches` against `targets/imaging-benchmarks.json` (Ryzen 7 5800X or Core i7-12700, 32 GB, build 22631+) lives in `Darkraise.Imaging.Benchmarks`, which the editor tests do not reference. Unlike the Win32UI `LayoutTiming` tests, it is not in a `DisableParallelization` collection either. Since `tools/test.sh` runs the editor in Release by default, every local editor run executes it while xUnit runs the other Canvas classes in parallel in the same process. `FrameAnalyzer.Bin` has not changed since a1d8793d (2026-10-15), whose commit message records 4.15 ms best of nine; Task 70 recorded 4.18 ms. So this machine misses 2 ms even in isolation. The jump to 63-76 ms comes with no code or build-configuration change (Directory.Build.props, the test csproj and tools/test.sh are untouched since 2026-10-13). CPU contention from the parallel Canvas classes, or machine state, is the likely cause, but this is unverified because the test was not run. Spec 6.1 (docs/superpowers/specs/2026-10-14-editor-redesign-design.md) says: "if the budget cannot be met, the task moves analysis to a copy of the surviving frame on a dedicated worker and says so in its report." That fallback was never built: `ViewportFramePump.Analyse` still calls `FrameAnalyzer.Analyze` synchronously on the render lane. Two things are bounded and can be done now: putting the test in a non-parallel collection, then re-measuring it alone with `tools/test.sh --project editor FrameAnalysis` to separate contention from a real regression. The decision itself is the owner's: measure on the reference machine, then rule on the budget or schedule the worker fallback.

---

## Triage D: imaging programme, imaging step 4, cross-platform registers

Checked against master 9d96bd35 on 2026-10-18, read-only (no build, no test run). "Fixed" for a build or CI
claim rests on the register's recorded run, not a new one. Rows 9, 10, 11, 48 and 151 are not ruled; their
facts are in the section "Big items" below.

Not counted: the modder rows 12, 26, 28, 63, 86, 145 and 147 are in state n/a (the owner closed them on
2026-10-17, saying modder work is not tracked here). They are out-of-scope if anyone reopens them.

## docs/superpowers/registers/2026-10-05-imaging-programme.md

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| IP-45 | Encoding on the codec plug-in seam | holds | close | engine | M | D-MA5 rejected it as approach B because no host needs it (YAGNI). The modder encodes through IExportPort.FlattenToRgba8Async and DfpSaveOptions.WriteFlattened |
| IP-50-1 | Task 5 report summarised its RED/GREEN evidence | holds | close | docs | - | Process note with no code effect |
| IP-50-2 | Brief line numbers went stale | holds | close | docs | - | Process note |
| IP-50-3 | csharpier hit a transient file lock | holds | close | tooling | - | One-off; nothing to fix |
| IP-50-4 | darkfoto shows untracked .superpowers/brainstorm and handoff | - | out-of-scope | - | - | darkfoto working tree |
| IP-50-5 | Task 2 csproj item unformatted | fixed | close | tooling | - | Fixed in 9ab66147 (per register) |

## docs/superpowers/registers/2026-10-08-imaging-step4.md

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| IS4-6 | imaging-bench takes --force-gate, dfverify bench takes --gate | holds | tidy | tooling | S | Renaming the flags is cross-repo and not worth doing. What is worth fixing: tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs drops every argument that starts with "--" from the row list and only checks for --force-gate, so `imaging-bench bench --gate` silently skips gating. Reject unknown flags |
| IS4-7 | No automated test for imaging-bench's Main | holds | close | tests | S | Program.Main is a thin wrapper. The harness it calls is covered by BenchmarkHarnessRowsTests and ImagingBenchmarksTests, and Main was exercised live (rows exit 0, a bare call prints usage and exits 2) |

## docs/superpowers/registers/2026-10-09-cross-platform.md

### Rows 9 to 102 and 137 to 157

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| XP-9 | Dedupe Win32 declarations and the two TrayIcon classes | holds | spec (big item) | win32ui | L | See "Big items" |
| XP-10 | Managed JPEG/TIFF codecs | holds | spec (big item) | engine | XL | See "Big items" |
| XP-11 | Non-Windows text backend (CoreText first) | holds | spec (big item) | engine | L | See "Big items" |
| XP-20-1 | Moved files lost their UTF-8 BOM | holds | close | win32ui | - | Most files have no BOM either: of the tracked src/*.cs files, 2,028 start without one and 222 with one. .editorconfig sets no charset |
| XP-20-2 | csharpier reformatted 78 lines in 16 moved files | holds | close | tooling | - | That is the formatter's own output, with no behaviour change |
| XP-21-1 | portable-tests.yml has no timeout-minutes | holds | tidy | ci | S | Neither the job nor the test step in .github/workflows/portable-tests.yml has a timeout. The ci.yml and publish.yml core steps now pass `--timeout 3600`, so the ruling's premise ("matches the existing workflows") no longer holds. A hung run would burn up to 6 hours of Ubuntu and macOS runner time |
| XP-21-2 | No actionlint on this machine | holds | close | tooling | - | A machine tooling fact, not repository work |
| XP-22 | CHANGELOG CrashDump bullet wider than its neighbours | holds | tidy | docs | S | CHANGELOG.md:86 is 133 columns. Lines 23 (160), 94 (137), 310 (151) and 451 (140) are also past 130. Fix together with XP-135-m1 |
| XP-23-1 | Task reports quoted summaries instead of raw output | holds | close | docs | - | Process note; the controller re-verified every claim |
| XP-23-2 | Brief sweep 6 did not parse in Git Bash | holds | close | tooling | - | Process note |
| XP-34-1 | One JPEG decode parses the file four times | holds | close | win32ui | M | WindowsImageCodecs.Decode calls DecodeToSink, ReadBlocks, HasAnyBlocks and ExtractMetadataCarrier, each over the file. The measured cost is +2.1% and the gated open.jpeg24 row passes |
| XP-34-2 | TileRasterSink.Begin rents an unused band buffer on the WIC fast path | holds | tidy | engine | S | src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.cs Begin always rents `_stride * BandRows` from ArrayPool, even when WriteRows takes the direct path. Renting lazily fixes it. The buffer is pooled, so the cost is small |
| XP-34-3 | open.jpeg24 worst case rose 13.9% while the median rose 2.1% | holds | close | engine | - | A measurement note; the gated row passes |
| XP-34-4 | One DirectWrite factory per text layout | holds | close | win32ui | S | Deliberate: the DirectWriteTextLayout constructor calls CreateFactory(Shared) so that no factory is used from two threads (the comment says so). A shared factory reuses the process-wide font cache |
| XP-35-1 | ExportServiceAdapter._disposed guards nothing | holds | tidy | engine | S | src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs Dispose only flips the flag. It is kept for a darkfoto reflection test, so removing it needs a darkfoto change too |
| XP-35-2 | Spec says a refused text edit returns a failure; the engine throws NotSupportedException | holds | tidy | engine | S | The throw is at Document.cs:1206. The editor catches it by matching the message text "EngineOptions.Text" in DocumentTextAdapters.cs:68 and TypeToolController.cs:251, which is brittle. Either correct the spec or add a typed exception |
| XP-35-3 | darkfoto's WithNativeCodecs() now also selects text and font backends | - | out-of-scope | - | - | darkfoto naming |
| XP-41 | IoErrors.Classify masks only the low 16 bits and ignores the facility | holds | close | engine | S | src/Darkraise/Imaging/Formats/IoErrors.cs uses `(hResult & 0xFFFF)`. No IOException HResult outside the 0x8007 facility lands on 0x20, 0x21, 0x27 or 0x70 in practice. This is plan contract C3 |
| XP-42 | SessionLock's // block and its remarks lack a cross-reference | holds | tidy | engine | S | src/Darkraise/Imaging/Recovery/SessionLock.cs lines 5-20: the // block says IsDead is authoritative, and the remarks say it is not on Unix without flock |
| XP-44 | A PLTE of invalid length is fatal even for colour types without a palette | holds | close | engine | S | Plan-mandated and pinned by a test. The WIC parity run found no repository file that differs |
| XP-47 | Unchecked width*bpp and stride*band arithmetic in the PNG and BMP decoders | holds | close | engine | S | sink.Begin enforces DocumentLimits (32,768 per axis, 200M pixels) before any of this arithmetic runs, and PngDecoder.DecodeInterlaced allocates with `checked(...)` |
| XP-48 | Interlaced PNG decode allocates the whole image | holds | spec (big item) | engine | M | See "Big items" |
| XP-50-1 | PngEncoder determinism proven in-process only | holds | close | engine | - | The bytes depend on the runtime's zlib by nature; the plan header records this |
| XP-50-2 | WriteChunk copies type and data per chunk for the CRC | holds | tidy | engine | S | PngEncoder.WriteChunk allocates `new byte[4 + data.Length]` for every IDAT chunk. An incremental Crc32 over type, then data, avoids the copy |
| XP-50-3 | Bgra16 round-trip test lacks a Size assertion | holds | test-gap | tests | S | PngEncoderTests.Encode_Bgra16_DecodesBackToTheSamePixels has none; its Bgra8 sibling asserts `sink.Size` |
| XP-51-3 | PNG/WIC parity Difference ignores EXIF, XMP and orientation | holds | test-gap | tests | M | PngWicParityTests.Difference compares only format, size, pixels and ICC. This needs a WIC-side metadata read for PNG; WicDecoder.DecodeToSink returns none |
| XP-55 | WicEncodeTests 'png' and 'bmp' rows test managed encode | holds | tidy | tests | S | WicEncodeTests.Encode_Then_Decode_IsLossless_ForLosslessFormats encodes with PngEncoder and BmpBuilder, so its name overstates what it tests |
| XP-56 | Whole-solution build prints 471 warnings | fixed | close | ci | - | All projects are strict now. Rows 91 and 106 record 0 non-sample warnings and the 13 AOT warnings removed (not rebuilt here) |
| XP-59 | EDQUOT not classified as disk-full on Unix | holds | defect | engine | S | IoErrors.Classify's Unix branch recognises only ENOSPC (28). EDQUOT (122 on Linux, 69 on macOS) falls to IoFailure.Other, so a Linux or macOS host using the packed core gets a generic IOException instead of the disk-full report when it saves to a home directory that is over quota. Add both errno values to the table and to IoErrorsTests |
| XP-60 | One portable test may round differently on arm64 | fixed | close | ci | - | The core job passed on macos-latest in run 38390384240 (row 37) |
| XP-61 | PNG eXIf never reaches JPEG or TIFF exports | holds | close | engine | - | The 2026-10-13 triage ruled it YAGNI: no consumer needs it |
| XP-62-1 | acceptance.md does not name the baseline commit | holds | close | docs | - | Process note |
| XP-62-2 | Timing-harness Program.cs was line-wrapped by the formatter | holds | close | tooling | - | Process note |
| XP-72 | FunctionCallExpression.EvaluateNot returns object | holds | tidy | core | S | src/Darkraise/Text/Html/XPath/Expressions/FunctionCallExpression.cs:265 returns object, while EvaluateBoolean returns bool |
| XP-73 | csharpier skips files under .worktrees/ | holds | close | tooling | - | A recorded tooling gotcha with a known workaround (`--ignore-path` with an empty file) |
| XP-74 | Spec 2 reports paraphrased RED output | holds | close | docs | - | Process note |
| XP-75 | Remove the xUnit1051 suppression | holds | close | tests | - | Owner ruling 2026-10-10: the suppression stays because the tests are short |
| XP-85 | MessageLoop.ResetForTest comment says never-initialized | holds | tidy | win32ui | S | src/Darkraise.Win32UI/Core/MessageLoop.cs:107-113 resets only `_uiThreadId` and `_stopped`; the dispatcher HWND and the SynchronizationContext survive |
| XP-92-1 | Coord.ToString uses the current culture | partly | tidy | automation | S | Coord.cs:58: the Absolute and default cases now use the invariant culture, but Fraction (`{_fraction:F2}f`) and Reverse still interpolate with the current one, giving "0,50f" under de-DE. Nothing parses the result |
| XP-92-2 | Stale prose naming Single and Stack | holds | tidy | win32ui | S | "Single mode" in DataGrid.Selection.cs:350, TreeView.Selection.cs:5, FileBrowserView.cs:257, :304 and :1337, and Calendar.cs:209 and :1383. "Stack" in Inline.cs:16, Card.cs:392, ThemeTokens.cs:259 and GraphObjectToolbar.cs:17. The enums are now One and the class is StackPanel |
| XP-92-3 | Test names use old type names | holds | tidy | tests | S | WinEventHookTests.WinEventArgs_* (3 tests), FileWatcherTests.FileWatchEventArgs_Properties, MouseTests.ClickEx_X1_UsesTheXButtonData |
| XP-92-4 | AdornedInput ThemeExempt text | holds | tidy | win32ui | S | AdornedInput.ApplyAffixInset's attribute names `_input.InnerTextPadding`; the code reads the static `TextBox.InnerTextPadding` |
| XP-92-5 | Animate.ApplyAnimationPostEffects is empty with no callers | holds | tidy | win32ui | S | Animate.cs:128. Delete it |
| XP-92-6 | TokenGalleryDemos rows ignore their lambda parameter | holds | tidy | win32ui | S | samples/Darkraise.Win32UIDemo/Demos/TokenGalleryDemos.cs:222-225 use `t => ThemeTokens.Scrim*` |
| XP-92-7 | RegistryHelperCultureTests has no Collection | holds | close | tests | - | It needs none: TestCulture.RunUnderGerman sets only the current thread's culture, and the test uses a fresh GUID registry key |
| XP-92-8 | BindableInt has no culture test | holds | test-gap | tests | S | DramlSetter.BindableInt converts with the invariant culture, but no test runs it under de-DE (its siblings have one) |
| XP-92-9 | Two long doc crefs | cannot-tell | tidy | win32ui | S | The item does not name the lines. Long summary lines still exist, for example ThemeTokens.cs:300 and AdornedInput.cs:95 |
| XP-92-10 | LayoutOrderRepair.Apply has no summary | holds | tidy | win32ui | S | src/Darkraise.Win32UI/Layout/Graph/LayoutOrderRepair.cs: the class has a summary, the public Apply<TKey> has none |
| XP-92-11 | ModalDialogTests dialog locals not disposed | holds | tidy | tests | S | ModalDialogTests.cs:76, 93, 122, 136 and 144 create `var dialog = new ModalDialog` without `using` |
| XP-94 | ToleranceGateTests needs tolerances.json on origin/master | fixed | close | ci | - | Self-healed: `git cat-file` finds tests/assets/verification/tolerances.json on origin/master (a4b1e1f2) |
| XP-95-1 | Rename Darkraise.Imaging.Testing.RectI | holds | tidy | tests | M | tests/Darkraise.Imaging.Testing/ImageCompare.cs:3 shadows Primitives/Geometry.cs:9. It is public and darkfoto's dfverify uses it, so this is a cross-repo change |
| XP-95-2 | Delete the redundant PortableAttribute and its 20 uses | holds | tidy | tests | S | tests/Darkraise.Tests/Imaging/PortableAttribute.cs. Its comment ("the portable CI job runs exactly the tests that carry this trait") is now false: portable-tests.yml filters out only Timing and Corpus |
| XP-95-3 | Consider moving WindowsImagingAssemblyTests | holds | close | tests | - | Win32UI has no other architecture-test folder to move it next to, and the item only says "consider" |
| XP-95-4 | Take the two DCP corpus files out of LFS | holds | test-gap | ci | M | `git lfs ls-files` lists both .dcp files, and .gitattributes puts corpus/** in LFS, so the Develop corpus tests are skipped on Ubuntu and macOS. Row 20's caveat applies: Adobe's redistribution terms are unconfirmed |
| XP-95-5 | Delete the editor tests' TestRecoveryRootInitializer indirection | holds | tidy | tests | S | tests/Darkraise.Imaging.Editor.Tests/TestRecoveryRootInitializer.cs: RecoveryRootVariable only forwards TestRecoveryRoot.Variable |
| XP-96 | darkfoto text left odd by the framework merge | - | out-of-scope | - | - | darkfoto session |
| XP-102 | darkfoto AssemblyRefInspectorTests and props comment | - | out-of-scope | - | - | darkfoto session |
| XP-138-1 | SettingsStore.ResolvedPath doc says null until loaded | holds | tidy | core | S | src/Darkraise/Settings/SettingsStore.cs:73-90: the getter calls EnsureLoaded, so it never returns null once it has been read |
| XP-138-2 | EnsureLoaded reads _document lock-free (ARM64 theory) | holds | close | core | S | `_resolvedPath` is written before `_document` is published, and .NET's memory model gives reference stores release semantics, ARM64 included. SaveCore reads under `_sync`. A Volatile.Read would document the intent but fixes nothing observed |
| XP-141 | Open context menu not closed at application exit | holds | defect | win32ui | S | MenuPopup is an ownerless WS_POPUP (MenuPopup.GetWindowStyle). Window's WM_DESTROY (Window.cs:1617) does not close it, and CloseAll is called only from ContextMenu.Close, Menu and TabControl. When a window is closed by code or Alt+F4 while its menu is open, the popup stays on screen holding mouse capture until a click. In a process that outlives the window (a tray app, or a multi-window host such as the modder) its HWND and Direct2D resources leak |
| XP-142 | Row 76 remainder: reduce the test count | holds | close | tests | - | Owner ruling 2026-10-13: stop after the speed fix |
| XP-151 | MenuPopup taller than the work area | holds | spec (big item) | win32ui | M | See "Big items" |
| XP-155-1 | HandleEnter sets _lastInputWasKeyboard redundantly | holds | tidy | win32ui | S | InputRouter.HandleEnter (InputRouter.cs:553); HandleKeyDown has already set it |
| XP-155-2 | WithNothingFocused test ignores HandleKeyDown's return value | holds | test-gap | tests | S | DialogKeyScopeTests.cs:74 discards the result of `router.HandleKeyDown(key)` |
| XP-156-1 | SwallowsEnterChar's Submitted fallback lacks a comment | holds | tidy | win32ui | S | TextBox.cs:630-631 |
| XP-156-2 | No test pins the Ctrl+Enter line-feed WM_CHAR swallow | partly | test-gap | tests | S | TextBoxEnterForwardingTests checks the TakePendingEnterCharSwallow flag but never drives the 0x0A WM_CHAR branch of EditSubclassProc (TextBox.cs:233) |
| XP-157-1 | Full win32ui run reports one skip without naming it | partly | tidy | tooling | S | The skip is ContainerDisposalTests.RepeatedAttachAndRemove_DoesNotLeakMemory, a memory-leak test parked as "flaky under parallel suite, tracked in Phase 8 cleanup". tools/test.sh prints failures only, so skipped tests are never named. A long-parked leak test is itself a test gap |
| XP-157-2 | Router dialog-key tests use generic probes | holds | test-gap | tests | M | DialogKeyScopeTests uses KeyProbe and ProbeWindow; no test uses a real Drawer or Popover |

### Rows 113 to 136: spec 6 sweep leftovers (from the sweep ledger)

Sub-item suffixes: m = minor, p = parked, d = discovered.

| ID | Item (short) | Status | Disposition | Area | Size | Evidence / reason |
|---|---|---|---|---|---|---|
| XP-113-m1 | UiThreadWatchdog LongActivityOutsideAnyDispatch flake | fixed | close | tests | - | Row 83: 32cb77e (30 s wait) and 58b4689 (the class joins the MessageLoop collection) |
| XP-113-d1 | Release bin chain deeper than the Windows path limit | holds | close | tooling | - | A one-off cleanup of stale output |
| XP-113-d2 | Watchdog flake (same as m1) | fixed | close | tests | - | Duplicate of XP-113-m1 |
| XP-114-m1 | QuestBytes is IDisposable but never disposed | holds | close | tests | - | A test-only MemoryStream helper; nothing leaks |
| XP-114-d1 | 4 xUnit2031 sites missing from the inventory | fixed | close | tests | - | Fixed in Task 3 |
| XP-115-m1 | UiThreadWatchdog ActivityLabel flake | fixed | close | tests | - | Row 83 |
| XP-116-m1 | TabCollectionTests Assert.Single no longer asserts Count | holds | test-gap | tests | S | TabCollectionTests.cs:17 and :41 now count through the enumerator, so the Count property is never asserted |
| XP-116-m2 | Assert.All reports only the first failing command | holds | close | tests | - | The claim is wrong: xUnit's Assert.All collects every failing item. The line is now CodeDisplayCommandDispatchTests.cs:375 |
| XP-116-m3 | new IntPtr(0xC0380001L) would throw on 32-bit | holds | close | tests | - | The test projects run 64-bit only |
| XP-116-d1 | 20 strict errors not in the inventory | fixed | close | tests | - | Fixed in Task 7 |
| XP-116-d2 | Brief named eight CA1711 markers, ten renamed | fixed | close | tests | - | Process note |
| XP-117-m1 | PngRowConverter does not reject a negative width | holds | close | engine | - | Internal, and every caller passes a header width of at least 1; the loops do nothing for a negative width (PngRowConverter.Convert) |
| XP-117-d1 | sdd-workspace refused to run from the lane worktree | holds | close | tooling | - | Process note |
| XP-118-m1 | No after-dispose assertion for Rasterize | holds | test-gap | tests | S | The after-dispose fact in DirectWriteTextBackendTests covers six members but not `Rasterize(in ContentRasterRequest)` |
| XP-118-m2 | WindowsImageCodecs._disposed is a plain bool | holds | close | win32ui | - | Matches the brief; Dispose is not documented as thread-safe |
| XP-118-m3 | WBUILD prints IL2026/IL3050 from the samples | fixed | close | ci | - | Row 106 moved the samples to RunAot |
| XP-118-d1 | Brief's filter text matched 0 tests | holds | close | docs | - | Process note |
| XP-119-m1 | `tools/test.sh --project "core,"` passes silently | holds | tidy | tooling | S | tools/test.sh:50 uses `IFS=',' read -r -a`, which drops a trailing empty field. So "core," runs core while "core,,win32ui" is rejected, which is inconsistent. Nothing runs that was not named |
| XP-119-d1 | Implementer halved two backslashes | fixed | close | tooling | - | Restored in the fix round |
| XP-120-m1 | No test for a wrong Adler-32 with intact data | holds | test-gap | tests | S | PngChunkReader.EndsWithAdler32Of is tested only by truncation (Read_AnIccChunkMissingItsChecksum_IsNoProfile) |
| XP-120-m2 | Encoder exception tests assert the type, not ParamName | holds | test-gap | tests | S | PngEncoder and DibV5 refusal tests |
| XP-120-p1 | cv-11-1: parity walk may miss LFS corpus PNGs | holds | close | tests | - | There are no PNGs in the LFS corpus (`git ls-files` finds none under corpus/), so the walk covers every PNG in the repository |
| XP-121-m1 | Report summarised the WTEST outputs | holds | close | docs | - | Process note |
| XP-121-m2 | Fully qualified Darkraise.Win32UI.Imaging.Wic.ContainerFormatJpeg | holds | tidy | tests | S | WindowsImageCodecsTests.cs:110, though `using Darkraise.Win32UI.Imaging` is present. `Wic` is a class in that namespace and also a folder name, so check for an ambiguity before shortening it |
| XP-121-p1 | cv-12-1: mutation results only in the report | holds | close | docs | - | Process note |
| XP-121-p2 | cv-12-2: filter text Imaging.Tests.Windows | holds | close | docs | - | Matches the real namespace |
| XP-122-m1 | Dispose_FromTheScriptsOwnBody_Returns misses a throwing Dispose | holds | test-gap | tests | S | ScriptBaseDisposeTests.cs:142-151 lacks `Assert.Null(script.BodyFailure)`; its sibling at :81 has it |
| XP-122-m2 | ExitScript_AfterDispose test never red, no mutation run | cannot-tell | test-gap | tests | S | Whether it can fail is unknown without a mutation run |
| XP-122-m3a | Logger recreated after teardown | fixed | close | automation | - | Row 107: ScriptBase.Logger returns ScriptLogger.CreateSilent once `_loggerReleased` is set (ScriptBase.cs:117) |
| XP-122-m3b | Stale _bodyThreadId never reset | fixed | close | automation | - | ScriptBase.cs:264 resets it to -1 in the body's finally |
| XP-122-m3c | Ctrl+X runs ExitScript on the trigger thread; TriggerManager.Stop self-joins for 5 s | fixed | close | automation | - | Row 108: TriggerManager.Stop joins only when `thread != Thread.CurrentThread` (TriggerManager.cs:158). ScriptBase's Ctrl+X runs on the thread pool (UseThreadPool defaults to true) |
| XP-122-d1 | Logger recreated when a body outlives TeardownWait | fixed | close | automation | - | Same fix as XP-122-m3a |
| XP-122-d2 | Dispose test uses a Thread instead of Task.Run | holds | close | tests | - | Justified, because xUnit1031 is an error |
| XP-123-m1 | WBUILD rebuild after the mutation revert not shown | holds | close | docs | - | Process note |
| XP-124-p1 | cv-16-1: CBUILD and CTEST only in the report | holds | close | docs | - | Process note; the wave check built the tree |
| XP-125-m1 | Report summarises the mutation outputs | holds | close | docs | - | Process note |
| XP-125-m2 | csharpier ran after the last test run | holds | close | tooling | - | Whitespace only |
| XP-125-p1 | cv-17-1: PNG bytes known only from the report | holds | close | docs | - | Task 28's suite run repeated it |
| XP-125-p2 | cv-17-2: possible orphaned using | holds | close | tests | - | The ruling found no orphan |
| XP-125-d1 | Row 51's metadata part left open | holds | close | tests | - | Duplicate of XP-51-3 |
| XP-126-m1 | Report summarises the mutation outputs | holds | close | docs | - | Process note |
| XP-126-m2 | Use a using alias for Primitives.RectI | holds | tidy | tests | S | TextBackendThreadingTests; this goes away with XP-95-1 |
| XP-126-p1 | cv-18-1: commit subject is 57 characters | holds | close | docs | - | Cosmetic, and already in history |
| XP-126-d1 | Brief expected nine tests, eight is right | holds | close | docs | - | Process note |
| XP-126-d2 | Six paths create a text layout after the build | holds | close | docs | - | A confirmation, not an issue |
| XP-127-m1 | Hand-formatted result lines in the report | holds | close | docs | - | Process note |
| XP-127-m2 | csharpier ran after the last test run | holds | close | tooling | - | Whitespace only |
| XP-127-m3 | LastEstimateBytes is public mutable state | holds | close | tests | - | It is `{ get; private set; }` (ExportEstimateLatencyBenchRow.cs:27); only BenchmarkHarnessRowsTests reads it |
| XP-127-p1 | cv-19-1: medians known only from the report | holds | close | docs | - | The target gates only on the reference machine |
| XP-127-p2 | cv-19-2: BenchSample init-only Worst | holds | close | tests | - | Settled by the ruling |
| XP-128-m1 | Bpc16 0x7F7F assertion has no recorded red run | holds | close | tests | - | An exact-equality assertion on the 16-bit export cannot pass vacuously |
| XP-128-m2 | DfpWriterTests probes one transparent pixel | holds | test-gap | tests | S | Only Pixel8At(60, 60) checks the transparent region |
| XP-128-p1 | cv-20-1: only tile (0,0) painted | holds | close | tests | - | Confirmed against TestDocs.TwoLayerRgb8 |
| XP-128-p2 | cv-20-2: mutation outputs summarised | holds | close | docs | - | Process note |
| XP-129-m1 | AssertRect helper sits between test methods | holds | tidy | tests | S | FakeTextBackendTests |
| XP-129-m2 | Extra Assert.Equal(2, rects.Length) guard | holds | close | tests | - | A harmless strengthening |
| XP-129-p1 | cv-21-1: mutation runs known only from the report | holds | close | docs | - | Process note |
| XP-129-d1 | Floating-point last-digit differences | holds | close | tests | - | Handled by comparing at precision 9 |
| XP-130-m1 | FaultChannelIsolationTests arms an unscoped recovery fault | fixed | close | tests | - | Row 110: all four facts in tests/Darkraise.Tests/Imaging/Formats/FaultChannelIsolationTests.cs scope their faults |
| XP-130-m2 | Report summarises the five runs | holds | close | docs | - | Process note |
| XP-130-p1 | cv-22-1: runs summarised | holds | close | docs | - | Process note |
| XP-130-p2 | cv-22-2: the scoped save fault lost its cross-channel check | fixed | close | tests | - | Row 110 restored it with ARecoverySnapshot_DoesNotTake_ASaveFaultScopedToItsStore |
| XP-130-d1 | The win32ui build printed only the sample IL warnings | fixed | close | ci | - | Row 106 |
| XP-131-m1 | open.png24 timed runs share one engine | holds | close | engine | - | Brief-mandated, and mirrors the sibling rows |
| XP-131-m2 | ExportPng24BenchRow never closes the opened document | holds | close | engine | - | Benchmark-only; the engine's DisposeAsync in the finally block releases the document |
| XP-131-m3 | Report summarises the red and green runs | holds | close | docs | - | Process note |
| XP-131-p1 | cv-23-1: SyntheticPng24 not in the diff | holds | close | tests | - | The ruling found no gap |
| XP-131-p2 | cv-23-2: targets scaled on non-reference hardware | holds | close | engine | - | A one-line JSON change if wrong |
| XP-132-m1 | js-yaml result claimed, not quoted | holds | close | docs | - | Process note |
| XP-132-p1 | cv-24-1: YAML check not verifiable from the diff | holds | close | ci | - | The workflows have run since |
| XP-133-m1 | Report text above the fix round still summarises | holds | close | docs | - | Process note |
| XP-133-m2 | Concurrency mutations don't say which run went red | holds | close | docs | - | Process note |
| XP-134-m1 | Red output elides part of the id list | holds | close | docs | - | Process note (darkfoto task) |
| XP-134-m2 | build-server shutdown not shown | holds | close | docs | - | The controller found no leftover process |
| XP-134-p1 | cv-26-1: row classes not in the diff | holds | close | docs | - | The ruling found no gap |
| XP-135-m1 | CHANGELOG lines past 130 columns | holds | tidy | docs | S | CHANGELOG.md:23 (160), :94 (137), :310 (151), :451 (140). Fix together with XP-22 |
| XP-135-m2 | Benchmark rows bullet sits mid-list | holds | tidy | docs | S | CHANGELOG.md:92-94 ("three more rows are added below") |
| XP-135-m3 | Step 4 count, awk and TokenGallery not quoted | holds | close | docs | - | Process note |
| XP-135-p1 | cv-27-1: results not quoted raw | holds | close | docs | - | Task 28 re-checked them |
| XP-136-m1 | Row 111 open with no plan | fixed | close | docs | - | Row 111 is done (spec 7) |
| XP-136-d1 | Headless capture draws no Image bitmaps | fixed | close | win32ui | - | Row 111: capture contexts refuse retained bitmaps and Image draws through ImageSource.DrawUnretained |

## Big items: facts for their specs

### Row 9: dedupe Win32 declarations, the two TrayIcon classes and the DirectWrite interop

- **P/Invoke.** There are two `internal static partial class NativeMethods`:
  - `Darkraise.Win32UI.Core`: src/Darkraise.Win32UI/Core/NativeMethods.*.cs, 10 files and 132 distinct entry points.
  - `Darkraise.Win32UI.Automation.Interop`: src/Darkraise.Win32UI/Automation/Interop/NativeMethods*.cs, 12 files and 165 entry points.
- **Overlap.** 66 entry points are declared in both when counted by EntryPoint, or 61 when counted by method name. Some pairs differ only in name, such as GetMonitorInfo and GetMonitorInfoW; GetMessageW, PostMessageW, SendMessageW, Shell_NotifyIconW and GetModuleHandleW match only by EntryPoint. The overview's "48 shared entry points" (line 82) is therefore stale.
- **A third copy** is src/Darkraise.Win32UI/AutomationApp/Internals/WinApi.cs, whose 16 entry points include 10 that Core also declares (the GDI DC, font, timer and SystemParametersInfoW calls).
- **Structs** in both NativeStructs.cs files: BITMAPINFOHEADER, MONITORINFO, PAINTSTRUCT, POINT and RECT. All the interop files together are about 2,770 lines, and 47 files reference `Automation.Interop`.
- **TrayIcon.** There are two public classes:
  - src/Darkraise.Win32UI/Controls/TrayIcon.cs (322 lines) has events, an AppIcon, a ContextMenu, TaskbarCreated re-registration and a test constructor. TrayIconDemos and TrayIconTests use it.
  - src/Darkraise.Win32UI/Automation/Os/TrayIcon.cs (144 lines) has callback properties and its own thread with a message-only window. No consumer was found in this repository, darkfoto or the modder. Removing it is still a public API break.
- **DirectWrite.**
  - The files: Graphics/Direct2D/DWriteInterfaces.cs (656 lines) and DWriteGlyphInterfaces.cs (76) on one side, Imaging/Interop/DWrite.cs (302) and DWriteText.cs (344) on the other.
  - Interfaces declared twice with the same GUIDs: IDWriteFactory, IDWriteFontCollection, IDWriteTextFormat, IDWriteTextLayout, IDWritePixelSnapping and IDWriteTextRenderer.
  - Five structs are declared twice (text range, text metrics, hit-test metrics, glyph run, glyph offset).
  - DWriteCreateFactory is imported in both D2DFactoryManager.cs:123 and Imaging/Interop/DWrite.cs:45.
  - One real difference: the Direct2D IDWriteTextLayout inherits IDWriteTextFormat, while the imaging one is declared flat.
- **What spec 4 §5 says:** the moved interop "is not merged with Win32UI's own DirectWrite interop; that belongs to register row 9". It warns that a `using ...Graphics.Direct2D` would make IDWriteFactory ambiguous.
- **Guard tests:** TrayIconTests and WindowsImagingAssemblyTests.CallsOnlyWindowsSystemLibraries.
- **Size: L.** About 1,500 to 2,500 lines deleted or changed across 60 or more files, mostly mechanical using edits. Risks:
  - signature drift between the duplicates (bool versus int returns, SetLastError, string marshalling);
  - merging the two COM vtable layouts;
  - namespace ambiguity;
  - the public TrayIcon removal.

### Row 10: managed JPEG and TIFF codecs

- **The seam** is src/Darkraise/Imaging/Formats/IImageCodecBackend.cs, with:
  - DecodeFormats and EncodeFormats;
  - Decode(span, format, IRasterSink, ct), which returns SystemDecodeResult(FrameCount, IccProfile, Blocks, MetadataCarrier);
  - EncodeJpeg(pixels, size, quality, ChromaSubsampling, MetadataCarry) and EncodeTiff(pixels, size, TileFormat, TiffCompression, MetadataCarry);
  - IsHeifDecoderInstalled().
- **Routing.** CodecRegistry (360 lines) builds the JPEG, TIFF and GIF rows through SystemRow from IImageCodecBackend.DecodeFormats and EncodeFormats (row 105). DocumentManager.Open routes PNG and BMP as built-in and everything else to SystemCodecs, so a managed JPEG or TIFF codec either becomes built-in or plugs in as a portable IImageCodecBackend.
- **What the WIC backend supports today** (WindowsImageCodecs, WicDecoder 189 lines, WicEncoder 471, plus about 1,300 lines of metadata and interop):
  - It decodes frame 0 only, so TIFF multi-page and GIF animation are not imported.
  - Everything is converted to Bgra8, except that 48bpp and 64bpp sources go to Bgra16.
  - CMYK goes through WIC's converter with no explicit colour management.
  - The encoders offer JPEG quality 1-100, chroma subsampling Y420, Y422 or Y444, and TIFF compression None, LZW or Zip.
  - EXIF and XMP blocks and the metadata carrier come through WicMetadataBlocks and WicEncoder.ExtractMetadataCarrier.
- **Sink.** IRasterSink.Begin(size, Bgra8 or Bgra16, exifOrientation), then strictly top-down WriteRows. TileRasterSink checks DocumentLimits in Begin.
- **Templates for effort:** the managed PNG codec is 915 lines in 5 files, BmpDecoder is 431, the PSD folder 1,397.
- **Tests to mirror:** SystemCodecOpenTests, WicDecodeTests, WicDecodeToSinkTests, WicEncodeTests, ExportServiceJpegTests, MetadataPreserveTests and CodecRegistrySystemRowsTests, plus the WicParity pattern of PngWicParityTests (WIC as the oracle) and the gated benchmark open.jpeg24 (6000x4000, 1,000 ms).
- **What the overview says:** line 83 only lists "managed JPEG/TIFF codecs" as optional, with its own spec if pursued.
- **Size: XL.** A JPEG decoder (baseline, progressive, CMYK/YCCK, restart markers, upsampling) is about 2,500 to 3,500 lines; a JPEG encoder about 800; a TIFF reader and writer (LZW, Deflate, PackBits, strips and tiles, 8 and 16 bit, predictor) about 1,500 to 2,000; EXIF and ICC carry about 500. That is 15 to 25 files. Risks:
  - the 1,000 ms gate likely needs a SIMD IDCT;
  - rounding parity with WIC;
  - CMYK colour;
  - hardening against hostile files (the malformed corpus).

### Row 11: non-Windows text backend (CoreText first)

- **Seams** in src/Darkraise/Imaging/Text:
  - ITextBackend.CreateLayout(TextContent, ppi) returns an ITextLayout;
  - ITextLayout has Metrics, ClusterBoundaries, HitTestPoint, HitTestTextPosition, HitTestTextRange, Rasterize(in ContentRasterRequest) and RasterizeToBuffer;
  - IFontCatalog has Resolve(family, weight, style) and GetFamiliesAsync.
- **Selection.** WindowsImaging.UseWindowsImaging() fills SystemCodecs, Text and Fonts only where they are null. With EngineOptions.Text null, text layers load and save unchanged but draw transparent, and editing throws NotSupportedException (Document.cs:1206).
- **The Windows implementation** is about 1,550 lines: DirectWriteTextBackend 171, WindowsFontCatalog 230, GlyphRasterizer 374, TextLayoutBuilder 127, and 646 lines of interop. tests/Darkraise.Imaging.Testing/FakeTextBackend.cs (306 lines) is the portable stand-in that FakeTextBackendTests pins.
- **Where a CoreText backend can live:**
  - Not in core: CorePortabilityTests.CoreAssembly_DeclaresNoPlatformInvokeMethods forbids it.
  - Not in Win32UI: its allowlist test (WindowsImagingAssemblyTests.AllowedNativeLibraries) permits Windows system DLLs only.
  - So it needs a new project, for example `Darkraise.MacOS` on net10.0 with `[SupportedOSPlatform("macos")]`, LibraryImport of CoreText, CoreGraphics and CoreFoundation (system frameworks, so third-party native libraries stay banned) and its own allowlist test. Targeting `net10.0-macos` would instead pull the macOS workload into CI.
- **What the overview says:** line 83 lists "non-Windows text backend (CoreText first)" as optional. Its audit facts also say this machine has no WSL or Docker, so Linux and macOS verification is cross-build only until CI runs it.
- **Size: L.** About 1,500 to 2,500 lines across 8 to 12 files, plus a new project, a test project and a CI leg. Risks:
  - cluster and hit-test semantics differ between CoreText and DirectWrite;
  - glyph coverage will not match the DirectWrite goldens;
  - CoreFoundation memory has to be managed by hand;
  - it can only be verified on hosted macOS CI.

### Row 48: banded Adam7 (interlaced) PNG decode

- **Code.** Everything is in src/Darkraise/Imaging/Formats/Png/PngDecoder.cs (207 lines).
  - DecodeSequential (lines 51-90) fills a 256-row band (BandRows = TileFormat.TileSize) and calls sink.WriteRows once per band.
  - DecodeInterlaced (lines 95-146) allocates the whole image with `GC.AllocateUninitializedArray(checked(stride * Height))`, scatters the seven Adam7 passes into it, then calls `sink.WriteRows(0, Height, ...)` once. At 6000x4000 with 8 bytes per pixel that is 192 MB.
  - The IDAT plausibility check (f4016297, line 104) refuses a file when `compressedBytes < InterlacedRawBytes(header) / 1032`.
- **The constraint.** TileRasterSink.WriteRows accepts rows only strictly top-down with no gaps. Every Adam7 pass spans the full height, so banding needs one of three things:
  - (a) inflate the stream again per band, at a CPU cost of roughly bands times a full inflate;
  - (b) keep passes 1-6 (the even rows, about 96 MB at that size) and stream pass 7, which carries the odd rows;
  - (c) a new out-of-order or tile-direct sink API.
- **Tests:** tests/Darkraise.Tests/Imaging/Formats/PngDecoderTests.cs (every type, depth and interlace mode, tall images that cross bands, and the two plausibility tests) and PngWicParityTests. Fixtures come from the separate Adam7 encoder in tests/Darkraise.Imaging.Testing/PngFixture.Encode.cs.
- **What the overview says:** nothing; the row comes from plan 4b Task 8.
- **Size: M** for option (a) or (b): about 150 to 300 lines in 1 to 3 files. **L** if the IRasterSink contract changes, because that touches the WIC and BMP decoders too.

### Row 151: MenuPopup taller than the work area

- **MenuPopup** is src/Darkraise.Win32UI/Controls/MenuPopup.cs (1,094 lines):
  - CalculateSize (line 490) returns `2 + MenuRendering.ItemsHeight(_items)` with no cap.
  - Show (line 197) calls PopoverPositioner.Calculate.
  - Paint and hit testing (MenuRendering.Paint with startY 1, then IndexFromY and ItemYFromIndex) take no scroll offset.
  - HandleMessage (line 515) has no WM_MOUSEWHEEL case.
  - Keyboard navigation (HandleNavKey at line 858, NextHighlight, HandleNavChar type-ahead) arrives from the owner's InputRouter and never scrolls.
  - Submenus anchor at `popupRect.Top + ItemYFromIndex(parentIndex)`, so a scroll offset must be subtracted there too.
- **The clamp.** PopoverPositioner.ClampToWorkArea (line 120) clamps the top and then pins the bottom (`y = work.Bottom - h`). When the popup is taller than the work area, its top rows therefore land above the screen.
- **Pattern to reuse:** MenuItemsView (334 lines, used by DropdownMenu) has MaxVisibleItems = 10 with CapHeight, a SmoothScroller, ScrollbarPainter, an IScrollable.HandleScroll wheel handler, and ScrollHighlightIntoView called from MoveHighlight. Scrolling/RowWindow.Compute is the T-2.10 windowing helper. Popover.RouteMouseWheel shows how a popup HWND handles wheel input.
- **Plan history:** docs/superpowers/plans/2026-07-22-win32ui-controls-backlog-plan.md. D14 (line 99) deferred the optional T-4.17. T-4.17 (lines 934-940) proposed RowWindow windowing for Menu, the menubar and every ContextMenu, with the acceptance "a 2,000-item ContextMenu opens instantly", and warned that variable-height separators complicate the arithmetic.
- **Consumers:** ContextMenu, Menu (Menu.cs:376), TabControl (TabControl.cs:1071) and submenus.
- **Tests to extend:** ContextMenuPositionTests, MenuKeyboardTests, MenuTypeAheadTests, MenuSubmenuDwellTests, MenuHoverTransferTests and MenuPopupDismissLatchTests.
- **What the overview says:** nothing; the owner deferred the row on 2026-10-13 because no menu in the samples or the modder is that long.
- **Size: M.** A height cap, a scroll offset, wheel handling and scroll-into-view (Home, End and type-ahead included) come to about 250 to 400 lines across 3 to 4 files, plus tests. Full T-4.17 windowing is L. The main risk: the root popup holds mouse capture and never activates, so whether wheel messages reach it or the owner's focus window needs a routing check.

## Defects worth attention

- **XP-59:** on Linux and macOS, IoErrors.Classify reads EDQUOT (disk quota exceeded) as a generic failure, so a host that saves to a home directory over its quota reports an unclassified IOException instead of disk-full. The fix is two errno values plus a test.
- **XP-141:** a MenuPopup still open when its window is destroyed (closed by code or by Alt+F4) stays on screen holding mouse capture until the next click. In a process that outlives the window, its HWND and Direct2D resources leak, because the popup is ownerless and Window's WM_DESTROY never calls CloseAll.

Near-misses, not defects:

- **IS4-6:** the benchmark runner silently ignores unknown "--" flags, so a mistyped `--gate` turns gating off without a word.
- **XP-35-2:** the editor recognises the "no text backend" refusal by matching its message text, so rewording that exception message would break text-tool error handling.

The embedded issues in the sweep rows are already fixed on master: the TriggerManager.Stop self-join (row 108), the logger recreated after teardown and the stale body thread id (row 107), and the unscoped FaultChannelIsolationTests fault (row 110). The `tools/test.sh --project "core,"` quirk still holds; it is tidy only, since it runs exactly the suite that was named.
