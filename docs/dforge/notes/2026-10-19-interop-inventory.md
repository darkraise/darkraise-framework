# Win32 interop dedupe (XP-9): inventory record

Spec: docs/superpowers/specs/2026-10-19-win32-interop-dedupe-design.md. Base: HEAD 0be3b3cc. The per-entry-point
inventory (spec 4.2, appendices A and B, rule 9 and rule 2 checks) is the tables of the plan's XP-9 tasks for phases
3 to 5; this note holds what was measured.

## Guard red output (master)

`InteropDeclarationTests` with every allowlist empty, on the branch before any dedupe change:

```text
fact 1, one declaring type per entry point: offenders not in the allowlist (remove the duplicate): [DWRITE!DWriteCreateFactory, GDI32!BitBlt, GDI32!CreateCompatibleBitmap, GDI32!CreateCompatibleDC, GDI32!CreateDIBSection, GDI32!CreateFont, GDI32!CreatePen, GDI32!CreateSolidBrush, GDI32!DeleteDC, GDI32!DeleteObject, GDI32!SelectObject, GDI32!SetBkMode, GDI32!SetTextColor, GDIPLUS!GdipBitmapLockBits, GDIPLUS!GdipBitmapUnlockBits, GDIPLUS!GdipDisposeImage, GDIPLUS!GdipGetImageHeight, GDIPLUS!GdipGetImageWidth, GDIPLUS!GdiplusStartup, KERNEL32!GetCurrentThreadId, KERNEL32!GetModuleHandle, KERNEL32!GlobalAlloc, KERNEL32!GlobalFree, KERNEL32!GlobalLock, KERNEL32!GlobalUnlock, KERNEL32!OpenProcess, SHELL32!DragQueryFile, SHELL32!Shell_NotifyIcon, SHLWAPI!SHCreateMemStream, USER32!AllowSetForegroundWindow, USER32!BeginPaint, USER32!ClientToScreen, USER32!CloseClipboard, USER32!CreateWindowEx, USER32!DefWindowProc, USER32!DestroyIcon, USER32!DestroyWindow, USER32!DispatchMessage, USER32!EmptyClipboard, USER32!EnableWindow, USER32!EndPaint, USER32!FillRect, USER32!FlashWindowEx, USER32!GetAncestor, USER32!GetClassName, USER32!GetClientRect, USER32!GetClipboardData, USER32!GetCursorPos, USER32!GetDC, USER32!GetDlgItem, USER32!GetDpiForWindow, USER32!GetForegroundWindow, USER32!GetKeyState, USER32!GetKeyboardLayout, USER32!GetKeyboardState, USER32!GetMessage, USER32!GetMonitorInfo, USER32!GetParent, USER32!GetSystemMetrics, USER32!GetWindowLongPtr, USER32!GetWindowRect, USER32!GetWindowText, USER32!GetWindowTextLength, USER32!InvalidateRect, USER32!IsClipboardFormatAvailable, USER32!IsIconic, USER32!IsWindow, USER32!IsWindowEnabled, USER32!IsWindowVisible, USER32!IsZoomed, USER32!KillTimer, USER32!LoadCursor, USER32!MessageBox, USER32!MonitorFromPoint, USER32!MonitorFromWindow, USER32!MoveWindow, USER32!OpenClipboard, USER32!PostMessage, USER32!PostQuitMessage, USER32!RegisterClassEx, USER32!ReleaseDC, USER32!ScreenToClient, USER32!SendMessage, USER32!SendMessageTimeout, USER32!SetClipboardData, USER32!SetFocus, USER32!SetForegroundWindow, USER32!SetLayeredWindowAttributes, USER32!SetTimer, USER32!SetWindowLongPtr, USER32!SetWindowPos, USER32!ShowWindow, USER32!SystemParametersInfo, USER32!ToUnicodeEx, USER32!TranslateMessage, USER32!UpdateWindow]; allowlisted but no longer offenders (remove them from the allowlist): []
fact 2, one method name and one SetLastError setting per entry point: offenders not in the allowlist (remove the duplicate): [USER32!GetMonitorInfo, USER32!SendMessage]; allowlisted but no longer offenders (remove them from the allowlist): []
fact 3, one interface per COM IID: offenders not in the allowlist (remove the duplicate): [53737037-6d14-410b-9bfe-0b182bb70961, 9c906818-31d7-4fd3-a151-7c5e225db55a, a84cee02-3eea-4eee-a827-87c1a02a0fcc, b859ee5a-d838-4b5b-a2e8-1adc7d93db48, eaf3a2da-ecf4-4d24-b644-b34f6842024b, ef8a8135-5cc6-45fe-8825-c5a0724eb819]; allowlisted but no longer offenders (remove them from the allowlist): []
fact 4, one interop type per simple name: offenders not in the allowlist (remove the duplicate): [BITMAPINFOHEADER, FLASHWINFO, GdiplusStartupInput, ICONINFO, IDWriteFactory, IDWriteFontCollection, IDWritePixelSnapping, IDWriteTextFormat, IDWriteTextLayout, IDWriteTextRenderer, MONITORINFO, MSG, NativeConstants, NativeMethods, PAINTSTRUCT, POINT, RECT, SIZE]; allowlisted but no longer offenders (remove them from the allowlist): []
fact 5, every DirectWrite type in Darkraise.Win32UI.Graphics.Direct2D: offenders not in the allowlist (remove the duplicate): [Darkraise.Win32UI.Imaging.DWrite, Darkraise.Win32UI.Imaging.DWriteClusterMetrics, Darkraise.Win32UI.Imaging.DWriteGlyphOffset, Darkraise.Win32UI.Imaging.DWriteGlyphRun, Darkraise.Win32UI.Imaging.DWriteHitTestMetrics, Darkraise.Win32UI.Imaging.DWriteMatrix, Darkraise.Win32UI.Imaging.DWriteTextMetrics, Darkraise.Win32UI.Imaging.DWriteTextRange, Darkraise.Win32UI.Imaging.IDWriteFactory, Darkraise.Win32UI.Imaging.IDWriteFontCollection, Darkraise.Win32UI.Imaging.IDWriteFontFamily, Darkraise.Win32UI.Imaging.IDWriteGlyphRunAnalysis, Darkraise.Win32UI.Imaging.IDWriteLocalizedStrings, Darkraise.Win32UI.Imaging.IDWritePixelSnapping, Darkraise.Win32UI.Imaging.IDWriteTextFormat, Darkraise.Win32UI.Imaging.IDWriteTextLayout, Darkraise.Win32UI.Imaging.IDWriteTextRenderer]; allowlisted but no longer offenders (remove them from the allowlist): []
```

