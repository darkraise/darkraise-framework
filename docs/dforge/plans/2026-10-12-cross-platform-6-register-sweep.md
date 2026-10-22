# Cross-platform spec 6 — the register sweep Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Clear the bounded rows of the cross-platform register in one branch: both test projects build strict, eighteen lane fixes and test gaps land in parallel, darkfoto follows the new benchmark rows, and the CHANGELOG, comments and register record it all.

**Architecture:** Wave 1 (Tasks 1 to 7) runs serially in the framework checkout. It records baselines, fixes the 178 strict-analysis warnings of `Darkraise.Tests` and `Darkraise.Win32UI.Tests`, then turns both strict. Wave 2 (Tasks 8 to 25) is six lanes in six sub-waves of three, each task in its own worktree and owning its files: PNG and core codecs, the Windows imaging backends, benchmarks, tooling and CI, automation lifecycle and flakes, and text and mod tools. Wave 3 (Tasks 26 to 28) runs serially: darkfoto's benchmark list, the documentation pass, then the acceptance run and the register.

**Tech Stack:** .NET 10 SDK (`net10.0`, `net10.0-windows`), C# latest, Roslyn analyzers (`AnalysisLevel=latest-recommended`), xUnit v3 on Microsoft Testing Platform, Git Bash, `rg`, `sed`, Python 3 (one asset), csharpier, git worktrees.

**Spec:** docs/superpowers/specs/2026-10-12-cross-platform-6-register-sweep-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the plan runs parallel waves (spec §7), which only the subagent controller can do; no task is heavy.

**Plan review:** 2026-10-12 — dr-superpowers:judge-opus — executability 14 / coherence 17 / coverage 17 / assumptions 16 (round 2)

**Parallelism:** waves — 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8-9 | 10 | 11-12 | 13 | 14-16 | 17-19 | 20-22 | 23-25 | 26 | 27 | 28

**Integration check:** `bash tools/build.sh && bash tools/test.sh --project core,win32ui --exclude-trait Category=Corpus`

**Worktree setup:** none

## Global Constraints

- Repositories: framework `FW` = `C:/Repositories/Personal/darkraise-framework`; darkfoto `DF` = `C:/Repositories/Personal/darkfoto`. darkraise-modder is not edited by this plan (its rows are a modder-repo session).
- Branches: Task 1 creates the in-place branch `feat/cross-platform-6-sweep` in `FW` from `master`. Task 26 creates `feat/cross-platform-6-sweep` in `DF` from `main`. Tasks 1 to 7 and 26 to 28 work in `FW` itself (Task 26 also in `DF`), never in a worktree, because darkfoto builds against the `FW` path. Tasks 8 to 25 work in the worktree their dispatch names, every path below is relative to that worktree's root, and they edit no file outside their **Files** block.
- Ledger directory `L` = `C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-12-cross-platform-6-register-sweep` (git-ignored). Shell state does not persist between Bash calls: a call that uses `L` or another variable defines it first.
- **Serial tasks (1 to 7, 26 to 28):**
  - `BUILD` means `bash tools/build.sh`, the whole solution. Read the `errors: N  warnings: N` line.
  - `TEST <suite> [text]` means `bash tools/test.sh --project <suite> --exclude-trait Category=Corpus [text]`. The suite is `core` or `win32ui`; the text filters by fully qualified name. Read `<suite>: passed`.
  - `SUITES` means `bash tools/test.sh --project all`. Start it as a background Bash task with a 3600000 ms timeout, wait for it with the Monitor tool, and read the three `passed` lines.
- **Lane tasks (8 to 25) never run** `tools/test.sh`, `tools/build.sh`, `tools/bench-imaging.sh`, `tools/capture.sh`, `tools/app.sh` or `dotnet build-server shutdown`. Those kill test processes and build servers by name, so in one lane they would kill another lane's run. From the worktree root, lanes use only these four:
  - `CBUILD`: `timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj --disable-build-servers --nologo -v q 2>&1 | grep -E ": (error|warning) " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'`. Expected: prints nothing.
  - `CTEST <text>`: `timeout 1800 tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests.exe --no-ansi --filter "FullyQualifiedName~<text>" 2>&1 | grep -aE '^failed |^\s+(total|failed|succeeded|skipped):|^\s+(Assert\.|Expected|Actual)'`. Read `failed: 0`. Run `CBUILD` first, because `CTEST` does not build.
  - `WBUILD`: the same as `CBUILD` for `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`.
  - `WTEST <text>`: the same as `CTEST` for `tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows/Darkraise.Win32UI.Tests.exe`.
  - Lane B (Tasks 19 and 23) also builds and runs the benchmark runner exactly as its steps say.
  - Task 10 runs alone in its wave (its subject is `tools/test.sh`), so it may run `tools/test.sh` from its worktree.
- **How lane tests stay apart:** each lane builds in its own worktree without build servers, and every temporary file or directory a new test creates has a fresh GUID in its name. A test that fails because a machine-wide resource is busy (the clipboard, a global hotkey, the foreground window) is run once more alone; if it passes alone, the report notes a concurrent-run collision and the task continues. A lane worktree may lack the Git LFS corpus, so no lane runs a `Category=Corpus` class. Until Task 22 (row 78) lands, a `Formats` test that fails in a lane's run may be the known fault-channel race (`FaultChannelIsolationTests` arms an unscoped `save.temp-write` fault): rerun the failing test once; if it passes, the report notes the race and the task continues (spec §7).
- **Tests never create a real popup or window HWND**; use the existing `*ForTest` seams. Theme tests carry `[Collection("ThemeManager")]`.
- **TDD:** every step that says "red first" runs the new test before the fix and pastes the failing line into the task report. A test that pins existing behaviour is checked red by the mutation its task names, applied, run and reverted, with both outputs in the report.
- **Suppressions:** Tasks 3 and 7 add `NoWarn $(NoWarn);CA1707;CA1861` to their project, exactly as `Darkraise.Imaging.Editor.Tests.csproj` has it. No task adds any other `[SuppressMessage]`, `#pragma warning disable`, `NoWarn` entry or `.editorconfig` line.
- **Public API:** only the changes this plan names are made (Contract C4). Lane tasks change no other public or protected name, signature or type.
- **Formatting:** run `csharpier format` (the standalone CLI, never `dotnet csharpier`; width 130) on every `.cs` file a task created or changed, before its commit.
  - In `FW`: `git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format`.
  - In a lane worktree, csharpier skips files under git-ignored folders, so pass an empty ignore file: `: > "$TEMP/no-ignore"; git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format --ignore-path "$TEMP/no-ignore"`. Expect `Formatted N files` with N above 0.
- **Comments:** only those the plan's code carries. Never name a task, a lane, a register row or this plan in a comment. Edit `.csproj`, `.md`, `.yml` and `.json` files with the Edit tool.
- **Commits** are local and conventional (`<type>(<scope>): <subject>`, 50 characters max, imperative). Never push, never merge by hand. `docs/superpowers/` is git-ignored, and only Task 28 adds a file there, with `git add -f`.
- Line numbers in this plan are those of `master` at `c6f2d0cb`. They shift as tasks land: find a site by the quoted text, never by the number alone.
- After any `dotnet build` or test in a serial task, run `dotnet build-server shutdown`; the `tools/` scripts do it themselves.

## Contracts

- **C1 — Baselines** (Task 1; read by Tasks 7 and 28): `L/baseline.md`. It holds one line per suite, `<suite> total <N> failed <N> skipped <N>`, for `core`, `win32ui` and `editor` at `c6f2d0cb`, copied from the `SUITES` output.
- **C2 — Collection definition names** (Tasks 3 and 7): every xUnit `[CollectionDefinition]` marker class named `<Name>Collection` that `CA1711` flags becomes `<Name>CollectionDefinition`. Its collection name string is unchanged, and every reference to the class by name (`BenchmarkRowsCollection.Name`, `VerificationHooksCollection`) follows the rename.
- **C3 — Synthetic PNG for benchmarks** (Task 19; used by Task 23): `tests/Darkraise.Imaging.Benchmarks/Rows/SyntheticPng24.cs`, `namespace Darkraise.Imaging.Benchmarks.Rows`, `internal static class SyntheticPng24`:
  - `public const int Width = 6000;`
  - `public const int Height = 4000;`
  - `public static string Write(int width, int height)`: writes `PngBuilder.FromBgra8(SyntheticImage.Bgra8(width, height, seed: 11), new SizeI(width, height))` to `Path.Combine(Path.GetTempPath(), $"df-pngbench-{Guid.NewGuid():N}.png")` and returns that path. The caller deletes the file.
- **C4 — Public changes for the CHANGELOG** (Task 27 writes them):
  - `WindowsImageCodecs` and DirectWrite text layouts throw `ObjectDisposedException` after `Dispose` (Task 9).
  - `DibV5.Encode` and `EncodeLegacyDib` throw `ArgumentOutOfRangeException` for an empty size and `ArgumentException` for a short buffer (Task 11).
  - The BMP `CodecDescriptor` reports `CanEncode` false (Task 14).
  - `EpubFile.AbsolutePath`, `Href`, `MimeType` and `Content` are `required` (Task 16).
  - `ScriptBase.Dispose` and `ExitScript` share one teardown (Task 13).
  - New benchmark rows `export.estimate.ms`, `open.png24` and `export.png24` (Tasks 19 and 23).
- **C5 — Benchmark rows** (Tasks 19 and 23; used by Task 26): `ExportEstimateLatencyBenchRow` (`export.estimate.ms`), `OpenPng24BenchRow` (`open.png24`) and `ExportPng24BenchRow` (`export.png24`), all in `namespace Darkraise.Imaging.Benchmarks.Rows`, each with a public parameterless-default constructor and listed in `ImagingBenchmarks.Rows()` in that order after `new ExportEstimateBenchRow()`.
- **C6 — Script teardown bound** (Task 13): `ScriptBase.TeardownWait`, `internal static readonly TimeSpan` of 5 seconds.

## Assumptions (evidence)

- Wave 1's warning list is `docs/superpowers/notes/2026-10-12-cross-platform-6-test-warning-inventory.txt`, 178 lines in 73 files. It was measured on 2026-10-12 with `dotnet build --no-incremental -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false` of each test project, keeping only lines under `tests/`.
- `bash tools/build.sh` on `c6f2d0cb` printed `errors: 0  warnings: 43` (2026-10-12); deduplicated, that is 22 warnings, 15 of them `IL2026`/`IL3050` in four samples (spec §11 item 2).
- .NET 10.0.12's `ZLibStream` returns partial output without an exception for a truncated stream and for a stream missing its four-byte trailer (pwsh 7.6.3 probe, 2026-10-12; spec §11 item 5).
- `EncodeAsync`'s clipboard region is never 0x0 (`ClipboardCodec.cs` `FlattenScope`: "an out-of-canvas selection still yields a paste-able buffer, never a 0x0 encode"), and the editor's two `catch (FileFormatException)` sites wrap decode paths only (`ClipboardService.cs:145`, `ClipboardCommandRegistrar.cs:203`). So moving the encoders' caller errors to `ArgumentException` changes no host behaviour.
- `CodecDescriptor.CanEncode` is read by no code in `src/`, darkfoto's `src/` or the modder's `src/` (`rg CanEncode`, 2026-10-12).
- `TestEngines.Text` is DirectWrite in `Darkraise.Win32UI.Tests` (`WindowsTestBackends.cs` registers it at module load) and the fake backend in `Darkraise.Tests`.
- `TwoLayerRgb8` paints only tile (0, 0) of layer B with the byte 0x7F (`TestDocs.cs:32-40`, `:74-91`); a 64 px document lies inside that tile.
- `DfpPreview` box-downscales by an integer factor (`DfpPreview.cs:46-55`), so a uniform region keeps its exact value; 1024 px at `PreviewMaxEdge: 100` is factor 11, 94 px.
- `ExportService.EstimateSizeAsync` caches per revision and settings (`ExportService.cs:85`), so each timed estimate run in Task 19 uses a fresh engine and document.
- `UiThreadWatchdog.Start` and `Stop` are called only by `UiThreadWatchdogTests` (`rg`, 2026-10-12), so the timeout change needs no collection.
- darkfoto lists every bench row by id in `DfverifyCommandTests.BenchRows_IncludeEveryShippedRowId` and requires the lists to match both targets files in `BenchRows_CoverEveryTargetInBothFiles` (`DF/tests/Darkfoto.App.Tests/DfverifyCommandTests.cs:33-95`).
- Benchmark targets set in Tasks 19 and 23 gate only on the reference machine (`targets/imaging-benchmarks.json` `reference`). Spec §4.3 gives them `open.jpeg24`'s headroom: its target over its measured median. No fixed ratio is recorded (`docs/superpowers/notes/2026-10-08-imaging-4-3-checkpoint.md` shows medians of 288 and 325 ms against 1000, ratios 3.5 and 3.1), so each task measures `open.jpeg24` in the same run as its own rows and computes R = 1000 / that median. The run shares the machine with other lanes, and measuring both in one run puts the same load on both, so R absorbs it. `open.jpeg24` writes its own synthetic JPEG to the temp folder (`OpenJpeg24BenchRow.cs`), so a worktree without the LFS corpus can run it.
- unverified — Task 18 verifies it: each of the six compositing paths creates a text layout after the document is built (none is served from a cache filled by `AddLayerCommand`).

## Task index

1. Branch, baselines and stale output
2. Darkraise.Tests: indexers, dispose and sealing
3. Darkraise.Tests: the remaining rules and the switch
4. Darkraise.Win32UI.Tests: culture and string rules
5. Darkraise.Win32UI.Tests: interop and numbers
6. Darkraise.Win32UI.Tests: types and members
7. Darkraise.Win32UI.Tests: collection definitions and the switch
8. PNG filter and row converter guards
9. Windows imaging backends refuse use after dispose
10. tools/test.sh: empty project, cleanup trap, trait names, repeated shards
11. PNG and DIB caller errors, truncated zlib metadata
12. DirectWrite and WIC backend tests
13. ScriptBase: one guarded teardown
14. Codec registry: BMP encode, probe sources, signature comment
15. Oriented sink strides and depths, TIFF and GIF refusals
16. EpubFile required members and OPF comments
17. A valid demo solid.png and a stricter parity walk
18. Every compositing path uses the runtime's text backend
19. export.estimate.ms and the synthetic PNG
20. Exact pixels instead of non-zero checks
21. Fake text backend: wrapping, breaks, ranges, depth, transform
22. Timer, watchdog and fault-channel flakes
23. open.png24 and export.png24 rows
24. Workflow permissions, timeout and a long comment
25. EPUB fallbacks, HTML collections and ModComparator culture
26. darkfoto measures the new rows
27. CHANGELOG, CLAUDE.md and comments
28. Acceptance run and register

---

### Task 1: Branch, baselines and stale output

**Files:**
- Create: `L/baseline.md` (git-ignored ledger)
- Delete: `tests/Darkraise.Tests/bin/Debug/net10.0-windows`, `tests/Darkraise.Tests/bin/Release/net10.0-windows` (git-ignored build output)

**Interfaces:**
- Consumes: none
- Produces: Contract C1; the branch `feat/cross-platform-6-sweep`

**Items:** 13

**Depends on:** none
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Cut the branch**

```bash
cd /c/Repositories/Personal/darkraise-framework
git status --short   # expected: prints nothing
git switch master && git switch -c feat/cross-platform-6-sweep
```

- [ ] **Step 2: Run the baseline suites** — `SUITES` (background, Monitor). Expected: `core: passed`, `win32ui: passed`, `editor: passed`. If one fails, rerun only that suite once. A failure that repeats is reported as BLOCKED with its `failed` lines, and the plan stops.

- [ ] **Step 3: Write `L/baseline.md`** with the Write tool, one line per suite from the totals `tools/test.sh` printed. For example `core total 5390 failed 0 skipped 18`, using the real numbers. The editor line sums its shards: the script prints `editor: N tests in 11 shards`, and skipped is the sum of the shard lines' `skipped`.

- [ ] **Step 4: Delete the stale output** (row 13: left from when `Darkraise.Tests` targeted `net10.0-windows`; no project copies a `bin` folder):

```bash
cd /c/Repositories/Personal/darkraise-framework
rm -rf tests/Darkraise.Tests/bin/Debug/net10.0-windows tests/Darkraise.Tests/bin/Release/net10.0-windows
test ! -e tests/Darkraise.Tests/bin/Debug/net10.0-windows && test ! -e tests/Darkraise.Tests/bin/Release/net10.0-windows && echo gone   # expected: gone
find tests -path '*/bin/*' -type d -name bin | head   # expected: prints nothing (no nested bin folders)
```

