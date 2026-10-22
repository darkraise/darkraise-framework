# Cross-platform spec 5 — Win32UI builds strict Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make `src/Darkraise.Win32UI` build with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended` by fixing every one of its 446 warnings (public renames included, one suppression), with the behaviour fixes pinned by tests and darkfoto following on its own branch.

**Architecture:** Task 1 adds the counter (`tools/warnings.sh`) and records baselines. Tasks 2 to 12 are the serial rename phase on an in-place branch: every public rename, every member that becomes `static`, the hidden-member fixes, and a recount. Tasks 13 to 21 are three folder lanes (A `Controls`, B `Automation` and `AutomationApp`, C everything else) run as three parallel waves of three tasks, each task in its own worktree. Tasks 22 and 23 flip the switch, write the CHANGELOG and run the acceptance.

**Tech Stack:** .NET 10 SDK 10.0.401 (`net10.0-windows`), C# latest, Roslyn analyzers (`AnalysisLevel=latest-recommended`), xUnit v3 on Microsoft Testing Platform, Git Bash, `rg`, `sed`, `perl`, csharpier, git worktrees.

**Spec:** docs/superpowers/specs/2026-10-11-cross-platform-5-win32ui-warnings-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the plan runs parallel waves (spec §6, owner ruling 3), which only the subagent controller can do; 2 of 23 tasks are heavy (Tasks 9 and 10).

**Plan review:** 2026-10-11 — dr-superpowers:judge-opus — executability 15 / coherence 16 / coverage 18 / assumptions 16 (round 1)

**Parallelism:** waves — 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13-15 | 16-18 | 19-21 | 22 | 23

**Integration check:** `bash tools/test.sh --project win32ui,editor`

**Worktree setup:** none

## Global Constraints

- Repositories: framework `FW` = `C:/Repositories/Personal/darkraise-framework`; darkfoto `DF` = `C:/Repositories/Personal/darkfoto`. darkraise-modder is not edited by this plan (register row 86 is a modder-repo session).
- Branches: the in-place branch `feat/cross-platform-5` in `FW` and in `DF` (Task 1 creates both). Tasks 1 to 12, 22 and 23 work in `FW` itself, never in a worktree: darkfoto builds against the `FW` path. Tasks 13 to 21 work in the parallel worktree their dispatch names, where every path below is relative to that worktree's root, and they edit no file outside their **Files** block.
- Ledger directory `L` = `C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-11-cross-platform-5-win32ui-warnings` (git-ignored). Shell state does not persist between Bash calls: a call that uses `L`, `SCOPE` or another variable defines it first.
- `SCOPE` = `src/Darkraise.Win32UI src/Darkraise.Win32UI.Generators src/Darkraise.Imaging.Editor samples tests`. No command of this plan edits `src/Darkraise.WpfEx`, `src/Darkraise` or `tools/generate-icons.mjs`.
- `COUNT <args>` means `bash tools/warnings.sh win32ui <args>` from the working root (Contract C1). It prints each warning once, a per-rule count and `total: N`; exit 0 when N is 0, 1 when warnings remain, 2 on a build error. It never kills a process, so every task may run it.
- **Serial tasks (1 to 12, 22, 23):** `BUILD` means `bash tools/build.sh` (the whole solution; read `errors: 0`). `TEST <text>` means `bash tools/test.sh --project win32ui <text>` (tests whose full name contains the text). `SUITES` means `bash tools/test.sh --project win32ui,editor`, started as a background Bash task with a 1800000 ms timeout and waited for with the Monitor tool (about 3 minutes; read `win32ui: passed` and `editor: passed`). `DFBUILD` means, from `DF`: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; dotnet build-server shutdown` (expected: prints nothing).
- **Lane tasks (13 to 21) never run** `tools/test.sh`, `tools/build.sh`, `tools/capture.sh`, `tools/app.sh` or `dotnet build-server shutdown`: those kill test processes and build servers by name, so in one lane they would kill another lane's run. They use only `COUNT` and these two, from their worktree root:
  - `LBUILD`: `timeout 900 dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj --disable-build-servers --nologo -v q 2>&1 | grep -E ": error " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'` (expected: prints nothing).
  - `LTEST [text]`: `timeout 1800 tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows/Darkraise.Win32UI.Tests.exe --no-ansi --filter "FullyQualifiedName~<text>" 2>&1 | grep -aE '^failed |^\s+(total|failed|succeeded|skipped):|^\s+(Assert\.|Expected|Actual)'`; with no text, omit `--filter "..."` (the whole suite, about 12,000 tests in a minute). Read `failed: 0`. Run `LBUILD` first: `LTEST` does not build.
- **How lane tests stay apart:** each lane builds in its own worktree without build servers; a new test that touches the registry or the file system uses a name containing a fresh GUID. A test that fails because a machine-wide resource is busy (the clipboard, the foreground window, a hotkey) is run once more alone with `LTEST <ClassName>`; if it passes alone, note it in the report as a concurrent-run collision and continue.
- **Tests never create a real popup or window HWND.** Use the existing `*ForTest` seams. Theme tests carry `[Collection("ThemeManager")]` and call `ThemeManager.Initialize()` in the constructor.
- `REPLACE` commands are written out in full as `rg -l0 '<pattern>' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E '<script>'`. Files have mixed LF and CRLF line ends, so a `sed` or `perl` pattern of this plan never relies on `$` alone to find a line end. Run each command exactly as written, then build: the compiler lists what a command missed.
- Line numbers in this plan are those of `master` at `391e2635`. They shift as tasks land: find a site by the quoted text, or by `COUNT`, never by the number alone.
- **Compile-fix rules for the rename phase**, applied to each error the build reports after a command:
  - `CS0176` (a static member reached through an instance): replace the receiver expression in front of the member with the type name the message gives (`_busySpinner.Start(this)` becomes `BusySpinner.Start(this)`).
  - `CS0103` naming `ThemeTokens` or `ThemeRenderer`: add `using Darkraise.Win32UI.Theming;` or `using Darkraise.Win32UI.Graphics;` to that file's usings.
  - `CA1822` reported as an **error** (the strict `Darkraise.Imaging.Editor` and darkfoto): add `static` after the member's access modifier, then apply the `CS0176` rule to its callers.
  - A member that is `virtual`, `abstract`, an `override` or an interface implementation is never made `static`. If a step would need that, or a `static` change would alter what a subclass or a theme can vary, stop and report NEEDS_CONTEXT with the member's name (spec §4).
