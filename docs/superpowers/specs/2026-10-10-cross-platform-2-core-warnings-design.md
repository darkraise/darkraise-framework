# Cross-platform spec 2 — core builds strict

**Written 2026-10-10**, from a read of darkraise-framework at `9f366b0e` (`master`). Designed in conversation with the
owner, who ruled on every open question below; a lean spec by the owner's choice (deadline), so the plan carries the
per-site detail.

**Why.** Spec 4 (`2026-10-09-cross-platform-4-portable-imaging-design.md`, ruling 3) merges the Imaging engine into
core in plan 4c. The engine builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`; core does
not, so the merge would lose the engine's strict build. This spec makes core strict first.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`, row 24.

## 1. Owner rulings (2026-10-10)

1. **Fix every warning and keep the public API.** No public rename or reshape. Rules whose only fix is one are
   turned off for core (§3.2) or suppressed per site with a justification (§3.3).
2. **Correct latent bugs** where a fix changes behaviour: machine-facing text becomes culture-invariant, and
   cancellation tokens are forwarded where the work is still cancellable (§4.2, §4.3).
3. **Honest nullable annotations**: a value that can be absent becomes `T?`, even on public members (§4.5).
4. **Lean spec, parallel plan**: four lanes over disjoint folders run at once, then one serial finishing task (§5).

## 2. What is there

Measured 2026-10-09 and again 2026-10-10 (SDK 10.0.401, no `global.json`): building `src/Darkraise` with
`AnalysisLevel=latest-recommended` raises **680 distinct warnings in 126 files, 41 rules**. About 320 are nullable
(`CS86xx`, 274 of them in `Text/Epub`), about 470 are code-analysis rules, and a few are documentation-comment
errors (`CS1573`, `CS1574`, `CS0419`). `Darkraise.csproj` today sets `GenerateDocumentationFile`, `NoWarn CS1591`
and `WarningsAsErrors CA1416`; no other project referencing core is strict except `Darkraise.Imaging.Editor`.
`Darkraise.Imaging` references no Darkraise project. darkfoto uses only core's `Mvvm`, `DependencyInjection` and
`Dialogs` namespaces; the modder uses `Games.SpaceRanger` (215 files) and `Settings` (8 files).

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
| `dotnet_code_quality.CA1822.api_surface = private, internal` | making a public member static breaks callers |

Plan 4c moves the engine under `src/Darkraise/Imaging/`, so these opt-outs then cover engine code too, which passes
them today. Accepted by the owner.

### 3.3 Per-site suppressions

`[SuppressMessage("<category>", "<id>", Justification = "...")]` on the member or type:

- `CA5350`, `CA5351` on `TextEncryptor.DecryptLegacy`: it must read data already written with TripleDES and an MD5
  key hash.
- `CA1001` on `RateLimiter`, `ApplicationSettings` and `SettingsStore`: each owns a `SemaphoreSlim(1, 1)` that never
  touches `AvailableWaitHandle`, so it owns no unmanaged handle.
- `CA1068` on the public `PkgBuilder.BuildDirectoryAsync`: reordering its parameters breaks callers.

No other suppression is added. `#pragma warning disable` is not used for new suppressions.

## 4. How each group is fixed

### 4.1 Mechanical, no behaviour change

`CA1510`, `CA1513` (throw helpers), `CA1859` (concrete types on non-public members), `CA1805` (redundant default
initialisers), `CA1826` (indexer instead of `First()`/`Last()`), `CA1822` (non-public members static), `CA1816`
(`GC.SuppressFinalize` in `Dispose`), `CA2249`, `CA1865`, `CA1846`, `CA1514`, `CA2250`, `CA2208` (the paramName in
`SpanWriter`), `CS0414` and `CS0219` (remove the unused field and local), `CS1573`, `CS1574`, `CS0419` (repair the doc
comments). `CA1068` on the internal `JobExecutor.InvokeTyped` is fixed by moving its token last.

### 4.2 Culture (`CA1305`, `CA1304`, `CA1310`, `CA1311`; 60 sites)

- Text a machine reads (files such as ModuleInfo and INI, SMTP commands, Telegram and URL parameters, comparisons,
  sort orders and keys) uses `CultureInfo.InvariantCulture` or `StringComparison.Ordinal`.
