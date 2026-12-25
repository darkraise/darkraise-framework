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
- `docs/guides/projects.md` - before you add a project, or look for the one that holds a test, a sample or a provider
- `tests/CLAUDE.md` - before you write, change or run a test: the HWND exceptions, the suites, their traits and servers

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
- **Trust the test run, not the build summary.** The printed error list can omit CS1061-class errors, and MSBuild double-emits every diagnostic (raw counts are 2x). `tools/build.sh` deduplicates and never filters.
- **One framework per project.** A project runs on xUnit or on `Darkraise.Testing`, never both: the names are the same (`Assert`, `Fact`, `TestContext`), so a file of `tests/Darkraise.Tests` never writes `using Darkraise.Testing;` (its framework tests alias the root-namespace types). The runner never sets the culture, as xUnit does not; a test sees the culture its process started with.

## Key Design Principles

1. **Zero Dependencies in Core** - `Darkraise` uses only .NET BCL. Third-party dependencies go in separate projects.
2. **Core DI First** - Use `ServiceContainer` (`IServiceRegistry`, `IServiceResolver`). MS DI only for external frameworks (ASP.NET Core).
3. **Target Framework** - .NET 10 (`net10.0`), WPF projects use `net10.0-windows`; source generators target `netstandard2.0` (Roslyn requirement)
4. **Modern C#** - Primary constructors, file-scoped namespaces, collection expressions
5. **Repository Pattern** - `IRepository<TEntity>` extends `IQueryable<TEntity>`
6. **Business<TContext> Pattern** - Business services inherit from `Business<TContext>` for bounded context access

## Project Architecture

Modular .NET 10 framework. Zero third-party dependencies in core library, which is cross-platform (`net10.0`): CA1416 is an error there and `CorePortabilityTests` fails on any native import.
