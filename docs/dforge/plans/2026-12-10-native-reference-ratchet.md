# Native-reference ratchet Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A portable core test that counts Win32UI's native references outside the platform folders with Roslyn and fails on any difference from a committed baseline.

**Architecture:** An internal counter compiles every `src/Darkraise.Win32UI` source into one `CSharpCompilation` and classifies each bound simple name in a counted file into four categories; a baseline helper reads, writes and compares the per-file counts; one ratchet test joins them against the committed JSON baseline.

**Tech Stack:** C# / .NET 10, xUnit v3 (`tests/Darkraise.Tests`), Microsoft.CodeAnalysis.CSharp 5.9.0, System.Text.Json (`JsonDocument`, `Utf8JsonWriter`).

**Spec:** docs/dforge/specs/2026-12-10-native-reference-ratchet-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 6 (Task 3).

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-10 — dforge:judge-opus — executability 9 / coherence 16 / coverage 17 / assumptions 7 (round 1)

## Global Constraints

- Test code only: nothing under `src/` changes, and no file moves to `Platform/Windows/` (spec §2).
- `tests/Darkraise.Tests` is an xUnit project: never `using Darkraise.Testing;` there (`CLAUDE.md`, One framework per project).
- No wall-clock assertion: a timing assert needs `[Trait("Category", "Timing")]`, which CI excludes; A11 is read from the run's duration instead.
- The test writes nothing under the repository (spec §3.3, A8).
- Builds and test runs on the dev host go through `tools/test.sh` (it applies the memory cap itself); a raw `dotnet build` in this linked worktree takes `--disable-build-servers` and runs under `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout.
- Format every changed C# file with `csharpier format <files>` (the standalone CLI, printWidth 130).
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Do instead: convert the path with `cygpath -m` before the call (dforge's `dr_native_path`, `plugins/dforge/scripts/lib/native-path.sh`), and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Do instead: normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Do instead: pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Do instead: pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Do instead: import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Do instead: write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Do instead: use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Do instead: resolve the directory with `cd "$(dirname "$p")" && pwd -P`.
- The C# code reads paths with `Path` APIs and reports them relative to `src/Darkraise.Win32UI` with `/` separators on every system, so Windows and macOS runs produce the same keys as Linux.
- The Integration check exits non-zero today for failures foreign to this epic: the core host has known foreign failures (Git A12, imaging a29, `SimpleFormatsQaAcceptanceTests.a25` without the LFS seeds among them; `.dforge/sdd/2026-12-09-frame-counters-fixed-scenes/baseline-failures.txt` lists the recorded set). A failure in a test this plan added or changed is this plan's; every other one is recorded in the ledger and not fixed.

## Contracts

- **Namespace:** `Darkraise.Tests.Portability`; every file of this plan sits in `tests/Darkraise.Tests/Portability/`.
- **Categories:** the strings `pinvoke`, `constant`, `type`, `direct2d` (spec §3.1), ordinal-sorted in every output.
- **`NativeReferenceCount`** (`Win32UINativeReferences.cs`): `internal sealed record NativeReferenceCount(IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Files, IReadOnlyList<string> Unresolved)`. `Files` is keyed by the path relative to the Win32UI root with `/` separators; it holds only non-zero counts and only files that have one. `Unresolved` holds one entry `<path>: <name>` per distinct (path, name) of an unbound name in a counted file that is either (a) a name whose text equals the simple name of a type declared in a declaration home, or (b) the right side of a member access whose left side binds to a type declared in a declaration home, the static container classes included (`NativeMethods.Missing`); ordinal-sorted. Any other unbound name is ignored, so a generated member such as `ThemeStateJsonContext.Default` is not listed even though a native struct declares a `Default`.
- **`Win32UINativeReferences`** (`Win32UINativeReferences.cs`), `internal static class`:
  - `NativeReferenceCount Count(IReadOnlyList<(string Path, string Text)> sources)` — `Path` relative to the Win32UI root with `/` separators; compiles every source into one compilation and counts names in counted files only.
  - `NativeReferenceCount CountDirectory(string win32uiRoot)` — reads every `*.cs` below the root except under `bin/` and `obj/`, then calls `Count`.
  - `bool IsCounted(string relativePath)` — false for a path matched by `DeclarationHomes` or `PlatformFolders`, true for any other `*.cs` path.
  - `IReadOnlyList<string> DeclarationHomes` and `IReadOnlyList<string> PlatformFolders` — the one list of spec §3.1: homes `Core/NativeMethods*.cs`, `Core/NativeConstants.cs`, `Core/NativeStructs*.cs`, `Core/OleInterfaces.cs`, `Core/VirtualKeys.cs`, `Graphics/Direct2D/`; platform folders `Platform/Windows/`, `Automation/`, `AutomationApp/`, `Imaging/`. A `*` matches within one file name; an entry ending in `/` matches the folder and everything below it.
- **Compilation** (spec §3.2): `LanguageVersion.Latest`; preprocessor symbols as `CallSiteCensus.PreprocessorSymbols`; one extra tree of `global using` lines for `CallSiteCensus.ImplicitUsings`; `CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable)`; references are the trusted platform assemblies whose directory is `typeof(object).Assembly.Location`'s directory, plus `typeof(Darkraise.DependencyInjection.ServiceContainer).Assembly.Location`. No generator runs.
- **`NativeReferenceBaseline`** (`NativeReferenceBaseline.cs`), `internal static class`:
  - `IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Parse(string json)` — throws `InvalidDataException` when `schemaVersion` is not `1`.
  - `string Serialize(IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> files)` — the format of spec §3.3: `{"schemaVersion": 1, "files": {...}}`, two-space indent, files and categories ordinal-sorted, zero counts and empty files omitted, `\n` line ends, one trailing `\n`.
  - `IReadOnlyList<string> Compare(baseline, measured)` — one line per (file, category) whose counts differ, ordinal-sorted by file then category, exactly `<file> <category>: baseline <b>, measured <m> (added native reference)` when `m > b` and `<file> <category>: baseline <b>, measured <m> (lower the baseline)` when `m < b`; a missing side counts as 0; empty when equal.
- **Baseline file:** `tests/Darkraise.Tests/Portability/win32ui-native-references.json`, read through `CallSiteCensus.RepositoryRoot()`.
- **`Win32UINativeReferenceTests.WriteMeasured`:** `internal static string WriteMeasured(IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> files)` — writes `Serialize(files)` to the measured file and returns its path.
- **Output lines** of the ratchet test, in this order and before any assertion: `<category>: <total>` for each category in Contracts order, `files: <n>`, `elapsed: <seconds with one decimal> s` (the count's wall time, printed, never asserted).
- **Measured file:** on a difference, `Path.Combine(Path.GetTempPath(), "darkraise-win32ui-native-references-<guid N>.json")`, holding `Serialize(measured)`.

## Assumptions (evidence)

- A Roslyn compilation of Win32UI's sources on Linux without generators binds every native reference: probe 2026-12-10 (spec §Riskiest assumption) — 1,074 files, 325 generator-caused errors, 13.5 s, 530 / 736 / 274 / 179 references in 111 files. Of the unbound names, none is a native type's name or a member reached through a native type; the two JSON-context `Default` names share their text with a member of the native `GdiplusStartupInput` (`Core/NativeStructs.cs`) and several `Default` enum members in `Graphics/Direct2D/D2D1Structs.cs`, which is why the `Unresolved` rule in Contracts looks only at type names and native-qualified members (plan review 2026-12-10, Critical finding).
- `tests/Darkraise.Tests` already references Microsoft.CodeAnalysis.CSharp at `$(RoslynTestVersion)` = 5.9.0: `tests/Darkraise.Tests/Darkraise.Tests.csproj:20`, `tests/Directory.Build.props:7`.
- `CallSiteCensus.RepositoryRoot()`, `ImplicitUsings` and `PreprocessorSymbols` exist in `tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs` (`RepositoryRoot` is public; the two arrays are private and Task 1 makes them `internal`, nothing else in that file changes).
- No Win32UI file imports the native declarations with `using static` (`rg 'using static Darkraise\.Win32UI\.(Core\.Native|Graphics\.Direct2D)' src/Darkraise.Win32UI`, 0 files, 2026-12-10).
- `Darkraise.Tests` references the `Darkraise` project, so `Darkraise.dll` sits beside the test assembly: `tests/Darkraise.Tests/Darkraise.Tests.csproj:28`.
- Plan review round 1 scored executability 9 (borderline): its Critical finding and both Important findings were fixed in place (the `Unresolved` rule, `IsCounted`, the fixture's coverage of every category rule), and the review cap at depth light allows no second round; the pending decision `plan-review-cap` carries it to the Fable batch.

## Task index

1. Counter and its rules
2. Baseline format and comparison
3. The ratchet on the real tree

---

### Task 1: Counter and its rules

**Files:**
- Create: `tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs`
- Modify: `tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs` (`ImplicitUsings` and `PreprocessorSymbols` from `private` to `internal`)
- Test: `tests/Darkraise.Tests/Portability/Win32UINativeReferenceCounterTests.cs`

**Interfaces:**
- Consumes: `CallSiteCensus.ImplicitUsings`, `CallSiteCensus.PreprocessorSymbols`.
- Produces: `NativeReferenceCount`, `Win32UINativeReferences` (Contracts).

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

The tests feed `Count` a small in-memory tree laid out like Win32UI (paths relative to the root):
`Core/NativeMethods.User32.cs` declares `internal static partial class NativeMethods` with `[LibraryImport("user32")] internal static partial int GetCursorPos(out POINT p);` and a non-extern `internal static int CursorX() { GetCursorPos(out POINT p); return p.X; }`;
`Core/NativeConstants.cs` declares `internal static class NativeConstants { internal const int WM_PAINT = 0x000F; internal static readonly int SM_CX = 0; internal static int Dpi => 96; }`;
`Core/NativeStructs.cs` declares `internal struct POINT { public int X; public int Y; public static POINT Default => default; }`, `internal enum WindowStyle { None }` and `internal delegate nint WndProc(nint h);`;
`Graphics/Direct2D/DWriteTextMeasurer.cs` declares `internal sealed class DWriteTextMeasurer { internal static DWriteTextMeasurer Instance { get; } = new(); internal float Measure() => 0; internal static float Scale() => 1; }`.
All four sit in namespace `Fixture.Core` or `Fixture.Graphics.Direct2D`.

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Portability/Win32UINativeReferenceCounterTests.cs::Counts_each_category_in_a_counted_file` (unit): given the fixture plus `Controls/Button.cs` (namespace `Fixture.Controls`, `using Fixture.Core; using Fixture.Graphics.Direct2D;`) whose method body is `NativeMethods.GetCursorPos(out POINT p); _ = NativeMethods.CursorX(); _ = NativeConstants.WM_PAINT; _ = NativeConstants.SM_CX; _ = NativeConstants.Dpi; _ = p.X; WindowStyle s = WindowStyle.None; WndProc? w = null; _ = DWriteTextMeasurer.Instance.Measure(); _ = DWriteTextMeasurer.Scale();`, asserts `Files` is exactly `{"Controls/Button.cs": {"constant": 4, "direct2d": 4, "pinvoke": 2, "type": 4}}` and `Unresolved` is empty — pinvoke `GetCursorPos`, `CursorX`; constant `WM_PAINT`, `SM_CX`, `Dpi`, the enum member `None`; type `POINT`, `WindowStyle` twice, `WndProc`; direct2d `DWriteTextMeasurer` twice, `Instance`, `Scale`; `NativeMethods`, `NativeConstants`, `p.X` and the instance call `Measure` are not counted; fails today because `Win32UINativeReferences` does not exist.
- `...::Skips_declaration_homes_and_platform_folders` (unit): given the fixture plus the same body in `Automation/Finder.cs`, `AutomationApp/Script.cs`, `Imaging/Codec.cs`, `Platform/Windows/Host.cs` and `Graphics/Direct2D/Other.cs`, asserts `Files` is empty; fails today for the same reason.
- `...::Lists_unbound_native_names` (unit): given the fixture plus `Controls/Lost.cs` (namespace `Fixture.Controls`, `using Fixture.Core;` absent) declaring two fields `POINT _p; POINT _q;` and the body `Fixture.Core.NativeMethods.Missing();`, asserts `Unresolved` is exactly `["Controls/Lost.cs: Missing", "Controls/Lost.cs: POINT"]` (one entry per distinct name); fails today for the same reason.
- `...::Ignores_other_unbound_names` (unit): given the fixture plus `Controls/Other.cs` declaring `internal partial class FooJsonContext { }` and the body `_ = nameof(Missing); _ = FooJsonContext.Default;` (no `Missing`, no `Default` member on `FooJsonContext`, while the native `POINT` declares a `Default`), asserts `Unresolved` is empty and `Files` has no `Controls/Other.cs` key; fails today for the same reason.
- `...::IsCounted_follows_the_contract_patterns` (unit, theory): asserts `IsCounted` is false for `Core/NativeMethods.Gdi32.cs`, `Core/NativeStructs.User32.cs`, `Core/OleInterfaces.cs`, `Graphics/Direct2D/D2D1Interfaces.cs`, `Automation/Input/Mouse.cs`, `Platform/Windows/Host.cs` and true for `Core/NativeWindow.cs`, `Core/NativeKeyEvent.cs`, `Controls/Window.cs`, `Git/WindowsProcessLauncher.cs`; fails today for the same reason.
- `...::CountDirectory_skips_build_output_and_uses_slash_keys` (unit): in a new directory under `Path.GetTempPath()` writes the fixture files plus `Controls/Deep/Button.cs` (the Button body above), `obj/Debug/Gen.cs` and `bin/Release/Gen.cs` (each with that body too); asserts `CountDirectory` returns exactly one key, `Controls/Deep/Button.cs`, with the Button counts; deletes the directory; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core 'FullyQualifiedName~Win32UINativeReferenceCounterTests'`
Expected: FAIL — the build fails because `Win32UINativeReferences` is not defined.

- [ ] **Step 3: Implement**

1. In `CallSiteCensus`, change the two arrays `ImplicitUsings` and `PreprocessorSymbols` from `private static readonly` to `internal static readonly`; nothing else in that file changes.
2. In `Win32UINativeReferences.cs` declare `NativeReferenceCount` and `Win32UINativeReferences` exactly as Contracts states, with the homes and folders as the two lists.
3. `Count` parses each source with the Contracts' parse options and the source's path, adds the global-usings tree, and builds the compilation with the Contracts' options and references.
4. The native type names are the simple names of every type declared in a home's syntax trees (nested types included).
5. For each counted tree, take every `SimpleNameSyntax`, bind it with `GetSymbolInfo` (`Symbol`, else the first `CandidateSymbols`), and classify per spec §3.1: a reduced extension method by `ReducedFrom`; the declaring location's path decides Win32 home versus `Graphics/Direct2D/`; a static class is not counted; a method counts when static or extern; a field counts when const or static; a property when static; a type always. Instance members are not counted.
6. An unbound name adds `<path>: <name>` to `Unresolved` (deduplicated) only under the two cases of the Contracts' `Unresolved` rule; any other unbound name is ignored. `IsCounted` decides which trees are walked.
7. `CountDirectory` enumerates `*.cs` recursively, skips any path with a `bin` or `obj` segment, converts each path to root-relative `/` form, and calls `Count`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core 'FullyQualifiedName~Win32UINativeReferenceCounterTests'`
Expected: PASS — every result of `Win32UINativeReferenceCounterTests` passes (the theory reports one result per row).

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs tests/Darkraise.Tests/Portability/Win32UINativeReferenceCounterTests.cs tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs
git add tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs tests/Darkraise.Tests/Portability/Win32UINativeReferenceCounterTests.cs tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs
git commit -m "test(portability): count Win32UI native references"
```

### Task 2: Baseline format and comparison

**Files:**
- Create: `tests/Darkraise.Tests/Portability/NativeReferenceBaseline.cs`
- Test: `tests/Darkraise.Tests/Portability/NativeReferenceBaselineTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: `NativeReferenceBaseline` (Contracts).

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Portability/NativeReferenceBaselineTests.cs::Compare_reports_each_difference` (unit, theory): baseline `{"A.cs": {"pinvoke": 2}, "B.cs": {"type": 1}}` against measured rows, asserting the exact `Compare` output: equal → `[]`; `A.cs pinvoke` 3 → `["A.cs pinvoke: baseline 2, measured 3 (added native reference)"]`; `A.cs pinvoke` 1 → `["A.cs pinvoke: baseline 2, measured 1 (lower the baseline)"]`; a new `C.cs constant` 4 with the rest equal → `["C.cs constant: baseline 0, measured 4 (added native reference)"]`; `B.cs` absent with the rest equal → `["B.cs type: baseline 1, measured 0 (lower the baseline)"]`; fails today because `NativeReferenceBaseline` does not exist.
- `...::Serialize_writes_the_sorted_format` (unit): given files `{"b/Z.cs": {"type": 3, "constant": 0}, "a/Y.cs": {"pinvoke": 1, "direct2d": 2}, "c/E.cs": {}}`, asserts the exact text `{\n  "schemaVersion": 1,\n  "files": {\n    "a/Y.cs": {\n      "direct2d": 2,\n      "pinvoke": 1\n    },\n    "b/Z.cs": {\n      "type": 3\n    }\n  }\n}\n`; fails today for the same reason.
- `...::Parse_reads_what_Serialize_writes` (unit): `Parse(Serialize(x))` equals `x` for the non-zero files above; fails today for the same reason.
- `...::Parse_refuses_another_schema_version` (unit): `Parse("{\"schemaVersion\": 2, \"files\": {}}")` throws `InvalidDataException`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core 'FullyQualifiedName~NativeReferenceBaselineTests'`
Expected: FAIL — the build fails because `NativeReferenceBaseline` is not defined.

