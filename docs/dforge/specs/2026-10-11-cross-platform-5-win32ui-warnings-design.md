# Cross-platform spec 5 — Win32UI builds strict

**Execution strategy:** parallel — after a serial rename phase, three folder lanes share no file and consume only the
rename commit (§6).

**Written 2026-10-11**, from a read of darkraise-framework at `a0c34528` (`master`; `src/` identical to `51667a2b`),
darkfoto at `main` and darkraise-modder at `master`. Designed in conversation with the owner, who ruled on every open
question and approved each section before this draft was written.

**Revised the same day, after an adversarial review** (Fable) that checked every claim against the code, darkfoto and
the modder (`docs/superpowers/notes/2026-10-11-cross-platform-5-fable-review.md`): two majors, nine minors, nine nits;
§11 records what changed.

**Why.** Spec 4 (`2026-10-09-cross-platform-4-portable-imaging-design.md`, ruling 9) moves the engine's WIC and
DirectWrite code into `Darkraise.Win32UI` in plan 4c. That code builds with `TreatWarningsAsErrors` and
`AnalysisLevel=latest-recommended`; Win32UI sets neither, so the move would lose the strict build. This spec makes
Win32UI strict first, as spec 2 did for core.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`, row 27.

## 1. Owner rulings (2026-10-11)

1. **Fix every warning; public renames are allowed.** 2.0.0 is unreleased, so the breaks are taken now. No rule is
   turned off: every naming warning is fixed by a rename (§4), even where the old name was a domain word.
2. **Correct latent bugs** where a fix changes behaviour, each with a test (§3.3, §3.4).
3. **Renames first, then lanes:** a serial phase does every public rename and every change to a signature another
   folder calls; three folder lanes then fix the file-local warnings in parallel; a final serial task flips the
   switch (§6).

## 2. What is there

Measured 2026-10-11 (SDK 10.0.401, Debug): building `src/Darkraise.Win32UI` with `AnalysisLevel=latest-recommended` raises
**446 distinct warnings in 170 files, 34 rules**. The full list, one line per warning, is
`docs/superpowers/notes/2026-10-11-cross-platform-5-warning-inventory.txt`.

| Group | Rules | Count |
|---|---|---|
| Naming (§4) | `CA1707` 13, `CA1708` 14, `CA1711` 20, `CA1716` 3, `CA1720` 14, `CA1051` 7, `CA1725` 19 | 90 |
| Static members | `CA1822` (28 public, 2 protected, 6 internal, 23 private) | 59 |
| Concrete types, initialisers, throw helpers, set guards | `CA1859` 60, `CA1805` 5, `CA1512` 3, `CA1868` 2, `CA1854`, `CA2263`, `CA2208` | 73 |
| Ignored Win32 results | `CA1806` | 60 |
| Pointer-size conversions | `CA2020` (13 in `Controls/Window.cs`) | 35 |
| Documentation comments | `CS1573` 29, `CS1574` 18, `CS0419` 12, `CS1734` 8 | 67 |
| Culture | `CA1305` 25, `CA1304` 10, `CA1310` 7, `CA1311` 1 | 43 |
| Hidden members | `CS0108` 6, `CS0114` 2 | 8 |
| The rest | `CA1001` 3, `CA2101` 3, `CA5350`, `CA2201`, `CA1069`, `CS8602`, `CS8603` | 11 |

By folder: `Controls` 198, `Automation` 75, `Layout` 52, `Graphics` 49, `AutomationApp` 32, `Theming` 22, `Core` 6,
`Draml` 5, `Dialogs` 3, `Application` 3, `Mvvm` 1.

Win32UI today sets `GenerateDocumentationFile` and `NoWarn CS1591`; the root `.editorconfig` pins `DRUI020` at error.
Its suppressions are 7 `[UnconditionalSuppressMessage]` trimming attributes and 2 `#pragma warning disable DRUI020`
directives (`Controls/NodeGraph/IEdgeRouter.cs`); there is no `[SuppressMessage]`.

