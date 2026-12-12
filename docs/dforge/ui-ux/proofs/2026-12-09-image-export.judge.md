## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 13 / fidelity 15 / states 10 / deviations 9

# UI proof judgement: Image export and sprite slicing (2026-12-09-image-export)

Inputs read: the criteria (`ui-ux-proof.md`), the profile (`docs/dforge/ui-ux/profile.md`), the report (its own
contract, Contract line names itself). I opened every screenshot the report cites: the 22 live pictures under
`.dforge/ui-ux/image-export/live/`, the app captures `1280x800-dark/inspect-zoomed`, `800x600-light/inspect-animated`,
`1280x800-dark/slice-grid`, `800x600-dark/slice-grid`, `1280x800-light/slice-gaps`, `1280x800-light/slice-none`, the
boards `board-1280x800-dark.png` and `board-800x600-light.png`, the two `ImageInspector__regions` captures and both
`image-inspector` manifests. I checked that every cited test exists. I read `ImageMenuTests.cs`, `SliceDialogTests.cs`
and `ImageExportCommandsTests.cs` (app) in full. The framework tests were located by name (`ImageExportTests`,
`SpriteSlicingTests`, `ClipboardImageTests`, `ImageInspectorTests`, `KeyBubblingTests`), but I did not read their bodies.
No row is marked unverifiable and none has an `**Accepted by:**` line.

## What the evidence shows

- UI-1: `inspect-zoomed` (still) shows grid toggle, then Copy, Export and Slice icons. `inspect-animated` at 800x600
  light shows the frame buttons, then Copy, with Export and Slice wrapped to a second row. Holds. The Slice icon (2x2 grid)
  sits beside the pixel-grid toggle (3x3 grid) and is easy to confuse with it, as the report itself notes.
- UI-2: `menu-one-image` shows the three items after a separator below Copy path. `menu-several` shows "Export 15 images
  as PNG…" for 18 assets. `broken-no-commands` shows no image items. The tests match. Holds. Copy path and Copy image use
  the same icon.
- UI-3, UI-4, UI-6: the slice dialog captures show the title, the cut inspector on the left, and on the right "Cut by"
  (a drop-down), the paired fields, Skip empty cells, Name and the summary, with Cancel and "Slice to folder…" at the
  bottom. The summaries are "32 slices of 32 × 32", "29 slices" and "The cells do not fit in 48 × 48", the last with the
  button disabled. Holds. The order matches the contract.
- UI-5: 1280 dark at 78% shows numbered cyan outlines with dark label plates. 800 light at 28% shows unnumbered outlines
  with a dark halo. Holds.
- UI-7: the status crops show "Copied 128 × 128 image", "Exported sheet-256x128.png", "Exporting 13 of 15…" with
  Cancel, "Exported 14 images to …; 1 could not be decoded" and "Wrote 32 slices to …". The failure text is proven by
  test only (`ExportImage_ThatCannotBeDecoded_SaysWhy`, read).
- UX-1, UX-3, UX-5, UX-6: `save-dialog` shows the name prefilled in the image's folder. `paste-in-paint` shows the
  pasted image. `folder-dialog` opens at the sheet's folder. `replace-one` and `replace-32` show the question with Cancel
  focused. The tests read assert the written pixels, the Replace texts and that Cancel writes nothing. Holds.
- UX-2: `batch-progress` and `batch-done` show progress and the end text. Cancelling is proven by test only
  (`ExportSelectedImages_CancelledAfterTheFirst_StopsThere_AndSaysSo`, read, a real assertion).
- UX-7: `broken-no-commands` shows no image items in the menu and no inspector bar. Holds.
- UX-8: the three tooltip crops read exactly as promised. `bar-tab-order` frames 8 to 10 show visible focus rings on
  the three new buttons. `slice-tab-order` shows focus on Cut by, the six number fields, Skip empty cells, Name, the
  inspector and the close button. Frames 10, 11 and 13 show no focus anywhere in the crop, because the crop leaves out
  the footer: Tab reaching Cancel and "Slice to folder…" is not visible. The three escape-number pictures show 4032
  typed, then the dialog closed with the focus ring on the slice button, then 32 restored.
- UX-9 and the worst-case row: only "the dialog at 800x600" is pictured, plus a large gaps test and a 16-bit test.
- OP-1: both manifests list the `regions` state, and both boards include `slice-grid`, `slice-gaps` and `slice-none`.
  Holds.
- OP-2: the boards cover both sizes and both themes for the dialog states. The menus, tooltips, focus walk, Replace
  alert, save and folder dialogs and status texts were captured only live, at 1280x800 dark (the report says light and
  800x600 were not walked).

## Disputed items

- UX-9: marked pass, but most worst cases have no evidence, as the report's own note admits: no 1 × 1 sheet, no
  1,000-speck sheet, no 300-frame GIF export, no export of 1,000 selected assets. The 4,096 × 4,096 sheet's 65,536 cuts
  and its gaps search run on the UI thread untimed. That last case can freeze the app and no test would catch it.
- UX-4: the contract says "each change of a field redraws the cuts and the summary at once". The report concedes the
  build redraws only when a value is committed (Enter, focus leaving, a step button), not per keystroke. That is a
  difference marked pass with no citation. The dialog also restores every field for the session, not just "the mode
  last used". This is listed only as "open for the owner".
- UI-7: the batch end text reports any skipped image as "could not be decoded", a failed write included, so the stated
  reason can be false. This breaks the contract's "Could not …: <reason>" honesty and is uncited. After a cancelled
  Replace, the previous success text stays in the status bar: `broken-no-commands.png` shows a stale "Exported 14
  images…" while `broken.png` is selected.
- UX-8: Tab reaching Cancel and "Slice to folder…" is claimed, but no picture shows focus on either: the
  `slice-tab-order` crop leaves out the footer, and frame 13 shows a stop with no visible focus. Enter activating "Slice
  to folder…" is evidenced only from the Name field, not from a number field. The save dialog opens with focus in its
  search box, not the file name (`save-dialog.png`).
- OP-2: interaction and control states are proven only at 1280x800 dark: the menus, tooltips, focus rings, the Replace
  alert and the status texts. Light theme and 800x600 cover only the static captures.

## Scores

- Every Item Has Evidence 13: every row cites evidence that opens and mostly shows its item. UX-9's worst cases and
  UX-8's footer Tab stops are not shown, and some items rest on tests alone (which I read).
- Built Matches Promised 15: components, copy and hierarchy match closely across both themes and sizes. The
  differences are the commit-only redraw, the misleading "could not be decoded" copy for write failures, the stale
  status text, and icons that collide (the slice icon versus the grid toggle, Copy path versus Copy image).
- Every State Is Shown 10: the data states of the dialog are captured at both sizes and themes. Most worst cases are
  missing. Hover, focus, the Replace question and the status texts appear only at 1280x800 dark, and the batch Cancel was
  never pressed live.
- Deviations Are Cited 9: no row is marked deviation. Several known differences (commit-only redraw, session-wide field
  memory, Ctrl+S running the batch export, extra summary reasons, the cancelled-batch text, failed writes reported as
  undecodable) are marked pass. They cite only "ruled during the build, open for the owner", not an owner answer, a
  profile decision or an accessibility need.

Verdict: fix b6e4e8c976f35d13
