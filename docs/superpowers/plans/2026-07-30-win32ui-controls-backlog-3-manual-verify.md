# Win32UI Controls Backlog Round 3 — Manual Verification Checklist (2026-07-30)

**Branch:** `feat/win32ui-framework`. **Head:** `c0527692`. All 25 work commits are LOCAL and unpushed.

**Automated state at close:** `dotnet build "Darkraise Framework.slnx" --no-incremental` → **394 Warning(s) / 0 Error(s)** (unchanged from the pre-plan baseline). Suite **9,500 passed / 0 failed / 1 skipped**, up 105 tests from 9,395.

Everything below needs eyes on a running app — cursor shape, hover fill, hairline bleed, flicker, and repeated theme toggling are not observable headlessly.

```
dotnet run --project samples/Darkraise.Win32UIDemo
```

## Checklist

| # | Page / surface | What to check | Backlog ID |
|---|---|---|---|
| 1 | CascadeSelect | Drill one level in. The back header row (`< ParentName`) shows a hand cursor and a hover fill, like the rows below it. | A-1 |
| 2 | Any list | Rows show the hand cursor; empty space below the last row shows the normal arrow. Check a ComboBox dropdown and MultiSelect too — this changed framework-wide. | D-4 |
| 3 | TreeView | Press F2 on a node. The pointer over the open editor is an I-beam. Move to another row — it returns to the hand. | G-1 |
| 4 | Slider | Toggle light/dark ten times. The page height does not grow. Then check a slider given both an explicit width and height with ticks — that variant was separately broken. | E-1 |
| 5 | Field | A horizontal Field's label sits vertically centred on its input, with no `LabelAlign` set. | C-1 |
| 6 | TextBox | Toggle the dock panes repeatedly. The suffix-button field does not flicker or change size. | F-1 |
| 7 | WindowDialog | The footer hairline reaches both edges of the dialog, with even air above and below it. | H-1, H-2 |
| 8 | WindowDialog | Side by side with Dialog and AlertDialog: all three footers read identically below the body. | H-2 |
| 9 | DataGrid | Edit a number cell. The stepper is visible and arrow keys still step. **Judge the width** — see the note below. | B-1 |
| 10 | DataGrid | Change a dropdown value and a date. Both appear in the cell immediately. For the date, navigate to another month *first*, then pick — that path was separately broken. | B-2 |
| 11 | File dialog | Type quickly in Search. The listing settles once when you stop, not per keystroke. Press Enter mid-type — it searches immediately. Clear the box — the full listing returns with no lag. | D-1 |
| 12 | File dialog | Right-click a file: Rename, Delete, Cut, Copy, Copy path, Copy name. No Open entry. | D-2 |
| 13 | File dialog | Right-click empty space: New folder, Refresh, Paste. At the drives view, New folder and Paste are greyed out. | D-3 |
| 14 | File dialog | Copy a file in Explorer, then Paste in the dialog. It lands. | D-2, D-3 |
| 15 | File dialog | Cut a file in the dialog, paste into another folder. It moves rather than copies. | D-2, D-3 |
| 16 | File dialog | Rename a file changing only its capitalisation (`readme.txt` → `README.txt`). The new casing sticks. | D-2 |
| 17 | File dialog | Right-click the scrollbar of an overflowing list. No menu appears and the selection does not change. | D-2 |

## One judgement call for you, at item 9

The DataGrid number stepper now shows, as you asked. The cost, measured during implementation: in a 60px-wide column at Compact density the field gets 32px and the stepper 28px. After the field's own inner padding that leaves roughly 16px of glyph room — about one to two characters — so a three-digit value scrolls within the field while typing.

`DataGridColumn` has no minimum-width clamp, so a narrower user-configured column gets tighter still. The "it fits" verdict is scoped to 60px, not a general guarantee. If it reads too cramped in practice, the alternatives are to keep the stepper and set a sensible minimum column width, or to revert to the hidden stepper the old `data.md` recipe specified.

## Two things found along the way that are not part of this backlog

**A recurring measure defect family.** `Control.ArrangeOverride` writes arranged bounds into the same fields `Width`/`Height` read, so any `MeasureOverride` reading them reports its last-arranged size rather than its natural one. This was the direct cause of two of your reported bugs — the Slider growth and the TextBox flicker — and both are fixed. Still unfixed: `Panel.MeasureOverride` (`Panel.cs:190`, which bites `AdornedInput` when the wrapper itself carries an explicit width, e.g. `DashboardShellViewModel.cs:152`), `Button.MeasureOverride` (`Button.cs:545`), `Icon.MeasureOverride` (`Icon.cs:157-161`), and `TextBox`'s height axis (`TextBox.cs:1306`, the latent twin of the width fix). `Button` and `Icon` were already recorded as unfixed during Round 2 on 2026-07-28. A dedicated sweep would close the family.

**A pre-existing flaky test.** `DWriteEllipsisTrimmingTests.ApplyEllipsisTrimming_OnARealTextFormat_PersistsCharacterTrimming` fails roughly one run in fifteen with a `NullReferenceException` inside a Direct2D/DWrite COM call. It surfaced during a stability check in this plan but predates it and touches nothing this work changed.

## Deferred minor findings

Recorded in `.superpowers/sdd/2026-07-30-win32ui-controls-backlog-3-plan/progress.md`, triaged by the final whole-branch review. None block merge. The notable ones: the two-step case-only rename is non-atomic, so a crash between its two moves would strand the file under a temporary name; clipboard-write failures are surfaced silently in Cut/Copy while Delete and Rename show an error; and `IsSameOrDescendant` is a lexical path check, so a directory junction pointing back into the source would defeat it.