- **Public API:** only the renames, removals and `static` changes this plan names are made. Lane tasks (13 to 21) change no public or protected name, signature or type, except the three additive `IDisposable` implementations.
- **Suppressions:** Task 20 adds exactly one `[SuppressMessage]` (`CA5350`). No other task adds a `[SuppressMessage]`, `#pragma warning disable`, `NoWarn` entry or `.editorconfig` line.
- **Mechanical recipes (spec §3.3)**, applied exactly; none changes behaviour:
  - `CA1859`: change the declared type of the flagged private field, local, parameter or return to the concrete type the warning names, and adjust that member's own uses. Public signatures stay.
  - `CA1805`: delete the initializer that sets the default value (`= 0`, `= false`, `= default`), keeping the declaration.
  - `CA1822` on a `private` member: add `static` after `private`; remove any `this.` in front of calls to it. Re-run `COUNT`: a member whose only instance use was that call is flagged next, and gets the same fix.
  - `CA1868`: delete the `Contains` guard around `Remove`; where the guard had an `else`, write `if (!set.Remove(x)) set.Add(x);`.
  - `CA1854`: replace a `ContainsKey` check followed by an indexer read with one `TryGetValue`, keeping the branches as they are.
  - `CA2020`: declare the flagged operand with the alias: its parameter `IntPtr wParam` becomes `nint wParam` (`IntPtr` and `nint` are one type, so overrides, callers and delegates are unaffected), and a cast `(IntPtr)(<long expression>)` becomes `(nint)(<long expression>)`. Never `checked(...)`, never `unchecked(...)`.
  - `CA1806` discard: put `_ = ` in front of the call (`_ = NativeMethods.ReleaseDC(hwnd, hdc);`). An expression-bodied `void` member becomes `=> _ = Call(...);`.
  - `CS1573`: add the missing `/// <param name="...">...</param>` lines to the existing doc comment, in parameter order, one short sentence each saying what the parameter is.
  - `CS1574`, `CS0419`: point the `cref` at the member that exists, with its parameter list when overloads make it ambiguous (`cref="IDrawingContext.DrawImageData(...)"` with that overload's parameter types); if no such member exists in this assembly or the BCL, replace `<see cref="X"/>` with `<c>X</c>`.
  - `CS1734`: a `<paramref name="x"/>` whose `x` is not a parameter of the documented member becomes `<c>x</c>`.
- **Culture rule (spec §3.3):** text a machine reads (files, registry values, protocol and Win32 strings, keys, comparisons) uses `CultureInfo.InvariantCulture` or `StringComparison.Ordinal`; text a person reads uses `CultureInfo.CurrentCulture`. Each lane task names its sites and their class.
- Formatting: `csharpier format <files>` (the standalone CLI, never `dotnet csharpier`; width 130) on every `.cs` file a task created or changed, before its commit. In `FW`: `git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format`. In a lane worktree csharpier skips files under git-ignored folders, so pass an empty ignore file: `: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"`, and expect `Formatted N files` with N above 0.
- Comments: only those the plan's code carries; never name a task, a lane, a register row or this plan in a comment. Edit `.draml`, `.csproj`, `.md` files with the Edit tool. Save a script or file the plan gives with the Write tool.
- Commits are local, conventional (`<type>(<scope>): <subject>`, 50 characters max, imperative). Never push, never merge by hand. `docs/superpowers/` is git-ignored: no task adds a file there.
- After any `dotnet build` or test in a serial task, run `dotnet build-server shutdown` (the `tools/` scripts do it themselves).

## Contracts

- **C1 — Warning counter** (Task 1; used by every later task): `tools/warnings.sh <core|win32ui> [--except] [prefix ...]`. It builds `src/Darkraise/Darkraise.csproj` or `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` in Debug with `--no-incremental --disable-build-servers -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false` under `timeout 900`. Output: each warning of that project once as `<path relative to the project folder>(<line>,<col>): warning <RULE>: <message> (<help url>)`, then `--- per rule` and one `<count> <RULE>` line per rule, then `total: <N>`. Warnings of referenced projects are left out. With prefixes it keeps only warnings whose path starts with one of them; with `--except` only those whose path starts with none. Exit 0 when N is 0, 1 otherwise, 2 on a build error, a timeout or bad arguments (`--except` without a prefix, an unknown project or option).
- **C2 — Culture helper** (Task 1; used by Tasks 17 and 18): `tests/Darkraise.Win32UI.Tests/TestCulture.cs`, `namespace Darkraise.Win32UI.Tests`, `internal static class TestCulture` with `public static void RunUnderGerman(Action action)`: runs `action` with `CultureInfo.CurrentCulture` set to `de-DE`, restoring the previous culture in `finally`.
- **C3 — New names** (Tasks 2 to 11; used by every later task and by Task 22's CHANGELOG):

  | Old | New | Task |
  |---|---|---|
  | `ResolutionKeys._2560x1440` and the six others | `R2560x1440`, `R1920x1080`, `R1600x900`, `R1366x768`, `R1280x720`, `R1024x768`, `R800x600` | 2 |
  | `OsVersion.MinWin10_1607`, `_1809`, `_1903`, `MinWin11_22H2`, `_23H2`, `_24H2` | `MinWin10V1607`, `MinWin10V1809`, `MinWin10V1903`, `MinWin11V22H2`, `MinWin11V23H2`, `MinWin11V24H2` | 2 |
  | `IImagesCollection`, `IResolutionBasedCollection<T>`, `ResolutionBasedCollection<T>` | `IImageMap`, `IResolutionMap<T>`, `ResolutionMap<T>` | 2 |
  | `CaptureFlags`, `AutotextFlags`, `FindWindowFlags` | `CaptureOptions`, `AutotextOptions`, `FindWindowOptions` | 2 |
  | `WindowTriggerEvent.ActiveNew`, `VisibleNew`; `Mouse.ClickEx` | `ActiveCreated`, `VisibleCreated`; `ClickWith` | 2 |
  | `FileWatchEventArgs`, `WinEventArgs` | `FileWatchChange`, `WinEventInfo` | 2 |
  | `IScript.Exit`, `Resume`, `Stop` | `ExitScript`, `ResumeScript`, `StopScript` | 2 |
  | `AutotextPostfix.Char` | `Character` | 2 |
  | `Single` in `ListSelectionMode`, `CalendarSelectionMode`, `TreeSelectionMode`, `DataGridSelectionMode` | `One` | 3 |
  | `TokenKind.String`, `SyntaxTheme.String`, `SyntaxTokens.String`; `SymbolKind.Object` | `StringLiteral`; `ObjectLiteral` | 3 |
  | `DramlSetter.Int`, `Double`, `String` | `WholeNumber`, `Number`, `Text` | 3 |
  | `MouseWheelEventArgs` | `MouseWheelInput` | 3 |
  | `IconKind.Pointer`; the 14 alias members | `PointerHand`; dropped (Task 4 lists them) | 4 |
  | `KeyCode.Decimal` | `NumPadDecimal` (the key name `"Decimal"` still parses) | 6 |
  | `Stack` (`Controls/LayoutPrimitives`) | `StackPanel` (`View.Stack` and `<Stack>` keep their names) | 7 |
  | `Toast.Margin` (internal), `CodeDisplay.CaptureMouse`/`ReleaseMouseCapture` (private), `Control.Transition` (internal) | `EdgeInset`, `BeginMouseCapture`/`EndMouseCapture`, `BoxTransition` | 8 |
  | 20 `ThemeTokens` members and `Control.Tokens` | `static` (`ThemeTokens.MotionMicroMs`) | 9 |
  | `ThemeRenderer` | `public static class`; `ThemeRenderer.Instance`, `Control.Renderer`, the `Renderer` property of the five paint contexts and the `renderer` parameter of `TabGlyphLayout.PaintHeaderContent` are gone | 10 |
  | the other members with no instance state | `static`; Task 11 writes the list to `L/static-members.md` | 11 |

- **C4 — Lanes** (Tasks 13 to 21). A lane owns folders under `src/Darkraise.Win32UI` and may add test files only in the folders of `tests/Darkraise.Win32UI.Tests/` that mirror its own:

  | Lane | Owns | Tasks (wave 1, 2, 3) | Counter call | Warnings (dry run) |
  |---|---|---|---|---|
  | A | `Controls/` | 13, 16, 19 | `COUNT Controls/` | 195 |
  | B | `Automation/`, `AutomationApp/` | 14, 17, 20 | `COUNT Automation/ AutomationApp/` | 73 |
  | C | every other folder (`Layout`, `Graphics`, `Theming`, `Core`, `Draml`, `Dialogs`, `Application`, `Mvvm`) | 15, 18, 21 | `COUNT --except Controls/ Automation/ AutomationApp/` | 110 |

  A lane task never edits `CHANGELOG.md`, a project file, an `.editorconfig` or a file of another lane.
- **C5 — Ledger files:** `L/baseline.md` (Task 1; read by Task 23): sections `## Warnings`, `## Build`, `## Suites`, `## Editor release warnings`, `## darkfoto` and `## Captures`. `L/captures-before/` (Task 1): the baseline PNGs. `L/app-sequence.sh` (Task 1; run again by Task 23). `L/static-members.md` (Task 11; read by Task 22): one line per member made static, as `<access> Type.Member` (`protected Control.ResolveColor`). `L/lane-counts.md` (Task 12; read by the controller): the recount per lane and per rule.

## Assumptions (evidence)

- The inventory holds: `tools/warnings.sh win32ui` (the script of Task 1) printed `total: 446` with the spec's per-rule numbers on `391e2635`, 2026-10-11, in 39 seconds; `tools/warnings.sh core` printed `total: 0`; `--except` alone, an unknown project and no project each exit 2.
- The `CA2020` recipes work (scratch build, 2026-10-11): a parameter declared `nint wParam` cleared `Animate.cs:262`, `Control.cs:1172-1184` and the ten `Window.HandleMessage` sites; the field `MSG.wParam` declared `nint` cleared `MessageLoop.cs:130,159`, `NativeKeyboardTranslation.cs:78`, `DialogModalHost.cs:87` and `Window.NativeInput.cs:15`; `(nint)(lParam.ToInt64() & ...)` cleared `Window.TextInput.cs:122`. `_ = NativeMethods.ReleaseDC(...)` cleared its `CA1806`.
- The `AlertDialog` override of Task 8 and the `ContextMenu` dispose pattern of Task 16 build with no warning under the strict level (no `CS8764`, `CA1816` or `CA1063`), same scratch build.
- The four behaviour tests were run on `391e2635`, 2026-10-11. Red before the fixes: `AlertDialogTests.ConfirmAndCancelText_SetThroughAModalDialogReference_ReachTheButtons` (`Expected: "Delete file"`, `Actual: ""`), `ArrayBuilderTests.Indexer_PastTheEnd_ThrowsArgumentOutOfRange` (`Actual: typeof(System.IndexOutOfRangeException)`), `DramlSetterCultureTests.BindableDouble_TextValue_IsReadCultureInvariant` and `RegistryHelperCultureTests.GetValue_NumberStoredAsText_IsReadCultureInvariant` (both `Expected: 1.5`, `Actual: 15`). Green with the fixes of Tasks 8, 20, 18 and 17, together with all 43 tests of the four classes.
- `RegistryHelper.GetValue<T>` calls itself without end today: its inner call `GetValue(keyPath, valueName, defaultValue)` binds to the generic overload again and the process dies with a stack overflow (observed 2026-10-11 by the culture test). No code in the framework, darkfoto or the modder calls it (`rg "RegistryHelper\.GetValue<"`). Task 17 fixes it with a cast, because the culture test of spec §8 item 6 cannot run otherwise; it is a latent-bug fix under owner ruling 2.
- The rename commands of Tasks 2, 3, 4, 7, 9, 10 and 11 were run in order in a scratch worktree on `391e2635`, 2026-10-11. After each, the whole solution built with 0 errors once the residual edits listed in that task were made, and on the final tree `bash tools/test.sh --project win32ui,editor` passed (Win32UI 11,964 total, 0 failed; editor 2,015 in 11 shards, 0 failed; 2 minutes 42 seconds).
- The static cascade is larger than the spec's estimate (same dry run): once `Control.Tokens` is static and `Control.Renderer` is gone, `CA1822` goes from 59 to 115 sites; 23 non-private members besides the theme ones become static over three rounds (Task 11 lists them), and 95 private ones stay for lane A. The strict `Darkraise.Imaging.Editor` gets three cascade errors (`CurveEditorControl.PaintGrid`, `PaintIdentityDiagonal`, `PaintSpline`), fixed in Task 9; darkfoto, strict too, can get the same kind and Tasks 9 to 11 fix those by the compile-fix rules.
- After the rename phase the dry run counted 387 warnings before, and about 378 after, the edits it did not make (`MSG` fields, four `MeasureText` crefs): lane A 195, lane B 73, lane C 110. Task 12 records the real numbers; a lane's task is done when its rules reach zero, whatever the count was.
- `ThemeRenderer` is also the type of five public paint-context properties (`TreeViewItemContext.Renderer`, `TabStripRenderContext.Renderer`, `TabMeasureContext.Renderer`, `DataGridHeaderPaintContext.Renderer`, `DataGridCellPaintContext.Renderer`) and of one parameter (`TabGlyphLayout`). A static class cannot be a property's type, so Task 10 deletes them with `ThemeRenderer.Instance`; the spec was amended (§12) and the modder's sites are part of register row 86.
- `tests/Darkraise.Win32UI.Tests/Draml/DramlDemoPagesParseTests.cs` already parses every DramlDemo page, so it is the test spec §8 item 6 asks for; Task 3 shows it red between the enum rename and the markup edit.
- No handled Win32 failure (Tasks 14 and 18) can be provoked by a test: each needs a native call to fail on a valid handle. They get CHANGELOG lines and no test, as spec §3.3 allows.
- No culture site other than `RegistryHelper.GetValue<T>` and `DramlSetter.BindableDouble` changes its output under `de-DE`: the rest format integers, compare ASCII prefixes, or already format person-facing text with the current culture.
- darkfoto's sites are four: `ListSelectionMode.Single` (`src/Darkfoto.App/Shell/Dialogs/PreferencesDialog.View.cs:58`), `t.FormLabelGap` and two multi-line `ThemeRenderer.Instance.MeasureText` calls (`tests/Darkfoto.GuiVerify/LayoutRules.cs:73-91`) (`rg`, 2026-10-11). No subclass of `DarkraiseApplication`, `ScriptBase` or `ContextMenu` in the framework, darkfoto or the modder declares a `Dispose` member.
- The lanes run as the plugin's parallel waves: each task's worktree is detached at the wave's base commit, which answers the spec's concern about worktrees starting from the remote default branch (spec §6.3, amended in §12). Each wave merges before the next starts, so a lane's later task builds on all three lanes' earlier ones.
- `plan-lint` may dispute the subagent Execution line (2 heavy tasks of 23): waves require it.
- The Codex executor lane is off (`codex-gate usable=false reason=plugin-not-enabled review=false lane=false`, 2026-10-11), so no task carries an Executor line.
- Checked against the code on `391e2635`, 2026-10-11, without a run: `KeyCode.Decimal` has no caller (`rg "KeyCode\.Decimal"`), so Task 6 renames one line; `DarkraiseApplication._settingsSaveCts` is a nullable, non-readonly field and its scheduling method returns when it is null (`DarkraiseApplication.cs:22,239`); `TriggerManager.Dispose` is guarded by `_disposed` (`TriggerManager.cs:573`) and `InterruptionTokenSource` is `IDisposable`; the eight capture page labels exist in `samples/Darkraise.Win32UIDemo/Demos` and `tools/capture.sh` takes `--out` and `--mode`. The `MeasureText` crefs of Task 10, the cref targets of Tasks 19 and 21 and the `Dispose` blocks of Tasks 18 and 20 were not built: each task verifies its own with `COUNT`.
- The handled Win32 failures are the seven sites of Task 14 and `HDropReader.ReadHDrop` in Task 18; the de-DE claim rests on the 43 culture sites of the inventory, each classified in Tasks 16, 17 and 18.
- Register rows 27 and 64 are `planned` against this plan; their `done` state is set when the branch is finished, not by a task.
- Plan review round 1 (2026-10-11, judge-opus) found one Important item (Task 5 expected `CA1711` at zero while `Stack` still carries it) and no Critical one; it and the Minor items on `L/static-members.md`, the clean-tree check and the `TabGlyphLayout` parameter were fixed in the plan, which closes the review at round 1.
- Found while planning and left alone (outside the warning list): `Coord.ToString()` formats its fraction with the current culture (`$"{_fraction:F2}f"`, `Automation/Types/Coord.cs:61`), and `ListBoxItemContext.DrawIcon` and `TreeViewItemContext.DrawIcon` end up with one instance and one static overload each (spec §4 makes the stateless one static).

## Task index

1. Branches, warning counter, culture helper and baselines
2. Automation and AutomationApp renames
3. Controls renames
4. Icon aliases
5. Event argument bases, visible fields and override parameter names
6. The Decimal key name
7. Stack becomes StackPanel
8. Hidden members
9. Static theme tokens
10. Static ThemeRenderer
11. Remaining static members
12. Message fields, member summaries and the lane recount
13. Lane A: pointer-size conversions
14. Lane B: ignored Win32 results
15. Lane C: Layout sweep
16. Lane A: culture, results, disposal and nullables
17. Lane B: culture sites
18. Lane C: results, disposal and culture
19. Lane A: static helpers, concrete types and doc comments
20. Lane B: interop, exceptions and disposal
21. Lane C: doc comments and the rest
22. Strict switch, CHANGELOG and docs
23. Acceptance run

---

### Task 1: Branches, warning counter, culture helper and baselines

**Files:**
- Create: `tools/warnings.sh` (replaces `tools/core-warnings.sh`, which is deleted)
- Create: `tests/Darkraise.Win32UI.Tests/TestCulture.cs`
- Modify: `CLAUDE.md` (the Build Commands block)

**Interfaces:**
- Consumes: nothing.
- Produces: C1, C2, C5 (`L/baseline.md`, `L/captures-before/`, `L/app-sequence.sh`); the branches every later task works on.

**Items:** 27, 64

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Create the branches**

Run:

```bash
cd C:/Repositories/Personal/darkraise-framework && git status --short && git switch -c feat/cross-platform-5
cd C:/Repositories/Personal/darkfoto && git status --short && git branch --show-current && git switch -c feat/cross-platform-5
mkdir -p C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-11-cross-platform-5-win32ui-warnings
```

Expected: no dirty path in either repository (the plan, the spec and the register were committed at handoff), darkfoto on `main` before the switch. If a repository is dirty or a branch already exists, stop and report it.

- [ ] **Step 2: Write the counter**

From `FW`: `git mv tools/core-warnings.sh tools/warnings.sh`, then replace the file's whole content with the Write tool:

```bash
#!/usr/bin/env bash
# Count the warnings a project raises under the strict analysis level, each once, optionally only those in
# files under given path prefixes. It rebuilds in Debug without incremental reuse (an unchanged project
# reports no warnings) and keeps warnings as warnings, so every one is listed. Warnings of the projects it
# references are left out: the analysis level given on the command line reaches them too. It never kills a
# process and never shuts the build server down, so several worktrees can run it at once.
#
#   tools/warnings.sh win32ui                         every warning in src/Darkraise.Win32UI
#   tools/warnings.sh core Text/Epub/ Games/          only files under these prefixes (relative to the project)
#   tools/warnings.sh win32ui --except Controls/      only files under none of these prefixes
#
# Projects: core (src/Darkraise), win32ui (src/Darkraise.Win32UI).
# Exit: 0 when no warning remains, 1 when some do, 2 on a build error, a timeout or bad arguments.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

usage() { awk 'NR == 1 { next } /^#/ { sub(/^# ?/, ""); print; next } { exit }' "$0"; }
bad_arguments() { echo "$1" >&2; exit 2; }

PROJECT=""; EXCEPT=0; PREFIXES=""
while [ $# -gt 0 ]; do
  case "$1" in
    --except) EXCEPT=1; shift ;;
    -h|--help) usage; exit 0 ;;
    -*) bad_arguments "unknown option '$1'" ;;
    *) if [ -z "$PROJECT" ]; then PROJECT="$1"; else PREFIXES="$PREFIXES $1"; fi; shift ;;
  esac
done

case "$PROJECT" in
  core) NAME=Darkraise ;;
  win32ui) NAME=Darkraise.Win32UI ;;
  "") bad_arguments "name a project: core or win32ui" ;;
  *) bad_arguments "unknown project '$PROJECT' (core or win32ui)" ;;
esac
[ $EXCEPT -eq 1 ] && [ -z "$PREFIXES" ] && bad_arguments "--except needs at least one path prefix"

LOG="$RUN_DIR/warnings-$PROJECT-$$.log"
trap 'rm -f "$LOG"' EXIT
timeout 900 dotnet build "$ROOT/src/$NAME/$NAME.csproj" --no-incremental --disable-build-servers --nologo -v q \
  -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false >"$LOG" 2>&1
RC=$?

if [ $RC -eq 124 ]; then echo "TIMED OUT after 900s"; exit 2; fi
ERRORS=$(grep -E ": error " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++')
if [ -n "$ERRORS" ] || [ $RC -ne 0 ]; then
  [ -n "$ERRORS" ] && printf '%s\n' "$ERRORS"
  echo "build failed (exit $RC)"
  exit 2
fi

# A warning of this project loses its path up to the project folder. One that names a file elsewhere in the
# repository belongs to a referenced project and is dropped; one that names no repository file is kept.
WARNINGS=$(grep -E ": warning " "$LOG" | sed -E 's/ \[[^]]*\]$//' | tr '\\' '/' \
  | awk -v own="/src/$NAME/" -v root="$(cygpath -m "$ROOT")/" '
      {
        i = index($0, own)
        if (i > 0) { print substr($0, i + length(own)); next }
        if (index(tolower($0), tolower(root)) == 0) print
      }' \
  | awk '!seen[$0]++' \
  | awk -v prefixes="$PREFIXES" -v except="$EXCEPT" '
      BEGIN { n = split(prefixes, p, " ") }
      {
        hit = 0
        for (i = 1; i <= n; i++) if (index($0, p[i]) == 1) { hit = 1; break }
        if (n == 0 || (except ? !hit : hit)) print
      }')
N=$(printf '%s' "$WARNINGS" | grep -c . || true)

if [ "$N" -gt 0 ]; then
  printf '%s\n' "$WARNINGS"
  echo "--- per rule"
  printf '%s\n' "$WARNINGS" | grep -oE ': warning [A-Za-z]+[0-9]+' | awk '{ print $3 }' | sort | uniq -c | sort -rn
fi
echo "total: $N"
[ "$N" -eq 0 ]
```

- [ ] **Step 3: Verify the counter**

Run from `FW`, one at a time (each count is a full rebuild, under a minute):

```bash
bash tools/warnings.sh win32ui | tail -1; echo "exit ${PIPESTATUS[0]}"
bash tools/warnings.sh win32ui Controls/ | tail -1
bash tools/warnings.sh win32ui --except Controls/ Automation/ AutomationApp/ | tail -1
bash tools/warnings.sh core | tail -1
bash tools/warnings.sh win32ui --except; echo "exit $?"
bash tools/warnings.sh -h | head -1
```

Expected, in order: `total: 446` and `exit 1`; `total: 198`; `total: 141`; `total: 0`; `--except needs at least one path prefix` and `exit 2`; `Count the warnings a project raises under the strict analysis level, each once, optionally only those in`. A different number means the script differs from Step 2: compare it with the plan.

- [ ] **Step 4: Write the culture helper**

Create `tests/Darkraise.Win32UI.Tests/TestCulture.cs`:

```csharp
using System.Globalization;

namespace Darkraise.Win32UI.Tests;

/// <summary>Runs code with German as the current culture, whose decimal separator is a comma.</summary>
internal static class TestCulture
{
    public static void RunUnderGerman(Action action)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
```

- [ ] **Step 5: Document the tool**

In `CLAUDE.md`, in the Build Commands block, add this line directly below the `tools/test.sh` line:

```text
tools/warnings.sh core|win32ui [--except] [path prefixes]  # distinct warnings under the strict analysis level, per rule, optionally only under (or outside) folder prefixes
```

- [ ] **Step 6: Record the build and suite baselines**

From `FW`: `bash tools/build.sh | tail -3` (expected `errors: 0`; note the `warnings:` number). Then start `bash tools/test.sh --project all` as a background Bash task with a 3600000 ms timeout and wait for it with the Monitor tool (expected: `core: passed`, `win32ui: passed`, `imaging: passed`, `editor: passed`; note each suite's totals).

Then count the Win32UI warnings the editor's Release test build prints today:

```bash
cd C:/Repositories/Personal/darkraise-framework && timeout 900 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release --no-incremental --nologo -v q 2>&1 | grep -E ": warning " | grep -c "Darkraise[.]Win32UI[.]csproj[]]"; dotnet build-server shutdown
```

Expected: a number above 0 (the default analysis level raises fewer than 446); note it.

- [ ] **Step 7: Record the darkfoto baseline**

Save this script as `L/app-sequence.sh` with the Write tool:

```bash
#!/usr/bin/env bash
# The darkfoto App suite one namespace per process, free memory checked first.
cd C:/Repositories/Personal/darkfoto
EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
  free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
  if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
  echo "== $ns (free $free GB)"
  timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
done
```

Run `DFBUILD` (expected: prints nothing). Then run `timeout 7200 bash "$L/app-sequence.sh" > "$L/baseline-darkfoto.txt" 2>&1` as a background Bash task waited for with the Monitor tool, then `dotnet build-server shutdown` in `DF`.
Expected: one `== <namespace>` block per namespace. Known flakes: `Darkfoto.App.Tests.Desktop` when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load; rerun either alone with `timeout 1800 C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace <ns>` and keep the alone-run's lines.

- [ ] **Step 8: Capture the baseline pages**

From `FW`: `bash tools/capture.sh --mode dark,light --out "$L/captures-before" AlertDialog Dialog ContextMenu DataGrid TreeView TabControl Calendar Stack`
Expected: `captured 16 page(s):` and 16 PNG paths. Open two of them with the Read tool to confirm they show a page, not a blank frame.

- [ ] **Step 9: Write the baseline file, format and commit**

Write `L/baseline.md` with the sections of Contract C5: `## Warnings` (the three totals of Step 3), `## Build` (the `errors:`/`warnings:` line), `## Suites` (the four suites' total lines), `## Editor release warnings` (the count of Step 6), `## darkfoto` (the content of `L/baseline-darkfoto.txt` and both repositories' `git rev-parse --short HEAD`), `## Captures` (the 16 paths).

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Win32UI.Tests/TestCulture.cs
git add tests/Darkraise.Win32UI.Tests/TestCulture.cs CLAUDE.md
git add --chmod=+x tools/warnings.sh
git commit -m "chore(tools): add warnings.sh for both projects"
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: the commit shows `tools/core-warnings.sh` renamed to `tools/warnings.sh` (the `git mv` of Step 2 staged it); `orphans.ps1` lists no process this task started.

---

### Task 2: Automation and AutomationApp renames

**Files:**
- Modify: `src/Darkraise.Win32UI/AutomationApp/ResolutionKeys.cs`, `AutomationApp/IScript.cs`, `AutomationApp/Script/ScriptBase.cs`, `AutomationApp/Script/ScriptBase.InterfaceImpl.cs`, `Automation/Os/OsVersion.cs`, `Automation/Triggers/AutotextTrigger.cs` and every caller under `SCOPE` (43 files in the dry run)
- Rename: `AutomationApp/Collections/IImagesCollection.cs` to `IImageMap.cs`, `IResolutionBasedCollection.cs` to `IResolutionMap.cs`, `ResolutionBasedCollection.cs` to `ResolutionMap.cs`; `Automation/Screen/CaptureFlags.cs` to `CaptureOptions.cs`; `Automation/Windows/WindowFlags.cs` to `FindWindowOptions.cs`

**Interfaces:**
- Consumes: C1.
- Produces: the Task 2 rows of C3.

**Items:** 27

**Depends on:** Task 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 3 - risk 1 = 4

- [ ] **Step 1: Run the renames**

Run from `FW` as one Bash call:

```bash
cd C:/Repositories/Personal/darkraise-framework
A=src/Darkraise.Win32UI/Automation; AA=src/Darkraise.Win32UI/AutomationApp
SCOPE="src/Darkraise.Win32UI src/Darkraise.Win32UI.Generators src/Darkraise.Imaging.Editor samples tests"
sed -i -E 's/\b_(2560x1440|1920x1080|1600x900|1366x768|1280x720|1024x768|800x600)\b/R\1/' $AA/ResolutionKeys.cs
rg -l0 'MinWin1[01]_' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bMinWin(10|11)_([0-9A-Z]+)\b/MinWin\1V\2/g'
rg -l0 'IImagesCollection|ResolutionBasedCollection' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bIImagesCollection\b/IImageMap/g; s/\bIResolutionBasedCollection\b/IResolutionMap/g; s/\bResolutionBasedCollection\b/ResolutionMap/g'
git mv $AA/Collections/IImagesCollection.cs $AA/Collections/IImageMap.cs
git mv $AA/Collections/IResolutionBasedCollection.cs $AA/Collections/IResolutionMap.cs
git mv $AA/Collections/ResolutionBasedCollection.cs $AA/Collections/ResolutionMap.cs
rg -l0 '\b(CaptureFlags|AutotextFlags|FindWindowFlags)\b' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bCaptureFlags\b/CaptureOptions/g; s/\bAutotextFlags\b/AutotextOptions/g; s/\bFindWindowFlags\b/FindWindowOptions/g'
git mv $A/Screen/CaptureFlags.cs $A/Screen/CaptureOptions.cs
git mv $A/Windows/WindowFlags.cs $A/Windows/FindWindowOptions.cs
rg -l0 '\b(ActiveNew|VisibleNew|ClickEx|FileWatchEventArgs|WinEventArgs)\b' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bActiveNew\b/ActiveCreated/g; s/\bVisibleNew\b/VisibleCreated/g; s/\bClickEx\b/ClickWith/g; s/\bFileWatchEventArgs\b/FileWatchChange/g; s/\bWinEventArgs\b/WinEventInfo/g'
sed -i -E 's/(^|[^.[:alnum:]_])(Exit|Resume|Stop)\(/\1\2Script(/g' $AA/IScript.cs $AA/Script/ScriptBase.cs $AA/Script/ScriptBase.InterfaceImpl.cs
sed -i -E 's/^(\s*)Char,/\1Character,/' $A/Triggers/AutotextTrigger.cs
rg -l0 'AutotextPostfix\.Char\b' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bAutotextPostfix\.Char\b/AutotextPostfix.Character/g'
git status --short | wc -l
```

Expected: a file count near 43. The `IScript` line renames only bare calls and declarations (`void Stop()`, `Stop();`), never a call through another object (`_triggers.Stop()`, `_interruptionTokenSource.Resume()`).

- [ ] **Step 2: Check the IScript edit**

Run: `rg -n '_triggers\.Stop\(\)|_interruptionTokenSource\.Resume\(\)|void (ExitScript|ResumeScript|StopScript)\(' src/Darkraise.Win32UI/AutomationApp`
Expected: `_triggers.Stop()` and `_interruptionTokenSource.Resume()` are still present, and `ExitScript`, `ResumeScript`, `StopScript` are each declared in `IScript.cs` and `ScriptBase.InterfaceImpl.cs`.

- [ ] **Step 3: Build**

Run: `BUILD`
Expected: `errors: 0` (the dry run needed no further edit). For an error, the old name still stands somewhere `SCOPE` did not reach: write the new name from Contract C3 at that line.

- [ ] **Step 4: Check the rules are gone and the tests pass**

Run: `COUNT Automation/ AutomationApp/ | grep -cE "warning (CA1707|CA1716)"` — expected `0`.
Run: `COUNT Automation/ AutomationApp/ | grep -E "warning (CA1711|CA1720)"` — expected: exactly two lines, `TriggerEventArgs` (`CA1711`, Task 5) and `KeyCode.Decimal` (`CA1720`, Task 6).
Run: `bash tools/test.sh --project win32ui` — expected `win32ui: passed`.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src samples tests
git commit -m "refactor(automation): rename flagged names"
```

---

### Task 3: Controls renames

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ListSelectionMode.cs`, `CalendarSelectionMode.cs`, `TreeViewEnums.cs`, `DataGrid.Selection.cs`, `Controls/CodeHighlighting/TokenKind.cs`, `SyntaxTheme.cs`, `SyntaxThemes.cs`, `Controls/CodeDisplay.Completion.cs`, `Controls/Symbols/DocumentSymbol.cs`, `Theming/SyntaxTokens.cs`, `Theming/SyntaxColors.cs`, `Draml/DramlSetter.cs`, and every caller under `SCOPE` (about 85 files in the dry run)
- Rename: `src/Darkraise.Win32UI/Controls/MouseWheelEventArgs.cs` to `MouseWheelInput.cs`
- Modify: `samples/Darkraise.Win32UIDramlDemo/Pages/Selection.draml:31`, `Pages/DateTime.draml:29`, `samples/Darkraise.Win32UIDemo/Demos/CodeEditorDemos.cs:524`
- Modify (darkfoto): `src/Darkfoto.App/Shell/Dialogs/PreferencesDialog.View.cs:58`
- Test: `tests/Darkraise.Win32UI.Tests/Draml/DramlDemoPagesParseTests.cs` (existing, unchanged), `tests/Darkraise.Win32UI.Tests/CodeHighlighting/SyntaxTokensTests.cs`, `SyntaxThemesTests.cs`, `tests/Darkraise.Win32UI.Tests/ContrastFloorTests.cs` (callers)

**Interfaces:**
- Consumes: C1.
- Produces: the Task 3 rows of C3.

**Items:** 27

**Depends on:** Task 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 3 - risk 1 = 4

- [ ] **Step 1: Rename the selection modes in C#**

```bash
cd C:/Repositories/Personal/darkraise-framework
C=src/Darkraise.Win32UI/Controls
SCOPE="src/Darkraise.Win32UI src/Darkraise.Win32UI.Generators src/Darkraise.Imaging.Editor samples tests"
sed -i -E 's/^(\s*)Single,/\1One,/' $C/ListSelectionMode.cs $C/CalendarSelectionMode.cs $C/TreeViewEnums.cs $C/DataGrid.Selection.cs
rg -l0 '(ListSelectionMode|CalendarSelectionMode|TreeSelectionMode|DataGridSelectionMode)\.Single\b' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\b(ListSelectionMode|CalendarSelectionMode|TreeSelectionMode|DataGridSelectionMode)\.Single\b/\1.One/g'
```

- [ ] **Step 2: See the markup test fail**

The two DramlDemo pages still say `SelectionMode="Single"`, and markup is parsed at run time, so only a test can find them.
Run: `TEST DramlDemoPagesParseTests`
Expected: FAIL for the two rows of `Selection.draml` and `DateTime.draml`, each with an error that names the value `'Single'`; every other page passes.

- [ ] **Step 3: Fix the markup**

With the Edit tool, in `samples/Darkraise.Win32UIDramlDemo/Pages/Selection.draml` and `Pages/DateTime.draml`, change `SelectionMode="Single"` to `SelectionMode="One"` (one line each). Then check no other markup or markup string names the old value:

Run: `rg -n 'SelectionMode=\\?"Single' src samples tests docs/win32ui`
Expected: no output.

Run: `TEST DramlDemoPagesParseTests` — expected `win32ui: passed`.

- [ ] **Step 4: Rename the token, symbol and setter names and the wheel type**

```bash
cd C:/Repositories/Personal/darkraise-framework
S=src/Darkraise.Win32UI; C=$S/Controls
SCOPE="src/Darkraise.Win32UI src/Darkraise.Win32UI.Generators src/Darkraise.Imaging.Editor samples tests"
sed -i -E 's/^(\s*)String,/\1StringLiteral,/' $C/CodeHighlighting/TokenKind.cs
rg -l0 'TokenKind\.String\b' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bTokenKind\.String\b/TokenKind.StringLiteral/g'
sed -i -E 's/^(\s*)Object,/\1ObjectLiteral,/' $C/Symbols/DocumentSymbol.cs
rg -l0 'SymbolKind\.Object\b' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bSymbolKind\.Object\b/SymbolKind.ObjectLiteral/g'
sed -i -E 's/public Color String \{ get; init; \}/public Color StringLiteral { get; init; }/; s/TokenKind\.StringLiteral => String,/TokenKind.StringLiteral => StringLiteral,/; s/String = hues\.String,/StringLiteral = hues.StringLiteral,/' $C/CodeHighlighting/SyntaxTheme.cs
sed -i -E 's/^(\s*)Color String,/\1Color StringLiteral,/' $S/Theming/SyntaxTokens.cs
sed -i -E 's/^(\s*)String: new\(/\1StringLiteral: new(/' $S/Theming/SyntaxColors.cs $C/CodeHighlighting/SyntaxThemes.cs
sed -i -E 's/\("S", p\.String\)/("S", p.StringLiteral)/' $C/CodeDisplay.Completion.cs
sed -i -E 's/^(\s*)String = new Color\(/\1StringLiteral = new Color(/' samples/Darkraise.Win32UIDemo/Demos/CodeEditorDemos.cs
sed -i -E 's/\.String\b/.StringLiteral/g' tests/Darkraise.Win32UI.Tests/CodeHighlighting/SyntaxTokensTests.cs tests/Darkraise.Win32UI.Tests/CodeHighlighting/SyntaxThemesTests.cs
rg -l0 'DramlSetter\.(Int|Double|String)\(' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bDramlSetter\.Int\(/DramlSetter.WholeNumber(/g; s/\bDramlSetter\.Double\(/DramlSetter.Number(/g; s/\bDramlSetter\.String\(/DramlSetter.Text(/g'
sed -i -E 's/public static DramlSetter Int\(/public static DramlSetter WholeNumber(/; s/public static DramlSetter Double\(/public static DramlSetter Number(/; s/public static DramlSetter String\(/public static DramlSetter Text(/; s/= Int\(set\);/= WholeNumber(set);/; s/= Double\(set\);/= Number(set);/; s/= String\(set\);/= Text(set);/' $S/Draml/DramlSetter.cs
rg -l0 '\bMouseWheelEventArgs\b' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/\bMouseWheelEventArgs\b/MouseWheelInput/g'
git mv $C/MouseWheelEventArgs.cs $C/MouseWheelInput.cs
```

- [ ] **Step 5: Build and fix the two remaining callers**

Run: `BUILD`
Expected: errors only in `tests/Darkraise.Win32UI.Tests/ContrastFloorTests.cs` (two lines, `CS1061` naming `String` on `SyntaxTokens` and on `SyntaxTheme`). On each reported line change `.String` to `.StringLiteral`. Any other `CS1061`, `CS0117` or `CS1739` naming `String` on `SyntaxTheme` or `SyntaxTokens` gets the same edit at its line.
Run: `BUILD` again — expected `errors: 0`.

- [ ] **Step 6: Follow in darkfoto**

In `DF/src/Darkfoto.App/Shell/Dialogs/PreferencesDialog.View.cs`, change `SelectionMode = ListSelectionMode.Single,` to `SelectionMode = ListSelectionMode.One,`.
Run: `DFBUILD` — expected: prints nothing.

- [ ] **Step 7: Check the rules and run the suites**

Run: `COUNT Controls/ Draml/ Theming/ | grep -E "warning CA1720"`
Expected: exactly one line, `IconKind.Pointer` (Task 4).
Run: `SUITES` — expected `win32ui: passed` and `editor: passed`.

- [ ] **Step 8: Format and commit both repositories**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src samples tests
git commit -m "refactor(win32ui): rename flagged control names"
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.App/Shell/Dialogs/PreferencesDialog.View.cs
git add src/Darkfoto.App/Shell/Dialogs/PreferencesDialog.View.cs
git commit -m "refactor(app): use ListSelectionMode.One"
```

---

### Task 4: Icon aliases

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/IconKind.cs`, `src/Darkraise.Win32UI/Controls/IconData.cs`

**Interfaces:**
- Consumes: C1.
- Produces: the Task 4 row of C3. Dropped members and what replaces them: `ArrowDownAz` → `ArrowDownAZ`, `ArrowDownZa` → `ArrowDownZA`, `ArrowUpAz` → `ArrowUpAZ`, `ArrowUpZa` → `ArrowUpZA`, `Axis3D` → `Axis3d`, `FileAxis3D` → `FileAxis3d`, `Grid2X2` → `Grid2x2`, `Grid2X2Check` → `Grid2x2Check`, `Grid2X2Plus` → `Grid2x2Plus`, `Grid2X2X` → `Grid2x2X`, `Grid3X3` → `Grid3x3`, `Move3D` → `Move3d`, `Rotate3D` → `Rotate3d`, `Scale3D` → `Scale3d`.

**Items:** 27

**Depends on:** Task 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 1 = 3

The 14 dropped members are deprecated Lucide aliases; each draws the same icon as the member that stays. Only `IconData.cs` names them inside the framework and darkfoto. `Darkraise.WpfEx` has its own `IconKind` and is not touched.

- [ ] **Step 1: Drop the aliases and rename Pointer**

```bash
cd C:/Repositories/Personal/darkraise-framework
C=src/Darkraise.Win32UI/Controls
perl -0pi -e 'for my $n (qw(ArrowDownAz ArrowDownZa ArrowUpAz ArrowUpZa Axis3D FileAxis3D Grid2X2 Grid2X2Check Grid2X2Plus Grid2X2X Grid3X3 Move3D Rotate3D Scale3D)) { s/    \/\/\/ <summary>[^\n]*<\/summary>\r?\n    $n,\r?\n\r?\n// or print STDERR "enum miss $n\n"; }' $C/IconKind.cs
perl -0pi -e 'for my $n (qw(ArrowDownAz ArrowDownZa ArrowUpAz ArrowUpZa Axis3D FileAxis3D Grid2X2 Grid2X2Check Grid2X2Plus Grid2X2X Grid3X3 Move3D Rotate3D Scale3D)) { s/            IconKind\.$n =>.*?(?=            (?:IconKind\.|_ =>))//s or print STDERR "arm miss $n\n"; }' $C/IconData.cs
sed -i -E 's/^(\s*)Pointer,/\1PointerHand,/' $C/IconKind.cs
sed -i -E 's/\bIconKind\.Pointer\b/IconKind.PointerHand/' $C/IconData.cs
git diff --stat -- $C/IconKind.cs $C/IconData.cs | tail -1
```

Expected: no `enum miss` or `arm miss` line, and `2 files changed, 2 insertions(+), 70 deletions(-)`.

- [ ] **Step 2: Build and check**

Run: `BUILD` — expected `errors: 0`.
Run: `COUNT Controls/IconKind.cs Controls/IconData.cs | tail -1` — expected `total: 0` (the 14 `CA1708` and the `CA1720` are gone).
Run: `bash tools/test.sh --project win32ui` — expected `win32ui: passed` (the icon gallery and icon tests enumerate the enum).

- [ ] **Step 3: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Win32UI/Controls/IconKind.cs src/Darkraise.Win32UI/Controls/IconData.cs
git add src/Darkraise.Win32UI/Controls/IconKind.cs src/Darkraise.Win32UI/Controls/IconData.cs
git commit -m "refactor(win32ui): drop icon alias members"
```

---

### Task 5: Event argument bases, visible fields and override parameter names

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/PaintEventArgs.cs`, `Controls/TreeDragEventArgs.cs`, `Controls/TreeNodeRenameEventArgs.cs`, `Controls/WindowClosingEventArgs.cs`, `Controls/Tabs/TabClosingEventArgs.cs`, `Automation/Triggers/TriggerOptions.cs`
- Modify: `src/Darkraise.Win32UI/AutomationApp/ApplicationScriptBase.cs`, `AutomationApp/AutomationApplicationBase.cs`, `AutomationApp/Script/ScriptBase.cs`, `Controls/CodeHighlighting/LexerCursor.cs`, `Controls/CodeHighlighting/TokenizerState.cs`
- Modify: `src/Darkraise.Win32UI/Controls/AppBar.cs`, `ColorPickerParts.cs`, `DockPane.cs`, `Image.cs`, `ImageView.cs`, `InputGroup.cs`, `NotificationCard.cs`, `NumberInput.cs`, `StatusBarItem.cs`, `SystemCaptionButton.cs`, `Textarea.cs`, `Window.cs`, `WindowTitleBar.cs`

**Interfaces:**
- Consumes: C1.
- Produces: no new name; `CA1051` and `CA1725` reach zero, and `CA1711` is left only on `Stack` (Task 7).

**Items:** 27

**Depends on:** Task 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Give the six event-argument classes their base**

Each class keeps its name and members and gains `: EventArgs` (`System.EventArgs`; implicit usings cover it). Edit the declarations to read:

```csharp
public class PaintEventArgs(IDrawingContext context, Rectangle clipBounds) : EventArgs
```
```csharp
public sealed class TreeDragEventArgs(IReadOnlyList<TreeNode> dragged, TreeNode target, TreeDropPosition position) : EventArgs
```
```csharp
public sealed class TreeNodeRenameEventArgs(TreeNode node, string newText) : EventArgs
```
```csharp
public class WindowClosingEventArgs : EventArgs
```
```csharp
public sealed class TabClosingEventArgs : EventArgs
```
```csharp
public sealed class TriggerEventArgs : EventArgs
```

`DialogClosingEventArgs` derives from `WindowClosingEventArgs` and needs no edit.

- [ ] **Step 2: Turn the seven visible fields into properties**

Same names, same types, same initial values:

`AutomationApp/ApplicationScriptBase.cs`:
```diff
-    protected bool Initialized;
+    protected bool Initialized { get; set; }
```
`AutomationApp/AutomationApplicationBase.cs`:
```diff
-    protected OcrEngine DefaultEngine = OcrEngine.Default;
+    protected OcrEngine DefaultEngine { get; set; } = OcrEngine.Default;
```
`AutomationApp/Script/ScriptBase.cs`:
```diff
-    protected ScriptOptions Options = new();
+    protected ScriptOptions Options { get; set; } = new();
```
```diff
-    protected bool IsFirstRun = true;
+    protected bool IsFirstRun { get; set; } = true;
```
`Controls/CodeHighlighting/LexerCursor.cs`:
```diff
-    public int Pos = 0;
+    public int Pos { get; set; }
```
`Controls/CodeHighlighting/TokenizerState.cs`:
```diff
-    public int Context;
+    public int Context { get; set; }
```
```diff
-    public int Data;
+    public int Data { get; set; }
```

- [ ] **Step 3: Rename the override parameters**

`CA1725` wants an override's parameter named as its base declares it. In each method below, rename the parameter and every use of it inside that method's body, and nothing else. If the body already declares a local with the new name, rename that local to `inner` first.

`area` becomes `contentArea` in: `AppBar.OnPaintContent`, `ColorSwatchButton.OnPaintContent` (`ColorPickerParts.cs`), `DockPane.OnPaintForeground`, `Image.OnPaintContent`, `ImageView.OnPaintContent`, `InputGroup.OnPaintContent`, `NotificationCard.OnPaintContent`, `NumberInputStepper.OnPaintContent` (`NumberInput.cs`), `StatusBarItem.OnPaintContent`, `SystemCaptionButton.OnPaintContent`, `Textarea.OnPaintContent`, `Window.OnPaintForeground`, `WindowTitleBar.OnPaintContent`.

`mx` becomes `x` and `my` becomes `y` in `NumberInputStepper.OnMouseMove`, `OnMouseDown` and `OnMouseUp` (`NumberInput.cs`).

- [ ] **Step 4: Build and check**

Run: `BUILD` — expected `errors: 0`. An error at a `ref` or `out` use of one of the seven new properties: copy the property to a local, pass the local, and assign it back.
Run: `COUNT | grep -cE "warning (CA1051|CA1725)"` — expected `0`.
Run: `COUNT | grep "warning CA1711"` — expected: exactly one line, the class `Stack` in `Controls/LayoutPrimitives/Stack.cs` (a later task renames it; leave it).
Run: `SUITES` — expected `win32ui: passed` and `editor: passed`.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src
git commit -m "refactor(win32ui): fix event args and fields"
```

---

### Task 6: The Decimal key name

**Files:**
- Modify: `src/Darkraise.Win32UI/Automation/Input/KeyCode.cs:95`
- Modify: `src/Darkraise.Win32UI/Automation/Input/Keyboard.cs` (`BuildKeyNameMap`)
- Test: `tests/Darkraise.Win32UI.Tests/Automation/Input/KeyExpressionTests.cs`

**Interfaces:**
- Consumes: C1.
- Produces: the Task 6 row of C3.

**Items:** 27

**Depends on:** Task 5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Key names come from users' scripts. Today `"Decimal"` parses because `Keyboard.ParseKeyName` falls through to `Enum.TryParse<KeyCode>`; after the rename it must keep parsing.

- [ ] **Step 1: Rename the member**

In `Automation/Input/KeyCode.cs`:

```diff
-    Decimal = 0x6E,
+    NumPadDecimal = 0x6E,
```

- [ ] **Step 2: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/Automation/Input/KeyExpressionTests.cs`, add one row to the `ParseCombo_ReadsModifiersAndKey` theory, below the `[InlineData("+", ModifierKeys.None, KeyCode.OemPlus)]` row:

```csharp
    [InlineData("Decimal", ModifierKeys.None, KeyCode.NumPadDecimal)]
```

- [ ] **Step 3: Run it to verify it fails**

Run: `TEST KeyExpressionTests`
Expected: FAIL for the new row with `System.ArgumentException : Unknown key name: 'Decimal'`.

- [ ] **Step 4: Add the name to the map**

In `Automation/Input/Keyboard.cs`, in `BuildKeyNameMap`, directly below `["pause"] = KeyCode.Pause,`:

```csharp
            ["decimal"] = KeyCode.NumPadDecimal,
```

- [ ] **Step 5: Run the test and the count**

Run: `TEST KeyExpressionTests` — expected `win32ui: passed`.
Run: `COUNT Automation/Input/ | grep -c "CA1720"` — expected `0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Win32UI/Automation/Input/KeyCode.cs src/Darkraise.Win32UI/Automation/Input/Keyboard.cs tests/Darkraise.Win32UI.Tests/Automation/Input/KeyExpressionTests.cs
git add src/Darkraise.Win32UI/Automation/Input tests/Darkraise.Win32UI.Tests/Automation/Input/KeyExpressionTests.cs
git commit -m "refactor(automation): rename KeyCode.Decimal"
```

---

### Task 7: Stack becomes StackPanel

**Files:**
- Rename: `src/Darkraise.Win32UI/Controls/LayoutPrimitives/Stack.cs` to `StackPanel.cs`
- Modify: `src/Darkraise.Win32UI.Generators/DramlEmitSchema.cs:48`, `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`, `src/Darkraise.Win32UI/Builder/LayoutPrimitiveBuilders.cs`, and every C# file under `SCOPE` that names the type (about 60 files in the dry run, the Imaging editor's among them)

**Interfaces:**
- Consumes: C1.
- Produces: the Task 7 row of C3.

**Items:** 27

**Depends on:** Task 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 3 - risk 1 = 4

Only the class is renamed. These keep the name `Stack`: the builder method `View.Stack(...)`, the markup element `<Stack>` (in `.draml` files and in markup strings inside tests), the enum member `StackBehavior.Stack`, the `Stack` property of `Toast`, and `System.Collections.Generic.Stack<T>`.

- [ ] **Step 1: Run the rename**

```bash
cd C:/Repositories/Personal/darkraise-framework
LPD=src/Darkraise.Win32UI/Controls/LayoutPrimitives
SCOPE="src/Darkraise.Win32UI src/Darkraise.Win32UI.Generators src/Darkraise.Imaging.Editor samples tests"
sed -i -E 's/^public class Stack : Panel/public class StackPanel : Panel/; s/^(\s*)public Stack\(\)/\1public StackPanel()/' $LPD/Stack.cs
git mv $LPD/Stack.cs $LPD/StackPanel.cs
sed -i -E 's/\{LP\}\.Stack"/{LP}.StackPanel"/' src/Darkraise.Win32UI.Generators/DramlEmitSchema.cs
rg -l0 '\bStack\b' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E 's/^using Stack = (.*LayoutPrimitives)\.Stack;/using StackPanel = \1.StackPanel;/; s/\b(LPC|LP|LayoutPrimitives)\.Stack\b/\1.StackPanel/g; s/\bnew Stack([^<[:alnum:]_]|$)/new StackPanel\1/g; s/: Stack\b([^<[:alnum:]_]|$)/: StackPanel\1/g; s/\(Stack\)/(StackPanel)/g; s/([[:alnum:]_])<Stack>\(/\1<StackPanel>(/g; s/<Stack, /<StackPanel, /g; s/\b(is|as) Stack\b([^<[:alnum:]_]|$)/\1 StackPanel\2/g; s/\b(private|public|internal|protected|static|readonly) Stack ([[:alpha:]_])/\1 StackPanel \2/g; s/([(,] ?)Stack ([[:alpha:]_][[:alnum:]_]*[,)])/\1StackPanel \2/g; s/cref="Stack"/cref="StackPanel"/g; s/cref="Stack\./cref="StackPanel./g; s/typeof\(Stack\)/typeof(StackPanel)/g'
git status --short | wc -l
```

Expected: a file count near 60.

- [ ] **Step 2: Build**

Run: `BUILD`
Expected: `errors: 0`. An error that names `Stack` (`CS0305 Using the generic type 'Stack<T>' requires 1 type arguments`, `CS0246`) marks a type position the command missed: on that line write `StackPanel` where the class is meant.

- [ ] **Step 3: Check what must keep its name**

Run: `rg -n 'RegisterElement\("Stack"|\["Stack"\] = new' src/Darkraise.Win32UI/Draml/DramlRegistry.cs src/Darkraise.Win32UI.Generators/DramlEmitSchema.cs`
Expected: both lines still carry the element name `"Stack"`, now mapped to `new StackPanel()` and `{LP}.StackPanel`.
Run: `rg -n 'StackBuilder Stack\(' src/Darkraise.Win32UI/Builder` — expected: the `View.Stack` builder methods are still there.

- [ ] **Step 4: Check the rule and run the suites**

Run: `COUNT Controls/LayoutPrimitives/ | grep -c "CA1711"` — expected `0`.
Run: `SUITES` — expected `win32ui: passed` and `editor: passed` (the generator and markup tests prove `<Stack>` still builds).
Run: `DFBUILD` — expected: prints nothing.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src samples tests
git commit -m "refactor(win32ui): rename Stack to StackPanel"
```

---

### Task 8: Hidden members

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/AlertDialog.cs:136-159`
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs:21`, `Controls/ResizableHandle.cs:30`
- Modify: `src/Darkraise.Win32UI/Controls/Toast.cs`, `Controls/ToastStack.cs`
- Modify: `src/Darkraise.Win32UI/Controls/CodeDisplay.Selection.cs`, `CodeDisplay.Input.cs`, `CodeDisplay.FindBar.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs:763-946`, `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs:65-73`, `tests/Darkraise.Win32UI.Tests/OverflowTests.cs`, `tests/Darkraise.Win32UI.Tests/StateTempoTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/AlertDialogTests.cs`

**Interfaces:**
- Consumes: C1.
- Produces: the Task 8 row of C3; `AlertDialog.ConfirmText` and `CancelText` are `[NotNull] override string?`.

**Items:** 27

**Depends on:** Task 7

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

`ModalDialog.ConfirmText` and `CancelText` are `virtual string?`; `AlertDialog` declares its own non-virtual `string` ones, which hide them. `ModalDialog` reads its two properties only when it builds a preset footer, which an `AlertDialog` never has (it builds its own footer), so today a text set through a `ModalDialog` reference lands in the base property and never reaches the buttons.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/AlertDialogTests.cs`, add directly above `public void Defaults_DismissibleFalse_NoCloseButton_CardWidth360()` (above its `[Fact]`):

```csharp
    [Fact]
    public void ConfirmAndCancelText_SetThroughAModalDialogReference_ReachTheButtons()
    {
        var dialog = new AlertDialog { Message = "m" };
        ModalDialog modal = dialog;

        modal.ConfirmText = "Delete file";
        modal.CancelText = "Keep";

        var (cancel, confirm) = Footer(dialog);
        Assert.Equal("Delete file", confirm.Text);
        Assert.Equal("Keep", cancel.Text);
        Assert.Equal("Delete file", dialog.ConfirmText);
    }

```

- [ ] **Step 2: Run it to verify it fails**

Run: `TEST ConfirmAndCancelText_SetThroughAModalDialogReference`
Expected: FAIL, `Assert.Equal() Failure: Strings differ`, `Expected: "Delete file"`, `Actual: ""`.

- [ ] **Step 3: Override the two properties**

In `Controls/AlertDialog.cs`, add `using System.Diagnostics.CodeAnalysis;` above `using Darkraise.Dialogs;`, and replace the two properties (their doc comments stay as they are) with:

```csharp
    [NotNull]
    public override string? ConfirmText
    {
        get => _confirmText;
        set
        {
            var text = value ?? "";
            if (_confirmText == text)
                return;
            _confirmText = text;
            _confirmButton.Text = text;
        }
    }
```

```csharp
    [NotNull]
    public override string? CancelText
    {
        get => _cancelText;
        set
        {
            var text = value ?? "Cancel";
            if (_cancelText == text)
                return;
            _cancelText = text;
            _cancelButton.Text = text;
        }
    }
```

`[NotNull]` keeps a read through an `AlertDialog` reference non-null; a null assigned through the base type becomes the default text.

- [ ] **Step 4: Run the test**

Run: `TEST AlertDialogTests` — expected `win32ui: passed`.

- [ ] **Step 5: Remove the duplicate constants**

Delete the line `private const int VkReturn = 0x0D;` from `Controls/TextBox.cs` and from `Controls/ResizableHandle.cs`. Both classes inherit `protected const int VkReturn = 0x0D;` from `Control`, with the same value.

- [ ] **Step 6: Rename the three non-public members that hide another**

```bash
cd C:/Repositories/Personal/darkraise-framework
C=src/Darkraise.Win32UI/Controls
sed -i -E 's/\bMargin\b/EdgeInset/g' $C/Toast.cs
sed -i -E 's/\bToast\.Margin\b/Toast.EdgeInset/g' $C/ToastStack.cs
sed -i -E 's/(^|[^.[:alnum:]_])CaptureMouse\(\)/\1BeginMouseCapture()/g; s/(^|[^.[:alnum:]_])ReleaseMouseCapture\(\)/\1EndMouseCapture()/g' $C/CodeDisplay.Selection.cs $C/CodeDisplay.Input.cs $C/CodeDisplay.FindBar.cs
sed -i -E 's/internal TransitionEngine\? Transition \{ get; private set; \}/internal TransitionEngine? BoxTransition { get; private set; }/; s/(^|[^.[:alnum:]_])Transition( is \{| \?\?= |\.Start\(|\.Current| = null;)/\1BoxTransition\2/g' $C/Control.cs
sed -i -E 's/\bcontrol\.Transition\b/control.BoxTransition/g' src/Darkraise.Win32UI/Graphics/FrameScheduler.cs
sed -i -E 's/\b(panel|probe)\.Transition\b/\1.BoxTransition/g' tests/Darkraise.Win32UI.Tests/OverflowTests.cs tests/Darkraise.Win32UI.Tests/StateTempoTests.cs
rg -n '\bMargin\b|EdgeInset' $C/Toast.cs | head
```

Expected: `Toast.cs` shows four `EdgeInset` lines (the constant and three uses) and no `Margin`. `CodeDisplay`'s two private helpers are renamed, not redirected to `Control`'s public ones: their bodies differ (they also capture on a native handle).

- [ ] **Step 7: Build and fix the remaining BoxTransition readers**

Run: `BUILD`
Expected: `errors: 0`, or `CS1061`/`CS0117` errors naming `Transition` on a control that is not a `Carousel`: at each such line write `BoxTransition`. `Carousel.Transition` (the public slide style) keeps its name.

- [ ] **Step 8: Check the rules and run the suites**

Run: `COUNT | grep -cE "warning (CS0108|CS0114)"` — expected `0`.
Run: `SUITES` — expected `win32ui: passed` and `editor: passed`.

- [ ] **Step 9: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src tests
git commit -m "fix(win32ui): stop hiding inherited members"
```

---

### Task 9: Static theme tokens

**Files:**
- Modify: `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:128-279`, `src/Darkraise.Win32UI/Controls/Control.cs:1619`
- Modify: every C# file under `SCOPE` that reads one of the 20 members (about 107 files in the dry run)
- Modify: `src/Darkraise.Win32UI/Controls/ButtonGroup.cs`, `NumberInput.cs`, `RadioButton.cs`, `RadioGroup.cs`, `SystemCaptionButton.cs` (a `using`), `Controls/ComboBox.cs`, `Controls/MultiSelect.cs` (two lines each)
- Modify: `src/Darkraise.Imaging.Editor/Panels/CurveEditorControl.cs` (three helpers)
- Modify (darkfoto): `tests/Darkfoto.GuiVerify/LayoutRules.cs:91`, and each file `DFBUILD` reports

**Interfaces:**
- Consumes: C1.
- Produces: the Task 9 row of C3: `ThemeTokens.SelectionFillFor`, `SubtleForegroundFor`, `DisabledOpacity`, `ReadOnlyOpacity`, `FocusHaloAlpha`, `FocusHaloWidth`, `FormLabelGap`, `ScrimOwnerDim`, `ScrimModalBackdrop`, `ScrimMediaHover`, `ScrimMediaRest`, `MotionMicroMs`, `MotionStateMs`, `MotionOpenMs`, `MotionExpressiveMs`, `MotionLargeMs`, `HoverOutMs`, `MotionExitFactor`, `RadiusPill`, `FontFamilyMono` and `Control.Tokens` are `static`.

**Items:** 27

**Depends on:** Task 8

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 0 - spec 0 - coupling 3 - risk 2 = 5

The 20 members read no instance state (fixed constants, or values derived from `MotionSettings` and `ThemeManager.Theme`), so C# requires them to be read through the type once they are static: `Tokens.DisabledOpacity` becomes `ThemeTokens.DisabledOpacity`.

- [ ] **Step 1: Run the change**

```bash
cd C:/Repositories/Personal/darkraise-framework
SCOPE="src/Darkraise.Win32UI src/Darkraise.Win32UI.Generators src/Darkraise.Imaging.Editor samples tests"
M='SelectionFillFor|SubtleForegroundFor|DisabledOpacity|ReadOnlyOpacity|FocusHaloAlpha|FocusHaloWidth|FormLabelGap|ScrimOwnerDim|ScrimModalBackdrop|ScrimMediaHover|ScrimMediaRest|MotionMicroMs|MotionStateMs|MotionOpenMs|MotionExpressiveMs|MotionLargeMs|HoverOutMs|MotionExitFactor|RadiusPill|FontFamilyMono'
sed -i -E "s/^(\s*)public (Color|float|int|string) ($M)\b/\1public static \2 \3/" src/Darkraise.Win32UI/Theming/ThemeTokens.cs
git diff --stat -- src/Darkraise.Win32UI/Theming/ThemeTokens.cs | tail -1
sed -i -E 's/^(\s*)protected ThemeTokens Tokens => ThemeManager\.Current;/\1protected static ThemeTokens Tokens => ThemeManager.Current;/' src/Darkraise.Win32UI/Controls/Control.cs
rg -l0 "\.($M)\b" -g '*.cs' $SCOPE | xargs -0 -r sed -i -E "s/\b(ThemeManager\.Current|[[:alpha:]_][[:alnum:]_]*\.Tokens|Tokens|tokens|t|tk)\.($M)\b/ThemeTokens.\2/g"
git status --short | wc -l
```

Expected: `1 file changed, 20 insertions(+), 20 deletions(-)` for `ThemeTokens.cs`, and a file count near 107.

- [ ] **Step 2: Build and apply the compile-fix rules**

Run: `BUILD`. The dry run reported these, each fixed by a Global Constraints rule:
- `CS0103: The name 'ThemeTokens' does not exist` in `ButtonGroup.cs`, `NumberInput.cs`, `RadioButton.cs`, `RadioGroup.cs`, `SystemCaptionButton.cs`: add `using Darkraise.Win32UI.Theming;`.
- `CS0176: Member 'Control.Tokens' cannot be accessed with an instance reference` at two lines each of `ComboBox.cs` and `MultiSelect.cs` (`_owner.Tokens.ControlHeight` and `var tokens = _owner.Tokens;`): replace `_owner.Tokens` with `ThemeManager.Current`.
- `CA1822` as an error in `src/Darkraise.Imaging.Editor/Panels/CurveEditorControl.cs` for `PaintGrid`, `PaintIdentityDiagonal` and `PaintSpline`: make each `private static void`.

Repeat `BUILD` and the rules until it prints `errors: 0`. Any other `CS0176` naming one of the 20 members: replace the receiver with `ThemeTokens`.

- [ ] **Step 3: Follow in darkfoto**

In `DF/tests/Darkfoto.GuiVerify/LayoutRules.cs`, change `t.FormLabelGap` to `ThemeTokens.FormLabelGap` (add `using Darkraise.Win32UI.Theming;` if the build asks for it).
Run: `DFBUILD`. darkfoto builds strict, so a control helper of its own that only read `Tokens` now fails with `CA1822`: apply the compile-fix rules, and repeat until `DFBUILD` prints nothing.

- [ ] **Step 4: Check the rule and run the suites**

Run: `COUNT Theming/ThemeTokens.cs | grep -c "CA1822"` — expected `0`.
Run: `SUITES` — expected `win32ui: passed` and `editor: passed`.

- [ ] **Step 5: Format and commit both repositories**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src samples tests
git commit -m "refactor(win32ui): make fixed tokens static"
cd C:/Repositories/Personal/darkfoto
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src tests
git commit -m "refactor(app): read static theme tokens"
```

---

### Task 10: Static ThemeRenderer

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/ThemeRenderer.cs`, `src/Darkraise.Win32UI/Controls/Control.cs:1620`, `Controls/MenuRendering.cs:28`
- Modify: `src/Darkraise.Win32UI/Controls/TreeView.cs`, `Controls/Tabs/Rendering/TabStripRenderContext.cs`, `Controls/Tabs/Rendering/TabMeasureContext.cs`, `Controls/DataGridHeaderPaintContext.cs`, `Controls/DataGridCellPaintContext.cs` (the `Renderer` property), `Controls/Tabs/Rendering/TabGlyphLayout.cs` (the `renderer` parameter), `Controls/DataGridColumn.cs` (a `using`), `Controls/Slider.cs`, `Controls/CascadeSelect.cs` (crefs)
- Modify: every C# file under `SCOPE` that calls the renderer (about 80 files in the dry run), `tests/Darkraise.Win32UI.Tests/StatTests.cs`
- Modify: `docs/win32ui/extending-controls.md:113,219,225`
- Modify (darkfoto): `tests/Darkfoto.GuiVerify/LayoutRules.cs:73-89`, and each file `DFBUILD` reports

**Interfaces:**
- Consumes: C1; Task 9's static `Tokens`.
- Produces: the Task 10 row of C3: `ThemeRenderer.DrawSurface`, `DrawText`, `MeasureText` (three overloads), `HitTestPoint`, `DrawDivider` and `SnapToPixelCentre` are static members of a static class.

**Items:** 27

**Depends on:** Task 9

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 0 - spec 0 - coupling 3 - risk 2 = 5

`ThemeRenderer` holds no instance state. A static class cannot be the type of a property or a parameter, so everything that handed an instance out goes: `ThemeRenderer.Instance`, `Control.Renderer`, the `Renderer` property of the five paint contexts, and `TabGlyphLayout`'s `renderer` parameter. Every call becomes `ThemeRenderer.<Method>(...)`.

- [ ] **Step 1: Run the change**

```bash
cd C:/Repositories/Personal/darkraise-framework
S=src/Darkraise.Win32UI
SCOPE="src/Darkraise.Win32UI src/Darkraise.Win32UI.Generators src/Darkraise.Imaging.Editor samples tests"
RM='DrawSurface|DrawText|MeasureText|HitTestPoint|DrawDivider|SnapToPixelCentre'
perl -0pi -e 's/public sealed class ThemeRenderer/public static class ThemeRenderer/; s/    public static ThemeRenderer Instance \{ get; \} = new\(\);\r?\n\r?\n//; s/private ThemeTokens Tokens =>/private static ThemeTokens Tokens =>/; s/^    public (void|int|\(float Width, float Height\)) /    public static $1 /mg' $S/Graphics/ThemeRenderer.cs
perl -0pi -e 's/    protected ThemeRenderer Renderer => ThemeRenderer\.Instance;\r?\n//' $S/Controls/Control.cs
perl -0pi -e 's/    private static ThemeRenderer Renderer => ThemeRenderer\.Instance;\r?\n(\r?\n)?//' $S/Controls/MenuRendering.cs
for f in $S/Controls/TreeView.cs $S/Controls/Tabs/Rendering/TabStripRenderContext.cs $S/Controls/Tabs/Rendering/TabMeasureContext.cs $S/Controls/DataGridHeaderPaintContext.cs $S/Controls/DataGridCellPaintContext.cs; do
  perl -0pi -e 's/(    \/\/\/[^\n]*\n)*    public ThemeRenderer Renderer \{ get; init; \}\r?\n(\r?\n)?//' "$f"
done
rg -l0 'Renderer = (Renderer|ThemeRenderer\.Instance),|renderer: [[:alnum:]_]+\.Renderer,|ThemeRenderer\.Instance,' -g '*.cs' $SCOPE | xargs -0 -r perl -0pi -e 's/[ \t]*Renderer = (Renderer|ThemeRenderer\.Instance),\r?\n//g; s/[ \t]*renderer: \w+\.Renderer,\r?\n//g; s/[ \t]*(renderer: )?ThemeRenderer\.Instance,\r?\n//g'
rg -l0 'Renderer' -g '*.cs' $SCOPE | xargs -0 -r sed -i -E "s/\bThemeRenderer\.Instance\.($RM)\(/ThemeRenderer.\1(/g; s/\b[[:alpha:]_][[:alnum:]_]*\.Renderer\.($RM)\(/ThemeRenderer.\1(/g; s/(^|[^.[:alnum:]_])Renderer\.($RM)\(/\1ThemeRenderer.\2(/g"
rg -l0 -U '(ThemeRenderer|[^.\w]Renderer)\s*\r?\n\s*\.' -g '*.cs' $SCOPE | xargs -0 -r perl -0pi -e 's/ThemeRenderer\s*\r?\n\s*\.Instance\./ThemeRenderer./g; s/(^|[^.\w])Renderer(\s*\r?\n\s*\.(?:DrawSurface|DrawText|MeasureText|HitTestPoint|DrawDivider|SnapToPixelCentre)\()/$1ThemeRenderer$2/mg'
perl -0pi -e 's/[ \t]*ThemeRenderer renderer,\r?\n//; s/\brenderer\.(DrawText|MeasureText)\(/ThemeRenderer.$1(/g' $S/Controls/Tabs/Rendering/TabGlyphLayout.cs
perl -0pi -e 's/[ \t]*var renderer = ThemeRenderer\.Instance;\r?\n//; s/\brenderer\.MeasureText\(/ThemeRenderer.MeasureText(/g' tests/Darkraise.Win32UI.Tests/StatTests.cs
sed -i -E 's/cref="MeasureText\(string,float\?,int,float,bool\)"/cref="Graphics.ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/g' $S/Controls/Slider.cs $S/Controls/CascadeSelect.cs
git status --short | wc -l
```

Expected: a file count near 80.

- [ ] **Step 2: Check nothing still names the removed members**

Run: `rg -n 'ThemeRenderer\.Instance|ThemeRenderer renderer\b|ThemeRenderer Renderer\b' $SCOPE -g '*.cs'` (with `SCOPE` defined as in Step 1)
Expected: no output. For a line it prints: a call writes `ThemeRenderer.<Method>(`, and an argument or initializer that passed the instance on is deleted.

- [ ] **Step 3: Build and apply the compile-fix rules**

Run: `BUILD`. The dry run reported one error: `CS0103: The name 'ThemeRenderer' does not exist` in `Controls/DataGridColumn.cs` (add `using Darkraise.Win32UI.Graphics;`). Apply the Global Constraints rules to anything else and repeat until `errors: 0`.

- [ ] **Step 4: Update the guide**

In `docs/win32ui/extending-controls.md`, the three lines that show `Renderer.MeasureText` and `Renderer.DrawText` (near lines 113, 219 and 225) read `ThemeRenderer.MeasureText` and `ThemeRenderer.DrawText`. Files under `docs/win32ui/reviews/` are history and stay as they are.

- [ ] **Step 5: Follow in darkfoto**

In `DF/tests/Darkfoto.GuiVerify/LayoutRules.cs`, the two calls written over two lines as `ThemeRenderer` / `.Instance.MeasureText(...)` become `ThemeRenderer.MeasureText(...)`.
Run: `DFBUILD`; apply the compile-fix rules (a darkfoto control helper that only used `Renderer` now needs `static`) and repeat until it prints nothing.

- [ ] **Step 6: Check the rules and run the suites**

Run: `COUNT Graphics/ThemeRenderer.cs Controls/Slider.cs Controls/CascadeSelect.cs | grep -cE "warning (CA1822|CS1574)"` — expected `0`. If a `CS1574` for `MeasureText` remains, write the cref fully qualified: `cref="Darkraise.Win32UI.Graphics.ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"`.
Run: `SUITES` — expected `win32ui: passed` and `editor: passed`.

- [ ] **Step 7: Format and commit both repositories**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src samples tests docs/win32ui/extending-controls.md
git commit -m "refactor(win32ui): make ThemeRenderer static"
cd C:/Repositories/Personal/darkfoto
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src tests
git commit -m "refactor(app): call the static ThemeRenderer"
```

---

### Task 11: Remaining static members

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Animate.cs`, `BusySpinner.cs`, `Control.cs`, `ListBox.cs`, `TreeView.cs`, `TextBox.cs`, `Textarea.cs`, `Window.cs`, `Controls/NodeGraph/NodeGraph.Perimeter.cs`, `NodeGraph.PerimeterHover.cs`, `Controls/Tabs/Input/TabOverflowController.cs`, `src/Darkraise.Win32UI/Core/InputRouter.cs`, `src/Darkraise.Win32UI/Graphics/Direct2D/D2DRenderTargetManager.cs` (declarations)
- Modify: their callers, among them `Controls/AdornedInput.cs`, `Button.cs`, `CheckBox.cs`, `ComboBox.cs`, `InputOTP.cs`, `MenuPopup.cs`, `MultiSelect.cs`, `NotificationBanner.cs`, `Popover.cs`, `TagsInput.cs`, `Controls/NodeGraph/GraphNodeHost.cs`, `Controls/Tabs/TabControl.cs`, `Dialogs/FileBrowserView.cs`, `src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs`, `tests/Darkraise.Win32UI.Tests/AdornedInputTests.cs`, `GraphConnectModeResolutionTests.cs`, `TabOverflowControllerTests.cs`, `TextareaTests.cs`
- Modify (darkfoto): each file `DFBUILD` reports

**Interfaces:**
- Consumes: C1; Tasks 9 and 10.
- Produces: C5 `L/static-members.md`; no `CA1822` remains on a public, protected or internal member.

**Items:** 27

**Depends on:** Task 10

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 3 - risk 1 = 4

After Tasks 9 and 10 a member whose only instance access was `Tokens` or `Renderer` is flagged too. This task makes every flagged **non-private** member static and fixes its callers; private ones stay for the lanes. The dry run needed three rounds and ended with these 23 members:

| Type | Members |
|---|---|
| `Animate` | `ApplyAnimationPostEffects` |
| `BusySpinner` | `Start`, `Stop` |
| `Control` | `ResolveColor`, `ResolveColorSet`, `ResolveFontSize` |
| `ListBoxItemContext`, `TreeViewItemContext` | `DrawIcon` (the overload that takes a `Color`) |
| `NodeGraph` | `NodeCentre`, `PerimeterGripFor`, `PerimeterPoint`, `GripPosition`, `InPerimeterBand`, `InPerimeterBandForTests` |
| `TabOverflowController` | `GetHiddenTabIndices` (both overloads), `GetMenuChevronRect`, `IsMenuChevronHit` |
| `TextBox` | `InnerTextPadding` |
| `Textarea` | `PaintLineSelection` |
| `Window` | `NotifyAppActivationChanged` |
| `InputRouter` | `BubbleKeyDown` |
| `D2DRenderTargetManager` | `CheckDeviceLost` |

- [ ] **Step 1: Make the flagged non-private members static**

Run this from `FW`. It lists each `CA1822` whose declaration line does not start with `private`, and adds `static` after the access modifier on that line:

```bash
cd C:/Repositories/Personal/darkraise-framework
S=src/Darkraise.Win32UI
bash tools/warnings.sh win32ui | grep ': warning CA1822' | sed -E 's/^([^(]+)\(([0-9]+),.*/\1 \2/' | while read f l; do
  d=$(sed -n "${l}p" "$S/$f" | sed -E 's/^\s+//')
  case "$d" in private*) ;; *) echo "$f:$l  $d"; sed -i -E "${l}s/\b(public|internal|protected) /\1 static /" "$S/$f" ;; esac
done
```

Expected in the first round: 18 lines printed. A printed line that shows `virtual`, `abstract` or `override`: undo that line's edit, stop and report NEEDS_CONTEXT (Global Constraints).

- [ ] **Step 2: Fix the callers**

Run: `BUILD`. Every error is `CS0176` and names `Type.Member`: at that line replace the receiver in front of the member with the type name (`_busySpinner.Start(this)` becomes `BusySpinner.Start(this)`, `_overflow.GetMenuChevronRect(...)` becomes `TabOverflowController.GetMenuChevronRect(...)`, `itemCtx.DrawIcon(ctx, kind, x, y, size, color)` becomes `ListBoxItemContext.DrawIcon(ctx, kind, x, y, size, color)`). A `CA1822` error in the Imaging editor gets `static` by the compile-fix rules. Repeat `BUILD` until `errors: 0` (the dry run needed two passes: 35 lines, then 12).

- [ ] **Step 3: Repeat until no non-private member is flagged**

Run Step 1's command again, then Step 2, until Step 1 prints nothing (the dry run printed 18, then 4, then 1, then none).

- [ ] **Step 4: Record the list and follow in darkfoto**

Write `L/static-members.md`: one line per member made static, as `<access> Type.Member` with the access modifier the declaration carries (`public`, `protected` or `internal`; a public member of an internal type counts as `internal`), taken from `git diff -U0 | grep -E '^\+.*\b(public|internal|protected) static '`. Compare it with the table above and name any difference in the report.
Run: `DFBUILD`; apply the compile-fix rules and repeat until it prints nothing.

- [ ] **Step 5: Run the suites**

Run: `SUITES` — expected `win32ui: passed` and `editor: passed`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src tests
git commit -m "refactor(win32ui): make stateless members static"
cd C:/Repositories/Personal/darkfoto
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src tests; git diff --cached --quiet || git commit -m "refactor(app): call static Win32UI members"
```

---

### Task 12: Message fields, member summaries and the lane recount

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/NativeStructs.cs:52-53`
- Modify (summaries): `src/Darkraise.Win32UI/AutomationApp/ResolutionKeys.cs`, `AutomationApp/IScript.cs`, `AutomationApp/Script/ScriptBase.InterfaceImpl.cs`, `AutomationApp/Script/ScriptBase.cs`, `AutomationApp/ApplicationScriptBase.cs`, `AutomationApp/AutomationApplicationBase.cs`, `AutomationApp/Collections/IImageMap.cs`, `IResolutionMap.cs`, `ResolutionMap.cs`, `Automation/Input/KeyCode.cs`, `Controls/ListSelectionMode.cs`, `CalendarSelectionMode.cs`, `DataGrid.Selection.cs`, `Controls/Symbols/DocumentSymbol.cs`, `Controls/CodeHighlighting/SyntaxTheme.cs`, `Controls/Tabs/TabClosingEventArgs.cs`, `Controls/Control.cs`, `Draml/DramlSetter.cs`, `Graphics/ThemeRenderer.cs`

**Interfaces:**
- Consumes: C1, C3; Tasks 2 to 11.
- Produces: C5 `L/lane-counts.md`; the base commit of the three lanes.

**Items:** 27

**Depends on:** Task 11

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Declare the message parameters with the alias**

`Core/NativeStructs.cs`, in `struct MSG`. Controls, Core and Dialogs all cast `msg.wParam`, so this declaration is changed once here instead of in three lanes:

```diff
-    public IntPtr wParam;
-    public IntPtr lParam;
+    public nint wParam;
+    public nint lParam;
```

Run: `COUNT Core/ Dialogs/ Controls/Window.NativeInput.cs | grep -c "CA2020"` — expected `0`.

- [ ] **Step 2: Add the missing one-line summaries**

Each renamed or re-typed public member that has no summary gets one (spec §4). Add exactly these, each directly above its member:

- `ResolutionKeys`: above each constant, `/// <summary>The <W>x<H> resolution key.</summary>` with that constant's numbers (`/// <summary>The 2560x1440 resolution key.</summary>` above `R2560x1440`, and so on for the seven).
- `IImageMap`: `/// <summary>Image definitions looked up by key and, optionally, by resolution.</summary>`
- `IResolutionMap<T>`: `/// <summary>Values looked up by key and, optionally, by resolution and full-screen state.</summary>`
- `ResolutionMap<T>`: `/// <summary>Base for a dictionary-backed <see cref="IResolutionMap{T}"/>.</summary>`
- `IScript.ExitScript`: `/// <summary>Stops the script if it runs, releases its triggers and raises <see cref="OnExited"/>.</summary>`; `IScript.ResumeScript`: `/// <summary>Resumes a paused script.</summary>`; `IScript.StopScript`: `/// <summary>Asks the running script to stop.</summary>`. Above the three implementations in `ScriptBase.InterfaceImpl.cs`: `/// <inheritdoc />`.
- `ApplicationScriptBase.Initialized`: `/// <summary>True once the application object has been created for this script.</summary>`
- `ScriptBase.Options`: `/// <summary>The options of the current run.</summary>`; `ScriptBase.IsFirstRun`: `/// <summary>True until the first run has started.</summary>`
- `AutomationApplicationBase.DefaultEngine`: `/// <summary>The OCR engine used when a call names none.</summary>`
- `KeyCode.NumPadDecimal`: `/// <summary>The decimal key of the numeric keypad.</summary>`
- `ListSelectionMode.One`: `/// <summary>One item selected at a time.</summary>`; `CalendarSelectionMode.One`: `/// <summary>One date.</summary>`; `DataGridSelectionMode.One`: `/// <summary>One unit selected at a time.</summary>`
- `SymbolKind.ObjectLiteral`: `/// <summary>An object literal or object-valued entry.</summary>`
- `SyntaxTheme.StringLiteral`: `/// <summary>String and character literals.</summary>`
- `TabClosingEventArgs`: `/// <summary>Raised before a tab closes; set <see cref="Cancel"/> to keep it open.</summary>`
- `Control.Tokens`: `/// <summary>The active theme's tokens.</summary>`
- `DramlSetter.WholeNumber`: `/// <summary>An integer attribute.</summary>`; `DramlSetter.Number`: `/// <summary>A number attribute, read culture-invariant.</summary>`; `DramlSetter.Text`: `/// <summary>A text attribute, passed through as written.</summary>`
- `ThemeRenderer.DrawSurface`: `/// <summary>Fills a rounded surface and, when a border colour is given, strokes it.</summary>`; `ThemeRenderer.DrawText`: `/// <summary>Draws text in the theme's font.</summary>`; `ThemeRenderer.DrawDivider`: `/// <summary>Draws a one-pixel divider in the theme's border colour, snapped to a pixel centre.</summary>`

`SyntaxTokens.StringLiteral` is a positional record parameter and gets none: one `<param>` tag would make the compiler ask for the eight others.

- [ ] **Step 3: Build and run the suites**

Run: `BUILD` — expected `errors: 0`. Run: `DFBUILD` — expected: prints nothing.
Run: `SUITES` — expected `win32ui: passed` and `editor: passed`.

- [ ] **Step 4: Recount**

```bash
cd C:/Repositories/Personal/darkraise-framework
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-11-cross-platform-5-win32ui-warnings
bash tools/warnings.sh win32ui > "$L/warnings-after-renames.txt"; tail -1 "$L/warnings-after-renames.txt"
grep -cE ": warning (CA1707|CA1708|CA1711|CA1716|CA1720|CA1051|CA1725|CS0108|CS0114):" "$L/warnings-after-renames.txt"
bash tools/warnings.sh win32ui Controls/ | tail -1
bash tools/warnings.sh win32ui Automation/ AutomationApp/ | tail -1
bash tools/warnings.sh win32ui --except Controls/ Automation/ AutomationApp/ | tail -1
```

Expected: a total near 378; `0` for the rename-phase rules; lane totals near 195, 73 and 110. A rename-phase rule above 0 means an earlier task left a site behind: stop and report the lines. Then confirm that no flagged `CA1822` member is public, protected or internal; this must print nothing:

```bash
cd C:/Repositories/Personal/darkraise-framework
L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-11-cross-platform-5-win32ui-warnings
S=src/Darkraise.Win32UI
grep ': warning CA1822' "$L/warnings-after-renames.txt" | sed -E 's/^([^(]+)\(([0-9]+),.*/\1 \2/' | while read f l; do
  d=$(sed -n "${l}p" "$S/$f" | sed -E 's/^\s+//')
  case "$d" in private*) ;; *) echo "$f:$l  $d" ;; esac
done
```

A line it prints is a non-private member still to be made static: stop and report it.

Write `L/lane-counts.md`: the total, the three lane totals, and for each lane the per-rule lines from its counter call.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src
git commit -m "refactor(win32ui): declare MSG params as nint"
```

---

### Task 13: Lane A: pointer-size conversions

**Files:** (lane A)
- Modify: `src/Darkraise.Win32UI/Controls/Animate.cs`, `CheckBox.cs`, `Control.cs`, `MenuPopup.cs`, `Popover.cs`, `RadioButton.cs`, `ScrollViewer.cs`, `TextBox.cs`, `ToggleSwitch.cs`, `Window.cs`, `Window.TextInput.cs`, `WindowDialog.cs`

**Interfaces:**
- Consumes: C1, C4.
- Produces: no `CA2020` under `Controls/`.

**Items:** 27

**Depends on:** Task 12

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 0 - risk 2 = 3

About 30 sites cast a message parameter typed `IntPtr` to `int` (`(int)wParam`). The analyzer accepts the cast when the operand was declared with the `nint` alias, and the converted value is the same.

- [ ] **Step 1: List the sites**

Run: `COUNT Controls/ | grep "CA2020"`
Expected: about 30 lines in the 12 files of the **Files** block.

- [ ] **Step 2: Declare each flagged operand as nint**

For each line, find the method that contains it and change the declaration of the cast operand in that method's parameter list from `IntPtr` to `nint`. Only the flagged parameter's type word changes; return types and other parameters stay. The methods:

- `HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)` overrides in `Animate.cs`, `CheckBox.cs`, `MenuPopup.cs`, `Popover.cs`, `RadioButton.cs`, `ScrollViewer.cs`, `ToggleSwitch.cs`, `WindowDialog.cs` and `Window.cs`: `IntPtr wParam` becomes `nint wParam`.
- `Control.cs`: `HandleKeyDown(IntPtr wParam, IntPtr lParam)`, `HandleKeyUp(IntPtr wParam, IntPtr lParam)`, `HandleCharMsg(IntPtr wParam)`.
- `Window.cs`: `HandleNcMouseMove(IntPtr wParam)`, `HandleNcLButtonDown(IntPtr wParam, IntPtr lParam)`, `HandleNcLButtonUp(IntPtr wParam)`.
- `TextBox.cs`: `EditSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)`.
- `Window.TextInput.cs`: `TryHandleNativeText(uint message, IntPtr wParam, IntPtr lParam, out IntPtr result)`; and in the same method the cast `(IntPtr)(lParam.ToInt64() & ~0x80000000L)` becomes `(nint)(lParam.ToInt64() & ~0x80000000L)`.

A site whose operand is not a parameter of its method (a field or a property of another type): write `(int)(long)<operand>` instead.

- [ ] **Step 3: Check the count**

Run: `COUNT Controls/ | grep -c "CA2020"` — expected `0`.

- [ ] **Step 4: Build and run the suite**

Run: `LBUILD` — expected: prints nothing. Run: `LTEST` — expected `failed: 0`.

- [ ] **Step 5: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI/Controls
git commit -m "refactor(win32ui): declare message params nint"
```

