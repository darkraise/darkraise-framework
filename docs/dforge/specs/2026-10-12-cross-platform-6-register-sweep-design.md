# Cross-platform spec 6 — the register sweep

**Execution strategy:** parallel — wave 1 (strict test analysis) and wave 3 (documentation) run alone because they touch
files across the tree; wave 2's six lanes own disjoint files and consume only wave 1's commit (§7).

**Written 2026-10-12**, from a read of darkraise-framework at `c6f2d0cb` (`master`, clean), darkfoto at `main` and
darkraise-modder at `master`. Designed in conversation with the owner, who chose the scope ("all of them, in parallel"),
ruled on row 8 and row 76, and approved the design before this draft was written. Every row below was re-checked
against `c6f2d0cb` on 2026-10-12; the locations quoted are from that check.

**Why.** Specs 1 to 5 left 59 open rows in the cross-platform register. Some need the owner's push (CI), some a
modder-repo session, some an owner ruling; the rest are bounded framework fixes, test gaps and documentation debt
that this spec clears in one branch.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`, the rows named in §2.

## 1. Owner rulings (2026-10-12)

1. **Scope:** the framework fixes, the documentation and test gaps, and the CI follow-ups that can be made without a
   hosted run, executed as parallel lanes.
2. **Row 8 (SettingsStore default path) is out.** The modder sets no `SettingsFilePath` and relies on the default, so
   moving the default is a settings migration for a real app; it gets its own spec (§9).
3. **Row 76 (test simplification) runs after this sweep**, as its own plan with dr-superpowers:test-simplifier: it
   needs a stable suite to measure and rewrites the same test files the lanes touch (§9).
4. **2.0.0 is unreleased**, so the small public-API corrections in §4 are taken now, each with a CHANGELOG entry.

## 2. Row disposition

| Group | Rows |
|---|---|
| Done in this spec | 14, 15, 17, 31, 32, 33, 36, 39, 40, 43, 45, 46, 49, 51, 52, 53, 54, 57, 58, 65, 66, 67, 68, 69, 70, 71, 77, 78, 80, 81, 82, 83, 89, 90, 91, 99, 100, 101 |
| Partly done here (the rest stays open) | 98 (strict analysis, `FakeTextBackendTests` gaps, the `publish.yml` comment, CHANGELOG line 29; the NEEDS CI parts and the dropped `MaxThreads=16` stay open) |
| Closed with a note, no code | 13 (stale output under the old `net10.0-windows` folder, dated 2026-07-20; no project copies `bin`; delete the folders), 79 (`ParallelismCap.cs` is deleted) |
| Needs the owner's push | 4, 5, 25, 37, 93 |
| Modder-repo session | 12, 26, 28, 63, 86 |
| Owner ruling | 19, 61, 87, 88, 97 |
| Own spec or plan later | 8, 76 |
| Already deferred, untouched | 9, 10, 11, 20-23, 34, 35, 41, 42, 44, 47, 48, 50, 55, 56, 59, 60, 62, 72-75, 84, 85, 92, 94-96, 102 |

Row 84 (one shard exited 127) stays open: its cause is unknown and nothing here touches it.

## 3. Wave 1 — the test projects build strict

**Rows 91, 98 (strict-analysis part), 100.** Plan 4c moved the engine's tests into `Darkraise.Tests` and
`Darkraise.Win32UI.Tests`, which set neither `TreatWarningsAsErrors` nor `AnalysisLevel`, so those tests lost the
strict build they had in `Darkraise.Imaging.Tests`.

1. Both csproj files gain `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended` and
   `NoWarn $(NoWarn);CA1707;CA1861` with the editor tests' comment (xUnit's `Method_Scenario_Result` names; literal
   arrays in assertions). This is the convention `Darkraise.Imaging.Editor.Tests.csproj` already uses.
2. Measured 2026-10-12 (`--no-incremental`, Debug): with those two rules left out, **268 warnings in 100 files**,
   49 in `Darkraise.Tests` (`CA1826` 26, `CA1816` 9, then single digits) and 219 in `Darkraise.Win32UI.Tests`
   (`CA1305` 57, `CA1859` 51, `CA1822` 32, `CA2020` 18, `CA1816` 13, `CA1711` 8, `CS8778` 7, `CA1001` 7, `IL3050` 4,
   `IL2026` 4, then single digits). The list, one line per warning, is
   `docs/superpowers/notes/2026-10-12-cross-platform-6-test-warning-inventory.txt`.
3. Every warning is fixed in code; no new suppression. Rules from spec 5 §3.3 apply (culture: `CultureInfo.InvariantCulture`
   unless the test is about the current culture; `CA1816`: `GC.SuppressFinalize(this)` in `Dispose`; `CA1001`: the
   test class implements `IDisposable`; `CA1859`: the concrete type). `IL2026`/`IL3050` in a test are fixed by the
   generic or source-generated overload where one exists; where none does, a `[RequiresUnreferencedCode]`-free
   rewrite is not possible and the call is reported back as a ruling request, not suppressed.
4. The `CA1711` pragmas in both `VerificationHooksCollection.cs` and in `Imaging/Benchmarks/BenchmarkRowsCollection.cs`
   are removed where the rule cannot fire on that type; one kept is re-justified in its comment.
5. **Row 91, the samples:** the whole-solution build's warnings in the demo and showcase samples (43 across samples
   and the two test projects at the default level on 2026-10-11) are fixed at the samples' existing analysis level.
   The samples do not become strict.
6. **Done when:** `tools/build.sh solution` reports 0 warnings and 0 errors, and `tools/test.sh --project all` passes
   with the same test counts as `c6f2d0cb` (the counts are recorded before the wave starts).

## 4. Wave 2 — six lanes

Each lane owns the files listed and touches no other; a comment or long line it meets in a file it owns is fixed there,
not left for wave 3. Each lane writes its tests red first (dr-superpowers:test-driven-development) and runs its
suite filtered to the namespaces it touched, then the whole affected suite once.

### 4.1 Lane A1 — PNG and core codecs

**Owns:** `src/Darkraise/Imaging/Formats/Png/**`, `src/Darkraise/Imaging/Formats/Clipboard/DibV5.cs`,
`src/Darkraise/Imaging/Formats/CodecRegistry.cs`, `samples/Darkraise.Win32UIDemo/Assets/solid.png`, and their tests:
`tests/Darkraise.Tests/Imaging/Formats/Png/**`, `OpenAsyncTests.cs`, `DfpWriterTests.cs`, `ExportServiceTests.cs`,
`PluginProbeTests.cs` (core), `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs`.

| Row | Change |
|---|---|
| 45 | `PngFilters.Unfilter` throws `ArgumentOutOfRangeException` for `unit <= 0` and `ArgumentException` for `previous.Length < row.Length`. Tests: the Paeth `pb == pc < pa` tie (`Paeth(12, 6, 10)` is 6) and an empty row for every filter type. |
| 46 | `PngRowConverter.Convert` throws `ArgumentException` when `row` is shorter than `RowBytes(width)` or `destination` shorter than `width * bpp`. Tests: 4-bit palette, 2-bit grey with a transparency key, and `OutputFormat` at depths 1, 2 and 4 for grey and palette. |
| 49 | `PngEncoder` and `DibV5` throw `ArgumentOutOfRangeException` for an empty size and `ArgumentException` for a short buffer, as each already does for its first argument check. `PngEncoderTests` lines 120 and 124 and the `DibV5` equivalents assert the new types. `DibV5` is public: a CHANGELOG Changed bullet. |
| 43 | `PngChunkReader.Inflate` returns no data unless the zlib stream ended (its final block was read; trailing input is allowed). Tests: `iCCP` and `iTXt` XMP chunks whose compressed stream is cut partway through keep no profile and no packet, as the comment at line 45 promises. |
| 39 | `CodecRegistry`'s BMP descriptor sets `CanEncode` to false: nothing in the engine encodes BMP. `OpenAsyncTests` asserts it. CHANGELOG Changed bullet (darkfoto reads `DocumentManager.Codecs`). |
| 40 | Before the asset is replaced, check whether `src/Darkraise.Win32UI/Graphics/PngEncoder.cs` writes rows wider than `IHDR` says. Encode 2x2 RGB and decode it with the managed decoder. If the encoder is at fault, it gets fixed under a red test, and that test belongs to this lane. Then replace the demo's `solid.png` with a valid 2x2 RGB file of the same colour (`#EA580C`) and delete `PngWicParityTests`' special case for it. |
| 51 | `PngWicParityTests.EveryPngInTheRepository` collects refusals and differences across the whole walk and asserts once at the end; the grey16 case compares pixels, not only formats. |
| 52 | `DfpWriterTests` and `ExportServiceTests` replace `Assert.Contains(sink.Pixels, b => b != 0)` with the expected pixel values at known coordinates. |
| 54 | A test asserts the probe result's source (`CodecSource.BuiltIn`) for PNG and for BMP, next to the PSD and plug-in cases. |
| 53 | `CodecRegistry.cs:31` names the built-in signatures (PNG, BMP, PSD, the `.dfp` ZIP header) instead of "wincodec containers". |

### 4.2 Lane A2 — Windows imaging backends

**Owns:** `src/Darkraise.Win32UI/Imaging/**` and `tests/Darkraise.Win32UI.Tests/Imaging/**` except
`Formats/Png/PngWicParityTests.cs` (A1) and `Imaging/Benchmarks/**` (B); also `tests/Darkraise.Tests/Imaging/Text/FakeTextBackendTests.cs`
and `tests/Darkraise.Imaging.Testing/FakeTextBackend.cs`. A row 32 test whose natural home is a core test file that A1
owns goes in a new file in this lane instead.

| Row | Change |
|---|---|
| 33 | `WindowsImageCodecs` gets a disposed flag: `Decode` and the `Encode*` methods throw `ObjectDisposedException` after `Dispose`, and a second `Dispose` does not reach the factory. `DirectWriteTextLayout`'s members throw `ObjectDisposedException` after `Dispose`. `TextLayoutBuilder.Build` releases the layout when `ApplyRunOverrides` throws. Each change has a test. The decode-path wrapping part of row 33 is already fixed (`DocumentManager.Open.cs:264-271`, tested by `SystemCodecOpenTests`). |
| 32 | Tests for the gaps confirmed on 2026-10-12: oriented buffered `Flush` with a padded stride and with `Bgra16`; EXIF-carrying decode through `WindowsImageCodecs`; TIFF and GIF refused with no system backend; a host-supplied `Text` backend surviving `UseWindowsImaging()`; the text-parity tests compare DirectWrite against an independent expectation (the fake backend or pinned metrics) instead of against DirectWrite itself. The remaining row 32 items (non-buffer `Rasterize`, paragraph text, `Transform`, zero-count `ClusterBoundaries`, the backend reaching `Document.Composite`, clone-stroke, Recovery, Clipboard, `DfpWriter`, `CompositeWandSource`, the Type tool drag path, `Document_Composite_UsesTheRuntimesBackend` driving `engine.Export`) are checked one by one. The lane adds a test for each that is still missing, or records with evidence that it already exists. |
| 98 (part) | `FakeTextBackendTests` cover `wrapAt`, line breaks, `HitTestTextRange`, `Unorm16` and a non-identity transform. |

### 4.3 Lane B — benchmarks

**Owns:** `tests/Darkraise.Imaging.Benchmarks/**`, `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/**`.

1. **Row 36.** `export.estimate` stays as it is: darkfoto pins it as FR-FILE-17's estimate-accuracy row
   (`SpikeRowTests.cs:91`, `DfverifyCommandTests.cs:42`), and an estimate that equals the export is a valid result.
   Its comment says why it reads 0 and drops the stale `ExportService.cs:61-67` reference. A new gated row
   `export.estimate.ms` measures the estimate's latency on the 24 MP PNG export, which moves when export cost moves.
   The register's row 36 acceptance is amended to name the new row.
2. **Row 57.** New gated rows `open.png24` (6000x4000 PNG to first interactive frame, modelled on `open.jpeg24`) and
   `export.png24`. Each target is the value measured on this machine with the same headroom ratio `open.jpeg24` has
   over its own measurement, recorded in the row's comment with the date. `BenchmarkHarnessRowsTests` pins the three
   new rows' gating.
3. darkfoto's `dfverify bench` reads the framework's targets file. The lane checks that darkfoto's test
   `DfverifyCommandTests` still passes against the new rows. If it lists rows exhaustively, the lane adds the new ids
   on a darkfoto branch with the same name (the machine scope allows darkfoto work).

### 4.4 Lane C — tooling and CI

**Owns:** `tools/test.sh`, `.github/workflows/*.yml`.

| Row | Change |
|---|---|
| 80 | `--project ""` (or any empty suite name) exits 2 with "no suite selected". |
| 81 | The cleanup (`kill_spawned_since`, `build_server_shutdown`) moves into one function registered with `trap ... EXIT INT TERM` right after `START` is set; the normal path no longer calls it twice. |
| 82 | The trait name goes through `escape_filter` as the value does; a repeated `--shard` namespace is kept once. |
| 17 | The `portable:` job in `publish.yml` gets `permissions: contents: read`. |
| 101 | The hosted Windows core job in `ci.yml` and `publish.yml` passes `--timeout 3600`. |
| 98 (part) | `publish.yml`'s 115-column comment is rewrapped to match its neighbours. |

Verification: `tools/test.sh --project ""` exits 2; an interrupted run (`timeout -s INT 20 tools/test.sh --project core`)
leaves no test process and no build server (`pwsh -NoProfile -File tools/orphans.ps1`); a run with `--shard X --shard X`
runs that namespace once; `--exclude-trait 'Na me=Value'` builds a valid filter. The workflows parse with js-yaml
(row 21's limit stands: no actionlint here).

### 4.5 Lane D — automation lifecycle and flakes

**Owns:** `src/Darkraise.Win32UI/AutomationApp/Script/**`, `tests/Darkraise.Win32UI.Tests/AutomationApp/**`,
`tests/Darkraise.Win32UI.Tests/Automation/TimerTests.cs`, `tests/Darkraise.Win32UI.Tests/UiThreadWatchdogTests.cs`,
`tests/Darkraise.Tests/Imaging/Formats/FaultChannelIsolationTests.cs`.

| Row | Change |
|---|---|
| 89 | `ScriptBase` gets one teardown path shared by `Dispose` and `ExitScript`. It returns at once when already disposed, and observes a cancelled or faulted inner task without throwing. Called from the script's own body, it does not wait on itself. Otherwise it waits a bounded time (the bound is a named constant) and then logs that the body ignored cancellation. It disposes the logger. Each of the four behaviours in row 89 has a red test first. |
| 90 | `ScriptBaseDisposeTests` create scripts in `using` declarations, so a failed assertion still removes the keyboard hook. |
| 14 | `TimerTests.After_FiresOnlyOnce` waits for the callback through a `TaskCompletionSource` (long timeout), then waits a further 300 ms and asserts exactly one call. |
| 83 | `UiThreadWatchdogTests`' `WaitForStall` gives up after 30 s instead of 5 s (it returns on the first stall, so a passing run is no slower). If another test class also starts or stops the static watchdog, both join one non-parallel collection. |
| 78 | The fault at `FaultChannelIsolationTests.cs:49` is scoped to its engine session (`save.temp-write@{engine.SessionId}=...`), as the sibling fact at line 85 is. |

### 4.6 Lane E — core text and mod tools

**Owns:** `src/Darkraise/Text/Epub/**`, `src/Darkraise/Text/Html/**` (tests only unless a test exposes a bug),
`src/Darkraise/Games/SpaceRanger/**` (same), and their tests under `tests/Darkraise.Tests`.

| Row | Change |
|---|---|
| 67 | `EpubFile`'s `AbsolutePath`, `Href`, `MimeType` and `Content` become `required`, unless a reader path in the assembly sets them after construction. In that case the reader uses an object initialiser, and the change stays inside the assembly. `Href`'s constructor parameter becomes `string`. CHANGELOG Breaking bullet. |
| 65 | `OpfDocument`'s invariant comments (lines 163, 181, 199) name both producers, `OpfReader.Read` and `EpubWriter`. |
| 66 | Tests for the empty-collection fallbacks of `NcxReader.Meta`, `NavReader.Navs` and `OcfReader.RootFiles`. |
| 68 | `HtmlCollectionConcurrencyTests` exercises every collection type that took the `System.Threading.Lock` swap in spec 2, and is checked red by reverting one lock to no lock (mutation, recorded in the task report). |
| 69 | A test pins `ModComparator`'s `NoNormalResources` output under a culture whose number or casing rules differ (`tr-TR`), red against the pre-spec-2 culture-sensitive call. |
| 70 (part) | `ScriptDeriver.cs:194` names `ScriptCompiler.Compilation.DecodeArrayElements`; `ScriptTextExtractor.cs:37` is rewrapped. The `IniParser.cs:125` item is closed: the comment was re-read on 2026-10-12 and is accurate. `ProxyJsonContext.cs:8` and `SettingsOptions.cs:24` are wave 3's. |

## 5. Wave 3 — documentation and comments

**Owns:** `CHANGELOG.md`, `CLAUDE.md`, and the comment-only edits below; it runs after wave 2 merges, so it may touch
any file for a comment.

1. CHANGELOG:
   - Row 58: the JPEG orientation-stamp bullet says the stamp applies under any metadata policy, for stored EXIF or XMP.
   - Row 71: the 2.0.0 Changed bullets move below the Breaking entry, and the Ini/Structured line names `.Core`, `.Models` and `.Builders`.
   - Rows 77 and 98: line 29 (the only remaining mention) names `tools/test.sh --project editor`.
   - Row 99: the sentence at line 13 starts with a capital.
   - One bullet for each public change from wave 2: `DibV5` exception types, BMP `CanEncode`, `EpubFile` required members, the `ScriptBase` teardown, and the new benchmark rows.
2. CLAUDE.md (row 99): the Benchmarks line says `net10.0-windows`.
3. Comments and long lines:
   - Row 15: `TokenGalleryCoverageTests.cs:9-10` names the project's real references.
   - Row 31:
     - `IRasterSink.cs:13` documents what an out-of-range EXIF orientation does.
     - `EngineRuntime.cs:162` is rewrapped.
     - `PluginProbeTests.cs:252` names the current metadata members instead of `ExtractMetadata`/`ExtractBlocks`.
     - `ExportAsViewModelTests.cs:251` (editor tests) names `src/Darkraise.Win32UI/Imaging/Wic/WicEncoder.cs`.
     - `TextEditSession.cs:13,483` say "text backend" where the code no longer assumes DirectWrite.
   - Row 53: `DocumentManager.Open.cs:206-208` and `ExportService.cs:76` are rewrapped.
   - Row 70: `ProxyJsonContext.cs:8` and `SettingsOptions.cs:24` are rewrapped.
   - Row 99: `CompiledDevelopPlan.cs:400,525` and `LevelPixels.cs:95` are rewrapped, and `CorpusAttribute`'s `AttributeUsage` becomes `Class` in both test projects.
   - Row 100: `HangGuard.cs:6` (both) and `RenderDirectorTests.cs:106,112` describe the current parallelism, not `ParallelismCap`.
4. `csharpier format` on every C# file the wave touched (the standalone CLI; with `--ignore-path` and an empty file in a
   lane worktree, row 73).

## 6. Assumptions

- The 43-warning figure for row 91 is from 2026-10-11; wave 1 re-measures before fixing.
- `tools/test.sh --project all` takes about 14 minutes for core in Debug; it runs in the background with a timeout.
- The benchmark targets in lane B are set on this machine (`DEV-WINDOWS`). Gating applies only on the reference
  machine (`targets/imaging-benchmarks.json`); if this machine is not one, the targets are informational until measured
  there.
- No lane touches the modder. Lane B may touch darkfoto (§4.3 item 3).

## 7. Order and lanes

| Wave | Runs | Consumes |
|---|---|---|
| 1 | Strict test analysis (§3), alone | `c6f2d0cb` |
| 2 | A1, A2, B, C, D, E in parallel, each in its own worktree under `.worktrees/` | wave 1's merged commit |
| 3 | Documentation (§5), alone | wave 2's merged commit |

Wave 1 runs first because it edits about 100 test files that wave 2 lanes also open, and because the tests wave 2
writes are then held to the strict build. After each wave, the controller merges the lanes into
`feat/cross-platform-6-sweep`, runs `tools/build.sh solution` and the affected suites, and only then starts the next wave.

## Parallel decomposition

| Part | Owns (exclusively) | Consumes | May run with |
|---|---|---|---|
| Foundation (wave 1) | both test csproj files, the 100 files in the inventory, the sample files with warnings | — | nothing |
| A1 | §4.1 list | wave 1 | A2, B, C, D, E |
| A2 | §4.2 list | wave 1 | A1, B, C, D, E |
| B | §4.3 list (+ a darkfoto branch if needed) | wave 1 | A1, A2, C, D, E |
| C | `tools/test.sh`, `.github/workflows/*.yml` | wave 1 | A1, A2, B, D, E |
| D | §4.5 list | wave 1 | A1, A2, B, C, E |
| E | §4.6 list | wave 1 | A1, A2, B, C, D |
| Docs (wave 3) | `CHANGELOG.md`, `CLAUDE.md`, comment edits in §5 | wave 2 | nothing |

**Registries and shared files.** No lane edits a csproj, `Directory.Build.props`, the solution, `global.json` or
`targets/imaging-benchmarks.json` except its owner: B owns the targets file, wave 1 owns the two test csproj files.
A test that needs a new fixture file adds it inside its own lane's folders.

**Test isolation.** Lanes run their suites in their own worktrees, so build outputs never collide. Lane C's interrupt
test kills only processes it started. The imaging fault channel is environment-scoped per engine session after D's
row 78 fix; until then A1's and A2's runs of `Formats` may see the known race, and a failure there is rerun once before
it is investigated.

## 8. Acceptance

1. Wave 1: `tools/build.sh solution` reports 0 warnings, 0 errors; both test projects build with
   `TreatWarningsAsErrors` and `latest-recommended`.
2. Every row in the "Done" group of §2 has a commit or test named in its register Note; every test added to close a gap
   was seen red against the regression it guards (or against a deliberate mutation, recorded in the task report).
3. Lane C's four verification commands behave as §4.4 says.
4. Lane B: `tools/bench-imaging.sh export.estimate.ms open.png24 export.png24` reports nonzero values; darkfoto's
   `Darkfoto.App.Tests` filtered to `Dfverify|SpikeRow` passes against the branch.
5. On the merged branch: `tools/test.sh --project all` passes (counts recorded, compared with `c6f2d0cb` plus the new
   tests), `tools/build.sh solution` is clean, and `pwsh -NoProfile -File tools/orphans.ps1` shows nothing started
   by the run.
6. The demo's Image page renders the regenerated `solid.png` (`tools/capture.sh --mode dark,light` of that page,
   looked at).

## 9. Register changes

- Rows in the "Done" group: `done` with the commit and evidence; row 36's acceptance amended (§4.3).
- Rows 13 and 79: `done`, closed with the note in §2.
- Row 98: Note records which parts landed; it stays `open` for the NEEDS CI parts and `MaxThreads=16`.
- New rows: row 8's own spec (settings default path and its migration, owner ruling 2026-10-12); row 76's plan after
  this sweep; JPEG and TIFF descriptors report `CanEncode` true when no system backend is registered (found
  2026-10-12, lane A1's check, not changed here).

## 10. Out of scope

- The CI-only rows; the owner's `feat/**` push runs them.
- The modder rows; a modder-repo session.
- Rows awaiting an owner ruling (19, 61, 87, 88, 97).
- Behaviour changes to the JPEG/TIFF `CanEncode` descriptors.

## 11. Amendments while planning (2026-10-12)

Reading the code for the plan corrected these points; where an amendment and an earlier section disagree, the
amendment holds.

1. **§3 item 2, the count.** The test projects' own files hold **178 warnings in 73 files**: 49 in
   `Darkraise.Tests` (19 files) and 129 in `Darkraise.Win32UI.Tests` (54 files: `CA1305` 53, `CA2020` 18,
   `CA1816` 13, `CA1859` 10, `CA1711` 8, `CS8778` 7, then single digits). The earlier 268 counted 90 warnings
   in the sample projects that `Darkraise.Win32UI.Tests` references, raised only because the measuring build
   set `AnalysisLevel` globally; the samples stay at their own level. The inventory note now lists the 178.
2. **§3 items 5 and 6, row 91.** `bash tools/build.sh` (no argument: the whole solution; `tools/build.sh
   solution` is not a valid call) reports 22 distinct warnings. The 7 in the test projects are wave 1's. The
   other 15 are `IL2026`/`IL3050` in four samples that set `PublishAot` but bootstrap through reflection
   (`DarkraiseApplication.Run()`, `DataTemplateBinder.CreateViewWithInstance`). Moving them to `RunAot` with
   registered views is its own change, so it becomes a new register row, and row 91 stays open for it. Wave
   1 is done when the build reports exactly those 15.
3. **§3, `CA1711`.** The rule fires on xUnit `[CollectionDefinition]` marker classes named `*Collection`. They
   are renamed to `*CollectionDefinition`. The collection name strings stay the same, so the classes that use
   them do not change. The two `#pragma warning disable CA1711` blocks go.
4. **§4.1 row 40.** The demo's `solid.png` stores its image data compressed (`78 DA`), while Win32UI's
   `PngEncoder` writes only stored blocks (`78 01`). The encoder did not write the file, so lane A1 skips that
   check and only replaces the file.
5. **§4.1 row 43.** On .NET 10.0.12, `ZLibStream` returns whatever it inflated from a truncated stream without
   throwing, and it ignores a missing Adler-32 trailer. Both were measured on 2026-10-12. `Inflate` keeps its
   output only when the stream's final four bytes are the Adler-32 of that output. Bytes after the end of the
   stream therefore refuse the metadata, which replaces "trailing input is allowed".
6. **§4.1 row 51.** Its third part stays open: `Difference` ignores EXIF, XMP and orientation. WIC's
   `DecodeToSink` returns no metadata to compare against.
7. **§4.2 row 33.** Nothing can observe the `TextLayoutBuilder` release in a test without a COM reference
   count, so it ships as a guard without a test. Row 33's acceptance ("a test or a guard") allows that.
8. **§4.2 row 32, checked item by item on 2026-10-12.**
   - Already covered: the non-buffer `Rasterize` (`TextRenderTests`), paragraph text (`TextRenderTests`) and the Type tool drag (`TypeToolControllerTests`).
   - Added: a translation through DirectWrite, empty-text `ClusterBoundaries`, the runtime's text backend reached by `Document.Composite`, the clipboard, a `.dfp` save, a recovery snapshot, a clone stroke and the magic wand, the oriented sink with a padded stride and with `Bgra16`, TIFF and GIF opens refused without a backend, a host's text backend kept by `UseWindowsImaging()`, and an EXIF-carrying JPEG decode.
   - Dropped: a GIF export refusal cannot be expressed, since GIF has no encode options.
   - Renamed: `RasterizeToBuffer_MatchesTextParametricContent` checks that `TextParametricContent` forwards to its backend unchanged, and it gets a name that says so rather than a replacement.
9. **§4.3.** `DfverifyCommandTests` lists every row by id, so darkfoto must add the new rows. darkfoto builds
   against the framework's main checkout, not a lane worktree, so that change runs in wave 3 after lane B
   merges. The new rows measure a synthetic 6000x4000 gradient PNG: the reference 24 MP canvas is white and
   encodes to almost nothing.
10. **§4.6 row 67.** `Href`'s parameter stays `string?`. Its callers pass OPF and NCX values that a malformed
    book can leave null, and the constructor rejects null itself. Only `EpubFile`'s members become `required`.
    `EpubWriter`'s three initialisers set `Content` and `MimeType` directly.
11. **§4.6 row 70** moves to wave 3. Its files (`Games/SpaceRanger/...`, `Net/...`, `Settings/...`) are
    comment-only edits.
12. **§7, the order.** Wave 1 is seven serial tasks in the framework checkout. Wave 2 is eighteen tasks in six
    sub-waves of three, each sub-wave taking one task from three different lanes. Wave 3 is the darkfoto
    rows, the documentation, then the acceptance run.