Cross-check: fact 1 lists 96 keys (spec section 2 counted 95 at 1f2cacb0; the upstream merge 0be3b3cc added
USER32!AllowSetForegroundWindow), fact 4 lists the 18 struct, holder and COM names of the plan's Contracts.
Automation's LOGFONT is reachable only through CHOOSEFONT.LpLogFont (an nint), so fact 4 cannot see it; nor can it
see copies under another name (WINRECT, the imaging Rect, GdipRect, BitmapData, WNDCLASSEX), which the end-of-branch
rg checks cover.

## Baselines

Recorded on `closeout-remaining` before any source change (master content).

- Strict-level warnings (`tools/warnings.sh win32ui`): `total: 0`; there is no per-rule block (the file holds only that line).
- Trim, AOT and interop-generator diagnostics (Darkraise.Win32UI build, SARIF rule ids; counts are `ruleId` matches in the SARIF, which has one run and one results array, so each diagnostic appears once (single build target)): IL2026 4, IL2075 1, IL3050 3, SYSLIB1054 224, SYSLIB1092 7, SYSLIB1096 1. All 8 IL2026, IL3050 and IL2075 entries are level `error` and carry in-source `suppressions`, so those counts are raw rule-id matches including suppressed diagnostics and a later comparison must count the same way; the SYSLIB entries are level `note` with no suppressions.
- `.superpowers/run/xp9-surface-master.txt` has CRLF line endings, so anchored `rg` checks against it use `\r?$`.
- Public and protected surface of `Darkraise.Win32UI.dll`: 16623 lines.
- Files (git-ignored): `.superpowers/run/xp9-warnings-master.txt`, `.superpowers/run/xp9-analyzers-master.sarif`, `.superpowers/run/xp9-surface-master.txt`.

