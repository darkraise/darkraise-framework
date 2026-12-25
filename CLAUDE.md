# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Guides

Each guide holds what one folder or one kind of work needs. The one of a folder loads once a file there is read; read it
yourself before you work on its module from another folder.

- `src/Darkraise/CLAUDE.md` - before you write C#: the engineering principles in full, the core library's parts, namespaces
- `src/Darkraise/Data/CLAUDE.md` - before you work on the data module, its tests or providers
- `src/Darkraise/Remote/CLAUDE.md` - before you work on the Remote module or its tests
- `src/Darkraise/Imaging/CLAUDE.md` - before you work on the image engine, a codec, metadata, resizing or colour
- `src/Darkraise/Git/CLAUDE.md` - before you work on the Git engine or write a host of it
- `src/Darkraise/Jobs/CLAUDE.md` - before you work on background jobs, a job store, or code that enqueues
- `src/Darkraise/Text/CLAUDE.md` - before you work on INI, HTML, fonts, Unicode or shaping
- `src/Darkraise.Win32UI/CLAUDE.md` - before you change a control, the theme, rendering or Automation: contracts, architecture
- `src/Darkraise.WpfEx/CLAUDE.md` - before you change WPF code: conventions, architecture, samples
- `src/Darkraise.Testing/CLAUDE.md` - before you change the test framework, its generator or its platform adapter
- `docs/guides/samples.md` - before you use DI, business actions, CQRS, REST, mail, HTML, Telegram, settings or proxies
- `docs/guides/commands.md` - before you run a script of `tools/` or a published test program: every option, what it needs
- `docs/guides/ci.md` - before you push, dispatch or read a run, change a workflow, or commit an improvement epic's spec

**Nobody waits more than 30 minutes for CI** (owner rule 2026-12-25). Push, go on with other work, and wait only in the background, with `tools/ci-wait.sh --event push '@{u}'` (`@{u}` is the pushed head, also after later local commits). For a `feat/remote*` branch it cancels the push run 30 minutes after the push, exits 1 and names the part that made it slow, the queue or a job; that part is made faster before other work goes on. A run that ended later than that is red too. Dispatches that are long by nature (`fuzz`, `corpus`, a `Nightly`) are started and read later, never waited for.

## Git Workflow

**Merge finished work to master before starting a new branch.** Before cutting a branch
for new work, check whether the current branch holds finished, unmerged commits. If it
does, ask the owner to merge it to `master` first — never cut the new branch off a stale
`master`. `darkraise-modder` consumes this repo through a source `ProjectReference` to its
worktree `../darkraise-framework-modder`, so a fix stranded on an unmerged branch there
silently disappears from the app the moment any other branch is checked out, and the bug it
fixed comes back.

**One worktree per project.** Several projects share this repository: the modder works in
`../darkraise-framework-modder`, and sourced, automator and darkminal in their own
`../darkraise-framework-*` worktrees. The primary checkout (`../darkraise-framework`) stays on
`master` and is only where branches are merged into `master`: never switch it to another
branch or cut a branch there, because that changes what the other projects see.
doment keeps one framework worktree inside each doment checkout, at `external/darkraise-framework`, managed by doment's `tools/framework.sh`.

**Data module and Entity Framework work has one worktree: `../darkraise-framework-ef`** (owner rule
2026-11-29). It covers `src/Darkraise/Data`, its test projects (`Darkraise.Data.*`, `tests/Darkraise.Tests/Data`),
`Darkraise.DataProvider.EFCore*` and `Darkraise.Jobs.EFCore`, and every plan and epic of the data programme. Never
create another worktree for this work, however the plan or skill would place it. Each epic is a `feat/data-<slug>`
branch cut in that worktree from a fresh `git switch --detach master`; after it is merged into `master` in the
primary checkout, the worktree goes back to `git switch --detach master` (a branch checked out there cannot be
deleted) and idles detached at `master` until the next epic.

**Remote module work has one worktree: `../darkraise-framework-remote`.** It covers `src/Darkraise/Remote`,
`Darkraise.Win32UI.Remote`, their tests and every plan and epic of the Remote programme. Never create another worktree
for this work, however the plan or skill would place it. A Remote epic's branch is `feat/remote` or
`feat/remote-<slug>`; CI starts the SSH test servers for any branch whose name starts with `feat/remote`, so no
other programme names a branch that way.

