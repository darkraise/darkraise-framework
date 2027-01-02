# Move the framework to .NET 11

**Asked:** 1. "I think we can upgrade to .net 11 here" (owner, 2026-12-25): the whole repository — target frameworks, SDK pin, packages, tools, CI, tests, documents
**Panel:** none; three research agents (breaking changes, packages, places), their findings checked by the build
**Approved:** 2026-12-25
**Branch:** feat/net11
**Closed:** -

## What reading the code found

- 56 projects: 34 on `net10.0`, 19 on `net10.0-windows`, 3 Roslyn components on `netstandard2.0`. `global.json` pins no SDK, so each machine builds with its newest one. CI names the SDK line in eight places.
- .NET 11 is a Standard Term Support release (2026-11-10 to 2028-11-14); .NET 10's support ends on the same day. Runtime 11.0.0 has CVE-2026-128145 and others, fixed in 11.0.1 (SDK 11.0.101).
- `MySql.EntityFrameworkCore` has no stable release for EF Core 11 (newest: 11.0.0-preview). Its 10.0.12 restores beside EF Core 11 without a warning and then fails at run time. Npgsql's EF Core 11 provider refuses EF Core 10.
- The repository contains no `net10.0` consumer. doment pins an older commit; the modder is on another machine.

## Design decisions

- D1 Target frameworks: `net11.0` and `net11.0-windows` everywhere, no multi-targeting. Why: two targets double every build, and the consumers build from source and can move. The Roslyn generators and code fixes stay on `netstandard2.0`, which the compiler requires.
- D2 SDK: `global.json` pins `11.0.101` with `rollForward: latestFeature` (newer patches and feature bands of 11.0). Never 11.0.100: a self-contained or NativeAOT output would carry the vulnerable runtime. Every CI job installs the SDK from `global.json` (`global-json-file`; setup-dotnet v4 reads `latestFeature` as "newest 11.0"), so the version stands in one place.
- D3 EF Core stays on version 10 (10.0.16, Npgsql 10.0.4, MySQL 10.0.12) and runs on .NET 11. Why: a stable package may not depend on a preview, and the providers share one base project. `tools/data/efcore-inventory` and `tools/benchmarks/efcore` keep EF Core 10.0.15, the recorded porting reference; only their target framework moves.
- D4 Packages that version with .NET move: `JwtBearer`, `Microsoft.Extensions.Logging`, `Serilog.Extensions.Logging` (with Serilog 4.4.2, which it requires), `TimeProvider.Testing`, and the compiler the tests bind with (Roslyn 5.12.0, as in SDK 11.0.101). `Microsoft.Bcl.Cryptography` 11.0.1 is a direct reference of `Darkraise.Api`, because JwtBearer brings a version with a high advisory (GHSA-jhxf-6qff-p2jg). The `Pkcs` override goes (EF Core SqlServer 10.0.16 asks for the patched version itself), and so do the two `DependencyInjection.Abstractions` references, now part of the shared framework.
- D5 Packages that .NET 11 does not need moved stay: xUnit 4.0.2, Microsoft.Testing.Platform 2.5.1, OpenTelemetry, Swashbuckle 7.2.0, SharpFuzz 2.3.0, the WPF sample's. SharpFuzz's command-line tool has no .NET 11 build, so CI installs it with `--allow-roll-forward`.
- D6 A result that moves with the runtime is explained before its test changes. No byte-exact value is re-recorded in advance.
- D7 The tools keep the MSBuild server off (`DOTNET_CLI_USE_MSBUILD_SERVER=false` in `tools/lib.sh`; `-nodeReuse:false` in the Python tools and in the raw commands of `CLAUDE.md`): SDK 11 starts one by default (measured), and a later build would run inside it, outside its own memory cap.
- Out of scope: new .NET 11 features in the code, refactoring, other repositories.

## Acceptance

- A1: no project, script, workflow or present-tense document names .NET 10; records of past runs stay — `git grep`.
- A2: every project of the solution and the tools builds in Release with SDK 11.0.101 without a warning.
- A3: the portable suites pass on .NET 11.0.1: `darkraise-core-tests` whole, `Darkraise.Tests` and `Darkraise.Acceptance.Tests` without Timing, Corpus, Database and ServingMemory, the window-less Win32UI classes, the Python tool tests.
- A4: `darkraise-aot` publishes for linux-x64 without a trim or AOT warning and passes with `--expect v128`.
- A5: on CI: the push run, and the `windows`, `macos`, `aot`, `webview`, `scenes` dispatches and one short `fuzz` dispatch (the SharpFuzz tool on runtime 11). `windows=true macos=true` go into one dispatch: the concurrency group of `ci.yml` does not name these two inputs, so of two separate runs the later cancels the earlier.
- A6: the sweep on the branch at its head, `gh workflow run nightly.yml --ref feat/net11`: the `Category=Corpus` tests, every conformance gate, the NativeAOT matrix and a campaign per fuzz target, none of which A5 runs whole. Start it only after the `aot` dispatch of A5 has finished, and start no `aot` dispatch while it runs: its NativeAOT call has the same concurrency group, and the later run cancels the earlier. Gate 14 also reads green from `master`'s last nightly; that one built the `net10.0` tree and does not count for this merge. Then one `bench=true` dispatch, alone, for the EF Core 10 bench host on `net11.0`.

## What the owner must do elsewhere