- Text a person reads (exception and log messages) uses `CultureInfo.CurrentCulture`.
- The plan classifies every site. Tests run the machine-facing writers under `de-DE`, and the casing sites under
  `tr-TR`, and assert the invariant output.

### 4.3 Cancellation (`CA2016`; 19 sites)

The token is forwarded where the caller is still doing cancellable work. A write that records an outcome after the
token fired passes `CancellationToken.None` explicitly: the server-shutdown re-enqueue in `JobExecutor`
(`UpdateJobAsync`, `AddHistoryEntryAsync` inside `catch (OperationCanceledException) when
(cancellationToken.IsCancellationRequested)`) and every history or state write the plan finds on the same kind of
path in `JobWorker` and `ScheduledJobPoller`. Forwarding there would abort the write and strand the job in
`Processing`. A test pins the shutdown re-enqueue with an already-cancelled token. The plan classifies every site.

### 4.4 Two small breaks

- `OpfReader.GetAndValidateVersion` throws `EpubParseException`, the EPUB reader's existing type, instead of
  `System.Exception` for an unsupported version (`CA2201`). Code catching `Exception` still catches it.
- `TextEncryptor.DeriveKey` uses `Rfc2898DeriveBytes.Pbkdf2(...)` (`SYSLIB0060`), which yields the same bytes. A test
  decrypts a ciphertext produced before the change.

### 4.5 Nullable (about 320 warnings)

- A property, field or return that can be absent (optional OPF/NCX/NAV metadata, an INI or structured-text lookup
  that can miss) becomes `T?`, and the code reading it handles null.
- A collection that is always filled gets an empty initializer (`= []`); a value always set in the constructor is
  set there.
- `!` and `= null!` only where an invariant really holds, with a one-line comment naming it.
- No runtime null check is added; existing checks keep their exception type (§4.1 only rewrites their form).
- `required` is not used: it breaks object initialisers that omit the member, and System.Text.Json enforces it.

### 4.6 HTML collection locks (`CA1001`)

`HtmlNodeCollection`, `HtmlAttributeCollection` and `HtmlChildNodeList` each own a `ReaderWriterLockSlim`, one per DOM
node. Each becomes a `System.Threading.Lock` (`lock (_lock) { ... }` around what the read and write sections guard
today), which is not disposable. Concurrent readers of one collection now serialize; `Lock` is re-entrant where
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
   | B | `Text/Html` | 142 |
   | C | `Games/**`, `Text/Ini`, `Text/Structured` | 111 |
   | D | everything else under `src/Darkraise` | 98 |

   A lane is done when `tools/core-warnings.sh <its folders>` reports zero and `Darkraise.Tests` passes. A lane does
   not edit `CHANGELOG.md`, `Darkraise.csproj` or `.editorconfig`; it lists its CHANGELOG lines in its report.
3. **Final task (serial),** after the four lane branches merge into the spec branch: the §3.1 switch, the CHANGELOG
   entries, and the acceptance run (§6).

## 6. Acceptance

1. `src/Darkraise` builds with zero warnings and zero errors under §3.1 (`tools/core-warnings.sh` reports zero, and a
   plain `dotnet build` of the project succeeds).
2. The whole solution builds with zero errors (`tools/build.sh`), `Darkraise.Imaging.Editor` included.
3. `Darkraise.Tests` and `Darkraise.Win32UI.Tests` pass on Windows; `Darkraise.Tests` on Ubuntu and macOS on the
   owner's `feat/**` push (register row 4).
4. The tests named in §4.2, §4.3 and §4.4 exist and pass.
5. The only suppressions added are those in §3.2 and §3.3 (`rg` for `SuppressMessage` and `#pragma warning disable`
   under `src/Darkraise` finds the 11 existing ones plus §3.3's).

## 7. Consumers and changelog

- **darkfoto** uses no namespace this spec changes; the whole-solution build and `Darkraise.Imaging.Editor`'s strict
  build cover the framework side.
- **The modder** sees ModuleInfo files written culture-invariant and the `Settings` annotations. Rebuilding it
  against the merged framework is a modder-repo session (new register row).
- `CHANGELOG.md`'s `[Unreleased]` gains one entry per behaviour change (§4.2's machine-facing output, §4.3's
  forwarded tokens, §4.4's two breaks, §4.6's lock) and one per area whose public nullable annotations changed.

## 8. Out of scope

Test projects' warnings; `Darkraise.Win32UI` (row 27); spec 3 (row 25); any public rename (ruling 1).
