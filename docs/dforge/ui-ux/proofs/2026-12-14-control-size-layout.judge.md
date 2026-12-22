## Verdict
verdict: ship 16363c95fe233dbf
scores: coverage 18 / fidelity 18 / states 17 / deviations 17

# UI proof judge, round 3: control size changes reach layout (fingerprint 16363c95fe233dbf)

**What I read:**
- the criteria (`dforge/5.10.0/criteria/ui-ux-proof.md`);
- the contract (`docs/dforge/specs/2026-12-14-control-size-layout-design.md`: "## UI/UX contract" and Acceptance A1-A23);
- the report as it now stands (`docs/dforge/ui-ux/proofs/2026-12-14-control-size-layout.md`);
- round 2's report, for reference only;
- B/diff.txt, B/fix-diff.txt, B/keys-diff.txt, B/pinned-diff.txt and B/pointer-diff.txt;
- the switch-density live and fresh logs;
- artifacts/size-layout/task9/ci/head/scenes.txt;
- tests/Darkraise.Win32UI.Scenes/Scenes/CardsScene.cs;
- the new tests in SizeLayoutPassCountTests.cs and SizeLayoutPlacementTests.cs, under tests/Darkraise.Win32UI.Tests/SizeLayout/.

**Panels I opened:**
- **200% width cards, after and before (second walk):** the after panels in all four theme x preset combinations, before and after in Default Light and Flat Dark, and the captions of each.
- **Tooltip (second walk):** shell-RichTooltip-open Flat Dark in the compared panel, in rerun2 and in the discarded first run.
- **Editors (second walk):** grid-edit-date-open Flat Dark and graph-z2-edge-label-open Default Light, with its caption.
- **First walk:** code-replace Flat Light and cards-width Flat Light 960x640.
- **Keyboard walk:** kbd-grid-text-typing Flat Light.
- **Pinned walk:** pinned-sidebar-collapsing Flat Dark.

The composed sheets are too large to open whole, so I judged only from the individual panels and their captions. Where this round's evidence did not change, I re-checked samples and relied on the panels round 2 opened, which are the same files.

## Disputed items

None.

## Item-by-item

- **UI-1: holds.**
  - diff.txt: 23 of 260 panels differ. Twenty are UX-1 cards-width panels and three are unpinned animation frames (see OP-1).
  - fix-diff.txt: 48 panels. The 4 cards-zoom200-width panels are the UX-1 correction. Six popup screen grabs differ only in the bottom-right corner box (6-8 px, at x 1196-1200 and y 796-800), which is outside the client paint, as the Notes say. The 24 graph panels differ in their captions only and have equal pixels. I opened the edge editor caption: only the explicit-size flags differ, which is the Task 6 change.
  - Keys, pinned and pointer diffs: all panels are the same.
  - The panels I opened (date popover, edge label editor at zoom 0.75, find-and-replace bar, collapsing rail with the toast stack) show the same components and tokens as the base.
- **UI-2: holds.**
  - The live switch from Default Dark Comfortable to Flat Light Compact gives exactly the fresh launch's sizes: FindReplaceBar 457x35, TagsInput 480x29, StatusBar 944x21 and 558x21, TimelineStrip 616x36.
  - RichTooltip is 248 while closed and 250 once its open path runs, against 250 at a fresh launch.
- **UX-1: holds. The 200% row is now complete.**
  - Default Light 200%: before, 160x45, two lines with the text clipped, next label at y 73. After, 160x88, four lines, next label at y 116. The card grows.
  - Flat Dark 200%: before, 160x50, next label at y 78. After, 160x98, next label at y 126.
  - I opened Default Dark and Flat Light at 200% too, and both show the full four-line wrap.
  - The first walk covers 100% at all three viewports, and 125% and 150%, in all four combinations.
  - `A_narrower_wrapped_label_moves_its_sibling_at_the_flush` asserts the label's height and the sibling's Y.
