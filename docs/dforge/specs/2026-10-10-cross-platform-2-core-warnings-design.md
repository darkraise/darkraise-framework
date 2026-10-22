# Cross-platform spec 2 — core builds strict

**Written 2026-10-10**, from a read of darkraise-framework at `9f366b0e` (`master`). Designed in conversation with the
owner, who ruled on every open question below; a lean spec by the owner's choice (deadline), so the plan carries the
per-site detail.

**Why.** Spec 4 (`2026-10-09-cross-platform-4-portable-imaging-design.md`, ruling 3) merges the Imaging engine into
core in plan 4c. The engine builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`; core does
not, so the merge would lose the engine's strict build. This spec makes core strict first.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`, row 24.

**Reviewed the same day** by Fable against the code and the build output
(`docs/superpowers/notes/2026-10-10-cross-platform-2-fable-review.md`): two majors, six minors, four nits, all
folded in (§9).

## 1. Owner rulings (2026-10-10)

1. **Fix every warning and keep the public API.** No public rename or reshape. Rules whose only fix is one are
   turned off for core (§3.2) or suppressed per site with a justification (§3.3).
2. **Correct latent bugs** where a fix changes behaviour: machine-facing text becomes culture-invariant, and
   cancellation tokens are forwarded where the work is still cancellable (§4.2, §4.3).
3. **Honest nullable annotations**: a value that can be absent becomes `T?`, even on public members (§4.5).
4. **Lean spec, parallel plan**: four lanes over disjoint folders run at once, then one serial finishing task (§5).

## 2. What is there

Measured 2026-10-09 and again 2026-10-10 (SDK 10.0.401, no `global.json`): building `src/Darkraise` with
`AnalysisLevel=latest-recommended` raises **680 distinct warnings in 126 files, 41 rules**: 318 nullable
(`CS86xx`, 274 of them in `Text/Epub`), 328 code-analysis (`CA*`), 31 documentation-comment (24 `CS1573`, 6 `CS1574`,
1 `CS0419`), and one each of `CS0414`, `CS0219` and `SYSLIB0060`. `Darkraise.csproj` today sets `GenerateDocumentationFile`, `NoWarn CS1591`
and `WarningsAsErrors CA1416`; the strict projects that reach core are `Darkraise.Imaging.Editor` (it uses only `Darkraise.Mvvm`) and, transitively,
`Darkraise.Imaging.Editor.Testing` and `.Editor.Tests` (no core namespace).
`Darkraise.Imaging` references no Darkraise project. darkfoto uses only core's `Mvvm`, `DependencyInjection` and
`Dialogs` namespaces; the modder uses `Games.SpaceRanger` (215 files) and `Settings` (8 files), and its
`DarkraiseModder.csproj` is not strict. The 11 suppressions core holds today are all
`[UnconditionalSuppressMessage]` trimming attributes (`Text/Ini/IniFileSerializer.cs`, `Settings/ApplicationSettings.cs`
x8, `Settings/SettingsStore.cs` x2); there is no `[SuppressMessage]` and no `#pragma warning disable`.

## 3. The switch and the exemptions

### 3.1 The switch

`src/Darkraise/Darkraise.csproj` gains `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` and
`<AnalysisLevel>latest-recommended</AnalysisLevel>`, the pair `Darkraise.Imaging.csproj` uses. The existing
`GenerateDocumentationFile`, `NoWarn CS1591` and `WarningsAsErrors CA1416` stay. Only this project changes:
test projects, `Darkraise.Win32UI` (register row 27) and the other `src` projects are out of scope.

`latest-recommended` follows the installed SDK; a future SDK that adds rules turns the build red until they are
fixed. Accepted, as for the engine.

### 3.2 Rule-wide opt-outs

A new `src/Darkraise/.editorconfig` (`[*.cs]`), each line with a one-line comment giving the reason:

