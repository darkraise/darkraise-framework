# Cross-platform spec 5 — Win32UI builds strict

**Execution strategy:** parallel — after a serial rename phase, three folder lanes share no file and consume only the
rename commit (§6).

**Written 2026-10-11**, from a read of darkraise-framework at `a0c34528` (`master`; `src/` identical to `51667a2b`),
darkfoto at `main` and darkraise-modder at `master`. Designed in conversation with the owner, who ruled on every open
question and approved each section before this draft was written.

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

Measured 2026-10-11 (SDK 10.0.401): building `src/Darkraise.Win32UI` with `AnalysisLevel=latest-recommended` raises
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
(`Controls/NodeGraph/IEdgeRouter.cs`); there is no `[SuppressMessage]`.

**Consumers.** Inside the framework: `Darkraise.Imaging.Editor` (strict; it counts Win32UI's warnings in its build
output today, spec 3 amendment A3), the Win32UI test project, seven samples, and the `.draml` markup the DRUI
generator compiles. Outside: darkfoto (`Darkfoto.App`, `Darkfoto.Benchmarks`; strict through its
`Directory.Build.props`) and the modder (`DarkraiseModder`, not strict; `Darkraise.RScript.Win32UI`, strict).
No markup and no persisted data outside the framework names a renamed member: the node-graph JSON enums are not
renamed, and nothing outside the framework parses `IconKind` or `KeyCode` by name.

## 3. The switch, the tool, and the fixes that keep names

### 3.1 The switch

`src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` gains `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` and
`<AnalysisLevel>latest-recommended</AnalysisLevel>`. `GenerateDocumentationFile` and `NoWarn CS1591` stay. No
`.editorconfig` opt-out is added. Out of scope: the warnings of the Win32UI test project, the samples and
`Darkraise.Win32UI.Generators` (3 `CA1861`, which appear only when `AnalysisLevel` is passed on the command line,
because a global property reaches referenced projects; a property in Win32UI's project file does not).

### 3.2 The tool

`tools/core-warnings.sh` becomes `tools/warnings.sh <core|win32ui> [--except] [path prefixes]`: the same strict,
non-incremental count of distinct warnings, for either project, with prefixes relative to that project's folder. The
rename fixes register row 64: `--except` with no prefixes is an error, and `-h` prints the script's own header
comment instead of a hard-coded line range.

### 3.3 Fix rules by group

- **Mechanical, no behaviour change.** `CA1859`, `CA1805`, `CA1512`, `CA1868`, `CA1854`, `CA2263`, `CA2208`; the
  documentation-comment repairs; `CA2020` by an explicit `unchecked(...)` around the conversion (the project does not
  check arithmetic, so the value is unchanged); private `CA1822` sites made `static`.
- **Culture.** As spec 2 §4.2: text a machine reads (files, protocol and Win32 strings, keys, comparisons, sort orders,
  timestamps) uses `CultureInfo.InvariantCulture` or `StringComparison.Ordinal`; text a person reads uses
  `CultureInfo.CurrentCulture`. The plan classifies every site. A site whose output changes under `de-DE` gets a test
  that runs it under `de-DE` and asserts the invariant output.
- **Ignored Win32 results (`CA1806`).** Each site either discards the result explicitly (`_ = ...`) where a failure
  is harmless and today's behaviour is already right, or handles the failure where today it yields a wrong value
  (for example a buffer read after a failed call). The plan classifies every site; a handled failure is a latent-bug
  fix with a test where a test can provoke it, and a CHANGELOG line.
- **Hidden members (`CS0108`, `CS0114`).** `AlertDialog.ConfirmText` and `CancelText` (non-virtual `string`) hide
  `ModalDialog`'s virtual `string?` properties of the same names: the plan establishes which property `ModalDialog`'s
  own code reads for an `AlertDialog`, and fixes it so there is one property, with a test that sets the text through
  a `ModalDialog` reference and sees it on the button. The `VkReturn` constants in `TextBox` and `ResizableHandle`
  are deleted in favour of `Control.VkReturn`. A non-public member that hides another is renamed: `Toast.Margin`
  (an internal inset constant), `CodeDisplay`'s private `CaptureMouse` and `ReleaseMouseCapture` (or they call the
  inherited public ones, when the bodies match), and `Control`'s internal `Transition` (the `TransitionEngine`),
  which `Carousel`'s public `Transition` hides.
- **Disposal (`CA1001`).** `DarkraiseApplication`, `ScriptBase` and `ContextMenu` implement `IDisposable` (or
  dispose the field through an existing disposal path, if the type already has one) and dispose the field they own.
  Additive public API.