## Standing Rules (owner decisions, not derivable from the code)

- **Commits are local only. The owner pushes.** A hook denies `git push`; prefix `ALLOW_PUSH=1` only when the owner asked for a push in this conversation. Exception (programme spec §5.3): a `feat/**` branch may be pushed for CI with `ALLOW_PUSH=1`; `master` and tags stay the owner's.
- **A framework plan's integration check is the Core suite gate's command** (`tools/test.sh --project core --exclude-trait Category=Corpus`, gate 15), and its `**CI:**` line names `ci.yml`, so dforge's `ci-run` marks the core and tool suites (gates 15 and 16) covered by the push run and neither runs on the dev host. No plan names a per-plan wrapper script as its integration check.
- **End of a plan or phase:** commit locally, keep the branch, no merge and no push unless told. Do not ask.
- **A visual change is looked at before it is reported done:** `tools/capture.sh --mode dark,light "<Page>"`, then open the PNGs; on the Linux host, `tools/ci-capture.sh "<Page>"` on the pushed `feat/**` branch (`ALLOW_PUSH=1`). "Fixed" without a capture is not fixed.
- **Every new control, variant, size or state ships with a demo entry** (`/demo-entry`): `samples/Darkraise.Win32UIDemo/Demos/*Demos.cs`, sections via `ComponentDemos.Section(heading, code, ...)` so each has the code popover.
- **Sample app names:** Theme Demo = `Darkraise.ThemeDemo` (WPF); Win32UI Demo = `Darkraise.Win32UIDemo`; Showcase = `Darkraise.Win32UIShowcase`; Automation Helper = `Darkraise.AutomationHelper`. "Demo app" alone means the Win32UI Demo.
- **The modder** (`../darkraise-modder`) references this repo through `../darkraise-framework-modder` (its `Directory.Build.props` and `scripts/framework-root.ps1`). Modder cross-repo work is a branch in that worktree, cut from a fresh `git switch --detach master`; the worktree idles detached at `master` between branches. Work done in any other checkout never reaches the modder's build until it is merged and the worktree is refreshed.
- **Waiting** on subagents or long commands: background task plus the Monitor tool. Never `sleep N && echo tick` loops.
- **Process control from Git Bash:** `taskkill /F` is unusable (MSYS rewrites `/F` into a path). Use `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`. Kill only PIDs you started; `tools/app.sh` records them.
- **Recovery:** `/resume` after a usage limit, crash or connection drop; `/pause` before a limit or a machine switch. State lives in `.superpowers/sdd/<plan>/progress.md`, and `docs/superpowers/` is git-ignored (tracked files were force-added; new ones need `git add -f`).
- **Plans are executed subagent-driven** (`/next-phase`); specs and plans are reviewed to convergence (`/self-review`) before execution.

## Testing & Build Gotchas