---

### Task 14: Lane B: ignored Win32 results

**Files:** (lane B)
- Modify: `src/Darkraise.Win32UI/Automation/Dialog/InputDialogHelper.cs`, `Automation/Elements/UIElement.cs`, `Automation/Input/Clipboard.cs`, `Automation/Input/InputSink.cs`, `Automation/Os/Icon.cs`, `Automation/Os/Osd.cs`, `Automation/Os/OsdRect.cs`, `Automation/Screen/ColorFinder.cs`, `Automation/Screen/ImageLoader.cs`, `Automation/Screen/ScreenCapture.cs`, `Automation/Windows/WindowHandle.Properties.cs`

**Interfaces:**
- Consumes: C1, C4.
- Produces: no `CA1806` under `Automation/` and `AutomationApp/`.

**Items:** 27

**Depends on:** Task 12

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

39 calls ignore a Win32 result. 32 of them are discarded explicitly, because a failure is harmless and today's behaviour is right; 7 are handled, because today a failure yields a wrong value.

- [ ] **Step 1: List the sites**

Run: `COUNT Automation/ AutomationApp/ | grep "CA1806"` — expected: 39 lines.

- [ ] **Step 2: Discard the 32 harmless results**

Put `_ = ` in front of each of these calls (Global Constraints recipe):

