# Win32 interop dedupe and the two TrayIcon classes (XP-9)

**Status:** approved by owner ruling 2026-10-19 ("resolve all items you can"; follow-on XP-9 to be built), pending review

**Revision 2 (2026-10-19):** the judge-opus review's findings are folded in ("ready after the listed changes"):

- The inventory and merge rules now cover all 95 entry points with more than one declaring type, not only the 66 Core and Automation pairs. This adds `WinApi`, `InputDialogHelper`, `CodeClipboard`, `ImageLoader`, `OsdRect`, `CrashDump` and `WicInterop` (sections 4.2 and 4.5, appendix B), including the `TIMERPROC` delegate rule, `WinApi`'s names, overloads and default parameters, and the `OpenProcess` overload hazard.
- A `LibraryImport` copy always wins over a `DllImport` copy (section 4.4).
- The DirectWrite slot table is corrected for `Draw`, `HitTestPoint`, `FindFamilyName` and `GetSystemFontCollection`, and rule 4 is written in both directions; section 6.3's premise is corrected.
- Phases 3 and 4 are reordered, so that the duplicates are aligned before the namespace fold and the fold compiles (section 8).
- The guard gains a fact for one name and one `SetLastError` setting per entry point, replaces the 300-import floor with named entry points, normalises A/W suffixes, and scopes the name fact to interop types (section 7).
- The struct copies in `InputDialogHelper` and `ImageLoader` are added, with merge rules (section 4.3), and the input dialog joins the live checks.
- Minor fixes: every `RegisterClassW` user is named; the `NIM_*` and `NIF_*` constants are deleted in phase 2; call sites where a retyped constant could switch overload are inventoried; and every last-error reader is checked for an intervening call (this found one, in `RegisteredHotkey`). The `rg` acceptance checks are scoped to `src/`.

**Source:** framework closeout spec `docs/superpowers/specs/2026-10-18-framework-closeout-design.md` section 11 (XP-9, size L) and owner call OC-15 (section 12); register `docs/superpowers/registers/2026-10-18-framework-closeout.md` row 8; the original row is cross-platform register row 9 ("Optional: dedupe Win32 declarations (48 shared entry points) and the two TrayIcon classes inside Win32UI", which also covers the DirectWrite interop that spec 4 §5 duplicated). Triage facts: `docs/superpowers/notes/2026-10-18-framework-closeout-triage.md`, "Big items", "Row 9". This spec was drafted without owner questions; every open question was answered with the recommended option, and each such choice is listed in section 13.