`Graphics/ThemeRenderer.cs` holds no instance state (only `static Instance`); every control reaches it through the
protected `Control.Renderer`, and other code through `ThemeRenderer.Instance`.

**Consumers.** Inside the framework: `Darkraise.Imaging.Editor` (strict; it uses `Stack` as a base type and in crefs,
`MouseWheelEventArgs`, `ThemeRenderer.Instance` and token values, and it counts Win32UI's warnings in its build
output today, spec 3 amendment A3), the Win32UI test project, seven samples, and the `.draml` markup (compiled by the
DRUI generator, or parsed at runtime by `Draml/DramlSetter.cs`). Outside: darkfoto (`Darkfoto.App`,
`Darkfoto.Benchmarks`, `Darkfoto.GuiVerify`; strict through its `Directory.Build.props`) and the modder
(`DarkraiseModder`, not strict; `Darkraise.RScript.Win32UI`, strict). No markup and no persisted data outside the
framework names a renamed member: the node-graph JSON enums are not renamed, neither repository holds a `.draml`
file, and nothing outside the framework parses `IconKind` or `KeyCode` by name.

## 3. The switch, the tool, and the fixes that keep names

### 3.1 The switch

`src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` gains `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` and
`<AnalysisLevel>latest-recommended</AnalysisLevel>`. `GenerateDocumentationFile` and `NoWarn CS1591` stay. No
`.editorconfig` opt-out is added. Out of scope: the warnings of the Win32UI test project, the samples and
`Darkraise.Win32UI.Generators` (3 `CA1861`, which appear only when `AnalysisLevel` is passed on the command line,
because a global property reaches referenced projects; a property in Win32UI's project file does not).

### 3.2 The tool

`tools/core-warnings.sh` becomes `tools/warnings.sh <core|win32ui> [--except] [path prefixes]`: the same strict,
non-incremental Debug count of distinct warnings, for either project, with prefixes relative to that project's
folder. It keeps only warnings whose path lies under `src/<project>/`: the command-line `AnalysisLevel` property also
reaches referenced projects (`Darkraise.Win32UI.Generators`), whose warnings are out of scope. The rename fixes
register row 64: `--except` with no prefixes is an error, and `-h` prints the script's own header comment instead of
a hard-coded line range.

### 3.3 Fix rules by group

- **Mechanical, no behaviour change.** `CA1859`, `CA1805`, `CA1512`, `CA1868`, `CA1854`, `CA2263`, `CA2208`; the
  documentation-comment repairs; private `CA1822` sites made `static`. A cref that names a member the rename phase
  changes is written against the renamed member, in the rename phase.
- **Pointer-size conversions (`CA2020`).** The analyzer fires on an `IntPtr` operand in any unchecked context, so
  `unchecked(...)` does not silence it. The operand is declared with the `nint`/`nuint` alias instead (parameters,
  locals, P/Invoke returns), or, where the declaration cannot change, converted through `long`
  (`(int)(long)wParam`). `checked(...)` is not used: it would start throwing on a 64-bit `wParam`/`lParam`. The
  converted values are unchanged.
- **Culture.** As spec 2 §4.2: text a machine reads (files, protocol and Win32 strings, keys, comparisons, sort orders,
  timestamps) uses `CultureInfo.InvariantCulture` or `StringComparison.Ordinal`; text a person reads uses
  `CultureInfo.CurrentCulture`. The plan classifies every site. A site whose output changes under `de-DE` gets a test
  that runs it under `de-DE` and asserts the invariant output.
- **Ignored Win32 results (`CA1806`).** Each site either discards the result explicitly (`_ = ...`) where a failure
  is harmless and today's behaviour is already right, or handles the failure where today it yields a wrong value
  (for example a buffer read after a failed call). The plan classifies every site; a handled failure is a latent-bug
  fix with a test where a test can provoke it, and a CHANGELOG line.
- **Hidden members (`CS0108`, `CS0114`).** `AlertDialog.ConfirmText` and `CancelText` (non-virtual `string`) hide
  `ModalDialog`'s virtual `string?` properties of the same names (`ModalDialog.cs:538,542`, read at :558-574). The
  plan establishes which property `ModalDialog`'s own code reads for an `AlertDialog`; `AlertDialog` then overrides
  both with the base's `string?` type (an override with `string` raises a nullability-mismatch warning, an error under
  the switch), its getters still never return null and carry `[NotNull]` so a reader through an `AlertDialog`
  reference keeps a non-null type, and a test sets the text through a `ModalDialog` reference and sees it on the
  button. The `VkReturn` constants in `TextBox` and `ResizableHandle`
  are deleted in favour of `Control.VkReturn`. A non-public member that hides another is renamed: `Toast.Margin`
  (an internal inset constant), `CodeDisplay`'s private `CaptureMouse` and `ReleaseMouseCapture` (or they call the
  inherited public ones, when the bodies match), and `Control`'s internal `Transition` (the `TransitionEngine`),
  which `Carousel`'s public `Transition` hides.
