# UI proof: keyboard and error handling (darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-11-keyboard-and-errors.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-11-keyboard-and-errors.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The delta below was written before the app build (M8 row 3, R62), at feature depth: every function of the app is
reachable by keyboard and its shortcut is listed in the app, and a failure is shown to the user and written to a log
file, never dropped. The app holds all of it; the framework is unchanged. The judge round is deferred to M8's end
(profile decision 2026-12-09).

## Decisions

- 2026-12-11 — The data folder is `<exe>/data` (`ASSET_VIEWER_DATA` still overrides), nothing is copied from the
  per-user folder, and the app falls back to the per-user folder, saying so in the status line, when the executable's
  folder cannot be written. (Owner.)
- 2026-12-11 — The log is `data/logs/asset-viewer.log` through `SimpleFileSink`, rolled at 1 MB keeping 3 files.
  (Owner.)
- 2026-12-11 — One view-model method shows and logs every failure; dispatch, unobserved-task and process exceptions are
  logged and shown as "Something went wrong: <message>" with an "Open log" action, and the app keeps running except
  at process level. (Owner.)
- 2026-12-11 — F1 and a "?" bar button open a grouped "Keyboard shortcuts" overlay built from the key table; the new
  shortcuts are Ctrl+1/Ctrl+2, Ctrl+=/Ctrl+-, G/X/B/U, V/Shift+V, Ctrl+Shift+S, Ctrl+Shift+G and Ctrl+L; a test
  fails on an interactive control Tab cannot reach. (Owner.)
- 2026-12-11 — The letters act only while the search box does not have the focus, and a key whose control is
  unavailable (no model shown, a texture shown, no skeleton, no Unity materials) goes on to the focused control.
  (Claude, within the approved design.)
- 2026-12-11 — The "?" button sits at the right end of the toolbar's second row: on the first row it fell off the end
  at 800 pixels. (Claude, within the approved design.)
- 2026-12-11 — The table has an "Audio" group (Space, Left/Right, Home/End of the waveform) beside Browse, Image, Model
  and Sprites, because R62 asks for every key to be listed. (Claude, within the approved design.)

## UI/UX contract

**UI/UX depth:** feature — a shortcuts dialog, new shortcuts, Tab reach, a failure line with its log

- **UI-1** — F1, or the "?" button, opens "Keyboard shortcuts": the keys of the shell, the grid, the image inspector,
  the model view and the waveform in named groups, each key a keycap beside what it does, in both themes and sizes;
  it scrolls, and Escape or Close closes it.
- **UI-2** — An unexpected failure shows "Something went wrong: <message>" in the status bar with an "Open log" button,
  in both themes and sizes.
- **UX-1** — Ctrl+1/Ctrl+2 switch grid and list, Ctrl+=/Ctrl+- step the thumbnail size by the slider's step within
  the grid's bounds, G/X/B/U toggle the floor grid, axes, skeleton and Unity materials, V/Shift+V step the view mode,
  Ctrl+Shift+S saves the view, Ctrl+Shift+G exports GLB and Ctrl+L slices; letters do nothing while the search box has
  the focus, and a key whose control is unavailable goes on to the focused control.
- **UX-2** — Every interactive control of the shell is reached with Tab.
- **UX-3** — The tooltip of each control with a shortcut names its chord.
- **OP-1** — Every failure is written to `data/logs/asset-viewer.log` with its exception; the log rolls at 1 MB keeping
  3 files; the data folder is beside the executable unless it cannot be written.

### Worst-case data

The 150,000-file folder at 800x600 (the "?" beside six-digit kind counts), the shortcuts dialog at 800x600 (the
longest group scrolls), a failure message longer than the status line.

## Results