| File | Calls |
|---|---|
| `Elements/UIElement.cs` | `WindowFromAccessibleObject` (a failure leaves the handle 0, which the caller treats as no window) |
| `Input/InputSink.cs` | `SendInput` (expression-bodied: `=> _ = NativeMethods.SendInput(...)`) |
| `Os/Icon.cs` | `ExtractIconExW` (the code checks both handles for 0 right after) |
| `Os/Osd.cs` | `FillRect`, `SetBkMode`, `SetTextColor`, `DrawTextW`, `ReleaseDC` ×2, `FrameRect` ×2 |
| `Os/OsdRect.cs` | `FillRect` ×2, `ReleaseDC` ×2, `SetBkMode`, `SetTextColor`, `DrawTextW` |
| `Screen/ColorFinder.cs` | `ReleaseDC` |
| `Screen/ImageLoader.cs` | `GdiplusStartup` (a failed start makes the next call fail with a status that is checked), `GdipBitmapUnlockBits`, `GdipDisposeImage` |
| `Screen/ScreenCapture.cs` | `ReleaseDC` ×6 |
| `Windows/WindowHandle.Properties.cs` | `GetWindowThreadProcessId` ×4 (a failure leaves the process id 0, which each caller tests) |

- [ ] **Step 3: Handle the 7 results whose failure yields a wrong value**