## Baseline captures

Captured on branch closeout-remaining (no source change from master) with `tools/capture.sh --mode dark,light --out .superpowers/run/xp9-captures/master Label CodeDisplay "Code Editor" "Tray icon"`.

- `.superpowers/run/xp9-captures/master/default_dark_071_Label.png`, `.superpowers/run/xp9-captures/master/default_light_071_Label.png`: Label: text renders (page clips at the window height, as the capture window is fixed).
- `.superpowers/run/xp9-captures/master/default_dark_025_CodeDisplay.png`, `.superpowers/run/xp9-captures/master/default_light_025_CodeDisplay.png`: CodeDisplay: text renders, highlighted C# with gutter and fold markers.
- `.superpowers/run/xp9-captures/master/default_dark_024_Code-Editor.png`, `.superpowers/run/xp9-captures/master/default_light_024_Code-Editor.png`: Code Editor: text renders (long description, toolbar, find and go-to-line sections; editor body is below the clamped window height).
- `.superpowers/run/xp9-captures/master/default_dark_132_Tray-icon.png`, `.superpowers/run/xp9-captures/master/default_light_132_Tray-icon.png`: Tray icon: text renders (buttons, notification sections, status line).

## Deviations

## End-of-branch checks

Task 130 (2026-10-20), branch closeout-remaining.

Allowlists: all five were empty before removal (awk count 0 each); fields, `// csharpier-ignore` lines and `AssertMatchesAllowlist` replaced by `AssertNoOffenders`. Guard: 6 tests pass.

Shown red (Debug, deliberate faults, reverted; `git diff --stat src` empty afterwards; guard 6/6 green again):
- `EachNativeEntryPointHasOneDeclaringType`: `fact 1, one declaring type per entry point: [USER32!GetDC]`
- `EachEntryPointHasOneNameAndOneLastErrorSetting`: `fact 2, one method name and one SetLastError setting per entry point: [USER32!SendMessage]`
The other four passed.

Build: `errors: 0  warnings: 0  exit: 0`. `tools/warnings.sh win32ui`: total 0, per-rule block identical to master (empty diff).
Analyzers (IL2xxx/IL3xxx/SYSLIB10xx), master -> branch: IL2026 4 -> 4, IL2075 1 -> 1, IL3050 3 -> 3, SYSLIB1054 224 -> 104 (fewer, expected), SYSLIB1092 7 -> 7, SYSLIB1096 1 -> 1. No rule rose, no new rule.

Public surface vs master: unfiltered diff 23 lines; filtered to Automation/AutomationApp/Core 20 lines; every filtered line is a removal of `Darkraise.Win32UI.Automation.Os.TrayIcon` or its members (`rg -v` prints nothing, exit 1; the `type` line carries a CR, so the check needs `\r?$`). The 3 other lines are additions outside those namespaces (`CheckerboardFill`, `IDrawingContext.FillCheckerboard`). No `Core.InputRouter` line. `git status --short tests` showed only InteropDeclarationTests.cs after the dump file was removed.

Acceptance rg: forbidden-names search prints nothing (exit 1); `Imaging/Interop` folder test -> 1 (absent); struct count 5 (Core/NativeMethods.Comdlg32.cs 1, Core/NativeStructs.cs 4).

Suite, Release, `tools/test.sh --project all -c Release --timeout 3600`, LFS corpus checked out (no exclusion): core 5917 total, 0 failed (18 skipped); win32ui 13432 total, 0 failed (1 skipped); editor 3492 tests in 11 shards, 0 failed; exit 0. `git diff --stat master..HEAD -- tests/assets` prints nothing.

External builds (neither repo edited; `git status --short` empty in both):
- ../darkfoto/darkfoto.sln: `errors: 0  warnings: 0  exit: 0`.
- ../darkraise-modder/DarkraiseModder.slnx: FAILED, 1 error: `ImagingHost.cs(79,17): error CS0117: 'EditorSessionOptions' does not contain a definition for 'ShowDevelop'`. Not caused by this work: `ShowDevelop` is also gone on master (README "Upgrading a host that used ShowDevelop"), `EditorSessionOptions.cs` is not in `git diff --name-only master..HEAD`, and the type is unrelated to Win32 interop. The modder uses only `Automation.Input.Clipboard` from `Darkraise.Win32UI.Automation`; darkfoto uses none.