- [ ] **Step 5: No commit** — nothing tracked changed. Report the baseline lines.

---

### Task 2: Darkraise.Tests: indexers, dispose and sealing

**Files:**
- Modify: the `tests/Darkraise.Tests/**` files the inventory lists for `CA1826`, `CA1816`, `CA1859` and `CA1852` (41 sites)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 98

**Depends on:** Task 1
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 1 - coupling 0 - risk 0 = 3

- [ ] **Step 1: List the sites**

```bash
cd /c/Repositories/Personal/darkraise-framework
rg '^tests/Darkraise\.Tests/.*warning (CA1826|CA1816|CA1859|CA1852)' docs/superpowers/notes/2026-10-12-cross-platform-6-test-warning-inventory.txt
```

Expected: 41 lines (`CA1826` 26, `CA1816` 9, `CA1859` 3, `CA1852` 3).

- [ ] **Step 2: Apply each recipe at its site**, reading the line and column the inventory gives:
  - `CA1826` (an `Enumerable` method on an indexable collection): `x.First()` becomes `x[0]`, `x.Last()` becomes `x[^1]`, `x.FirstOrDefault()` becomes `(x.Count > 0 ? x[0] : null)` (or `default` for a value type), `x.LastOrDefault()` becomes `(x.Count > 0 ? x[^1] : null)`. A `First(predicate)` is never flagged and stays.
  - `CA1816` (`Dispose` does not call `GC.SuppressFinalize`): add `GC.SuppressFinalize(this);` as the last statement of that `Dispose()` method. An expression-bodied `public void Dispose() => X();` becomes a block with `X();` then `GC.SuppressFinalize(this);`.
  - `CA1859` (use the concrete type): change the flagged local, field, parameter or return type to the concrete type the message names, and adjust only that member's own uses.
  - `CA1852` (a type that can be sealed): add `sealed` after its access modifier.

- [ ] **Step 3: Build and test**

```bash
cd /c/Repositories/Personal/darkraise-framework
timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj --no-incremental -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false -nologo -v q 2>&1 | grep -oE "tests[\\/]Darkraise\.Tests[^(]*\([0-9]+,[0-9]+\): warning (CA1826|CA1816|CA1859|CA1852)" | sort -u | wc -l
dotnet build-server shutdown
```

Expected: `0`. Then `TEST core`. Expected: `core: passed` (this total leaves out the corpus classes, so it is not compared with C1; Task 7 compares the totals).

- [ ] **Step 4: Format and commit**

```bash
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add tests/Darkraise.Tests
git commit -m "test(core): fix indexer, dispose, seal warnings"
```

---

### Task 3: Darkraise.Tests: the remaining rules and the switch

**Files:**
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj`
- Modify: `tests/Darkraise.Tests/Games/SpaceRanger/HaiStreamWriterTests.cs`, `ModScannerTests.cs`, `QmmReaderTests.cs`, `Quests/QuestBytes.cs`
- Modify: `tests/Darkraise.Tests/Jobs/Server/JobExecutorTests.cs`, `tests/Darkraise.Tests/Telegram/Commands/CommandDispatcherTests.cs`, `tests/Darkraise.Tests/Text/Html/HtmlExtensionsTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/VerificationHooksCollection.cs` and the files that name its class

**Interfaces:**
- Consumes: none
- Produces: Contract C2 (for `Darkraise.Tests`)

**Items:** 98, 100

**Depends on:** Task 2
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Fix the eight remaining sites**
  - `HaiStreamWriterTests.cs:67` (`CS8602`, column 33): the receiver at that column is a nullable local the test has just produced. Add `!` after it (`source!.TryReadFrame(...)`).
  - `ModScannerTests.cs:71` (`CS8602`, column 31): `result.Data[0]` becomes `result.Data![0]`.
  - `QmmReaderTests.cs:13` and `Quests/QuestBytes.cs:8` (`CA1001`): the class owns a `BinaryWriter` over a `MemoryStream`. Make it implement `IDisposable` with `public void Dispose() => _w.Dispose();`, since the writer closes its stream. Each `new Writer()` or `new QuestBytes()` local in the tests becomes a `using var` declaration.
  - `JobExecutorTests.cs:39` and `:85` (`CA2211`): `public static bool ReturnedNormally;` becomes `public static bool ReturnedNormally { get; set; }`, and `ObservedCancellation` the same.
  - `CommandDispatcherTests.cs:163` (`CA2201`): `new Exception("test")` becomes `new InvalidOperationException("test")`.
  - `HtmlExtensionsTests.cs:1563` (`CA1806`): put `_ = ` in front of the expression statement that starts at that line.

- [ ] **Step 2: Rename the collection definition (C2)** — `tests/Darkraise.Tests/Imaging/VerificationHooksCollection.cs` becomes:

```csharp
using Xunit;

namespace Darkraise.Imaging.Tests;

[CollectionDefinition("VerificationHooks")]
public sealed class VerificationHooksCollectionDefinition { }
```

Then `rg -n "VerificationHooksCollection\b" tests/Darkraise.Tests` and replace each by-name use with `VerificationHooksCollectionDefinition`. A `[Collection("VerificationHooks")]` string stays. Rename the file with `git mv tests/Darkraise.Tests/Imaging/VerificationHooksCollection.cs tests/Darkraise.Tests/Imaging/VerificationHooksCollectionDefinition.cs`.

- [ ] **Step 3: Turn the project strict** — in `tests/Darkraise.Tests/Darkraise.Tests.csproj`, add to the first `<PropertyGroup>`:

```xml
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <!-- CA1707: xUnit's Method_Scenario_Result names; CA1861: literal arrays in assertions. -->
    <NoWarn>$(NoWarn);CA1707;CA1861</NoWarn>