- [ ] **Step 3: Implement**

1. `Parse` reads with `JsonDocument`: `schemaVersion` must be the number 1, else `InvalidDataException`; `files` is an object of objects of integers.
2. `Serialize` writes with `Utf8JsonWriter` (`Indented = true`, two-space indent), sorting files and categories with `StringComparer.Ordinal`, dropping zero counts and then empty files, and normalising line ends to `\n` with one trailing `\n` so the output is the same on Windows.
3. `Compare` walks the ordinal union of files, then of categories, treating a missing side as 0, and emits the Contracts' two line forms.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core 'FullyQualifiedName~NativeReferenceBaselineTests'`
Expected: PASS — every result of `NativeReferenceBaselineTests` passes (the theory reports one result per row).

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Portability/NativeReferenceBaseline.cs tests/Darkraise.Tests/Portability/NativeReferenceBaselineTests.cs
git add tests/Darkraise.Tests/Portability/NativeReferenceBaseline.cs tests/Darkraise.Tests/Portability/NativeReferenceBaselineTests.cs
git commit -m "test(portability): read and compare the native baseline"
```

### Task 3: The ratchet on the real tree

**Files:**
- Create: `tests/Darkraise.Tests/Portability/Win32UINativeReferenceTests.cs`
- Create: `tests/Darkraise.Tests/Portability/win32ui-native-references.json`
- Modify: `CLAUDE.md` (Testing & Build Gotchas: one bullet)

**Interfaces:**
- Consumes: `Win32UINativeReferences.CountDirectory`, `NativeReferenceCount`, `NativeReferenceBaseline` (Contracts).
- Produces: the baseline file and the measured file (Contracts).

**Items:** 1
**Depends on:** Task 1, Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Portability/Win32UINativeReferenceTests.cs::Win32UI_native_references_match_the_baseline` (integration): counts `<repository>/src/Darkraise.Win32UI` with `CountDirectory`; first prints through `ITestOutputHelper` the Contracts' output lines; then asserts `Unresolved` is empty (failing with its entries listed); reads the baseline file and asserts `Compare` is empty; on a difference writes `Serialize(measured)` to the Contracts' measured file and fails with the `Compare` lines followed by `measured baseline written to <path>`; a missing baseline file reads as an empty baseline. Fails today because `Win32UINativeReferenceTests` does not exist.
- `...::A_difference_writes_the_measured_file_outside_the_repository` (unit): calls the test class's internal helper that writes the measured file with a one-file dictionary; asserts the returned path is under `Path.GetTempPath()`, is not under `CallSiteCensus.RepositoryRoot()`, and the file's text equals `Serialize` of that dictionary; deletes the file; fails today because the helper does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core 'FullyQualifiedName~Win32UINativeReferenceTests'`
Expected: FAIL — the build fails because the test class and its helper do not exist.

- [ ] **Step 3: Implement**

1. Write the test class with the helper `WriteMeasured` and the output lines per Contracts.
2. Run the first test once with no baseline file: it fails with the full `Compare` list (every count a rise from 0) and the measured path; copy that measured file to `tests/Darkraise.Tests/Portability/win32ui-native-references.json`. Do not hand-edit it.
3. Add to `CLAUDE.md` under Testing & Build Gotchas one bullet: `Win32UINativeReferenceTests` (portable core suite) counts native references in `src/Darkraise.Win32UI` outside the platform folders against `tests/Darkraise.Tests/Portability/win32ui-native-references.json`; any difference fails, a rise as an added native reference and a fall until the baseline is lowered; the failure names a measured file under the temporary directory, and lowering the baseline is copying that file over the committed one in the same commit.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core 'FullyQualifiedName~Win32UINativeReferenceTests' --trx "$TMPDIR/ratchet-trx"`
Expected: PASS, 2 tests; the TRX report's output for the ratchet test (a passing test's output does not reach the console log) shows the four category totals and the file count, which match the probe's order of magnitude (about 530 / 736 / 274 / 179 in about 111 files); the printed `elapsed:` line reads under 60 s in this Debug run (A11). Then change one counted file by adding `_ = NativeMethods.GetCursorPos(out _);` inside a method of `src/Darkraise.Win32UI/Controls/Window.cs` (it already imports the native namespace), rerun, see the failure name `Controls/Window.cs pinvoke` and the measured path, and revert the change with `git checkout -- src/Darkraise.Win32UI/Controls/Window.cs` (A2; nothing under `src/` is committed).

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Portability/Win32UINativeReferenceTests.cs
git add tests/Darkraise.Tests/Portability/Win32UINativeReferenceTests.cs tests/Darkraise.Tests/Portability/win32ui-native-references.json CLAUDE.md
git commit -m "test(portability): ratchet Win32UI native references"
```