Process check: `tools/orphans.ps1` -> no darkraise processes; build server shut down.

## Live checks

Recorded 2026-10-20 on branch closeout-remaining (HEAD 998a734b at the start).

### Captures against master (Step 1)
Eight PNGs (Label, CodeDisplay, Code Editor, Tray icon; dark and light) in `.superpowers/run/xp9-captures/branch/`, each opened beside its master capture in `.superpowers/run/xp9-captures/master/`. Seen: the same text in the same places in all eight pairs; no visible difference.

### The Win32UI Demo, driven through tools/drive.ps1 (Step 2)
- CodeDisplay clipboard (Code Editor page): seen. Click into the editor, Ctrl+A, Ctrl+C: `Get-Clipboard` held the editor's 660-character text (the sentinel set beforehand was replaced). Ctrl+X: the clipboard still held the 660 characters and the editor was empty (`.superpowers/run/xp9-live/cut.png`). Ctrl+V: the text was back (`.superpowers/run/xp9-live/paste.png`). Also `selected.png`, `editor-scrolled.png`.
- Window drag: seen. After `restore`, `drag 592 18 692 18` moved the window from client origin 164,156 to 264,156 (100 px right, size unchanged), exit 0 (`moved.png`).
- Window resize: seen. `drag 1182 790 1132 740` shrank the client from 1184x792 to 1134x742 (50 px each direction), origin unchanged, and the page repainted at the new size (`resized.png`).
- Tray icon page: seen. "Show in tray" then the native balloon "Info" button: the page's status read `Last event: Tray icon registered` (`.superpowers/run/xp9-live/tray-after.png`). The tooltip change: not run: the page has no control that changes the tooltip.
- Tray icon left click, right click, the context menu and the tooltip hover: not run: input to the shell's notification area, which only the demo may receive.
- Incident (own mistake, not a defect): in a first Tray icon attempt I clicked "Hide window" at a stale coordinate; the demo window hid, and drive.ps1 exits 4 (no visible window) with no way to restore it without shell input. I stopped that demo (pid 11900), started a fresh one (pid 7408) and repeated the page's steps; the results above are from the second run. First-run shots: `tray-page.png`, `tray-shown.png`, `tray-balloon.png`.
- File drag: not run: a file drag needs a drag source outside the demo (Explorer). Covered by `OleDropTargetTests` (a genuine HDROP through Core's `DragQueryFileW`) and `ClipboardTests.SetFiles_ReturnsTrue_AndRoundTripsThroughRealClipboard` (the `char[]` overload).
- Input dialog OK (`WM_COMMAND` `IDOK`) and token cancellation (`WM_CLOSE`): cited, not driven: `AutomationDialogDesktopTests`.

### The Automation Helper, looked at without input (Step 3)
Navigated with UI Automation `SelectionItemPattern.Select` only; screenshots read screen pixels. The script reported 6 navigation items, named by the view model type name (WPF's list item name), one PNG each in `.superpowers/run/xp9-live/`:
1. `WindowFinderViewModel` (Find Window) -> `helper-1.png`: renders; the Window Tree is empty on open.
2. `ElementInspectorViewModel` (Find UI Element) -> `helper-2.png`: renders.
3. `ImageFinderViewModel` (Find Image) -> `helper-3.png` (not opened).
4. `ScreenCaptureViewModel` (Screen Capture) -> `helper-4.png`: renders.
5. `ColorPickerViewModel` (Color Picker) -> `helper-5.png`: renders.
6. `InputRecorderViewModel` (Input Recorder) -> `helper-6.png` (not opened).
No error dialog and no early exit. Crosshair window pick, element hover, region capture and colour pick: not run: needs pointer input to the Automation Helper, which tools/drive.ps1 does not drive.

Deviation from spec section 9: the Automation input dialog is not shown from a throwaway console program. OK (WM_COMMAND IDOK) and token cancellation (WM_CLOSE) are covered by AutomationDialogDesktopTests; the Cancel button (ID_CANCEL) and typing into the field are not covered: no sample opens the dialog, and G16 allows live input only to the Win32UI Demo.