```

- [ ] **Step 4: Build and test** — `timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj --no-incremental -nologo -v q 2>&1 | grep -E ": (error|warning) " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; dotnet build-server shutdown`. Expected: prints nothing. Then `TEST core`. Expected: `core: passed` (not compared with C1: `TEST` leaves out the corpus classes).

- [ ] **Step 5: Format and commit**

```bash
git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format
git add -A tests/Darkraise.Tests
git commit -m "build(tests): make Darkraise.Tests build strict"
```

---

### Task 4: Darkraise.Win32UI.Tests: culture and string rules

**Files:**
- Modify: the `tests/Darkraise.Win32UI.Tests/**` files the inventory lists for `CA1305`, `CA1310`, `CA1304`, `CA1311`, `CA1865`, `CA1866` and `CA1845` (63 sites)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 98

**Depends on:** Task 3
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 1 - coupling 0 - risk 1 = 4

- [ ] **Step 1: List the sites** — `rg '^tests/Darkraise\.Win32UI\.Tests/.*warning (CA1305|CA1310|CA1304|CA1311|CA1865|CA1866|CA1845)' docs/superpowers/notes/2026-10-12-cross-platform-6-test-warning-inventory.txt`. Expected: 63 lines (`CA1305` 53, `CA1310` 4, `CA1845` 2, `CA1304`, `CA1311`, `CA1865` and `CA1866` 1 each).

- [ ] **Step 2: Apply the culture rule at each site.** Text a test compares with a literal, builds a key from, or parses is machine text. It gets `CultureInfo.InvariantCulture`, `StringComparison.Ordinal`, or `ToUpperInvariant()`/`ToLowerInvariant()` (`CA1304`/`CA1311`). Text a test shows a person, or a test whose subject is the current culture, gets `CultureInfo.CurrentCulture`. Recipes:
  - `CA1305` (`IFormatProvider`): `x.ToString()` becomes `x.ToString(CultureInfo.InvariantCulture)`; `string.Format(fmt, ...)` becomes `string.Format(CultureInfo.InvariantCulture, fmt, ...)`. An interpolated string passed where a `string` is expected becomes `string.Create(CultureInfo.InvariantCulture, $"...")`. `int.Parse(s)` becomes `int.Parse(s, CultureInfo.InvariantCulture)`. A `StringBuilder.Append($"...")` becomes `.Append(CultureInfo.InvariantCulture, $"...")`.
  - `CA1310` (`StartsWith`/`EndsWith`/`Compare` without a comparison): add `StringComparison.Ordinal`.
  - `CA1865`/`CA1866` (a one-character string): `StartsWith("x")` becomes `StartsWith('x')`.
  - `CA1845` (`Substring` in a concatenation or comparison): use `AsSpan(...)` with `string.Concat` or a span comparison, as the message suggests.
  - Add `using System.Globalization;` where a file gains its first `CultureInfo`.

- [ ] **Step 3: Build and test**

```bash
cd /c/Repositories/Personal/darkraise-framework
timeout 900 dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj --no-incremental -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false -nologo -v q 2>&1 | grep -oE "tests[\\/]Darkraise\.Win32UI\.Tests[^(]*\([0-9]+,[0-9]+\): warning (CA1305|CA1310|CA1304|CA1311|CA1865|CA1866|CA1845)" | sort -u | wc -l
dotnet build-server shutdown
```

Expected: `0`. Then `TEST win32ui`. Expected: `win32ui: passed` (not compared with C1: `TEST` leaves out the corpus classes).

- [ ] **Step 4: Format and commit** — `git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format`, `git add tests/Darkraise.Win32UI.Tests`, `git commit -m "test(win32ui): name the culture in test strings"`.

---

### Task 5: Darkraise.Win32UI.Tests: interop and numbers

**Files:**
- Modify: the inventory's `CA2020` sites (18) and `CS8778` sites (`TextBoxAltRoutingTests.cs`, `WindowAltWiringTests.cs`), `D2DOffscreenHarness.cs` (`CA1806` ×2), `AsyncContentTests.cs` (`CA2016`)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 98

**Depends on:** Task 4
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 1 - coupling 0 - risk 0 = 3

- [ ] **Step 1: List the sites** — `rg '^tests/Darkraise\.Win32UI\.Tests/.*warning (CA2020|CS8778|CA1806|CA2016)' docs/superpowers/notes/2026-10-12-cross-platform-6-test-warning-inventory.txt`. Expected: 28 lines.

- [ ] **Step 2: Apply each recipe**
  - `CA2020` (a conversion whose behaviour changed with built-in `nint`): when the flagged operand is a parameter or local declared `IntPtr`, declare it `nint` (one type, so callers and delegates are unaffected). A cast `(IntPtr)(<long expression>)` becomes `(nint)(<long expression>)`. Never wrap it in `checked(...)` or `unchecked(...)`.
  - `CS8778` (a constant that may overflow `nint`): `(IntPtr)0xC0380001L` becomes `unchecked((IntPtr)0xC0380001L)`. The 64-bit test process keeps the same value.
  - `CA1806` at `D2DOffscreenHarness.cs:111` and `:217`: `NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);` becomes `_ = NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);`.
  - `CA2016` at `AsyncContentTests.cs:157`: the lambda's `gate.Wait(TimeSpan.FromSeconds(5))` gains the cancellation token the enclosing call receives, as the message names it (`gate.Wait(TimeSpan.FromSeconds(5), <token>)`).

- [ ] **Step 3: Build and test** — the Task 4 Step 3 count with the rule list `(CA2020|CS8778|CA1806|CA2016)`. Expected: `0`. Then `TEST win32ui`. Expected: `win32ui: passed`.

- [ ] **Step 4: Format and commit** — `git commit -m "test(win32ui): fix nint and discarded-result warnings"`, after csharpier and `git add tests/Darkraise.Win32UI.Tests`.

---

### Task 6: Darkraise.Win32UI.Tests: types and members

**Files:**
- Modify: the inventory's `CA1816` (13), `CA1859` (10), `CA1822` (3), `CA1001` (2), `CA1852` (1) and `CA1051` (1) sites

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 98

**Depends on:** Task 5
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 1 - coupling 0 - risk 0 = 3

- [ ] **Step 1: List the sites** — `rg '^tests/Darkraise\.Win32UI\.Tests/.*warning (CA1816|CA1859|CA1822|CA1001|CA1852|CA1051)' docs/superpowers/notes/2026-10-12-cross-platform-6-test-warning-inventory.txt`. Expected: 30 lines.

- [ ] **Step 2: Apply each recipe**
  - `CA1816`, `CA1859`, `CA1852`: as in Task 2 Step 2.
  - `CA1822` (`MotionSettingsScope.cs:43`, `Plan6Tests.cs:33`, `VisualEffectRenderTests.cs:149`): add `static` after the member's access modifier, then replace instance receivers at its call sites with the type name. If the member implements an interface member or is `virtual`, `abstract` or `override`, leave it and report NEEDS_CONTEXT with its name.
  - `CA1001` (`NavigationHostTests.cs:16` and `:31`, a view owning a `Panel`): if `ViewBase<T>` has a `protected virtual void Dispose(bool disposing)`, override it to dispose `_root` when `disposing`, then call `base.Dispose(disposing)`. Otherwise implement `IDisposable` with `public void Dispose() => _root.Dispose();`.
  - `CA1051` (`Generators/CompiledLoginViewModel.cs:10`): `public object? Received;` becomes `public object? Received { get; set; }`. The `.draml` binding and `CompiledBindingTests` use it by name, so they compile unchanged.

- [ ] **Step 3: Build and test** — the Task 4 Step 3 count with `(CA1816|CA1859|CA1822|CA1001|CA1852|CA1051)`. Expected: `0`. Then `TEST win32ui`. Expected: `win32ui: passed`.

- [ ] **Step 4: Format and commit** — `git commit -m "test(win32ui): fix dispose, static, field warnings"`.

---

### Task 7: Darkraise.Win32UI.Tests: collection definitions and the switch

**Files:**
- Modify: `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`
- Modify: `Automation/Input/KeyboardInputTests.cs`, `Automation/Input/MouseTests.cs`, `Automation/Windows/PumpedTestWindow.cs`, `CodeClipboardTests.cs`, `InputStateTests.cs`, `Layout/LayoutPropertyTests.cs`, `StackLayoutTraceListenerTests.cs`, `UiZoomScope.cs` (all under `tests/Darkraise.Win32UI.Tests/`)
- Modify: `tests/Darkraise.Win32UI.Tests/Imaging/VerificationHooksCollection.cs`, `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkRowsCollection.cs`, and the files that name either class

**Interfaces:**
- Consumes: Contract C1
- Produces: Contract C2 (for `Darkraise.Win32UI.Tests`)

**Items:** 91, 98, 100

**Depends on:** Task 6
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Rename the flagged marker classes (C2).** At each of the eight `CA1711` sites, the flagged type is a `[CollectionDefinition("...")]` marker named `<Name>Collection` (for example `InputSinkCollection`, `LiveInputStateCollection`). Append `Definition` to its name and change nothing else, then fix any by-name reference that `rg -n "\b<OldName>\b" tests/Darkraise.Win32UI.Tests` finds. If a flagged type is not a collection definition, report NEEDS_CONTEXT with its name.

- [ ] **Step 2: Remove the two pragmas** — `Imaging/VerificationHooksCollection.cs` becomes:

```csharp
using Xunit;

namespace Darkraise.Imaging.Tests;

[CollectionDefinition("VerificationHooks")]
public sealed class VerificationHooksCollectionDefinition { }
```

and `Imaging/Benchmarks/BenchmarkRowsCollection.cs` becomes:

```csharp
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

// The row tests drive real gestures and time every frame; parallel collections would put their frames in
// competition with everything else.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BenchmarkRowsCollectionDefinition
{
    public const string Name = "Benchmark rows";
}
```

`git mv` each file to its class's new name. Replace `BenchmarkRowsCollection.Name` with `BenchmarkRowsCollectionDefinition.Name` and `VerificationHooksCollection` with `VerificationHooksCollectionDefinition` wherever `rg` finds them in `tests/Darkraise.Win32UI.Tests`.

- [ ] **Step 3: Turn the project strict** — in `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`, add the same three properties and comment as Task 3 Step 3, in its first `<PropertyGroup>`.

- [ ] **Step 4: Build the solution** — `BUILD`. Expected: `errors: 0`. The deduplicated warnings are exactly the 15 `IL2026`/`IL3050` sample warnings of spec §11 item 2:

```bash
cd /c/Repositories/Personal/darkraise-framework
log=$(ls -t .superpowers/run/build-*.log | head -1)
grep -oE "[A-Za-z]:[^(:]*\([0-9]+,[0-9]+\): warning [A-Z]+[0-9]+" "$log" | sort -u | grep -vE "samples[\\/].*warning IL(2026|3050)" | wc -l
```

Expected: `0`.

- [ ] **Step 5: Test** — `SUITES` (background, Monitor). Expected: three `passed` lines, totals equal to C1.

- [ ] **Step 6: Format and commit** — csharpier, `git add -A tests/Darkraise.Win32UI.Tests`, `git commit -m "build(tests): make Win32UI.Tests build strict"`.

---

### Task 8: PNG filter and row converter guards

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Png/PngFilters.cs`
- Modify: `src/Darkraise/Imaging/Formats/Png/PngRowConverter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/Png/PngFiltersTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/Png/PngRowConverterTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 45, 46

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing tests (red first).** In `PngFiltersTests.cs`, add a row to `Paeth_PicksTheNeighbourNearestTheGradient`:

```csharp
    [InlineData(12, 6, 10, 6)] // p = 8: above and upper-left both 2 away, nearer than left; the byte above wins
```

add `data.Add(type, unit, 0); // an empty row` beside `data.Add(type, unit, 1);` in `TypesAndUnits`, and add:

```csharp
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Unfilter_ANonPositiveUnit_IsRefused(int unit) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PngFilters.Unfilter(1, new byte[4], new byte[4], unit));

    [Fact]
    public void Unfilter_APreviousRowShorterThanTheRow_IsRefused() =>
        Assert.Throws<ArgumentException>(() => PngFilters.Unfilter(2, new byte[4], new byte[3], 1));
```

In `PngRowConverterTests.cs`, add three rows to `OutputFormat_IsBgra16ExactlyForSixteenBitImages` (`[InlineData(0, 2, false)]`, `[InlineData(0, 4, false)]`, `[InlineData(3, 4, false)]`) and these facts:

```csharp
    [Fact]
    public void Gray2_AKeyMatchIsTransparentBlack() =>
        Assert.Equal(
            new byte[] { 0, 0, 0, 255, 85, 85, 85, 255, 0, 0, 0, 0, 255, 255, 255, 255 },
            Convert(0, 2, 4, [0b00_01_10_11], transparency: [0, 2])
        );

    [Fact]
    public void Palette4_UnpacksFourBitIndices() =>
        Assert.Equal(
            new byte[] { 60, 50, 40, 255, 90, 80, 70, 255, 30, 20, 10, 255 },
            Convert(3, 4, 3, [0x12, 0x00], palette: [10, 20, 30, 40, 50, 60, 70, 80, 90])
        );

    [Fact]
    public void Convert_ARowShorterThanTheWidth_IsRefused() => Assert.Throws<ArgumentException>(() => Convert(2, 8, 2, [1, 2, 3]));

    [Fact]
    public void Convert_ADestinationShorterThanTheWidth_IsRefused()
    {
        var converter = new PngRowConverter(new PngHeader(2, 1, 8, PngColorType.Rgb, Interlaced: false), null, null);

        Assert.Throws<ArgumentException>(() => converter.Convert(new byte[6], 2, new byte[7]));
    }
```

- [ ] **Step 2: Run them to see the red** — `CBUILD`, then `CTEST Formats.Png.Png`. Expected failures: `Unfilter_ANonPositiveUnit_IsRefused` (unit 0 returns, unit -1 throws `IndexOutOfRangeException`), `Unfilter_APreviousRowShorterThanTheRow_IsRefused` (`IndexOutOfRangeException`), and both `Convert_...IsRefused` (`IndexOutOfRangeException`). The new Paeth row, the empty rows, `Gray2_AKeyMatch...`, `Palette4_...` and the `OutputFormat` rows pass: they pin existing behaviour.

- [ ] **Step 3: Write the guards.** At the top of `PngFilters.Unfilter`, before `int head`:

```csharp
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unit);
        if (previous.Length < row.Length)
            throw new ArgumentException(
                $"The row above has {previous.Length} bytes, fewer than the row's {row.Length}.",
                nameof(previous)
            );
```

At the top of `PngRowConverter.Convert`, before `int depth`:

```csharp
        int needed = _header.RowBytes(width);
        if (row.Length < needed)
            throw new ArgumentException($"The row has {row.Length} bytes; {width} pixels need {needed}.", nameof(row));
        long written = (long)width * OutputFormat.BytesPerPixel;
        if (destination.Length < written)
            throw new ArgumentException(
                $"The destination has {destination.Length} bytes; {width} pixels need {written}.",
                nameof(destination)
            );
```

- [ ] **Step 4: Run the tests** — `CBUILD`, `CTEST Formats.Png`. Expected: `failed: 0`.

- [ ] **Step 5: Check the pinning tests by mutation.** In `PngRowConverter.LowBitGray`, change `if (sample == _keyGray)` to `if (false)`. `CTEST PngRowConverterTests` then shows `Gray2_AKeyMatchIsTransparentBlack` and `Gray4_AKeyMatchIsTransparentBlack` failing. Revert, and rerun to `failed: 0`. Paste both outputs into the report.

- [ ] **Step 6: Format and commit** — csharpier with the ignore-path form; `git add src/Darkraise/Imaging/Formats/Png tests/Darkraise.Tests/Imaging/Formats/Png`; `git commit -m "fix(imaging): validate PNG unfilter and row sizes"`.

---

### Task 9: Windows imaging backends refuse use after dispose

**Files:**
- Modify: `src/Darkraise.Win32UI/Imaging/WindowsImageCodecs.cs`
- Modify: `src/Darkraise.Win32UI/Imaging/DirectWriteTextBackend.cs`
- Modify: `src/Darkraise.Win32UI/Imaging/Text/TextLayoutBuilder.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Windows/WindowsImageCodecsTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Contract C4 (`ObjectDisposedException` after `Dispose`)

**Items:** 33

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 2 = 4

- [ ] **Step 1: Write the failing tests (red first).** In `WindowsImageCodecsTests.cs`:

```csharp
    [Fact]
    public void AfterDispose_EveryCall_IsRefused()
    {
        var codecs = new WindowsImageCodecs();
        byte[] pixels = SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3);
        byte[] jpeg = codecs.EncodeJpeg(pixels, Size, 90, ChromaSubsampling.Y444, MetadataCarry.None);
        codecs.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
            codecs.Decode(jpeg, FileFormat.Jpeg, new MemoryRasterSink(), CancellationToken.None)
        );
        Assert.Throws<ObjectDisposedException>(() =>
            codecs.EncodeJpeg(pixels, Size, 90, ChromaSubsampling.Y444, MetadataCarry.None)
        );
        Assert.Throws<ObjectDisposedException>(() =>
            codecs.EncodeTiff(pixels, Size, TileFormat.Bgra8, TiffCompression.None, MetadataCarry.None)
        );
        Assert.Throws<ObjectDisposedException>(() => codecs.IsHeifDecoderInstalled());
    }

    [Fact]
    public void Dispose_Twice_DoesNotThrow()
    {
        var codecs = new WindowsImageCodecs();
        _ = codecs.EncodeJpeg(SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3), Size, 90, ChromaSubsampling.Y444, MetadataCarry.None);

        codecs.Dispose();
        codecs.Dispose();
    }
```

In `DirectWriteTextBackendTests.cs`:

```csharp
    [Fact]
    public void AfterDispose_EveryMember_IsRefused()
    {
        var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi);
        layout.Dispose();
        var region = new RectI(0, 0, 8, 8);

        Assert.Throws<ObjectDisposedException>(() => layout.Metrics);
        Assert.Throws<ObjectDisposedException>(() => layout.ClusterBoundaries());
        Assert.Throws<ObjectDisposedException>(() => layout.HitTestPoint(1, 1));
        Assert.Throws<ObjectDisposedException>(() => layout.HitTestTextPosition(0));
        Assert.Throws<ObjectDisposedException>(() => layout.HitTestTextRange(0, 1));
        Assert.Throws<ObjectDisposedException>(() =>
            layout.RasterizeToBuffer(region, 1.0, new byte[8 * 8 * 4], TileFormat.Bgra8, CancellationToken.None)
        );
    }
```

- [ ] **Step 2: Run them to see the red** — `WBUILD`, `WTEST Imaging.Windows`. Expected: both `AfterDispose_...` tests fail with an exception other than `ObjectDisposedException`, or with no exception (`IsHeifDecoderInstalled` returns false). `Dispose_Twice_DoesNotThrow` may pass already; it pins the second dispose.

- [ ] **Step 3: Guard `WindowsImageCodecs`.** Add a field `private bool _disposed;` and this property, then replace every `_factory.Value` in the class with `Factory`, including the one inside `IsHeifDecoderInstalled`'s `try`:

```csharp
    private WicFactory Factory
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _factory.Value;
        }
    }
```

`ObjectDisposedException` derives from `InvalidOperationException`, which `IsHeifDecoderInstalled` catches, so that method checks first:

```csharp
    public bool IsHeifDecoderInstalled()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            return TryCreateDecoder(Factory, WicNative.ContainerFormatHeif);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return false;
        }
    }
```

`Dispose` becomes:

```csharp
    /// <summary>Releases the imaging factory if any call created it; later calls throw <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_factory.IsValueCreated)
            _factory.Value.Dispose();
    }
```

- [ ] **Step 4: Guard `DirectWriteTextLayout`.** Insert `ObjectDisposedException.ThrowIf(_disposed, this);` as the first statement of `Metrics`' getter, `ClusterBoundaries`, `HitTestPoint`, `HitTestTextPosition`, `HitTestTextRange`, `Rasterize` and `RasterizeToBuffer`.

- [ ] **Step 5: Release the layout on a failed build.** In `TextLayoutBuilder.Build`, replace `ApplyRunOverrides(layout, content, ppi);` with:

```csharp
            try
            {
                ApplyRunOverrides(layout, content, ppi);
            }
            catch
            {
                ((ComObject)(object)layout).FinalRelease();
                throw;
            }
```

This guard has no test: a COM reference count is not observable from a test (spec §11 item 7).

- [ ] **Step 6: Run the tests** — `WBUILD`, `WTEST Imaging.Windows`, then `WTEST Imaging.Text`. Expected: `failed: 0` both.

- [ ] **Step 6a: Check the second dispose by mutation.** In `WindowsImageCodecs.Dispose`, delete the two lines `if (_disposed)` / `return;`, then `WBUILD` and `WTEST Dispose_Twice_DoesNotThrow`. If it fails (the second `FinalRelease` throws or crashes the run), the test guards the flag: paste the red output. If it passes, `ComObject.FinalRelease` tolerates a second call, so no test can see whether the factory was reached twice: say so in the report, and the flag ships as a guard like Step 5's (spec §11 item 7). Restore the two lines and rerun `WTEST Imaging.Windows` to `failed: 0`.

- [ ] **Step 7: Format and commit** — csharpier (ignore-path form); `git add src/Darkraise.Win32UI/Imaging tests/Darkraise.Win32UI.Tests/Imaging/Windows`; `git commit -m "fix(imaging): refuse WIC and DirectWrite after dispose"`.

---

### Task 10: tools/test.sh: empty project, cleanup trap, trait names, repeated shards

**Files:**
- Modify: `tools/test.sh`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 80, 81, 82

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

This task runs alone in its wave: its checks run `tools/test.sh`, which kills test processes and build servers by name.

- [ ] **Step 1: Write the edits.** After `IFS=',' read -r -a SUITES <<<"$PROJECT"` (line 49) insert:

```bash
[ ${#SUITES[@]} -gt 0 ] || bad_arguments "no suite selected: --project takes core, win32ui, editor, all or a comma list"
```

In the suite loop that follows, insert as its first line, above the existing `suite_info` check: `[ -n "$suite" ] || bad_arguments "an empty suite name in --project '$PROJECT'"`.

Replace line 65 with:

```bash
    EXPRESSION+="&$(escape_filter "${trait%%=*}")!=$(escape_filter "${trait#*=}")"
```

In `run_sharded`, replace the `--shard` loop body:

```bash
  if [ ${#SHARDS[@]} -gt 0 ]; then
    local -A seen=()
    for ns in "${SHARDS[@]}"; do
      [ -n "${seen[$ns]:-}" ] && continue
      seen[$ns]=1
      if [ -n "${count[$ns]:-}" ]; then selected+=("$ns"); else no_tests "$suite $ns" || rc=1; fi
    done
```

Replace everything from `START=$(date +%s)` to the end of the file with:

```bash
IMAGES=""
for suite in "${SUITES[@]}"; do
  suite_info "$suite"
  IMAGES+="${IMAGES:+|}${SUITE_ASM//./\\.}"
done

# Runs on every exit, an interrupt included: bash runs it once the command in flight returns.
cleanup() {
  trap - EXIT
  kill_spawned_since "^($IMAGES)\\.exe\$" "$START"
  build_server_shutdown
}
START=$(date +%s)
trap cleanup EXIT
trap 'exit 130' INT TERM

OVERALL=0
[ -n "$TRX_DIR" ] && { mkdir -p "$TRX_DIR"; TRX_DIR=$(winpath "$(cd "$TRX_DIR" && pwd)"); }

for suite in "${SUITES[@]}"; do
  suite_info "$suite"
  config=${CONFIG:-$SUITE_CONFIG}
  exe="$ROOT/tests/$SUITE_ASM/bin/$config/$SUITE_TFM/$SUITE_ASM.exe"
  LOG="$RUN_DIR/test-$suite-$(date +%Y%m%d-%H%M%S).log"
  echo "=== $suite: $SUITE_ASM ($config, $SUITE_MODE, timeout ${TIMEOUT}s per process, log: $(winpath "$LOG"))"

  if [ -z "$NOBUILD" ]; then
    if ! timeout 900 dotnet build "$ROOT/tests/$SUITE_ASM/$SUITE_ASM.csproj" -c "$config" -v q -nologo >"$LOG" 2>&1; then
      echo "--- $suite: build errors"
      grep -E ": error " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++' | head -50
      echo "$suite: build failed"; OVERALL=1; continue
    fi
  fi
  if [ ! -x "$exe" ]; then echo "$suite: test executable not found: $(winpath "$exe")"; OVERALL=1; continue; fi

  if [ "$SUITE_MODE" = sharded ]; then run_sharded "$suite" "$exe"; else run_whole "$suite" "$exe"; fi
  if [ $? -eq 0 ]; then echo "$suite: passed"; else echo "$suite: FAILED"; OVERALL=1; fi
done

echo "exit $OVERALL"
exit $OVERALL
```

- [ ] **Step 2: Check each fix**

```bash
cd <worktree root>
bash tools/test.sh --project ""; echo "rc=$?"              # expected: "no suite selected: ...", rc=2
bash tools/test.sh --project "core,,win32ui"; echo "rc=$?" # expected: "an empty suite name ...", rc=2
bash tools/test.sh --project editor --shard Darkraise.Imaging.Editor.Tests.Panels --shard Darkraise.Imaging.Editor.Tests.Panels -c Release
# expected: one "Darkraise.Imaging.Editor.Tests.Panels" totals line, then "editor: N tests in 1 shards"
bash tools/test.sh --project core --exclude-trait 'Cat(egory=Timing' HtmlParser; echo "rc=$?"
# expected: "core: passed" (the "(" in the trait name no longer breaks the filter), rc=0
```

- [ ] **Step 3: Check the trap.** Force a rebuild so the build step takes a while, then interrupt:

```bash
cd <worktree root>
touch tests/Darkraise.Tests/Darkraise.Tests.csproj
timeout -s INT 10 bash tools/test.sh --project core; echo "rc=$?"
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: no `core: passed` line, no `exit 0` line, and `orphans.ps1` lists no `VBCSCompiler`, `MSBuild` worker or `Darkraise.Tests` process started by the run. bash finishes the build in flight before running the trap. Run the same commands on `master`'s `tools/test.sh` (`git stash`, run, `git stash pop`) and paste both outputs. The old script leaves the build server running.

- [ ] **Step 4: Commit** — `git add tools/test.sh`, `git commit -m "fix(tools): trap cleanup and reject empty suites"`.

---

### Task 11: PNG and DIB caller errors, truncated zlib metadata

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Png/PngEncoder.cs`
- Modify: `src/Darkraise/Imaging/Formats/Clipboard/DibV5.cs`
- Modify: `src/Darkraise/Imaging/Formats/Png/PngChunkReader.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/Png/PngEncoderTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/Png/PngChunkReaderTests.cs`
- Create: `tests/Darkraise.Tests/Imaging/Formats/DibV5EncodeTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Contract C4 (`DibV5` exception types)

**Items:** 49, 43

**Depends on:** Task 8
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Write the failing tests (red first).** In `PngEncoderTests.cs`, change `Encode_AnEmptySize_IsRefused`'s `Assert.Throws<FileFormatException>` to `Assert.Throws<ArgumentOutOfRangeException>`, and `Encode_ABufferShorterThanTheImage_IsRefused`'s to `Assert.Throws<ArgumentException>`. Create `DibV5EncodeTests.cs`:

```csharp
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DibV5EncodeTests
{
    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    [InlineData(-1, 4)]
    public void Encode_AnEmptySize_IsRefused(int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DibV5.Encode(new byte[64], new SizeI(width, height)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DibV5.EncodeLegacyDib(new byte[64], new SizeI(width, height)));
    }

    [Fact]
    public void Encode_ABufferShorterThanTheImage_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => DibV5.Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4)));
        Assert.Throws<ArgumentException>(() => DibV5.EncodeLegacyDib(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4)));
    }
}
```

In `PngChunkReaderTests.cs`, after `Read_ADamagedIccChunk_IsNoProfile`:

```csharp
    private static byte[] Noise(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // ZLibStream returns what it inflated from a stream cut short without an error; the metadata must not be kept.
    [Fact]
    public void Read_AnIccChunkCutShort_IsNoProfile()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 42));

        Assert.Null(
            PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream[..(stream.Length / 2)]]), Idat())).IccProfile
        );
    }

    [Fact]
    public void Read_AnIccChunkMissingItsChecksum_IsNoProfile()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 42));

        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, .. stream[..^4]]), Idat())).IccProfile);
    }

    [Fact]
    public void Read_AnXmpChunkCutShort_IsNoPacket()
    {
        byte[] stream = PngFixture.Zlib(Noise(4000, 7));
        byte[] chunk = PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, .. stream[..(stream.Length / 2)]]);

        Assert.Null(PngChunkReader.Read(Rgba(chunk, Idat())).Xmp);
    }
```

- [ ] **Step 2: Run them to see the red** — `CBUILD`, `CTEST Formats.Png.PngEncoderTests`, `CTEST DibV5EncodeTests`, `CTEST PngChunkReaderTests`. Expected failures: the two encoder tests and both DIB tests (a `FileFormatException` thrown), and the three new chunk tests (a partial profile or packet is returned).

- [ ] **Step 3: Change the encoders' caller errors.** In `PngEncoder.Encode`:

```csharp
        if (size.Width <= 0 || size.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), size, "A PNG holds at least one pixel.");
        int bpp = format.BytesPerPixel;
        long needed = (long)size.Width * size.Height * bpp;
        if (pixels.Length < needed)
            throw new ArgumentException(
                $"Pixel buffer too small for {size.Width}x{size.Height}: {pixels.Length} < {needed}.",
                nameof(pixels)
            );
```

In `DibV5.cs`, `ValidateEncodeSize` and its two calls become:

```csharp
    private static void ValidateEncodeSize(ReadOnlySpan<byte> pixelsBgra8, SizeI size)
    {
        if (size.Width <= 0 || size.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), size, "A DIB holds at least one pixel.");
        long needed = (long)size.Width * size.Height * 4;
        if (pixelsBgra8.Length < needed)
            throw new ArgumentException(
                $"Pixel buffer too small for {size.Width}x{size.Height}: {pixelsBgra8.Length} < {needed}.",
                nameof(pixelsBgra8)
            );
    }
```

(the callers already pass `pixelsBgra8, size`).

- [ ] **Step 4: Refuse a stream without its checksum.** In `PngChunkReader.Inflate`, replace `return output.Length == 0 ? null : output.ToArray();` with:

```csharp
            byte[] inflated = output.ToArray();
            return inflated.Length == 0 || !EndsWithAdler32Of(compressed, inflated) ? null : inflated;
```

and add below `Inflate`:

```csharp
    // A zlib stream ends with the Adler-32 of what it inflates to. ZLibStream hands back the output of a stream cut
    // short without an error, so the checksum is what tells a whole profile or packet from part of one.
    private static bool EndsWithAdler32Of(ReadOnlySpan<byte> compressed, ReadOnlySpan<byte> inflated)
    {
        const uint Modulus = 65521;
        if (compressed.Length < 6)
            return false;
        uint a = 1,
            b = 0;
        foreach (byte value in inflated)
        {
            a = (a + value) % Modulus;
            b = (b + a) % Modulus;
        }
        return BinaryPrimitives.ReadUInt32BigEndian(compressed[^4..]) == ((b << 16) | a);
    }
```

- [ ] **Step 5: Run the tests** — `CBUILD`, `CTEST Formats.Png`, `CTEST DibV5`, `CTEST ClipboardCodec`. Expected: `failed: 0`. Then `WBUILD` and `WTEST PngWicParityTests`. Expected: `failed: 0`. A repository PNG whose ICC stream has bytes after its trailer would show here as an ICC difference; report it rather than loosening the check.

- [ ] **Step 6: Format and commit** — csharpier (ignore-path form); `git add src/Darkraise/Imaging/Formats tests/Darkraise.Tests/Imaging/Formats`; `git commit -m "fix(imaging): reject truncated PNG metadata streams"`.

---

### Task 12: DirectWrite and WIC backend tests

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Windows/DirectWriteTextBackendTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Windows/WindowsImageCodecsTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Windows/WindowsImagingTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 32

**Depends on:** Task 9
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Add the tests.** In `DirectWriteTextBackendTests.cs` (add `using System.Collections.Immutable;`):

```csharp
    [Fact]
    public void ATranslation_MovesTheInk()
    {
        var region = new RectI(0, 0, 256, 128);
        var plain = new byte[region.Width * region.Height * 4];
        var moved = new byte[plain.Length];
        using (var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi))
            layout.RasterizeToBuffer(region, 1.0, plain, TileFormat.Bgra8, CancellationToken.None);
        using (
            var layout = new DirectWriteTextBackend().CreateLayout(
                Point() with { Transform = Matrix3x2D.Translation(100, 0) },
                TextParametricContent.DefaultPpi
            )
        )
            layout.RasterizeToBuffer(region, 1.0, moved, TileFormat.Bgra8, CancellationToken.None);

        Assert.True(InkInColumns(plain, region.Width, 0, 100) > 0);
        Assert.Equal(0, InkInColumns(moved, region.Width, 0, 100));
        Assert.True(InkInColumns(moved, region.Width, 100, region.Width) > 0);
    }

    [Fact]
    public void ClusterBoundaries_OfEmptyText_IsTheSingleBoundaryZero()
    {
        using var layout = new DirectWriteTextBackend().CreateLayout(Point() with { Text = "" }, TextParametricContent.DefaultPpi);

        Assert.Equal(ImmutableArray.Create(0), layout.ClusterBoundaries());
    }

    private static int InkInColumns(byte[] pixels, int width, int from, int to)
    {
        int ink = 0;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            int x = (i / 4) % width;
            if (x >= from && x < to && pixels[i] != 0)
                ink++;
        }
        return ink;
    }
```

Rename `RasterizeToBuffer_MatchesTextParametricContent` to `TextParametricContent_ForwardsToItsBackendUnchanged`, and put this comment directly above its `[Theory]`:

```csharp
    // TestEngines.Text is DirectWrite in this project, so both sides render with DirectWrite: the test checks that
    // TextParametricContent passes region, scale and format to its backend unchanged, not that two renderers agree.
```

In `WindowsImageCodecsTests.cs`:

```csharp
    [Fact]
    public void Decode_AJpegCarryingExif_ReturnsItsBlocksAndACarrier()
    {
        using var codecs = new WindowsImageCodecs();
        using var factory = new WicFactory();
        byte[] jpeg = new WicEncoder(factory).EncodeWithExifTags(
            SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3),
            Size,
            TileFormat.Bgra8,
            Darkraise.Win32UI.Imaging.Wic.ContainerFormatJpeg,
            [(274, 1), (0x0213, 2)]
        );

        var result = codecs.Decode(jpeg, FileFormat.Jpeg, new MemoryRasterSink(), CancellationToken.None);

        Assert.NotNull(result.Blocks.Exif);
        Assert.False(result.MetadataCarrier.IsEmpty);
    }
```

In `WindowsImagingTests.cs`:

```csharp
    [Fact]
    public void UseWindowsImaging_KeepsAHostsTextBackend()
    {
        var own = new DirectWriteTextBackend();

        Assert.Same(own, new EngineOptions { Text = own }.UseWindowsImaging().Text);
    }
```

- [ ] **Step 2: Run them** — `WBUILD`, `WTEST Imaging.Windows`. Expected: `failed: 0`. These pin existing behaviour.

- [ ] **Step 3: Check by mutation.** In `DirectWriteTextLayout.ResolveTransform`, make the first line `return null;`. `WTEST ATranslation_MovesTheInk` fails. Revert. In `WindowsImaging.UseWindowsImaging`, change `Text = options.Text ?? Text` to `Text = Text`. `WTEST UseWindowsImaging_KeepsAHostsTextBackend` fails. Revert. Then the other two, each run with `WBUILD` first and reverted after:
  - In `DirectWriteTextLayout.ClusterBoundaries`, change the `return [0];` under `if (count == 0)` to `return [];`. `WTEST ClusterBoundaries_OfEmptyText` fails. If it passes, DirectWrite reported a cluster for empty text and the loop builds the result: mutate `var bounds = new int[count + 1];` to `new int[count]` instead (the trailing boundary is lost), and say which branch the test reaches in the report.
  - In `WindowsImageCodecs.ReadBlocks`, change `if (format is not (FileFormat.Jpeg or FileFormat.Tiff))` to `if (format is not FileFormat.Tiff)`. `WTEST Decode_AJpegCarryingExif` fails on `Blocks.Exif`. Revert. In `ExtractCarrier`, change `if (!decoder.ReadFrameMetadata<bool>(file, WicMetadata.HasAnyBlocks))` to `if (decoder.ReadFrameMetadata<bool>(file, WicMetadata.HasAnyBlocks))`. The same test fails on `MetadataCarrier`. Revert.

  Rerun `WTEST Imaging.Windows` to `failed: 0`. Paste every output into the report.

- [ ] **Step 4: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Win32UI.Tests/Imaging/Windows`; `git commit -m "test(imaging): cover DirectWrite and WIC backend gaps"`.

---

### Task 13: ScriptBase: one guarded teardown

**Files:**
- Modify: `src/Darkraise.Win32UI/AutomationApp/Script/ScriptBase.cs`
- Modify: `src/Darkraise.Win32UI/AutomationApp/Script/ScriptBase.InterfaceImpl.cs`
- Test: `tests/Darkraise.Win32UI.Tests/AutomationApp/ScriptBaseDisposeTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Contract C6; Contract C4 (the teardown)

**Items:** 89, 90

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 3 = 4

- [ ] **Step 1: Rewrite the test class (red first).** Replace `ScriptBaseDisposeTests.cs` with:

```csharp
using Darkraise.Win32UI.AutomationApp;
using Darkraise.Win32UI.AutomationApp.Script;

namespace Darkraise.Win32UI.Tests.AutomationApp;

public class ScriptBaseDisposeTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private sealed class WaitingScript : ScriptBase
    {
        private readonly string _name = $"DisposeTest-{Guid.NewGuid():N}";

        public ManualResetEventSlim BodyEntered { get; } = new();
        public ManualResetEventSlim Go { get; } = new();
        public ManualResetEventSlim Released { get; } = new();
        public ManualResetEventSlim BodyReturned { get; } = new();
        public Exception? BodyFailure { get; private set; }

        // What the body does once it starts: wait for cancellation (the default), dispose the script from inside
        // its own body, or ignore cancellation until Released is set.
        public string Mode { get; init; } = "wait";

        protected override string GetScriptName() => _name;

        protected override Resolution[] SupportedResolutions => [];

        public void TouchLogger() => Logger.Info("touched");

        protected override void InnerRun()
        {
            BodyEntered.Set();
            try
            {
                switch (Mode)
                {
                    case "self-dispose":
                        Go.Wait(Patience);
                        Dispose();
                        break;
                    case "ignore":
                        Released.Wait(Patience);
                        break;
                    default:
                        while (!Token.IsCancellationRequested)
                            Wait(20);
                        break;
                }
            }
            catch (Exception ex)
            {
                BodyFailure = ex;
                throw;
            }
            finally
            {
                BodyReturned.Set();
            }
        }
    }

    [Fact]
    public void Dispose_WhileTheScriptIsRunning_StopsItAndDoesNotBreakItsBody()
    {
        using var script = new WaitingScript();
        using var stopped = new ManualResetEventSlim();
        StopReason? reason = null;
        script.OnStopped += (_, r) =>
        {
            reason = r;
            stopped.Set();
        };

        script.Start();
        Assert.True(script.BodyEntered.Wait(Patience));

        var exception = Record.Exception(script.Dispose);

        Assert.Null(exception);
        Assert.True(stopped.Wait(Patience));
        Assert.Null(script.BodyFailure);
        Assert.Equal(StopReason.Cancelled, reason);
    }

    [Fact]
    public void Dispose_Twice_DoesNotThrow()
    {
        using var script = new WaitingScript();
        script.Start();
        Assert.True(script.BodyEntered.Wait(Patience));

        script.Dispose();
        var exception = Record.Exception(script.Dispose);

        Assert.Null(exception);
    }

    [Fact]
    public void Dispose_OnAScriptThatNeverStarted_DoesNotThrow()
    {
        using var script = new WaitingScript();

        var exception = Record.Exception(script.Dispose);

        Assert.Null(exception);
    }

    [Fact]
    public void ExitScript_AfterDispose_DoesNotThrow_AndStillReportsTheExit()
    {
        using var script = new WaitingScript();
        ScriptExitCode? exited = null;
        script.OnExited += (_, code) => exited = code;
        script.Dispose();

        var exception = Record.Exception(() => script.ExitScript(ScriptExitCode.Manual));

        Assert.Null(exception);
        Assert.Equal(ScriptExitCode.Manual, exited);
    }

    // Cancelling as the status turns Running stops the token before Task.Run starts the body, so the inner task is
    // cancelled without ever running.
    [Fact]
    public void ExitScript_WhenTheTaskWasCancelledBeforeItRan_DoesNotThrow()
    {
        using var script = new WaitingScript();
        script.OnStatusChanged += (_, status) =>
        {
            if (status == ScriptStatus.Running)
                script.StopScript();
        };
        script.Start();

        var exception = Record.Exception(() => script.ExitScript(ScriptExitCode.Manual));

        Assert.Null(exception);
        Assert.False(script.BodyEntered.IsSet);
    }

    [Fact]
    public void Dispose_FromTheScriptsOwnBody_Returns()
    {
        using var script = new WaitingScript { Mode = "self-dispose" };
        script.Start();
        Assert.True(script.BodyEntered.Wait(Patience));

        script.Go.Set();

        Assert.True(script.BodyReturned.Wait(Patience), "the body's own Dispose waited on the body");
    }

    [Fact]
    public void Dispose_WhenTheBodyIgnoresCancellation_ReturnsAfterTheBound()
    {
        var script = new WaitingScript { Mode = "ignore" };
        try
        {
            script.Start();
            Assert.True(script.BodyEntered.Wait(Patience));

            var disposing = Task.Run(script.Dispose);

            Assert.True(
                disposing.Wait(ScriptBase.TeardownWait + TimeSpan.FromSeconds(10)),
                "Dispose waited for a body that ignores cancellation"
            );
        }
        finally
        {
            script.Released.Set();
            script.Dispose();
        }
    }

    [Fact]
    public void Dispose_ReleasesTheLogger()
    {
        using var script = new WaitingScript();
        script.TouchLogger();

        script.Dispose();

        Assert.False(script.HasLoggerForTest);
    }
}
```

- [ ] **Step 2: Run it to see the red** — `WBUILD`. Expected: CS0117/CS1061 errors for `ScriptBase.TeardownWait` and `HasLoggerForTest`. Add the two members of Step 3 first (`TeardownWait`, `HasLoggerForTest`), so the build succeeds, then run `WTEST ScriptBaseDisposeTests`. Expected failures: `ExitScript_AfterDispose_...` (`ObjectDisposedException`), `ExitScript_WhenTheTaskWasCancelledBeforeItRan_...` (`AggregateException`), `Dispose_FromTheScriptsOwnBody_Returns` (times out), `Dispose_WhenTheBodyIgnoresCancellation_...` (times out) and `Dispose_ReleasesTheLogger`. The run takes about a minute because of the two time-outs.

- [ ] **Step 3: Write the teardown.** In `ScriptBase.cs`, add to the private fields:

```csharp
    /// <summary>How long Dispose and ExitScript wait for a body that ignores cancellation before releasing what the script owns.</summary>
    internal static readonly TimeSpan TeardownWait = TimeSpan.FromSeconds(5);

    private int _bodyThreadId = -1;

    internal bool HasLoggerForTest => _logger is not null;
```

In `StartInnerTask`, make the first statement inside the `Task.Run` lambda (before `try`) `_bodyThreadId = Environment.CurrentManagedThreadId;`. Replace `Dispose(bool disposing)` with:

```csharp
    /// <summary>Releases what the script owns when <paramref name="disposing"/> is true.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            Teardown();
    }

    // Stops a running body, waits for it unless this is the body's own thread, then releases the triggers, the
    // interruption token source and the logger. Runs once; later calls return at once.
    private void Teardown()
    {
        if (_disposed)
            return;
        _disposed = true;

        // Not StopScript: it returns early after _disposed is set.
        if (IsRunning)
        {
            if (_interruptionTokenSource.IsPaused)
                ResumeScript();
            _interruptionTokenSource.Cancel();
        }
        WaitForBody();

        _triggers.Dispose();
        _interruptionTokenSource.Dispose();
        _logger?.Dispose();
        _logger = null;
    }

    private void WaitForBody()
    {
        var task = _innerTask;
        if (task is null || task.IsCompleted || Environment.CurrentManagedThreadId == _bodyThreadId)
            return;
        try
        {
            if (!task.Wait(TeardownWait))
                Logger.Warn($"The script did not stop within {TeardownWait.TotalSeconds:0} s of cancellation; releasing it anyway.");
        }
        catch (AggregateException)
        {
            // A body that faulted or was cancelled has already reported that through its continuation.
        }
    }
```

In `ScriptBase.InterfaceImpl.cs`, `ExitScript` becomes:

```csharp
    /// <inheritdoc />
    public void ExitScript(ScriptExitCode exitCode)
    {
        Teardown();
        OnExited?.Invoke(this, exitCode);
    }
```

and `StopScript` returns at once on a disposed script:

```csharp
    /// <inheritdoc />
    public void StopScript()
    {
        if (_disposed)
            return;
        if (_interruptionTokenSource.IsPaused)
            ResumeScript();
        _interruptionTokenSource.Cancel();
    }
```

- [ ] **Step 4: Run the tests** — `WBUILD`, `WTEST AutomationApp`, then `WTEST ScriptBase`. Expected: `failed: 0` both. The global hotkeys are machine-wide: if a test fails with a hotkey-registration error while another lane runs, rerun it alone (Global Constraints).

- [ ] **Step 5: Format and commit** — csharpier (ignore-path form); `git add src/Darkraise.Win32UI/AutomationApp/Script tests/Darkraise.Win32UI.Tests/AutomationApp`; `git commit -m "fix(automation): guard ScriptBase teardown"`.

---

### Task 14: Codec registry: BMP encode, probe sources, signature comment

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/CodecRegistry.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/OpenAsyncTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Contract C4 (BMP `CanEncode`)

**Items:** 39, 54, 53

**Depends on:** Task 11
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the tests (red first).** In `OpenAsyncTests.CodecRegistry_All_ExposesExpectedCapabilities`, after `Assert.True(bmp.CanDecode);` add `Assert.False(bmp.CanEncode); // nothing in the engine writes a BMP`. Replace `SignatureCases` and `ProbeAsync_IdentifiesFormatBySignature` with:

```csharp
    public static IEnumerable<object[]> SignatureCases()
    {
        yield return [FileFormat.Png, CodecSource.BuiltIn, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }];
        yield return [FileFormat.Jpeg, CodecSource.WicInbox, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }];
        yield return [FileFormat.Gif, CodecSource.WicInbox, "GIF89a"u8.ToArray()];
        yield return [FileFormat.Bmp, CodecSource.BuiltIn, "BM\0\0\0\0"u8.ToArray()];
        yield return [FileFormat.Tiff, CodecSource.WicInbox, new byte[] { 0x49, 0x49, 0x2A, 0x00 }]; // little-endian
        yield return [FileFormat.Tiff, CodecSource.WicInbox, new byte[] { 0x4D, 0x4D, 0x00, 0x2A }]; // big-endian
        yield return [FileFormat.Psd, CodecSource.BuiltIn, "8BPS\0\0"u8.ToArray()];
        yield return [FileFormat.Dfp, CodecSource.BuiltIn, new byte[] { 0x50, 0x4B, 0x03, 0x04 }]; // ZIP local header
        yield return [
            FileFormat.WebP,
            CodecSource.Plugin,
            new byte[] { 0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 },
        ];
    }

    [Theory]
    [MemberData(nameof(SignatureCases))]
    public async Task ProbeAsync_IdentifiesFormatAndSourceBySignature(FileFormat expected, CodecSource source, byte[] magic)
    {
        var codecs = new CodecRegistry();
        string path = await WriteTempAsync(".bin", magic);
        try
        {
            var probe = await codecs.ProbeAsync(path, Ct);
            Assert.Equal(expected, probe.Format);
            Assert.Equal(source, probe.Source);
        }
        finally
        {
            File.Delete(path);
        }
    }
```

- [ ] **Step 2: Run them to see the red** — `CBUILD`, `CTEST OpenAsyncTests`. Expected: `CodecRegistry_All_ExposesExpectedCapabilities` fails on `Assert.False(bmp.CanEncode)`; the probe theory passes (it pins the sources).

- [ ] **Step 3: Change the descriptor and the comment.** In `CodecRegistry.BuildDescriptors`, the BMP row becomes `new(FileFormat.Bmp, [".bmp"], true, false, CodecSource.BuiltIn), // decode only: nothing in the engine writes a BMP`. The comment above `Signatures` becomes:

```csharp
    // Fixed-prefix signatures: the built-in PNG, BMP and PSD codecs, WIC's JPEG, GIF and TIFF, and the .dfp ZIP local
    // header. WebP is matched separately because its identity is a FourCC at offset 8 inside the RIFF envelope, not a
    // leading prefix.
```

- [ ] **Step 4: Run the tests and the probe mutation** — `CBUILD`, `CTEST OpenAsyncTests`. Expected: `failed: 0`. Then change the PNG signature row's source to `CodecSource.WicInbox`: `CTEST ProbeAsync_IdentifiesFormatAndSourceBySignature` fails on the PNG row. Revert and rerun to `failed: 0`. Paste the outputs into the report.

- [ ] **Step 5: Format and commit** — csharpier (ignore-path form); `git add src/Darkraise/Imaging/Formats/CodecRegistry.cs tests/Darkraise.Tests/Imaging/Formats/OpenAsyncTests.cs`; `git commit -m "fix(imaging): stop listing BMP as encodable"`.

---

### Task 15: Oriented sink strides and depths, TIFF and GIF refusals

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Formats/TileRasterSinkOrientationTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Formats/SystemCodecOpenTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 32

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Widen the orientation theory.** In `TileRasterSinkOrientationTests.cs`, replace the attributes and the start of `Sink_BakesOrientation_LikeWriteBandOriented` up to `viaSink = sink.Complete(out sinkDelta);`, and `Pattern()`:

```csharp
    [Theory]
    [InlineData(1, true, false, false)]
    [InlineData(3, true, false, false)]
    [InlineData(6, true, false, false)]
    [InlineData(8, false, false, false)]
    [InlineData(6, true, false, true)]
    [InlineData(8, false, false, true)]
    [InlineData(6, true, true, false)]
    [InlineData(8, false, true, true)]
    public async Task Sink_BakesOrientation_LikeWriteBandOriented(int orientation, bool wholeImage, bool wide, bool padded)
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        int tight = Width * format.BytesPerPixel;
        byte[] source = Pattern(tight);
        int stride = padded ? tight + 16 : tight;
        byte[] fed = source;
        if (padded)
        {
            // Not zero: zero padding baked into an uncovered tile column would look like the fill.
            fed = new byte[stride * Height];
            Array.Fill(fed, (byte)0xCD);
            for (int row = 0; row < Height; row++)
                source.AsSpan(row * tight, tight).CopyTo(fed.AsSpan(row * stride, tight));
        }

        DecodedImage viaSink;
        TileDeltaSet sinkDelta;
        using (var sink = new TileRasterSink(engine.Store))
        {
            sink.Begin(new SizeI(Width, Height), format, orientation);
            // Whole image in one call: two aligned bands take the fast path, then the last 8 rows.
            // Uneven chunks: the sink must regroup them into 256-row bands before baking.
            int y = 0;
            foreach (int rows in wholeImage ? new[] { Height } : new[] { 100, 300, 120 })
            {
                sink.WriteRows(y, rows, fed.AsSpan(y * stride, rows * stride), stride);
                y += rows;
            }
            viaSink = sink.Complete(out sinkDelta);
        }
```

```csharp
    private static byte[] Pattern(int tight)
    {
        var bytes = new byte[tight * Height];
        new Random(tight).NextBytes(bytes);
        return bytes;
    }
```

In the rest of the method, the reference uses the tight source: `TileSurface.CreateUniform(destSize, format, 0ul, engine.Store)`, and `SurfaceIngest.WriteBandOriented(writer, source.AsSpan(band * tight, rows * tight), band, rows, tight, format, destSize, transpose, flipX, flipY)`.

- [ ] **Step 2: Add the TIFF and GIF refusals** to `SystemCodecOpenTests.cs`:

```csharp
    [Fact]
    public async Task OpenAsync_Tiff_WithoutSystemCodecs_IsCodecUnavailable()
    {
        byte[] tiff = WindowsImaging.Codecs.EncodeTiff(
            SyntheticImage.Bgra8(32, 16, seed: 5),
            new SizeI(32, 16),
            TileFormat.Bgra8,
            TiffCompression.None,
            MetadataCarry.None
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.tif");
        await File.WriteAllBytesAsync(path, tiff, Ct);
        try
        {
            await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
            await Assert.ThrowsAsync<CodecUnavailableException>(() => engine.Documents.OpenAsync(path, ct: Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The probe knows a GIF by its signature alone, so a header reaches the refusal.
    [Fact]
    public async Task OpenAsync_Gif_WithoutSystemCodecs_IsCodecUnavailable()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.gif");
        await File.WriteAllBytesAsync(path, [.. "GIF89a"u8, 1, 0, 1, 0, 0, 0, 0], Ct);
        try
        {
            await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
            await Assert.ThrowsAsync<CodecUnavailableException>(() => engine.Documents.OpenAsync(path, ct: Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }
```

- [ ] **Step 3: Run them** — `CBUILD`, `CTEST TileRasterSinkOrientationTests`, `WBUILD`, `WTEST SystemCodecOpenTests`. Expected: `failed: 0` both.

- [ ] **Step 4: Check by mutation.** In `src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.WriteRows`, the band copy reads `pixels.Slice(row * stride, _stride)`; change it to `pixels.Slice(row * _stride, _stride)`. `CTEST TileRasterSinkOrientationTests` then fails on the padded rows. Revert and rerun. Then, in `DocumentManager.DecodeToSurfaceAsync` (`src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`), change `throw new CodecUnavailableException($"No decoder is available for {probe.Format} in this build.");` to `throw new FileFormatException($"No decoder is available for {probe.Format} in this build.");`. `WBUILD` and `WTEST SystemCodecOpenTests`: both refusal tests fail, because `Assert.ThrowsAsync` demands the exact type. Revert, `WBUILD`, and rerun to `failed: 0`. Paste both outputs into the report. The task commits no change to `TileRasterSink.cs`.

- [ ] **Step 5: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Tests/Imaging/Formats/TileRasterSinkOrientationTests.cs tests/Darkraise.Win32UI.Tests/Imaging/Formats/SystemCodecOpenTests.cs`; `git commit -m "test(imaging): cover padded and wide oriented ingest"`.

---

### Task 16: EpubFile required members and OPF comments

**Files:**
- Modify: `src/Darkraise/Text/Epub/EpubBook.cs`
- Modify: `src/Darkraise/Text/Epub/EpubWriter.cs`
- Modify: `src/Darkraise/Text/Epub/Format/OpfDocument.cs`

**Interfaces:**
- Consumes: none
- Produces: Contract C4 (`EpubFile` required members)

**Items:** 67, 65

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Make the members required.** In `EpubBook.cs`, `EpubFile` becomes:

```csharp
public abstract class EpubFile
{
    public required string AbsolutePath { get; set; }
    public required string Href { get; set; }
    public EpubContentType ContentType { get; set; }
    public required string MimeType { get; set; }
    public required byte[] Content { get; set; }
}
```

- [ ] **Step 2: Build to find the initialisers** — `CBUILD`. Expected: CS9035 errors at `EpubWriter.cs` (three initialisers that set `MimeType` after construction, one that sets `TextContent` instead of `Content`). `EpubBook.ToTextFile` and `EpubPackage` already set all four.

- [ ] **Step 3: Set the members in the initialisers.** In `EpubWriter.cs`, the byte-file initialiser near line 146 becomes:

```csharp
        var file = new EpubByteFile
        {
            AbsolutePath = filename,
            Href = filename,
            ContentType = type,
            MimeType = ContentType.ContentTypeToMimeType[type],
            Content = content,
        };
```

with the following `file.MimeType = ...;` line deleted. The HTML initialiser near line 252 becomes:

```csharp
        var file = new EpubTextFile
        {
            AbsolutePath = fileId + ".html",
            Href = fileId + ".html",
            ContentType = EpubContentType.Xhtml11,
            MimeType = ContentType.ContentTypeToMimeType[EpubContentType.Xhtml11],
            Content = Format.Constants.DefaultEncoding.GetBytes(html),
        };
```

with its `file.MimeType = ...;` line deleted. The cover initialiser near line 384 becomes:

```csharp
        var coverResource = new EpubByteFile
        {
            AbsolutePath = filename,
            Href = filename,
            ContentType = type,
            MimeType = ContentType.ContentTypeToMimeType[type],
            Content = data,
        };
```

with its `coverResource.MimeType = ...;` line deleted. `Format.Constants.DefaultEncoding` is what `EpubTextFile.TextContent` uses, so the bytes are the same.

- [ ] **Step 4: Name both producers in the OPF comments.** In `Format/OpfDocument.cs`, the three lines `// Always set by OpfReader.Read.` (above `OpfMetadataDate.Text`, `OpfMetadataCreator.Text` and `OpfMetadataIdentifier.Text`) become `// Always set by OpfReader.Read and EpubWriter.`.

- [ ] **Step 5: Build and test** — `CBUILD` (expected: prints nothing), `CTEST Text.Epub`. Expected: `failed: 0`.

- [ ] **Step 6: Format and commit** — csharpier (ignore-path form); `git add src/Darkraise/Text/Epub`; `git commit -m "fix(epub): require the members of EpubFile"`.

The internal `Href` class (`src/Darkraise/Text/Epub/Misc/Href.cs`, not `EpubFile.Href`) keeps its constructor's `string?` parameter (spec §11 item 10); the task changes nothing in that file.

---

### Task 17: A valid demo solid.png and a stricter parity walk

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Assets/solid.png`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 40, 51

**Depends on:** Task 11
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Replace the asset** with a valid 2x2 RGB PNG of the same colour, `#EA580C`. The old file's IHDR says 2x2 but its rows hold four pixels:

```bash
cd <worktree root>
python - <<'EOF'
import struct, zlib
def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
rows = b"".join(b"\x00" + bytes([0xEA, 0x58, 0x0C]) * 2 for _ in range(2))
png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 2, 2, 8, 2, 0, 0, 0))
       + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b""))
open("samples/Darkraise.Win32UIDemo/Assets/solid.png", "wb").write(png)
EOF
xxd samples/Darkraise.Win32UIDemo/Assets/solid.png | head -2
```

- [ ] **Step 2: Drop the special case and tighten grey16.** In `PngWicParityTests.cs`:
  - Delete the `MalformedAsset` constant and its comment.
  - In `EveryPngInTheRepository_DecodesAsWicDecodesIt`, delete `bool sawMalformedAsset = false;`, the `if (name == MalformedAsset) { ... }` block and the `Assert.True(sawMalformedAsset, ...)` line. Every file then goes through `Difference`, which records a refusal as a difference instead of ending the walk.
  - The class comment's second sentence becomes `One difference is intended and asserted here as a rule: a plain 16-bit greyscale image stays 16-bit (WIC reduced it to 8).`
  - In `EveryColourTypeAndDepth_DecodesAsWicDecodesIt`, replace the `if (colorType == 0 && depth == 16) { ... }` block with:

```csharp
        if (colorType == 0 && depth == 16)
        {
            var managed = Managed(file).Sink;
            var wic = Wic(file).Sink;
            Assert.Equal(TileFormat.Bgra16, managed.Format);
            Assert.Equal(TileFormat.Bgra8, wic.Format);
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int sample = samples[(y * W) + x];
                Assert.Equal(new[] { (ushort)sample, (ushort)sample, (ushort)sample, (ushort)0xFFFF }, managed.Pixel16At(x, y));
                // WIC's reduction to 8 bits rounds or truncates; either is within one step of the rounded value.
                int narrowed = ((sample * 255) + 32767) / 65535;
                Assert.InRange(wic.Pixel8At(x, y)[2], narrowed - 1, narrowed + 1);
            }
            return;
        }
```

- [ ] **Step 3: Run it** — `WBUILD`, `WTEST PngWicParityTests`. Expected: `failed: 0`. `EveryPngInTheRepository` now compares `solid.png` too.

- [ ] **Step 4: Check by mutation.** In `PngRowConverter.Convert`'s 16-bit grey branch, change `Put16(destination, x, v, v, v, ...)` to pass `v >> 1` for the first channel. `WTEST EveryColourTypeAndDepth_DecodesAsWicDecodesIt` fails on the grey16 rows. Revert and rerun. Paste both outputs.

- [ ] **Step 5: Format and commit** — csharpier (ignore-path form); `git add samples/Darkraise.Win32UIDemo/Assets/solid.png tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs`; `git commit -m "fix(demo): replace the malformed solid.png"`.

Row 51's third part (EXIF, XMP and orientation in `Difference`) stays open (spec §11 item 6).

---

### Task 18: Every compositing path uses the runtime's text backend

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Compositing/TextBackendThreadingTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 32

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Add the theory.** Add these usings to `TextBackendThreadingTests.cs`: `Darkraise.Imaging.Formats.Clipboard`, `Darkraise.Imaging.Ops.Paint`, `Darkraise.Imaging.Selections` and `Darkraise.Imaging.Selections.Commands`. Then add:

```csharp
    public enum CompositingPath
    {
        DocumentComposite,
        Clipboard,
        DfpSave,
        RecoverySnapshot,
        CloneStroke,
        WandSelect,
    }

    [Theory]
    [InlineData(CompositingPath.DocumentComposite)]
    [InlineData(CompositingPath.Clipboard)]
    [InlineData(CompositingPath.DfpSave)]
    [InlineData(CompositingPath.RecoverySnapshot)]
    [InlineData(CompositingPath.CloneStroke)]
    [InlineData(CompositingPath.WandSelect)]
    public async Task EveryCompositingPath_UsesTheRuntimesBackend(CompositingPath path)
    {
        var ct = TestContext.Current.CancellationToken;
        var recording = new RecordingText(TestEngines.Text);
        string scratch = Directory.CreateTempSubdirectory($"darkraise-imaging-reach-{Guid.NewGuid():N}-").FullName;
        try
        {
            await using (
                var engine = TestEngines.Create(
                    new EngineOptions
                    {
                        WorkerThreads = 2,
                        Gpu = GpuMode.Off,
                        Text = recording,
                        Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(scratch, "recovery") },
                    }
                )
            )
            {
                var doc = await DocumentWithTextAsync(engine, ct);
                int before = recording.Layouts;

                switch (path)
                {
                    case CompositingPath.DocumentComposite:
                        _ = RenderProbe.RenderRegion(doc, new RectI(0, 0, 64, 32), ct: ct);
                        break;
                    case CompositingPath.Clipboard:
                        _ = await engine.Clipboard.EncodeAsync(doc.CurrentRevision, ClipboardScope.MergedInSelection, null, ct);
                        break;
                    case CompositingPath.DfpSave:
                        _ = await engine.Documents.SaveAsync(doc, Path.Combine(scratch, "reach.dfp"), ct: ct);
                        break;
                    case CompositingPath.RecoverySnapshot:
                        await engine.Recovery.SnapshotNowAsync(doc.Id, ct);
                        break;
                    case CompositingPath.CloneStroke:
                        using (
                            var stroke = doc.BeginBrushStroke(
                                new BrushStrokeDescriptor
                                {
                                    Tool = BrushToolKind.CloneStamp,
                                    Target = new PaintTarget(new LayerId(1), PaintTargetKind.LayerPixels),
                                    CloneOptions = new CloneOptions(new PointD(8, 20), SourceLayer: null, Aligned: true, SampleAllLayers: true),
                                    Brush = new BrushParameters
                                    {
                                        DiameterPx = 8,
                                        Hardness = 1,
                                        Opacity = 1,
                                        Flow = 1,
                                        SpacingFraction = 0.25f,
                                    },
                                }
                            )
                        )
                        {
                            stroke.Update(InteractiveInput.Stroke(new StrokePoint(new PointD(40, 16), 1f, PointerKind.Mouse, 0)));
                            await stroke.CommitAsync(ct);
                        }
                        break;
                    case CompositingPath.WandSelect:
                        await doc.ExecuteAsync(
                            new WandSelectCommand(
                                new PointI(2, 2),
                                10,
                                contiguous: true,
                                sampleAllLayers: true,
                                antiAlias: false,
                                SelectionCombineMode.Replace
                            ),
                            null,
                            ct
                        );
                        break;
                }

                Assert.True(recording.Layouts > before, $"{path} composited the text layer without the runtime's backend");
            }
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    // A white 64x32 document (background layer id 1) with a text layer above it.
    private static async Task<Document> DocumentWithTextAsync(EngineRuntime engine, CancellationToken ct)
    {
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Color(0xFFFFFFFF),
            ct
        );
        var text = new TextContent
        {
            Kind = TextKind.Point,
            Text = "A",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                SizePt = 12,
                Color = new ColorRgba(0, 0, 0, 255),
            },
            Anchor = new PointD(4, 20),
        };
        await doc.ExecuteAsync(
            new AddLayerCommand(
                new TextLayer(
                    new LayerCommon(
                        new LayerId(99),
                        "t",
                        true,
                        1f,
                        1f,
                        BlendMode.Normal,
                        LayerLocks.None,
                        false,
                        null,
                        LayerEffectStack.Empty,
                        0
                    ),
                    text
                ),
                LayerInsertion.AboveTop
            ),
            null,
            ct
        );
        return doc;
    }
```

- [ ] **Step 2: Run it** — `CBUILD`, `CTEST TextBackendThreadingTests`. Expected: `failed: 0`, nine tests (three facts, six theory rows). This verifies the plan's last assumption. If a row fails because `Layouts` did not grow, the path either served a layout cached before `before` was read, or composited without the backend. Report the row as NEEDS_CONTEXT with its output, and do not change the assertion.

- [ ] **Step 3: Check by mutation.** In `src/Darkraise/Imaging/EngineRuntime.cs`, where the clipboard codec is built from `Text` (line 158), pass `null` instead of the runtime's text backend. `CTEST EveryCompositingPath_UsesTheRuntimesBackend` fails on the `Clipboard` row. Revert and rerun. Paste both outputs. The task commits no change to `EngineRuntime.cs`.

- [ ] **Step 4: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Tests/Imaging/Compositing/TextBackendThreadingTests.cs`; `git commit -m "test(imaging): every composite path uses the text backend"`.

---

### Task 19: export.estimate.ms and the synthetic PNG

**Files:**
- Create: `tests/Darkraise.Imaging.Benchmarks/Rows/SyntheticPng24.cs`
- Create: `tests/Darkraise.Imaging.Benchmarks/Rows/ExportEstimateLatencyBenchRow.cs`
- Modify: `tests/Darkraise.Imaging.Benchmarks/Rows/ExportEstimateBenchRow.cs`
- Modify: `tests/Darkraise.Imaging.Benchmarks/ImagingBenchmarks.cs`
- Modify: `tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkHarnessRowsTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Contracts C3 and C5 (`export.estimate.ms`)

**Items:** 36

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing test (red first).** In `BenchmarkHarnessRowsTests.cs`, add `["export.estimate.ms"] = true,` to `PinnedGating` after `["export.estimate"] = true,`, and add:

```csharp
    [Fact]
    public void ExportEstimateLatency_TimesARealEstimate()
    {
        var row = new ExportEstimateLatencyBenchRow(width: 64, height: 48, runs: 1);

        var sample = row.Measure();

        Assert.Equal(1, sample.Samples);
        Assert.True(sample.Value > 0.0);
        Assert.NotNull(row.LastEstimateBytes);
        Assert.True(row.LastEstimateBytes!.Value > 0);
    }
```

`WBUILD`. Expected: CS0246, `ExportEstimateLatencyBenchRow` not found.

- [ ] **Step 2: Create `SyntheticPng24.cs`** (Contract C3):

```csharp
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Benchmarks.Rows;

// A 6000x4000 gradient PNG for the PNG rows: the reference 24 MP canvas is white and would encode to almost nothing.
internal static class SyntheticPng24
{
    public const int Width = 6000;
    public const int Height = 4000;

    public static string Write(int width, int height)
    {
        string path = Path.Combine(Path.GetTempPath(), $"df-pngbench-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, PngBuilder.FromBgra8(SyntheticImage.Bgra8(width, height, seed: 11), new SizeI(width, height)));
        return path;
    }
}
```

- [ ] **Step 3: Create `ExportEstimateLatencyBenchRow.cs`**:

```csharp
using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;

namespace Darkraise.Imaging.Benchmarks.Rows;

// FR-FILE-17's pre-flight estimate runs the whole PNG encode the export runs, so its latency moves when export cost
// moves. The estimate is cached per revision and settings, so every run opens the file in a fresh engine.
public sealed class ExportEstimateLatencyBenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _runs;

    public ExportEstimateLatencyBenchRow(int width = SyntheticPng24.Width, int height = SyntheticPng24.Height, int runs = 3)
    {
        _width = width;
        _height = height;
        _runs = runs;
    }

    public override string Id => "export.estimate.ms";

    // Test-only proof of real work: set only from an actual EstimateSizeAsync result.
    public long? LastEstimateBytes { get; private set; }

    public override BenchSample Measure()
    {
        string path = SyntheticPng24.Write(_width, _height);
        try
        {
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                Metadata: MetadataPolicy.StripAll,
                ColorMode: ExportColorMode.ConvertToSRgb
            );
            var samples = new double[_runs];
            for (int i = 0; i < _runs; i++)
            {
                EngineRuntime? engine = null;
                try
                {
                    engine = BenchEngines.Create(new EngineOptions());
                    var open = engine.Documents.OpenAsync(path).GetAwaiter().GetResult();
                    var sw = Stopwatch.StartNew();
                    LastEstimateBytes = engine.Export.EstimateSizeAsync(open.Document.CurrentRevision, settings, default).GetAwaiter().GetResult();
                    sw.Stop();
                    samples[i] = sw.Elapsed.TotalMilliseconds;
                }
                finally
                {
                    engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            Array.Sort(samples);
            // Value is the MEDIAN; the maximum is Worst, not P99. See TileBlendBenchRow.
            return new BenchSample(samples[samples.Length / 2], null, null, _runs) { Worst = samples[^1] };
        }
        finally
        {
            File.Delete(path);
        }
    }
}
```

- [ ] **Step 4: Register the row.**
  - In `ImagingBenchmarks.Rows()`, add `new ExportEstimateLatencyBenchRow(),` directly after `new ExportEstimateBenchRow(),`.
  - In `targets/imaging-benchmarks.json`, add `{ "id": "export.estimate.ms", "target": 1000, "unit": "ms", "gated": true },` after the `export.estimate` row. Step 6 replaces 1000 with the measured value.
  - In `ExportEstimateBenchRow.cs`, replace the "DISCLOSED GAP" comment block with:

```csharp
// EstimateSizeAsync and ExportAsync share ExportService's Encode, so the estimate equals the export and the delta is
// 0 by construction: this row guards that the estimate stays exact. export.estimate.ms measures what it costs.
```

- [ ] **Step 5: Run the tests** — `WBUILD`, `WTEST BenchmarkHarness`. Expected: `failed: 0`.

- [ ] **Step 6: Measure and set the target.** From the worktree root:

```bash
timeout 1200 dotnet build tests/Darkraise.Imaging.Benchmarks.Runner/Darkraise.Imaging.Benchmarks.Runner.csproj -c Release --disable-build-servers -v q -nologo
timeout 1800 tests/Darkraise.Imaging.Benchmarks.Runner/bin/Release/net10.0-windows/imaging-bench.exe bench export.estimate.ms open.jpeg24
```

Read the medians: M for `export.estimate.ms` and J for `open.jpeg24` (ms). Compute R = 1000 / J, `open.jpeg24`'s headroom ratio (its target is 1000). Set the JSON target to M × R rounded up to the next 50. Paste the run's output, J, R and the target into the report. Rerun `WTEST BenchmarkHarness` (expected `failed: 0`).

- [ ] **Step 7: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Imaging.Benchmarks tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks`; `git commit -m "feat(bench): time the export size estimate"`.

---

### Task 20: Exact pixels instead of non-zero checks

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Formats/DfpWriterTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/ExportServiceTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 52

**Depends on:** Task 14
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Replace the assertions.** In `DfpWriterTests.Write_WithoutAnyBackend_EmbedsAPreviewTheEngineDecodes`, replace `Assert.Contains(sink.Pixels, b => b != 0);` with:

```csharp
        // Layer B paints only tile (0, 0), the top-left 256 px of the canvas, which the factor-11 preview
        // shrinks to its top-left 23 px; the rest is transparent.
        byte[] painted = sink.Pixel8At(5, 5);
        Assert.Equal(0x7F, painted[3]);
        Assert.Equal(painted[0], painted[1]);
        Assert.Equal(painted[1], painted[2]);
        Assert.Equal(0, sink.Pixel8At(60, 60)[3]);
```

In `ExportServiceTests.ExportAsync_Png_WithoutAnyBackend_WritesAFileTheEngineDecodes`, replace `Assert.Contains(sink.Pixels, b => b != 0);` with:

```csharp
            // The whole 64 px document lies inside layer B's one painted tile, so every pixel is the same.
            int bpp = sink.Format.BytesPerPixel;
            byte[] first = sink.Pixels[..bpp];
            for (int i = 0; i < sink.Pixels.Length; i += bpp)
                Assert.True(sink.Pixels.AsSpan(i, bpp).SequenceEqual(first), $"pixel {i / bpp} differs from pixel 0");
            if (depth == PixelDepthOption.Bpc16)
                Assert.Equal((ushort)0x7F7F, sink.Pixel16At(0, 0)[3]);
            else
                Assert.Equal(0x7F, sink.Pixel8At(0, 0)[3]);
```

- [ ] **Step 2: Run them** — `CBUILD`, `CTEST DfpWriterTests`, `CTEST ExportServiceTests`. Expected: `failed: 0`. If the 16-bit alpha is not `0x7F7F`, the export's depth conversion does not expand by ×257. Report the value as NEEDS_CONTEXT, and do not loosen the assertion.

- [ ] **Step 3: Check by mutation.** In `PngEncoder.ToRgba8`, set the alpha byte to `0xFF`. Both `CTEST` runs then fail. Revert and rerun to `failed: 0`. Paste both outputs. The task commits no change to `PngEncoder.cs`.

- [ ] **Step 4: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Tests/Imaging/Formats/DfpWriterTests.cs tests/Darkraise.Tests/Imaging/Formats/ExportServiceTests.cs`; `git commit -m "test(imaging): assert exact preview and export pixels"`.

---

### Task 21: Fake text backend: wrapping, breaks, ranges, depth, transform

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Text/FakeTextBackendTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 98

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Add the tests.** One em is 24 px at 24 pt and 72 ppi, so a box advances 14.4 px, a space 7.2 px, and a line is 24 px tall. Add to `FakeTextBackendTests.cs`:

```csharp
    [Fact]
    public void AParagraph_WrapsAtItsBoxWidth()
    {
        var content = Content("abcd") with { Kind = TextKind.Paragraph, BoxSize = new SizeD(30, 100) };
        using var layout = FakeTextBackend.Instance.CreateLayout(content, 72);
        using var unwrapped = Layout("abcd");

        // a and b fit in 30 px (28.8); c would end at 43.2, so c and d start the second line.
        Assert.Equal(new RectD(0, 0, 28.8, 48), layout.Metrics);
        Assert.Equal(new RectD(0, 0, 57.6, 24), unwrapped.Metrics);
    }

    [Theory]
    [InlineData("ab\ncd")]
    [InlineData("ab\r\ncd")]
    public void ALineBreak_StartsTheNextLine(string text)
    {
        using var layout = Layout(text);
        int c = text.IndexOf('c');

        Assert.Equal(48, layout.Metrics.Height);
        var caret = layout.HitTestTextPosition(c);
        Assert.Equal(0, caret.X);
        Assert.Equal(24, caret.Y);
    }

    [Fact]
    public void HitTestTextRange_GivesOneRectPerLine()
    {
        using var layout = Layout("ab\ncd");

        Assert.Equal(ImmutableArray.Create(new RectD(14.4, 0, 14.4, 24), new RectD(0, 24, 14.4, 24)), layout.HitTestTextRange(1, 3));
    }

    [Fact]
    public void RasterizeToBuffer_At16Bits_ExpandsEachSampleBy257()
    {
        var content = Content("a") with { Style = Content("a").Style with { Color = new ColorRgba(200, 100, 50, 255) } };
        using var layout = FakeTextBackend.Instance.CreateLayout(content, 72);
        var region = new RectI(0, 0, 16, 16);
        var pixels = new byte[region.Width * region.Height * 8];

        layout.RasterizeToBuffer(region, 1.0, pixels, TileFormat.Bgra16, CancellationToken.None);

        var pixel = MemoryMarshal.Cast<byte, ushort>(pixels.AsSpan(((8 * region.Width) + 7) * 8, 8));
        Assert.Equal(new ushort[] { 50 * 257, 100 * 257, 200 * 257, 255 * 257 }, pixel.ToArray());
    }

    [Fact]
    public void AContentTransform_MapsTheBoxes()
    {
        var region = new RectI(0, 0, 64, 64);
        var plain = new byte[region.Width * region.Height * 4];
        var scaled = new byte[plain.Length];
        using (var layout = FakeTextBackend.Instance.CreateLayout(Content("a"), 72))
            layout.RasterizeToBuffer(region, 1.0, plain, TileFormat.Bgra8, CancellationToken.None);
        using (var layout = FakeTextBackend.Instance.CreateLayout(Content("a") with { Transform = Matrix3x2D.Scale(2, 2) }, 72))
            layout.RasterizeToBuffer(region, 1.0, scaled, TileFormat.Bgra8, CancellationToken.None);

        // 'a' covers x [0, 14.4) and y [0, 19.2); doubled, it covers x [0, 28.8) and y [0, 38.4).
        Assert.Equal(0, plain[AlphaAt(region, 20, 30)]);
        Assert.Equal(255, scaled[AlphaAt(region, 20, 30)]);
        Assert.Equal(0, scaled[AlphaAt(region, 40, 30)]);
    }
```

Add `using System.Runtime.InteropServices;`. `TextStyle` is a record, so `with` works on it.

- [ ] **Step 2: Run them** — `CBUILD`, `CTEST FakeTextBackendTests`. Expected: `failed: 0`. If a metric differs only in the last floating-point digit, compare with `Assert.Equal(expected, actual, precision: 9)` per component, and paste the difference into the report.

- [ ] **Step 3: Check by mutation.** In `tests/Darkraise.Imaging.Testing/FakeTextBackend.cs`, make one change at a time, run `CBUILD` and `CTEST FakeTextBackendTests` after each, and revert it before the next. The project sets `TreatWarningsAsErrors`, so each mutated condition stays non-constant (an `if (false)` would raise CS0162 and fail the build):
  - `WriteWide`'s `* 257` becomes `* 256`: the 16-bit test fails.
  - `if (x > 0 && x + advance > wrapAt)` becomes `if (x < 0 && x + advance > wrapAt)`: the wrap test fails.
  - The line-break test `if (element is "\r\n" or "\n" or "\r")` becomes `if (element.Length < 0)`: both rows of `ALineBreak_StartsTheNextLine` fail.
  - In `HitTestTextRange`, add `break;` after `rects.Add(new RectD(x0, line.Y, x1 - x0, _lineHeight));`: `HitTestTextRange_GivesOneRectPerLine` fails.
  - In `Cover`, `Matrix3x2D.Scale(scale, scale) * _content.Transform` becomes `Matrix3x2D.Scale(scale, scale)`: `AContentTransform_MapsTheBoxes` fails.

  Rerun to `failed: 0` at the end. Paste the outputs. The task commits no change to `FakeTextBackend.cs`.

- [ ] **Step 4: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Tests/Imaging/Text/FakeTextBackendTests.cs`; `git commit -m "test(imaging): cover the fake text backend's rules"`.

---

### Task 22: Timer, watchdog and fault-channel flakes

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/Automation/TimerTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/UiThreadWatchdogTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/FaultChannelIsolationTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 14, 83, 78

**Depends on:** Task 13
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Wait on the event, not the clock.** `TimerTests.After_FiresOnlyOnce` becomes:

```csharp
    [Fact]
    public async Task After_FiresOnlyOnce()
    {
        int count = 0;
        var fired = new TaskCompletionSource();
        using var timer = Timer.After(
            50,
            () =>
            {
                Interlocked.Increment(ref count);
                fired.TrySetResult();
            }
        );

        Assert.Same(fired.Task, await Task.WhenAny(fired.Task, Task.Delay(TimeSpan.FromSeconds(30))));
        await Task.Delay(300);
        Assert.Equal(1, Volatile.Read(ref count));
    }
```

- [ ] **Step 2: Give the watchdog wait room.** In `UiThreadWatchdogTests.WaitForStall`, change `TimeSpan.FromSeconds(5)` to `TimeSpan.FromSeconds(30)`. The wait returns on the first matching stall, so a passing run is no slower.

- [ ] **Step 3: Scope the fault.** In `FaultChannelIsolationTests.cs`, the fault at line 49 becomes `$"save.temp-write@{engine.SessionId}={IoErrors.DiskFullError}:1"`. Use the engine variable that test creates, as the sibling fact at line 85 does with `engineA`.

- [ ] **Step 4: Run them** — `WBUILD`, `WTEST TimerTests`, `WTEST UiThreadWatchdogTests`; `CBUILD`, `CTEST FaultChannelIsolationTests`. Expected: `failed: 0` each. Run the three filters five times each and paste the totals into the report.

- [ ] **Step 5: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Win32UI.Tests/Automation/TimerTests.cs tests/Darkraise.Win32UI.Tests/UiThreadWatchdogTests.cs tests/Darkraise.Tests/Imaging/Formats/FaultChannelIsolationTests.cs`; `git commit -m "test: wait on events in three flaky tests"`.

---

### Task 23: open.png24 and export.png24 rows

**Files:**
- Create: `tests/Darkraise.Imaging.Benchmarks/Rows/OpenPng24BenchRow.cs`
- Create: `tests/Darkraise.Imaging.Benchmarks/Rows/ExportPng24BenchRow.cs`
- Modify: `tests/Darkraise.Imaging.Benchmarks/ImagingBenchmarks.cs`
- Modify: `tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkHarnessRowsTests.cs`

**Interfaces:**
- Consumes: Contract C3
- Produces: Contract C5 (`open.png24`, `export.png24`)

**Items:** 57

**Depends on:** Task 19
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing tests (red first).** In `BenchmarkHarnessRowsTests.cs`, add `["open.png24"] = true,` and `["export.png24"] = true,` to `PinnedGating` after `["export.estimate.ms"] = true,`, and add:

```csharp
    [Fact]
    public void OpenPng24_OpensARealPng()
    {
        var row = new OpenPng24BenchRow(width: 64, height: 48, coldRuns: 1);

        var sample = row.Measure();

        Assert.Equal(1, sample.Samples);
        Assert.Equal(new SizeI(64, 48), row.LastOpenedCanvasSize);
    }

    [Fact]
    public void ExportPng24_WritesARealPng()
    {
        var row = new ExportPng24BenchRow(width: 64, height: 48, runs: 1);

        var sample = row.Measure();

        Assert.Equal(1, sample.Samples);
        Assert.NotNull(row.LastExportBytes);
        Assert.True(row.LastExportBytes!.Value > 0);
    }
```

`WBUILD`. Expected: CS0246 for both row types.

- [ ] **Step 2: Create `OpenPng24BenchRow.cs`**:

```csharp
using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Benchmarks.Rows;

// Full open time of a 24 MP PNG through the engine's own decoder, the PNG counterpart of open.jpeg24.
public sealed class OpenPng24BenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _coldRuns;

    public OpenPng24BenchRow(int width = SyntheticPng24.Width, int height = SyntheticPng24.Height, int coldRuns = 3)
    {
        _width = width;
        _height = height;
        _coldRuns = coldRuns;
    }

    public override string Id => "open.png24";

    // Test-only proof of real work: set only once a real OpenAsync has decoded a canvas of this size.
    public SizeI? LastOpenedCanvasSize { get; private set; }

    public override BenchSample Measure()
    {
        string path = SyntheticPng24.Write(_width, _height);
        EngineRuntime? engine = null;
        try
        {
            engine = BenchEngines.Create(new EngineOptions());
            var samples = new double[_coldRuns];
            for (int i = 0; i < _coldRuns; i++)
            {
                var sw = Stopwatch.StartNew();
                var open = engine.Documents.OpenAsync(path).GetAwaiter().GetResult();
                sw.Stop();
                LastOpenedCanvasSize = open.Document.CurrentRevision.CanvasSize;
                samples[i] = sw.Elapsed.TotalMilliseconds;
                engine.Documents.CloseAsync(open.Document.Id).GetAwaiter().GetResult();
            }
            Array.Sort(samples);
            // Value is the MEDIAN; the maximum is Worst, not P99. See TileBlendBenchRow.
            return new BenchSample(samples[samples.Length / 2], null, null, _coldRuns) { Worst = samples[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            File.Delete(path);
        }
    }
}
```

- [ ] **Step 3: Create `ExportPng24BenchRow.cs`**:

```csharp
using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;

namespace Darkraise.Imaging.Benchmarks.Rows;

// Full export time of a 24 MP document to an 8-bit PNG through the engine's own encoder.
public sealed class ExportPng24BenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _runs;

    public ExportPng24BenchRow(int width = SyntheticPng24.Width, int height = SyntheticPng24.Height, int runs = 3)
    {
        _width = width;
        _height = height;
        _runs = runs;
    }

    public override string Id => "export.png24";

    // Test-only proof of real work: set only from the length of a file a real ExportAsync wrote.
    public long? LastExportBytes { get; private set; }

    public override BenchSample Measure()
    {
        string source = SyntheticPng24.Write(_width, _height);
        EngineRuntime? engine = null;
        try
        {
            engine = BenchEngines.Create(new EngineOptions());
            var open = engine.Documents.OpenAsync(source).GetAwaiter().GetResult();
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                Metadata: MetadataPolicy.StripAll,
                ColorMode: ExportColorMode.ConvertToSRgb
            );
            var samples = new double[_runs];
            for (int i = 0; i < _runs; i++)
            {
                string path = Path.Combine(Path.GetTempPath(), $"df-pngexport-{Guid.NewGuid():N}.png");
                try
                {
                    var sw = Stopwatch.StartNew();
                    engine.Export.ExportAsync(open.Document.CurrentRevision, path, settings, null, default).GetAwaiter().GetResult();
                    sw.Stop();
                    samples[i] = sw.Elapsed.TotalMilliseconds;
                    LastExportBytes = new FileInfo(path).Length;
                }
                finally
                {
                    File.Delete(path);
                }
            }
            Array.Sort(samples);
            // Value is the MEDIAN; the maximum is Worst, not P99. See TileBlendBenchRow.
            return new BenchSample(samples[samples.Length / 2], null, null, _runs) { Worst = samples[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            File.Delete(source);
        }
    }
}
```

- [ ] **Step 4: Register the rows.**
  - In `ImagingBenchmarks.Rows()`, add `new OpenPng24BenchRow(),` and `new ExportPng24BenchRow(),` directly after `new ExportEstimateLatencyBenchRow(),`.
  - In the targets JSON, add after the `export.estimate.ms` row: `{ "id": "open.png24", "target": 2000, "unit": "ms", "gated": true },` and `{ "id": "export.png24", "target": 5000, "unit": "ms", "gated": true },`. Step 6 replaces both targets with measured values.

- [ ] **Step 5: Run the tests** — `WBUILD`, `WTEST BenchmarkHarness`. Expected: `failed: 0`.

- [ ] **Step 6: Measure and set the targets** — the Task 19 Step 6 build, then `timeout 3600 tests/Darkraise.Imaging.Benchmarks.Runner/bin/Release/net10.0-windows/imaging-bench.exe bench open.png24 export.png24 open.jpeg24`. Compute R = 1000 / the `open.jpeg24` median (its headroom ratio; its target is 1000) and set each new row's target to its median × R, rounded up to the next 50. Paste the output, R and both targets, then rerun `WTEST BenchmarkHarness` (expected `failed: 0`).

- [ ] **Step 7: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Imaging.Benchmarks tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks`; `git commit -m "feat(bench): gate PNG open and export time"`.

---

### Task 24: Workflow permissions, timeout and a long comment

**Files:**
- Modify: `.github/workflows/publish.yml`
- Modify: `.github/workflows/ci.yml`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 17, 101, 98

**Depends on:** Task 7
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Edit `publish.yml`.** The `portable:` job becomes:

```yaml
  portable:
    uses: ./.github/workflows/portable-tests.yml
    permissions:
      contents: read
```

Its `Core tests` step's `run:` gains `--timeout 3600` after `--project core`. The comment above `Imaging editor tests` becomes two lines:

```yaml
      # Darkraise.Imaging.Editor ships as a package below, so its suite runs first, one namespace shard per
      # process.
```

- [ ] **Step 2: Edit `ci.yml`.** Its `Core tests` step's `run:` gains `--timeout 3600` after `--project core`.

- [ ] **Step 3: Check the YAML** — `node -e "const y=require('js-yaml');for(const f of ['ci','publish','portable-tests'])y.load(require('fs').readFileSync('.github/workflows/'+f+'.yml','utf8'));console.log('ok')"`. Expected: `ok`. If `js-yaml` is not installed, use `npx --yes js-yaml .github/workflows/publish.yml > /dev/null && npx --yes js-yaml .github/workflows/ci.yml > /dev/null && echo ok`.

- [ ] **Step 4: Commit** — `git add .github/workflows`; `git commit -m "ci: scope portable permissions, raise core timeout"`.

---

### Task 25: EPUB fallbacks, HTML collections and ModComparator culture

**Files:**
- Create: `tests/Darkraise.Tests/Text/Epub/FormatReaderFallbackTests.cs`
- Test: `tests/Darkraise.Tests/Text/Html/HtmlCollectionConcurrencyTests.cs`
- Test: `tests/Darkraise.Tests/Games/SpaceRanger/ModComparatorTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 66, 68, 69

**Depends on:** Task 16
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Create `FormatReaderFallbackTests.cs`**:

```csharp
using System.Xml.Linq;
using Darkraise.Text.Epub.Format.Readers;

namespace Darkraise.Tests.Text.Epub;

public class FormatReaderFallbackTests
{
    [Fact]
    public void NcxReader_WithoutAHead_HasNoMeta() =>
        Assert.Empty(NcxReader.Read(XDocument.Parse("<ncx xmlns=\"http://www.daisy.org/z3986/2005/ncx/\"/>")).Meta);

    [Fact]
    public void NavReader_WithoutABody_HasNoNavs() =>
        Assert.Empty(NavReader.Read(XDocument.Parse("<html xmlns=\"http://www.w3.org/1999/xhtml\"/>")).Body.Navs);

    [Fact]
    public void OcfReader_WithoutRootfiles_HasNoRootFiles() =>
        Assert.Empty(
            OcfReader.Read(XDocument.Parse("<container xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"/>")).RootFiles
        );
}
```

- [ ] **Step 2: Cover the other locked collections.** Add to `HtmlCollectionConcurrencyTests.cs`:

```csharp
    [Fact]
    public async Task NodeCollection_ConcurrentAddsAndReads_KeepsEveryNode()
    {
        var doc = HtmlParser.Parse("<html><body></body></html>");
        var collection = new HtmlNodeCollection();
        var batches = Enumerable
            .Range(0, 8)
            .Select(_ => Enumerable.Range(0, 200).Select(_ => doc.CreateElement("span")).ToArray())
            .ToArray();

        await Task.WhenAll(
            batches.Select(batch =>
                Task.Run(() =>
                {
                    foreach (var node in batch)
                    {
                        collection.Add(node);
                        _ = collection.Count;
                        foreach (var _ in collection) { }
                    }
                })
            )
        );

        Assert.Equal(1600, collection.Count);
    }

    [Fact]
    public async Task AttributeCollection_ConcurrentAddsAndReads_KeepsEveryAttribute()
    {
        var collection = new HtmlAttributeCollection();

        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(worker =>
                    Task.Run(() =>
                    {
                        for (int i = 0; i < 200; i++)
                        {
                            collection.Add($"a{worker}-{i}", "v");
                            _ = collection.Count;
                            foreach (var _ in collection) { }
                        }
                    })
                )
        );

        Assert.Equal(1600, collection.Count);
    }
```

- [ ] **Step 3: Pin the comparator's culture.** Add to `ModComparatorTests.cs` (`using Darkraise.Games.SpaceRanger.Models;` if missing):

```csharp
    [Fact]
    public void CompareModuleInfo_UnderAnotherCulture_WritesNoNormalResourcesInvariantly()
    {
        FileDiff? diff = null;

        TestCulture.RunUnderGerman(() =>
            diff = new ModComparator(null!).CompareModuleInfo(
                new ModuleInfo("ModuleInfo.txt") { NoNormalResources = -1 },
                new ModuleInfo("ModuleInfo.txt") { NoNormalResources = -2 }
            )
        );

        var item = Assert.Single(diff!.DiffItems, i => i.Key == ModuleInfo.KeyNoNormalResources);
        Assert.Equal("-1", item.NewValue);
        Assert.Equal("-2", item.OldValue);
    }
```

`TestCulture.RunUnderGerman` (`tests/Darkraise.Tests/TestCulture.cs`) clones `de-DE` and sets its negative sign to `~`, so a culture-sensitive `ToString()` would write `~1`. The spec names `tr-TR`, whose negative sign is `-`, so it could not catch the regression; the helper the project already uses can. If `FileDiff` is in another namespace, add the using the compiler names.

- [ ] **Step 4: Run them** — `CBUILD`, `CTEST FormatReaderFallbackTests`, `CTEST HtmlCollectionConcurrencyTests`, `CTEST ModComparatorTests`. Expected: `failed: 0`.

- [ ] **Step 5: Check by mutation**, reverting each change and pasting each red output:
  - In `NcxReader.Read`, change the `?? []` after the `Meta` expression to `?? null!`: `NcxReader_WithoutAHead_HasNoMeta` fails. (Deleting `?? []` does not build: the members are non-nullable, and CS8601 is an error under `TreatWarningsAsErrors`.)
  - In `NavReader.Read`, change the `?? []` that ends the `Navs =` expression to `?? null!`: `NavReader_WithoutABody_HasNoNavs` fails.
  - In `OcfReader.Read`, change the `?? []` that ends the `RootFiles =` expression to `?? null!`: `OcfReader_WithoutRootfiles_HasNoRootFiles` fails.
  - In `HtmlAttributeCollection.Add(string name, string value)`, remove the `_lock.Enter()`/`Exit()` pair, keeping the body: `AttributeCollection_...` fails or throws. A race may not show on one run: run it up to five times and paste the first red.
  - In `HtmlNodeCollection.Add`, remove the `_lock.Enter()`/`Exit()` pair, keeping the body: `NodeCollection_...` fails or throws.
  - In `ModComparator.CompareModuleInfo`, drop `CultureInfo.InvariantCulture` from the two `NoNormalResources` `ToString` calls: the culture test fails.

  Rerun to `failed: 0`. The task commits no change under `src/`.

- [ ] **Step 6: Format and commit** — csharpier (ignore-path form); `git add tests/Darkraise.Tests/Text tests/Darkraise.Tests/Games/SpaceRanger/ModComparatorTests.cs`; `git commit -m "test(core): cover EPUB, HTML, comparator gaps"`.

---

### Task 26: darkfoto measures the new rows

**Files:**
- Modify: `DF/tests/Darkfoto.Benchmarks/DfverifyProgram.cs`
- Test: `DF/tests/Darkfoto.App.Tests/DfverifyCommandTests.cs`

**Interfaces:**
- Consumes: Contract C5
- Produces: none

**Items:** 36, 57

**Depends on:** Task 19, Task 23
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Branch darkfoto**

```bash
cd /c/Repositories/Personal/darkfoto
git status --short   # expected: prints nothing
git switch main && git switch -c feat/cross-platform-6-sweep
```

- [ ] **Step 2: See the red** — `cd /c/Repositories/Personal/darkfoto && timeout 1800 dotnet test --project tests/Darkfoto.App.Tests -- --filter-class "*DfverifyCommandTests"; dotnet build-server shutdown`. Expected: `BenchRows_CoverEveryTargetInBothFiles` fails, naming `export.estimate.ms`, `open.png24` and `export.png24` as targets without rows.

- [ ] **Step 3: Add the rows.**
  - In `DfverifyProgram.BenchRows()`, add `new ExportEstimateLatencyBenchRow(),`, `new OpenPng24BenchRow(),` and `new ExportPng24BenchRow(),` after `new ExportEstimateBenchRow(),`.
  - In `DfverifyCommandTests.BenchRows_IncludeEveryShippedRowId`, add `"export.estimate.ms"`, `"open.png24"` and `"export.png24"` after `"export.estimate"`.

- [ ] **Step 4: Run the test** — the Step 2 command. Expected: every `DfverifyCommandTests` test passes.

- [ ] **Step 5: Format and commit** — `git status --short | awk '{print $NF}' | grep '\.cs$' | xargs -r csharpier format`; `git add tests/Darkfoto.Benchmarks/DfverifyProgram.cs tests/Darkfoto.App.Tests/DfverifyCommandTests.cs`; `git commit -m "test(bench): measure the engine's new PNG rows"`.

---

### Task 27: CHANGELOG, CLAUDE.md and comments

**Files:**
- Modify: `CHANGELOG.md`, `CLAUDE.md`
- Modify (comments and wrapping only): `tests/Darkraise.Win32UI.Tests/TokenGalleryCoverageTests.cs`, `src/Darkraise/Imaging/Formats/IRasterSink.cs`, `src/Darkraise/Imaging/EngineRuntime.cs`, `tests/Darkraise.Tests/Imaging/Formats/PluginProbeTests.cs`, `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs`, `src/Darkraise/Imaging/Text/TextEditSession.cs`, `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`, `src/Darkraise/Imaging/Formats/Export/ExportService.cs`, `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Derive/ScriptDeriver.cs`, `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptSource/Compile/ScriptTextExtractor.cs`, `src/Darkraise/Net/ProxyProviders/ProxyJsonContext.cs`, `src/Darkraise/Settings/SettingsOptions.cs`, `src/Darkraise/Imaging/Develop/Pipeline/CompiledDevelopPlan.cs`, `src/Darkraise/Imaging/Develop/Pipeline/Spatial/LevelPixels.cs`, `tests/Darkraise.Tests/Imaging/CorpusAttribute.cs`, `tests/Darkraise.Win32UI.Tests/Imaging/CorpusAttribute.cs`, `tests/Darkraise.Tests/Imaging/HangGuard.cs`, `tests/Darkraise.Win32UI.Tests/Imaging/HangGuard.cs`, `tests/Darkraise.Tests/Imaging/Viewports/RenderDirectorTests.cs`

**Interfaces:**
- Consumes: Contract C4, Contract C5
- Produces: none

**Items:** 15, 31, 53, 58, 70, 71, 77, 99, 100

**Depends on:** Task 8, Task 9, Task 10, Task 11, Task 12, Task 13, Task 14, Task 15, Task 16, Task 17, Task 18, Task 19, Task 20, Task 21, Task 22, Task 23, Task 24, Task 25, Task 26
**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: CHANGELOG fixes** (all under `## [Unreleased]`):
  - Line 13: `moved from darkfoto. cross-platform, NativeAOT compatible` becomes `moved from darkfoto. Cross-platform, NativeAOT compatible`.
  - Line 29: `` `tools/test-imaging.sh --project editor` runs the editor's suite shard by shard. `` becomes `` `tools/test.sh --project editor` runs the editor's suite shard by shard. ``.
  - `### Changed`: move every bullet that starts with `**Breaking:**`, with its sub-bullets and in its current order, above the first bullet that does not.
  - The `Darkraise.Text.Ini` and `Darkraise.Text.Structured` bullet starts `` `Darkraise.Text.Ini` (and `.Core`) and `Darkraise.Text.Structured` (and `.Models`, `.Builders`): ``.
  - The JPEG orientation bullet (`a JPEG export with `MetadataPolicy.Preserve` stamps EXIF orientation 1 whenever the document holds stored EXIF`) becomes ``a JPEG export stamps EXIF orientation 1 whenever it carries a metadata carrier or the document holds stored EXIF or XMP, under any metadata policy, as a TIFF export already did``, keeping the rest of the bullet.

- [ ] **Step 2: CHANGELOG entries for this branch (C4, C5)** — under `### Changed`, after the Breaking bullets:

```markdown
- **Breaking:** `EpubFile.AbsolutePath`, `Href`, `MimeType` and `Content` are `required`: an `EpubTextFile` or
  `EpubByteFile` built outside the library sets all four in its initializer.
- `DibV5.Encode` and `DibV5.EncodeLegacyDib` throw `ArgumentOutOfRangeException` for an empty size and
  `ArgumentException` for a buffer shorter than the image, instead of `FileFormatException`; the engine's PNG encoder
  does the same.
- The BMP `CodecDescriptor` reports `CanEncode` false: nothing in the engine writes a BMP.
- `WindowsImageCodecs` and the DirectWrite text layouts throw `ObjectDisposedException` when used after `Dispose`.
- `ScriptBase.ExitScript` and `Dispose` share one teardown: after `Dispose`, `ExitScript` only raises `OnExited`;
  a body that ignores cancellation is waited for five seconds, a script disposed from its own body does not wait on
  itself, and the logger is released.
- A PNG's `iCCP` profile or `iTXt` XMP packet whose zlib stream is cut short or lacks its checksum is dropped
  instead of kept in part.
```

and under `### Added`:

```markdown
- Benchmark rows `export.estimate.ms` (the size estimate's latency), `open.png24` and `export.png24` (a 24 MP PNG
  through the engine's own codec), gated on the reference machine.
```

Write the `Breaking:` bullet among the existing Breaking bullets, at the end of that group.

- [ ] **Step 3: CLAUDE.md** — in the `Darkraise.Imaging.Benchmarks` line under Tests & Samples, `the engine's benchmark harness and nineteen rows with their targets` becomes ``the engine's benchmark harness (`net10.0-windows`) and twenty-two rows with their targets``.

- [ ] **Step 4: Comments and wrapping**, each a comment-only or whitespace-only edit:
  - `TokenGalleryCoverageTests.cs:9-10`: say what the project references, `src/`, `tests/Darkraise.Imaging.Testing`, `tests/Darkraise.Imaging.Benchmarks` and three samples, instead of "references only src/".
  - `IRasterSink.cs:13`: after "(1-8)", add `; any other value is treated as 1 (upright)`. Check that `TileRasterSink.Begin` does this first: if it throws instead, write what it does.
  - `EngineRuntime.cs:162`, `DocumentManager.Open.cs:206-208`, `ExportService.cs:76`, `ScriptTextExtractor.cs:37`, `ProxyJsonContext.cs:8`, `SettingsOptions.cs:24`, `CompiledDevelopPlan.cs:400` and `:525`, and `LevelPixels.cs:95`: rewrap the comment, or let csharpier rewrap the code, so no line is over 130 columns and comment lines in a block are of even width.
  - `PluginProbeTests.cs:252`: name the members `DocumentManager.Open.cs` uses now (find them with `rg -n "Metadata|Blocks" src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`) instead of `ExtractMetadata`/`ExtractBlocks`.
  - `ExportAsViewModelTests.cs:251`: `Formats/Wic/WicEncoder.cs` becomes `src/Darkraise.Win32UI/Imaging/Wic/WicEncoder.cs`.
  - `TextEditSession.cs:13` and `:483`: "DirectWrite" becomes "the text backend" where the sentence is about whatever backend the runtime has.
  - `ScriptDeriver.cs:194`: `ScriptCompiler.DecodeArrayElements` becomes `ScriptCompiler.Compilation.DecodeArrayElements`.
  - Both `CorpusAttribute.cs:8`: `AttributeUsage(AttributeTargets.Class | AttributeTargets.Method ...)` becomes `AttributeUsage(AttributeTargets.Class ...)`, keeping its other arguments. Then `rg -n "\[Corpus\]" tests` must show only class-level uses; if a method uses it, report NEEDS_CONTEXT.
  - Both `HangGuard.cs:6` and `RenderDirectorTests.cs:106,112`: replace the `ParallelismCap` references with the current fact: xUnit's default parallelism, one collection per core, since `ParallelismCap.cs` was deleted.

- [ ] **Step 5: Verify** — `BUILD` (expected: `errors: 0`, and the Task 7 Step 4 count prints `0`); `awk 'length > 130 {print FILENAME": "FNR}'` over the `.cs` files of this task (expected: prints nothing); `TEST core Corpus` is not needed (no behaviour change); `TEST win32ui TokenGallery` (expected `win32ui: passed`).

- [ ] **Step 6: Format and commit** — csharpier on the changed `.cs` files; `git add -A CHANGELOG.md CLAUDE.md src tests`; `git commit -m "docs: record the sweep, fix stale comments"`.

---

### Task 28: Acceptance run and register

**Files:**
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (git-ignored, force-added)
- Create: `docs/superpowers/notes/2026-10-12-cross-platform-6-acceptance.md` (git-ignored, force-added)

**Interfaces:**
- Consumes: Contract C1
- Produces: none

**Items:** 79

**Depends on:** Task 27
**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Build and run every suite** — `BUILD` (expected `errors: 0`, Task 7 Step 4 count `0`), then `SUITES` (background, Monitor). Expected: three `passed` lines. Each total is the C1 total plus the tests this branch added; list the differences per suite in the acceptance note. Then `pwsh -NoProfile -File tools/orphans.ps1`: expected, nothing this run started.

- [ ] **Step 2: Look at the demo's Image page** — `bash tools/capture.sh --mode dark,light "Image"`. Open both PNGs with the Read tool and confirm the image area shows the orange `#EA580C` tile in both modes. If the page label differs, list the labels with `bash tools/capture.sh --help` and use the one holding `MediaDemos`' image section.

- [ ] **Step 2a: Run the benchmark and darkfoto checks (spec §8 item 4)** — `bash tools/bench-imaging.sh export.estimate.ms open.png24 export.png24`. Expected: three rows, each with a nonzero median. Then (darkfoto's `global.json` selects the Microsoft Testing Platform runner, so options follow `--`) `cd /c/Repositories/Personal/darkfoto && timeout 1800 dotnet test --project tests/Darkfoto.App.Tests -- --filter-class "*DfverifyCommandTests" --filter-class "*SpikeRowTests"; dotnet build-server shutdown; cd /c/Repositories/Personal/darkraise-framework`. Expected: every test passes.

- [ ] **Step 3: Write the acceptance note** — `docs/superpowers/notes/2026-10-12-cross-platform-6-acceptance.md`, with the build line, the three suite totals against C1, the orphan check, the capture paths and what they show, the Step 2a outputs, and the benchmark targets set in Tasks 19 and 23.

- [ ] **Step 4: Update the register** with `bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register set docs/superpowers/registers/2026-10-09-cross-platform.md <id> <state> --note "<note>"`:
  - Rows 14, 15, 17, 31, 32, 33, 36, 39, 40, 43, 45, 46, 49, 52, 53, 54, 57, 58, 65, 66, 67, 68, 69, 70, 71, 77, 78, 80, 81, 82, 83, 89, 90, 99, 100 and 101 become `done`, each note naming its commit.
  - Row 36 also gets `--acceptance "the export.estimate.ms row reports a nonzero latency that moves when export cost moves (spec 6 §4.3)"` in the same `register set` call.
  - Row 13 becomes `done` with the note "stale output under the old net10.0-windows folder; deleted, no project copies bin".
  - Row 79 becomes `done` with "ParallelismCap.cs is deleted".
  - Row 51 stays `open` with the note "walk and grey16 fixed in <commit>; Difference still ignores EXIF, XMP and orientation (WIC's DecodeToSink returns no metadata)".
  - Row 91 stays `open` with "test-project warnings fixed; 15 IL2026/IL3050 remain in four PublishAot samples that bootstrap by reflection (new row)".
  - Row 98 stays `open` with "strict analysis, FakeTextBackendTests gaps, publish.yml comment and CHANGELOG line 29 landed; NEEDS CI parts and MaxThreads=16 remain".

  Then add four rows with `scripts/register add`:
  - "SettingsStore default path: move to a per-user folder with a migration of the old file (owner ruling 2026-10-12: own spec)"
  - "Run dr-superpowers:test-simplifier over the suites after the spec 6 sweep (row 76, owner ruling 2026-10-12)"
  - "JPEG and TIFF CodecDescriptors report CanEncode true when no system codec backend is registered (found 2026-10-12)"
  - "Four PublishAot samples (Win32UIDemo, Win32UIDramlDemo, Win32UIShowcase, Win32UIDramlShowcase) bootstrap through reflection: move them to RunAot with registered views (15 IL2026/IL3050)"

  Run `scripts/register check` on the file: expected `register: 0 errors`.

- [ ] **Step 5: Commit** — `git add -f docs/superpowers/registers/2026-10-09-cross-platform.md docs/superpowers/notes/2026-10-12-cross-platform-6-acceptance.md`; `git commit -m "docs(register): record the spec 6 sweep"`.