**Execution strategy:** sequential. Every phase edits the same few files (`Core/NativeMethods.*.cs`, `Core/NativeStructs.cs`, `Core/NativeConstants.cs` and the guard test's allowlist), so no two phases can run side by side; and `tools/test.sh` kills every darkraise process its run started, so two plans at once would break each other's runs. The repository's standing rule applies: the plan is executed subagent-driven (`/next-phase`).

**Size:** L. About 80 files touched: the 15 files of `Automation/Interop/` and the 3 interop files of AutomationApp and imaging folded or deleted, 47 source files and 3 test files that import `Darkraise.Win32UI.Automation.Interop`, 7 files with stray copies, the 4 AutomationApp files that call `WinApi`, about 8 DirectWrite caller and implementer files, 1 new test file and the docs. About 2,200 to 3,000 lines touched, and roughly 1,000 to 1,400 lines deleted net. That estimate covers the 66 Core and Automation pairs, the 9 struct pairs, the 79 constants, the 10 `WinApi` and 41 other stray copies, the duplicated half of the DirectWrite interop, and the 144-line Automation `TrayIcon`. Almost all of it is mechanical, but two parts carry real risk: the DirectWrite vtable merge (section 6) and COM object handling on the imaging text backend's threads (section 6.3).

## 1. Goals and non-goals

Goals:

1. Inside `Darkraise.Win32UI`, every Win32 entry point (library plus entry-point name, with the A/W suffix normalised) is declared by exactly one type. Within that type, every declaration of the entry point has one method name and one `SetLastError` setting. Overloads are allowed only in that form.
2. Every Win32 struct used in interop, and every DirectWrite COM interface or struct, has exactly one declaration in the assembly. That includes copies that today carry a different name (`WINRECT`, the imaging `Rect`, the `GdipRect`, `BitmapData` and `WNDCLASSEX` copies, the imaging `DWrite*` structs).
3. There is one holder class for flat Win32 imports, `Darkraise.Win32UI.Core.NativeMethods`, with one `NativeStructs.cs` and one `NativeConstants`. The `Darkraise.Win32UI.Automation.Interop` namespace and `AutomationApp/Internals/WinApi.cs` no longer exist.
4. All DirectWrite COM declarations have one home, `Darkraise.Win32UI.Graphics.Direct2D`. `src/Darkraise.Win32UI/Imaging/Interop/` no longer exists.
5. There is one public `TrayIcon`, `Darkraise.Win32UI.Controls.TrayIcon`.
6. A test in the Win32UI suite fails whenever a duplicate comes back (section 7).
7. Behaviour does not change. The public surface of `Darkraise.Win32UI` changes by exactly the removal of `Darkraise.Win32UI.Automation.Os.TrayIcon`, and nothing else. darkfoto and darkraise-modder build unchanged against the branch.

Non-goals:

- Other assemblies. `Darkraise.Imaging.Editor` (`ClipboardInterop.cs`, `CanvasControl.cs`, `LayersTreeView.cs`) and `Darkraise.WpfEx.MaterialDesign` (`WindowMaximizeBehavior.cs`) keep their own declarations. Win32UI's interop is internal and is visible only to `Darkraise.Win32UI.Tests`; sharing it would mean either a new public API or a new `InternalsVisibleTo` grant, and neither is wanted for a handful of clipboard and key-state calls.
- Converting `DllImport` declarations that have no `LibraryImport` copy. They move unchanged (section 4.4). Their AOT status is exactly what it is today.
- Renaming public types. `Icon` (Automation.Os and Controls) and `MouseButton` (Automation.Input and Controls) also share names, but they are public API, not interop, and stay.
- Dead-code hunting. A declaration is deleted only when this work removes its last caller (for example the Automation `TrayIcon`'s `NOTIFYICONDATA`).
- Any behaviour change. Where copies of an import disagree, section 4 picks the merged form so that every caller keeps its current behaviour. The two latent declaration defects that merging corrects (section 4.5) are not observable today.

## 2. What was verified (corrections to the triage)

Each fact below was checked against master `1f2cacb0` with `rg`, a declaration scanner and `git` (2026-10-19).

| Fact | Triage | Verified |
|---|---|---|
| Entry points shared by `Core.NativeMethods` and `Automation.Interop.NativeMethods` | 66 by EntryPoint, 61 by name | 66 and 61, confirmed |
| `Core.NativeMethods` | 132 distinct entry points | 130 declarations, 128 distinct entry points (the two `SendMessageW` and two `DwmSetWindowAttribute` declarations) |
| `Automation.Interop.NativeMethods` | 12 files, 165 entry points | 165, confirmed, all `DllImport`, in 13 `NativeMethods*.cs` files; with `NativeConstants.cs` and `NativeStructs.cs` the folder holds 15 files |
| `WinApi` (AutomationApp) | 16 entry points, 10 also in Core | 16 entry points in 17 declarations (two `GetTextExtentPoint32` overloads); 10 also in Core and 10 also in Automation; called from `NativeFont.cs`, `MemoryDC.cs`, `GdiSelectObject.cs` and `FontDC.cs` |
| Duplicated structs | 5 (in the two `NativeStructs.cs`) | 9 struct names between Core and Automation: `BITMAPINFOHEADER`, `MONITORINFO`, `PAINTSTRUCT`, `POINT`, `RECT` in the two `NativeStructs.cs`, plus `MSG`, `SIZE`, `FLASHWINFO` and `ICONINFO` in Automation's `NativeMethods*.cs`. Nested copies: `WinApi.SIZE`, `WinApi.LOGFONT` (against Automation's `LOGFONT`), `WinApi.WINRECT` (a RECT); `InputDialogHelper.MSG`, `.POINT`, `.RECT` and `.WNDCLASSEX` (string `LPWStr` fields, against Core's blittable `WNDCLASSEXW`); `ImageLoader.GdiplusStartupInput` (against Core's), `.GdipRect` (against Core's `GdiRect`) and `.BitmapData` (against Core's `GdiBitmapData`). Imaging's `Rect` in `Imaging/Interop/DWrite.cs` is one more RECT |
| Stray copies outside the three holders | not counted | 95 entry points have more than one declaring type in the assembly. Besides the holders: `Automation/Dialog/InputDialogHelper.cs` (25 private imports, 23 duplicated), `Automation/Screen/ImageLoader.cs` (7 GDI+ imports, 6 duplicated with Core), `Controls/CodeHighlighting/CodeClipboard.cs` (10 `LibraryImport` clipboard and global-memory imports, all duplicated with Automation), `Automation/Os/OsdRect.cs` (`GetCurrentThreadId`), `Diagnostics/CrashDump.cs` (`OpenProcess`, `LibraryImport`), `Imaging/Wic/WicInterop.cs` (`SHCreateMemStream`, `LibraryImport`), and `DWriteCreateFactory` in both `D2DFactoryManager.cs` and `Imaging/Interop/DWrite.cs`. Appendix B lists every stray pair |
| Constants | not counted | 79 names in both constant sets; no value differs; 35 differ in type (Automation declares the `WM_*` messages, `SRCCOPY` and `MONITOR_DEFAULTTO*` as `int`, Core as `uint`; `CLEARTYPE_QUALITY` and `DEFAULT_CHARSET` the other way) |
| Signature drift in the 66 pairs | risk named | 34 pairs agree on parameter types and `SetLastError`. 32 differ: 2 only in nullability; 13 only in `SetLastError`; 5 in name (`GetMessage`/`GetMessageW`, `PostMessage`/`PostMessageW`, `GetModuleHandle`/`GetModuleHandleW`, `Shell_NotifyIcon`/`Shell_NotifyIconW`, `GetMonitorInfo`/`GetMonitorInfoW`), three of which also differ in `SetLastError` and two in struct; 4 only in `in` versus `ref`; and 8 in data shape (`char[]` against a pointer, arrays against `byte*`/`char*`, `nuint` against `nint` timer ids, `BITMAPINFO` against `BITMAPINFOHEADER`, an `int` against a `uint` raster op). Appendix A lists them |
| Last-error readers | not stated | `ProcessMemory`, `RegisteredHotkey`, `WinEventHook`, `TriggerManager` and `CrashDump`. `RegisteredHotkey` calls `DestroyWindow` between a failed `RegisterHotKey` and its `GetLastWin32Error` read (`RegisteredHotkey.cs` around line 101), so a `SetLastError` union on `DestroyWindow` would overwrite the reported error (section 4.2 rule 2) |
| DirectWrite interfaces with the same GUID | 6 | 6, confirmed: `IDWriteFactory`, `IDWriteFontCollection`, `IDWriteTextFormat`, `IDWriteTextLayout`, `IDWritePixelSnapping`, `IDWriteTextRenderer`. Both copies use `[GeneratedComInterface]`. `IDWriteTextRenderer` is implemented on both sides: `GlyphCapture` (`Graphics/Direct2D/DirectWriteShaper.cs`) and `GlyphRasterizer` (`Imaging/Text/GlyphRasterizer.cs`) |
| DirectWrite structs declared twice | 5 | 5, confirmed (glyph offset, glyph run, text range, text metrics, hit-test metrics), under different names (`DWRITE_GLYPH_RUN` against `DWriteGlyphRun`); also `D2D1_MATRIX_3X2_F` against `DWriteMatrix` in `IDWritePixelSnapping.GetCurrentTransform` |
| Files importing `Automation.Interop` | 47 | 47 in `src`, plus 3 test files (`MouseTests`, `KeyboardInputTests`, `FinderCancellationTests`) |
| Automation `TrayIcon` consumers | none in this repo, darkfoto or the modder | None, confirmed with `rg` in all three. `TrayIconTests` and `TrayIconDemos` use the Controls one |
| Automation `TrayIcon` as public API | "removing it is a public API break" | It has never shipped under its current name. `v1.0.1` (the last tag) had `Darkraise.Automation.Os.TrayIcon` in `src/Darkraise`; the move to `Darkraise.Win32UI.Automation.Os` (`e508c813`, 2026-10-09) is unreleased, and the `[Unreleased]` 2.0.0 changelog already lists that namespace change and the `net10.0-windows` retarget as breaking |
| Interop visibility | not stated | Every interop type and import is `internal` or `private`; there is no public import. `InternalsVisibleTo` names only `Darkraise.Win32UI.Tests`. darkfoto and the modder therefore cannot reach any of it |
| What the two other repos use | not stated | darkfoto: no `Darkraise.Win32UI.Automation*` use at all. The modder: `Automation.Input.Clipboard` (public, six files), whose implementation moves onto the canonical declarations |

The name collisions between the `Darkraise.Win32UI.Core` namespace and every Automation and AutomationApp namespace are exactly the interop names above (`NativeMethods`, `NativeConstants` and the nine structs). After the merge an Automation file can import `Darkraise.Win32UI.Core` with no ambiguity.

## 3. Approaches considered

**Where the one holder lives.**

- **A. Fold everything into `Darkraise.Win32UI.Core` (chosen).** Core's set is already source-generated (`LibraryImport`, blittable structs, `[GeneratedComInterface]`), which is the form an `IsAotCompatible` library wants. It is also the documented home (`CLAUDE.md`: "Core/ ... P/Invoke: `NativeMethods.{User32,Gdi32,Dwm,Kernel32}`, `NativeConstants`, `NativeStructs`"). No Core consumer changes, and Automation consumers change one `using` line plus the call sites whose shape differs.
- B. A new neutral namespace, `Darkraise.Win32UI.Interop`, holding both sets. This is cleaner in the abstract, but every Core consumer then needs a new `using`, for no behavioural gain. Rejected.
- C. Keep two holder classes and only delete duplicates from one. The two `NativeMethods` and `NativeConstants` classes would still collide in any file that needs both namespaces, which is the root problem, and the guard would need a permanent exception. Rejected.

**DirectWrite.**

- **A. One home in `Graphics/Direct2D`, with the Direct2D shapes canonical except where the slot rule says otherwise (chosen).** The Direct2D copy is the complete one: `IDWriteTextLayout : IDWriteTextFormat` matches `dwrite.h`, and its slots carry real signatures where the imaging copy has zero-parameter slot holders.
- B. The imaging shapes canonical (flat `IDWriteTextLayout`, slot holders). Rejected: it would replace real signatures the Direct2D side calls with placeholders.
- C. Leave the interfaces duplicated and dedupe only `DWriteCreateFactory` and the structs. This has the lowest risk, but it leaves the `IDWriteFactory` ambiguity trap that spec 4 §5 warned about, and the owner chose row 9 with its DirectWrite part included. Rejected.

**The guard.**

- **A. A reflection test over the built Win32UI assembly (chosen).** It reads each declaration's `LibraryImportAttribute`, or its `DllImportAttribute` for a `DllImport` declaration, so it catches an import anywhere in the assembly, including a private one in a control. `WindowsImagingAssemblyTests.CallsOnlyWindowsSystemLibraries` already reflects over the same assembly.
- B. A Roslyn analyzer in `Darkraise.Win32UI.Generators`, which already hosts DRUI020. It would fail at build time, which is earlier, but it costs an analyzer, its tests and a cross-compilation concern for rules a test covers. Rejected for now; the test can become an analyzer later if duplicates keep appearing.
- C. A source scan with regular expressions. It is fragile across multi-line attributes and generated code. Rejected.

**Ordering the fold.** Folding the Automation partial class into Core's in one step does not compile. The 13 pairs that differ only in `SetLastError` and the 2 that differ only in nullability become duplicate members (CS0111), and the 4 that differ only in `in` against `ref` become CS0663. So the copies are first aligned in place, while they are still separate classes (phase 3), and then folded, a pure move plus deletion of identical copies (phase 4). The alternative, one combined fold-and-align commit, is far larger to review and has no green midpoint. Rejected.

## 4. The canonical declaration set

### 4.1 Files and layout

- `Core/NativeMethods.<Dll>.cs`, one file per DLL (`User32`, `Gdi32`, `Gdiplus`, `Kernel32`, `Shell32`, `Ole32`, `Dwm`, `Ime`, `Winmm`, `Keyboard` as today, plus `Advapi32`, `Comdlg32` from Automation's `Dialog`, `Oleacc`, `Powrprof` from `Power`, and `DWrite` for `DWriteCreateFactory`). A file that would pass about 500 lines is split by area, as in `NativeMethods.User32.Windows.cs` and `NativeMethods.User32.Input.cs`. Automation's thematic files (`Extra`, `Menu`, `Clipboard`, `ProcessMemory`, `Shell`) are distributed by DLL.
- `Core/NativeStructs.cs` holds every flat Win32 struct and callback delegate (including `WinApi.TIMERPROC`). It may be split by DLL the same way.
- `Core/NativeConstants.cs` holds every constant from both constant sets and from `WinApi`. Constants that today sit inside Automation's `NativeMethods` (for example `IDI_APPLICATION`) stay in `NativeMethods` unless they collide with a `NativeConstants` name.
- Non-import helpers that live in the interop files today (`KnownFolderIds`, the `IAccessible` COM interface, `WinApi.DrawText`'s span wrapper) move with them into the Core namespace. A helper used by one class only may move into that class.
- The files are moved with `git mv` where a file survives mostly whole, so history follows them.

### 4.2 Which copy wins

For each entry point declared in more than one place:

1. **Form:** a `LibraryImport` copy wins over any `DllImport` copy (section 4.4). Among `LibraryImport` copies, Core's wins. Among `DllImport`-only copies (Automation against `WinApi` or `InputDialogHelper`), Automation's wins.
2. **`SetLastError`:** the merged declaration sets `SetLastError = true` if any copy set it. Phase 3 checks every last-error reader (`ProcessMemory`, `RegisteredHotkey`, `WinEventHook`, `TriggerManager`, `CrashDump`) for a call that runs between the failing call and the read and that the union turns into a `SetLastError` call. Today that is one site: `RegisteredHotkey` calls `DestroyWindow` (whose Core form sets `SetLastError`) after a failed `RegisterHotKey` and before `GetLastWin32Error`. That site captures the error into a local before `DestroyWindow`, so the reported code stays `RegisterHotKey`'s. Any further site found is fixed the same way and recorded in the inventory.
3. **Name:** Core's name wins (`GetMessage`, `PostMessage`, `SendMessage`, `GetModuleHandle`, `Shell_NotifyIcon`, `GetMonitorInfo`, `SystemParametersInfo`, `CreateFontW`); otherwise the Automation name (`SendMessageTimeoutW`). Callers are renamed. Core's own `SendMessageString` becomes a `SendMessage` overload (`string lParam`), so that one entry point has one name (guard fact 2). This is safe: `nint` cannot take `null`, so no existing call can switch overload.
4. **`in` against `ref`:** C# cannot overload on these, so the Core form stays and callers adapt. A Core `in` is widened to `ref` only where the API writes through the pointer, and the inventory row names the API's documented direction. Of the four pairs today (`DispatchMessageW`, `TranslateMessage`, `EndPaint`, `FillRect`), none writes through that parameter. `CreateDIBSection` also differs in `in`/`ref`, but it takes a different struct and falls under rule 5.
5. **Different data shape:** the merged class carries both shapes as overloads of the one entry point, with one name and one `SetLastError` setting. Where a `LibraryImport` copy exists, the overloads are `LibraryImport` with blittable parameter types. These cover `MONITORINFOEX` (whose `ByValTStr` name becomes a `fixed char[32]`), `BITMAPINFO`, the `char[]` buffers of `GetClassNameW` and `DragQueryFileW` (`[Out] char[]`), and `SystemParametersInfo`'s `nint pvParam` (`WinApi`) beside Core's `ref int`. Where the caller can use the canonical shape with no new `unsafe` code, the caller adapts instead and no overload is added: `KillTimer` and `SetTimer` (`nuint` to `nint`), `BitBlt` (an `int` raster op to `uint`), `GetKeyboardState` and `ToUnicodeEx` (an array to a pinned pointer), the GDI+ `out int` width and height against `out uint`, `SetTextColor` (`int` to `uint`), and `SendMessageTimeoutW` (`int` message and timeout to `uint`).
6. **Delegates:** an import whose only difference is a managed delegate parameter keeps that form as a `DllImport` overload inside the holder, with the same name and the union `SetLastError`. Today this is `WinApi.SetTimer(..., TIMERPROC)` beside Core's `SetTimer(..., nint)`. The delegate's marshalling and its lifetime (the caller already keeps the delegate in a field) are then exactly as today. The alternative, `Marshal.GetFunctionPointerForDelegate` with the delegate kept alive by the caller, would add a hand-written lifetime rule for no gain. Rejected.
7. **Default parameters:** the canonical declaration takes none. `WinApi.CreateFont`'s fourteen defaulted parameters go; its callers (`NativeFont.cs`) pass every argument explicitly, cast to Core's `uint` types. `DrawIconEx`'s defaults stay, because it is declared once.
8. **Return-type drift:** the canonical return type is the API's documented one. Section 4.5 lists the two latent defects this corrects.
9. **Retyped constants and overloads:** where a constant changes type (section 4.3) or an argument is cast to the canonical width, the inventory lists every call site that passes it to an entry point with more than one overload (`SendMessage`, `SystemParametersInfo`, `GetMonitorInfo`, `SetTimer`), or uses it in `var` or arithmetic. Each is checked to resolve to the same native call as before. Because the overloads differ in parameter kind (`nint` against `string`, a struct against `nint`), an `int`-to-`uint` change cannot move a call between them; the check confirms that.
10. **Nullability-only differences** (`CreateWindowExW`, `CreateFontW`): the more permissive annotation (`string?`) wins.

Appendix A lists the 32 differing Core and Automation pairs, and appendix B the stray pairs, each with the rule it falls under. The plan's first phase turns both into one per-entry-point inventory table that the reviewer checks line by line.

### 4.3 Structs and constants

- **Core's definition wins** for every struct name it has. Core's are blittable: a fixed buffer in `PAINTSTRUCT`, an `int` BOOL in `ICONINFO`, `IntPtr` string fields in `WNDCLASSEXW`. Automation's use `byte[]` with `ByValArray` and `bool` with `MarshalAs`, which only runtime marshalling handles. The layouts are identical, so a `DllImport` that takes one of these structs keeps working against Core's definition. Field names follow Core's (`biSize`, `cbSize`, `rcMonitor`, `hwnd`), and callers are renamed. Members that only the other copy has, such as `RECT`'s and `POINT`'s constructors and `SIZE(int, int)`, are added to Core's struct.
- **Copies under other names:** `WINRECT`, imaging's `Rect` and `InputDialogHelper.RECT` become `RECT`; `WinApi.SIZE` becomes `SIZE`; `InputDialogHelper.MSG` and `.POINT` become Core's. `ImageLoader.GdiplusStartupInput` becomes Core's, with its `int` version field becoming Core's `uint`. `ImageLoader.GdipRect` becomes Core's `GdiRect`, and `ImageLoader.BitmapData` becomes `GdiBitmapData`. The plan compares field type, order and size for each pair before deleting the copy.
- **`WNDCLASSEX` (InputDialogHelper) becomes Core's `WNDCLASSEXW`.** The copy has `MarshalAs(LPWStr)` string fields; Core's has `IntPtr lpszClassName` and `lpszMenuName`. The caller pins the class-name string (`fixed (char* p = className)`) for the duration of the `RegisterClassExW` call, which copies the name, as documented, and passes `IntPtr.Zero` for the menu name, as it does today with `null`.
- **`LOGFONT`:** `WinApi.LOGFONT` (a `fixed char` face name, blittable) and Automation's `LOGFONT` become one struct with the blittable form. The plan checks that `CHOOSEFONT`'s use of it in the Automation font dialog still marshals as that dialog expects.
- **Constants:** one constant per name. Values never differ, as verified. Where the type differs, Core's type wins and the call sites cast (section 4.2 rule 9). Comparisons between an `int` message and a `uint` constant compile and stay correct, because every value is below 2^31. Any site that needs a cast is a compile error, never a silent change.

### 4.4 `LibraryImport` against `DllImport`, and what does not change

- **A `LibraryImport` copy always wins.** Where any copy of an entry point is `LibraryImport`, the merged declaration is `LibraryImport`, in Core's shape or the `LibraryImport` copy's shape: `CodeClipboard` (the clipboard and global-memory imports now come from it, not Automation), `CrashDump` (`OpenProcess`), `WicInterop` (`SHCreateMemStream`, same shape as Core's) and `D2DFactoryManager`/imaging (`DWriteCreateFactory`). A `DllImport` copy is never chosen over a `LibraryImport` one. The one exception is the delegate overload of section 4.2 rule 6, which is an extra overload, not a replacement.
- **Entry points with only `DllImport` copies** keep `DllImport` with their current `CharSet`, delegate and array marshalling. They move files and namespace, not form. That covers the 99 Automation-only imports and the `DllImport`-only pairs (Automation with `WinApi` or `InputDialogHelper`).
- **Entry points declared in exactly one non-holder class stay there:** the two unduplicated imports in `InputDialogHelper`, `ImageLoader`'s `GdipCreateBitmapFromFile`, `Sound`'s import, `CrashDump`'s `MiniDumpWriteDump`, `D2DFactoryManager`'s `D2D1CreateFactory`, the WIC imports. Only duplicated entry points move. Holder classes (`Automation.Interop.NativeMethods`, `WinApi`) fold whole.
- **Analyzer check:** `IsAotCompatible` turns on the trim and AOT analyzers (IL2xxx and IL3xxx), and `TreatWarningsAsErrors` makes any of them fail the build. Phase 1 records the analyzer output of a master build, including suppressed and info-level `SYSLIB10xx` interop diagnostics, through `tools/build.sh` and `tools/warnings.sh win32ui`. The final build is compared against it, and no new diagnostic of either family is allowed.
- `Controls.TrayIcon`, the message loop and every public Automation type keep their behaviour.

### 4.5 Latent declaration defects the merge corrects

Two `InputDialogHelper` declarations have the wrong return type today. The merged forms correct them with no observable change:

- `GetSystemMetrics` is declared as returning `nint`; the API returns `int`. Both call sites cast the result to `int`, which discards the undefined upper half, so the result today is right by truncation. The merged `int` form gives the same values.
- `PostQuitMessage` is declared as returning `bool`; the API returns `void`. The one call site ignores the result. The merged form is `void`.

Both are recorded in the inventory, so a reviewer sees them as deliberate.

## 5. The two TrayIcon classes (owner call OC-15)

**Decision: remove `Darkraise.Win32UI.Automation.Os.TrayIcon` in 2.0.0, in this work.** This departs from the steer (`[Obsolete]` first, removal a release later), for reasons the steer did not have:

- The type has never shipped under its current name (section 2). Every 1.x user of `Darkraise.Automation.Os.TrayIcon` must already change their `using` and target framework to move to 2.0.0, so removing it now costs them no additional breaking release.
- Under semantic versioning, "a release later" means 3.0.0. `[Obsolete]` would keep the duplicate, and the interop only it uses, for a whole major version. That interop is `NOTIFYICONDATA` with a `ByValTStr` tip, a second `Shell_NotifyIconW`, `LoadIconW` and `IDI_APPLICATION`.
- No consumer exists in this repository, darkfoto or the modder.
- It is strictly weaker than the Controls one. It always shows the generic `IDI_APPLICATION` icon, a `Tooltip` set after `Show` never reaches the shell, and it has no TaskbarCreated recovery and no context menu. Its one distinct trait is that it pumps its own thread, so it needs no message loop on the caller's thread. A script that needs that can host `Controls.TrayIcon` on a thread that pumps, which the changelog entry says.

**What the removal touches.**

- `Automation/Os/TrayIcon.cs` is deleted.
- So are the declarations whose last caller it was: Automation's `NOTIFYICONDATA`, `Shell_NotifyIconW`, `WM_TRAYICON`, the `NIM_*` and `NIF_*` constants in Automation's `NativeMethods.Shell32.cs`, and `LoadIconW` and `IDI_APPLICATION` once `rg` confirms no other caller.
- `RegisterClassW` and `WNDCLASS` stay. They are also used by `RegisteredHotkey`, `Osd` (two sites), `OsdRect` and `PopupMenu`.
- `CHANGELOG.md` gets a `### Removed` entry: "`Darkraise.Win32UI.Automation.Os.TrayIcon` (1.x `Darkraise.Automation.Os.TrayIcon`): use `Darkraise.Win32UI.Controls.TrayIcon`, created on a thread that runs a message loop".
- The `CLAUDE.md` Automation `Os/` line drops `TrayIcon`.

**If the owner keeps the steer at review,** only phase 2 changes. The class gets `[Obsolete("Use Darkraise.Win32UI.Controls.TrayIcon, created on a thread that runs a message loop. This type will be removed in 3.0.0.")]`, its interop is aligned and folded like every other Automation file, the changelog entry goes under `### Deprecated`, and a register row records the 3.0.0 removal. Every other phase stays as written.

## 6. DirectWrite

### 6.1 Home and shapes

- **Home:** `src/Darkraise.Win32UI/Graphics/Direct2D/`, namespace `Darkraise.Win32UI.Graphics.Direct2D`. `DWriteInterfaces.cs` and `DWriteGlyphInterfaces.cs` stay. A new `DWriteFontInterfaces.cs` takes the imaging-only interfaces (`IDWriteFontFamily`, `IDWriteLocalizedStrings`, `IDWriteGlyphRunAnalysis`), and a new `DWriteConstants.cs` takes the imaging `DWrite` class's DirectWrite enum values (`FontStretchNormal`, the alignment, wrapping, line-spacing, rendering, measuring and texture constants) and its `FactoryType`. `Imaging/Interop/DWrite.cs` and `DWriteText.cs` are deleted.
- **Shapes:** the Direct2D declaration of each interface is the base, and section 6.2 decides each slot. `IDWriteTextLayout` inherits `IDWriteTextFormat`, and the Direct2D names are kept, including its `_Layout` suffixes for the layout overrides of format methods such as `SetFontWeight_Layout`. Imaging callers are renamed.
- **Structs:** the `DWRITE_*` names are kept (`DWRITE_GLYPH_RUN`, `DWRITE_GLYPH_OFFSET`, `DWRITE_TEXT_RANGE`, `DWRITE_TEXT_METRICS`, `DWRITE_HIT_TEST_METRICS`). The imaging-only `DWriteClusterMetrics` and `DWriteMatrix` become `DWRITE_CLUSTER_METRICS` and `DWRITE_MATRIX`. The plan checks every field's type and order against `dwrite.h` before the imaging copy is deleted.
- **Marshalling form:** each interface keeps the string-marshalling form of the copy it is taken from. That is per-parameter `[MarshalAs(LPWStr)]` on the Direct2D interfaces and `StringMarshalling.Utf16` on the imaging-only ones; both produce the same UTF-16 ABI.
- **`DWriteCreateFactory`:** one `LibraryImport` declaration in `Core/NativeMethods.DWrite.cs`, `internal static partial int DWriteCreateFactory(int factoryType, in Guid iid, out nint factory)`. Both callers cast their factory-type enum. It is not placed on `D2DFactoryManager`, whose static COM state (`StrategyBasedComWrappers`, the factories) the imaging backend must not touch from its worker threads.

### 6.2 The slot rule

The vtable order is the declaration order, and a wrong slot corrupts every call after it, silently. So for each of the six interfaces, the plan first builds a slot table from `dwrite.h`: slot number, method, the Direct2D signature, the imaging signature, which side calls it, and which side implements it. The calls were measured for this spec:

| Interface and slot | Direct2D side | Imaging side | Rule |
|---|---|---|---|
| `IDWriteFactory.GetSystemFontCollection` | calls with `out IDWriteFontCollection`, `bool checkForUpdates` (`FontRegistry.cs`) | calls with `out nint`, `int` (`WindowsFontCatalog.cs`) | 4 (outbound) and 6 |
| `IDWriteFactory.CreateTextFormat`, `.CreateTextLayout` | calls, typed `out` interface | calls, the same types | 3 |
| `IDWriteFactory.CreateCustomFontCollection`, `.RegisterFontCollectionLoader`, `.CreateFontFileReference`, `.CreateEllipsisTrimmingSign` | calls | slot holders | 1 |
| `IDWriteFactory.CreateGlyphRunAnalysis` | declared (`IntPtr`), not called | calls with `in DWRITE_GLYPH_RUN`, `out IDWriteGlyphRunAnalysis` | 2 |
| `IDWriteFontCollection.FindFamilyName` | calls with `[MarshalAs(Bool)] out bool exists` (`FontRegistry.cs`) | calls with `out int exists` (`WindowsFontCatalog.cs`) | 6 |
| `IDWriteFontCollection.GetFontFamilyCount`, `.GetFontFamily` | `GetFontFamily(out IntPtr)` declared, not called | calls, `out IDWriteFontFamily` | 2 |
| `IDWriteTextFormat.SetTextAlignment`, `.SetParagraphAlignment`, `.SetWordWrapping`, `.SetTrimming`, `.SetLineSpacing` | calls on a format | calls on a layout (the inherited slots) | 3 |
| `IDWriteTextLayout.SetFontFamilyName`, `.SetFontWeight`, `.SetFontStyle`, `.SetFontSize` (layout overrides) | declared (`_Layout` names), not called | calls | 2, with the `_Layout` names |
| `IDWriteTextLayout.SetUnderline`, `.GetLineMetrics` | calls | slot holders | 1 |
| `IDWriteTextLayout.GetMetrics` | calls, `out DWRITE_TEXT_METRICS` | calls, `out DWriteTextMetrics` (the same struct after the merge) | 3 |
| `IDWriteTextLayout.Draw` | calls with `IntPtr renderer`, converting by hand (`DirectWriteShaper.cs` lines 49 to 56: `ComInterfaceMarshaller<IDWriteTextRenderer>.ConvertToUnmanaged`, then `Free`) | calls with a typed `IDWriteTextRenderer` (`DirectWriteTextBackend.cs` line 139) | 4 (inbound) |
| `IDWriteTextLayout.HitTestPoint` | calls with `IntPtr hitTestMetrics` (a pointer to a stack local, `DWriteTextMeasurer.cs` line 131) | calls with `out DWriteHitTestMetrics` (`DirectWriteTextBackend.cs` line 80) | 5 |
| `IDWriteTextLayout.GetClusterMetrics`, `.HitTestTextPosition`, `.HitTestTextRange` | declared (`IntPtr`), not called | calls, typed | 2 |
| `IDWritePixelSnapping`, `IDWriteTextRenderer` (all slots) | implemented by `GlyphCapture` | implemented by `GlyphRasterizer` | 7 |

Rules, per slot:

1. **A placeholder** on one side takes the other side's real signature.
2. **Called by one side only:** the slot takes that side's signature.
3. **Called by both sides with the same managed types** (after the struct merge): either form; the Direct2D one is the default.
4. **Called by both sides, where one side passes an interface typed and the other raw:** the slot takes the raw `nint` form, and the typed side converts by hand, doing exactly what its generated stub did. The implementer reads the generated stub under `obj/` to confirm this before writing the replacement.
   - *Outbound* (an `out` interface): `ComInterfaceMarshaller<T>.ConvertToManaged(ptr)`, then `ComInterfaceMarshaller<T>.Free(ptr)`. The slot is `IDWriteFactory.GetSystemFontCollection`, and `FontRegistry` converts.
   - *Inbound* (an interface argument): `ComInterfaceMarshaller<T>.ConvertToUnmanaged(obj)` before the call and `ComInterfaceMarshaller<T>.Free(ptr)` after it, in a `finally`, which is the pattern `DirectWriteShaper` already uses. The slot is `IDWriteTextLayout.Draw`, and `DirectWriteTextBackend` converts.
5. **A blittable struct passed by pointer on one side and as a typed `out`/`in` on the other:** the typed form wins, and the pointer side passes `out local`. This has the same ABI, and there is no object lifetime involved. The slot is `IDWriteTextLayout.HitTestPoint`, and `DWriteTextMeasurer` adapts.
6. **A BOOL scalar** declared as `[MarshalAs(Bool)] bool` on one side and `int` on the other: the slot takes `int`, which is blittable and needs no marshaller. The `bool` side compares `!= 0`, or passes `0` or `1`. The slots are `IDWriteFontCollection.FindFamilyName` (`exists`) and `IDWriteFactory.GetSystemFontCollection` (`checkForUpdates`); `FontRegistry` adapts both.
7. **Interfaces implemented on both sides:** the merged signature is the raw form on every slot, as both copies already are, except `IDWritePixelSnapping.GetCurrentTransform`. That slot takes `out DWRITE_MATRIX` (the type `dwrite.h` uses, with the same six-float layout as `D2D1_MATRIX_3X2_F`), and `GlyphCapture` adapts. Both implementers must compile against the merged interface unchanged otherwise.

The plan's slot table extends these rows to every slot, and the reviewer checks it against `dwrite.h`.

### 6.3 Why rules 4 to 6 matter

The imaging backend creates two kinds of wrapper itself. It wraps the factory (`DirectWriteTextBackend.cs`, `WindowsFontCatalog.cs`) and the system font collection (`WindowsFontCatalog.cs`) from raw pointers, with its own `StrategyBasedComWrappers` and `CreateObjectFlags.UniqueInstance`, because it is used from two threads. Every other DirectWrite object it holds (text formats, layouts, font families, glyph-run analyses) comes from a typed `out` parameter, through the generated marshaller's default instance. The Direct2D side does the opposite for the renderer argument of `Draw`, converting by hand.

If the merged slots silently switched either side between "wrap it myself" and "let the generated stub wrap it", object identity and lifetime would change on those threads with no compile error. Rules 4 to 6 keep every side's conversion exactly where it is today: hand-made where it was hand-made, generated where it was generated.

## 7. The guard test

`tests/Darkraise.Win32UI.Tests/Architecture/InteropDeclarationTests.cs` is a new folder and class. It reflects over `typeof(WindowsImaging).Assembly` with all binding flags, as `WindowsImagingAssemblyTests` does.

A **declaration** is a method that carries `LibraryImportAttribute`, read from that attribute, or a method that carries `DllImportAttribute` but is not compiler-generated (its name has no `<`), read from `DllImportAttribute`. This skips the stubs `LibraryImport` generates, whose own `DllImportAttribute` always says `SetLastError = false` because the generator handles the error itself. The **key** of a declaration is its library (file name without extension, upper case) and its entry point (`EntryPoint`, else the method name), with one trailing `W` or `A` removed when it follows a lowercase letter or a digit. With that rule, `GetMonitorInfo` (bound by `CharSet` to `GetMonitorInfoW`) and `GetMonitorInfoW` group together.

Facts:

1. **`EachNativeEntryPointHasOneDeclaringType`.** Declarations grouped by key have exactly one declaring type each, mapped to the outermost type that is not compiler-generated.
2. **`EachEntryPointHasOneNameAndOneLastErrorSetting`.** Within the declaring type, all declarations sharing a key share one method name and one `SetLastError` value. This is what keeps fact 1 meaningful after the fold, when all the declarations share one type: it catches a `GetMessage` beside a `GetMessageW`, or a copy that dropped `SetLastError`.
3. **`EachComInterfaceIidIsDeclaredOnce`.** Interfaces carrying `GuidAttribute` together with `GeneratedComInterfaceAttribute` or `ComImportAttribute` are grouped by GUID, and each group must have one member.
4. **`NoTwoInteropTypesShareAName`.** The scope is the non-public **interop types**: the declaring types of declarations, every class named `NativeConstants`, the COM interfaces of fact 3, and every value type reachable from a declaration's or a COM method's parameter and return types (through `ref`, `out`, pointer and array element types) or from those value types' instance fields. Each simple name must appear once. Non-interop types that share a name, such as the nested `Entry` record structs of `GraphSpatialIndex` and `DeterministicAabbIndex` and the nested `Cell` record structs of `CorridorMap` and `Pagination`, are out of scope by construction, and so are the public `Icon` and `MouseButton` pairs.
5. **`DirectWriteDeclarationsHaveOneHome`.** Every type whose name starts with `IDWrite`, `DWRITE_` or `DWrite` is declared in `Darkraise.Win32UI.Graphics.Direct2D`.
6. **Non-vacuous.** The declaration scan finds, by key, at least `USER32!CreateWindowEx`, `GDI32!BitBlt`, `GDIPLUS!GdiplusStartup`, `KERNEL32!OpenProcess`, `DWRITE!DWriteCreateFactory`, `D2D1!D2D1CreateFactory` and `OLEACC!AccessibleObjectFromWindow`, and at least 200 distinct keys. There are 242 today, and dedupe removes declarations, not distinct entry points.

**Ratchet.** Phase 1 commits the test green, with a static allowlist per fact holding exactly today's offenders. Each fact also fails when an allowlisted entry is no longer an offender ("remove it from the allowlist"), so every later phase must shrink the list in the same commit that removes the duplicate. Phase 7 deletes the allowlists. Every commit on the branch therefore keeps the suite green, and the list is the progress record.

**Shown red.** Phase 1 shows each fact failing on master with its allowlist emptied, and records the failure output in the plan's notes. That output is the cross-check for the inventory: fact 1's list must equal the 95 entry points of section 2, and fact 4's must equal its struct and holder copies. Phase 7 shows facts 1 and 2 red against deliberate one-line faults (`GetDC` declared once more in a control; `SetLastError` dropped from one `SendMessage` overload), then reverts them.

Fact 4 cannot see a copy under another name (`WINRECT`, the imaging `Rect`, `GdipRect`). Those are covered by the acceptance `rg` check (section 10, item 2), not by the test.

## 8. Phases

Each phase ends green (`tools/build.sh`, the Win32UI suite filtered to the touched namespaces, the guard test) and is committed on its own. Behaviour-preserving moves and the TrayIcon removal are separate commits.

1. **Baseline, inventory and guard.**
   - Record `tools/warnings.sh win32ui` (the count per rule) and the analyzer baseline (section 4.4).
   - Take a public-surface listing of `Darkraise.Win32UI.dll` on master: a throwaway reflection dump of every public and protected type and member, not committed.
   - Capture the dark and light pages that draw the most text, plus one TrayIcon demo page (`tools/capture.sh --mode dark,light` of the Typography and CodeDisplay pages).
   - Turn appendices A and B into the per-entry-point inventory, including the call-site lists of section 4.2 rule 9 and the last-error check of rule 2, and build the DirectWrite slot table (section 6.2).
   - Add `InteropDeclarationTests` with its allowlists, and show it red with the allowlists emptied.
2. **Remove the Automation `TrayIcon`** (section 5), with its now-unused interop, the changelog entry and the `CLAUDE.md` line. The allowlists lose `Shell_NotifyIconW`.
3. **Align the holder duplicates in place.** Nothing moves namespace yet. Each Automation and `WinApi` copy of a duplicated entry point, struct or constant is made identical to its merged form (sections 4.2 and 4.3), and its callers adapt. That means renamed imports, the `SetLastError` union applied to both copies (with the `RegisteredHotkey` capture first), `in` for `ref`, the canonical integer widths, Core's struct field names and blittable field types, Core's constant types, and the new overloads added on the Core side. Each class still compiles on its own, because the copies are separate classes. This phase may be split into several commits, for example by folder; a pair that is not aligned shows up at phase 4 as CS0111 or CS0663, or as a guard fact 2 failure.
4. **Fold `Automation.Interop` and `WinApi` into Core.** Move the 15 files and `WinApi.cs` into `Core/` under namespace `Darkraise.Win32UI.Core`, distributed by DLL (section 4.1). Delete the now-identical copies, and switch the 47 source and 3 test files from `using Darkraise.Win32UI.Automation.Interop;` to `using Darkraise.Win32UI.Core;` (and the 4 `WinApi` callers to `NativeMethods`). This is the largest commit, but it is a pure move plus deletion, which is what makes it reviewable. The Automation and CodeDisplay test namespaces run in full. The allowlists of facts 1 and 4 lose every Core-and-Automation and `WinApi` entry.
5. **Remove the stray copies.** `InputDialogHelper`, `ImageLoader`, `CodeClipboard`, `OsdRect`, `CrashDump` and `WicInterop` each lose their duplicated imports and struct copies (appendix B, section 4.3) and call `Core.NativeMethods`. The input dialog takes Core's `WNDCLASSEXW` with the pinned class name, and `CrashDump` takes the `nint` `OpenProcess` wrapped in a `SafeProcessHandle` (appendix B). `CrashDump` is also checked to call nothing whose type initialiser does work, since its helper mode runs first thing in `Main`; today `Core.NativeMethods` has no static constructor and only constant-like static fields.
6. **DirectWrite** (section 6), in the slot-table order: the structs first, then the interfaces, then the callers and implementers.
7. **End of the branch.** Delete the allowlists, show facts 1 and 2 red against deliberate faults, and run the verification in section 9. The last task writes the registers: closeout register row 8 becomes done with its commits, and cross-platform row 9 gets a closing note naming this spec, the corrected counts and the out-of-scope assemblies.

## 9. Verification

- **Build:** `tools/build.sh` on the solution, with no error and no warning. The solution includes the samples, so the Automation Helper (WPF, which uses `Automation.Os` and other public Automation types) and the Win32UI Demo compile.
- **Warnings and analyzers:** `tools/warnings.sh win32ui` shows no warning the branch added, compared per rule with phase 1's baseline, and no new IL2xxx, IL3xxx or `SYSLIB10xx` diagnostic appears (section 4.4). `TreatWarningsAsErrors` stays on.
- **Tests:**
  - The guard test, every phase.
  - Per phase, the Win32UI suite filtered to the touched namespaces (`Automation`, `CodeClipboard` and `CodeDisplay*`, `TrayIcon`, `Imaging.Windows`, `Imaging.Text`, `Graphics`, `CrashDump`).
  - At the end, `tools/test.sh --project all -c Release` in the background with a timeout, with `--exclude-trait Category=Corpus` where the LFS corpus is not checked out.
  - The DirectWrite goldens (`TextRenderTests`, `DirectWriteTextBackendTests`, `PreMoveDfpTests`, trait `SystemFontDependent`) and the editor suite are the safety net for section 6. A golden that moves is a defect of this work, never a re-pin.
- **Public surface:** the phase 1 reflection dump, rerun on the branch, differs from master by exactly the `Darkraise.Win32UI.Automation.Os.TrayIcon` type and its members. With the steer instead (section 5), it does not differ at all.
- **Captures:** the phase 1 pages are captured again in dark and light, and both sets are opened and looked at. Byte equality is not required, because deterministic captures (closeout Part E) are not yet built. Any visible text difference is a defect.
- **Live checks** (the paths no test can reach without a real window):
  - In the Win32UI Demo (`tools/app.sh demo start`): the tray icon page (show, tooltip, left and right click, context menu); CodeDisplay copy, cut and paste; dropping a file on a drop target (`DragQueryFileW`); and a window drag and resize.
  - In the Automation Helper (started with `Start-Process -PassThru` and its PID recorded, then stopped with `Stop-Process -Id`): the Window Finder, the Element Inspector, Screen Capture and the Color Picker.
  - The Automation input dialog (`AutomationDialog`'s input box, which runs `InputDialogHelper`), shown from a throwaway console program that is not committed and whose PID is recorded: type text, confirm, cancel.
  - What was seen is recorded in the plan's notes.
- **Other repositories:** `dotnet build darkfoto.sln` in `../darkfoto` (its `DarkraisePath` default resolves to this checkout) and `dotnet build DarkraiseModder.slnx` in `../darkraise-modder` (a relative `ProjectReference`), both against the branch checked out in place, with no file changed in either repository. This only builds; it does not touch modder code, consistent with the machine-scope rule. If either fails for a reason unrelated to this branch (the same failure on master), the failure and the `rg` evidence (darkfoto uses no Automation type; the modder uses only `Automation.Input.Clipboard`, whose public surface is unchanged) are recorded instead.
- **Processes:** `dotnet build-server shutdown` after builds (the scripts do it), and `pwsh -NoProfile -File tools/orphans.ps1` lists nothing the work started.

## 10. Acceptance

1. `InteropDeclarationTests` passes with no allowlist. It was shown red on master, and facts 1 and 2 were shown red against deliberate faults.
2. `rg` over `src/` finds no `namespace Darkraise.Win32UI.Automation.Interop`, no `WinApi`, no `WINRECT`, no `GdipRect`, no `struct BitmapData`, no `struct WNDCLASSEX\b`, no `struct Rect\b`, no file under `src/Darkraise.Win32UI/Imaging/Interop/` and no `Automation.Os.TrayIcon`.
3. The public surface differs from master only by the removed Automation `TrayIcon`; `CHANGELOG.md` and `CLAUDE.md` say so.
4. `tools/build.sh` builds the solution with no warning, and neither `tools/warnings.sh win32ui` nor the analyzer comparison shows anything the branch added.
5. `tools/test.sh --project all -c Release` passes, and no DirectWrite golden was re-pinned.
6. darkfoto and the modder build against the branch with no change in their repositories.
7. Captures and live checks are recorded, with nothing different seen.
8. No darkraise process started by the work is left running.
9. Closeout register row 8 and cross-platform register row 9 carry their closing notes.

## 11. Risks

- **A wrong DirectWrite slot** corrupts a call silently, with a crash or wrong text. It is mitigated by the `dwrite.h` slot table, which is reviewed, and by goldens that exercise the highest called slot (`HitTestTextRange`). It is not fully retired: an uncalled slot after the last called one is never exercised, but it also cannot misroute a call.
- **COM conversion on the imaging threads.** Rules 4 to 7 keep every conversion where it is. This is not retired until the implementer has read the generated stub for each converted slot.
- **Automation paths with no automated test** (OSD windows, hotkeys, hooks, the popup menu) need real windows, which the test rules forbid outside the `AutomationWindows` collection. The live checks cover the Automation Helper's paths and the input dialog; the OSD, hotkeys and the popup menu are covered only by compilation and review of mechanical call-site edits. This risk remains, and it is small, because no logic changes there.
- **`SetLastError` union side effects.** A union can overwrite a stored error when a newly error-capturing call runs between a failure and its read. One site was found and is handled (section 4.2 rule 2). The phase 3 check over the five reader classes is the mitigation; a reader added later is not covered.
- **`in` against `ref`** on an API that writes would drop the write silently. Each of the four pairs is checked against the API's documented direction in the inventory.
- **A moved `char[]` buffer import** whose overload marshals differently (`[Out] char[]` under `LibraryImport` against runtime marshalling under `DllImport`) could truncate text. `GetClassNameW` is covered by `WindowFinderTests`; `DragQueryFileW` only by the file-drop live check.
- **The input dialog's pinned class name.** If the pin did not cover the `RegisterClassExW` call, registration would read freed memory. The live check and the code review cover it.
- **Concurrent closeout plans.** Plans 3 to 7 might touch the same files, for example the imaging text backend. The programme is sequential, and this branch is merged to `master` before the next plan's branch is cut (the repository's git rule), so a conflict is a rebase, not a lost fix.

## 12. Follow-up rows this spec creates

None by default. If the owner keeps the steer for OC-15, one row: "remove `Darkraise.Win32UI.Automation.Os.TrayIcon` in 3.0.0".

## 13. Decisions taken for the owner

1. **The canonical holder is `Darkraise.Win32UI.Core`** (`Core/NativeMethods.<Dll>.cs`, `NativeStructs.cs`, `NativeConstants.cs`), and the Automation interop namespace and `WinApi` are folded into it. Alternatives were a new neutral `Interop` namespace (more churn for no gain) or two holders kept apart (the collision stays). Reason: it is source-generated, already documented as the home, and leaves Core consumers untouched.
2. **The form rule.** A `LibraryImport` copy always wins; then Core's name and signature; `SetLastError` is the union, with intervening calls checked; data-shape differences become overloads with one name in the one class; and `in`/`ref`, integer-width and default-parameter differences are absorbed by the callers. The alternative, Automation's or `WinApi`'s forms winning, would bring runtime marshalling into Core. Reason: no caller loses behaviour, and the guard allows overloads only within one type and one name.
3. **A delegate parameter stays a `DllImport` overload** in the holder (`SetTimer` with `TIMERPROC`). The alternative was `GetFunctionPointerForDelegate`. Reason: its marshalling and lifetime stay exactly as today.
4. **`OpenProcess` has one declaration**, a `LibraryImport` returning `nint` with a `uint` process id, and `CrashDump` wraps the result in a `SafeProcessHandle`. Alternatives were two overloads (`int` against `uint` id, `SafeProcessHandle` against `nint`), where an `int` argument silently selects the other form; or moving `ProcessMemory` to `SafeProcessHandle`, which changes its handle lifetime. Reason: one form, no overload trap, and `CrashDump`'s behaviour is unchanged (appendix B).
5. **Core's struct definitions and field names win**, and the other copies' extra constructors are added. The alternative was PascalCase fields everywhere, which would mean more churn in Core and drifting from the header names Core keeps. Reason: Core's are blittable.
6. **Constants: Core's type wins** on the 35 type conflicts, and callers cast, with call sites that reach an overloaded entry point inventoried. Reason: no value conflicts, and every needed cast is a compile error.
7. **`DllImport` declarations with no `LibraryImport` copy are not converted.** The alternative was converting all of them now. Reason: that is a separate risk class (delegate callbacks, `ByValTStr` structs) with no consumer asking for it, and dedupe does not need it.
8. **Scope is the `Darkraise.Win32UI` assembly.** The editor's and WpfEx's own declarations stay. The alternative was a public interop surface or a new `InternalsVisibleTo`. Reason: neither is wanted for a few clipboard and key-state calls.
9. **Holder classes fold whole; non-holder classes lose only their duplicated imports and struct copies.** The alternative was moving every import in the assembly into `NativeMethods`. Reason: least churn, and the guard enforces the rule that matters.
10. **Align, then fold.** The duplicates are made identical in place before the namespace fold, so the fold is a pure move and deletion. The alternative was one combined commit. Reason: every commit compiles, and the largest commit stays mechanical.
11. **DirectWrite has one home in `Graphics/Direct2D`, using the Direct2D shapes and `DWRITE_*` names, decided per slot by the rules of section 6.2.** That means raw pointers where the sides disagree on an interface, typed `out` for blittable structs, and `int` for BOOL scalars. Alternatives were the imaging shapes, or leaving the interfaces duplicated. Reason: the Direct2D copy is complete and matches `dwrite.h`, and the slot rules keep each side's COM handling.
12. **`DWriteCreateFactory` is declared once in `Core.NativeMethods`**, with an `int` factory type. The alternative was on `D2DFactoryManager`. Reason: the imaging threads must not initialise the Direct2D manager's static COM state, and Core needs no Direct2D type.
13. **OC-15: the Automation `TrayIcon` is removed in 2.0.0, not marked `[Obsolete]`.** This departs from the steer. Reason: it never shipped under its current name, 2.0.0 already breaks its 1.x name, a later removal would wait for 3.0.0, and it has no consumer. The one-phase swap back to the steer is written out in section 5.
14. **The guard is a reflection test with a shrinking allowlist**, reading `LibraryImportAttribute` for generated declarations, normalising A/W suffixes, and scoping the name fact to types reachable from interop signatures. Alternatives were an analyzer or a source scan. Reason: it is cheap, it sees every declaration, and it keeps every commit green.
15. **Text rendering is verified by the existing DirectWrite goldens plus looked-at captures, not byte-equal captures**, because deterministic captures (closeout Part E) are not built yet.
16. **darkfoto and the modder are verified by building them against the in-place branch**, with an `rg` fallback if either fails the same way on master.

## Appendix A: the 32 differing Core and Automation pairs (Core form first)

| Entry point | Difference | Rule (section 4.2) |
|---|---|---|
| `BitBlt` | raster op `uint` against `int` | 5: caller casts |
| `CreateDIBSection` | `in BITMAPINFOHEADER` against `ref BITMAPINFO` | 5: overload (`BITMAPINFO`) |
| `CreateFontW`, `CreateWindowExW` | nullability only | 10: `string?` |
| `GetModuleHandleW` | name `GetModuleHandle`; Automation sets `SetLastError` | 3 and 2: Core name, union |
| `DragQueryFileW` | `nint` buffer against `char[]` | 5: overload (`[Out] char[]`) |
| `Shell_NotifyIconW` | name; `NOTIFYICONDATAW` against `NOTIFYICONDATA` | Automation copy removed with its `TrayIcon` (phase 2) |
| `ClientToScreen`, `DestroyIcon`, `GetClientRect`, `GetWindowLongPtrW`, `GetWindowRect`, `MessageBoxW`, `ScreenToClient`, `SetForegroundWindow`, `SetWindowLongPtrW`, `ShowWindow` | Automation sets `SetLastError` | 2: union |
| `DestroyWindow`, `MoveWindow`, `SetLayeredWindowAttributes` | Core sets `SetLastError` | 2: union (the `RegisteredHotkey` capture comes first) |
| `GetMessageW`, `PostMessageW` | name `GetMessage`, `PostMessage`; Core sets `SetLastError` | 3 and 2: Core name, union |
| `GetClassNameW` | `nint` buffer against `char[]`; Automation sets `SetLastError` | 5 and 2: overload (`[Out] char[]`), union |
| `DispatchMessageW`, `TranslateMessage`, `EndPaint`, `FillRect` | `in` against `ref` | 4: caller uses `in` (none writes) |
| `GetKeyboardState`, `ToUnicodeEx` | `byte*`/`char*` against arrays | 5: caller pins (`fixed`) |
| `GetMonitorInfoW` | name `GetMonitorInfo`; `MONITORINFO` against `MONITORINFOEX` | 3 and 5: Core name; overload (`MONITORINFOEX`, blittable) |
| `KillTimer`, `SetTimer` | `nint` against `nuint` ids and return | 5: caller casts |

The other 34 pairs agree on parameter types and `SetLastError`, and the Automation copy is deleted in phase 4 once phase 3 has confirmed it identical.

## Appendix B: the stray pairs (merged form first)

`WinApi` (folded whole in phase 4, aligned in phase 3):

| Entry point | Copies | Merged form and rule |
|---|---|---|
| `CreateCompatibleDC`, `DeleteDC`, `DeleteObject`, `SelectObject`, `SetBkMode` | Core, Automation, `WinApi`, identical | Core's; the copies are deleted |
| `CreateFontW` | Core; Automation; `WinApi.CreateFont` (all `int`, fourteen defaults) | Core's; `NativeFont.cs` passes every argument, cast to `uint` (rules 3, 5, 7) |
| `SetTextColor` | Core and Automation `uint`; `WinApi` `int` | Core's; callers cast (rule 5) |
| `SetTimer` | Core (`nint` proc); Automation (`nuint` id); `WinApi` (`TIMERPROC`, `int` elapse, `SetLastError`) | Core's, plus a `DllImport` overload taking `TIMERPROC` and `uint` elapse; both set `SetLastError` (rules 2 and 6) |
| `KillTimer` | Core `nint`; Automation `nuint`; `WinApi` `nint`, `SetLastError` | Core's with `SetLastError` (rule 2) |
| `SystemParametersInfoW` | Core `SystemParametersInfo(uint, uint, ref int, uint)`, `SetLastError`; `WinApi` `(uint, int, nint, uint)` | Core's, plus an overload `SystemParametersInfo(uint, uint, nint, uint)`, both with `SetLastError` (rules 3 and 5) |
| `SendMessageTimeoutW` | Automation (`uint` message and timeout, `SetLastError`); `WinApi.SendMessageTimeout` (`int`) | Automation's, `DllImport`; callers cast (rules 1 and 5) |
| `GetTextExtentPoint32W`, `DrawTextExW`, `DrawIconEx`, `CreateFontIndirectW`, `DrawEdge` | `WinApi` only (two `GetTextExtentPoint32` overloads, `string` and `char*`) | move unchanged, with `RECT` for `WINRECT` and the merged `SIZE` and `LOGFONT` |

The others (phase 5):

| Class | Entry points | Merged form and rule |
|---|---|---|
| `InputDialogHelper` | `CreateWindowExW`, `DefWindowProcW`, `DestroyWindow`, `DispatchMessageW`, `GetClientRect`, `GetMessageW`, `GetModuleHandleW`, `GetSystemMetrics`, `InvalidateRect`, `LoadCursorW`, `MoveWindow`, `PostQuitMessage`, `RegisterClassExW`, `SendMessageW`, `SetFocus`, `SetForegroundWindow`, `SetWindowPos`, `ShowWindow`, `TranslateMessage`, `UpdateWindow` (with Core); `GetDlgItem`, `GetWindowTextLengthW`, `GetWindowTextW` (with Automation only) | Core's (`LibraryImport`), or Automation's for the last three (`DllImport`, identical). `RegisterClassExW` takes `WNDCLASSEXW` with the pinned class name (section 4.3). `GetSystemMetrics` returns `int` and `PostQuitMessage` `void` (section 4.5). `bool` parameters without `MarshalAs` are the same 4-byte BOOL under `DllImport` as Core's `MarshalAs(Bool)` |
| `ImageLoader` (`BitmapData` holder class) | `GdiplusStartup`, `GdipDisposeImage`, `GdipGetImageWidth`, `GdipGetImageHeight`, `GdipBitmapLockBits`, `GdipBitmapUnlockBits` | Core's; `out int` becomes `out uint` with a cast, the `int` lock flags become `uint`, and the structs become Core's `GdiplusStartupInput`, `GdiRect` and `GdiBitmapData` after a field-by-field check |
| `CodeClipboard` | `OpenClipboard`, `CloseClipboard`, `EmptyClipboard`, `GetClipboardData`, `SetClipboardData`, `IsClipboardFormatAvailable`, `GlobalAlloc`, `GlobalFree`, `GlobalLock`, `GlobalUnlock` (with Automation) | `CodeClipboard`'s `LibraryImport` forms move into `Core.NativeMethods` (`User32`, `Kernel32`), replacing Automation's `DllImport` copies; `IsClipboardFormatAvailable` gains `SetLastError` from the union; Automation's `Clipboard` and `CodeClipboard` both call them (rules 1 and 2) |
| `OsdRect` | `GetCurrentThreadId` (with Automation) | identical; `OsdRect`'s copy is deleted |
| `CrashDump` | `OpenProcess` (`LibraryImport`, `SafeProcessHandle`, `int` id) with Automation (`DllImport`, `nint`, `uint` id) | one `LibraryImport` `nint OpenProcess(uint, [MarshalAs(Bool)] bool, uint)` with `SetLastError`. `CrashDump` wraps the result at once in `new SafeProcessHandle(handle, ownsHandle: true)` and keeps its `IsInvalid` check and `GetLastPInvokeError` read; the wrap makes no native call, so the stored error is still `OpenProcess`'s. `ProcessMemory` is unchanged (decision 4) |
| `WicInterop` | `SHCreateMemStream` (with Core) | identical `LibraryImport`; `WicInterop`'s copy is deleted |
| `D2DFactoryManager`, imaging `DWrite` | `DWriteCreateFactory` | one `LibraryImport` in `Core/NativeMethods.DWrite.cs` (section 6.1) |

## Sources

- Microsoft Learn, "Native code interop with Native AOT": https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/interop (interop "works similarly in Native AOT and non-AOT deployments").
- Microsoft Learn, "P/Invoke source generation": https://learn.microsoft.com/en-us/dotnet/standard/native-interop/pinvoke-source-generation (`LibraryImport` generates marshalling at compile time; runtime IL stubs for `DllImport` "aren't available for ahead-of-time (AOT) compiler or IL trimming scenarios"; `CharSet` is replaced by `StringMarshalling`; some `MarshalAs` settings are unsupported).
- Repository evidence: master `1f2cacb0`, tag `v1.0.1` (`8a4f66fe`), the move commit `e508c813`, `CHANGELOG.md` `[Unreleased]` (Changed and Removed).