- **Disposal (`CA1001`).** None of `DarkraiseApplication`, `ScriptBase` and `ContextMenu` implements `IDisposable`
  today, and all three are public, non-sealed and subclassed by consumers. Each implements the standard pattern:
  `public void Dispose()` calling `protected virtual void Dispose(bool disposing)` and `GC.SuppressFinalize(this)`,
  disposing the field it owns (`DarkraiseApplication._settingsSaveCts`, which it cancels today but never disposes;
  `ScriptBase._interruptionTokenSource` and `_triggers`; `ContextMenu._popup`). Additive public API.
- **The rest.** `ArrayBuilder` throws `ArgumentOutOfRangeException` instead of the runtime-reserved
  `IndexOutOfRangeException` (`CA2201`, a behaviour change with a test). The three P/Invoke declarations flagged by
  `CA2101` marshal strings as ANSI into wide (`W`) entry points, harmless today only because every caller passes
  `null`: `Automation/Dialog/InputDialogHelper.cs` and `Automation/Interop/NativeMethods.Kernel32.cs`
  (`GetModuleHandleW`) gain `CharSet = CharSet.Unicode` with the entry point unchanged, a latent-bug fix; the unused
  `WinApi.FindWindowEx` (`FindWindowExW`, no caller) is deleted. In the `[Flags]` enum `WinApi.TFFlags`, `LEFT` is
  written `LEFT = TOP` (`CA1069` accepts a member assigned from a prior one; a split would break `TOP | LEFT`). The
  two nullable warnings
  (`Card.cs`, `GraphZoomControls.cs`) are fixed by handling the null, not by `!`, unless an invariant holds, which a
  one-line comment then names.

### 3.4 The one suppression

`[SuppressMessage("Security", "CA5350", Justification = ...)]` on `CloudinaryUploader.GenerateSignature`: Cloudinary's
upload API signs requests with SHA-1 unless the account is configured otherwise, so the algorithm is the remote
service's, not a choice. No other suppression and no `#pragma warning disable` is added.

## 4. The rename catalogue

Public API. The compiler lists every C# caller; the rename phase (§6) updates them in the framework (the Imaging
editor included), its samples and tests, and darkfoto. Runtime-parsed markup is not compiled and is updated by hand
(see the rules below the table).

