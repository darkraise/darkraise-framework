## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 11 / fidelity 13 / states 11 / deviations 12

# UI proof judgement: keyboard and error handling (2026-12-11)

Report: docs/dforge/ui-ux/proofs/2026-12-11-keyboard-and-errors.md (its own Delta is the contract), profile docs/dforge/ui-ux/profile.md.

## What I opened

- Screenshots: 1280x800-dark/shortcuts.png, 1280x800-dark/shortcuts-start.png, 1280x800-light/shortcuts.png, 800x600-light/shortcuts-end.png, 1280x800-light/failure.png, 800x600-light/failure.png, 800x600-dark/keys-browse.png, 800x600-light/keys-list.png, 1280x800-dark/keys-model.png, 800x600-light/keys-unity.png, keyboard-and-errors-worst/800x600-dark/worst-case.png.
- Boards: board-800x600-light.png, board-800x600-dark.png (each shows the eight states: shortcuts, shortcuts-start, shortcuts-end, failure, keys-browse, keys-list, keys-model, keys-unity).
- Tests (app repo, tests/DarkraiseAssetViewer.Tests): ShellKeysTests.cs, ShellViewTests.cs, ShortcutsDialogTests.cs, FailureLogTests.cs (DataLocationTests.cs by name only, as cited).
- Code: ShellView.Toolbar.cs, ShellView.Model.cs, ShellView.Inspector.cs, App.cs (log sink and exception hooks).

## Per item

- **UI-1**: the dialog is shown in both themes and both sizes with the five named groups (Browse, Image, Model, Sprites, Audio), keycaps beside sentence-case actions, a scrollbar, and the scrolled end (shortcuts-end). `ShortcutsDialogTests` and `ShellKeysTests` confirm the headings, the keycaps and that every command is listed. Not proven: Escape or Close closing it (no test and no capture; the report says these were "not pressed"). The "?" button opening it is also unproven: the button is visible and wired in ShellView.Toolbar.cs:90, but no test or capture presses it.
- **UI-2**: "Something went wrong: The thumbnail cache could not be read" with an "Open log" action appears in the status bar at 1280x800 and 800x600, in light and dark (the dark captures are on the board). `AnUnexpectedException_SaysSomethingWentWrong_AndIsLogged` and `OpenLog_OpensTheLogFile` back it. This is proven. The worst case "a failure message longer than the status line" has no capture (see States).
- **UX-1**: shown: Ctrl+= in keys-browse (larger thumbnails), Ctrl+2 in keys-list, and G/X/V/V in keys-model (grid and axes toggles off, Wireframe). keys-unity is consistent with U (the Unity materials toggle is off). The tests prove the key-to-command mapping for every chord and that letters are suppressed while the search box has the focus. `TheGridAndListShortcuts_SwitchTheView` and `TheThumbnailShortcuts_StepTheSize` cover the grid, list and thumbnail keys, and `TheModelsKeys_GoOnToTheFocusedControl_WhileNoModelIsShown` covers keys passing on to the focused control when no model is shown. Not proven with an asset shown: B, Shift+V, Ctrl+Shift+S, Ctrl+Shift+G and Ctrl+L have no capture and no test of their effect. The report itself calls this an "open item" but marks the row pass. The "a texture shown / no skeleton / no Unity materials" pass-on cases from the decision are untested.
- **UX-2**: `EveryInteractiveControl_IsReachedWithTab` only asserts `Focusable` on a fixed list of control types. That does not show Tab order or that focus is visible. The report also admits the splitters (interactive in every capture) are not keyboard-reachable, yet marks the row pass. There was no keyboard walk.
- **UX-3**: the test proves only the `ShellKeys.Tip` format. In the code, the "Open folder" button (Ctrl+O) has no tooltip naming its chord, and neither has the search box (Ctrl+F), which has only its placeholder. ShellView.Toolbar.cs:39 and :43 have no tooltip, unlike the controls at :65-91. That contradicts "the tooltip of each control with a shortcut names its chord".
- **OP-1**: proven. `FailureLogTests` covers logging with the exception (Fail, Unexpected, LogFailure, a failing command, the startup note), and `DataLocationTests` covers the data folder beside the executable and its fallback. App.cs:56-60 configures `data/logs/asset-viewer.log` with the size limit and retained count 2 (the current file plus 2 rolled ones, 3 files). The 1 MB roll itself is configured but not exercised; that is acceptable as framework behaviour.

## Differences I found

- The contract says Ctrl+=/Ctrl+-, but the shortcuts dialog and the thumbnail tooltip show "Ctrl++" (and the test pins `ShortcutText(LargerThumbnails) == "Ctrl++"`). This copy difference is not cited in the Decisions.
- The "?" button on the toolbar's second row, and the Audio group, are cited decisions (Claude, within the approved design). These are fine.
- The shortcuts dialog has no title icon; the Delta promised none, so this is fine.

## Criteria

- **Every Item Has Evidence (11)**: every item has a row, but UI-1 (Escape, Close and the "?" button), UX-1 (five chords with an asset shown) and UX-3 (tooltips are code-read only, and the code shows gaps) are partly unevidenced. None of these rows is marked unverifiable with an `**Accepted by:**` line.
- **Built Matches Promised (13)**: the dialog, keycaps, groups, failure line and Open log match the promise and the design system in both themes. The UX-3 promise is not built for Open folder and search, and the chord copy "Ctrl++" differs from the contract.
- **Every State Is Shown (11)**: the dialog's start, scrolled and over-content states and the six-digit worst case are shown. Missing: the "failure message longer than the status line" worst case, any keyboard-focus or focus-visibility capture, the dialog closing, and a keyboard-only walk (only a `Focusable` proxy test).
- **Deviations Are Cited (12)**: the toolbar row and the Audio group are cited. "Ctrl++" for Ctrl+= is uncited, and three rows (UX-1, UX-2, UX-3) carry self-declared "open items" yet are marked pass.

## Disputed items

- UI-1: no evidence that Escape or Close closes the dialog, nor that the "?" button opens it; the captures open it through the key hook in code.
- UX-1: B, Shift+V, Ctrl+Shift+S, Ctrl+Shift+G and Ctrl+L with an asset shown have no capture and no test of their effect, only the chord-to-command mapping (the report's own "open item").
- UX-2: the test checks only `Focusable` on listed types, not Tab reach or visible focus. The splitters are interactive and, by the report's own note, not keyboard-reachable.
- UX-3: the "Open folder" button (Ctrl+O) and the search box (Ctrl+F) have no tooltip naming their chord (ShellView.Toolbar.cs:39, :43), and the thumbnail and dialog copy reads "Ctrl++" where the contract's chord is Ctrl+=.

Verdict: fix b6e4e8c976f35d13
