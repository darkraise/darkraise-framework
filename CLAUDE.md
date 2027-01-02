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
- `src/Darkraise/Llm/CLAUDE.md` - before you work on the clients for language models, or on `ChatTranslator`
- `src/Darkraise/Inference/CLAUDE.md` - before you work on models that run on this machine, or on `Proofreading`
- `src/Darkraise/Jobs/CLAUDE.md` - before you work on background jobs, a job store, or code that enqueues
- `src/Darkraise/Text/CLAUDE.md` - before you work on INI, HTML, fonts, Unicode or shaping
- `src/Darkraise/Documents/CLAUDE.md` - before you work on books, documents, archives or text recognition
- `src/Darkraise/Media/CLAUDE.md` - before you work on media files, video, audio or transcoding
- `src/Darkraise/Pdf/CLAUDE.md` - before you work on PDF files or the vector canvas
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
- **A change to the Remote module, while it is built:** `tools/remote-check.sh [text]...`, under a minute; its Windows half alone: `--windows [text]...`.
- **A change to `src/Darkraise/Net`, `Telegram`, `Crawling` or `Llm`, while it is built:** `tools/net-check.sh [text]...`, the same for them.
- **Tool tests:** `python3 tools/tool-tests.py [FILE ...]`, one process for each `tools/tests/test*.py`.
- **Warnings:** `tools/warnings.sh core|win32ui [path prefixes]` counts what a change adds under the strict analysis level.
- **Format:** `csharpier format <files>`, the standalone CLI (printWidth 130). Not `dotnet csharpier`: it fails and silently skips.
- **Look at a page:** `tools/capture.sh <page label|index>...` on Windows, `tools/ci-capture.sh <page>...` from Linux on a pushed branch.
- **Run an app:** `tools/app.sh demo|modder start|stop|log`; stop it before a rebuild, because it locks the output DLL.
- **Stray processes:** `pwsh -NoProfile -File tools/orphans.ps1` lists them; `-Kill` only when the owner asks.
- **Dispatch a run:** `tools/ci-dispatch.sh [--expect-step <name>]... <input>=<value>...`, on the pushed branch at HEAD.

## CI

What each run, job and dispatch does: `docs/guides/ci.md`.

**Nobody waits more than 30 minutes for CI** (owner rule 2026-12-25). Push, go on with other work, and wait only in the background, with `tools/ci-wait.sh --event push '@{u}'` (`@{u}` is the pushed head, also after later local commits). For a `feat/remote*` branch it cancels the push run 30 minutes after the push, exits 1 and names the part that made it slow, the queue or a job; that part is made faster before other work goes on. A run that ended later than that is red too. Dispatches that are long by nature (`fuzz`, `corpus`, a `Nightly`) are started and read later, never waited for.

