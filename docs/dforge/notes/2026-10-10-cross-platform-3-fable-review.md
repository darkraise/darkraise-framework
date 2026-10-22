# Spec 3 review (Fable, 2026-10-10)

Reviewed `docs/superpowers/specs/2026-10-10-cross-platform-3-xunit-v3-design.md` at `8816c607`, read-only, against
the repository, darkfoto, and the xUnit and Microsoft Testing Platform documentation.

**Verdict:** Sound in direction and mostly accurate, but not plan-ready: §3.1 rests on a false premise (a root
`Directory.Build.props` exists), and §5 sends the runner to ubuntu/macos where `tools/lib.sh`/`test.sh` cannot start as
designed.

## Major

**M1. §3.1 "No `Directory.Build.props` exists above `tests/` today" is false; the new file would shadow the root one.**
Evidence: `Directory.Build.props:1-26` (VersionPrefix 2.0.0, IsPackable=false, ContinuousIntegrationBuild, icon/README
pack items); `.github/workflows/publish.yml:66` reads it. MSBuild stops at the nearest `Directory.Build.props`, so all
eight projects under `tests/` (incl. `Darkraise.Imaging.Testing`/`Editor.Testing`, consumed by darkfoto via
`$(DarkraisePath)/tests/...` in `darkfoto/tests/Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj:8`, and
`Benchmarks`) silently lose the root properties.
Fix: rewrite §3.1 to say the root file exists and that `tests/Directory.Build.props` begins with
`<Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))" />`;
add a §6 check that a tests/ assembly still carries version 2.0.0.