- **The rest.** `ArrayBuilder` throws `ArgumentOutOfRangeException` instead of the runtime-reserved
  `IndexOutOfRangeException` (`CA2201`, a behaviour change with a test). The three P/Invoke declarations flagged by
  `CA2101` state their string marshaling explicitly and keep the entry point they bind today. The `WinApi` enum whose
  `LEFT` and `TOP` share 0 (`CA1069`) is split so no two members share a value. The two nullable warnings
  (`Card.cs`, `GraphZoomControls.cs`) are fixed by handling the null, not by `!`, unless an invariant holds, which a
  one-line comment then names.

### 3.4 The one suppression

`[SuppressMessage("Security", "CA5350", Justification = ...)]` on `CloudinaryUploader.GenerateSignature`: Cloudinary's
upload API signs requests with SHA-1 unless the account is configured otherwise, so the algorithm is the remote
service's, not a choice. No other suppression and no `#pragma warning disable` is added.

## 4. The rename catalogue

Public API. The compiler lists every caller; the rename phase (§6) updates them in the framework, its samples and
tests, its `.draml` markup and the DRUI schema and generator, and darkfoto.

| Rule | Old | New |
|---|---|---|
| CA1707 | `ResolutionKeys._2560x1440`, `_1920x1080`, `_1600x900`, `_1366x768`, `_1280x720`, `_1024x768`, `_800x600` | `R2560x1440`, `R1920x1080`, `R1600x900`, `R1366x768`, `R1280x720`, `R1024x768`, `R800x600` |
| CA1707 | `OsVersion.MinWin10_1607`, `MinWin10_1809`, `MinWin10_1903`, `MinWin11_22H2`, `MinWin11_23H2`, `MinWin11_24H2` | `MinWin10V1607`, `MinWin10V1809`, `MinWin10V1903`, `MinWin11V22H2`, `MinWin11V23H2`, `MinWin11V24H2` |
| CA1708 | 14 `IconKind` pairs that differ only by case (`ArrowDownAZ`/`ArrowDownAz`, `Grid2X2`/`Grid2x2`, ...) | keep the member generated from Lucide's canonical icon name and drop the one generated from its alias, in `tools/generate-icons.mjs` (which today skips only exact duplicates); a caller of a dropped member moves to the kept one, which draws the same icon |
| CA1711 | `IImagesCollection`, `IResolutionBasedCollection<T>`, `ResolutionBasedCollection<T>` | `IImageMap`, `IResolutionMap<T>`, `ResolutionMap<T>` |
| CA1711 | `CaptureFlags`, `AutotextFlags`, `FindWindowFlags` | `CaptureOptions`, `AutotextOptions`, `FindWindowOptions` |
| CA1711 | `WindowTriggerEvent.ActiveNew`, `VisibleNew`; `Mouse.ClickEx` | `ActiveCreated`, `VisibleCreated`; `ClickWith` |
| CA1711 | `Stack` (the layout primitive in `Controls/LayoutPrimitives`) | `StackPanel`, beside `WrapPanel` and `DockPanel`; the `View.Stack` builder method and the markup element `<Stack>` keep their names and map to `StackPanel` |
| CA1711 | the classes `PaintEventArgs`, `TreeDragEventArgs`, `TabClosingEventArgs`, `TreeNodeRenameEventArgs`, `WindowClosingEventArgs`, `DialogClosingEventArgs`, `TriggerEventArgs` | derive from `System.EventArgs`; names unchanged |
| CA1711 | the records `FileWatchEventArgs`, `WinEventArgs`; the record struct `MouseWheelEventArgs` | `FileWatchChange`, `WinEventInfo`, `MouseWheelInput` (a record cannot derive from `EventArgs`) |
| CA1716 | `IScript.Exit`, `Resume`, `Stop` and their implementations | `ExitScript`, `ResumeScript`, `StopScript` |
| CA1720 | `Single` in `ListSelectionMode`, `CalendarSelectionMode`, `TreeSelectionMode`, `DataGridSelectionMode` | `One` |
| CA1720 | `KeyCode.Decimal`, `AutotextPostfix.Char`, `IconKind.Pointer`, `SymbolKind.Object` | `NumPadDecimal`, `Character`, `PointerHand`, `ObjectLiteral` |
| CA1720 | `SyntaxTokens.String`, `SyntaxTheme.String`, `TokenKind.String` | `StringLiteral` |
| CA1720 | `DramlSetter.Int`, `Double`, `String` | `WholeNumber`, `Number`, `Text` |
| CA1051 | the protected fields `ApplicationScriptBase.Initialized`, `ScriptBase.Options`, `ScriptBase.IsFirstRun`, `AutomationApplicationBase.DefaultEngine`; the public fields `LexerCursor.Pos`, `TokenizerState.Context`, `TokenizerState.Data` | auto-properties of the same names |
| CA1725 | 19 override parameters (`area` in `OnPaintContent`/`OnPaintForeground`, ...) | the name the base declares (`contentArea`, ...) |
| CA1822 | the 36 public, protected and internal members that use no instance data, among them 20 `ThemeTokens` values (`MotionMicroMs`, `DisabledOpacity`, `RadiusPill`, `FontFamilyMono`, ...), `Control.Tokens`, `Control.Renderer`, `ThemeRenderer.Tokens`, `ThemeRenderer.MeasureText`, `BusySpinner.Start`/`Stop` | `static`; callers write `ThemeTokens.MotionMicroMs` |

