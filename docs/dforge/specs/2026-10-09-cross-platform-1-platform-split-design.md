# Cross-platform spec 1 — the platform split

**Written 2026-10-09**, from a read of darkraise-framework at `5bff204e` (`master`), darkfoto at `59f17e0f` (`main`)
and darkraise-modder at `94681ab4` (`master`). Designed in conversation with the owner, who answered every open
question and approved every section before this draft was written.

**Revised the same day, after an adversarial review** (Fable) that checked every claim against the three
repositories. It found three majors, eight minors and two nits; §13 records what changed.

**Why.** Core `Darkraise` is meant to run on Windows, Linux and macOS with zero third-party dependencies, but it
carries about 17,800 lines of Windows-only code: `Automation/`, `AutomationApp/` and `Diagnostics/CrashDump.cs`. The
programme overview (`docs/superpowers/notes/2026-10-08-cross-platform-overview.md`) splits the work into two specs;
this is the first. It moves the Windows-only code into `Darkraise.Win32UI`, splits the test project along the same
line, and adds the guardrails and the three-OS CI that keep core portable. Spec 2 (portable Imaging) is separate.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`: this spec covers rows 1 to 4 and 6, and
closes row 7 (§8).

**Words.** *Core* is the `src/Darkraise` project. *The moved code* is everything under `src/Darkraise/Automation/`,
`src/Darkraise/AutomationApp/` and `src/Darkraise/Diagnostics/`. *The split* is the move of Windows-dependent tests
out of `tests/Darkraise.Tests` into the new `tests/Darkraise.Win32UI.Tests`. *The portable job* is the CI job that
runs `Darkraise.Tests` on Ubuntu and macOS.

## 1. Owner rulings this spec rests on

| # | Ruling | Source |
|---|---|---|
| R1 | Automation, AutomationApp and CrashDump merge into `Darkraise.Win32UI`; no separate `Darkraise.Automation` package. | overview, 2026-10-08 |
| R2 | `Games/SpaceRanger` stays in core; it is portable. | overview, 2026-10-08 |
| R3 | Nothing from the moved code stays in core, not even self-contained helpers (`FileWatcher`, `WildcardMatcher`, `PerfTimer`, `FileSystemHelper`, `PathName`). | owner, 2026-10-09 |
| R4 | The moved code is renamed under Win32UI: `Darkraise.Automation[.X]` → `Darkraise.Win32UI.Automation[.X]`, `Darkraise.AutomationApp[.X]` → `Darkraise.Win32UI.AutomationApp[.X]`, `Darkraise.Diagnostics` → `Darkraise.Win32UI.Diagnostics`. | owner, 2026-10-09 |
| R5 | Every package's version goes to 2.0.0. | owner, 2026-10-09 |
| R6 | Moved tests take `Darkraise.Win32UI.Tests.*` namespaces (folder equals namespace). | owner, 2026-10-09 |
| R7 | "No native imports in core" is enforced by a reflection test, alongside CA1416 as an error. | owner, 2026-10-09 |
| R8 | darkraise-modder source is changed in a modder-repo session, never from this one. | owner, 2026-10-07 (machine scope) |

R3 has one consequence the owner accepted: `Darkraise.AutomationHelper`, a WPF sample that references `Darkraise`
and `Darkraise.WpfEx` but not Win32UI, gains a reference to `Darkraise.Win32UI` to keep using Automation.

## 2. What is there

- **Core** (`src/Darkraise`, `net10.0`, 733 tracked `.cs` files, 87,367 lines). The moved code is
  `Automation/` (95 files, 14,234 lines), `AutomationApp/` (56 files, 3,315 lines) and `Diagnostics/CrashDump.cs` (271 lines). The rest of core
  holds no `DllImport`, `LibraryImport`, `NativeLibrary`, `ComImport` or `SupportedOSPlatform`; `Git/GitHelper.cs`
  branches on `RuntimeInformation` and the SpaceRanger readers use `Microsoft.Win32.SafeHandles` with
  `RandomAccess`, both portable. The moved code relies on no core internals: it uses only public core namespaces
  (`DependencyInjection`, `Extensions`, `Logging`, `Mailing`, `Telegram`, `Telegram.Models`). Core keeps
  `AllowUnsafeBlocks`: `Games/SpaceRanger/Res/Formats/Gi/GiEncodedStreamDecoder.cs` uses `unsafe` code.
- **Outside users of the moved code** (every file naming one of its namespaces, fully or relatively):

  | Where | Files | Types used |
  |---|---|---|
  | `src/Darkraise.Win32UI` | 5 | `FileWatcher` (`Draml/DramlFileWatcher.cs`), `Clipboard` (`Graphics/ImageSource.cs`, alias `AutomationClipboard`), a doc comment naming `WildcardMatcher` (`Dialogs/FileBrowserLogic.cs:107`); and through the relative name `Automation.Input.Clipboard`, `Dialogs/FileBrowserView.cs:449` and `Dialogs/FileBrowserCommands.cs:155-174` (code and a `cref`) |
  | `src/Darkraise/Dialogs/DialogEnums.cs` | 1 | doc comment naming `Darkraise.Automation.Dialog.DialogButtons` (line 29) |
  | `src/Darkraise/README.md` | 1 | line 80 describes the `Darkraise.Automation` namespace |
  | `samples/Darkraise.AutomationHelper` | 22 | assorted Automation types; no XAML `clr-namespace` names them |
  | `tests/Darkraise.Tests` | 28 | Automation and CrashDump tests |
  | darkfoto | 6 | `CrashDump` (`src/Darkfoto.App/Program.cs`, `Diagnostics/DiagnosticsBootstrap.cs`, `Services/DiagnosticsService.cs`; `tests/Darkfoto.App.Tests/SmokeArgsTests.cs`, `Diagnostics/DiagnosticsTests.cs`, `Shell/CompositionRootTests.cs:94`) |
  | darkraise-modder | 6 | `Clipboard` via `Darkraise.Automation.Input` (`Views/Library/ModContextMenu.cs`, `Views/Shell/ExplorerSidebar.FileMenu.cs`, `Views/Studio/DocumentHost.TabMenu.cs`, `Views/Studio/ProjectContextMenu.cs`, `Views/Studio/ScriptGraphView.cs:1311`, `Services/Scripts/ScriptGraphClipboard.cs`, all under `src/DarkraiseModder/`) |

  darkfoto reaches `CrashDump` through its `Darkraise.Win32UI` reference; the modder references both `Darkraise` and
  `Darkraise.Win32UI` by relative path.
- **Win32UI** (`net10.0-windows`) has no `Automation` or `Diagnostics` namespace or folder. Its top-level
  namespaces are `Application`, `Binding`, `Builder`, `Controls`, `Core`, `Dialogs`, `Draml`, `Forms`, `Graphics`,
  `Layout`, `Mvvm`, `Registration` and `Theming`; no type is declared directly in `namespace Darkraise.Win32UI`.
- **`InternalsVisibleTo` grants to `Darkraise.Tests`** exist in four projects besides core: `Darkraise.Win32UI.csproj:28`,
  `Darkraise.Win32UI.Generators.csproj:27`, `samples/Darkraise.Win32UIShowcase.Core/...csproj:13` and
  `samples/Darkraise.Win32UIShowcase/...csproj:30`. Moving tests use them: the generator's `internal` `DramlEmitSchema`
  (`Generators/DramlEmitSchemaParityTests.cs`, `Generators/DruiSchemaParityTests.cs`), the showcase's `internal`
  `CodeEditorWindow` (`Win32UI/Showcase/CodeEditorWindowTests.cs:16`), and `CrashDump`'s internal retry members
  (`Diagnostics/CrashDumpRetryTests.cs`).
- **Tests.** `tests/Darkraise.Tests` targets `net10.0-windows` (xUnit v2, VSTest) and references core, Win32UI, the
  generator (as analyzer) and three showcase samples. By namespace: `Win32UI` 762 files, `Games` 71, `Automation`
  28, `Jobs` 11, `Text` 8, `Generators` 7, `Net` 7, `Mvvm` 3, `Telegram` 3, `Diagnostics` 2, `DependencyInjection`
  2, `Settings` 2, `Configurations` 1, `Extensions` 1, `Mailing` 1, root 4. Outside `Win32UI/`, `Automation/`,
  `Generators/` and `Diagnostics/`, only `TestInputState.cs` (a module initializer pinning Win32UI's
  `InputState`) touches Windows code. No test on either side of the split references a test type or namespace on
  the other side. Eight `[CollectionDefinition]`s exist, all on the Windows side; `"ThemeManager"` is used without a
  definition. `Microsoft.CodeAnalysis.CSharp` is used only by `Generators/` (2 files) and one `Win32UI/` file. Two
  embedded resource names are read by string: `Darkraise.Tests.Win32UI.Assets.solid.png`
  (`Win32UI/ImageSourceTests.cs:22`) and `Darkraise.Tests.Quests.*` (`Games/SpaceRanger/Quests/QuestFixtures.cs:60`).
  The quest fixtures are not in Git LFS. The two generator views, `Generators/Views/CompiledLoginView.draml:1` and
  `CompiledAvatarGroupView.draml:1`, name their view model by full metadata name
  (`ViewModel="Darkraise.Tests.Generators.CompiledLoginViewModel"`), which `DruiGenerator.cs:274-278` resolves with
  `GetTypeByMetadataName` and reports as an error when it misses. `tools/qr-kat.ts:12,29-30` generates
  `Win32UI/QrKnownAnswers.cs` with `namespace Darkraise.Tests.Win32UI`.
- **CI.** `.github/workflows/ci.yml` runs on `feat/**` pushes and pull requests to `master`; `publish.yml` runs on
  `master` pushes, `v*` tags and manual dispatch. Both run one `windows-latest` job that builds the solution, tests
  `Darkraise.Tests` with `Category!=Timing`, and runs the imaging suites through `tools/test-imaging.sh`. The owner
  merges locally and pushes `master`, so in practice `publish.yml` is the only workflow that sees merged code.
- **Tools.** `tools/lib.sh` defines one `TESTS_PROJ`; `tools/test.sh` tests that project with a
  `FullyQualifiedName~` filter.
- **Version.** `Directory.Build.props` sets `VersionPrefix` 1.0.0 for every package; tags `v1.0.0` and `v1.0.1`
  exist. `CHANGELOG.md` has an `[Unreleased]` section.

## 3. The move

1. `git mv` so history follows the files:
   - `src/Darkraise/Automation/` → `src/Darkraise.Win32UI/Automation/`
   - `src/Darkraise/AutomationApp/` → `src/Darkraise.Win32UI/AutomationApp/`
   - `src/Darkraise/Diagnostics/CrashDump.cs` → `src/Darkraise.Win32UI/Diagnostics/CrashDump.cs`

   Core keeps no `Automation`, `AutomationApp` or `Diagnostics` folder.
2. Rename namespaces by R4 everywhere in the moved files: `namespace` declarations, `using` lines and aliases,
   fully qualified names and doc-comment `cref`s. Inside
   `Darkraise.Win32UI.Automation.*`, a simple name could bind to a Win32UI namespace before the type it meant
   (`Application`, `Core`, `Controls`, `Graphics`, `Layout` and the rest of the list in §2). Expected: none (no moved
   file uses such a name except one fully qualified doc comment, `Automation/Dialog/AutomationDialog.cs:451`). If one
   appears, it is fixed with a qualified name or a `using` alias. This is the only edit allowed inside a moved file
   besides namespaces and usings; behaviour does not change.
3. Update Win32UI's users (§2): `DramlFileWatcher` and `ImageSource` take the new usings, and the
   `FileBrowserLogic` comment names `Darkraise.Win32UI.Automation.Windows.WildcardMatcher`. The relative
   `Automation.Input.Clipboard` references in `FileBrowserView` and `FileBrowserCommands` rebind to
   `Darkraise.Win32UI.Automation` without an edit (namespace lookup reaches `Darkraise.Win32UI` first).
4. Core leftovers: the `DialogEnums.cs` comment names `Darkraise.Win32UI.Automation.Dialog.DialogButtons`;
   `src/Darkraise/README.md` line 80 says core is portable and Windows automation lives in `Darkraise.Win32UI`. In
   `Darkraise.csproj`, "Windows automation" leaves `Description` and `automation` leaves `PackageTags`. In
   `Darkraise.Win32UI.csproj`, `Description` gains Windows automation (input, windows, screen capture, OCR and
   triggers) and crash dumps, and `PackageTags` gains `automation`.
   `src/Darkraise.Win32UI/README.md` (its package readme) gains one line saying it includes Windows automation and crash dumps.
5. `samples/Darkraise.AutomationHelper` gains a `ProjectReference` to `src/Darkraise.Win32UI`, and its 22 files take
   the R4 namespaces.
6. The test files that name the moved namespaces (28) take the R4 namespaces in this step, while they still live in
   `Darkraise.Tests`.

## 4. The test split

### 4.1 `tests/Darkraise.Win32UI.Tests` (new)

- `net10.0-windows`, `ImplicitUsings` and `Nullable` enabled, `IsPackable` false, global `using Xunit`, and the same
  package set as today's `Darkraise.Tests`: `coverlet.collector`, `Microsoft.CodeAnalysis.CSharp`,
  `Microsoft.NET.Test.Sdk`, `xunit` 2.9.3 and `xunit.runner.visualstudio`.
- It takes over these `Darkraise.Tests` items: the `ProjectReference`s to `src/Darkraise.Win32UI`, the three
  showcase samples and the generator (`OutputItemType="Analyzer"`); `AdditionalFiles` for `Generators/Views/*.draml`;
  the linked `DruiSchema.xsd`; and the `solid.png` embedded resource, whose `LogicalName` becomes
  `Darkraise.Win32UI.Tests.Assets.solid.png` (with `ImageSourceTests` updated to match).
- Files move with `git mv`, and namespaces follow R6:

  | From (`tests/Darkraise.Tests/`) | To (`tests/Darkraise.Win32UI.Tests/`) | Namespace |
  |---|---|---|
  | `Win32UI/**` (762) | project root, same relative path | `Darkraise.Tests.Win32UI[.X]` → `Darkraise.Win32UI.Tests[.X]` |
  | `Automation/**` (28) | `Automation/**` | `Darkraise.Tests.Automation[.X]` → `Darkraise.Win32UI.Tests.Automation[.X]` |
  | `Generators/**` (7) | `Generators/**` | `Darkraise.Tests.Generators[.X]` → `Darkraise.Win32UI.Tests.Generators[.X]` |
  | `Diagnostics/**` (2) | `Diagnostics/**` | `Darkraise.Tests.Diagnostics` → `Darkraise.Win32UI.Tests.Diagnostics` |
  | `TestInputState.cs` | `TestInputState.cs` | `Darkraise.Tests` → `Darkraise.Win32UI.Tests` |

  The `Win32UI/Assets/` folder moves to `Assets/`, and the `.draml` views stay under `Generators/Views/`; their
  `ViewModel` attribute becomes `Darkraise.Win32UI.Tests.Generators.CompiledLoginViewModel`. R6 covers doc comments
  and `cref`s too, such as `Automation/Input/ClipboardTests.cs:10` and `Win32UI/InputStateTests.cs:10`, and the
  comment at `Win32UI/SliderTests.cs:354` that names the old `InternalsVisibleTo`.
- `InternalsVisibleTo` changes from `Darkraise.Tests` to `Darkraise.Win32UI.Tests` in all four grantors (§2):
  `Darkraise.Win32UI`, `Darkraise.Win32UI.Generators`, `Darkraise.Win32UIShowcase.Core` and `Darkraise.Win32UIShowcase`.
- The project joins `Darkraise Framework.slnx` under `/tests/`.

### 4.2 `tests/Darkraise.Tests` after the split

- It targets `net10.0` and references only `src/Darkraise`. The Win32UI, sample and generator references, the
  `AdditionalFiles`, the schema link, the `solid.png` resource and `Microsoft.CodeAnalysis.CSharp` all leave it. It
  keeps the quest-fixture resources under their current logical names. Core still grants it `InternalsVisibleTo`.
- It gains `Portability/CorePortabilityTests.cs` (§5).
- **Windows-assumption sweep.** Read every remaining test file for assumptions that hold only on Windows: drive
  letters, backslash literals in paths, `\r\n` in expected text where the code under test writes
  `Environment.NewLine`, case-insensitive path comparisons, and process or shell names (`cmd`, `.exe`). CRLF that a
  protocol or file format mandates (SMTP in `Mailing/SmtpClientTests.cs`, the Space Rangers script and text tables)
  is not an assumption and stays. Fix each one in the test, never by weakening what it asserts.
- **Core portability bugs are fixed here, whatever their size** (owner, 2026-10-09). When the sweep or the portable
  job shows core itself behaving differently off Windows, it gets a register row and is fixed in this spec, test
  first; no test is skipped or filtered to make a platform green. Spec 1 is not done until all three OSes pass
  the full `Category!=Timing` suite.

### 4.3 Tools

- `tools/lib.sh` replaces `TESTS_PROJ` with `CORE_TESTS_PROJ` (`tests/Darkraise.Tests`) and `WIN32UI_TESTS_PROJ`
  (`tests/Darkraise.Win32UI.Tests`).
- `tools/qr-kat.ts` writes `tests/Darkraise.Win32UI.Tests/QrKnownAnswers.cs` with `namespace Darkraise.Win32UI.Tests`.
- `tools/test.sh` gains `--project core|win32ui|all` (default `all`). `all` runs core then Win32UI, sequentially,
  each under its own timeout, and prints the build errors, failed tests and summary sections per project, headed by
  the project name. The exit code is non-zero if either run fails or times out. The positional filter, `--timeout`,
  `--no-build` and `--raw` keep their meaning and apply to each run. Leftover test hosts are still killed and the
  build server still shut down once, at the end.

## 5. Guardrails (core only)

Spec 2 applies the same guardrails to `Darkraise.Imaging`.

- `Darkraise.csproj` adds `<WarningsAsErrors>$(WarningsAsErrors);CA1416</WarningsAsErrors>`: a call to an API
  marked Windows-only fails the build.
- `CorePortabilityTests` loads the `Darkraise` assembly (`typeof(Darkraise.DependencyInjection.ServiceContainer).Assembly`),
  takes every type from `GetTypes()` (nested and compiler-generated types included), and every method declared on
  each (`DeclaredOnly | Public | NonPublic | Static | Instance`). It fails when any method has
  `MethodAttributes.PinvokeImpl`, and the failure message lists each offender as `Type.Method`. `[LibraryImport]`
  generates an inner `DllImport` method, so both forms are caught.
- **Red first.** The test is written and run against core before the move, where it must fail and name Automation's
  P/Invokes. The red run's output is recorded in the plan's ledger. The test is committed only together with, or
  after, the move, so no commit carries a failing test.
- **Stated limit.** A hand-written `NativeLibrary.Load` plus an unmanaged function-pointer call would pass both
  guards. Core has none today, and no check is built for a pattern nobody uses.

## 6. CI

- New `.github/workflows/portable-tests.yml`, triggered by `workflow_call`: one job whose matrix is `ubuntu-latest` and
  `macos-latest`. Steps: `actions/checkout@v4` (no LFS), `actions/setup-dotnet@v4` with `10.0.x`, then
  `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release --filter "Category!=Timing" --logger trx`, and
  on failure an upload of `tests/Darkraise.Tests/TestResults` named per OS (`continue-on-error`, seven-day
  retention, as the existing upload steps do). Windows needs no leg here: the Windows jobs already run this suite.
- `ci.yml`: the Windows job's Test step becomes two steps, one per test project, both `--no-build -c Release
  --filter "Category!=Timing" --logger "trx"`. The failure upload adds `tests/Darkraise.Win32UI.Tests/TestResults`. A
  new `portable` job uses `./.github/workflows/portable-tests.yml`.
- `publish.yml`: the same two test steps, each keeping today's `-p:Version=${{ steps.version.outputs.version }}`,
  and the same upload path. A new `portable` job calls the reusable workflow, and the
  `publish` job gains `needs: portable`, so no package is built, pushed or released unless Ubuntu and macOS pass.

## 7. Version, changelog and docs

- `Directory.Build.props`: `VersionPrefix` 1.0.0 → 2.0.0.
- `CHANGELOG.md`, `[Unreleased]`: a `### Changed` entry marked **Breaking** that gives the three R4 namespace
  mappings and says a consumer of the moved types now references `Darkraise.Win32UI`; a `### Removed` entry
  saying `Darkraise` no longer contains Automation or AutomationApp; the existing `### Added` entry for
  `Darkraise.Diagnostics.CrashDump` (`CHANGELOG.md:67`, never shipped in a tagged package) is amended to name
  `Darkraise.Win32UI.Diagnostics.CrashDump` in the `Darkraise.Win32UI` package; and an `### Added` entry for
  Ubuntu and macOS CI on core.
- `CLAUDE.md`: Build Commands (`tools/test.sh --project`); the raw test command; the window-test exception's path
  (`tests/Darkraise.Win32UI.Tests/Automation/Windows/PumpedTestWindow.cs`); Project Architecture (core loses
  `Automation/`, `AutomationApp/` and the Diagnostics bullet, Win32UI gains them, and core is described as
  cross-platform); Tests & Samples (both test projects); Namespace Conventions (the R4 namespaces under Win32UI);
  and the `AllowUnsafeBlocks` list, which stays as is because core still needs it.

## 8. Register dispositions

| Row | Item | Disposition |
|---|---|---|
| 1 | Platform split | this spec, §3 |
| 2 | Split `Darkraise.Tests` | this spec, §4 |
| 3 | Guardrails | this spec, §5 |
| 4 | Three-OS CI | this spec, §6 |
| 5 | Portable Imaging | spec 2 |
| 6 | Major version bump | this spec, §7 |
| 7 | `CrashDump.TryWriteFor` throws off Windows | closed by this spec: `CrashDump` moves to a `net10.0-windows` assembly, so it cannot be called off Windows |
| 8 | `SettingsStore` default path | stays open: unrelated to the platform split; its own bounded fix |
| 9 to 11 | Optional follow-ups | stay deferred |

## 9. Order of work

Every step ends with the solution building (`tools/build.sh`) and the affected suites green.

1. **Move** (§3). The test files keep their place in `Darkraise.Tests` and take the new usings. Gate: the solution
   builds; `tools/test.sh` passes, with the same test count as before the step.
2. **Split** (§4.1, §4.2 without the guardrail test and the sweep, §4.3). Gate: both suites pass, and their counts
   add up to the count before the step.
3. **Guardrails and sweep** (§5, §4.2's sweep). The red run against a pre-move build comes first (a worktree or
   stash at the base commit). Gate: `CorePortabilityTests` passes; core and `Darkraise.Tests` cross-build with
   `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -r linux-x64 --artifacts-path <scratch>` and again
   with `-r osx-arm64`.
4. **CI, version, changelog and docs** (§6, §7). Gate: the workflow files parse as valid YAML.
5. **darkfoto** (§10.1), on an in-place branch in that repo.
6. **Modder** (§10.2), in a modder-repo session.

## 10. Consumers outside this repository

### 10.1 darkfoto

In the six files listed in §2, `Darkraise.Diagnostics` becomes `Darkraise.Win32UI.Diagnostics` (five `using`
lines and one qualified name at `CompositionRootTests.cs:94`). darkfoto already references `Darkraise.Win32UI`, so
no project file changes. Work happens on an in-place branch in darkfoto, cut after framework step 1 lands on the
spec's implementation branch. Gate: darkfoto builds, and its App suite passes with the same count as before.

### 10.2 darkraise-modder

Not edited from this session (R8). In the six files listed in §2, `using Darkraise.Automation.Input;` becomes
`using Darkraise.Win32UI.Automation.Input;`, and `ScriptGraphView.cs:1311`'s qualified
`Darkraise.Automation.Input.Clipboard` becomes `Darkraise.Win32UI.Automation.Input.Clipboard`. No project file
changes. The modder builds against framework `master` by relative path, so this change compiles only against the
framework once the implementation branch merges. **The owner merges the framework branch and the modder change
together**; until both land, either the modder or the framework is stale for the other.

## 11. Acceptance

1. `src/Darkraise` has no `Automation/`, `AutomationApp/` or `Diagnostics/` folder, and no `.cs` file in the
   framework, its samples or its tests names `Darkraise.Automation`, `Darkraise.AutomationApp` or
   `Darkraise.Diagnostics` except as the tail of a `Darkraise.Win32UI.*` name; no file under
   `tests/Darkraise.Win32UI.Tests` (`.cs` or `.draml`) names `Darkraise.Tests`, and `tools/qr-kat.ts` no longer names
   `Darkraise.Tests.Win32UI` or `tests/Darkraise.Tests/Win32UI/`.
2. `CorePortabilityTests` passes, and its recorded red run named Automation's P/Invokes.
3. `Darkraise.csproj` treats CA1416 as an error.
4. `tests/Darkraise.Tests` targets `net10.0`, references only `src/Darkraise`, and cross-builds for `linux-x64` and
   `osx-arm64`.
5. The two suites together run the pre-split test count plus the guardrail test, with no test failing that passed
   before.
6. The whole solution builds.
7. darkfoto builds and its App suite holds (§10.1).
8. After the owner pushes the implementation branch (named `feat/**`, which is what `ci.yml` triggers on), its
   Windows and portable jobs are green on Windows, Ubuntu and macOS, running the full `Category!=Timing` suites with
   nothing skipped or filtered per platform. Any failure they reveal is fixed on the same branch before the final
   review (§4.2).

## 12. Out of scope

- Portable Imaging and its guardrails (spec 2).
- Deduplicating the Win32 declarations that Automation and Win32UI both make, and the two `TrayIcon` classes (row 9).
- The `SettingsStore` default path (row 8).
- The modder's own change, beyond listing it (§10.2).
- `src/Darkraise.Win32UI.Legacy/`, a directory with no source files and no project, which no project references.

## 13. Review record

The Fable review (2026-10-09) checked every claim against the three repositories. Changes:

| # | Severity | Finding | Change |
|---|---|---|---|
| 1 | Major | Generators, Showcase.Core and Showcase also grant `InternalsVisibleTo` to `Darkraise.Tests`, and moving tests use those internals | §2 lists the four grantors; §4.1 switches all four |
| 2 | Major | The `.draml` views name `Darkraise.Tests.Generators.CompiledLoginViewModel`, which the generator resolves by metadata name | §2 records it; §4.1 renames the attribute |
| 3 | Major | The sweep left non-trivial core bugs open while §11.8 required green CI | owner ruled: fixed here whatever their size (§4.2, §11.8) |
| 4 | Minor | Win32UI has five users of the moved code, two through the relative name `Automation.Input.Clipboard` | §2 table and §3.3 |
| 5 | Minor | Only `GiEncodedStreamDecoder.cs` uses `unsafe` outside the moved code | §2 |
| 6 | Minor | `CrashDump` is already an unreleased `### Added` entry, so "Removed" contradicted it | §7 amends the Added entry instead |
| 7 | Minor | `tools/qr-kat.ts` writes a test file into the old project and namespace | §4.3 |
| 8 | Minor | Test-side `cref`s and comments name old test namespaces; acceptance did not check them | §4.1; §11.1 |
| 9 | Minor | The sweep's CRLF criterion would misfire on protocol-mandated CRLF | §4.2 narrows it |
| 10 | Minor | `publish.yml`'s test steps must keep `-p:Version` | §6 |
| 11 | Minor | The Win32UI package readme was not updated | §3.4 |
| 12 | Nit | Core is 733 tracked files and 87,367 lines; `Win32UI` tests are 762 files | §2 |
| 13 | Nit | The name-resolution hazard can be stated concretely: none expected | §3.2 |