`Dialog/InputDialogHelper.cs` (a failed read returned `len` NUL characters):
```diff
-                            GetWindowTextW(editHwnd, buf, buf.Length);
-                            _resultValue = new string(buf, 0, len);
+                            var copied = GetWindowTextW(editHwnd, buf, buf.Length);
+                            _resultValue = new string(buf, 0, copied);
```

`Windows/WindowHandle.Properties.cs`, the `Name` getter (same defect):
```diff
-            NativeMethods.GetWindowTextW(_handle, buf, buf.Length);
-            return new string(buf, 0, len);
+            var copied = NativeMethods.GetWindowTextW(_handle, buf, buf.Length);
+            return new string(buf, 0, copied);
```

`Input/Clipboard.cs`, `GetFiles` (same defect for a dropped path):
```diff
-                NativeMethods.DragQueryFileW(hDrop, i, buf, (uint)buf.Length);
-                files[i] = new string(buf, 0, (int)needed);
+                var copied = NativeMethods.DragQueryFileW(hDrop, i, buf, (uint)buf.Length);
+                files[i] = new string(buf, 0, (int)copied);
```

`Screen/ImageLoader.cs`, `LoadFromFile` (a failed size read loaded a 0 by 0 image):
```diff
-            GdipGetImageWidth(bitmap, out var width);
-            GdipGetImageHeight(bitmap, out var height);
+            var widthStatus = GdipGetImageWidth(bitmap, out var width);
+            var heightStatus = GdipGetImageHeight(bitmap, out var height);
+            if (widthStatus != 0 || heightStatus != 0)
+                throw new InvalidOperationException(
+                    $"Failed to read image size: {filePath} (status {(widthStatus != 0 ? widthStatus : heightStatus)})"
+                );
```

