CLAUDE.md
@@ 1-4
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
- `docs/guides/projects.md` - before you add a project, or look for the one that holds a test, a sample or a provider
- `tests/CLAUDE.md` - before you write, change or run a test: the HWND exceptions, the suites, their traits and servers
- `docs/guides/README.md` - before you merge `master` into a branch that still has the big file, or look for an old section

A new rule goes into the guide of the folder or the work it is about, and here only when every session needs it:
`tools/tests/test_guides.py` holds this file to 25,000 bytes.

## Commands

Every option, what it needs and what it leaves behind: `docs/guides/commands.md`.

- **Build:** `tools/build.sh [project|solution]`; each diagnostic once, errors never filtered.
- **Test:** `tools/test.sh [--project core|win32ui|editor|all] [text]`, but never on the owner's Windows PC (owner rule 2026-12-25): there build the test project, then start the built test program with a filter, each through `tools/dq/dq --limit <seconds>`.
- **One heavy command at a time on the Windows PC:** `tools/dq/dq [--limit SECONDS] COMMAND...`, from Git Bash; exit 75 means that nothing was run, so start it again.
- **A change to the Remote module, while it is built:** `tools/remote-check.sh [text]...`, about 40 s.
- **Tool tests:** `python3 tools/tool-tests.py [FILE ...]`, one process for each `tools/tests/test*.py`.
- **Warnings:** `tools/warnings.sh core|win32ui [path prefixes]` counts what a change adds under the strict analysis level.
- **Format:** `csharpier format <files>`, the standalone CLI (printWidth 130). Not `dotnet csharpier`: it fails and silently skips.
- **Look at a page:** `tools/capture.sh <page label|index>...` on Windows, `tools/ci-capture.sh <page>...` from Linux on a pushed branch.
- **Run an app:** `tools/app.sh demo|modder start|stop|log`; stop it before a rebuild, because it locks the output DLL.
- **Stray processes:** `pwsh -NoProfile -File tools/orphans.ps1` lists them; `-Kill` only when the owner asks.
- **Dispatch a run:** `tools/ci-dispatch.sh [--expect-step <name>]... <input>=<value>...`, on the pushed branch at HEAD.

## CI

What each run, job and dispatch does: `docs/guides/ci.md`.

@@ 59

- **CI runs once per epic, pushed at its end** (owner rule 2026-11-29). A `feat/**` push made mid-epic to run a captures dispatch is allowed; its push run is not the epic's gate run, and the next push cancels it. An epic merges through `docs/dforge/gates.md`, whose CI gates run on the pushed branch at its end.
- **The dev host runs focused checks only:** the push run proves the core and tool suites (gates 15 and 16).
- **The memory cap:** on the Linux dev host every build, publish or direct test program is wrapped by hand in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%`, with `-m:2` and an explicit timeout. `tools/test.sh` applies the cap itself.
- **Start gate:** before you commit a framework improvement epic's spec, run `python3 tools/gates/start_gate.py --start` and follow "Start gate" in `docs/guides/ci.md`.

@@ 65-100,102-112
- **Tests never create a real popup or window HWND.** Use the `*ForTest` seams (`MarkOpenForTest`, `HwndFreeOpenForTest`, `AttachSubmenuForTest`, drive handlers directly). A live HWND on an xUnit worker thread has no message pump: it leaks a ghost window per test and has crashed the machine. The only exceptions, each approved by the owner, are in `tests/CLAUDE.md`.
@@ 118,122

@@ 143-145,147-152
## Engineering Principles

In full, with the names to look at: `src/Darkraise/CLAUDE.md`. Read it before you write C#.

- **DRY, YAGNI, KISS, SOLID:** shared logic goes into the core library, nothing is built before a consumer needs it, and the simplest correct solution wins.
- **Result types over exceptions:** exceptions only for disposal, invalid configuration and what cannot be recovered.
- **API:** builders return `this`, options are plain classes set by `Action<TOptions>`; `Add*` registers, `Configure*` changes options, `With*` chains, `Use*` selects a provider, `TryAdd*` is idempotent.
- **Async:** `CancellationToken` last, the `Async` suffix, `Task` in public APIs, no `async void`.
- **Registration:** each feature has a `*Registration.cs`, and every handler, action and job is registered by its type; nothing scans assemblies.
- **Projects:** `Nullable` enabled, file-scoped namespaces, `AllowUnsafeBlocks` only for pointer code and interop, warnings are errors in core, Win32UI and the Imaging editor.

@@ 204-206

More on most projects: `docs/guides/projects.md` and the guides of the folders; the others have only their line here.

In `src/`:

- `Darkraise` - the core library: Data, Remote (SSH), Imaging, Git, Jobs, Text and the smaller parts
- `Darkraise.Api` - ASP.NET Core host and extensions
- `Darkraise.DataProvider.EFCore` - `BoundedContext` over Entity Framework Core
- `Darkraise.DataProvider.EFCore.{SqlServer,Postgresql,Sqlite,MySql}` - its database providers
- `Darkraise.Jobs.EFCore` - the job store over Entity Framework Core
- `Darkraise.Logging.Serilog`, `Darkraise.Logging.OpenTelemetry` - log adapters
- `Darkraise.Win32UI` - the Direct2D UI framework, Automation, the engine's Windows half
- `Darkraise.Win32UI.Generators` - compiles `.drui` and `.draml` markup at build time
- `Darkraise.Imaging.Editor` - the embeddable image editor
- `Darkraise.WpfEx` - the WPF framework
- `Darkraise.Testing` - the test framework, with `.Generators`, `.CodeFixes` and the `.Platform` adapter

In `tests/`:

- `Darkraise.Core.Tests` - the portable core's tests on `Darkraise.Testing`
- `Darkraise.Tests` - the portable core's tests that stay on xUnit
- `Darkraise.Acceptance.Tests` - the portable core's acceptance tests, on xUnit
- `Darkraise.Win32UI.Tests` - Win32UI, Automation, the generators and the engine's Windows tests
- `Darkraise.Imaging.Editor.Tests` - the editor; its drivers are `Darkraise.Imaging.Editor.Testing`
- `Darkraise.Data.Testing`, `Darkraise.Remote.Testing`, `Darkraise.Imaging.Testing` - the modules' test support
- `Darkraise.AotTests`, `Darkraise.Data.AotTests` - NativeAOT check apps
- `Darkraise.Remote.Dev` - the quick build of the Remote module
- `Darkraise.Win32UI.Scenes` - the fixed scenes with their budgets
- `Darkraise.Benchmarks`, `Darkraise.Imaging.Benchmarks`, `Darkraise.Imaging.MemoryProbe` - measurements
- `Darkraise.Fuzzing`, `Darkraise.Assets.Sweep` - fuzz targets; the asset readers over a corpus
- `Darkraise.Testing.CodeFixes.Tests` - the code fixes of `Darkraise.Testing`, on xUnit
- `Darkraise.Testing.Fixture`, `Darkraise.Testing.Platform.*`, `Darkraise.Tests.AskpassHost` - fixtures that tests start

In `samples/`:

- `Darkraise.Win32UIDemo`, `Darkraise.Win32UIShowcase` - Win32UI, each also from markup (`Darkraise.Win32UIDraml*`)
- `Darkraise.Win32UIGuiVerify` - the checks that need a real window
- `Darkraise.ThemeDemo` - WPF theming and controls
- `Darkraise.AutomationHelper`, `Darkraise.WebViewer`, `Darkraise.Data.Sample` - Automation, web pages, data