| Setting | Reason |
|---|---|
| `dotnet_diagnostic.CA1707.severity = none` | underscores in public constants (`Constants.DEFAULT_*`); renaming breaks callers |
| `dotnet_diagnostic.CA1711.severity = none` | type suffixes (`Zl01Stream`, `HtmlAttribute`); renaming breaks callers |
| `dotnet_diagnostic.CA1716.severity = none` | Visual Basic keyword clashes (`Get`, `Set`, `Property`, `Mod`, `Next`); core does not target VB |
| `dotnet_diagnostic.CA1720.severity = none` | type names in identifiers (`ScrVarType.Integer`, `Object`); they mirror file formats and APIs |
| `dotnet_diagnostic.CA1000.severity = none` | static members on generic types (`AppConfig<T>`, `EpubPackageMetadataPatch<T>`); moving them breaks callers |
| `dotnet_code_quality.CA1822.api_surface = private, internal` | making a public or protected member static breaks callers; this drops `HtmlNodeCollection.SelectNodes`, `IniFileSerializer.Serialize<T>` and `DarkraiseScreen.Dialog` |

Plan 4c moves the engine under `src/Darkraise/Imaging/`, so these opt-outs then cover engine code too, which passes
them today. Accepted by the owner.

### 3.3 Per-site suppressions

`[SuppressMessage("<category>", "<id>", Justification = "...")]` on the member or type:

- `CA5350`, `CA5351` on `TextEncryptor.DecryptLegacy`: it must read data already written with TripleDES and an MD5
  key hash.
- `CA1001` on `RateLimiter`, `ApplicationSettings` and `SettingsStore`: each owns a `SemaphoreSlim(1, 1)` that never
  touches `AvailableWaitHandle`, so it owns no unmanaged handle.
No other suppression is added: core ends with 16 (the 11 trimming attributes plus these 5). `#pragma warning disable` is not used for new suppressions.

## 4. How each group is fixed

### 4.1 Mechanical, no behaviour change

`CA1510`, `CA1513` (throw helpers), `CA1859` (concrete types on non-public members), `CA1805` (redundant default
initialisers), `CA1826` (indexer instead of `First()`/`Last()`), `CA1822` (non-public members static), `CA1816`
(`GC.SuppressFinalize` in `Dispose`), `CA2249`, `CA1865`, `CA1846`, `CA1514`, `CA2250`, `CA2208` (the paramName in
`SpanWriter`), `CS0414` and `CS0219` (remove the unused field and local), `CS1573`, `CS1574`, `CS0419` (repair the doc
comments). `CA1068` on the private `JobExecutor.InvokeTyped` and the private `PkgBuilder.BuildDirectoryAsync` is fixed
by moving the token last. Every `CA1822` site left after §3.2 is `private`, so no call site outside its file changes.

### 4.2 Culture (`CA1305`, `CA1304`, `CA1310`, `CA1311`; 60 sites)

- Text a machine reads (files such as ModuleInfo and INI, SMTP commands and headers, Telegram and URL parameters,
  comparisons, sort orders, keys, and every timestamp, including log timestamps such as
  `SimpleTextFormatter.cs:46` and the SMTP `Date:` header at `DefaultSmtpClient.cs:434`) uses
  `CultureInfo.InvariantCulture` or `StringComparison.Ordinal`.
- Text a person reads (exception and log message text, not its timestamp) uses `CultureInfo.CurrentCulture`.
- The plan classifies every site. Tests run two machine-facing writers (`SimpleTextFormatter`'s timestamp and
  `ModuleInfo.ToString`) under `de-DE` and assert the invariant output. There is no `tr-TR` test: no casing site's
  output can differ under it (no entity `Misc/Html.cs` lower-cases contains `I`, and `StringExtensions.Capitalize`
  stays on the current culture). Amended 2026-10-10 while planning.

### 4.3 Cancellation (`CA2016`; 19 sites)

A write that must happen even after the token fired passes `CancellationToken.None` explicitly; every other site
forwards the token.