| Rule | Old | New |
|---|---|---|
| CA1707 | `ResolutionKeys._2560x1440`, `_1920x1080`, `_1600x900`, `_1366x768`, `_1280x720`, `_1024x768`, `_800x600` | `R2560x1440`, `R1920x1080`, `R1600x900`, `R1366x768`, `R1280x720`, `R1024x768`, `R800x600` |
| CA1707 | `OsVersion.MinWin10_1607`, `MinWin10_1809`, `MinWin10_1903`, `MinWin11_22H2`, `MinWin11_23H2`, `MinWin11_24H2` | `MinWin10V1607`, `MinWin10V1809`, `MinWin10V1903`, `MinWin11V22H2`, `MinWin11V23H2`, `MinWin11V24H2` |
| CA1708 | 14 `IconKind` pairs that differ only by case | keep the member named from Lucide's canonical icon name and drop the one named from its deprecated alias (`grid-2x2` is canonical, `grid-2-x-2` its alias; likewise `axis-3d`/`axis-3-d`, `arrow-down-a-z`/`arrow-down-az`). Kept: `ArrowDownAZ`, `ArrowDownZA`, `ArrowUpAZ`, `ArrowUpZA`, `Axis3d`, `FileAxis3d`, `Grid2x2`, `Grid2x2Check`, `Grid2x2Plus`, `Grid2x2X`, `Grid3x3`, `Move3d`, `Rotate3d`, `Scale3d`. Dropped: `ArrowDownAz`, `ArrowDownZa`, `ArrowUpAz`, `ArrowUpZa`, `Axis3D`, `FileAxis3D`, `Grid2X2`, `Grid2X2Check`, `Grid2X2Plus`, `Grid2X2X`, `Grid3X3`, `Move3D`, `Rotate3D`, `Scale3D`. A caller of a dropped member moves to the kept one, which draws the same icon |
| CA1711 | `IImagesCollection`, `IResolutionBasedCollection<T>`, `ResolutionBasedCollection<T>` | `IImageMap`, `IResolutionMap<T>`, `ResolutionMap<T>` |
| CA1711 | `CaptureFlags`, `AutotextFlags`, `FindWindowFlags` | `CaptureOptions`, `AutotextOptions`, `FindWindowOptions` |
| CA1711 | `WindowTriggerEvent.ActiveNew`, `VisibleNew`; `Mouse.ClickEx` | `ActiveCreated`, `VisibleCreated`; `ClickWith` |
| CA1711 | `Stack` (the layout primitive in `Controls/LayoutPrimitives`) | `StackPanel`, beside `WrapPanel` and `DockPanel`; the `View.Stack` builder method and the markup element `<Stack>` keep their names and map to `StackPanel` |
| CA1711 | the classes `PaintEventArgs`, `TreeDragEventArgs`, `TabClosingEventArgs`, `TreeNodeRenameEventArgs`, `WindowClosingEventArgs`, `DialogClosingEventArgs`, `TriggerEventArgs` | derive from `System.EventArgs`; names unchanged (`DialogClosingEventArgs` already derives from `WindowClosingEventArgs`, so one base edit covers both) |
| CA1711 | the records `FileWatchEventArgs`, `WinEventArgs`; the record struct `MouseWheelEventArgs` | `FileWatchChange`, `WinEventInfo`, `MouseWheelInput` (a record cannot derive from `EventArgs`) |
| CA1716 | `IScript.Exit`, `Resume`, `Stop` and their implementations | `ExitScript`, `ResumeScript`, `StopScript` |
| CA1720 | `Single` in `ListSelectionMode`, `CalendarSelectionMode`, `TreeSelectionMode`, `DataGridSelectionMode` | `One` |
| CA1720 | `KeyCode.Decimal`, `AutotextPostfix.Char`, `IconKind.Pointer`, `SymbolKind.Object` | `NumPadDecimal`, `Character`, `PointerHand`, `ObjectLiteral` |
| CA1720 | `SyntaxTokens.String`, `SyntaxTheme.String`, `TokenKind.String` | `StringLiteral` |
| CA1720 | `DramlSetter.Int`, `Double`, `String` | `WholeNumber`, `Number`, `Text` |
| CA1051 | the protected fields `ApplicationScriptBase.Initialized`, `ScriptBase.Options`, `ScriptBase.IsFirstRun`, `AutomationApplicationBase.DefaultEngine`; the public fields `LexerCursor.Pos`, `TokenizerState.Context`, `TokenizerState.Data` | auto-properties of the same names |
| CA1725 | 19 override parameters (`area` in `OnPaintContent`/`OnPaintForeground`, ...) | the name the base declares (`contentArea`, ...) |
| CA1822 | the 36 public, protected and internal members that use no instance data, among them 20 `ThemeTokens` values (`MotionMicroMs`, `DisabledOpacity`, `RadiusPill`, `FontFamilyMono`, ...), `Control.Tokens`, `ThemeRenderer.MeasureText` and the internal `BusySpinner.Start`/`Stop` | `static`; callers write `ThemeTokens.MotionMicroMs` |
| CA1822 | `ThemeRenderer`, which holds no instance state: once its private `Tokens` is static, all eight public methods (`DrawSurface`, `DrawText`, the `MeasureText` overloads, ...) use no instance data | `public static class ThemeRenderer`; `ThemeRenderer.Instance` and the protected `Control.Renderer` are deleted (a property cannot have a static class's type); about 141 `Renderer.X(` calls in `src/`, 13 in samples and tests, and 27 `ThemeRenderer.Instance.X(` calls (the Imaging editor, the modder and darkfoto's GuiVerify among them) become `ThemeRenderer.X(` |