`Screen/ScreenCapture.cs`, both `GetDIBits` calls (in `CaptureViaPrintWindow` and in `CaptureFromDC`; a failed copy returned an all-zero image as if it were the capture). In each method: declare `var copiedLines = 0;` directly above the `try` whose `finally` frees the pinned pixel buffer (`pixelHandle.Free()` in one method, `handle.Free()` in the other), assign the call's result to it (`copiedLines = NativeMethods.GetDIBits(...);`), and directly above that method's `ConvertBgraToArgb(pixels);` add:

```csharp
            if (copiedLines == 0)
                return ImageData.Empty;
```

`ImageData.Empty` is what `CaptureFromDC` already returns when it cannot create its device context.

- [ ] **Step 4: Check the count, build and test**

Run: `COUNT Automation/ AutomationApp/ | grep -c "CA1806"` — expected `0`.
Run: `LBUILD` — expected: prints nothing. Run: `LTEST Automation` — expected `failed: 0`.

- [ ] **Step 5: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI/Automation
git commit -m "fix(automation): use ignored Win32 results"
```

---

### Task 15: Lane C: Layout sweep

**Files:** (lane C)
- Modify: `src/Darkraise.Win32UI/Layout/DockLayout.cs`, `Layout/Graph/GraphGeometry.cs`, `Layout/Graph/LayoutOrderRepair.cs`, `Layout/Graph/OrganicBodyCompactor.cs`, `Layout/Graph/OrganicDecomposer.cs`, `Layout/Graph/OrganicIslandPacker.cs`, `Layout/Graph/OrganicLayout.cs`, `Layout/Graph/OrganicSubstructures.cs`, `Layout/Graph/PlanarEmbedding.cs`, `Layout/Graph/PlanarGridSeed.cs`

**Interfaces:**
- Consumes: C1, C4.
- Produces: no warning under `Layout/`.

**Items:** 27

**Depends on:** Task 12

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 0 - risk 1 = 2

52 warnings, all fixed by the Global Constraints recipes: `CA1859` 44 (private members of the graph layout), `CS1573` 5 (`LayoutOrderRepair.Apply`), `CA1854` 1 (`OrganicSubstructures.cs`), `CS1574` 1 and private `CA1822` 1 (`DockLayout.cs`).

- [ ] **Step 1: List the warnings**

Run: `COUNT Layout/ > "$TEMP/lane-c-layout.txt"; tail -8 "$TEMP/lane-c-layout.txt"`
Expected: `total: 52`, or a number near it.

- [ ] **Step 2: Apply the recipes**

- `CA1859`: each warning names the member and the concrete type (`Change return type of method 'CreateRigidGroups' from 'IReadOnlyList<LayoutRigidGroup>' to 'LayoutRigidGroup[]'`). Change that declaration. A change can move the warning to a caller's local or parameter: re-run `COUNT Layout/` and follow it until none is left. All flagged members are private.
- `CA1854` in `OrganicSubstructures.cs`: the `if (!index.ContainsKey(w))` block that reads `index[w]` afterwards uses one `index.TryGetValue(w, out var ...)`, with the branches unchanged.
- `CS1573` on `LayoutOrderRepair.Apply`: add the five missing `<param>` lines (`positions`, `constraints`, `rank`, `unit`, `repaired`) in parameter order.
- `CS1574` in `DockLayout.cs` (cref `View`): no type of that name exists here, so `<see cref="View"/>` becomes `<c>View</c>`.
- `CA1822` on `DockLayout.LastVisibleIndex`: `private static`.

- [ ] **Step 3: Check the count, build and test**

Run: `COUNT Layout/ | tail -1` — expected `total: 0`.
Run: `LBUILD` — expected: prints nothing. Run: `LTEST Layout` — expected `failed: 0`. Run: `LTEST NodeGraph` — expected `failed: 0` (the graph layout's consumers).

- [ ] **Step 4: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI/Layout
git commit -m "refactor(win32ui): use concrete layout types"
```

---

### Task 16: Lane A: culture, results, disposal and nullables

**Files:** (lane A)
- Modify: `src/Darkraise.Win32UI/Controls/Calendar.cs`, `CodeDisplay.cs`, `CodeDisplay.Folding.cs`, `CodeDisplay.Rendering.cs`, `NotificationBell.cs`, `Pagination.cs`, `Steps.cs`, `Textarea.cs`, `ThemeSettings.cs`, `TimePicker.cs`, `Controls/Symbols/IndentSymbolProvider.cs`
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.cs`, `TextBox.cs`, `Window.cs`, `ContextMenu.cs`, `Chart.cs`, `ListBox.cs`, `Card.cs`, `Controls/NodeGraph/GraphZoomControls.cs`

**Interfaces:**
- Consumes: C1, C4; Task 13.
- Produces: `ContextMenu : IDisposable`; no `CA1305`, `CA1310`, `CA1806`, `CA1001`, `CA1868`, `CS8602` or `CS8603` under `Controls/`.

**Items:** 27

**Depends on:** Task 13

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 1 = 3

- [ ] **Step 1: State the culture at the 20 sites**

Every site below formats text a person reads, with the culture it already uses, so no output changes. Add `using System.Globalization;` where the file lacks it.

- `Calendar.cs`, five `int.ToString()` calls (the year in `CurrentTitle`, the day and week numbers in `PaintDayGrid`, the year in `PaintDecadeView`): pass the calendar's own culture, `ToString(EffectiveCulture)`.
- `CodeDisplay.cs` (`_document.LineCount.ToString()`), `CodeDisplay.Folding.cs` (`(headers[k] + 1).ToString()`), `CodeDisplay.Rendering.cs` (`(line + 1).ToString()`), `NotificationBell.cs` (`UnreadCount.ToString()`), `Pagination.cs` (`cell.Page.ToString()`), `Steps.cs` (`(index + 1).ToString()`), `Textarea.cs` (`len.ToString()` in `FormatCounter`), `ThemeSettings.cs` (two `v => v.ToString()`): `ToString(CultureInfo.CurrentCulture)`.
- `TimePicker.cs`, `h.ToString("D2")` and `m.ToString("D2")`: `ToString("D2", CultureInfo.CurrentCulture)`.
- `Symbols/IndentSymbolProvider.cs`, the four `s.StartsWith("...")` calls with a string argument (source text, read by a machine): `s.StartsWith("//", StringComparison.Ordinal)` and likewise for `"/*"`, `"--"` and `"<!--"`. The `char` overloads (`'*'`, `'#'`) stay.

- [ ] **Step 2: Discard the five harmless Win32 results**

`_ = ` in front of: `NativeMethods.ReleaseDC(child.Handle, hdc)` in `ContainerControl.cs`; `SetTextColor` and `SetBkColor` in `TextBox.HandleMessage`; `RevokeDragDrop` in `Window.RevokeFileDropCore`; `ReleaseDC` in `Window.CaptureClient`. Each is cleanup or a drawing attribute whose failure changes nothing the code can act on.

- [ ] **Step 3: Make ContextMenu disposable**

In `Controls/ContextMenu.cs`, the class declaration becomes `public class ContextMenu : IDisposable`, and directly above `internal MenuPopup? PopupForTest => _popup;` add:

```csharp
    /// <summary>Closes the menu and releases its popup.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the popup when <paramref name="disposing"/> is true.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
            return;
        var popup = _popup;
        Close();
        popup?.Dispose();
    }

```

- [ ] **Step 4: Fix the two set guards and the two nullable sites**

`Chart.cs`, `ToggleLegendEntry`, and `ListBox.cs`, the `VK_SPACE` case: `CA1868` recipe. In `ListBox.cs`:
```diff
-                    if (_selectedIndices.Contains(_selectedIndex))
-                        _selectedIndices.Remove(_selectedIndex);
-                    else
+                    if (!_selectedIndices.Remove(_selectedIndex))
                         _selectedIndices.Add(_selectedIndex);
