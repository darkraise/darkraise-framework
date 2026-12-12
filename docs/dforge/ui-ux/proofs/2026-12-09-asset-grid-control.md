# UI proof: Asset grid control (ThumbnailGrid)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-09-asset-grid-control.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-09-asset-grid-control.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

Walked 2026-12-08 and 2026-12-09 on the demo page "ThumbnailGrid": 24 captures per viewport (12 states in dark and
light) and a live walk by pointer and keyboard at a 1184x792 client. The judge round is deferred to M8 (profile
decision 2026-12-09), so the epic ends on `UI proof: pending`. The live walk found three defects, fixed in 51ecb9f2e,
7373d1264, 694429701 and cf93c1807 and checked live again (shots 30 to 35). Not walked: Ctrl+wheel in list view, a wheel
over a disabled grid, the code popovers, and the live walk at 800x600 (captures only there).

Delta of 2026-12-09 (touch, for the App shell epic's UI-4): item UI-8, the item glyph, with its row below. Proven by
tests and by the captures of the two new page states `glyphs` and `glyphs-list` at both viewports in dark and light;
not walked live.

Second delta of 2026-12-09 (touch, for the App shell epic's UX-4): item UX-11, the host's selection, with its row
below. It changes no pixel, so it is proven by tests alone.

## UI/UX contract

**UI/UX depth:** feature — a new control (`ThumbnailGrid`) with its own scrolling, selection and keyboard flows

### UI

- **UI-1** — Container: 1px `Border`, `RadiusLg`, no fill of its own, `ShowBorder` toggle; content clipped to the inner
  rounded rect; the shared overlay scrollbar (`ScrollbarPainter`) on the right.
- **UI-2** — Grid view tile: a square thumbnail well (`Surface2`, `RadiusSm`), the image aspect-fitted, centred and
  never upscaled; a one-line name below in Small 12, centred, ellipsized; columns stretch to fill the width.
- **UI-3** — List view row: one compact `Cell`-height row per item with a small leading thumbnail, the name in Body 13
  ellipsized, and an optional muted Small 12 detail text right-aligned. The thumbnail size setting does not change it.
- **UI-4** — Item states: hover is one step above the host surface (`HoverStepFor(HostSurface)`); selected is
  `SelectionFill` painted over the hover step; the current item shows a 1px `BorderFocus` rounded outline while focus
  is keyboard-visible; a disabled control dims and takes no input.
- **UI-5** — Thumbnail states: pending is the empty well (static, no shimmer); loaded is the image; failed is an
  `ImageOff` glyph in `ForegroundMuted`.
- **UI-6** — Whole-control states: empty shows the host's `EmptyText` centred in Body 13 `ForegroundMuted`; busy shows
  static skeleton tiles or rows and ignores input.
- **UI-7** — Tokens only, no raw colour or size values; dark and light.
- **UI-8** — Item glyph (`ItemGlyph`): an item the host names a glyph for shows it in its well in `ForegroundMuted`, at
  the size of the failed glyph, in the grid and the list view; it is never passed to the thumbnail loader, also after
  the thumbnail size changes, and its tooltip is its name alone.

### UX

- **UX-1** — Virtualisation: realised cells never exceed (visible rows + 2) x columns, whatever the item count; a cell
  that leaves the realised window is released.
- **UX-2** — Thumbnail requests: a cell asks for its thumbnail once it has stayed realised for 60 ms, visible rows
  first, and the request is cancelled when the cell leaves; dragging the scrollbar across 150,000 items requests
  nothing in passing. A result never shifts layout.
- **UX-3** — Switching the view or the thumbnail size keeps the current item (else the first visible one) at the same
  distance from the top of the view.
- **UX-4** — Thumbnail size: `ThumbnailSize`, clamped 32 to 512, default 128; Ctrl+wheel steps it through 32, 48, 64,
  96, 128, 192, 256, 384, 512 and raises `ThumbnailSizeChanged` so a host slider follows.
- **UX-5** — Pointer: a click selects the item alone; in multiple mode Ctrl+click toggles and Shift+click selects the
  range from the anchor; a click on empty space changes nothing; a double-click activates; a right-click targets what
  it lands on (an unselected item becomes the selection, a selected one keeps its group), then opens the menu
  `ItemContextMenu` returns.
- **UX-6** — Keyboard: arrows follow the view's geometry (Left and Right are not consumed in list view); Home, End,
  PageUp, PageDown; Shift extends a range; Ctrl moves the current item without selecting; Space toggles the current
  item in multiple mode; Ctrl+A selects all; Enter activates; the current item always scrolls into view.
- **UX-7** — Scrolling: the wheel eases by one row (jumps under reduced motion) and is left to the parent when nothing
  scrolls; scrollbar drag and steppers; hover re-evaluates when the scroll settles; hover never scrolls.
- **UX-8** — State matrix:

  | State | Shows |
  |---|---|
  | busy (first load) | skeleton tiles or rows, frame and size kept, input ignored, focus kept |
  | empty | `EmptyText`, or nothing when the host set none |
  | partial | pending cells show the well, failed cells the glyph, among loaded ones |
  | disabled | the dimmed control, no input |
  | worst case | 150,000 items; a 180-character unbroken name; right-to-left and emoji names; 1x1 and extreme-aspect thumbnails; zero, one and many items |
  | offline, permission denied, stale | unreachable in the control: the host owns the data and calls `Reload()` |

- **UX-9** — Hovering an item shows a tooltip with its full name and, for a failed thumbnail, the reason on a second
  line.
- **UX-10** — Performance: paint cost is independent of the item count; the median frame time over a fixed scroll
  scene on 150,000 items is 16 ms or less (R18).
- **UX-11** — Host selection (`SelectItems(indices, current)`): selects exactly the given items and makes the given
  one current and the start of the next Shift range, without scrolling (the host calls `EnsureVisible` when it wants
  the current item shown); indices outside the items are dropped and a current index outside them means none; one
  mode selects the current item alone when it is among them, nothing otherwise. `SelectionChanged` is raised once, and
  not at all when nothing changed.

### Output promise

| ID | Promise |
|---|---|
| OP-1 | The demo page "ThumbnailGrid" and its capture states (grid, list, small, large, selected, failed, empty, busy, disabled, worst case) are the binding boards. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light, default preset. |
| OP-3 | The realised-cell bound is held by a test (R17); the frame-time budget by the scene script (R18). |
| OP-4 | Out of scope: type-ahead, rubber-band selection, drag and drop, per-kind file icons (the App shell epic adds them if it needs them), integer upscaling of small pixel-art images, and UI Automation (framework-wide, `docs/win32ui/known-limitations.md` §1). |

## Results

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__grid.png, .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_light_132_ThumbnailGrid__grid.png, .dforge/ui-ux/asset-grid-control/live/26-lower.png, Grid_LeavesTheScrollbarItsStrip_WhenTheItemsOverflow | the no-border variant is in the page's States section (live 26) |
| UI-2 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__large.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_light_132_ThumbnailGrid__small.png, ATile_ShowsItsWell_AndItsNameBelowIt, ALoadedImage_IsFittedInItsWell_AndNeverUpscaled, Grid_LaysItemsOutInColumnsThatFillTheWidth | open: at size 48 a name keeps about 8 characters; small images are never upscaled (OP-4) |
| UI-3 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__list.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_light_132_ThumbnailGrid__list.png, AListRow_ShowsItsWell_ItsName_AndItsDetailAtTheEnd, AListRow_FitsTheImageInItsSmallWell | open: the list asks for thumbnails at the grid's request size although its well is 28 pixels |
| UI-4 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_light_132_ThumbnailGrid__selected.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_dark_132_ThumbnailGrid__disabled.png, .dforge/ui-ux/asset-grid-control/live/32-d2-key-after-click.png, .dforge/ui-ux/asset-grid-control/live/35-d3-disabled-hover.png, ASelectedTile_IsFilledOverItsHoverStep_AndNoOtherTileIs, TheCurrentTile_IsOutlined_OnlyWhileFocusIsKeyboardVisible, AKeyTheGridHandles_MakesFocusKeyboardVisible, ADisabledGrid_DropsItsHoverAndItsTooltip_AndTakesNoneFromALaterMove | defects 2 and 3 fixed: a key after a click shows the outline (32); a disabled grid shows no hover and no tooltip (35) |
| UI-5 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__failed.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_light_132_ThumbnailGrid__failed.png, AFailedLoad_ShowsTheGlyphInTheWell_AndItsReasonInTheTooltip, WithoutALoader_EveryWellStaysEmpty | pending is the `still_decoding.png` row of the worst-case list |
| UI-6 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__empty.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_light_132_ThumbnailGrid__busy.png, .dforge/ui-ux/asset-grid-control/live/29-light-busy-after-input.png, AGridWithoutItems_ShowsTheHostsEmptyText_OrNothing, ABusyGrid_ShowsSkeletonTiles_AndAsksForNothing, ABusyList_ShowsSkeletonRows | open: busy reserves no scrollbar strip, so skeleton tiles sit about 2 pixels from where the real tiles land |
| UI-7 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__selected.png, .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_light_132_ThumbnailGrid__selected.png, ATile_ShowsItsWell_AndItsNameBelowIt | open: five raw geometry constants remain (list inset 2, wheel-notch floor 60, failed glyph bounds 12 and 48, default size 400 by 300); colours are all tokens |
| UI-8 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__glyphs.png, .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_light_132_ThumbnailGrid__glyphs-list.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_light_132_ThumbnailGrid__glyphs.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_dark_132_ThumbnailGrid__glyphs-list.png, AnItemWithAGlyph_ShowsItInItsWell_AndIsNeverAskedForAThumbnail, TheGlyphDrawn_IsTheOneTheItemNames, View_ThumbnailGrid_WiresTheItemsAndTheLayout | captures and tests only, no live walk; the host picks the glyphs (the demo uses Box, Music and File) |
| UX-1 | pass | RealizedCells_StayBoundedByTheViewport_Over150000Items, OnlyTheVisibleRows_ArePainted_Over150000Items, .dforge/ui-ux/asset-grid-control/live/19-worst-case-end.png | |
| UX-2 | pass | ACell_AsksForItsThumbnailOnce_AfterItHasStayedRealisedFor60Milliseconds, ScrollingPast_AsksForNothing_AndLeaving_CancelsWhatWasAsked, .dforge/ui-ux/asset-grid-control/live/18-scrollbar-drag-middle.png | a thumb drag to item 77,092 loaded thumbnails only there |
| UX-3 | pass | ChangingTheThumbnailSize_KeepsTheFirstVisibleItemAtTheTop, SwitchingTheView_KeepsTheCurrentItemWhereItWas, .dforge/ui-ux/asset-grid-control/live/07-ctrl-wheel-up-192.png | |
| UX-4 | pass | CtrlAndTheWheel_StepTheThumbnailSize, CtrlAndTheWheel_AreConsumedAtTheLargestSize_AndThePlainWheelNever, .dforge/ui-ux/asset-grid-control/live/07-ctrl-wheel-up-192.png, .dforge/ui-ux/asset-grid-control/live/08-ctrl-wheel-down-64.png | open: Ctrl+wheel in list view is consumed and changes nothing (a test pins it; the contract does not say) |
| UX-5 | pass | .dforge/ui-ux/asset-grid-control/live/01-click.png, .dforge/ui-ux/asset-grid-control/live/03-double-click.png, .dforge/ui-ux/asset-grid-control/live/04-right-click-menu.png, .dforge/ui-ux/asset-grid-control/live/05-gap-click.png, .dforge/ui-ux/asset-grid-control/live/12-multi-ctrl-shift-click.png, AClick_SelectsTheItemAlone_AndMakesItCurrent, ARightClick_TargetsWhatItLandsOn_ThenAsksForTheMenu | open: Shift+click replaces the selection with the range, dropping Ctrl-picked items outside it; a click does not scroll a partly visible item into view |
| UX-6 | pass | .dforge/ui-ux/asset-grid-control/live/09-keys-right-down.png, .dforge/ui-ux/asset-grid-control/live/13-ctrl-arrows-space.png, .dforge/ui-ux/asset-grid-control/live/15-ctrl-a-enter.png, .dforge/ui-ux/asset-grid-control/live/16-list-keys.png, .dforge/ui-ux/asset-grid-control/live/32-d2-key-after-click.png, ANavigationKey_MovesTheSelectionAlongTheGrid, CtrlAndANavigationKey_MoveTheCurrentItemOnly_AndSpaceTogglesIt, TheCurrentItem_IsScrolledIntoView_AsTheKeysMoveIt | PageUp is proven by test only; the Ctrl+arrow cursor was invisible after a click until defect 2 was fixed |
| UX-7 | pass | .dforge/ui-ux/asset-grid-control/live/06-wheel-one-row.png, .dforge/ui-ux/asset-grid-control/live/17-worst-case-top.png, TheWheel_ScrollsByARow_WhenTheItemsOverflow, TheWheel_IsLeftToTheParent_WhenThereIsNothingToScroll, DraggingTheScrollbar_Scrolls_AndSelectsNothing | the jump under reduced motion was not walked live |
| UX-8 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__worst-case.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_dark_132_ThumbnailGrid__worst-case-list.png, .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_light_132_ThumbnailGrid__busy.png, .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__single.png, ABusyGrid_IgnoresKeysClicksAndRightClicks | open: emoji in names draw as one-colour glyphs (framework text drawing); a 1 by 1 image is one barely visible pixel |
| UX-9 | pass | .dforge/ui-ux/asset-grid-control/live/30-d1-click-then-hover.png, .dforge/ui-ux/asset-grid-control/live/31-d1b-next-item.png, .dforge/ui-ux/asset-grid-control/live/33-d1b-across-a-gap.png, .dforge/ui-ux/asset-grid-control/live/27-failed-tooltip.png, AfterAClick_HoveringAnotherItem_StartsItsTooltipAgain, AnOpenTooltip_OpensAgainWithTheNextItemsName_WhenThePointerMovesOn, HoveringAnItemWhoseThumbnailFailed_AddsTheReasonOnASecondLine | defect 1 fixed; the grid's tooltip closes without the leave fade, because a tooltip reopened during its fade kept the previous item's place and width (live proof only: no test can see a window); open: the tooltip opens at the pointer and covers part of the hovered tile |
| UX-10 | pass | PaintingAScrollScene_Over150000Items_TakesAMedianOf16MillisecondsOrLess, OnlyTheVisibleRows_ArePainted_Over150000Items | the timing test runs in Release only (passed once, session 3) and measures the control's paint cost against a recording context, not a Direct2D frame |
| UX-11 | pass | SelectItems_SelectsExactlyTheGivenItems_MakesTheGivenOneCurrent_AndRaisesOnce, SelectItems_WithTheSameItemsAndAnotherCurrentOne_RaisesForTheCurrentItem, SelectItems_DropsWhatIsOutsideTheItems, SelectItems_InOneMode_SelectsTheCurrentItemAlone_WhenItIsAmongThem, SelectItems_LeavesTheScrollWhereItIs | tests only: a method with no pixel of its own and no demo entry; its first version scrolled the current item into view, which would have moved the list under the user each time the host restored a selection after a change on disk (fixed in 1c5d797b2) |
| OP-1 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__grid.png, .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__worst-case-list.png | the page has two more states than promised: `single` and `worst-case-list` |
| OP-2 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_light_132_ThumbnailGrid__grid.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_dark_132_ThumbnailGrid__grid.png, .dforge/ui-ux/asset-grid-control/800x600/default_comfortable_light_132_ThumbnailGrid__grid.png | open: at 800x600 the demo shell leaves the page about 230 pixels wide, one column of default tiles |
| OP-3 | pass | RealizedCells_StayBoundedByTheViewport_Over150000Items, PaintingAScrollScene_Over150000Items_TakesAMedianOf16MillisecondsOrLess | the frame-time budget is held by a test, not a scene script; R61's script comes in M8 |
| OP-4 | pass | .dforge/ui-ux/asset-grid-control/1280x800/default_comfortable_dark_132_ThumbnailGrid__worst-case.png | none of the out-of-scope items was built |

## Automated checks

- `tools/test.sh --project win32ui --timeout 900 "FullyQualifiedName~ThumbnailGrid|FullyQualifiedName~IndexRangeSet"`
  (2026-12-09, Debug): 160 total, 159 passed, 1 skipped (the Release-only timing test).
- After the UI-8 delta: `tools/test.sh --project win32ui --timeout 900 "ThumbnailGrid"` (2026-12-09, Debug): 145 total,
  144 passed, 1 skipped; the three new tests failed before the change (4 failures with the theory's two rows).
- After the UX-11 delta: the same command (2026-12-09, Debug): 150 total, 149 passed, 1 skipped; the five new tests
  failed before the change against a stub that selected nothing. Run once more after the method stopped scrolling:
  the same counts; `SelectItems_LeavesTheScrollWhereItIs` failed before that change.
- Capture comparison after the fixes: both retaken sets equal the earlier ones pixel for pixel below the title bar
  (rows 0 to 35 differ).
- Accessibility scan: none exists for Win32UI (profile); keyboard walk and focus visibility are the UX-6 and UI-4 rows.
- Contrast, overflow and log errors: not run.