- **Tests never create a real popup or window HWND.** Use the `*ForTest` seams (`MarkOpenForTest`, `HwndFreeOpenForTest`, `AttachSubmenuForTest`, drive handlers directly). A live HWND on an xUnit worker thread has no message pump: it leaks a ghost window per test and has crashed the machine.
- **Exception (owner-approved 2026-10-05): Automation window tests.** `tests/Darkraise.Win32UI.Tests/Automation/Windows/PumpedTestWindow.cs` creates hidden, never-activated raw `CreateWindowExW` windows that its own message-pumping thread creates, destroys and joins in `Dispose`. Only test classes in the non-parallel collection `"AutomationWindows"` may use it; no other test creates an HWND.
- **Exception (owner-approved 2026-10-21): `TextareaImeTests`.** It creates a message-only parent window and an `EDIT` child inside each test method and destroys both in `finally` (asserting `DestroyWindow` succeeded), in a non-parallel collection; no other test creates an HWND.
- **Exception (owner-approved 2026-12-02): `ClipboardTests`' contention theory.** Its contender thread creates a message-only `Static` window, opens the clipboard with it (`OpenClipboard(NULL)` excludes no other thread of the same process), and destroys it in `finally`, inside the non-parallel `RealClipboard` collection.
- Theme tests need `[Collection("ThemeManager")]`; `ThemeManager.Initialize` does not fire `TokensChanged`.
- **Trust the test run, not the build summary.** The printed error list can omit CS1061-class errors, and MSBuild double-emits every diagnostic (raw counts are 2x). `tools/build.sh` deduplicates and never filters.
- Kill a running demo before rebuilding it: it locks the output DLL, the copy fails silently and the stale binary keeps running.
- `tools/test.sh` and `tools/build.sh` no longer shut the build server down, and linked worktrees share the C# compiler server (`-nodeReuse:false` keeps MSBuild nodes per build). In the primary checkout a session runs `dotnet build-server shutdown` once when it ends (`tools/session-end.sh`); in a linked worktree that hook shuts nothing down, because siblings share the server, so the compiler server stays up until its idle timeout.
- Suite size is ~100,000 tests across four hosts (core 69,533 on xUnit, the four `test` shards of the push run, which leave out the Timing, Corpus, Database and ServingMemory tests, and 11,584 in `darkraise-core-tests` without its Timing, Webview and RemoteServer tests (12,680 with them, counted 2026-12-24), Win32UI 16,981, editor 4,636 in 11 shards; the others from CI of 2026-12-17); the data behaviour suite is 698 xUnit results against PostgreSQL 14 and 18, 640 against MySQL 8.4 and 9.7 and 315 against one SQL Server version (979 against one PostgreSQL server, MySQL 8.4 and SQL Server Express, the Windows dispatch's set), and the same counts in the NativeAOT app `darkraise-data-tests`, built with that provider alone; a server-less check that needs the PostgreSQL provider is left out where only other providers' servers are announced; run `--project all` in the background with a timeout, and a namespace filter while iterating.
- **One framework per project.** A project runs on xUnit or on `Darkraise.Testing`, never both: the names are the same (`Assert`, `Fact`, `TestContext`), so a file of `tests/Darkraise.Tests` never writes `using Darkraise.Testing;` (its framework tests alias the root-namespace types). The runner never sets the culture, as xUnit does not; a test sees the culture its process started with.
- **The four xUnit suites are Microsoft Testing Platform executables** (xUnit v3): `tools/test.sh` runs `tests/<Suite>/bin/<Configuration>/<tfm>/<Suite>.exe` (no `.exe` off Windows), and there is no `testhost`. xUnit's VSTest-syntax `--filter` cannot be combined with any other filter option (`--filter-namespace`, `--filter-trait`, `--filter-not-trait`): put everything into the one expression, or use only the simple options.
- **Test traits:** `Category=Corpus` marks the classes that read the Git LFS corpus (`tests/assets/verification/corpus`), `Category=SystemFontDependent` the goldens pinned from a Windows font, `Category=Timing` the wall-clock gates, `Category=ServingMemory` the serving memory measures (the live-bytes meter and the memory probe, linux-x64 only), `Category=Webview` the renderer's tests in `darkraise-core-tests` (run by the push run's `webview` job alone); the portable CI jobs exclude Timing and Corpus, and the test shards ServingMemory too, which the `serving-memory` job runs. `Category=Conformance` marks the conformance theory over `tests/assets/verification/conformance` and its guards, which run on every push; `DARKRAISE_CONFORMANCE_GATES` (comma-separated `commit`, `nightly`, `milestone`; unset runs every gate and skips unfetched LFS files) selects which corpora's rows run (`tests/assets/verification/conformance/README.md`). Test assets live in `tests/assets/verification` and are reached only through `VerificationAssets.Path`. `Category=Database` marks `BehaviourSuiteTests`, whose rows run the server-less checks (`LocalChecks.All`, server `local`) always, except the six that need the PostgreSQL provider where only other providers' servers are announced, and the server tests only where servers are announced. Only it may carry the trait (a guard enforces it), because CI compares that run's counts with the NativeAOT app's. `DARKRAISE_DATA_SERVERS` names the servers file `tools/data/servers.py up` writes and `DARKRAISE_DATA_REQUIRE` the server ids that must be in it; with neither set the tests skip, and a set variable with a missing or wrong file fails instead of skipping. Image digests in `tools/data/compose.yml` are refreshed with `docker buildx imagetools inspect <image> --format '{{json .Manifest}}'`, one refresh per commit.
- `Win32UINativeReferenceTests` (portable core suite) counts native references in `src/Darkraise.Win32UI` outside the platform folders against `tests/Darkraise.Tests/Portability/win32ui-native-references.json`; any difference fails, a rise as an added native reference and a fall until the baseline is lowered; the failure names a measured file under the temporary directory, and lowering the baseline is copying that file over the committed one in the same commit, after fixing every `unresolved:` line the failure lists (a run with one undercounts). Its counts, against the baseline's, appear in every job summary that lists the core suite (`tools/ci-summary.py`).