- **UX-2: holds. Round 2's dispute is closed.**
  - New test `Every_cards_50_value_resized_in_one_step_costs_one_pass`, which I read in source:
    - it builds cards-50 and asserts 1,852 controls;
    - it selects the 450 "Value" labels, which are the labels the scene's own step edits (CardsScene.cs; the card titles are `Card.Header` strings, not Label controls);
    - it assigns each label `Width = 120` in one step and asserts one pass at the paint;
    - it clears them with `Width = 0` and asserts one more pass, an empty pending set and `HasExplicitWidth` false on all of them.
  - Caveat, stated in the test's own summary: the headless window counts the pass but moves nothing. This row promises a count, and SizeLayoutSetterTests holds the geometry, so the caveat does not weaken the row.
  - The other matrix rows are held by tests round 2 read and that have not changed.
- **UX-3: holds. Round 2's gap is closed.**
  - New theory `A_hosted_control_takes_the_press_where_it_is_painted`, with cell and header cases:
    - it finds the probe's painted fill by its marker colour and checks the fill's size equals the control's;
    - it routes a left click to the fill's centre;
    - it asserts that the probe receives one press, inside its bounds, within 1 px of the matching local point.
    - The header case uses a centred header, which is the Preserve site.
  - Keyboard: `keybd_event` typing shows "Ada Lovelacex" in the inline editor. Combo, date and number editors, the find bar and the node nudge are equal to the base.
  - Pointer: the minimap grip drag is equal to the base. The RichTooltip opens on hover.
  - Minor: the note's claim that "a press one slot away fails both rows" is a session claim no test file holds, and I did not count it.
- **OP-1: holds.** The only differences are UX-1, the corner pixels of the screen grabs, and the three unpinned animation frames. The pinned walk is 16 of 16 identical. The suite figures are as round 2 checked them.
- **OP-2: holds. The 200% matrix is now complete.** The second walk has edited, default and width panels at 200% in Default Dark, Default Light, Flat Dark and Flat Light. In each the card is on screen, and the edit applies: 288x45, or 288x50 in Flat (caption of Flat Dark edited).
- **OP-3: holds.** The hosted head scenes.txt shows `passes=` 1.0, 0.0, 0.0, 1.0 and 0.0, the same as the base. The local medians are as round 2 recomputed them.
- **OP-4: holds.** The tests are unchanged: zero allocations, 64 and 8 instance fields, and each host held once.
- **OP-5: declared deviation, cited.** It cites the spec's OP-5 and the owner's A18 answer. The tests hold all four parts of it.
- **OP-6 and OP-7: hold.** They are unchanged from round 2.

## Differences I found myself

These do not affect any contract item:

- **Notes:** the note on the first Flat Dark head run says the stray hover was on "Accordion". The discarded panel (`B/after/fix-firstrun-flat-dark/`) shows the hover on the "Card" rail item. It is a wrong detail about a panel the report does not compare, so I did not dispute it.
- **Keyboard walk:** it covers two of the four combinations (Default Dark and Flat Light). The report says "16 of 16", which is accurate, and the contract asks for no keyboard matrix.

## Scores

- **Every Item Has Evidence: 18.** Every item has a row. Every row's evidence opened, and it shows that item, including UX-2's worst case and OP-2's full 200% matrix.
- **Built Matches Promised: 18.** The after panels equal the base pixel for pixel outside UX-1. UX-1 shows the promised wrap, the card growth and the sibling move at every zoom.
- **Every State Is Shown: 17.** These are all shown: the worst-case content, the open editors, the label editors at both zooms, the theme and density switch, the keyboard walk with real keys, the pointer drag, the pinned animation frames, and hit-testing where the control paints. The keyboard walk covers two combinations only.
- **Deviations Are Cited: 17.** OP-5 is cited. The explicit-flag caption differences are by design (Task 6). The corner pixels and the unpinned frames are explained and shown again. One wrong detail remains in a note about a discarded run.

Verdict: ship 16363c95fe233dbf