Rules for the renames:

- **Markup follows the C# names.** The `.draml` files in the repository, `DruiSchema.xsd` and the generator's emit
  tables change enum values (`"Single"` to `"One"`, ...) and `DramlSetter` factory names. The markup element names
  (`<Stack>`) are markup vocabulary and do not change.
- **The key-name parser keeps the old name.** `Keyboard`'s key-name lookup still accepts `"Decimal"` for
  `NumPadDecimal`, because key names come from users' scripts; a test pins it.
- **A `static` member that cannot be static stops the rename.** If making `Control.Tokens`, `Control.Renderer` or a
  `ThemeTokens` value static would break per-window or per-theme behaviour (a value that a subclass or a theme is
  meant to vary), the rename phase stops and brings that member to the owner instead of forcing it.
- Each renamed or re-typed public member gets a one-line XML summary if it lacks one.

## 5. Behaviour changes and the CHANGELOG

`CHANGELOG.md`'s 2.0.0 entry gains:

- one **Breaking** item listing every rename in §4 (old and new name, grouped by namespace), the seven
  `*EventArgs` classes gaining a base class, and the `static` members;
- **Changed** items for each behaviour change: culture-invariant machine-facing text, each handled Win32 failure,
  the `AlertDialog` text fix, `ArrayBuilder`'s exception type, `IDisposable` on three types.

## 6. Order and lanes

1. **Setup (serial).** `tools/warnings.sh` (§3.2). Baselines: the warning inventory re-counted on the plan's base
   commit, the four suites (`tools/test.sh --project all`), the whole-solution build, and darkfoto's App suite.
2. **Rename phase (serial, a few tasks by area).** Every §4 rename; every public, protected and internal `CA1822`
   site; the hidden-member fixes (§3.3). 134 warnings. Each task updates every caller in the framework, its samples,
   tests and markup, and on the darkfoto branch, then builds the whole solution and runs the suites it touches.
3. **Lanes (parallel),** each in its own git worktree off the rename phase's last commit, created by the controller
   (the Agent tool's worktree option starts from the remote default branch, far behind local `master`). A lane owns
   its folders under `src/Darkraise.Win32UI` and may add new test files in the folders of
   `tests/Darkraise.Win32UI.Tests/` that mirror its own (`Controls/`, `Automation/`, ...); it edits no other file. Counts are after the rename phase:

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
  `main` does not build against the merged framework until then.
- **The modder.** `DarkraiseModder` and the strict `Darkraise.RScript.Win32UI` follow the renames in a modder-repo
  session, merged in the same window: a new register row.
- **Samples** are updated in the rename phase; a visual change in them is captured (§8 item 7).

## 8. Acceptance

1. `src/Darkraise.Win32UI` builds with zero warnings and zero errors under §3.1 (`tools/warnings.sh win32ui` reports
   zero, and a plain `dotnet build` of the project succeeds).
2. The whole solution builds with zero errors (`tools/build.sh`), and the Release builds of the Imaging editor's test
   projects print no warning from `src/Darkraise.Win32UI`.
3. `tools/test.sh --project all` passes (core, Win32UI, imaging, editor).
4. darkfoto's branch builds against the spec branch and its App suite matches the baseline.
5. Under `src/Darkraise.Win32UI`, `[SuppressMessage(` occurs once (§3.4), `UnconditionalSuppressMessage` still 7
   times, and `#pragma warning disable` still only the 2 `DRUI020` sites.
6. Tests exist and pass for: each culture site whose output changes under `de-DE`, each handled Win32 failure a test
   can provoke, the `AlertDialog` text through a `ModalDialog` reference, `ArrayBuilder`'s exception type, and the
   `"Decimal"` key name.
7. The Win32UI Demo pages showing `AlertDialog`, and any page whose control changed behaviour, are captured with
   `tools/capture.sh --mode dark,light` and look as before, except where the change was the point.

## 9. Register

- Row 27: assigned to this spec; done when §8 passes.
- New row: the modder follows the renames (§7), a modder-repo session merged with the framework branch.
- Row 64 (`tools/core-warnings.sh` bugs) is discharged by §3.2.
- Spec 4 plan 4c is written after this spec merges.

## 10. Out of scope

Warnings of the Win32UI test project, the samples and `Darkraise.Win32UI.Generators`; deduplicating Win32
declarations (row 9); any change to core.