- **CI runs once per epic, pushed at its end** (owner rule 2026-11-29). A `feat/**` push made mid-epic to run a captures dispatch is allowed; its push run is not the epic's gate run, and the next push cancels it. An epic merges through `docs/dforge/gates.md`, whose CI gates run on the pushed branch at its end.
- **The dev host runs focused checks only:** the push run proves the core and tool suites (gates 15 and 16).
- **The memory cap:** on the Linux dev host every build, publish or direct test program is wrapped by hand in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%`, with `-m:2` and an explicit timeout. `tools/test.sh` applies the cap itself.
- **Start gate:** before you commit a framework improvement epic's spec, run `python3 tools/gates/start_gate.py --start` and follow "Start gate" in `docs/guides/ci.md`.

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
for this work, however the plan or skill would place it. One exception (owner, 2026-12-27): `../darkraise-framework-remote-checks`, a detached checkout
for checks alone, on a commit of the Remote branch; nobody edits or commits there, and the last part removes it. A Remote epic's branch is `feat/remote` or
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

- **Tests never create a real popup or window HWND.** Use the `*ForTest` seams (`MarkOpenForTest`, `HwndFreeOpenForTest`, `AttachSubmenuForTest`, drive handlers directly). A live HWND on an xUnit worker thread has no message pump: it leaks a ghost window per test and has crashed the machine. The only exceptions, each approved by the owner, are in `tests/CLAUDE.md`.
- **Trust the test run, not the build summary.** The printed error list can omit CS1061-class errors, and MSBuild double-emits every diagnostic (raw counts are 2x). `tools/build.sh` deduplicates and never filters.
- **One framework per project.** A project runs on xUnit or on `Darkraise.Testing`, never both: the names are the same (`Assert`, `Fact`, `TestContext`), so a file of `tests/Darkraise.Tests` never writes `using Darkraise.Testing;` (its framework tests alias the root-namespace types). The runner never sets the culture, as xUnit does not; a test sees the culture its process started with.

## Key Design Principles

1. **Zero Dependencies in Core** - `Darkraise` uses only .NET BCL. Third-party dependencies go in separate projects.
2. **Core DI First** - Use `ServiceContainer` (`IServiceRegistry`, `IServiceResolver`). MS DI only for external frameworks (ASP.NET Core).
3. **Target Framework** - .NET 11 (`net11.0`), WPF projects use `net11.0-windows`; source generators target `netstandard2.0` (Roslyn requirement). The SDK version stands only in `global.json`, which the CI jobs install from; EF Core stays on version 10 until `MySql.EntityFrameworkCore` has a stable version 11
4. **Modern C#** - Primary constructors, file-scoped namespaces, collection expressions
5. **Repository Pattern** - `IRepository<TEntity>` extends `IQueryable<TEntity>`
6. **Business<TContext> Pattern** - Business services inherit from `Business<TContext>` for bounded context access

## Engineering Principles

In full, with the names to look at: `src/Darkraise/CLAUDE.md`. Read it before you write C#.

- **DRY, YAGNI, KISS, SOLID:** shared logic goes into the core library, nothing is built before a consumer needs it, and the simplest correct solution wins.
- **Result types over exceptions:** exceptions only for disposal, invalid configuration and what cannot be recovered.
- **API:** builders return `this`, options are plain classes set by `Action<TOptions>`; `Add*` registers, `Configure*` changes options, `With*` chains, `Use*` selects a provider, `TryAdd*` is idempotent.
- **Async:** `CancellationToken` last, the `Async` suffix, `Task` in public APIs, no `async void`.
- **Registration:** each feature has a `*Registration.cs`, and every handler, action and job is registered by its type; nothing scans assemblies.
- **Projects:** `Nullable` enabled, file-scoped namespaces, `AllowUnsafeBlocks` only for pointer code and interop, warnings are errors in core, Win32UI and the Imaging editor.

## Project Architecture

Modular .NET 11 framework. Zero third-party dependencies in core library, which is cross-platform (`net11.0`): CA1416 is an error there and `CorePortabilityTests` fails on any native import.

More on most projects: `docs/guides/projects.md` and the guides of the folders; the others have only their line here.

In `src/`:

- `Darkraise` - the core library: Data, Remote (SSH), Imaging, Git, Jobs, Text, Llm (clients of language models), Inference (models on this machine) and the smaller parts
- `Darkraise.Api` - ASP.NET Core host and extensions
- `Darkraise.DataProvider.EFCore` - `BoundedContext` over Entity Framework Core
- `Darkraise.DataProvider.EFCore.{SqlServer,Postgresql,Sqlite,MySql}` - its database providers
- `Darkraise.Jobs.EFCore` - the job store over Entity Framework Core
- `Darkraise.Logging.Serilog`, `Darkraise.Logging.OpenTelemetry` - log adapters
- `Darkraise.Win32UI` - the Direct2D UI framework, Automation, the engine's Windows half
- `Darkraise.Win32UI.Generators` - compiles `.drui` and `.draml` markup at build time
- `Darkraise.Imaging.Editor` - the embeddable image editor
- `Darkraise.WpfEx` - the WPF framework
- `Darkraise.Dlender` - `dlender`, the command-line program that builds figures from reference pictures and does the steps of a mesh file (`dlender mesh`)
- `Darkraise.Testing` - the test framework, with `.Generators`, `.CodeFixes` and the `.Platform` adapter

In `tests/`:

- `Darkraise.Core.Tests` - the portable core's tests on `Darkraise.Testing`
- `Darkraise.Tests` - the portable core's tests that stay on xUnit
- `Darkraise.Acceptance.Tests` - the portable core's acceptance tests, on xUnit
- `Darkraise.Win32UI.Tests` - Win32UI, Automation, the generators and the engine's Windows tests
- `Darkraise.Imaging.Editor.Tests` - the editor; its drivers are `Darkraise.Imaging.Editor.Testing`
- `Darkraise.Data.Testing`, `Darkraise.Remote.Testing`, `Darkraise.Imaging.Testing` - the modules' test support
- `Darkraise.AotTests`, `Darkraise.Data.AotTests` - NativeAOT check apps
- `Darkraise.Remote.Dev`, `Darkraise.Win32UI.Remote.Dev`, `Darkraise.Net.Dev` - the quick builds of the Remote module, its Windows half and `Net` with `Llm`
- `Darkraise.Win32UI.Scenes` - the fixed scenes with their budgets
- `Darkraise.Benchmarks`, `Darkraise.Imaging.Benchmarks`, `Darkraise.Imaging.MemoryProbe` - measurements
- `Darkraise.Fuzzing`, `Darkraise.Assets.Sweep` - fuzz targets; the asset readers over a corpus
- `Darkraise.Testing.CodeFixes.Tests` - the code fixes of `Darkraise.Testing`, on xUnit
- `Darkraise.Testing.Fixture`, `Darkraise.Testing.Platform.*`, `Darkraise.Tests.AskpassHost` - fixtures that tests start

In `samples/`:

- `Darkraise.Win32UIDemo`, `Darkraise.Win32UIShowcase` - Win32UI, each also from markup (`Darkraise.Win32UIDraml*`)
- `Darkraise.Win32UIGuiVerify` - the checks that need a real window
- `Darkraise.ThemeDemo` - WPF theming and controls
- `Darkraise.AutomationHelper`, `Darkraise.WebViewer`, `Darkraise.Data.Sample`, `Darkraise.Remote.Sample`, `Darkraise.Inference.Cli` - Automation, web pages, data, SSH, local models