Rules for the renames:

- **Markup follows the C# names; its element names do not change.** Enum values in `.draml` files are parsed at
  runtime by `DramlSetter.Enum<TEnum>` (`Draml/DramlSetter.cs:54`, case-sensitive), so a missed `"Single"` throws
  `FormatException` when the page opens, with no compile error. The two known sites,
  `samples/Darkraise.Win32UIDramlDemo/Pages/Selection.draml` and `DateTime.draml`, become `"One"`, and a test loads
  every DramlDemo page so a missed value fails a test. The markup element `<Stack>` keeps its name and maps to
  `StackPanel` in both readers: the generator's emit table (`DramlEmitSchema.cs:48`, `{LP}.Stack`) and the runtime
  registry (`Draml/DramlRegistry.cs:131`). `DruiSchema.xsd` names no renamed value. The `DramlSetter` factory renames
  reach C# only: `Draml/DramlRegistry*.cs`, `samples/Darkraise.Win32UIDramlShowcase/CustomElements.cs`,
  `samples/Darkraise.Win32UIDemo/Demos/DramlDemos.cs` and `tests/Darkraise.Win32UI.Tests/DramlTests.cs`.
- **Icons are edited in Win32UI's own file.** `src/Darkraise.Win32UI/Controls/IconKind.cs` (and its path-data
  switch) was derived by hand from the WpfEx output of `tools/generate-icons.mjs`, which writes the WpfEx namespace
  and reads only SVG file names. The rename phase drops the 14 alias members and renames `Pointer` in Win32UI's files
  directly; the generator and `Darkraise.WpfEx`'s icons (same pairs, not strict) are left as they are.
- **The key-name parser keeps the old name.** `Keyboard.BuildKeyNameMap` gains `"Decimal"` for `NumPadDecimal`,
  because key names come from users' scripts and `ParseKeyName` otherwise falls through to `Enum.TryParse`; a test
  pins it.
- **The static changes cascade, and the count is redone.** Once `Control.Tokens` is static and `Control.Renderer` is
  gone, a control helper whose only instance access was `Tokens` or `Renderer` raises a new `CA1822`. The rename phase
  fixes every new public, protected and internal one, then re-counts with `tools/warnings.sh`; the lane table (§6) is
  re-counted on that commit. A `ThemeTokens` value or other member that a subclass or a theme is meant to vary, so
  that making it static would change behaviour, stops the rename phase and goes to the owner instead.
- Each renamed or re-typed public member gets a one-line XML summary if it lacks one.

## 5. Behaviour changes and the CHANGELOG

`CHANGELOG.md`'s 2.0.0 entry gains:

- one **Breaking** item listing every rename in §4 (old and new name, grouped by namespace), the 14 dropped
  `IconKind` aliases with their replacements, the seven `*EventArgs` classes gaining a base class, the `static`
  members, `ThemeRenderer` becoming a static class, and the removal of `ThemeRenderer.Instance` and
  `Control.Renderer`;
- **Changed** items for each behaviour change: culture-invariant machine-facing text, each handled Win32 failure,
  the `AlertDialog` text fix (and its `string?` property type), `ArrayBuilder`'s exception type, Unicode marshaling on
  the two P/Invokes, `IDisposable` on three types.

## 6. Order and lanes

1. **Setup (serial).** `tools/warnings.sh` (§3.2). Baselines: the warning inventory re-counted on the plan's base
   commit, the four suites (`tools/test.sh --project all`), the whole-solution build, and darkfoto's App suite.
2. **Rename phase (serial, a few tasks by area).** Every §4 rename, `ThemeRenderer` going static included; every
   public, protected and internal `CA1822` site, and every one the static changes create (§4); the hidden-member
   fixes (§3.3). 134 warnings at the start, more once the cascade appears. Each task updates every caller in the
   framework (the strict Imaging editor included), its samples, tests and markup, and on the darkfoto branch, then
   builds the whole solution and runs the suites it touches, `tools/test.sh --project editor` whenever the editor
   changed. The phase ends by re-counting with `tools/warnings.sh win32ui`: no warning of a rename-phase rule remains,
   and the lane counts are recorded.
3. **Lanes (parallel),** each in its own git worktree off the rename phase's last commit, created by the controller
   (the Agent tool's worktree option starts from the remote default branch, far behind local `master`). A lane owns
   its folders under `src/Darkraise.Win32UI` and may add new test files in the folders of
   `tests/Darkraise.Win32UI.Tests/` that mirror its own (`Controls/`, `Automation/`, ...); it edits no other file. Counts are estimates from the inventory, re-counted on the rename phase's last commit (the
   static cascade moves some private `CA1822` sites into the rename phase and may add others):

   | Lane | Folders | Warnings |
   |---|---|---|
   | A | `Controls/**` | 125 |
   | B | `Automation/**`, `AutomationApp/**` | 73 |
   | C | everything else: `Layout`, `Graphics`, `Theming`, `Core`, `Draml`, `Dialogs`, `Application`, `Mvvm` | 114 |

   A lane is done when `tools/warnings.sh win32ui <its folders>` reports zero and the Win32UI suite passes. A lane
   does not edit `CHANGELOG.md`, the project file or `.editorconfig`; it lists its CHANGELOG lines in its report.
   csharpier skips git-ignored `.worktrees/` (register row 73): a lane formats with an empty `--ignore-path`.
4. **Final (serial),** after the lanes merge into the spec branch: re-run `tools/warnings.sh win32ui` on the merged
   tree and fix any fallout, flip the §3.1 switch, write the §5 CHANGELOG entries, capture the changed pages, and run
   acceptance (§8).

## 7. Consumers

- **darkfoto.** An in-place branch in the darkfoto repository (never a worktree: it builds against the framework's
  path), updated in the rename phase, merged together with the framework branch, as in spec 1 and plan 4a. darkfoto
  `main` does not build against the merged framework until then. Known sites: `ListSelectionMode.Single`
  (`src/Darkfoto.App/Shell/Dialogs/PreferencesDialog.View.cs`) and `ThemeRenderer.Instance`
  (`tests/Darkfoto.GuiVerify/LayoutRules.cs`); the compiler finds the rest.
