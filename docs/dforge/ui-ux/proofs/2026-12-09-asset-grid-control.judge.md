## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 16 / fidelity 15 / states 12 / deviations 9

## What was read

- Criteria: `ui-ux-proof.md` (dforge 5.10.0).
- Contract: the report's own "## UI/UX contract" (UI-1 to UI-8, UX-1 to UX-11, OP-1 to OP-4), plus `docs/dforge/ui-ux/profile.md`.
- Report: `docs/dforge/ui-ux/proofs/2026-12-09-asset-grid-control.md`.
- Evidence I opened: every capture the Results table cites under `.dforge/ui-ux/asset-grid-control/1280x800` and `/800x600` (grid, list, small, large, selected, disabled, failed, empty, busy, single, worst-case, worst-case-list, glyphs, glyphs-list), and every cited live shot (01, 03 to 09, 12, 13, 15 to 19, 26, 27, 29 to 33, 35). I also opened the uncited live shots 02, 28 and 34 for comparison.
- Tests: every cited test name exists in `tests/Darkraise.Win32UI.Tests/ThumbnailGrid*.cs`. I read `ThumbnailGridSelectionTests.cs`, `ThumbnailGridPaintTests.cs` and lines 90 to 320 of `ThumbnailGridLayoutTests.cs`.
- No evidence file was missing or unreadable.

## Criterion notes

**Every Item Has Evidence (16).** Every contract item has a Results row, and every cited file opens. The tests support UI-2, UI-3, UI-4, UI-6, UX-1 to UX-6 and UX-11 with exact token and geometry assertions. UX-11 is proven by tests alone, which is fine because it has no pixels. Two weak spots:
- UX-10 rests on a Release-only timing test. It was skipped in every run the report lists, and "passed once, session 3" is a claim I cannot check.
- OP-3 promised a scene script. No script exists.

**Built Matches Promised (15).** The captures match the promise well:
- UI-1: 1px border and large radius.
- UI-2: Surface2 wells, small images not upscaled (coin 32x32 and frame 64x64 stay small at 128 and 192), names centred and ellipsized.
- UI-3: compact list rows at every size, with the muted detail right-aligned.
- UI-4: SelectionFill and the keyboard outline (live 32), and the dimmed disabled grid.
- UI-5: the failed glyph in a muted colour, and empty pending wells (26).
- UI-6: centred empty text and static skeletons.
- UI-8: item glyphs at the same size as the failed glyph, in grid and list, dark and light.

Points against it:
- UI-7 admits raw size values, which the contract forbids.
- Skeleton tiles sit about 2px off from where the real tiles land (busy vs grid at 1280x800).
- Live shots 07 and 08 show a tooltip naming the wrong item (see the disputes).

**Every State Is Shown (12).** The data states are covered in both themes at both viewports: empty, busy, failed and pending, disabled, single, and worst case. These are not covered:
- The reduced-motion wheel jump (UX-7) has neither a test nor a walk. A grep of the ThumbnailGrid tests finds nothing on reduced motion.
- No ThumbnailGrid test re-evaluates hover after scrolling or resizing. The one live sequence that exercises it (06 to 08) shows the hover going stale.
- Every keyboard-walk shot (09, 13, 15, 16, 19) predates the defect-2 fix and shows no focus cue. After the fix, the cue is evidenced live only once (32: grid view, single mode, dark). List view and multiple mode rely on the paint test.
- Busy "focus kept" has no test.
- No live hover or focus state was shown at 800x600.

**Deviations Are Cited (9).** The report lists several open differences but marks them pass, without quoting the user or a profile decision:
- UI-7: raw geometry constants.
- OP-3: a test replaces the promised scene script.
- UX-10: paint cost is measured against a recording context, not a frame.
- UI-6: the skeleton offset.
- UX-9: the tooltip closes without its leave fade.
- UX-4: Ctrl+wheel in list view does nothing. The profile decision "Fixed small rows" could have been cited here and was not.

The profile's "Defer to M8" decision covers only the judge round, not the scene script.

## Disputed items

- UX-9: Live 07 (Ctrl+wheel to 192) and 08 (Ctrl+wheel to 64) still show the tooltip "tree_idle_0005.png" exactly where it was in 06. In 07 the pointer now rests over frame_idle_0004, so the tooltip names an item that is not under the pointer. Hover and tooltip are not re-evaluated after a size change under a resting pointer. None of the three fixed defects covers this, shots 30 to 35 do not retest it, and no test would catch it.
- UX-7: "hover re-evaluates when the scroll settles" is contradicted by 07 and 08, and no ThumbnailGrid test asserts it. "jumps under reduced motion" has no test and no walk; the report admits it was not walked but marks the row pass.
- UI-7: The contract says "no raw colour or size values". The report says five raw geometry constants remain (list inset 2, wheel-notch floor 60, failed-glyph bounds 12 and 48, default size 400x300), marks the row pass, and cites no decision.
- OP-3: The promise is that "the frame-time budget [is held] by the scene script (R18)". The report says it is held by a test instead, with the script deferred to M8. That is marked pass with no user or profile decision behind it.
- UX-10: The promise is a "median frame time ... 16 ms or less". `PaintingAScrollScene_Over150000Items_TakesAMedianOf16MillisecondsOrLess` measures only the control's paint calls into a recording context that draws nothing. It skips in Debug, so every run the report lists skipped it, and its single Release pass is an unverifiable claim. The row is marked pass without a cited deviation.

## Other observations (not scored as disputes)

- Live 35, which the UI-4 row cites as proof that a disabled grid shows no hover and no tooltip, has an unexplained translucent rectangle. It covers the title bar and the top-left of the window down to about y 248 and overlaps the grid's top edge; shot 34 does not have it. A test covers the claim (`ADisabledGrid_DropsItsHoverAndItsTooltip_AndTakesNoneFromALaterMove`), but the shot should be retaken, or the overlay explained, before it serves as evidence.
- At 800x600 the worst-case list gives the long detail priority over the name ("long_..." next to "16384 x..."). The contract allows this, but it is worth a look.
- UX-4's `ThumbnailSizeChanged` is not asserted by any cited test. The slider following in live 07 and 08 is the only evidence.

Verdict: fix b6e4e8c976f35d13