**M2. §5 runs `tools/test.sh` on ubuntu/macos, but §4 designs portability only for `dotnet <dll>`; the script and its
library are Windows-only.**
Evidence: `tools/test.sh:13` `set -uo pipefail` then sources `tools/lib.sh`, whose line 12 expands `$LOCALAPPDATA`
(unset off Windows: "unbound variable", shell exits); `lib.sh:17-28` use `pwsh` + `Get-CimInstance` (Windows CIM);
`test.sh:46` and `test-imaging.sh:67` use GNU `timeout`; sharded mode's `mapfile` (`test-imaging.sh:52`) needs
bash >= 4. macos-15 runner image: "Bash 3.2.57(1)-release", no coreutils/`gtimeout`
(https://github.com/actions/runner-images/blob/main/images/macos/macos-15-Readme.md). §6 has no off-Windows item
except item 10 (`verify`).
Fix: add a §4 "Portability" bullet (`${LOCALAPPDATA:-}`, cleanup and `winpath` no-ops off Windows, MTP's `--timeout`
instead of coreutils `timeout`, no bash-4 builtins) and a §6 item for ubuntu-latest and macos-latest.

## Minor

**m1. §2 "No IAsyncLifetime, fixtures" is wrong, and the imaging suites' xunit.v3 1.0.0 extensibility surface is not
inventoried.** `tests/Darkraise.Imaging.Tests/Formats/EngineFixtureTests.cs:6` `IClassFixture<EngineFixture>`;
`Assert.SkipUnless/SkipWhen` at `Formats/AtomicFileTests.cs:92,113`, `Formats/IoErrorsTests.cs:80`,
`Diagnostics/TempHygieneTests.cs:394`, `Formats/ExportGoldenTests.cs:109`; `TestContext.Current.AddWarning` at
`Verification/ToleranceGateTests.cs:27`; two `ITraitAttribute` implementations under `using Xunit.v3;`
(`PortableAttribute.cs:1,9-11`, `Text/SystemFontDependentAttribute.cs:1,26-28`). 4.0.0 notes: "there are many
breaking changes (mostly limited to extensibility APIs)". The 4.x `ITraitAttribute` source could not be fetched.
Fix: list these in §2; the imaging task's first check is that the two trait attributes and `EngineFixture` compile
unchanged, else they are ported.

**m2. §2 ModuleInitializer inventory is incomplete and omits the timing change.** Win32UI three (`HwndGuardTests.cs:13`,
`MotionSettingsScope.cs:15`, `TestInputState.cs:22`) plus `Imaging.Tests/TestRecoveryRootInitializer.cs:16`,
`Imaging.Editor.Tests/ThemeInitializer.cs:8`, `Imaging.Editor.Tests/TestRecoveryRootInitializer.cs:18`. Under MTP the
test assembly is the entry assembly, so Win32UI's initialisers now run before xUnit's generated `Main`. Spec 4 §6
builds on this inventory. Fix: list all six; note the timing change.

**m3. §4 cleanup text and the `orphans.ps1` change do not match `dotnet <dll>`.** `lib.sh:22-28` and `orphans.ps1:5`
match the image name; with `dotnet <dll>` the image is `dotnet`. `test-imaging.sh` runs the apphost `.exe` today.
Fix: run the apphost on Windows, or match the command line and drop the orphans sentence.

**m4. The one trait exclusion CI depends on for imaging has no acceptance.** `ci.yml:46`, `publish.yml:93` exclude
`Category=SystemFontDependent`; §6 item 3 covers only Win32UI `Timing`. Fix: baseline the `SystemFontDependent`
count; add "imaging total minus that count" to §6.

**m5. The shard OR-group is fragile where simple filters are not.** 84 files in `Darkraise.Imaging.Tests.Formats`;
Win32UI's root namespace holds ~580 classes, which spec 4 §6 would shard after the move: two terms per class exceeds
the 32,767-character Windows command line. `~Ns.Class.` also matches a child namespace named like a class, and the
listed-versus-ran check only catches "fewer". `--filter-namespace` + `--filter-not-trait` (today's
`test-imaging.sh:65`) is legal; only `--filter` refuses company. Fix: simple filters when no positional text is
given; with text, OR only the classes the listing matched, or pass the expression in an MTP response file; add a
per-shard count check.

**m6. §3.3's "no wider than `NotifyStopped`" is not the same window.** `MessageLoop.cs:404-408` sets `_stopped`;
`CheckAccess()` stays true for the initialising thread. `ResetForTest` zeroes `_uiThreadId`, flipping `IsInitialized`
and `CheckAccess` for all threads while the `MessageLoop` collection (`MessageLoopTests.cs:6`,
`ApplicationExceptionHandlingTests.cs:7`, no `CollectionDefinition`) runs in parallel with the `ThemeManager`
collection. `Controls/AsyncContent.cs:162` reads `IsInitialized`. Fix: state the real argument (only
`MessageLoopTests` calls `Initialize()`; the sole src caller `DarkraiseApplication.cs:84` is not reached by tests, so
parallel tests already observe `CheckAccess()==false`) and restore with `Initialize()` in `finally`.

**m7. §2.1 did not trial Win32UI, imaging or the editor on 4.0.2.** 4.0.2 notes: "fixed issues related to the new
parallelization system that was sometimes causing tests marked as non-parallel to run as [parallel]"
(https://xunit.net/releases/v3/4.0.2). Fix: say so; make 4.0.2 the floor with that bug as the reason; the plan measures
each suite on 4.0.2 first and verifies collection-level parallelism is still the default.

**m8. Docs outside §5's list break under the MTP runner.** `README.md:133-134` and
`docs/win32ui/extending-controls.md:374` use `dotnet test tests/...csproj`; MTP mode needs `dotnet test --project`.
Fix: add both to §5; extend §6 item 7 to `README.md` and `docs/` (excluding `docs/superpowers`).

**m9. Landing `global.json` first breaks `dotnet test` on the two VSTest suites.** "When MTP is opted in via
`global.json`, `dotnet test` expects all test projects to use MTP. It is an error if any of the test projects use
VSTest." (https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-test-mtp). Fix: land `global.json` with the last
suite's migration or with §5.

**m10. 4c-facing gaps.** Mode is fixed per suite; no include-trait (`--filter-trait "Category=Portable"`), no
`--minimum-expected-tests` passthrough, yet spec 4 §6 keeps corpus sharding and the Windows-only corpus trait inside
`Darkraise.Tests`. Fix: add them, or state in §8 that 4c adds them.

## Nit

- **n1.** "`Xunit.Sdk.XunitException` in 4 files" counts the qualified form only; also `UpstreamPlayer.cs:5,50` and
  `Imaging.Tests/Documents/RevisionReadConcurrencyTests.cs:9,266` via `using Xunit.Sdk;`. Fix the count.
- **n2.** Positional text enters the VSTest expression verbatim; `( ) & | = ! ~` need `\` escaping or MTP exits 5.
- **n3.** Keeping `Microsoft.Testing.Extensions.TrxReport` is right (`xunit.v3.core.mtp-v2` 4.0.2 depends only on
  `TrxReport.Abstractions`), but xUnit 4 also ships `--report-xunit-trx`; name the choice.
- **n4.** Raw equivalent: `dotnet test --project <csproj> -- --filter "..."`.
- **n5.** `--minimum-expected-tests` violations exit 9, not 8; `--ignore-exit-code 8` is the platform's mechanism.
- **n6.** "8 `DisableParallelization` collections" holds for core and Win32UI; imaging has two more
  (`Runtime/ConfigureTests.cs:7`, `Benchmarks/BenchmarkRowsCollection.cs:8`).
- **n7.** 4.0.2 is one day old; 4.0.1 reintroduces the non-parallel bug, so the only rollback is the current stack.
  Say the branch is all-or-nothing.

## Verified correct

- Package and property facts for all four csproj files; six `using Xunit.Abstractions;` files; `ParallelismCap.cs:41`;
  `Category=Timing` at 5 Win32UI sites; no generic test classes, custom orderers or `xunit.runner.json`.
- Descriptions of `tools/test.sh`, `tools/test-imaging.sh`, `tools/lib.sh`, `tools/orphans.ps1`, the three workflows,
  CLAUDE.md and the three skills.
- The `Main` in `Win32UI.Tests/CodeHighlighting/TokenizerSamples.cs:40` is inside a raw string, so `OutputType Exe`
  has no entry-point conflict.
- `Darkraise.Imaging.Testing`/`Editor.Testing` reference no xUnit or MTP package (darkfoto has its own `global.json`
  with the MTP runner).
- The xUnit 4.0 and MTP 2 facts in §2.2, `dotnet test --project`, exit 8, and the platform and TrxReport options the
  spec names.