- **The modder.** `DarkraiseModder` and the strict `Darkraise.RScript.Win32UI` follow the renames in a modder-repo
  session, merged in the same window: register row 86. Known sites: `MouseWheelEventArgs` overrides
  (`ZoomableImageView.cs`, `FilmstripTimeline.cs`, `ViewerWheelTest.cs`), `ListSelectionMode.Single`
  (`ScrDocument.cs`), `SymbolKind.Object` (`SrConfigSymbolProvider.cs`, `QuickOpenTest.cs`), `TokenKind.String`
  (`ScriptEditTest.cs`), `IconKind.Grid2X2`/`Grid3X3` (`FilmstripPanel.cs`, `FilmstripCommandTest.cs`, and
  `RScriptWorkspace.cs` in the strict RScript project), `ThemeRenderer.Instance` (`HangarTitleBar.cs`,
  `ScriptFieldEditors.cs`, `ScriptCardMetrics.cs`, `ScriptEditTest.cs`), token values read through an instance
  (`AssetTreeView.cs`, `QuestRichText.cs`, `TranslationTabView.Grid.cs`), and `IScript.Exit`/`Resume`/`Stop`
  implementations if any.
- **Samples** are updated in the rename phase; a visual change in them is captured (§8 item 7).

## 8. Acceptance

1. `src/Darkraise.Win32UI` builds with zero warnings and zero errors under §3.1 (`tools/warnings.sh win32ui` reports
   zero, and a plain `dotnet build` of the project succeeds).
2. The whole solution builds with zero errors (`tools/build.sh`), and the Release builds of the Imaging editor's test
   projects print no warning from `src/Darkraise.Win32UI`.
3. `tools/test.sh --project all` passes (core, Win32UI, imaging, editor).
4. darkfoto's branch builds against the spec branch and its App suite matches the baseline.
5. Under `src/Darkraise.Win32UI`, `[SuppressMessage(` occurs once (§3.4), `UnconditionalSuppressMessage` still 7
   times, and the `#pragma warning disable` directives are still only the 2 `DRUI020` ones (a third textual match is
   prose in `Theming/ThemeExemptAttribute.cs`).
6. Tests exist and pass for: each culture site whose output changes under `de-DE`, each handled Win32 failure a test
   can provoke, the `AlertDialog` text through a `ModalDialog` reference, `ArrayBuilder`'s exception type, the
   `"Decimal"` key name, and loading every DramlDemo page without a `FormatException`.
7. The Win32UI Demo pages showing `AlertDialog`, and any page whose control changed behaviour, are captured with
   `tools/capture.sh --mode dark,light` and look as before, except where the change was the point.

## 9. Register

- Row 27: assigned to this spec; done when §8 passes.
- New row: the modder follows the renames (§7), a modder-repo session merged with the framework branch.
- Row 64 (`tools/core-warnings.sh` bugs) is discharged by §3.2.
- Spec 4 plan 4c is written after this spec merges.

## 10. Out of scope

Warnings of the Win32UI test project, the samples and `Darkraise.Win32UI.Generators`; deduplicating Win32
declarations (row 9); any change to core; the icon generator and `Darkraise.WpfEx`'s icons, which keep their alias
members.

## 11. Review record

Fable reviewed the first draft on 2026-10-11 (`docs/superpowers/notes/2026-10-11-cross-platform-5-fable-review.md`)
and confirmed every count (446, the rule and folder totals, the 134 / 125 / 73 / 114 split, the 28 / 2 / 6 split of
non-private `CA1822`) and that all new names are free. Every finding was folded in:

- **M1, `CA2020`:** §3.3 now declares the operand `nint` or converts through `long`; `unchecked(...)` does not silence
  the analyzer. **M2, `ThemeRenderer`:** §2 and §4 make it a static class, delete `ThemeRenderer.Instance` and
  `Control.Renderer`, and state the cascade; §6 re-counts after the rename phase; §5 lists the breaks.
