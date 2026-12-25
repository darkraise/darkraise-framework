# The replay of `guides-carry.py`, 2026-12-26

Read only, on the working tree of phase 6; nothing was carried, because the run merges nothing (`deferred.md` 2). Again with
`python tools/guides-carry.py $(git merge-base HEAD <side>) <side>`.

## `master` (657774c09, merge base 94977d8fe): 14 lines added, 10 removed; "17 left"

7 replace a line, 7 are added, 3 are removed: 7 + 7 = 14 and 7 + 3 = 10, so no line is without a place.

| Line of master | What happens | Where |
|---|---|---|
| Exception 2026-10-05, Automation window tests, now with `"InputSink"` | replaces line 12 | `tests/CLAUDE.md` |
| Exception 2026-10-21, `TextareaImeTests` | replaces line 13 | `tests/CLAUDE.md` |
| Exception 2026-12-23, `Clipboard` calls | added | `tests/CLAUDE.md` |
| Exception 2026-12-23, input dialogs on a `PrivateDesktop` | added | `tests/CLAUDE.md` |
| Real input needs `DARKRAISE_REAL_INPUT=1` | added | `tests/CLAUDE.md` |
| `Windows/` | replaces line 43 | `src/Darkraise.Win32UI/CLAUDE.md` |
| `Input/` | replaces line 44 | `src/Darkraise.Win32UI/CLAUDE.md` |
| `Screen/` | replaces line 45 | `src/Darkraise.Win32UI/CLAUDE.md` |
| `Screen/`, graphics capture | added | `src/Darkraise.Win32UI/CLAUDE.md` |
| `Capture/` | added | `src/Darkraise.Win32UI/CLAUDE.md` |
| `Ocr/` | added, and the old one, line 46, removed: too different to be shown as a pair | `src/Darkraise.Win32UI/CLAUDE.md` |
| `Triggers/` | replaces line 47 | `src/Darkraise.Win32UI/CLAUDE.md` |
| `Process/` | added, and the old one, line 51, removed: as `Ocr/` | `src/Darkraise.Win32UI/CLAUDE.md` |
| `AutomationApp/` | removed, line 54 | `src/Darkraise.Win32UI/CLAUDE.md` |
| The Win32UI root namespace, without `AutomationApp` | replaces line 58 | `src/Darkraise.Win32UI/CLAUDE.md` |

## `feat/gamed-studio` (002d5484b, merge base 3fbcfb2dc): 4 lines of its own; "4 left"

| Line of the branch | What happens | Where |
|---|---|---|
| `Text/`, now with TOML, JSON and `SettingsText` | both sides changed it; the names that no guide has are printed | `src/Darkraise/Text/CLAUDE.md` |
| Heading `Terminal` | added, a section the table does not know | `src/Darkraise.Terminal/CLAUDE.md`, a new guide with a line in the map |
| The text on `Darkraise.Terminal` and `Darkraise.Win32UI.Terminals` | added | the same new guide |
| The core namespaces, now with `.Toml`, `.Json` and `.Settings` | both sides changed it | `src/Darkraise/CLAUDE.md` |

The tool names `src/Darkraise.Win32UI/CLAUDE.md` for the Terminal section, the guide of the section before it; the recipe sends
a whole new section about a folder of its own to that folder.