| Site | Token |
|---|---|
| `JobExecutor.cs:151`, `:153`: `UpdateJobAsync`, `AddHistoryEntryAsync` inside the shutdown `catch (OperationCanceledException)` that re-enqueues the job | `None` |
| `JobWorker.cs:79`: `AddHistoryEntryAsync(Processing)` after `FetchNextJobAsync` has claimed the job and before `ExecuteAsync` | `None`: a cancelled write would skip `ExecuteAsync`, whose shutdown path re-enqueues the job, and strand it in `Processing` until the abandoned-job sweep |
| `JobWorker.cs:76` (`FetchNextJobAsync`), `ScheduledJobPoller.cs:60, :64, :80, :89, :92`, `RecurringJobScheduler.cs:64`, `MaintenanceTask.cs:58`, `ProxyService.cs:124`, `NotionTrackingDataProvider.cs` (7 sites) | forward |

Tests pin the two `None` paths with an already-cancelled token: the shutdown re-enqueue, and a job claimed by
`JobWorker` as the token fires reaching `Enqueued`, not staying `Processing`.

### 4.4 Two small breaks

- `OpfReader.GetAndValidateVersion` throws `EpubParseException`, the EPUB reader's existing type
  (`EpubException.cs:14`), instead of `System.Exception` for an unsupported version (`CA2201`). Code catching
  `Exception` still catches it; the message gains that type's "EPUB parsing error: " prefix.
- `TextEncryptor.DeriveKey` uses `Rfc2898DeriveBytes.Pbkdf2(...)` (`SYSLIB0060`), which yields the same bytes. A test
  decrypts a ciphertext produced before the change.

### 4.5 Nullable (about 320 warnings)

- A property, field or return that can be absent (optional OPF/NCX/NAV metadata, an INI or structured-text lookup
  that can miss) becomes `T?`, and the code reading it handles null with `?.`, `??` or an `is null` branch.
- A collection that is always filled gets an empty initializer (`= []`); a value always set in the constructor is
  set there. A collection a reader fills through `?.` keeps its non-nullable type and the reader appends `?? []`:
  an EPUB package or container missing `<metadata>`, `<manifest>`, `<spine>` or `<rootfiles>` (and an NCX without a
  head) now yields empty collections instead of null, a behaviour change pinned by a test. Amended 2026-10-10 while
  reviewing the plan.
- `!` and `= null!` only where an invariant really holds, with a one-line comment naming it.
- No argument validation or `throw` is added; existing checks keep their exception type (§4.1 only rewrites their
  form).
- `required` is not used: it breaks object initialisers that omit the member, and System.Text.Json enforces it.

### 4.6 HTML collection locks (`CA1001`)

`HtmlNodeCollection` (a result collection), `HtmlAttributeCollection` and `HtmlChildNodeList` each own a
`ReaderWriterLockSlim`, so every element carries two (its child list and its attributes). Each becomes a `System.Threading.Lock` (`lock (_lock) { ... }` around what the read and write sections guard
today), which is not disposable. The review confirmed the swap is safe as written: no upgradeable lock, no recursion,
every enumerator snapshots under the lock, and nothing awaits or yields while holding it. Concurrent readers of one collection now serialize; `Lock` is re-entrant where
`ReaderWriterLockSlim`'s default policy throws on recursion, so nothing that works today breaks.

## 5. Order and lanes

1. **Task 1 (serial):** `src/Darkraise/.editorconfig` (§3.2) and `tools/core-warnings.sh`, which builds core with
   `--no-incremental -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false`, deduplicates the warnings,
   keeps those under an optional path prefix, prints a count per rule and exits 1 when any remain. `tools/build.sh`
   cannot serve: it builds incrementally (an unchanged project reports no warnings) and passes no properties.