```
In `Chart.cs` the same shape: `if (!_hidden.Remove(legend))` followed by the statement the `else` branch holds today, with the braces of the first branch removed.

`Card.cs`, in `ArrangeOverride`, the `else if (SeatsInsetHeader)` branch dereferences `_headerContent`, which the compiler cannot see is non-null there. Bind it in the condition and use the binding:
```diff
-        else if (SeatsInsetHeader)
+        else if (SeatsInsetHeader && _headerContent is { } insetHeader)
```
and in that branch `_headerContent.ArrangeOverride(` becomes `insetHeader.ArrangeOverride(`.

`NodeGraph/GraphZoomControls.cs`: a tooltip's text can be null, so the test seam says so:
```diff
-    internal string TooltipForTests(Control target) => _tips[target].Text;
+    internal string? TooltipForTests(Control target) => _tips[target].Text;
```

- [ ] **Step 5: Check the count, build and test**

Run: `COUNT Controls/ | grep -cE "warning (CA1305|CA1310|CA1806|CA1001|CA1868|CS8602|CS8603)"` — expected `0`.
If `COUNT Controls/` now shows a new `CA1001` on a type that keeps a `ContextMenu` in a field, stop and report the type: giving it a disposal path is a decision this task does not make.
Run: `LBUILD` — expected: prints nothing. Run: `LTEST` — expected `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI/Controls
git commit -m "fix(win32ui): state culture in control text"
```

---

### Task 17: Lane B: culture sites

**Files:** (lane B)
- Modify: `src/Darkraise.Win32UI/Automation/Os/RegistryHelper.cs`, `Automation/Os/Sound.cs`, `Automation/Ocr/OcrFinder.cs`, `Automation/Types/Coord.cs`, `Automation/Windows/WildcardMatcher.cs`, `AutomationApp/Extensions/ConstructorParamExtensions.cs`, `AutomationApp/Logging/ScriptFileSink.cs`, `AutomationApp/Ocr/Uploaders/CloudinaryUploader.cs`, `AutomationApp/Script/ScriptBase.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Automation/Os/RegistryHelperCultureTests.cs` (create)

**Interfaces:**
- Consumes: C1, C2, C4; Task 14.
- Produces: no `CA1304`, `CA1305`, `CA1310` or `CA1311` under `Automation/` and `AutomationApp/`.

**Items:** 27

**Depends on:** Task 1, Task 14

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Win32UI.Tests/Automation/Os/RegistryHelperCultureTests.cs`:

```csharp
using Darkraise.Win32UI.Automation.Os;

namespace Darkraise.Win32UI.Tests.Automation.Os;

public class RegistryHelperCultureTests
{
    [Fact]
    public void GetValue_NumberStoredAsText_IsReadCultureInvariant()
    {
        var keyPath = $@"HKCU\Software\Darkraise.Tests.{Guid.NewGuid():N}";
        try
        {
            RegistryHelper.SetValue(keyPath, "Ratio", "1.5");
            double ratio = 0;

            TestCulture.RunUnderGerman(() => ratio = RegistryHelper.GetValue<double>(keyPath, "Ratio"));

            Assert.Equal(1.5, ratio);
        }
        finally
        {
            RegistryHelper.DeleteKey(keyPath);
        }
    }
}
```

- [ ] **Step 2: Stop the endless recursion, then see the culture failure**

`RegistryHelper.GetValue<T>` calls itself today: its inner call binds to the generic overload again, so the test process would die with a stack overflow before the assertion. In `Automation/Os/RegistryHelper.cs`, in `GetValue<T>`:

```diff
-        var raw = GetValue(keyPath, valueName, defaultValue);
+        var raw = GetValue(keyPath, valueName, (object?)defaultValue);
```

Run: `LBUILD`, then `LTEST RegistryHelperCultureTests`
Expected: FAIL, `Assert.Equal() Failure: Values differ`, `Expected: 1.5`, `Actual: 15` (under German, `"1.5"` reads as fifteen). If the process exits with `Stack overflow` instead, the cast above is missing; delete the leftover key with `pwsh -NoProfile -Command "Get-ChildItem HKCU:\Software | Where-Object PSChildName -like 'Darkraise.Tests.*' | Remove-Item -Recurse -Force"`.

- [ ] **Step 3: Read registry text invariant**

A registry value is text a machine reads. In the same method, with `using System.Globalization;` added at the top of the file:

```diff
-            return (T?)Convert.ChangeType(raw, typeof(T));
+            return (T?)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
```

Run: `LBUILD`, then `LTEST RegistryHelperCultureTests` — expected `failed: 0`.

- [ ] **Step 4: State the culture at the other sites**

None of these changes its output under `de-DE`. Add `using System.Globalization;` where the file lacks it.

- `Os/Sound.cs`, nine `Type.InvokeMember(...)` calls (COM late binding): add the argument `culture: CultureInfo.InvariantCulture` after `args: [...]` in each (`voiceType.InvokeMember("Speak", BindingFlags.InvokeMethod, binder: null, target: voice, args: [text, flags], culture: CultureInfo.InvariantCulture);`). A call written with positional arguments gets `CultureInfo.InvariantCulture` as its last argument.
- `Ocr/OcrFinder.cs` (`search.StartsWith("**i ")`) and `Windows/WildcardMatcher.cs` (two `pattern.StartsWith("**r ")`): pattern prefixes, `StringComparison.Ordinal`.
- `Types/Coord.cs`, the two `_value.ToString()` in `ToString()`: `_value.ToString(CultureInfo.InvariantCulture)` (a coordinate's text form).
- `AutomationApp/Extensions/ConstructorParamExtensions.cs`: `Convert.ToInt32(param.Value, CultureInfo.InvariantCulture)` (a configured parameter).
- `AutomationApp/Logging/ScriptFileSink.cs`, two `timestamp.ToString("yyyy_MM_dd_HHmmss")` (file names): `timestamp.ToString("yyyy_MM_dd_HHmmss", CultureInfo.InvariantCulture)`.
- `AutomationApp/Ocr/Uploaders/CloudinaryUploader.cs` (`CA1304` and `CA1311` on one line; a signature is machine text): `return Convert.ToHexString(hash).ToLower();` becomes `return Convert.ToHexStringLower(hash);`.
- `AutomationApp/Script/ScriptBase.cs`, `ShowStatus(string message, params object[] args)` (a status line a person reads): `string.Format(CultureInfo.CurrentCulture, message, args)`.

- [ ] **Step 5: Check the count, build and test**

Run: `COUNT Automation/ AutomationApp/ | grep -cE "warning (CA1304|CA1305|CA1310|CA1311)"` — expected `0`.
Run: `LBUILD` — expected: prints nothing. Run: `LTEST Automation` — expected `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI/Automation src/Darkraise.Win32UI/AutomationApp tests/Darkraise.Win32UI.Tests/Automation/Os/RegistryHelperCultureTests.cs
git commit -m "fix(automation): read machine text invariant"
```

---

### Task 18: Lane C: results, disposal and culture

**Files:** (lane C)
- Modify: `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`, `Core/HDropReader.cs`, `Graphics/ControlRasterizer.cs`, `Graphics/FrameScheduler.cs`, `Graphics/HIconFactory.cs`, `Graphics/ImageDecoder.cs`, `Graphics/OffscreenRenderer.cs`, `Graphics/Direct2D/D2DRenderTargetManager.cs`, `Draml/DramlSetter.cs`, `Mvvm/AppShellRegistration.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Draml/DramlSetterCultureTests.cs` (create)

**Interfaces:**
- Consumes: C1, C2, C4.
- Produces: `DarkraiseApplication : IDisposable`; no `CA1806`, `CA1001`, `CA1305`, `CA1512`, `CA2263` or `CA1805` outside lanes A and B.

**Items:** 27

**Depends on:** Task 1, Task 15

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Win32UI.Tests/Draml/DramlSetterCultureTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlSetterCultureTests
{
    public DramlSetterCultureTests() => ThemeManager.Initialize();

    [Fact]
    public void BindableDouble_TextValue_IsReadCultureInvariant()
    {
        double applied = 0;
        var setter = DramlSetter.BindableDouble((_, value) => applied = value);
        var control = new Label();

        TestCulture.RunUnderGerman(() => setter.ApplyValue!(control, "1.5"));

        Assert.Equal(1.5, applied);
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `LBUILD`, then `LTEST DramlSetterCultureTests`
Expected: FAIL, `Assert.Equal() Failure: Values differ`, `Expected: 1.5`, `Actual: 15`.

- [ ] **Step 3: Read bound values invariant**

A value bound from markup is text a machine reads. In `Draml/DramlSetter.cs`:

```diff
-        return new DramlSetter(text.ApplyText, (c, v) => set(c, v is int i ? i : Convert.ToInt32(v ?? 0)), subscribe);
+        return new DramlSetter(
+            text.ApplyText,
+            (c, v) => set(c, v is int i ? i : Convert.ToInt32(v ?? 0, System.Globalization.CultureInfo.InvariantCulture)),
+            subscribe
+        );
```
```diff
-        return new DramlSetter(text.ApplyText, (c, v) => set(c, v is double d ? d : Convert.ToDouble(v ?? 0.0)), subscribe);
+        return new DramlSetter(
+            text.ApplyText,
+            (c, v) => set(c, v is double d ? d : Convert.ToDouble(v ?? 0.0, System.Globalization.CultureInfo.InvariantCulture)),
+            subscribe
+        );
```

Run: `LBUILD`, then `LTEST DramlSetterCultureTests` — expected `failed: 0`.

- [ ] **Step 4: Use the count a second native read returns**

`Core/HDropReader.cs`, `ReadHDrop` (a failed second read returned `length` NUL characters as a path):

```diff
-            unsafe
-            {
-                fixed (char* p = buffer)
-                    NativeMethods.DragQueryFileW(hDrop, i, (IntPtr)p, (uint)buffer.Length);
-            }
-            files[i] = new string(buffer, 0, (int)length);
+            uint copied;
+            unsafe
+            {
+                fixed (char* p = buffer)
+                    copied = NativeMethods.DragQueryFileW(hDrop, i, (IntPtr)p, (uint)buffer.Length);
+            }
+            files[i] = new string(buffer, 0, (int)copied);
```

- [ ] **Step 5: Discard the 15 harmless results**

`_ = ` in front of each: `SetPreferredAppMode` (two calls in `DarkraiseApplication.RunCore`; an older Windows build ignores it), `ReleaseDC` in `ControlRasterizer.Render`, `HIconFactory.BuildIconBitmaps` and `OffscreenRenderer.ReleaseNative`, `timeBeginPeriod` and both `timeEndPeriod` calls in `FrameScheduler`, and in `ImageDecoder` the four `GdipDisposeImage`, `GdipSetInterpolationMode`, `GdipSetPixelOffsetMode` and `GdipDeleteGraphics` calls (cleanup and quality hints).

- [ ] **Step 6: Make DarkraiseApplication disposable**

It owns `_settingsSaveCts`, which it cancels at shutdown and never disposes. In `Application/DarkraiseApplication.cs`, the class declaration becomes `public abstract class DarkraiseApplication : IDisposable`, and directly below the last field declaration of the class add:

```csharp
    /// <summary>Releases the cancellation source of the debounced settings save.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the application owns when <paramref name="disposing"/> is true.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
            return;
        _settingsSaveCts?.Dispose();
        _settingsSaveCts = null;
    }
```

The method that schedules a save already returns when `_settingsSaveCts` is null.

- [ ] **Step 7: Apply the four small recipes**

`Graphics/OffscreenRenderer.cs`, the constructor (`CA1512`):
```diff
-        if (width <= 0)
-            throw new ArgumentOutOfRangeException(nameof(width));
-        if (height <= 0)
-            throw new ArgumentOutOfRangeException(nameof(height));
+        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
+        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
```
`Mvvm/AppShellRegistration.cs` (`CA2263`):
```diff
-        DataTemplateBinder.Register(typeof(ShellContentPage), typeof(ShellContentPageView));
+        DataTemplateBinder.Register<ShellContentPage, ShellContentPageView>();
```
`Graphics/Direct2D/D2DRenderTargetManager.cs` (`CA1805`): delete the `= 0` initializer of `_deviceGeneration`.

- [ ] **Step 8: Check the count, build and test**

Run: `COUNT --except Controls/ Automation/ AutomationApp/ | grep -cE "warning (CA1806|CA1001|CA1305|CA1512|CA2263|CA1805)"` — expected `0`.
Run: `LBUILD` — expected: prints nothing. If `DataTemplateBinder.Register<TViewModel, TView>()` raises a trimming warning as an error in a consumer, keep the `typeof` form and report it. Run: `LTEST` — expected `failed: 0`.

- [ ] **Step 9: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI tests/Darkraise.Win32UI.Tests/Draml/DramlSetterCultureTests.cs
git commit -m "fix(win32ui): handle results in graphics, core"
```

---

### Task 19: Lane A: static helpers, concrete types and doc comments

**Files:** (lane A)
- Modify: every file under `src/Darkraise.Win32UI/Controls/` that `COUNT Controls/` lists; the dry run named `Accordion.cs`, `AsyncContent.cs`, `Avatar.cs`, `Badge.cs`, `Banner.cs`, `Button.cs`, `Calendar.cs`, `Card.cs`, `Carousel.cs`, `CascadeSelect.cs`, `Chart.cs`, `ChildRenderTransform.cs`, `CodeDisplay.Editing.cs`, `CodeDisplay.Rendering.cs`, `ColorPicker.cs`, `ContainerControl.cs`, `ContainerControl.Responsive.cs`, `Control.cs`, `DataGrid.cs`, `DataGrid.SelectionColumn.cs`, `Drawer.cs`, `ImageSizeMode.cs`, `ImageView.cs`, `InputGroup.cs`, `MenuPopup.cs`, `ModalDialog.cs`, `NotificationBanner.cs`, `NotificationCard.cs`, `Pagination.cs`, `Popover.cs`, `Resizable.cs`, `SegmentedDateTimeField.cs`, `SettingRow.cs`, `Sidebar.cs`, `Slider.cs`, `SpinnerArc.cs`, `Stat.cs`, `Textarea.cs`, `ThemeSettings.cs`, `Toast.cs`, `TreeView.cs`, `WindowDialog.cs`, `CodeHighlighting/CssTokenizer.cs`, `CodeHighlighting/ISyntaxTokenizer.cs`, `CodeHighlighting/JavaScriptTokenizer.cs`, `CodeHighlighting/TypeScriptTokenizer.cs`, `LayoutPrimitives/Box.cs`, `NodeGraph/GraphGeometryValidator.cs`, `NodeGraph/UnifiedEdgeRouter.cs` and about 40 more with one private helper each

**Interfaces:**
- Consumes: C1, C4; Tasks 13 and 16.
- Produces: `COUNT Controls/` reports `total: 0`.

**Items:** 27

**Depends on:** Task 16

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

The output of `COUNT Controls/` is the authoritative list of what this task edits; the **Files** block names the files the dry run saw. What is left under `Controls/` (about 135): private `CA1822` 95 (helpers whose only instance access was `Tokens` or `Renderer`), `CA1859` 14, `CS1574` 12, `CS1734` 6, `CS1573` 5, `CS0419` 3. All use the Global Constraints recipes; none changes behaviour or a public signature.

- [ ] **Step 1: List the warnings**

Run: `COUNT Controls/ > "$TEMP/lane-a.txt"; tail -10 "$TEMP/lane-a.txt"`
Expected: only the six rules above. A warning of any other rule was left by an earlier wave: fix it with the Global Constraints recipe for its rule and name it in the report.

- [ ] **Step 2: Make the private helpers static**

For each `CA1822` line, add `static` after `private` on the declaration the warning points at. Every flagged member here is private, so no caller outside its class changes. Re-run `COUNT Controls/ | grep -c CA1822` and repeat until it prints `0`: a helper that only called a now-static helper is flagged in the next round.

A flagged member that is not private at this point was missed by Task 11: stop and report it instead of changing it.

- [ ] **Step 3: Apply the CA1859 recipe**

14 sites: `NodeGraph/UnifiedEdgeRouter.cs` 7, `NodeGraph/GraphGeometryValidator.cs` 2, `ColorPicker.cs` 2, `WindowDialog.cs`, `SettingRow.cs`, `AsyncContent.cs` 1 each. Change each private declaration to the type its warning names.

- [ ] **Step 4: Repair the doc comments**

- `CS1573` (5): `Accordion.AddPane` (`title`, `content`, `startOpen`), `ContainerControl.ResolveResponsive` (`contentWidth`), `Resizable.ResetHandle` (`handleIndex`): add the missing `<param>` lines.
- `CS1574` (12): `Badge.cs` (`Visible`), `Button.cs` (`InvalidateBoxStyle`), `ChildRenderTransform.cs` and `Control.cs` (`Viewbox`), `ContainerControl.cs` (`OnPaintContent`), `DataGrid.SelectionColumn.cs` (`Cell`), `InputGroup.cs` (`Text`), `LayoutPrimitives/Box.cs` (`Surface`), `MenuPopup.cs` (`Handle`, `Parent`), `Popover.cs` (`Handle`), `Sidebar.cs` (`BrandLogo`). For each, find the member that exists with `rg -n "\b<Name>\b" src/Darkraise.Win32UI/Controls` and point the cref at it, qualified (`Control.Visible`, `Control.InvalidateBoxStyle(bool)`); a name with no such member becomes `<c>Name</c>`.
- `CS0419` (3): `ImageSizeMode.cs`, `ImageView.cs` (two): the cref `IDrawingContext.DrawImageData` names several overloads; write the overload the sentence means with its parameter list, taken from `src/Darkraise.Win32UI/Graphics/IDrawingContext.cs`.
- `CS1734` (6): `CodeDisplay.Rendering.cs` (`lineIndex`, `segBase`, `segCols` on `DebugRowCutColumns`), `CodeHighlighting/ISyntaxTokenizer.cs` (`state`, twice), `SpinnerArc.cs` (`startDegrees`): `<paramref name="x"/>` becomes `<c>x</c>`.

- [ ] **Step 5: Check the lane, build and test**

Run: `COUNT Controls/ | tail -1` — expected `total: 0`.
Run: `LBUILD` — expected: prints nothing. Run: `LTEST` — expected `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI/Controls
git commit -m "refactor(win32ui): fix control analyzer warnings"
```

---

### Task 20: Lane B: interop, exceptions and disposal

**Files:** (lane B)
- Modify: `src/Darkraise.Win32UI/Automation/Dialog/InputDialogHelper.cs`, `Automation/Interop/NativeMethods.Kernel32.cs`, `Automation/Types/AutoPoint.cs`, `Automation/Types/AutoRect.cs`, `AutomationApp/Internals/WinApi.cs`, `AutomationApp/Internals/ArrayBuilder.cs`, `AutomationApp/Ocr/Uploaders/CloudinaryUploader.cs`, `AutomationApp/Script/ScriptBase.cs`, `AutomationApp/Script/ScriptOptions.cs`
- Test: `tests/Darkraise.Win32UI.Tests/AutomationApp/ArrayBuilderTests.cs` (create)

**Interfaces:**
- Consumes: C1, C4; Tasks 14 and 17.
- Produces: `ScriptBase : IDisposable`; the plan's one `[SuppressMessage]`; `COUNT Automation/ AutomationApp/` reports `total: 0`.

**Items:** 27

**Depends on:** Task 17

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Win32UI.Tests/AutomationApp/ArrayBuilderTests.cs`:

```csharp
using Darkraise.Win32UI.AutomationApp.Internals;

namespace Darkraise.Win32UI.Tests.AutomationApp;

public class ArrayBuilderTests
{
    [Fact]
    public void Indexer_PastTheEnd_ThrowsArgumentOutOfRange()
    {
        var builder = new ArrayBuilder_<int>();
        try
        {
            builder.Add(7);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = builder[1];
            });
        }
        finally
        {
            builder.Dispose();
        }
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `LBUILD`, then `LTEST ArrayBuilderTests`
Expected: FAIL, `Assert.Throws() Failure: Exception type was not an exact match`, `Actual: typeof(System.IndexOutOfRangeException)`.

- [ ] **Step 3: Throw the argument exception**

`IndexOutOfRangeException` is reserved for the runtime (`CA2201`). In `AutomationApp/Internals/ArrayBuilder.cs`:

The `Capacity` setter (`CA1512`, `CA2208`):
```diff
-                if (value < _len)
-                    throw new ArgumentOutOfRangeException();
+                ArgumentOutOfRangeException.ThrowIfLessThan(value, _len);
```
The indexer:
```diff
-            if ((uint)i >= (uint)_len)
-                _ThrowBadIndex();
+            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)i, (uint)_len, nameof(i));
```
and delete the helper nothing calls any more:
```diff
-    [MethodImpl(MethodImplOptions.NoInlining)]
-    private static void _ThrowBadIndex() => throw new IndexOutOfRangeException();
-
```

Run: `LBUILD`, then `LTEST ArrayBuilderTests` — expected `failed: 0`.

- [ ] **Step 4: Marshal the two used P/Invokes as Unicode and delete the unused one**

All three declarations pass strings as ANSI into wide (`W`) entry points; that is harmless today only because every caller passes `null`.

`Automation/Dialog/InputDialogHelper.cs`:
```diff
-    [DllImport("kernel32.dll")]
+    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
     static extern nint GetModuleHandleW(string? lpModuleName);
```
`Automation/Interop/NativeMethods.Kernel32.cs`:
```diff
-    [DllImport("kernel32.dll", SetLastError = true)]
+    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
     internal static extern nint GetModuleHandleW(string? lpModuleName);
```
`AutomationApp/Internals/WinApi.cs`: delete the `FindWindowEx` declaration, which no code calls (`rg -n "FindWindowEx\(" src samples tests` prints only the declaration):
```diff
-    [DllImport("user32.dll", EntryPoint = "FindWindowExW")]
-    internal static extern nint FindWindowEx(nint hWndParent, nint hWndChildAfter, string? lpszClass, string? lpszWindow);
-
```

- [ ] **Step 5: Fix the flags enum and the default initializers**

`AutomationApp/Internals/WinApi.cs`, `enum TFFlags` (`CA1069`; a member assigned from an earlier one is accepted, and `TOP | LEFT` keeps its value):
```diff
-        LEFT = 0x00000000,
+        LEFT = TOP,
```
`CA1805`: delete the default-value initializer of `AutoPoint.Empty` (`Automation/Types/AutoPoint.cs`), `AutoRect.Empty` (`Automation/Types/AutoRect.cs`), and `ScriptOptions.LoopInterval` and `LoopDuration` (`AutomationApp/Script/ScriptOptions.cs`), keeping each declaration.

- [ ] **Step 6: Add the one suppression**

`AutomationApp/Ocr/Uploaders/CloudinaryUploader.cs`, on `GenerateSignature`, with `using System.Diagnostics.CodeAnalysis;` added at the top of the file:

```csharp
    [SuppressMessage(
        "Security",
        "CA5350",
        Justification = "Cloudinary's upload API signs requests with SHA-1 unless the account is configured otherwise; the algorithm is the remote service's."
    )]
    private static string GenerateSignature(string requestParams)
```

- [ ] **Step 7: Make ScriptBase disposable**

It owns `_interruptionTokenSource` and `_triggers`. In `AutomationApp/Script/ScriptBase.cs`, the declaration becomes `public abstract partial class ScriptBase : DarkraisePropertyChangedBase, IDisposable`, and directly below the `#endregion` that closes `#region Private Fields` add:

```csharp
    /// <summary>Releases the script's triggers and its interruption token source.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the script owns when <paramref name="disposing"/> is true.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
            return;
        _triggers.Dispose();
        _interruptionTokenSource.Dispose();
    }

```

`TriggerManager.Dispose` is safe to call twice, so a script that already ran `ExitScript` can still be disposed.

- [ ] **Step 8: Check the lane, build and test**

Run: `COUNT Automation/ AutomationApp/ | tail -1` — expected `total: 0`.
Run: `rg -c "\[SuppressMessage\(" src/Darkraise.Win32UI | awk -F: '{ s += $NF } END { print s }'` — expected `1`.
Run: `LBUILD` — expected: prints nothing. Run: `LTEST` — expected `failed: 0`.

- [ ] **Step 9: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI/Automation src/Darkraise.Win32UI/AutomationApp tests/Darkraise.Win32UI.Tests/AutomationApp/ArrayBuilderTests.cs
git commit -m "fix(automation): fix interop and builder warnings"
```

---

### Task 21: Lane C: doc comments and the rest

**Files:** (lane C)
- Modify: `src/Darkraise.Win32UI/Graphics/IDrawingContext.cs`, `Graphics/DibConverter.cs`, `Graphics/ImageDecoder.cs`, `Graphics/ImageFit.cs`, `Graphics/ImageSource.cs`, `Graphics/OffscreenRenderer.cs`, `Graphics/ControlRasterizer.cs`, `Graphics/Direct2D/Direct2DDrawingContext.cs`, `Graphics/Direct2D/D2DRenderTargetManager.cs`, `Core/PopupCaptureArbiter.cs`, `Theming/ThemeStateJsonContext.cs`, `Dialogs/FileBrowserView.cs`

**Interfaces:**
- Consumes: C1, C4; Tasks 15 and 18.
- Produces: `COUNT --except Controls/ Automation/ AutomationApp/` reports `total: 0`.

**Items:** 27

**Depends on:** Task 18

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 0 - risk 0 = 1

What is left outside lanes A and B (about 35): `CS1573` 19, `CS0419` 9, `CS1734` 2, `CS1574` 1, `CA1859` 2, private `CA1822` 2. All use the Global Constraints recipes.

- [ ] **Step 1: List the warnings**

Run: `COUNT --except Controls/ Automation/ AutomationApp/ > "$TEMP/lane-c.txt"; tail -9 "$TEMP/lane-c.txt"`
Expected: only the six rules above. A warning of any other rule was left by an earlier wave: fix it with the Global Constraints recipe for its rule and name it in the report.

- [ ] **Step 2: Repair the doc comments**

- `CS1573` (19): `Graphics/IDrawingContext.cs`: `DrawText` (`text`, `fontFamily`, `fontSize`, `fontStyle`, `color`, `x`, `y`, `w`, `h`), `MeasureText` (`text`, `fontFamily`, `fontSize`, `fontStyle`, `maxWidth`), `StrokePath` (`path`, `color`, `thickness`); `Graphics/Direct2D/D2DRenderTargetManager.cs` constructor (`hwnd`); `Core/PopupCaptureArbiter.Register` (`handle`). Add the missing `<param>` lines in parameter order, beside the ones already there.
- `CS0419` (9): the cref `DrawImageData` (in `IDrawingContext.cs` twice, `Direct2D/Direct2DDrawingContext.cs`) and `IDrawingContext.DrawImageData` (in `DibConverter.cs`, `ImageDecoder.cs`, `ImageFit.cs`, `ImageSource.cs`, `OffscreenRenderer.cs` twice) names several overloads. Write the overload each sentence means with its parameter list, taken from the declarations in `IDrawingContext.cs`.
- `CS1734` (2): `Graphics/ControlRasterizer.cs`, `<paramref name="size"/>` on the type's summary, twice: `<c>size</c>`.
- `CS1574` (1): `Theming/ThemeStateJsonContext.cs`, cref `UseStringEnumConverter`: write `<c>UseStringEnumConverter</c>` (it is a property of `JsonSourceGenerationOptionsAttribute`, which a cref here does not resolve).

- [ ] **Step 3: Apply the two code recipes**

- `CA1859` (2) in `Dialogs/FileBrowserView.cs`: change each private declaration to the type its warning names.
- Private `CA1822` (2): `Dialogs/` (one helper) and `Graphics/Direct2D/Direct2DDrawingContext.UpsampleStep` (`private static unsafe bool`). Re-run the count until no `CA1822` is left.

- [ ] **Step 4: Check the lane, build and test**

Run: `COUNT --except Controls/ Automation/ AutomationApp/ | tail -1` — expected `total: 0`.
Run: `LBUILD` — expected: prints nothing. Run: `LTEST` — expected `failed: 0`.

- [ ] **Step 5: Format and commit**

```bash
: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"
git add -A src/Darkraise.Win32UI
git commit -m "docs(win32ui): repair graphics doc comments"
```

---

### Task 22: Strict switch, CHANGELOG and docs

**Files:**
- Modify: `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` (the first `PropertyGroup`)
- Modify: `CHANGELOG.md` (`## [Unreleased]`, its `### Changed` and `### Fixed` subsections)
- Modify: `CLAUDE.md` (two lines)

**Interfaces:**
- Consumes: C1, C3, C5 (`L/static-members.md`); the merged tree of Tasks 13 to 21.
- Produces: the strict build of spec §3.1.

**Items:** 27

**Depends on:** Task 19, Task 20, Task 21

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Recount the merged tree**

Run from `FW`: `COUNT | tail -12`
Expected: `total: 0`. A warning left over from the merge of the lanes is fixed here with the Global Constraints recipe for its rule, then `COUNT` again.

- [ ] **Step 2: Flip the switch**

In `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` (Edit tool), directly below `<NoWarn>$(NoWarn);CS1591</NoWarn>`:

```xml
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
```

`GenerateDocumentationFile` and `NoWarn CS1591` stay.

- [ ] **Step 3: Build strict**

Run: `timeout 900 dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj --no-incremental --nologo -v q 2>&1 | grep -E ": (error|warning) " | grep -c "Darkraise[.]Win32UI[.]csproj[]]"; echo "exit ${PIPESTATUS[0]}"; dotnet build-server shutdown`
Expected: `0` and `exit 0`.
Run: `BUILD` — expected `errors: 0`.

- [ ] **Step 4: Write the CHANGELOG**

In `CHANGELOG.md` (Edit tool), under `## [Unreleased]`, in `### Changed`, directly below the bullet that starts ``- `Darkraise` (core) builds with `TreatWarningsAsErrors` ``, add:

```markdown
- `Darkraise.Win32UI` builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`, with no rule
  turned off and one suppression (`CA5350` on Cloudinary's SHA-1 request signature).
- **Breaking:** `Darkraise.Win32UI` public names changed so that every naming rule passes.
  - `Darkraise.Win32UI.Controls`: `Single` is `One` in `ListSelectionMode`, `CalendarSelectionMode`,
    `TreeSelectionMode` and `DataGridSelectionMode` (also in `.draml` markup: `SelectionMode="One"`);
    `MouseWheelEventArgs` is `MouseWheelInput`; `IconKind.Pointer` is `PointerHand`; the layout primitive
    `Stack` is `StackPanel` (`View.Stack` and the markup element `<Stack>` keep their names).
  - `IconKind` loses 14 deprecated alias members; use the member that draws the same icon: `ArrowDownAZ`,
    `ArrowDownZA`, `ArrowUpAZ`, `ArrowUpZA`, `Axis3d`, `FileAxis3d`, `Grid2x2`, `Grid2x2Check`, `Grid2x2Plus`,
    `Grid2x2X`, `Grid3x3`, `Move3d`, `Rotate3d`, `Scale3d` (dropped: `ArrowDownAz`, `ArrowDownZa`, `ArrowUpAz`,
    `ArrowUpZa`, `Axis3D`, `FileAxis3D`, `Grid2X2`, `Grid2X2Check`, `Grid2X2Plus`, `Grid2X2X`, `Grid3X3`,
    `Move3D`, `Rotate3D`, `Scale3D`).
  - `Darkraise.Win32UI.Controls.CodeHighlighting`, `.Symbols` and `Darkraise.Win32UI.Theming`:
    `TokenKind.String`, `SyntaxTheme.String` and `SyntaxTokens.String` are `StringLiteral`; `SymbolKind.Object`
    is `ObjectLiteral`; `LexerCursor.Pos`, `TokenizerState.Context` and `TokenizerState.Data` are properties.
  - `Darkraise.Win32UI.Draml`: `DramlSetter.Int`, `Double` and `String` are `WholeNumber`, `Number` and `Text`.
  - `Darkraise.Win32UI.Automation`: `CaptureFlags`, `AutotextFlags` and `FindWindowFlags` are `CaptureOptions`,
    `AutotextOptions` and `FindWindowOptions`; `WindowTriggerEvent.ActiveNew` and `VisibleNew` are
    `ActiveCreated` and `VisibleCreated`; `Mouse.ClickEx` is `ClickWith`; `FileWatchEventArgs` and
    `WinEventArgs` are `FileWatchChange` and `WinEventInfo`; `AutotextPostfix.Char` is `Character`;
    `KeyCode.Decimal` is `NumPadDecimal` (the key name `"Decimal"` still parses); `OsVersion.MinWin10_1607`,
    `MinWin10_1809`, `MinWin10_1903`, `MinWin11_22H2`, `MinWin11_23H2` and `MinWin11_24H2` are `MinWin10V1607`,
    `MinWin10V1809`, `MinWin10V1903`, `MinWin11V22H2`, `MinWin11V23H2` and `MinWin11V24H2`.
  - `Darkraise.Win32UI.AutomationApp`: `IImagesCollection`, `IResolutionBasedCollection<T>` and
    `ResolutionBasedCollection<T>` are `IImageMap`, `IResolutionMap<T>` and `ResolutionMap<T>`; `IScript.Exit`,
    `Resume` and `Stop` are `ExitScript`, `ResumeScript` and `StopScript`; the `ResolutionKeys` constants start
    with `R` instead of an underscore (`R1920x1080`); the protected fields `ApplicationScriptBase.Initialized`,
    `ScriptBase.Options`, `ScriptBase.IsFirstRun` and `AutomationApplicationBase.DefaultEngine` are properties.
  - `PaintEventArgs`, `TreeDragEventArgs`, `TreeNodeRenameEventArgs`, `TabClosingEventArgs`,
    `WindowClosingEventArgs`, `DialogClosingEventArgs` and `TriggerEventArgs` derive from `System.EventArgs`.
  - `ThemeRenderer` is a static class: call `ThemeRenderer.DrawText(...)`. `ThemeRenderer.Instance`, the
    protected `Control.Renderer` and the `Renderer` property of `TreeViewItemContext`, `TabStripRenderContext`,
    `TabMeasureContext`, `DataGridHeaderPaintContext` and `DataGridCellPaintContext` are removed, and
    `TabGlyphLayout.PaintHeaderContent` no longer takes a `renderer` argument.
  - Members that read no instance state are static, so they are reached through the type: `Control.Tokens`,
    and on `ThemeTokens` `SelectionFillFor`, `SubtleForegroundFor`, `DisabledOpacity`, `ReadOnlyOpacity`,
    `FocusHaloAlpha`, `FocusHaloWidth`, `FormLabelGap`, `ScrimOwnerDim`, `ScrimModalBackdrop`,
    `ScrimMediaHover`, `ScrimMediaRest`, `MotionMicroMs`, `MotionStateMs`, `MotionOpenMs`,
    `MotionExpressiveMs`, `MotionLargeMs`, `HoverOutMs`, `MotionExitFactor`, `RadiusPill` and `FontFamilyMono`
    (`ThemeTokens.MotionMicroMs`).
- `AlertDialog.ConfirmText` and `CancelText` override `ModalDialog`'s properties instead of hiding them, so a
  text set through a `ModalDialog` reference reaches the buttons. Their declared type is `string?`; they never
  return null, and a null assigned to them becomes the default text.
- `DarkraiseApplication`, `ScriptBase` and `ContextMenu` implement `IDisposable` (`Dispose()` and a protected
  virtual `Dispose(bool)`), releasing the cancellation source, triggers and popup they own.
- `ArrayBuilder` (internal) throws `ArgumentOutOfRangeException` instead of `IndexOutOfRangeException`.
- `ScreenCapture` returns an empty image, and `ImageLoader.LoadFromFile` throws, when the native call that reads
  the pixels or the size fails, instead of returning an all-zero image.
```

Then, from `L/static-members.md`, append to the last sub-bullet of the Breaking entry one sentence that names the other members made static whose line starts with `public` or `protected` (leave the `internal` lines out), in the form ``Also static: `ListBoxItemContext.DrawIcon` and `TreeViewItemContext.DrawIcon` (the overload with a colour), `Control.ResolveColor`, ...``, wrapped like the lines around it.

In `### Fixed`, at the top, add:

```markdown
- Win32UI reads machine-facing text culture-invariant: registry values through `RegistryHelper.GetValue<T>`,
  numbers bound from `.draml` markup, script log file names, coordinates and OCR pattern prefixes.
- `RegistryHelper.GetValue<T>` no longer calls itself without end (a stack overflow on every call).
- A window title, an input dialog's text and a dropped or copied file path are read at the length the system
  reports for the second read, instead of a string padded with NUL characters when that read fails or the text
  shrank.
- `GetModuleHandleW` is declared with Unicode marshaling in the automation interop; the unused
  `WinApi.FindWindowEx` declaration is removed.
```

- [ ] **Step 5: Update CLAUDE.md**

Two edits (Edit tool):
- In "Win32UI Contracts", the line that starts ``- `Stack`/`Inline.Wrap` is a no-op`` becomes ``- `StackPanel`/`Inline.Wrap` is a no-op; real wrapping is `WrapPanel` (`FlowLayout`).``
- In "Project Configuration", directly below the `AllowUnsafeBlocks` bullet, add: ``- **`TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`** in `Darkraise`, `Darkraise.Win32UI`, the imaging projects and the Imaging editor; count what a change adds with `tools/warnings.sh core|win32ui`.``

- [ ] **Step 6: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A src
git commit -m "chore(win32ui): build Win32UI strict"
git add CHANGELOG.md CLAUDE.md
git commit -m "docs(changelog): record strict Win32UI build"
```

---

### Task 23: Acceptance run

**Files:**
- No source file. Writes `L/acceptance.md` and `L/captures-after/` (git-ignored).

**Interfaces:**
- Consumes: C1, C5 (`L/baseline.md`, `L/captures-before/`, `L/app-sequence.sh`); Task 22's commits.
- Produces: the spec's §8 acceptance evidence in `L/acceptance.md`.

**Items:** 27

**Depends on:** Task 22

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

Every command runs from `FW` unless it says otherwise. A step whose expectation is not met: stop BLOCKED with the output; this task changes no source.

- [ ] **Step 1: Item 1, the strict build**

Run: `COUNT | tail -1` — expected `total: 0`.
Run: `timeout 900 dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj --no-incremental --nologo -v q 2>&1 | grep -E ": (error|warning) " | grep -c "Darkraise[.]Win32UI[.]csproj[]]"; echo "exit ${PIPESTATUS[0]}"; dotnet build-server shutdown` — expected `0` and `exit 0`.

- [ ] **Step 2: Item 2, the solution and the editor's Release build**

Run: `BUILD` — expected `errors: 0`.
Run: `timeout 900 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release --no-incremental --nologo -v q 2>&1 | grep -E ": warning " | grep -c "Darkraise[.]Win32UI[.]csproj[]]"; dotnet build-server shutdown` — expected `0` (the baseline was above 0).

- [ ] **Step 3: Item 3, the four suites**

Start `bash tools/test.sh --project all` as a background Bash task with a 3600000 ms timeout and wait for it with the Monitor tool.
Expected: `core: passed`, `win32ui: passed`, `imaging: passed`, `editor: passed`; the Win32UI total is the baseline's plus the tests this plan added.

- [ ] **Step 4: Item 4, darkfoto**

Run: `DFBUILD` — expected: prints nothing.
Run `timeout 7200 bash "$L/app-sequence.sh" > "$L/acceptance-darkfoto.txt" 2>&1` (with `L` defined) as a background Bash task waited for with the Monitor tool, then `dotnet build-server shutdown` in `DF`.
Expected: each namespace's `total:` and `failed:` lines equal the baseline's in `L/baseline.md`. A known flake (`Darkfoto.App.Tests.Desktop` when Windows refuses the foreground, `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load) is rerun alone with `timeout 1800 C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace <ns>`, and the alone-run's lines are the ones compared.

- [ ] **Step 5: Item 5, the suppressions**

```bash
cd C:/Repositories/Personal/darkraise-framework
rg -c "\[SuppressMessage\(" src/Darkraise.Win32UI | awk -F: '{ s += $NF } END { print "SuppressMessage " s }'
rg -c "UnconditionalSuppressMessage" src/Darkraise.Win32UI | awk -F: '{ s += $NF } END { print "Unconditional " s }'
rg -n "#pragma warning disable" src/Darkraise.Win32UI
```

Expected: `SuppressMessage 1`, `Unconditional 7`, and three `#pragma` lines: two `DRUI020` directives in `Controls/NodeGraph/IEdgeRouter.cs` and one line of prose in `Theming/ThemeExemptAttribute.cs`.

- [ ] **Step 6: Item 6, the named tests**

Run: `rg -l "ConfirmAndCancelText_SetThroughAModalDialogReference_ReachTheButtons|Indexer_PastTheEnd_ThrowsArgumentOutOfRange|BindableDouble_TextValue_IsReadCultureInvariant|GetValue_NumberStoredAsText_IsReadCultureInvariant|\"Decimal\", ModifierKeys.None, KeyCode.NumPadDecimal|class DramlDemoPagesParseTests" tests/Darkraise.Win32UI.Tests | wc -l`
Expected: `6`. They ran in Step 3.

- [ ] **Step 7: Item 7, the captures**

Run: `bash tools/capture.sh --mode dark,light --out "$L/captures-after" AlertDialog Dialog ContextMenu DataGrid TreeView TabControl Calendar Stack`
Expected: `captured 16 page(s):`. Open each PNG and its counterpart in `L/captures-before/` with the Read tool, pair by pair, and compare: the pages look the same (text position and weight, dividers, icons, the alert's two buttons). Name any visible difference in the report with the file names.

- [ ] **Step 8: Record and reap**

Write `L/acceptance.md` with the output lines of Steps 1 to 7, each under a heading that names spec §8 items 1 to 7, and both repositories' `git rev-parse --short HEAD`.
Run: `dotnet build-server shutdown; pwsh -NoProfile -File tools/orphans.ps1`
Expected: no process this plan started is listed (one started before the plan, such as the owner's own app, may be).