- **m3** §4 names the runtime-parsed `.draml` sites and the readers of `<Stack>`, drops the `DruiSchema.xsd` claim,
  and §8 item 6 adds a test that loads every DramlDemo page. **m4** §4 lists the kept and dropped icon members,
  checked against Lucide's metadata (`grid-2x2`, `axis-3d` and `arrow-down-a-z` are canonical; the other spellings
  are deprecated aliases), and edits Win32UI's file directly; the generator and WpfEx stay out (§10). **m5**
  `TFFlags.LEFT = TOP` instead of a split. **m6** the standard `Dispose(bool)` pattern for the three `CA1001` types.
  **m7** `CharSet.Unicode` for the two used P/Invokes, the unused `FindWindowEx` deleted. **m8** the Imaging editor
  is a rename-phase target with its suite run (§2, §6). **m9** §7 lists the known darkfoto and modder sites. **m10**
  `tools/warnings.sh` keeps only the project's own paths (§3.2). **m11** `AlertDialog` overrides with `string?` and
  `[NotNull]` getters (§3.3).
- **Nits:** `BusySpinner` is internal and `ThemeRenderer.Tokens` private (n12); "2 directives" (n13); the key alias
  goes into `BuildKeyNameMap` (n14); one base edit covers both closing-args classes (n16); crefs are written against
  renamed members in the rename phase (n18); the count is a Debug build (n19). Kept as approved by the owner:
  `KeyCode.NumPadDecimal` (n14 notes that its neighbours `Multiply`, `Add`, `Subtract`, `Divide` carry no `NumPad`
  prefix; `NumPad0`-`NumPad9` do) and `FileWatchChange` beside `FileWatchChangeType` (n15).

## 12. Amendments while planning (2026-10-11)

Found by a dry run of the rename commands on `391e2635` while the plan
(`docs/superpowers/plans/2026-10-11-cross-platform-5-win32ui-warnings.md`) was written. None changes a ruling of §1.

- **More `Renderer` members go with `ThemeRenderer.Instance` (§4).** `ThemeRenderer` is also the type of five public
  paint-context properties (`TreeViewItemContext.Renderer`, `TabStripRenderContext.Renderer`,
  `TabMeasureContext.Renderer`, `DataGridHeaderPaintContext.Renderer`, `DataGridCellPaintContext.Renderer`) and of
  the `renderer` parameter of the public `TabGlyphLayout.PaintHeaderContent`. A static class cannot be a property's or a
  parameter's type, so they are deleted too, and
  `c.Renderer.DrawText(...)` in a cell or row template becomes `ThemeRenderer.DrawText(...)`. The modder's uses
  (`TranslationTabView.Grid.cs`, `AssetTreeView.cs`, `BenchTree.cs`) join register row 86.
- **The static cascade, measured (§4, §6).** `CA1822` goes from 59 to 115 sites once `Control.Tokens` is static and
  `Control.Renderer` is gone. 23 further non-private members become static, among them the protected
  `Control.ResolveColor`, `ResolveColorSet` and `ResolveFontSize` and the colour overload of
  `ListBoxItemContext.DrawIcon` and `TreeViewItemContext.DrawIcon`; 95 private helpers stay for lane A. The lane
  estimates become A 195, B 73, C 110 (378 in all), re-counted at the end of the rename phase as §6 says.
- **Strict consumers follow the cascade.** `Darkraise.Imaging.Editor` gets `CA1822` errors on its own control helpers
  (`CurveEditorControl`), and darkfoto can; the rename phase fixes them with `static`.
- **`MSG.wParam` and `lParam` are declared `nint` in the rename phase (§3.3, §6.2):** Controls, Core and Dialogs all
  cast that field, so it is a declaration another folder reads.
- **`RegistryHelper.GetValue<T>` recurses without end today** (its inner call binds to the generic overload again; a
  stack overflow on every call, no caller anywhere). The culture test of §8 item 6 cannot run without the fix, so
  lane B makes it, as a latent-bug fix under ruling 2.
- **The DramlDemo page test of §8 item 6 exists already:** `tests/Darkraise.Win32UI.Tests/Draml/DramlDemoPagesParseTests.cs`.
- **Lanes run as the plugin's parallel waves (§6.3):** three waves of three tasks; each task's worktree is detached at
  the wave's base commit (which answers the concern about the remote default branch), and each wave merges before
  the next starts, instead of three long-lived lane branches merged at the end.