## Key Design Principles

1. **Zero Dependencies in Core** - `Darkraise` uses only .NET BCL. Third-party dependencies go in separate projects.
2. **Core DI First** - Use `ServiceContainer` (`IServiceRegistry`, `IServiceResolver`). MS DI only for external frameworks (ASP.NET Core).
3. **Target Framework** - .NET 10 (`net10.0`), WPF projects use `net10.0-windows`; source generators target `netstandard2.0` (Roslyn requirement)
4. **Modern C#** - Primary constructors, file-scoped namespaces, collection expressions
5. **Repository Pattern** - `IRepository<TEntity>` extends `IQueryable<TEntity>`
6. **Business<TContext> Pattern** - Business services inherit from `Business<TContext>` for bounded context access

## Project Architecture

Modular .NET 10 framework. Zero third-party dependencies in core library, which is cross-platform (`net10.0`): CA1416 is an error there and `CorePortabilityTests` fails on any native import.

### External Dependency Projects

- **Darkraise.DataProvider.EFCore** - EF Core `BoundedContext`, `DataProviderRegistration` (`AddBoundedContext<T>()`), repository/interceptor implementations
- **Darkraise.DataProvider.EFCore.{SqlServer,Postgresql,Sqlite,MySql}** - Database providers
- **Darkraise.Jobs.EFCore** - `EfCoreJobStorage` (`UseEfCoreStorage()` on `JobsBuilder`), `EfCoreJobStorageOptions` (TablePrefix, Schema, AutoCreateTables)
- **Darkraise.Logging.Serilog** - Serilog sink adapter
- **Darkraise.Logging.OpenTelemetry** - OpenTelemetry enricher
- **Darkraise.Api** - ASP.NET Core: `DarkraiseApi`/`DarkraiseApiBuilder`, extension methods for auth, logging, validation, business, CQRS, data provider. Swagger and its UI are mapped only in the Development environment unless `WithSwagger()` is called (`EnableSwagger` is `bool?`).

### Tests & Samples

