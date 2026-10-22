# Win32UI Controls Backlog Round 3 — Manual Verification Checklist (2026-07-30)

**Branch:** `feat/win32ui-framework`. **Head:** `606364fb`. All 31 work commits are LOCAL and unpushed.

**Automated state at close:** `dotnet build "Darkraise Framework.slnx" --no-incremental` → **394 Warning(s) / 0 Error(s)** (unchanged from the pre-plan baseline, zero drift across every commit). Suite **9,512 passed / 0 failed / 1 skipped**, up 117 tests from 9,395.

A whole-branch review after the thirteen tasks found six more issues, five of them spanning tasks and so invisible to the per-task reviews. All six are fixed in commits `8d9c164a`..`606364fb`. The most telling one: the rename editor added for the file dialog showed a hand cursor — the same defect item G-1 fixed for `TreeView`, recurring in `ListBox` because two different tasks owned the two halves. Also fixed there: a stale cut-flag that could turn another application's Copy into a Move, a debounced refresh that could run against a disposed dialog, and `CopyDirectory` following directory junctions without a reparse-point check.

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

## Residual known limitations

Sixteen minor findings were raised during the work and triaged by the whole-branch review. Three were promoted and fixed; thirteen were judged acceptable to stand. None block handover. The ones worth knowing about:

- **The case-only rename is not atomic.** Making `readme.txt` → `README.txt` work at all requires a two-step move through a temporary name, because `File.Move` is a silent no-op for a case-only change on NTFS. If the process dies between the two steps, the file is left under a GUID-suffixed temporary name — present and recoverable, but not obviously named.
- **Cut/Copy report clipboard failures silently.** If another process is holding the clipboard, `Cut` and `Copy` fail quietly, while `Delete` and `Rename` show an error dialog. The underlying write already retries five times, so this is unlikely in practice.
- **Cut-then-Paste identifies the clipboard by exact path set.** If another application copies the *identical* file set you had cut, the dialog will move rather than copy them, because the `CF_HDROP` clipboard format carries no move-versus-copy intent. Distinguishing it needs Windows' `Preferred DropEffect` format, which was deliberately left out of scope. Any other clipboard contents correctly fall back to copying.
- **`CopyDirectory` skips reparse points but has no depth cap.** That removes junction- and symlink-based cycles, which was the actual defect. A legitimately thousands-of-levels-deep real directory tree would still recurse per level and could exhaust the stack; Windows' 260-character path limit makes that very hard to reach without long-path opt-in.
- **No keyboard equivalents for the new commands.** There is no F2, Delete, or Ctrl+C/X/V binding in the file dialog, so the context menus are currently the only route. `overlays.md:346` says right-click "must never be the only way", and `modals.md`'s file-dialog keyboard section still advertises "F2 renames" — so this is a pre-existing documentation promise that is now merely unwired rather than newly broken. `TryClaimInlineEditorKey` already exists, so wiring F2 to `BeginRename` would be small.