Walked 2026-12-11 on app commits `62864cb`, `3509f72`, `60cea23`, `7f16999` and `6666740` (framework
`615003cc5`). Board states under `.dforge/ui-ux/keyboard-and-errors/<size>-<theme>/` at both sizes and themes (32
hidden captures): `shortcuts` (F1 over the samples), `shortcuts-start` (F1 on the start page), `shortcuts-end` (the
dialog scrolled to its end), `failure` (`fail=` through `ShellViewModel.Unexpected`), `keys-browse` (Ctrl+= three
times), `keys-list` (Ctrl+2), `keys-model` (G, X, V, V on the crate: grid and axes off, Wireframe) and `keys-unity` (U
on the Unity crate: the file's materials); the worst-case folder at 800x600 dark under
`.dforge/ui-ux/keyboard-and-errors-worst/`. Opened: 1280x800 dark shortcuts, shortcuts-start, shortcuts-end and
keys-model, 1280x800 light shortcuts and failure, 800x600 dark shortcuts and keys-browse, the 800x600 light board,
800x600 light shortcuts-end, the worst case. The first captures showed two action texts cut ("then selec…", "in the
searc…"), the title icon as a faint empty box and the "?" off the toolbar at 800 pixels; all three were fixed and
captured again. Tests: `scripts/test.ps1 --filter ShellViewTests --filter ShellKeys --filter ShortcutsDialog --filter
ShellViewModelTests --filter SaveViewDialog --filter SliceDialog --filter AssetActions --filter FailureLog --filter
ModelCommands --filter ImageExportCommands` (94 passed), then the shell, key and dialog tests after the Audio group (25
passed, three runs). No live walk (owner rule: no visible app run without asking).

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/keyboard-and-errors/1280x800-dark/shortcuts.png, .dforge/ui-ux/keyboard-and-errors/1280x800-dark/shortcuts-start.png, .dforge/ui-ux/keyboard-and-errors/800x600-light/shortcuts-end.png, .dforge/ui-ux/keyboard-and-errors/1280x800-light/shortcuts.png, TheShortcutsTable_IsGroupedByWhatTheKeysActOn, TheShortcutsTable_ListsEveryCommandOnce_WithAllItsChords, TheShortcutsTable_HoldsTheControlsOwnKeys, EachGroup_HasItsHeading, EachKey_IsAKeycap_AndEachAction_IsShown | the boards open it through the key hook in code; Escape and Close are ModalDialog's own and were not pressed in a capture |
| UI-2 | pass | .dforge/ui-ux/keyboard-and-errors/1280x800-light/failure.png, .dforge/ui-ux/keyboard-and-errors/800x600-light/failure.png, AnUnexpectedException_SaysSomethingWentWrong_AndIsLogged, AFailure_OffersTheLog_UntilTheActivityChanges, OpenLog_OpensTheLogFile | at 800x600 the project path is cut to make room for the message |
| UX-1 | pass | .dforge/ui-ux/keyboard-and-errors/800x600-dark/keys-browse.png, .dforge/ui-ux/keyboard-and-errors/800x600-light/keys-list.png, .dforge/ui-ux/keyboard-and-errors/1280x800-dark/keys-model.png, .dforge/ui-ux/keyboard-and-errors/800x600-light/keys-unity.png, EachShortcut_GivesItsCommand_WhereverTheFocusIs, ALetter_GivesItsCommand_OnlyWhileTheSearchDoesNotHaveTheFocus, TheGridAndListShortcuts_SwitchTheView, TheThumbnailShortcuts_StepTheSize, TheModelsKeys_GoOnToTheFocusedControl_WhileNoModelIsShown, SteppingTheThumbnailSize_MovesItByTheSlidersStep_WithinTheGridsBounds | the model letters, Ctrl+Shift+S, Ctrl+Shift+G and Ctrl+L with an asset shown are proved by captures and code, not by a unit test (open item) |
| UX-2 | pass | EveryInteractiveControl_IsReachedWithTab | it found only `AdornedInput`, a panel around the focusable search box (dropped from the list); the splitters are not keyboard-movable (open item) |
| UX-3 | pass | ACommandsShortcutText_IsTheChordThatGivesIt (`ShellKeys.Tip`), ShellView.Model.cs, ShellView.Toolbar.cs, ShellView.Inspector.cs | tooltips are popup windows the window capture does not picture: read in the code, not seen (open item) |
| OP-1 | pass | Fail_ShowsTheMessage_AndLogsItWithTheException, ACommandThatFails_IsShownAndLogged, LogFailure_LogsWithoutChangingTheActivity, TheDataFolder_IsBesideTheExecutable_WhenItsFolderCanBeWritten, TheDataFolder_FallsBackToThePerUserFolder_WhenTheExecutablesFolderCannotBeWritten, ASeparateFolder_IsUsedAsItIs, AStartupNote_IsShownOnceTheStartupFolderIsListed_AndLogged | the 1 MB roll is SimpleFileSink's, configured and not exercised here |

UI proof: pending — the judge round is deferred to M8's end (profile decision 2026-12-09).