2. **Lanes A to D (parallel),** each in its own git worktree off the Task 1 commit, created by the controller (the
   Agent tool's worktree option starts from the remote default branch, far behind local `master`). Each lane owns
   its folders and touches no other file under `src`; it may add test files under `tests/Darkraise.Tests/`. Counts
   are after §3.2:

   | Lane | Folders | Warnings |
   |---|---|---|
   | A | `Text/Epub` | 290 |
   | B | `Text/Html` | 141 |
   | C | `Games/**`, `Text/Ini`, `Text/Structured` | 110 |
   | D | everything else under `src/Darkraise`, including the `Text` root (`TextEncryptor.cs`, `TextServiceFactory.cs`) and `Text/Utils/**` | 97 |

   The one cross-lane edge: `Git/GitConfigFile.cs` (lane D) reads `IniPropertyCollection[string]` and
   `InlineComment`, which lane C annotates `T?` (`IniSectionCollection[...]` already returns `IniSection?`). It already treats them
   as nullable, so no new warning is expected; the final task checks.

   A lane is done when `tools/core-warnings.sh <its folders>` reports zero and `Darkraise.Tests` passes. A lane does
   not edit `CHANGELOG.md`, `Darkraise.csproj` or `.editorconfig`; it lists its CHANGELOG lines in its report.
3. **Final task (serial),** after the four lane branches merge into the spec branch: re-run `tools/core-warnings.sh`
   on the merged tree and fix any merge fallout (expected only in `Git/GitConfigFile.cs`), then the §3.1 switch, the
   CHANGELOG entries, and the acceptance run (§6).

## 6. Acceptance

1. `src/Darkraise` builds with zero warnings and zero errors under §3.1 (`tools/core-warnings.sh` reports zero, and a
   plain `dotnet build` of the project succeeds).
2. The whole solution builds with zero errors (`tools/build.sh`), `Darkraise.Imaging.Editor` included.
3. `Darkraise.Tests` and `Darkraise.Win32UI.Tests` pass on Windows; `Darkraise.Tests` on Ubuntu and macOS on the
   owner's `feat/**` push (register row 4).
4. The tests named in §4.2, §4.3 and §4.4 exist and pass.
5. The only suppressions added are those in §3.2 and §3.3: under `src/Darkraise`, `[SuppressMessage(` occurs 5 times,
   `UnconditionalSuppressMessage` still 11 times, and `#pragma warning disable` not at all.

## 7. Consumers and changelog

- **darkfoto** uses no namespace this spec changes; the whole-solution build and `Darkraise.Imaging.Editor`'s strict
  build cover the framework side.
- **The modder** sees ModuleInfo files written culture-invariant, and the `Games.SpaceRanger` and `Settings`
  annotation changes surface there as warnings, not errors (its project is not strict). Rebuilding it against the
  merged framework is a modder-repo session (register row 63).
- `CHANGELOG.md`'s `[Unreleased]` gains one entry per behaviour change (§4.2's machine-facing output, §4.3's
  forwarded tokens, §4.4's two breaks, §4.5's EPUB empty collections, §4.6's lock) and one per area whose public nullable annotations changed. The `OpfReader` line mentions the message prefix.

## 8. Out of scope

Test projects' warnings; `Darkraise.Win32UI` (row 27); spec 3 (row 25); any public rename (ruling 1).

## 9. Review record

Fable reviewed the first draft on 2026-10-10 (`docs/superpowers/notes/2026-10-10-cross-platform-2-fable-review.md`).
Every finding was folded in:

- **M1** `PkgBuilder.BuildDirectoryAsync` is private: moved from §3.3 to §4.1 (and `InvokeTyped` is private, not
  internal). **M2** `JobWorker.cs:79` strands a claimed job if forwarded: §4.3 now lists every site with its token.
- **m3** §2's rule-family counts corrected. **m4** lane counts subtract the three public/protected `CA1822` sites.
  **m5** the Git-to-INI edge is named in §5 and checked by the final task. **m6** timestamps are machine-facing.
  **m7** the existing suppressions are trimming attributes; §6.5 gives exact counts. **m8** consumer strictness
  restated in §2 and §7.
- **Nits:** two locks per element (n9), the `EpubParseException` prefix (n10), lane D owns the `Text` root (n11),
  "no argument validation" reworded (n12).

The plan's self-review on 2026-10-10 found the EPUB readers return null collections for a missing parent element
today (an earlier probe misread), so §4.5 and §7 now record the `?? []` change; it also corrected §5's INI edge.
