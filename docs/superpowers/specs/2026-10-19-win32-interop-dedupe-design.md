# Win32 interop dedupe and the two TrayIcon classes (XP-9)

**Status:** approved by owner ruling 2026-10-19 ("resolve all items you can"; follow-on XP-9 to be built), pending review

**Source:** framework closeout spec `docs/superpowers/specs/2026-10-18-framework-closeout-design.md` section 11 (XP-9, size L) and owner call OC-15 (section 12); register `docs/superpowers/registers/2026-10-18-framework-closeout.md` row 8; the original row is cross-platform register row 9 ("Optional: dedupe Win32 declarations (48 shared entry points) and the two TrayIcon classes inside Win32UI", which also covers the DirectWrite interop that spec 4 §5 duplicated). Triage facts: `docs/superpowers/notes/2026-10-18-framework-closeout-triage.md`, "Big items", "Row 9". This spec was drafted without owner questions; every open question was answered with the recommended option, and each such choice is listed in section 13.

**Execution strategy:** sequential. Every phase edits the same few files (`Core/NativeMethods.*.cs`, `Core/NativeStructs.cs`, `Core/NativeConstants.cs` and the guard test's allowlist), so no two phases can run side by side; and `tools/test.sh` kills every darkraise process its run started, so two plans at once would break each other's runs. The repository's standing rule applies: the plan is executed subagent-driven (`/next-phase`).

**Size:** L. About 75 files touched: the 15 files of `Automation/Interop/` and the 3 interop files of AutomationApp and imaging folded or deleted, 47 source files and 3 test files that import `Darkraise.Win32UI.Automation.Interop`, about 8 files with stray copies, about 6 imaging text files, 1 new test file and the docs. About 2,000 to 2,800 lines touched, and roughly 1,000 to 1,400 lines deleted net (estimate: 66 duplicated declarations, 9 struct pairs, 79 constants, 23 + 10 + 6 stray copies, the duplicated half of the DirectWrite interop, and the 144-line Automation `TrayIcon`). Almost all of it is mechanical, but two parts carry real risk: the DirectWrite vtable merge (section 6) and the COM lifetime on the imaging text backend's threads (section 6.3).

## 1. Goals and non-goals

Goals:

1. Inside `Darkraise.Win32UI`, every Win32 entry point (library plus entry-point name) is declared by exactly one type. Overloads for one entry point are allowed, but only inside that one type.
2. Every Win32 struct and every DirectWrite COM interface or struct has exactly one declaration in the assembly, including copies that today carry a different name (`WINRECT`, the imaging `Rect`, the imaging `DWrite*` structs).
3. There is one holder class for flat Win32 imports, `Darkraise.Win32UI.Core.NativeMethods`, with one `NativeStructs.cs` and one `NativeConstants`. The `Darkraise.Win32UI.Automation.Interop` namespace and `AutomationApp/Internals/WinApi.cs` no longer exist.
4. All DirectWrite COM declarations have one home, `Darkraise.Win32UI.Graphics.Direct2D`. `src/Darkraise.Win32UI/Imaging/Interop/` no longer exists.
5. There is one public `TrayIcon`, `Darkraise.Win32UI.Controls.TrayIcon`.
6. A test in the Win32UI suite fails whenever a duplicate comes back (section 7).
7. Behaviour does not change. The public surface of `Darkraise.Win32UI` changes by exactly the removal of `Darkraise.Win32UI.Automation.Os.TrayIcon`, and nothing else. darkfoto and darkraise-modder build unchanged against the branch.

Non-goals:

- Other assemblies. `Darkraise.Imaging.Editor` (`ClipboardInterop.cs`, `CanvasControl.cs`, `LayersTreeView.cs`) and `Darkraise.WpfEx.MaterialDesign` (`WindowMaximizeBehavior.cs`) keep their own declarations. Win32UI's interop is internal and is visible only to `Darkraise.Win32UI.Tests`; sharing it would mean either a new public API or a new `InternalsVisibleTo` grant, and neither is wanted for a handful of clipboard and key-state calls.
- Converting the Automation-only `DllImport` declarations to `LibraryImport`. They move unchanged (section 4.4). Their AOT status is exactly what it is today.
- Renaming public types. `Icon` (Automation.Os and Controls) and `MouseButton` (Automation.Input and Controls) also share names, but they are public API, not interop, and stay.
- Dead-code hunting. A declaration is deleted only when this work removes its last caller (for example the Automation `TrayIcon`'s `NOTIFYICONDATA`).
- Any behaviour change. Where two copies of an import disagree, section 4 picks the merged form so that every caller keeps its current behaviour.

## 2. What was verified (corrections to the triage)

Each fact below was checked against master `1f2cacb0` with `rg`, a declaration scanner and `git` (2026-10-19).

| Fact | Triage | Verified |
|---|---|---|
| Entry points shared by `Core.NativeMethods` and `Automation.Interop.NativeMethods` | 66 by EntryPoint, 61 by name | 66 and 61, confirmed |
| `Core.NativeMethods` | 132 distinct entry points | 130 declarations, 128 distinct entry points (the two `SendMessageW` and two `DwmSetWindowAttribute` overloads) |
| `Automation.Interop.NativeMethods` | 12 files, 165 entry points | 165, confirmed, all `DllImport`, in 13 `NativeMethods*.cs` files; with `NativeConstants.cs` and `NativeStructs.cs` the folder holds 15 files |
| `WinApi` (AutomationApp) | 16 entry points, 10 also in Core | 16 entry points in 17 declarations; 10 also in Core and 10 also in Automation |
| Duplicated structs | 5 (in the two `NativeStructs.cs`) | 9 struct names: `BITMAPINFOHEADER`, `MONITORINFO`, `PAINTSTRUCT`, `POINT`, `RECT` in the two `NativeStructs.cs`, plus `MSG`, `SIZE`, `FLASHWINFO` and `ICONINFO` declared in Automation's `NativeMethods*.cs` files. `WinApi` nests a third `SIZE`, a second `LOGFONT` and `WINRECT` (a RECT copy); imaging's `Rect` in `Imaging/Interop/DWrite.cs` is a fourth RECT |
| Stray copies outside the three holders | not counted | 95 entry points have more than one declaring type in the assembly. Besides the holders: `Automation/Dialog/InputDialogHelper.cs` (25 private imports, 23 duplicated), `Automation/Screen/ImageLoader.cs` (`BitmapData`, 7 GDI+ imports, 6 duplicated with Core), `Controls/CodeHighlighting/CodeClipboard.cs` (10 clipboard imports, all duplicated with Automation), `Automation/Os/OsdRect.cs` (`GetCurrentThreadId`), `Diagnostics/CrashDump.cs` (`OpenProcess`), `Imaging/Wic/WicInterop.cs` (`SHCreateMemStream`), and `DWriteCreateFactory` in both `D2DFactoryManager.cs` and `Imaging/Interop/DWrite.cs` |
| Constants | not counted | 79 names in both constant sets; no value differs; 35 differ in type (Automation declares the `WM_*` messages, `SRCCOPY` and `MONITOR_DEFAULTTO*` as `int`, Core as `uint`; `CLEARTYPE_QUALITY` and `DEFAULT_CHARSET` the other way) |
| Signature drift in the 66 pairs | risk named | 34 pairs agree on parameter types and `SetLastError`. 32 differ: 2 only in nullability; 13 only in `SetLastError`; 5 in name (`GetMessage`/`GetMessageW`, `PostMessage`/`PostMessageW`, `GetModuleHandle`/`GetModuleHandleW`, `Shell_NotifyIcon`/`Shell_NotifyIconW`, `GetMonitorInfo`/`GetMonitorInfoW`), three of which also differ in `SetLastError` and two in struct; 4 only in `in` versus `ref`; and 8 in data shape (`char[]` against a pointer, arrays against `byte*`/`char*`, `nuint` against `nint` timer ids, `BITMAPINFO` against `BITMAPINFOHEADER`, an `int` against a `uint` raster op). The full list is the appendix |
| DirectWrite interfaces with the same GUID | 6 | 6, confirmed: `IDWriteFactory`, `IDWriteFontCollection`, `IDWriteTextFormat`, `IDWriteTextLayout`, `IDWritePixelSnapping`, `IDWriteTextRenderer`. Both copies use `[GeneratedComInterface]` |
| DirectWrite structs declared twice | 5 | 5, confirmed (glyph offset, glyph run, text range, text metrics, hit-test metrics), under different names (`DWRITE_GLYPH_RUN` against `DWriteGlyphRun`) |
| Files importing `Automation.Interop` | 47 | 47 in `src`, plus 3 test files (`MouseTests`, `KeyboardInputTests`, `FinderCancellationTests`) |
| Automation `TrayIcon` consumers | none in this repo, darkfoto or the modder | None, confirmed with `rg` in all three. `TrayIconTests` and `TrayIconDemos` use the Controls one |
| Automation `TrayIcon` as public API | "removing it is a public API break" | It has never shipped under its current name. `v1.0.1` (the last tag) had `Darkraise.Automation.Os.TrayIcon` in `src/Darkraise`; the move to `Darkraise.Win32UI.Automation.Os` (`e508c813`, 2026-10-09) is unreleased, and the `[Unreleased]` 2.0.0 changelog already lists that namespace change and the `net10.0-windows` retarget as breaking |
| Interop visibility | not stated | Every interop type and import is `internal`; there is no public import. `InternalsVisibleTo` names only `Darkraise.Win32UI.Tests`. darkfoto and the modder therefore cannot reach any of it |
| What the two other repos use | not stated | darkfoto: no `Darkraise.Win32UI.Automation*` use at all. The modder: `Automation.Input.Clipboard` (public, six files), whose implementation moves onto the canonical declarations |

The name collisions between the `Darkraise.Win32UI.Core` namespace and every Automation and AutomationApp namespace are exactly the interop names above (`NativeMethods`, `NativeConstants` and the nine structs). After the merge an Automation file can import `Darkraise.Win32UI.Core` with no ambiguity.

## 3. Approaches considered

**Where the one holder lives.**

- **A. Fold everything into `Darkraise.Win32UI.Core` (chosen).** Core's set is already source-generated (`LibraryImport`, blittable structs, `[GeneratedComInterface]`), which is the form an `IsAotCompatible` library wants. It is also the documented home (`CLAUDE.md`: "Core/ ... P/Invoke: `NativeMethods.{User32,Gdi32,Dwm,Kernel32}`, `NativeConstants`, `NativeStructs`"). No Core consumer changes, and Automation consumers change one `using` line plus the call sites whose shape differs.
- B. A new neutral namespace, `Darkraise.Win32UI.Interop`, holding both sets. This is cleaner in the abstract, but every Core consumer then needs a new `using`, for no behavioural gain. Rejected.
- C. Keep two holder classes and only delete duplicates from one. The two `NativeMethods` and `NativeConstants` classes would still collide in any file that needs both namespaces, which is the root problem, and the guard would need a permanent exception. Rejected.

**DirectWrite.**

- **A. One home in `Graphics/Direct2D`, with the Direct2D shapes canonical (chosen).** The Direct2D copy is the complete one: `IDWriteTextLayout : IDWriteTextFormat` matches `dwrite.h`, and its slots carry real signatures where the imaging copy has zero-parameter slot holders.
- B. The imaging shapes canonical (flat `IDWriteTextLayout`, slot holders). Rejected: it would replace real signatures the Direct2D side calls with placeholders.
- C. Leave the interfaces duplicated and dedupe only `DWriteCreateFactory` and the structs. This has the lowest risk, but it leaves the `IDWriteFactory` ambiguity trap that spec 4 §5 warned about, and the owner chose row 9 with its DirectWrite part included. Rejected.

**The guard.**

- **A. A reflection test over the built Win32UI assembly (chosen).** `LibraryImport` emits a `DllImport`-attributed stub, so reflection sees both kinds; `WindowsImagingAssemblyTests.CallsOnlyWindowsSystemLibraries` already relies on this. It catches an import anywhere in the assembly, including a private one in a control.
- B. A Roslyn analyzer in `Darkraise.Win32UI.Generators`, which already hosts DRUI020. It would fail at build time, which is earlier, but it costs an analyzer, its tests and a cross-compilation concern for one rule a test covers. Rejected for now; the test can become an analyzer later if duplicates keep appearing.
- C. A source scan with regular expressions. It is fragile across multi-line attributes and misses generated code. Rejected.

## 4. The canonical declaration set

### 4.1 Files and layout

- `Core/NativeMethods.<Dll>.cs`, one file per DLL (`User32`, `Gdi32`, `Gdiplus`, `Kernel32`, `Shell32`, `Ole32`, `Dwm`, `Ime`, `Winmm`, `Keyboard` as today, plus `Advapi32`, `Comdlg32` from Automation's `Dialog`, `Oleacc`, `Powrprof` from `Power`, and `DWrite` for `DWriteCreateFactory`). A file that would pass about 500 lines is split by area, as in `NativeMethods.User32.Windows.cs` and `NativeMethods.User32.Input.cs`. Automation's thematic files (`Extra`, `Menu`, `Clipboard`, `ProcessMemory`, `Shell`) are distributed by DLL.
- `Core/NativeStructs.cs` holds every flat Win32 struct and callback delegate. It may be split by DLL the same way.
- `Core/NativeConstants.cs` holds every constant from both constant sets. Constants that today sit inside Automation's `NativeMethods` (for example `WM_TRAYICON` and `IDI_APPLICATION`) stay in `NativeMethods` unless they collide with a `NativeConstants` name.
- Non-import helpers that live in the interop files today (`KnownFolderIds`, the `IAccessible` COM interface, `WinApi.DrawText`'s span wrapper) move with them into the Core namespace. A helper used by one class only may move into that class.
- The files are moved with `git mv` where a file survives mostly whole, so history follows them.

### 4.2 Which copy wins

For each entry point declared in more than one place:

1. **Name:** Core's name wins (`GetMessage`, `PostMessage`, `SendMessage`, `GetModuleHandle`, `Shell_NotifyIcon`, `GetMonitorInfo`, `SystemParametersInfo`). Automation callers are renamed.
2. **`SetLastError`:** the merged declaration sets `SetLastError = true` if any copy set it. Setting it is harmless for a caller that never reads the error, while dropping it would break a caller that does. Today the readers are `ProcessMemory`, `RegisteredHotkey`, `WinEventHook`, `TriggerManager` and `CrashDump`.
3. **`in` against `ref`:** C# cannot overload on these, so the Core form stays and callers adapt. A Core `in` is widened to `ref` only where the API writes through the pointer. The plan's inventory row for each such pair names the API's documented direction. Of the four pairs today (`DispatchMessageW`, `TranslateMessage`, `EndPaint`, `FillRect`), none writes through that parameter. `CreateDIBSection` also differs in `in`/`ref`, but it takes a different struct and falls under rule 4.
4. **Different data shape:** the merged class carries both shapes as overloads of the one entry point, declared with `LibraryImport` and blittable parameter types. These cover `MONITORINFOEX` (whose `ByValTStr` name becomes a `fixed char[32]`), `BITMAPINFO`, and the `char[]` buffers of `GetClassNameW` and `DragQueryFileW` (`[Out] char[]`, which `LibraryImport` marshals). Where the Automation caller can use Core's shape with no new `unsafe` code, the caller adapts instead and no overload is added: `KillTimer` and `SetTimer` (`nuint` to `nint`), `BitBlt` (an `int` raster op to `uint`), `GetKeyboardState` and `ToUnicodeEx` (an array to a pinned pointer, where the caller already pins or can use `fixed`).
5. **Nullability-only differences** (`CreateWindowExW`, `CreateFontW`): the more permissive annotation (`string?`) wins.

The appendix lists all 32 differing pairs with the rule each falls under. The plan's first phase turns it into a per-pair inventory table that the reviewer checks line by line.

### 4.3 Structs and constants

- **Structs:** Core's definition wins for all nine names. Core's are blittable: a fixed buffer in `PAINTSTRUCT`, an `int` BOOL in `ICONINFO`. Automation's use `byte[]` with `ByValArray` and `bool` with `MarshalAs`, which only runtime marshalling handles. The layouts are identical, so an Automation-only `DllImport` that takes one of these structs keeps working against Core's definition. Field names follow Core's (`biSize`, `cbSize`, `rcMonitor`, `hwnd`), and Automation callers are renamed. Members that only Automation's copy has, such as `RECT`'s and `POINT`'s constructors and `SIZE(int, int)`, are added to Core's struct. `WINRECT` and imaging's `Rect` are replaced by `RECT`; `WinApi.SIZE` by `SIZE`; `WinApi.LOGFONT` and Automation's `LOGFONT` by one `LOGFONT` with a `fixed char` face name (the plan checks that `CHOOSEFONT`'s use of it still marshals as the Automation dialog expects).
- **Constants:** one constant per name. Values never differ, as verified. Where the type differs, Core's type wins and the Automation call sites cast. Comparisons between an `int` message and a `uint` constant compile and stay correct, because every value is below 2^31. Any site that needs a cast is a compile error, never a silent change.

### 4.4 What does not change

- The 99 Automation-only imports keep `DllImport` with their current `CharSet`, delegate and array marshalling. They move files and namespace, not form.
- Entry points declared in exactly one non-holder class stay there: the two non-duplicated imports in `InputDialogHelper`, `CrashDump`'s `MiniDumpWriteDump`, `D2DFactoryManager`'s `D2D1CreateFactory`, the WIC imports. Only duplicated entry points move. Holder classes (`Automation.Interop.NativeMethods`, `WinApi`) fold whole.
- `Controls.TrayIcon`, the message loop and every public Automation type keep their behaviour.

## 5. The two TrayIcon classes (owner call OC-15)

**Decision: remove `Darkraise.Win32UI.Automation.Os.TrayIcon` in 2.0.0, in this work.** This departs from the steer (`[Obsolete]` first, removal a release later), for reasons the steer did not have:

- The type has never shipped under its current name (section 2). Every 1.x user of `Darkraise.Automation.Os.TrayIcon` must already change their `using` and target framework to move to 2.0.0, so removing it now costs them no additional breaking release.
- Under semantic versioning, "a release later" means 3.0.0. `[Obsolete]` would keep the duplicate, and the interop only it uses (`NOTIFYICONDATA` with a `ByValTStr` tip, `RegisterClassW` with a delegate field, a second `Shell_NotifyIconW`), for a whole major version.
- No consumer exists in this repository, darkfoto or the modder.
- It is strictly weaker than the Controls one. It always shows the generic `IDI_APPLICATION` icon, a `Tooltip` set after `Show` never reaches the shell, and it has no TaskbarCreated recovery and no context menu. Its one distinct trait is that it pumps its own thread, so it needs no message loop on the caller's thread. A script that needs that can host `Controls.TrayIcon` on a thread that pumps, which the changelog entry says.

What the removal touches: `Automation/Os/TrayIcon.cs` is deleted, along with the declarations whose last caller it was (Automation's `NOTIFYICONDATA`, `Shell_NotifyIconW`, `LoadIconW` if unused elsewhere, `IDI_APPLICATION`, `WM_TRAYICON`). `CHANGELOG.md` gets a `### Removed` entry: "`Darkraise.Win32UI.Automation.Os.TrayIcon` (1.x `Darkraise.Automation.Os.TrayIcon`): use `Darkraise.Win32UI.Controls.TrayIcon`, created on a thread that runs a message loop". The `CLAUDE.md` Automation `Os/` line drops `TrayIcon`.

**If the owner keeps the steer at review,** only phase 2 changes. The class gets `[Obsolete("Use Darkraise.Win32UI.Controls.TrayIcon, created on a thread that runs a message loop. This type will be removed in 3.0.0.")]`, its interop is rewired to the canonical set like every other Automation file, the changelog entry goes under `### Deprecated`, and a register row records the 3.0.0 removal. Every other phase stays as written.

## 6. DirectWrite

### 6.1 Home and shapes

- **Home:** `src/Darkraise.Win32UI/Graphics/Direct2D/`, namespace `Darkraise.Win32UI.Graphics.Direct2D`. `DWriteInterfaces.cs` and `DWriteGlyphInterfaces.cs` stay. A new `DWriteFontInterfaces.cs` takes the imaging-only interfaces (`IDWriteFontFamily`, `IDWriteLocalizedStrings`, `IDWriteGlyphRunAnalysis`), and a new `DWriteConstants.cs` takes the imaging `DWrite` class's DirectWrite enum values (`FontStretchNormal`, the alignment, wrapping, line-spacing, rendering, measuring and texture constants) and its `FactoryType`. `Imaging/Interop/DWrite.cs` and `DWriteText.cs` are deleted.
- **Shapes:** the Direct2D copy is canonical. `IDWriteTextLayout` inherits `IDWriteTextFormat`, and the Direct2D names are kept, including its `_Layout` suffixes for the layout overrides of format methods such as `SetFontWeight_Layout`. Imaging callers are renamed.
- **Structs:** the `DWRITE_*` names are kept (`DWRITE_GLYPH_RUN`, `DWRITE_GLYPH_OFFSET`, `DWRITE_TEXT_RANGE`, `DWRITE_TEXT_METRICS`, `DWRITE_HIT_TEST_METRICS`). The imaging-only `DWriteClusterMetrics` and `DWriteMatrix` become `DWRITE_CLUSTER_METRICS` and `DWRITE_MATRIX`. The plan checks every field's type and order against `dwrite.h` before the imaging copy is deleted.
- **Marshalling form:** each interface keeps the string-marshalling form of the copy it is taken from. That is per-parameter `[MarshalAs(LPWStr)]` on the Direct2D interfaces and `StringMarshalling.Utf16` on the imaging-only ones; both produce the same UTF-16 ABI.
- **`DWriteCreateFactory`:** one declaration in `Core/NativeMethods.DWrite.cs`, `internal static partial int DWriteCreateFactory(int factoryType, in Guid iid, out nint factory)`. Both callers cast their factory-type enum. It is not placed on `D2DFactoryManager`, whose static COM state (`StrategyBasedComWrappers`, the factories) the imaging backend must not touch from its worker threads.

### 6.2 The slot rule

The vtable order is the declaration order, and a wrong slot corrupts every call after it, silently. So for each of the six interfaces, the plan first builds a slot table from `dwrite.h`: slot number, method, the Direct2D signature, the imaging signature, and which side calls it. The table was measured for this spec:

| Interface | Called by the Direct2D side | Called by the imaging side |
|---|---|---|
| `IDWriteFactory` | `GetSystemFontCollection`, `CreateCustomFontCollection`, `RegisterFontCollectionLoader`, `CreateFontFileReference`, `CreateTextFormat`, `CreateTextLayout`, `CreateEllipsisTrimmingSign` | `GetSystemFontCollection`, `CreateTextFormat`, `CreateTextLayout`, `CreateGlyphRunAnalysis` |
| `IDWriteFontCollection` | `FindFamilyName` | `GetFontFamilyCount`, `GetFontFamily`, `FindFamilyName` |
| `IDWriteTextFormat` | `SetTextAlignment`, `SetParagraphAlignment`, `SetWordWrapping`, `SetTrimming` | (through the layout) `SetTextAlignment`, `SetWordWrapping`, `SetLineSpacing` |
| `IDWriteTextLayout` | `SetUnderline`, `Draw`, `GetLineMetrics`, `GetMetrics`, `HitTestPoint` | `SetFontFamilyName`, `SetFontWeight`, `SetFontStyle`, `SetFontSize`, `Draw`, `GetMetrics`, `GetClusterMetrics`, `HitTestPoint`, `HitTestTextPosition`, `HitTestTextRange` |
| `IDWritePixelSnapping`, `IDWriteTextRenderer` | `DrawGlyphRun` (implemented, called by DirectWrite) | none |

Rules, per slot:

1. A slot that is a placeholder on one side takes the other side's real signature.
2. A slot called by one side only takes that side's signature. Example: `CreateGlyphRunAnalysis` takes the imaging form (`in DWRITE_GLYPH_RUN`, `out IDWriteGlyphRunAnalysis`).
3. A slot called by both sides with the same ABI and the same managed types takes either. The Direct2D form is the default.
4. A slot called by both sides with different managed types takes the raw form (`nint` for an interface pointer). The side that had the typed form then converts by hand, doing exactly what its generated stub did: `ComInterfaceMarshaller<T>.ConvertToManaged(ptr)`, then `Marshal.Release(ptr)`. The implementer reads the generated stub under `obj/` to confirm this before writing the replacement. Today this applies to `IDWriteFactory.GetSystemFontCollection` (Direct2D `out IDWriteFontCollection`, imaging `out nint`). The slot table names any other case.

### 6.3 Why rule 4 matters

The imaging backend deliberately wraps each raw pointer itself with its own `StrategyBasedComWrappers` and `CreateObjectFlags.UniqueInstance`, because it is used from two threads (`DirectWriteTextBackend.cs`, `WindowsFontCatalog.cs`). If its slots took typed `out` parameters, the generated marshaller would create the wrappers instead, through the default instance. That changes object identity and lifetime on the backend's threads, with no compile error. Rule 4 keeps both sides' wrapper creation exactly as it is.

## 7. The guard test

`tests/Darkraise.Win32UI.Tests/Architecture/InteropDeclarationTests.cs` is a new folder and class. It reflects over `typeof(WindowsImaging).Assembly` with all binding flags, as `WindowsImagingAssemblyTests` does. It holds four facts:

1. **`EachNativeEntryPointHasOneDeclaringType`.** Every method carrying `DllImportAttribute` is grouped by its library (file name without extension, upper case) and its `EntryPoint`. Each group's declaring types, mapped to the outermost type that is not compiler-generated, must be exactly one type. A `LibraryImport` stub is a local function of its partial method, so it maps to the declaring class. The test also asserts it found at least 300 imports, including `DWRITE`, so that it is not vacuous.
2. **`EachComInterfaceIidIsDeclaredOnce`.** Interfaces carrying `GuidAttribute` together with `GeneratedComInterfaceAttribute` or `ComImportAttribute` are grouped by GUID, and each group must have one member.
3. **`NoTwoInternalInteropTypesShareAName`.** Non-public types are grouped by simple name, and each name must appear once. The rule covers top-level types, plus nested value types, which catches `WinApi.SIZE`. Compiler-generated types, file-local types and names containing `<` are excluded. On master today this is exactly the interop collisions of section 2: the nine structs, `LOGFONT`, `NativeMethods`, `NativeConstants` and the six `IDWrite*` interfaces. Public types are excluded, so the public `Icon` and `MouseButton` pairs do not trip it.
4. **`DirectWriteDeclarationsHaveOneHome`.** Every type whose name starts with `IDWrite`, `DWRITE_` or `DWrite` is declared in `Darkraise.Win32UI.Graphics.Direct2D`.

**Ratchet.** Phase 1 commits the test green, with a static allowlist per fact holding exactly today's offenders. Each fact also fails when an allowlisted entry is no longer an offender ("remove it from the allowlist"), so every later phase must shrink the list in the same commit that removes the duplicate. Phase 6 deletes the allowlists. Every commit on the branch therefore keeps the suite green, and the list is the progress record.

**Shown red.** Phase 1 shows each fact failing on master with the allowlist emptied, and records the failure output (the offender list) in the plan's notes as the inventory's cross-check. Phase 6 shows fact 1 red against a deliberate one-line duplicate (`GetDC` declared once more in a control), then reverts it.

Fact 3 cannot see a copy under another name (`WINRECT`, the imaging `Rect`). Those are covered by the acceptance `rg` check (section 10, item 2), not by the test.

## 8. Phases

Each phase ends green (`tools/build.sh`, the Win32UI suite filtered to the touched namespaces, the guard test) and is committed on its own. Behaviour-preserving moves and the TrayIcon removal are separate commits.

1. **Baseline, inventory and guard.** Record `tools/warnings.sh win32ui` (the count per rule) and a public-surface listing of `Darkraise.Win32UI.dll` on master. The listing comes from a throwaway reflection dump of every public and protected type and member, which is not committed. Capture the dark and light pages that draw the most text (`tools/capture.sh --mode dark,light` of the Typography and CodeDisplay pages and one TrayIcon demo page). Turn the appendix into the per-pair inventory and build the DirectWrite slot table (section 6.2). Add `InteropDeclarationTests` with its allowlists, and show it red with the allowlists emptied.
2. **Remove the Automation `TrayIcon`** (section 5), with its now-unused interop, the changelog entry and the `CLAUDE.md` line. The guard's allowlist loses `Shell_NotifyIconW`.
3. **Fold `Automation.Interop` into Core, compile-driven.** Move the 15 files into `Core/` under namespace `Darkraise.Win32UI.Core`, distributed by DLL (section 4.1). In the same commit, delete every member that now conflicts: identical imports, the nine struct pairs (merged per section 4.3) and the 79 constants. Switch the 47 source and 3 test files from `using Darkraise.Win32UI.Automation.Interop;` to `using Darkraise.Win32UI.Core;`. This is the largest commit and is purely mechanical. The Automation and CodeDisplay test namespaces run in full.
4. **Collapse the remaining 66-pair differences.** Apply the renamed imports, the `SetLastError` union, the `in`/`ref` adaptations and the shape overloads (section 4.2), one inventory row at a time. After this phase the guard's allowlist for fact 1 holds no Core-and-Automation pair.
5. **Fold `WinApi` and the stray copies.** Fold `WinApi.cs` whole, with its nested `SIZE`, `LOGFONT` and `WINRECT` and its `DrawText` helper. Remove the duplicated imports from `InputDialogHelper`, `ImageLoader` (`BitmapData`), `CodeClipboard`, `OsdRect`, `CrashDump` and `WicInterop`; each now calls `Core.NativeMethods`. `CrashDump` is checked to call nothing whose type initialiser does work, since its helper mode runs first thing in `Main`. Today `Core.NativeMethods` has no static constructor and only constant-like static fields.
6. **DirectWrite** (section 6), then the end of the branch: delete the allowlists, show fact 1 red against the deliberate fault, and run the verification in section 9. The last task writes the registers: closeout register row 8 becomes done with its commits, and cross-platform row 9 gets a closing note naming this spec, the corrected counts and the out-of-scope assemblies.

Phases 3 to 5 can be split further by the plan, for example phase 3 by folder, as long as each commit compiles and the guard stays green.

## 9. Verification

- **Build:** `tools/build.sh` on the solution, with no error and no warning. The solution includes the samples, so the Automation Helper (WPF, which uses `Automation.Os` and other public Automation types) and the Win32UI Demo compile.
- **Warnings:** `tools/warnings.sh win32ui` shows no warning the branch added, compared per rule with phase 1's baseline. `TreatWarningsAsErrors` stays on.
- **Tests:** the guard test; per phase, the Win32UI suite filtered to the touched namespaces (`Automation`, `CodeClipboard` and `CodeDisplay*`, `TrayIcon`, `Imaging.Windows`, `Imaging.Text`, `Graphics`); at the end, `tools/test.sh --project all -c Release` in the background with a timeout, with `--exclude-trait Category=Corpus` where the LFS corpus is not checked out. The DirectWrite goldens (`TextRenderTests`, `DirectWriteTextBackendTests`, `PreMoveDfpTests`, trait `SystemFontDependent`) and the editor suite are the safety net for section 6. A golden that moves is a defect of this work, never a re-pin.
- **Public surface:** the phase 1 reflection dump, rerun on the branch, differs from master by exactly the `Darkraise.Win32UI.Automation.Os.TrayIcon` type and its members. With the steer instead (section 5), it does not differ at all.
- **Captures:** the phase 1 pages are captured again in dark and light, and both sets are opened and looked at. Byte equality is not required, because deterministic captures (closeout Part E) are not yet built. Any visible text difference is a defect.
- **Live checks** (the paths no test can reach without a real window): in the Win32UI Demo (`tools/app.sh demo start`), the tray icon page (show, tooltip, left and right click, context menu), CodeDisplay copy, cut and paste, and a window drag and resize. In the Automation Helper (started with `Start-Process -PassThru` and its PID recorded, then stopped with `Stop-Process -Id`), the Window Finder, the Element Inspector, Screen Capture and the Color Picker. What was seen is recorded in the plan's notes.
- **Other repositories:** `dotnet build darkfoto.sln` in `../darkfoto` (its `DarkraisePath` default resolves to this checkout) and `dotnet build DarkraiseModder.slnx` in `../darkraise-modder` (a relative `ProjectReference`), both against the branch checked out in place, with no file changed in either repository. This only builds; it does not touch modder code, consistent with the machine-scope rule. If either fails for a reason unrelated to this branch (the same failure on master), the failure and the `rg` evidence (darkfoto uses no Automation type; the modder uses only `Automation.Input.Clipboard`, whose public surface is unchanged) are recorded instead.
- **Processes:** `dotnet build-server shutdown` after builds (the scripts do it), and `pwsh -NoProfile -File tools/orphans.ps1` lists nothing the work started.

## 10. Acceptance

1. `InteropDeclarationTests` passes with no allowlist, and it was shown red on master and against a deliberate duplicate.
2. `rg` finds no `namespace Darkraise.Win32UI.Automation.Interop`, no `WinApi`, no `WINRECT`, no `src/Darkraise.Win32UI/Imaging/Interop/` file, no `struct Rect` in Win32UI and no `Automation.Os.TrayIcon`.
3. The public surface differs from master only by the removed Automation `TrayIcon`; `CHANGELOG.md` and `CLAUDE.md` say so.
4. `tools/build.sh` builds the solution with no warning, and `tools/warnings.sh win32ui` shows nothing the branch added.
5. `tools/test.sh --project all -c Release` passes, and no DirectWrite golden was re-pinned.
6. darkfoto and the modder build against the branch with no change in their repositories.
7. Captures and live checks are recorded, with nothing different seen.
8. No darkraise process started by the work is left running.
9. Closeout register row 8 and cross-platform register row 9 carry their closing notes.

## 11. Risks

- **A wrong DirectWrite slot** corrupts a call silently, with a crash or wrong text. It is mitigated by the `dwrite.h` slot table, which is reviewed, and by goldens that exercise the highest called slot (`HitTestTextRange`). It is not fully retired: an uncalled slot after the last called one is never exercised, but it also cannot misroute a call.
- **COM lifetime on the imaging threads.** Rule 4 (section 6.2) keeps the hand-made wrappers. This is not retired until the implementer has read the generated stub for each converted slot.
- **Automation paths with no automated test** (OSD windows, the input dialog, hotkeys, hooks, the popup menu) need real windows, which the test rules forbid outside the `AutomationWindows` collection. The live checks cover the Automation Helper's paths; the OSD, the input dialog and the popup menu are covered only by compilation and review of mechanical call-site edits. This risk remains, and it is small, because no logic changes there.
- **`in` against `ref`** on an API that writes would drop the write silently. Each of the five pairs is checked against the API's documented direction in the inventory.
- **A moved `char[]` buffer import** whose overload marshals differently (`[Out] char[]` under `LibraryImport` against runtime marshalling under `DllImport`) could truncate text. `GetClassNameW` is covered by `WindowFinderTests`; `DragQueryFileW` is not covered by any test, so file drop on the Win32UI Demo joins the live checks.
- **Concurrent closeout plans.** Plans 3 to 7 might touch the same files, for example the imaging text backend. The programme is sequential, and this branch is merged to `master` before the next plan's branch is cut (the repository's git rule), so a conflict is a rebase, not a lost fix.

## 12. Follow-up rows this spec creates

None by default. If the owner keeps the steer for OC-15, one row: "remove `Darkraise.Win32UI.Automation.Os.TrayIcon` in 3.0.0".

## 13. Decisions taken for the owner

1. **The canonical holder is `Darkraise.Win32UI.Core`** (`Core/NativeMethods.<Dll>.cs`, `NativeStructs.cs`, `NativeConstants.cs`), and the Automation interop namespace is folded into it. Alternatives were a new neutral `Interop` namespace (more churn for no gain) or two holders kept apart (the collision stays). Reason: it is source-generated, already documented as the home, and leaves Core consumers untouched.
2. **On conflicts, Core's name and signature win; `SetLastError` is the union; data-shape differences become `LibraryImport` overloads in the one class; `in`/`ref` and integer-width differences are absorbed by the callers.** The alternative, Automation's forms winning, would bring runtime marshalling into Core. Reason: no caller loses behaviour, and the guard allows overloads within one type.
3. **Core's struct definitions and field names win**, and Automation's extra constructors are added. The alternative was PascalCase fields everywhere, which would mean more churn in Core and drifting from the header names Core keeps. Reason: Core's are blittable.
4. **Constants: Core's type wins** on the 35 type conflicts, and callers cast. Reason: no value conflicts, and every needed cast is a compile error, never silent.
5. **The Automation-only `DllImport` declarations are not converted** to `LibraryImport`. The alternative was converting all 99 now. Reason: that is a separate risk class (delegate callbacks, `ByValTStr` structs) with no consumer asking for it, and dedupe does not need it.
6. **Scope is the `Darkraise.Win32UI` assembly.** The editor's and WpfEx's own declarations stay. The alternative was a public interop surface or a new `InternalsVisibleTo`. Reason: neither is wanted for a few clipboard and key-state calls.
7. **Holder classes fold whole; non-holder classes lose only their duplicated imports.** The alternative was moving every import in the assembly into `NativeMethods`. Reason: least churn, and the guard enforces the rule that matters.
8. **DirectWrite has one home in `Graphics/Direct2D`, with the Direct2D shapes and `DWRITE_*` names canonical, per the slot rule of section 6.2.** Alternatives were the imaging shapes, or leaving the interfaces duplicated. Reason: the Direct2D copy is complete and matches `dwrite.h`, and the slot rule keeps the imaging backend's threading behaviour.
9. **`DWriteCreateFactory` is declared once in `Core.NativeMethods`**, with an `int` factory type. The alternative was on `D2DFactoryManager`. Reason: the imaging threads must not initialise the Direct2D manager's static COM state, and Core needs no Direct2D type.
10. **OC-15: the Automation `TrayIcon` is removed in 2.0.0, not marked `[Obsolete]`.** This departs from the steer. Reason: it never shipped under its current name, 2.0.0 already breaks its 1.x name, a later removal would wait for 3.0.0, and it has no consumer. The one-phase swap back to the steer is written out in section 5.
11. **The guard is a reflection test with a shrinking allowlist.** Alternatives were an analyzer or a source scan. Reason: it is cheap, sees generated stubs, matches the existing architecture test, and keeps every commit green.
12. **Text rendering is verified by the existing DirectWrite goldens plus looked-at captures, not byte-equal captures**, because deterministic captures (closeout Part E) are not built yet.
13. **darkfoto and the modder are verified by building them against the in-place branch**, with an `rg` fallback if either fails the same way on master.

## Appendix: the 32 differing pairs (Core form first)

| Entry point | Difference | Rule (section 4.2) |
|---|---|---|
| `BitBlt` | raster op `uint` against `int` | caller casts |
| `CreateDIBSection` | `in BITMAPINFOHEADER` against `ref BITMAPINFO` | overload (`BITMAPINFO`) |
| `CreateFontW`, `CreateWindowExW` | nullability only | `string?` |
| `GetModuleHandleW` | name `GetModuleHandle`; Automation sets `SetLastError` | Core name, union |
| `DragQueryFileW` | `nint` buffer against `char[]` | overload (`[Out] char[]`) |
| `Shell_NotifyIconW` | name; `NOTIFYICONDATAW` against `NOTIFYICONDATA` | Automation copy removed with its `TrayIcon` (phase 2) |
| `ClientToScreen`, `DestroyIcon`, `GetClientRect`, `GetWindowLongPtrW`, `GetWindowRect`, `MessageBoxW`, `ScreenToClient`, `SetForegroundWindow`, `SetWindowLongPtrW`, `ShowWindow` | Automation sets `SetLastError` | union |
| `DestroyWindow`, `MoveWindow`, `SetLayeredWindowAttributes` | Core sets `SetLastError` | union |
| `GetMessageW`, `PostMessageW` | name `GetMessage`, `PostMessage`; Core sets `SetLastError` | Core name, union |
| `GetClassNameW` | `nint` buffer against `char[]`; Automation sets `SetLastError` | overload (`[Out] char[]`), union |
| `DispatchMessageW`, `TranslateMessage`, `EndPaint`, `FillRect` | `in` against `ref` | caller uses `in` (none writes) || `GetKeyboardState`, `ToUnicodeEx` | `byte*`/`char*` against arrays | caller pins (`fixed`) |
| `GetMonitorInfoW` | name `GetMonitorInfo`; `MONITORINFO` against `MONITORINFOEX` | Core name; overload (`MONITORINFOEX`, blittable) |
| `KillTimer`, `SetTimer` | `nint` against `nuint` ids and return | caller casts |

The other 34 pairs agree on parameter types and `SetLastError`, and the Automation copy is simply deleted in phase 3.

## Sources

- Microsoft Learn, "Native code interop with Native AOT": https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/interop (interop "works similarly in Native AOT and non-AOT deployments").
- Microsoft Learn, "P/Invoke source generation": https://learn.microsoft.com/en-us/dotnet/standard/native-interop/pinvoke-source-generation (`LibraryImport` generates marshalling at compile time; runtime IL stubs for `DllImport` "aren't available for ahead-of-time (AOT) compiler or IL trimming scenarios"; `CharSet` is replaced by `StringMarshalling`; some `MarshalAs` settings are unsupported).
- Repository evidence: master `1f2cacb0`, tag `v1.0.1` (`8a4f66fe`), the move commit `e508c813`, `CHANGELOG.md` `[Unreleased]` (Changed and Removed).