- This host: install SDK 11.0.101 or newer beside SDK 10 before the branch is merged. With SDK 10.0.404 alone, every framework worktree that takes the merge stops building; doment's pin to 10.0.404 keeps working beside it. A feature band from 11.0.200 on moves NuGet's lock folder on Linux: from then on set one `NUGET_SCRATCH` for all sessions, or do not restore with both SDKs at once.
- The modder: move it to `net11.0-windows` and SDK 11 together with its framework worktree, then change `MODDER_EXE` in `tools/lib.sh`.
- doment: nothing until its framework pin moves; then its `global.json`, its projects and the checks in `build/` that name `net10.0`.
- sourced, automator, darkminal and darkfoto (their checkouts are not on this host, so their target frameworks are not checked): each needs SDK 11.0.101 or newer on its machine and `net11.0-windows` (`net11.0` without a window) in its projects before its framework checkout takes the merge. Until then that checkout stays on the last .NET 10 commit: the first parent of the merge of `feat/net11` into `master`; `69f42b423` is the newest one this branch contains.
- The first push of `master` after the merge publishes `2.0.0-preview.<run>` packages for `net11.0` alone, before any release: `publish.yml` runs on every push of `master`. A `net10.0` consumer on a floating preview version pins the last preview before it, or moves first.
- Release: a new minor or major version, never a patch tag: the package validation of `publish.yml` refuses a patch that drops a target framework.
- EF Core 11: when Oracle ships a stable `MySql.EntityFrameworkCore` 11.

## Log
- 2026-12-26: new analyser findings in shipped code, fixed at their cause: CA2263 (`GetTypeInfo<T>()`) in `DfpNodeDtoConverter`, `JsonResolution`, `SettingsStore` and the editor's `NullAsEmptyArrayConverter`; CA1830 (`StringBuilder.Append(Rune)`) in `GlyphList`; WFO2000 in the WPF sample's `PickedColor`, which now keeps its brush. `GlyphList.cs` is hashed by the fuzz targets `font-charstrings`, `font-sfnt`, `font-woff2`, `text-shaping` and `text-paragraph`: each needs a new campaign (gate 4).
- 2026-12-26: a runtime internal moved. `WindowsProcessLauncher` takes the lock that `Process.Start` holds while its pipe handles are inheritable, a private field: `Process.s_createProcessLock` (an object) in .NET 10, `ProcessUtils.s_processStartLock` (a `ReaderWriterLockSlim`) in .NET 11. Left alone, git would have started without its job from the first instruction and a console program could have leaked its handles, with no error. The launcher and `ConsoleProgram` now take the new lock for writing. Shown on Linux under the JIT and NativeAOT: the field is found and `Process.Start` waits for it; the Windows tests of the launcher run in the `windows` dispatch.
- 2026-12-26: the JSON source generator changed: a member missing from a file keeps its `init` default, where .NET 10 assigned `null` or 0 (shown by a probe on both runtimes). It makes old files read better (a `.dfp` node without `opacity` was invisible) and needed no code change. One test's fixture left out `presence`, which every version writes; the fixture has it now, and a new test pins the defaults.
- 2026-12-26: tests whose expectation named .NET 10: `Assert.Equal` with precision 16 is valid now (the case uses -1); rule G7's planted name is `Microsoft.Extensions.Logging`, because `Logging.Abstractions` is part of the shared framework.
- 2026-12-26: `GroupElementGoldenTests.Refusals` failed once for a reason that is not the runtime: it compares counts of a query cache that parallel classes share. It and three classes with the same pattern now use `LedgerOf<TOwner>`, the repository's own way out.
- 2026-12-26: on the dev host with SDK 11.0.101: the solution rebuilt from scratch in Release with 0 warnings, and the tool projects outside it (A2); `darkraise-core-tests` 7,721 passed and 43 skipped under the JIT, 6,736 passed natively without the Webview tests; the six shards of both xUnit suites without a failure after the fixes above; the tool tests pass; the template smoke test passes; `darkraise-aot` 229 passed with `Vector128+ Vector256-` (A4); the data test app and the data sample publish natively without a warning. Windows suites on Linux: 12,139 Win32UI and 3,355 editor tests passed, the rest need Windows libraries. SharpFuzz 2.3.0 with `--allow-roll-forward` instruments the `net11.0` core library.
- 2026-12-26: a review found two places where the runtime changes a result without an error. `DbExecutor` read a `double` or `float` column into a `decimal` property as its exact binary value (19.99 as 19.989999999999998436805981328); it now takes the 15 or 7 digits .NET 10 gave. A `.dfp` with a damaged colour profile opened as sRGB without the `ProfileDiscarded` warning, because the new CRC-32 check fails before the profile is parsed; it warns again. Both have a test that fails without the fix. `Computer.TickCount` reads the system's uptime from `GetTickCount64`, since `Environment.TickCount64` leaves sleep out on Windows (from the documentation; not run on Windows).
- 2026-12-26: `darkraise-tests` template smoke test with the MSBuild server's setting unset: passes and leaves no MSBuild server, where a plain `dotnet build` left one (D7).
- 2026-12-26: a second review: the CRC-32 check also dropped a damaged EXIF, XMP or IPTC entry of a `.dfp` without a word, and the next save removed it from the file; the open now warns (`MetadataUnreadable`), with a test that fails without the fix. `dotnet run` and `dotnet test --project` pass `-nodeReuse:false` on to the program (measured: `dotnet test` exits 5 with no test run, and both leave the server), so `CLAUDE.md` names the environment variable for them.
- Open: A5 and A6. Not run anywhere yet: the Windows and macOS suites, a libFuzzer campaign, the Database, Timing, Corpus and ServingMemory tests, scene budgets and benchmarks on .NET 11.