- **Darkraise.Tests** - xUnit tests for the portable core (`net10.0`) that stay off the framework host, acceptance files apart: the engine's portable tests (`Imaging/`, against a fake text backend), Data, Api, Aot, Benchmarks, `Games/DontStarve`, the Remote module's guards and the README sample that reads a terminal channel (`Remote/`), the reflection guards (`CorePortabilityTests`, `CoreAotGuardTests`, `TimingTraitTests`, `ReflectionFallbackTests`, `EpubNamespaceTests`, `ManualClockGuardTests`), `QuestModelCopyTests`, `MigrationBaselineTests` (every test of the migration baseline runs on exactly one host) and the testing framework's own tests (`Testing/`, with `Xunit.Assert` as the oracle of every assertion); CI runs it on Windows, Ubuntu and macOS
- **Darkraise.Acceptance.Tests** - the portable core's acceptance tests (`net10.0`, xUnit v3 on the Microsoft Testing Platform, referencing `Darkraise.Tests` for its helpers): every C# file whose name contains `acceptance`, moved from `tests/Darkraise.Tests`; every test class's full name contains `Acceptance` (`AcceptanceNamingTests`). `tools/test.sh --project core` and the CI shards run it beside `Darkraise.Tests`. Not packed.
- **Darkraise.Core.Tests** - the core suite's portable tests on `Darkraise.Testing` (`net10.0`, executable `darkraise-core-tests`, NativeAOT-publishable, 12,680 tests): `IO`, `Text`, Assets, Audio, Models, Git, Jobs, Net, Settings, Helpers, `Games/SpaceRanger`, Documents, DependencyInjection, Mailing, Crawling, Mvvm, Telegram, Configurations, Extensions, Logging, Business, Serialization, the root files and the Timing guard, moved from `Darkraise.Tests` with only the edits of src/Darkraise.Testing/README.md §Moving a file from xUnit, and the Remote module's tests (`Remote/`: the public types and the README's samples, each namespace of the module in a folder of its name, against the scripted server; the server-less tests of the test servers' support in `Remote/Servers`; and the behaviour tests against the servers in `Remote/Behaviour`); `Darkraise.Tests.AskpassHost` is copied beside the binary and its NativeAOT publish; it runs on the Microsoft Testing Platform through `Darkraise.Testing.Platform` (under the JIT it keeps dynamic code on, for coverage); `tools/test.sh --project core`, `dotnet test --project` and the CI framework steps run it. Not packed.
- **Darkraise.Testing.Fixture** - the framework's fixture app (`darkraise-testing-fixture`): one class per kind (`pass`, `fail`, `skip`, `cancel`, `block`, `block-foreground`, `failfast`, `slow`, `readme`, `after`), started as a child process by `Darkraise.Tests.Testing.Containment` and `ReadmeTests`; `ReadmeSamples.cs` holds the README's samples. Not packed.
- **Darkraise.Testing.Platform.Fixture** - the same fixture classes on the platform adapter (`darkraise-testing-platform-fixture`, `IsTestingPlatformApplication` and `IsTestProject` false so no Test Explorer or solution-wide `dotnet test` runs it), started by `Darkraise.Tests.Testing.Platform.PlatformFixture`. Not packed.
- **Darkraise.Testing.Platform.AcceptanceHost** - the sharding acceptance app (`darkraise-testing-platform-acceptance-host`): twelve hand-built groups of four cases sharing two resources, run through `DarkraisePlatform.RunAsync`; the acceptance test A9 builds it and compares its `--shard` runs (`IsTestingPlatformApplication` and `IsTestProject` false). Not packed.
- **Darkraise.Win32UI.Scenes** - the fixed-scenes runner (`net10.0-windows`, executable `win32ui-scenes`, NativeAOT-publishable, public API only): five scenes (`cards-50`, `list-scroll`, `animation`, `code-edit-10mb`, `grid-sort-100k`) driven in a real window, reporting medians with their spread from `Window.FrameTimed`; run by `tools/scenes.sh` and the `scenes=true` dispatch (`tests/Darkraise.Win32UI.Scenes/README.md`). Not packed.
- **Darkraise.Win32UI.Tests** - xUnit tests for Win32UI (controls, layout, theming, the `CodeDisplay` editor), Automation, CrashDump, the source generators and the engine's Windows tests (WIC, DirectWrite, system codecs, benchmarks) (`net10.0-windows`)
- **Darkraise.Imaging.Benchmarks** - the engine's benchmark harness (`net10.0-windows`) and its twenty-two rows with their targets (`targets/imaging-benchmarks.json`), nineteen moved from darkfoto and three added since; `Darkraise.Imaging.Benchmarks.Runner` (`imaging-bench`) runs them through `tools/bench-imaging.sh`. darkfoto's `dfverify bench` measures them alongside its own rows.
- **Darkraise.Benchmarks** - the portable NativeAOT harness (`net10.0`, `darkraise-bench`) that times codec, resampling, colour, data and SSH rows against native references (libpng, `stb-resize`, `lcms2`, OpenSSH; `efcore-bench` for the data rows) from a `ci.yml` `bench=true` dispatch, driven by `tools/benchmarks/run.py` (`tests/Darkraise.Benchmarks/README.md`); distinct from the Windows editor harness `Darkraise.Imaging.Benchmarks`.
- **Darkraise.Imaging.Testing** - the engine's test support (`net10.0`, core only): image comparison, tolerance tables, asset registers, `VerificationAssets`, `TestEngines` (portable, with `FakeTextBackend`; a Windows test host registers the Windows backends with `TestEngines.Use`) and shared fixtures. Not packed.
- **Darkraise.AotTests** - the NativeAOT check app (`net10.0`, `darkraise-aot`, its checks run as cases of `Darkraise.Testing`'s runner, with a journal beside `--results`): every programme module of core (the Remote module's root types and cryptography kernels among them) and every SIMD kernel at the scalar, 128-bit and 256-bit widths, run natively in the Linux job and the `aot=true` legs and under the JIT by `Darkraise.Tests.Aot.CheckRegistryTests`; `ModuleGuardTests` and `SimdGuardTests` fail until a new module or kernel has its check (`tests/Darkraise.AotTests/README.md`). Not packed.
- **Darkraise.Data.Testing** - the data module's behaviour suite (`net10.0`, no test framework and no package, AOT-compatible): `DatabaseServers` reads the announced servers, `BehaviourSuite.All` lists the behaviour tests written once for every provider, and the core suite runs them through `Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests`. Not packed.
- **Darkraise.Remote.Testing** - the Remote module's test support (`net10.0`, no package, AOT-compatible, referenced by `Darkraise.Core.Tests`): `RemoteServers` reads the announced SSH test servers (`RemoteAnnouncement`, `RemoteServer`), and the doubles, to which core grants its internals, stand in for a server: `MemoryDuplex` (two joined streams in memory), `ScriptedAgent` (an SSH agent that holds one key), `MemoryPacketLink` (the packet seam without cryptography), `TelnetServerPeer` (the server's end of a Telnet session, its bytes in the notation of `TelnetScript`) and `SshServerPeer` (a scripted SSH server for one connection, checked by OpenSSH's own client in `OpenSshClientTests`), with `SftpServerPeer` over `SftpPeerFiles` (a scripted SFTP server on files in memory, whose answers `SftpServerProcessTests` compares with those of an installed `sftp-server`). Not packed.
- **Darkraise.Remote.Dev** - the quick build of the Remote module (`net10.0`, executable `darkraise-core-tests`, no package, not in the solution): the module, `Darkraise.Remote.Testing` and `tests/Darkraise.Core.Tests/Remote` compiled into one program against built DLLs, for `tools/remote-check.sh` alone, which sees to those DLLs. It replaces no real project. Not packed.
- **Darkraise.Data.AotTests** - the NativeAOT host of the behaviour suite (`net10.0`, console app `darkraise-data-tests`, no package): `SuiteHost` runs `BehaviourSuite.All` against the announced servers, prints one line per result and writes a TRX subset `tools/ci-summary.py` reads; the core suite tests it through internals (`tests/Darkraise.Tests/Data/Aot`). Not packed.
- **Darkraise.Data.Sample** - the data module's sample app (`samples/Darkraise.Data.Sample`, `net10.0`, executable `darkraise-data-sample`, NativeAOT-publishable, public data API only through `AddDbContext`): eleven self-checking scenarios (schema, create, read, query, projection, update, delete, raw SQL, transaction, constraint, cleanup) against PostgreSQL, MySQL or SQL Server, run in the Linux job and the Windows dispatch; `Darkraise.Tests.Data.Porting.SampleUsageTests` holds its uses to the porting guide (`src/Darkraise/Data/PORTING.md`). Not packed.
- **Darkraise.ThemeDemo** - WPF theming and UI component showcase (fonts, colors, typography, buttons, text input, selection, lists, containers, range, menus, icons, animation, dialogs, misc)
- **Darkraise.Win32UIDemo** - Win32UI framework demo app (inputs, theming, shell navigation)
- **Darkraise.WebViewer** - the web page viewer (`samples/Darkraise.WebViewer`, executable `darkraise-webview PAGE.html`, NativeAOT-publishable; `--capture` writes a PNG for the pixel comparison); its view is shared with the demo's "Web viewer" page (`samples/Shared/WebViewer`)
- **Darkraise.AutomationHelper** - Automation companion tool (Window Finder, Element Inspector, Screen Capture, Color Picker, Input Recorder)
