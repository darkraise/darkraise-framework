# Darkraise.Git Engine v0.1a Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the string-based `Darkraise.Git` wrapper with the v0.1a engine: a safe git process runner, repository layout resolution, a managed ref store, a streaming commit log, commit details, and the commit-graph lane layout.

**Architecture:** Every git call goes through `GitRunner`, which builds an argument list, applies a fixed environment table, feeds stdin, streams raw stdout, and kills the whole process tree through a Windows Job Object. `RepositoryLocator` resolves a `RepositoryLayout` (work tree, git dir, common dir) once; `RefStore` reads refs from disk (CLI fallback for reftable); `GitLog` streams `--topo-order` commits as `IAsyncEnumerable<CommitInfo>`; `LaneLayoutBuilder` turns that stream into graph rows. Everything lives in core `Darkraise` under `src/Darkraise/Git/`, BCL only.

**Tech Stack:** .NET 10 (`net10.0`), C# latest, xUnit 2.9 (`tests/Darkraise.Tests`), Git for Windows 2.40+ (2.53.0 on the development machine), kernel32 P/Invoke for Job Objects.

**Spec:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md`

**Execution:** subagent — `claude --model sonnet --effort high` — darkraise-framework's CLAUDE.md standing rule: "Plans are executed subagent-driven"; three tasks are heavy (Tasks 3, 5, 8) and twelve carry Codex executor lines.

**Program:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md` — sub-project 1 of 3 — next: Sourced app

**Plan review:** 2026-10-05 — dr-superpowers:judge-opus — executability 14 / coherence 18 / coverage 17 / assumptions 12 (round 2)

> **External executors:** codex

## Global Constraints

- Work happens in `D:\Repositories\Personal\darkraise-framework` on branch `feat/git-engine-v0.1a`, created in place from `master` (no worktree: `darkraise-modder` and Sourced reference this repo by relative project path).
- Core `Darkraise` targets `net10.0`, uses only the .NET BCL, and has `IsAotCompatible=true`: no new `PackageReference` in `src/Darkraise`, no reflection, no `dynamic`; regular expressions use `[GeneratedRegex]`.
- New engine code lives under `src/Darkraise/Git/<Folder>/` with namespace `Darkraise.Git.<Folder>`: `Execution`, `Layout`, `Refs`, `Log`, `Graph`.
- File-scoped namespaces, nullable enabled, `ArgumentNullException.ThrowIfNull` on public entry points, `CancellationToken cancellationToken = default` as the last parameter, `Async` suffix, `ConfigureAwait(false)` on every await in library code.
- No XML doc comments are required (CS1591 is suppressed). Add a code comment only when the reason is non-obvious.
- Git minimum version at runtime: 2.40. The test suite needs git 2.45+ because it creates reftable repositories; `GitTestEnvironment` checks this and fails with a clear message.
- Tests: `tests/Darkraise.Tests/Git/`, namespace `Darkraise.Tests.Git`, xUnit 2.9 (`[Fact]`, `[Theory]`). Git tests run real git through an isolated runner and never read the owner's global or system git config.
- Run tests with `tools/test.sh <filter>` (the filter becomes `FullyQualifiedName~<filter>`). Build with `tools/build.sh --warnings <project>` (without `--warnings` the script hides warning text).
- Format every changed `.cs` file with `csharpier format <files>` before committing (the standalone CLI, not `dotnet csharpier`).
- Commits: `<type>(<scope>): <subject>`, imperative, ≤50 characters, local only. Never push.
- The old root-namespace files (`src/Darkraise/Git/Git*.cs`) stay untouched until Task 14 (`GitConfigFile.cs`) and Task 15 (deletion).

## Contracts

All paths are relative to the darkraise-framework root.

**`src/Darkraise/Git/Execution/GitExecutable.cs`** (Task 1)
- `public sealed record GitExecutable(string Path, Version Version)`
- `public static readonly Version MinimumVersion` = 2.40; `public bool MeetsMinimum`
- `public static Task<GitExecutable?> ResolveAsync(string? overridePath = null, CancellationToken cancellationToken = default)` — null when no git is found or `git --version` is unparseable
- `public static string? Locate(string? overridePath = null)` — override, then PATH, then `HKLM\SOFTWARE\GitForWindows\InstallPath\cmd\git.exe`, then `Program Files\Git\cmd\git.exe`
- `public static Version? ParseVersion(string versionOutput)`; `internal static string? FindOnPath(string? pathVariable)`

**`src/Darkraise/Git/Execution/GitRunnerOptions.cs`** (Task 2)
- `public sealed class GitRunnerOptions { string? AskpassExecutable; string? AskpassPipeName; GitIsolation? Isolation; }` (all `{ get; init; }`)
- `public sealed record GitIsolation(string HomeDirectory) { string UserName = "Darkraise Test"; string UserEmail = "test@darkraise.invalid"; }`

**`src/Darkraise/Git/Execution/GitEnvironment.cs`** (Task 2)
- `public static class GitEnvironment`
- `public const string AskpassPipeVariable = "DARKRAISE_ASKPASS_PIPE"`, `public const string OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID"`
- `internal static void Apply(IDictionary<string, string?> environment, GitRunnerOptions options, bool isRead, string operationId)` — reads set `GIT_OPTIONAL_LOCKS=0`; writes leave whatever value was inherited
- `internal static IReadOnlyList<string> BuildArguments(IReadOnlyList<string> commandArguments, bool isRead, GitIsolation? isolation)` — returns `--no-pager -c core.quotepath=off -c color.ui=never -c i18n.logOutputEncoding=utf-8`, then `-c gc.auto=0` for writes, then the isolation `-c` pairs, then the command arguments

**`src/Darkraise/Git/Execution/JobObject.cs`** (Task 3)
- `internal sealed class JobObject : IDisposable { JobObject(); void Assign(System.Diagnostics.Process process); void Terminate(); void Dispose(); }` — kill-on-close job

**`src/Darkraise/Git/Execution/GitProgress.cs`** (Task 4)
- `public sealed record GitProgress(string Phase, int? Percent, string Line)`
- `internal static partial class GitProgressParser { internal static bool TryParse(string line, out GitProgress? progress); }` (`[NotNullWhen(true)]` on `progress`)

**`src/Darkraise/Git/Execution/GitInvocation.cs`** (Task 5)
- `public sealed record GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments) { bool IsRead = true; ReadOnlyMemory<byte>? StandardInput; IProgress<GitProgress>? Progress; }`
- `public sealed record GitRunResult(IReadOnlyList<string> Arguments, int ExitCode, byte[] StandardOutput, string StandardError, TimeSpan Duration) { bool Success; string OutputText; }` — `Arguments` is the full argv including the baseline flags
- `public sealed class GitCommandException(GitRunResult result) : Exception { GitRunResult Result; }`

**`src/Darkraise/Git/Execution/GitRunner.cs`** (Task 5)
- `public sealed class GitRunner(GitExecutable git, GitRunnerOptions? options = null) { GitExecutable Git; GitRunnerOptions Options; GitProcess Start(GitInvocation invocation, CancellationToken cancellationToken = default); Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default); }`
- `public sealed class GitProcess : IAsyncDisposable { Stream StandardOutput; Task<GitRunResult> Completion; ValueTask DisposeAsync(); }` — the caller must read `StandardOutput` to the end (or dispose); `Completion`'s result has an empty `StandardOutput`; `Completion` throws `OperationCanceledException` when the token was cancelled, and rethrows the first exception an `IProgress<GitProgress>.Report` call raised (stderr keeps draining until git exits either way); `DisposeAsync` always releases the job and process handles

**`tests/Darkraise.Tests/Git/GitTestEnvironment.cs`** (Task 6)
- `internal sealed class GitTestEnvironment : IDisposable { string Root; string Home; GitRunner Runner; string CreateDirectory(string relativePath); Task<string> GitAsync(string workingDirectory, params string[] arguments); Task<string> InitRepositoryAsync(string name, params string[] initArguments); Task<string> CommitFileAsync(string repository, string relativePath, string content, string message, params string[] commitArguments); void Dispose(); }`
- `GitAsync` throws `InvalidOperationException` (with stderr) on a non-zero exit and returns stdout without trailing newlines; `CommitFileAsync` returns the new HEAD SHA; the constructor throws when the installed git is older than 2.45

**`src/Darkraise/Git/Layout/RepositoryLayout.cs`** (Task 7)
- `public enum ObjectFormat { Sha1, Sha256 }`, `public enum RefStorage { Files, Reftable }`
- `public sealed record RepositoryLayout(string? WorkTree, string GitDir, string CommonDir, bool IsBare, bool IsLinkedWorktree, bool IsSubmodule, ObjectFormat ObjectFormat, RefStorage RefStorage) { string CommandDirectory => WorkTree ?? GitDir; }`
- `public enum RepositoryOpenError { None, NotFound, NotARepository, DubiousOwnership, GitFailed }`
- `public sealed record RepositoryOpenResult(RepositoryLayout? Layout, RepositoryOpenError Error, string? Message) { bool Success; }` (`[MemberNotNullWhen(true, nameof(Layout))]`)

**`src/Darkraise/Git/Layout/RepositoryLocator.cs`** (Task 7)
- `public static class RepositoryLocator { static Task<RepositoryOpenResult> OpenAsync(GitRunner runner, string path, CancellationToken cancellationToken = default); internal static RepositoryOpenError Classify(string standardError); }` — `RefStorage` comes from `git config --local --get extensions.refStorage` (`reftable` → `Reftable`, unset → `Files`)

**`src/Darkraise/Git/Refs/GitRef.cs`** (Task 8)
- `public enum RefKind { LocalBranch, RemoteBranch, Tag, Other }`
- `public sealed record GitRef(string Name, RefKind Kind, string ShortName, string Target, string? PeeledTarget, string? SymbolicTarget) { string CommitTarget => PeeledTarget ?? Target; }`
- `public sealed record HeadState(string? Sha, string? Branch, bool IsDetached) { bool IsUnborn => Sha is null; }` — `Branch` is the short name (`main`)
- `public sealed record RefSnapshot(HeadState Head, IReadOnlyList<GitRef> Refs)` — refs sorted by `Name` (ordinal)

**`src/Darkraise/Git/Refs/RefStore.cs`** (Task 8)
- `public static class RefStore { static Task<RefSnapshot> ReadAsync(GitRunner runner, RepositoryLayout layout, CancellationToken cancellationToken = default); }` — file IO runs off the caller's thread and honours cancellation; a missing ref file is skipped, but any other IO error propagates; a missing or malformed HEAD throws `InvalidDataException`; an unexpected git exit code on the reftable path throws `GitCommandException`; a symbolic ref inherits its final target's peeled commit

**`src/Darkraise/Git/Log/NulRecordReader.cs`** (Task 9)
- `internal static class NulRecordReader { static IAsyncEnumerable<byte[]> ReadAsync(Stream stream, CancellationToken cancellationToken = default); }` — one array per NUL-terminated record; a final unterminated record is yielded; empty records are skipped

**`src/Darkraise/Git/Log/CommitInfo.cs`** (Task 10)
- `public sealed record GitSignature(string Name, string Email, DateTimeOffset When)`
- `public sealed record CommitInfo(string Sha, IReadOnlyList<string> Parents, GitSignature Author, GitSignature Committer, string Subject)`
- `public sealed record LogQuery(IReadOnlyList<string> Revisions, int? MaxCount = null) { static LogQuery AllRefs(RefSnapshot refs); }`

**`src/Darkraise/Git/Log/GitLog.cs`** (Task 10)
- `public static class GitLog { static IAsyncEnumerable<CommitInfo> ReadAsync(GitRunner runner, RepositoryLayout layout, LogQuery query, CancellationToken cancellationToken = default); }` — throws `GitCommandException` after the stream when git fails

**`src/Darkraise/Git/Log/CommitDetails.cs`** (Task 11)
- `public enum ChangeKind { Added, Modified, Deleted, Renamed, Copied, TypeChanged, Unmerged, Unknown }`
- `public sealed record FileChange(ChangeKind Kind, string Path, string? OldPath = null, int? Similarity = null)`
- `public sealed record CommitDetails(string Sha, string Message, IReadOnlyList<FileChange> Changes)`

**`src/Darkraise/Git/Log/GitCommitDetails.cs`** (Task 11)
- `public static class GitCommitDetails { static Task<CommitDetails> ReadAsync(GitRunner runner, RepositoryLayout layout, CommitInfo commit, CancellationToken cancellationToken = default); }` — changes are against the first parent (root commits against the empty tree)
- `internal static class NameStatusParser { static IReadOnlyList<FileChange> Parse(ReadOnlySpan<byte> output); }`

**`src/Darkraise/Git/Graph/GraphRow.cs`** (Task 12)
- `public enum GraphEdgeKind { PassThrough, Incoming, Outgoing }`
- `public readonly record struct GraphEdge(GraphEdgeKind Kind, int FromLane, int ToLane, int Color)`
- `public sealed record GraphRow(int Lane, int Color, IReadOnlyList<GraphEdge> Edges, int LaneCount)`

**`src/Darkraise/Git/Graph/LaneLayoutBuilder.cs`** (Task 12)
- `public sealed class LaneLayoutBuilder { GraphRow Add(string sha, IReadOnlyList<string> parents); static IReadOnlyList<GraphRow> Compute(IEnumerable<(string Sha, IReadOnlyList<string> Parents)> commits); }`
- Edge semantics per row: `PassThrough` spans the full row height in lane `FromLane == ToLane`; `Incoming` runs from the top of the row at `FromLane` to the commit dot at `ToLane`; `Outgoing` runs from the dot at `FromLane` to the bottom of the row at `ToLane`. Edges are ordered Incoming (by lane), PassThrough (by lane), Outgoing (first parent, then the others). `Color` is an unbounded integer; renderers take it modulo their palette.

## Assumptions (evidence)

- Git 2.53.0.windows.2 is installed at `/mingw64/bin/git` (`git --version`, run 2026-10-05).
- `git log -z --format=...` terminates every record with NUL, and an empty `--format` field such as `%P` on a root commit yields an empty line (probe, 2026-10-05).
- `git log --branches --remotes --tags` on a repository with no refs exits 0 with no output (probe, 2026-10-05). `LogQuery.AllRefs` still returns no revisions for that case.
- `rev-parse --path-format=absolute --absolute-git-dir --git-common-dir --is-bare-repository --show-object-format` prints one line per option with forward-slash absolute paths; `--show-toplevel` fails with exit 128 in a bare repository; a linked worktree reports its git dir as `<main>/.git/worktrees/<name>` and its common dir as `<main>/.git` (probe, 2026-10-05).
- A reftable repository has a `reftable/` directory and a placeholder `HEAD` containing `ref: refs/heads/.invalid` (probe, 2026-10-05), so `RefStore` reads HEAD through the CLI for reftable.
- `pack-refs --all` writes `# pack-refs with: peeled fully-peeled sorted`, `^<sha>` peel lines after annotated tags, and leaves symbolic refs such as `refs/remotes/origin/HEAD` loose (probe, 2026-10-05).
- `diff-tree -r -z --name-status -M <parent> <commit>` prints `R100\0old\0new\0`; with `--root --no-commit-id` a root commit prints `A\0path\0` (probe, 2026-10-05).
- `show -s --format=%B` ends with `\n\n` (probe, 2026-10-05); `GitCommitDetails` trims trailing newlines.
- `%TEMP%` (`C:\Users\quang\AppData\Local\Temp`) and its parents contain no `.git` (checked 2026-10-05), so "not a git repository" tests are reliable on this machine.
- Nothing in darkraise-framework consumes the old `Darkraise.Git` types outside `src/Darkraise/Git` (grep, 2026-10-05); `darkraise-modder` has no `Darkraise.Git` usage (Fable review grep, 2026-10-05). Task 15 re-checks both.
- `GitConfigFile` depends on `GitHelper.DefaultGitConfigScheme` (`src/Darkraise/Git/GitConfigFile.cs:33,43`) and `GitConsts` (`GitConfigFile.cs:61-136`); Task 14 moves the scheme so Task 15 can delete `GitHelper`.
- Core already uses `DllImport` against kernel32 (`src/Darkraise/Automation/Interop/NativeMethods.Kernel32.cs:7-30`); `JobObject` follows that style.
- `tools/test.sh` turns its first argument into `--filter FullyQualifiedName~<arg>` (`tools/test.sh:20,28`).
- Spec deviations, decided here: the askpass and operation-id variables are named `DARKRAISE_ASKPASS_PIPE` / `DARKRAISE_GIT_OPERATION_ID` because the engine is host-neutral (the spec's `SOURCED_*` names were product-level); isolated mode points `GIT_CONFIG_GLOBAL` at an empty file in the test home instead of `NUL`.
- Deferred to the spec's v0.3 "Commit loop" milestone, where their first consumers arrive: the command-log observer (spec 6.2 Services), the host askpass callback and operation-id correlation (spec 6.1 askpass bridge), and the commit-message (`-F -`) and long-pathspec (`--pathspec-from-file=- --pathspec-file-nul`) helpers (spec 6.1 Arguments). Each is additive to `GitRunnerOptions` / `GitInvocation`, so deferring them breaks no contract here. `GitConfigFile`'s `#`-comment and multi-value support is deferred for the same reason.
- Job Object assignment happens right after `Process.Start` returns, not atomically at creation (`PROC_THREAD_ATTRIBUTE_JOB_LIST` would mean replacing `System.Diagnostics.Process` with a hand-written `CreateProcess` plus pipes in core). The worst case is Git for Windows' `cmd\git.exe` launcher, whose first action is to start `mingw64\bin\git.exe`: if it won the race, the real git subtree would run outside the job. Measured 2026-10-05 with a file-based probe (create job, start `cmd\git.exe version`, assign, then read `TotalProcesses` from `JobObjectBasicAccountingInformation`): 300 of 300 runs had the launcher's child inside the job, 0 escaped. The residual race is accepted on that evidence. Task 5 also closes the two real failure modes: a command that exits before assignment no longer fails `Start`, and cancellation kills the tree by parent id (`Process.Kill(entireProcessTree: true)`) before terminating the job.
- Assumptions scored 12 (borderline) in review round 2, and the round cap was not reached. Decision: the round-2 findings are fixed in place, and the residual race above is accepted on the measured evidence, so no further round is run.
- A baseline of the full test suite on the starting commit is recorded in Task 1, so Task 15 can tell new failures from pre-existing ones without checking out `master` again.
- `plan-lint` may warn that the Execution line disputes the majority rule (3 of 15 tasks are heavy); the subagent mode follows the repository's standing rule quoted on the Execution line.
- Plan review round 1 (Codex, `gpt-6-astra / xhigh`): findings recorded in `.superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/plan-review-round-1.json`; all addressed except the atomic job assignment (partially, see above) and the three v0.3 deferrals above.

## Task index

1. Git executable discovery
2. Runner options and environment table
3. Job Object process-tree kill
4. Progress line parser
5. Git runner and process
6. Test environment helper
7. Repository layout resolution
8. Ref store
9. NUL record reader
10. Streaming commit log
11. Commit details
12. Lane layout
13. Graph benchmark
14. Self-contained GitConfigFile scheme and docs
15. Remove the old Git module

---

### Task 1: Git executable discovery

**Files:**
- Create: `src/Darkraise/Git/Execution/GitExecutable.cs`
- Test: `tests/Darkraise.Tests/Git/GitExecutableTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `GitExecutable` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Create the branch**

```bash
cd D:/Repositories/Personal/darkraise-framework
git status --short
git switch -c feat/git-engine-v0.1a master
```

Expected: `git status --short` prints nothing (clean tree); the switch succeeds. If the tree is not clean, stop and report.

- [ ] **Step 2: Record the test-suite baseline**

Run the full suite on the untouched starting commit and keep its log (`.superpowers/` is git-ignored). Give the command a 10-minute timeout. If it needs longer, run it as a background task and wait for it to finish. Do not start Step 3 until it has finished: a test file added mid-run breaks the baseline build, and parallel `tools/test.sh` runs kill each other's test hosts.

```bash
mkdir -p .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/baseline-test.log 2>&1
tail -5 .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/baseline-test.log
```

Expected: the log ends with the test summary. Any failures listed there are pre-existing; Task 15 compares against this file.

- [ ] **Step 3: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitExecutableTests.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitExecutableTests
{
    [Theory]
    [InlineData("git version 2.53.0.windows.2", 2, 53, 0)]
    [InlineData("git version 2.40.1\n", 2, 40, 1)]
    [InlineData("git version 2.45.0.rc1", 2, 45, 0)]
    public void ParseVersion_reads_major_minor_and_build(string output, int major, int minor, int build)
    {
        Assert.Equal(new Version(major, minor, build), GitExecutable.ParseVersion(output));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not git")]
    [InlineData("git version x.y")]
    public void ParseVersion_rejects_unexpected_output(string output)
    {
        Assert.Null(GitExecutable.ParseVersion(output));
    }

    [Fact]
    public void FindOnPath_returns_the_first_directory_containing_git_exe()
    {
        var root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        var empty = Path.Combine(root, "empty");
        var withGit = Path.Combine(root, "with git");
        Directory.CreateDirectory(empty);
        Directory.CreateDirectory(withGit);
        File.WriteAllText(Path.Combine(withGit, "git.exe"), string.Empty);
        try
        {
            var pathVariable = string.Join(Path.PathSeparator, empty, $"\"{withGit}\"");

            Assert.Equal(Path.Combine(withGit, "git.exe"), GitExecutable.FindOnPath(pathVariable));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindOnPath_returns_null_for_an_empty_path()
    {
        Assert.Null(GitExecutable.FindOnPath(string.Empty));
    }

    [Fact]
    public void Locate_honours_an_existing_override_and_rejects_a_missing_one()
    {
        var root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var custom = Path.Combine(root, "custom-git.exe");
        File.WriteAllText(custom, string.Empty);
        try
        {
            Assert.Equal(Path.GetFullPath(custom), GitExecutable.Locate(custom));
            Assert.Null(GitExecutable.Locate(custom + ".missing"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ResolveAsync_finds_the_installed_git()
    {
        var git = await GitExecutable.ResolveAsync();

        Assert.NotNull(git);
        Assert.True(File.Exists(git.Path));
        Assert.True(git.MeetsMinimum, $"git {git.Version} is below {GitExecutable.MinimumVersion}");
    }

    [Fact]
    public async Task ResolveAsync_honours_an_already_cancelled_token()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitExecutable.ResolveAsync(null, cancellation.Token));
    }

    [Fact]
    public async Task ResolveAsync_kills_a_probe_that_hangs()
    {
        var root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var hanging = Path.Combine(root, "hanging-git.cmd");
        var marker = Path.Combine(root, "marker");
        // Writes the marker about 3 seconds in, unless the probe's process tree is killed first.
        File.WriteAllText(hanging, "@ping -n 4 127.0.0.1 >nul & echo done> \"%~dp0marker\"\r\n");
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitExecutable.ResolveAsync(hanging, cancellation.Token));
            await Task.Delay(TimeSpan.FromSeconds(6));

            Assert.False(File.Exists(marker), "the cancelled probe kept running and wrote its marker");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ParseVersion_rejects_null()
    {
        Assert.Throws<ArgumentNullException>(() => GitExecutable.ParseVersion(null!));
    }
}
```

`ResolveAsync_kills_a_probe_that_hangs` fails if the kill is removed: the token stops the pipe reads either way, but only a killed `cmd.exe` never reaches the `echo` that writes the marker.

- [ ] **Step 4: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitExecutableTests`
Expected: build fails with CS0246 (`GitExecutable` could not be found).

- [ ] **Step 5: Write the implementation**

Create `src/Darkraise/Git/Execution/GitExecutable.cs`:

```csharp
using System.Diagnostics;
using System.Globalization;

namespace Darkraise.Git.Execution;

public sealed record GitExecutable(string Path, Version Version)
{
    public static readonly Version MinimumVersion = new(2, 40);

    public bool MeetsMinimum => Version >= MinimumVersion;

    public static async Task<GitExecutable?> ResolveAsync(
        string? overridePath = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = Locate(overridePath);
        if (path is null)
            return null;

        var startInfo = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("--version");

        using var process = Process.Start(startInfo);
        if (process is null)
            return null;

        string output;
        try
        {
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await error.ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Disposing a Process does not stop it; a cancelled or failed probe must not outlive this call.
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
            throw;
        }

        var version = ParseVersion(output);
        return version is null ? null : new GitExecutable(path, version);
    }

    public static string? Locate(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
            return File.Exists(overridePath) ? System.IO.Path.GetFullPath(overridePath) : null;

        return FindOnPath(Environment.GetEnvironmentVariable("PATH")) ?? FindInRegistry() ?? FindInProgramFiles();
    }

    public static Version? ParseVersion(string versionOutput)
    {
        ArgumentNullException.ThrowIfNull(versionOutput);

        const string prefix = "git version ";
        var text = versionOutput.Trim();
        if (!text.StartsWith(prefix, StringComparison.Ordinal))
            return null;

        var numbers = new List<int>(3);
        foreach (var part in text[prefix.Length..].Split('.'))
        {
            if (numbers.Count == 3 || !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                break;
            numbers.Add(number);
        }

        return numbers.Count switch
        {
            3 => new Version(numbers[0], numbers[1], numbers[2]),
            2 => new Version(numbers[0], numbers[1]),
            _ => null,
        };
    }

    internal static string? FindOnPath(string? pathVariable)
    {
        if (string.IsNullOrEmpty(pathVariable))
            return null;

        var entries = pathVariable.Split(
            System.IO.Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        foreach (var entry in entries)
        {
            var candidate = System.IO.Path.Combine(entry.Trim('"'), "git.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static string? FindInRegistry()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\GitForWindows");
        if (key?.GetValue("InstallPath") is not string installPath)
            return null;

        var candidate = System.IO.Path.Combine(installPath, "cmd", "git.exe");
        return File.Exists(candidate) ? candidate : null;
    }

    private static string? FindInProgramFiles()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root))
                continue;
            var candidate = System.IO.Path.Combine(root, "Git", "cmd", "git.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
```

- [ ] **Step 6: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitExecutableTests`
Expected: PASS, 13 tests (3 + 3 theory rows, 7 facts).

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitExecutable.cs tests/Darkraise.Tests/Git/GitExecutableTests.cs
git add src/Darkraise/Git/Execution/GitExecutable.cs tests/Darkraise.Tests/Git/GitExecutableTests.cs
git commit -m "feat(git): locate git and read its version"
```

---

### Task 2: Runner options and environment table

**Files:**
- Create: `src/Darkraise/Git/Execution/GitRunnerOptions.cs`
- Create: `src/Darkraise/Git/Execution/GitEnvironment.cs`
- Test: `tests/Darkraise.Tests/Git/GitEnvironmentTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `GitRunnerOptions`, `GitIsolation`, `GitEnvironment` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitEnvironmentTests.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitEnvironmentTests
{
    private static Dictionary<string, string?> Inherited() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = @"C:\tools",
            ["GIT_DIR"] = @"C:\elsewhere\.git",
            ["GIT_WORK_TREE"] = @"C:\elsewhere",
            ["GIT_INDEX_FILE"] = "index.other",
            ["GIT_NAMESPACE"] = "ns",
            ["GIT_OBJECT_DIRECTORY"] = @"C:\objects",
            ["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = @"C:\alt",
            ["GIT_COMMON_DIR"] = @"C:\common",
            ["LANGUAGE"] = "vi",
            ["GIT_OPTIONAL_LOCKS"] = "1",
        };

    [Fact]
    public void Apply_removes_repository_overrides_and_keeps_everything_else()
    {
        var environment = Inherited();

        GitEnvironment.Apply(environment, new GitRunnerOptions(), isRead: true, "op-1");

        foreach (
            var name in new[]
            {
                "GIT_DIR",
                "GIT_WORK_TREE",
                "GIT_INDEX_FILE",
                "GIT_NAMESPACE",
                "GIT_OBJECT_DIRECTORY",
                "GIT_ALTERNATE_OBJECT_DIRECTORIES",
                "GIT_COMMON_DIR",
                "LANGUAGE",
            }
        )
            Assert.False(environment.ContainsKey(name), name);
        Assert.Equal(@"C:\tools", environment["PATH"]);
    }

    [Fact]
    public void Apply_sets_the_baseline_variables()
    {
        var environment = Inherited();

        GitEnvironment.Apply(environment, new GitRunnerOptions(), isRead: true, "op-1");

        Assert.Equal("C.UTF-8", environment["LC_ALL"]);
        Assert.Equal("0", environment["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("true", environment["GIT_EDITOR"]);
        Assert.Equal("true", environment["GIT_SEQUENCE_EDITOR"]);
        Assert.Equal("op-1", environment[GitEnvironment.OperationIdVariable]);
    }

    [Fact]
    public void Reads_disable_optional_locks_and_writes_keep_the_inherited_value()
    {
        var read = Inherited();
        var write = Inherited();
        var writeWithoutValue = Inherited();
        writeWithoutValue.Remove("GIT_OPTIONAL_LOCKS");

        GitEnvironment.Apply(read, new GitRunnerOptions(), isRead: true, "op-1");
        GitEnvironment.Apply(write, new GitRunnerOptions(), isRead: false, "op-2");
        GitEnvironment.Apply(writeWithoutValue, new GitRunnerOptions(), isRead: false, "op-3");

        Assert.Equal("0", read["GIT_OPTIONAL_LOCKS"]);
        Assert.Equal("1", write["GIT_OPTIONAL_LOCKS"]);
        Assert.False(writeWithoutValue.ContainsKey("GIT_OPTIONAL_LOCKS"));
    }

    [Fact]
    public void Askpass_variables_are_set_only_when_configured()
    {
        var plain = Inherited();
        var bridged = Inherited();
        var options = new GitRunnerOptions { AskpassExecutable = @"C:\Apps\Host.exe", AskpassPipeName = "pipe-123" };

        GitEnvironment.Apply(plain, new GitRunnerOptions(), isRead: true, "op-1");
        GitEnvironment.Apply(bridged, options, isRead: true, "op-2");

        Assert.False(plain.ContainsKey("GIT_ASKPASS"));
        Assert.False(plain.ContainsKey("SSH_ASKPASS"));
        Assert.Equal(@"C:\Apps\Host.exe", bridged["GIT_ASKPASS"]);
        Assert.Equal(@"C:\Apps\Host.exe", bridged["SSH_ASKPASS"]);
        Assert.Equal("force", bridged["SSH_ASKPASS_REQUIRE"]);
        Assert.Equal("1", bridged["DISPLAY"]);
        Assert.Equal("pipe-123", bridged[GitEnvironment.AskpassPipeVariable]);
    }

    [Fact]
    public void Isolation_points_config_and_identity_at_the_test_home()
    {
        var environment = Inherited();
        var options = new GitRunnerOptions { Isolation = new GitIsolation(@"C:\temp\home") };

        GitEnvironment.Apply(environment, options, isRead: false, "op-1");

        Assert.Equal(@"C:\temp\home", environment["HOME"]);
        Assert.Equal(Path.Combine(@"C:\temp\home", ".gitconfig"), environment["GIT_CONFIG_GLOBAL"]);
        Assert.Equal("1", environment["GIT_CONFIG_NOSYSTEM"]);
        Assert.Equal("Darkraise Test", environment["GIT_AUTHOR_NAME"]);
        Assert.Equal("test@darkraise.invalid", environment["GIT_AUTHOR_EMAIL"]);
        Assert.Equal("Darkraise Test", environment["GIT_COMMITTER_NAME"]);
        Assert.Equal("test@darkraise.invalid", environment["GIT_COMMITTER_EMAIL"]);
    }

    [Fact]
    public void BuildArguments_prefixes_the_baseline_flags_for_reads()
    {
        var arguments = GitEnvironment.BuildArguments(["status"], isRead: true, isolation: null);

        Assert.Equal(
            new[]
            {
                "--no-pager",
                "-c",
                "core.quotepath=off",
                "-c",
                "color.ui=never",
                "-c",
                "i18n.logOutputEncoding=utf-8",
                "status",
            },
            arguments
        );
    }

    [Fact]
    public void BuildArguments_disables_auto_gc_for_writes()
    {
        var arguments = GitEnvironment.BuildArguments(["commit"], isRead: false, isolation: null);

        Assert.Equal(
            new[]
            {
                "--no-pager",
                "-c",
                "core.quotepath=off",
                "-c",
                "color.ui=never",
                "-c",
                "i18n.logOutputEncoding=utf-8",
                "-c",
                "gc.auto=0",
                "commit",
            },
            arguments
        );
    }

    [Fact]
    public void BuildArguments_adds_isolation_config_before_the_command()
    {
        var arguments = GitEnvironment.BuildArguments(["init"], isRead: true, new GitIsolation(@"C:\temp\home"));

        Assert.Equal(
            new[]
            {
                "--no-pager",
                "-c",
                "core.quotepath=off",
                "-c",
                "color.ui=never",
                "-c",
                "i18n.logOutputEncoding=utf-8",
                "-c",
                "core.autocrlf=false",
                "-c",
                "commit.gpgsign=false",
                "-c",
                "init.defaultBranch=main",
                "-c",
                "protocol.file.allow=always",
                "init",
            },
            arguments
        );
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitEnvironmentTests`
Expected: build fails with CS0246 (`GitRunnerOptions` / `GitEnvironment` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Execution/GitRunnerOptions.cs`:

```csharp
namespace Darkraise.Git.Execution;

public sealed class GitRunnerOptions
{
    public string? AskpassExecutable { get; init; }

    public string? AskpassPipeName { get; init; }

    public GitIsolation? Isolation { get; init; }
}

public sealed record GitIsolation(string HomeDirectory)
{
    public string UserName { get; init; } = "Darkraise Test";

    public string UserEmail { get; init; } = "test@darkraise.invalid";
}
```

Create `src/Darkraise/Git/Execution/GitEnvironment.cs`:

```csharp
namespace Darkraise.Git.Execution;

public static class GitEnvironment
{
    public const string AskpassPipeVariable = "DARKRAISE_ASKPASS_PIPE";
    public const string OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID";

    internal static readonly string[] RemovedVariables =
    [
        "GIT_DIR",
        "GIT_WORK_TREE",
        "GIT_INDEX_FILE",
        "GIT_NAMESPACE",
        "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES",
        "GIT_COMMON_DIR",
        "LANGUAGE",
    ];

    internal static void Apply(
        IDictionary<string, string?> environment,
        GitRunnerOptions options,
        bool isRead,
        string operationId
    )
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);

        foreach (var name in RemovedVariables)
            environment.Remove(name);

        // C.UTF-8 keeps git's messages in English while MSYS2 tools (ssh, gpg, hook shells) stay UTF-8 clean.
        environment["LC_ALL"] = "C.UTF-8";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        environment["GIT_EDITOR"] = "true";
        environment["GIT_SEQUENCE_EDITOR"] = "true";
        environment[OperationIdVariable] = operationId;

        // Reads must not refresh the index: that takes index.lock and races the host's own writes.
        // Writes keep whatever the user's environment says.
        if (isRead)
            environment["GIT_OPTIONAL_LOCKS"] = "0";

        if (options.AskpassExecutable is { } askpass)
        {
            environment["GIT_ASKPASS"] = askpass;
            environment["SSH_ASKPASS"] = askpass;
            environment["SSH_ASKPASS_REQUIRE"] = "force";
            environment["DISPLAY"] = "1";
            if (options.AskpassPipeName is { } pipe)
                environment[AskpassPipeVariable] = pipe;
        }

        if (options.Isolation is { } isolation)
        {
            environment["HOME"] = isolation.HomeDirectory;
            environment["GIT_CONFIG_GLOBAL"] = Path.Combine(isolation.HomeDirectory, ".gitconfig");
            environment["GIT_CONFIG_NOSYSTEM"] = "1";
            environment["GIT_AUTHOR_NAME"] = isolation.UserName;
            environment["GIT_AUTHOR_EMAIL"] = isolation.UserEmail;
            environment["GIT_COMMITTER_NAME"] = isolation.UserName;
            environment["GIT_COMMITTER_EMAIL"] = isolation.UserEmail;
        }
    }

    internal static IReadOnlyList<string> BuildArguments(
        IReadOnlyList<string> commandArguments,
        bool isRead,
        GitIsolation? isolation
    )
    {
        ArgumentNullException.ThrowIfNull(commandArguments);

        var arguments = new List<string>(commandArguments.Count + 16)
        {
            "--no-pager",
            "-c",
            "core.quotepath=off",
            "-c",
            "color.ui=never",
            "-c",
            "i18n.logOutputEncoding=utf-8",
        };

        if (!isRead)
        {
            arguments.Add("-c");
            arguments.Add("gc.auto=0");
        }

        if (isolation is not null)
        {
            arguments.AddRange(
                [
                    "-c",
                    "core.autocrlf=false",
                    "-c",
                    "commit.gpgsign=false",
                    "-c",
                    "init.defaultBranch=main",
                    "-c",
                    "protocol.file.allow=always",
                ]
            );
        }

        arguments.AddRange(commandArguments);
        return arguments;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitEnvironmentTests`
Expected: PASS, 8 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitEnvironment.cs tests/Darkraise.Tests/Git/GitEnvironmentTests.cs
git add src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitEnvironment.cs tests/Darkraise.Tests/Git/GitEnvironmentTests.cs
git commit -m "feat(git): define the runner environment table"
```

---

### Task 3: Job Object process-tree kill

**Files:**
- Create: `src/Darkraise/Git/Execution/JobObject.cs`
- Test: `tests/Darkraise.Tests/Git/JobObjectTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `JobObject` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/JobObjectTests.cs`:

```csharp
using System.Diagnostics;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class JobObjectTests
{
    private static Process StartLongCommand()
    {
        var startInfo = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        foreach (var argument in new[] { "/c", "ping", "-n", "30", "127.0.0.1" })
            startInfo.ArgumentList.Add(argument);
        return Process.Start(startInfo)!;
    }

    private static void KillIfRunning(Process process)
    {
        if (!process.HasExited)
            process.Kill(entireProcessTree: true);
    }

    [Fact]
    public void Terminate_ends_the_assigned_process()
    {
        using var job = new JobObject();
        using var process = StartLongCommand();
        try
        {
            job.Assign(process);

            job.Terminate();

            Assert.True(process.WaitForExit(5000));
        }
        finally
        {
            KillIfRunning(process);
        }
    }

    [Fact]
    public void Disposing_the_job_kills_processes_still_in_it()
    {
        using var process = StartLongCommand();
        try
        {
            var job = new JobObject();
            job.Assign(process);

            job.Dispose();

            Assert.True(process.WaitForExit(5000));
        }
        finally
        {
            KillIfRunning(process);
        }
    }

    [Fact]
    public void Terminate_after_dispose_does_nothing()
    {
        var job = new JobObject();
        job.Dispose();

        job.Terminate();
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.JobObjectTests`
Expected: build fails with CS0246 (`JobObject` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Execution/JobObject.cs`:

```csharp
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.Git.Execution;

// Closing the last handle kills every process still in the job, so a crashed host cannot leak git children.
internal sealed class JobObject : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    private nint _handle;

    public JobObject()
    {
        _handle = CreateJobObjectW(0, null);
        if (_handle == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        var info = new ExtendedLimitInformation
        {
            BasicLimitInformation = new BasicLimitInformation { LimitFlags = JobObjectLimitKillOnJobClose },
        };
        if (
            !SetInformationJobObject(
                _handle,
                JobObjectExtendedLimitInformation,
                ref info,
                (uint)Unsafe.SizeOf<ExtendedLimitInformation>()
            )
        )
        {
            var error = Marshal.GetLastWin32Error();
            CloseHandle(_handle);
            _handle = 0;
            throw new Win32Exception(error);
        }
    }

    public void Assign(System.Diagnostics.Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        ObjectDisposedException.ThrowIf(_handle == 0, this);

        if (!AssignProcessToJobObject(_handle, process.Handle))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Terminate()
    {
        var handle = Volatile.Read(ref _handle);
        if (handle != 0)
            TerminateJobObject(handle, 1);
    }

    public void Dispose()
    {
        var handle = Interlocked.Exchange(ref _handle, 0);
        if (handle != 0)
            CloseHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateJobObjectW(nint jobAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        nint job,
        int infoClass,
        ref ExtendedLimitInformation info,
        uint length
    );

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(nint job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.JobObjectTests`
Expected: PASS, 3 tests.

- [ ] **Step 5: Confirm no IL or AOT warnings were introduced**

Run: `tools/build.sh --warnings src/Darkraise/Darkraise.csproj`
Expected: build succeeds; no listed warning mentions `JobObject.cs`.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/JobObject.cs tests/Darkraise.Tests/Git/JobObjectTests.cs
git add src/Darkraise/Git/Execution/JobObject.cs tests/Darkraise.Tests/Git/JobObjectTests.cs
git commit -m "feat(git): kill process trees through a job object"
```

---

### Task 4: Progress line parser

**Files:**
- Create: `src/Darkraise/Git/Execution/GitProgress.cs`
- Test: `tests/Darkraise.Tests/Git/GitProgressParserTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `GitProgress`, `GitProgressParser` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitProgressParserTests.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitProgressParserTests
{
    [Theory]
    [InlineData("Receiving objects:  45% (450/1000), 1.20 MiB | 2.00 MiB/s", "Receiving objects", 45)]
    [InlineData("remote: Counting objects: 100% (3/3), done.", "Counting objects", 100)]
    [InlineData("Resolving deltas: 100% (2/2), done.", "Resolving deltas", 100)]
    [InlineData("Writing objects:   7% (1/14)", "Writing objects", 7)]
    public void TryParse_reads_phase_and_percent(string line, string phase, int percent)
    {
        Assert.True(GitProgressParser.TryParse(line, out var progress));
        Assert.Equal(phase, progress.Phase);
        Assert.Equal(percent, progress.Percent);
        Assert.Equal(line, progress.Line);
    }

    [Theory]
    [InlineData("Cloning into 'repo'...")]
    [InlineData("fatal: repository not found")]
    [InlineData("")]
    public void TryParse_ignores_lines_without_a_percentage(string line)
    {
        Assert.False(GitProgressParser.TryParse(line, out var progress));
        Assert.Null(progress);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitProgressParserTests`
Expected: build fails with CS0103/CS0246 (`GitProgressParser` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Execution/GitProgress.cs`:

```csharp
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Darkraise.Git.Execution;

public sealed record GitProgress(string Phase, int? Percent, string Line);

internal static partial class GitProgressParser
{
    [GeneratedRegex(@"^(?:remote:\s*)?(?<phase>[A-Za-z][A-Za-z ]*?):\s+(?<percent>\d{1,3})%")]
    private static partial Regex PercentPattern();

    internal static bool TryParse(string line, [NotNullWhen(true)] out GitProgress? progress)
    {
        var match = PercentPattern().Match(line);
        if (!match.Success)
        {
            progress = null;
            return false;
        }

        var percent = int.Parse(match.Groups["percent"].Value, CultureInfo.InvariantCulture);
        progress = new GitProgress(match.Groups["phase"].Value, percent, line);
        return true;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitProgressParserTests`
Expected: PASS, 7 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitProgress.cs tests/Darkraise.Tests/Git/GitProgressParserTests.cs
git add src/Darkraise/Git/Execution/GitProgress.cs tests/Darkraise.Tests/Git/GitProgressParserTests.cs
git commit -m "feat(git): parse git progress lines"
```

---

### Task 5: Git runner and process

**Files:**
- Create: `src/Darkraise/Git/Execution/GitInvocation.cs`
- Create: `src/Darkraise/Git/Execution/GitRunner.cs`
- Test: `tests/Darkraise.Tests/Git/GitRunnerTests.cs`

**Interfaces:**
- Consumes: `GitExecutable` (Task 1), `GitRunnerOptions`, `GitIsolation`, `GitEnvironment` (Task 2), `JobObject` (Task 3), `GitProgress`, `GitProgressParser` (Task 4)
- Produces: `GitInvocation`, `GitRunResult`, `GitCommandException`, `GitRunner`, `GitProcess` (Contracts)

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitRunnerTests.cs`:

```csharp
using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "darkraise-git-tests",
        Guid.NewGuid().ToString("N")
    );
    private readonly GitRunner _runner;

    public GitRunnerTests()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, ".gitconfig"), string.Empty);
        var git =
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("Git for Windows 2.40+ is required to run these tests.");
        _runner = new GitRunner(git, new GitRunnerOptions { Isolation = new GitIsolation(home) });
    }

    private async Task<string> NewRepositoryAsync()
    {
        var path = Path.Combine(_root, "repo");
        Directory.CreateDirectory(path);
        var init = await _runner.RunAsync(new GitInvocation(path, ["init", "-q"]) { IsRead = false });
        Assert.True(init.Success, init.StandardError);
        return path;
    }

    [Fact]
    public async Task RunAsync_captures_standard_output_and_the_full_argument_list()
    {
        var result = await _runner.RunAsync(new GitInvocation(_root, ["version"]));

        Assert.True(result.Success, result.StandardError);
        Assert.StartsWith("git version", result.OutputText);
        Assert.Equal("--no-pager", result.Arguments[0]);
        Assert.Equal("version", result.Arguments[^1]);
    }

    [Fact]
    public async Task RunAsync_feeds_standard_input()
    {
        var invocation = new GitInvocation(_root, ["hash-object", "--stdin"]) { StandardInput = "hello\n"u8.ToArray() };

        var result = await _runner.RunAsync(invocation);

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", result.OutputText.Trim());
    }

    [Fact]
    public async Task RunAsync_returns_output_bytes_unchanged()
    {
        var repository = await NewRepositoryAsync();
        byte[] content = [0x00, 0xFF, 0x0D, 0x0A, 0x41, 0x0A];

        var write = await _runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"]) { IsRead = false, StandardInput = content }
        );
        Assert.True(write.Success, write.StandardError);
        var read = await _runner.RunAsync(new GitInvocation(repository, ["cat-file", "blob", write.OutputText.Trim()]));

        Assert.True(read.Success, read.StandardError);
        Assert.Equal(content, read.StandardOutput);
    }

    [Fact]
    public async Task Errors_are_reported_in_english()
    {
        var plain = Path.Combine(_root, "plain");
        Directory.CreateDirectory(plain);

        var result = await _runner.RunAsync(new GitInvocation(plain, ["rev-parse", "--git-dir"]));

        Assert.False(result.Success);
        Assert.Contains("not a git repository", result.StandardError);
    }

    [Fact]
    public async Task The_editor_is_disabled()
    {
        var repository = await NewRepositoryAsync();

        var result = await _runner.RunAsync(new GitInvocation(repository, ["var", "GIT_EDITOR"]));

        Assert.Equal("true", result.OutputText.Trim());
    }

    // sleep starts first, then the alias prints "ready", so a grandchild is running before the test acts.
    // sleep holds stdout and stderr open for 30 seconds; Completion cannot finish before stderr closes, so a
    // fast Completion proves the whole tree died.
    private static GitInvocation SlowAlias(string repository) =>
        new(repository, ["-c", "alias.slow=!sleep 30 & echo ready; wait", "slow"]);

    private static async Task WaitForReadyAsync(GitProcess process)
    {
        var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
        Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Cancellation_kills_the_whole_process_tree()
    {
        var repository = await NewRepositoryAsync();
        using var cancellation = new CancellationTokenSource();
        await using var process = _runner.Start(SlowAlias(repository), cancellation.Token);
        await WaitForReadyAsync(process);
        var stopwatch = Stopwatch.StartNew();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task Disposing_a_started_process_stops_its_tree()
    {
        var repository = await NewRepositoryAsync();
        var process = _runner.Start(SlowAlias(repository));
        try
        {
            await WaitForReadyAsync(process);
            var stopwatch = Stopwatch.StartNew();

            await process.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(process.Completion.IsCompleted);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
        }
        finally
        {
            // Second disposal is a no-op on success; on an assertion failure it still tears the tree down.
            await process.DisposeAsync();
        }
    }

    private sealed class ThrowingProgress : IProgress<GitProgress>
    {
        public void Report(GitProgress value) => throw new InvalidOperationException("observer failed");
    }

    [Fact]
    public async Task A_throwing_progress_observer_does_not_stall_git()
    {
        var repository = await NewRepositoryAsync();
        // ~100 KB of progress lines: far more than a pipe buffer, so git blocks if stderr stops draining.
        var invocation = new GitInvocation(
            repository,
            [
                "-c",
                "alias.noisy=!i=0; while [ $i -lt 3000 ]; do echo \"Receiving objects:  50% ($i/3000)\" >&2; i=$((i+1)); done",
                "noisy",
            ]
        )
        {
            Progress = new ThrowingProgress(),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _runner.RunAsync(invocation).WaitAsync(TimeSpan.FromSeconds(30))
        );

        Assert.Equal("observer failed", error.Message);
    }

    [Fact]
    public async Task Start_streams_standard_output()
    {
        await using var process = _runner.Start(new GitInvocation(_root, ["version"]));
        using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);

        var text = await reader.ReadToEndAsync();
        var result = await process.Completion;

        Assert.True(result.Success, result.StandardError);
        Assert.StartsWith("git version", text);
        Assert.Empty(result.StandardOutput);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
            return;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitRunnerTests`
Expected: build fails with CS0246 (`GitRunner` / `GitInvocation` could not be found).

- [ ] **Step 3: Write the result and invocation types**

Create `src/Darkraise/Git/Execution/GitInvocation.cs`:

```csharp
using System.Text;

namespace Darkraise.Git.Execution;

public sealed record GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments)
{
    public bool IsRead { get; init; } = true;

    public ReadOnlyMemory<byte>? StandardInput { get; init; }

    public IProgress<GitProgress>? Progress { get; init; }
}

public sealed record GitRunResult(
    IReadOnlyList<string> Arguments,
    int ExitCode,
    byte[] StandardOutput,
    string StandardError,
    TimeSpan Duration
)
{
    public bool Success => ExitCode == 0;

    public string OutputText => Encoding.UTF8.GetString(StandardOutput);
}

public sealed class GitCommandException(GitRunResult result)
    : Exception(
        $"git {string.Join(' ', result.Arguments)} failed with exit code {result.ExitCode}: {result.StandardError.Trim()}"
    )
{
    public GitRunResult Result { get; } = result;
}
```

- [ ] **Step 4: Write the runner and process**

Create `src/Darkraise/Git/Execution/GitRunner.cs`:

```csharp
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Darkraise.Git.Execution;

public sealed class GitRunner(GitExecutable git, GitRunnerOptions? options = null)
{
    public GitExecutable Git { get; } = git ?? throw new ArgumentNullException(nameof(git));

    public GitRunnerOptions Options { get; } = options ?? new GitRunnerOptions();

    public GitProcess Start(GitInvocation invocation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        var arguments = GitEnvironment.BuildArguments(invocation.Arguments, invocation.IsRead, Options.Isolation);
        var startInfo = new ProcessStartInfo(Git.Path)
        {
            WorkingDirectory = invocation.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, Guid.NewGuid().ToString("N"));

        return GitProcess.Start(startInfo, arguments, invocation, cancellationToken);
    }

    public async Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default)
    {
        var process = Start(invocation, cancellationToken);
        await using (process.ConfigureAwait(false))
        {
            using var output = new MemoryStream();
            var copy = process.StandardOutput.CopyToAsync(output, cancellationToken);
            var result = await process.Completion.ConfigureAwait(false);
            await copy.ConfigureAwait(false);
            return result with { StandardOutput = output.ToArray() };
        }
    }
}

public sealed class GitProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly JobObject _job;
    private readonly IReadOnlyList<string> _arguments;
    private readonly CancellationTokenRegistration _cancellation;

    private GitProcess(
        Process process,
        JobObject job,
        IReadOnlyList<string> arguments,
        GitInvocation invocation,
        CancellationToken cancellationToken
    )
    {
        _process = process;
        _job = job;
        _arguments = arguments;
        StandardOutput = process.StandardOutput.BaseStream;
        _cancellation = cancellationToken.Register(static state => ((GitProcess)state!).Terminate(), this);
        Completion = CompleteAsync(invocation, cancellationToken);
    }

    public Stream StandardOutput { get; }

    public Task<GitRunResult> Completion { get; }

    internal static GitProcess Start(
        ProcessStartInfo startInfo,
        IReadOnlyList<string> arguments,
        GitInvocation invocation,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var job = new JobObject();
        var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch
        {
            job.Dispose();
            process.Dispose();
            throw;
        }

        // Assignment follows Start rather than happening atomically at creation; a child started in that gap
        // would run outside the job. Measured as unreachable even for the cmd\git.exe launcher, and Terminate()
        // also kills by parent id.
        try
        {
            job.Assign(process);
        }
        catch (Win32Exception) when (process.HasExited)
        {
            // A command that already finished has nothing left to contain.
        }
        catch
        {
            KillTree(process);
            job.Dispose();
            process.Dispose();
            throw;
        }

        return new GitProcess(process, job, arguments, invocation, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        _cancellation.Dispose();
        try
        {
            if (!Completion.IsCompleted)
                Terminate();
            await Completion.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Completion's outcome (cancellation, an observer failure) belongs to whoever awaits it;
            // disposal only releases resources and must not throw.
        }
        finally
        {
            _job.Dispose();
            _process.Dispose();
        }
    }

    private void Terminate()
    {
        KillTree(_process);
        _job.Terminate();
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        catch (Win32Exception)
        {
            // Exiting while being killed; the job terminate that follows covers the rest.
        }
        catch (AggregateException)
        {
            // Some descendants could not be killed; the job terminate that follows covers them.
        }
    }

    private async Task<GitRunResult> CompleteAsync(GitInvocation invocation, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        // Anonymous pipes are synchronous handles, so these loops run on the thread pool rather than
        // inside the constructor, where a full pipe would block Start().
        var input = Task.Run(() => WriteInputAsync(invocation.StandardInput));
        var error = Task.Run(() => ReadErrorAsync(invocation.Progress));

        await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        var standardError = await error.ConfigureAwait(false);
        await input.ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, stopwatch.Elapsed);
    }

    private async Task WriteInputAsync(ReadOnlyMemory<byte>? input)
    {
        var stream = _process.StandardInput.BaseStream;
        try
        {
            if (input is { IsEmpty: false } bytes)
                await stream.WriteAsync(bytes).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // git exited before consuming its input; its exit code reports why.
        }
        finally
        {
            try
            {
                _process.StandardInput.Close();
            }
            catch (IOException)
            {
                // Same broken pipe as above.
            }
        }
    }

    private async Task<string> ReadErrorAsync(IProgress<GitProgress>? progress)
    {
        var all = new StringBuilder();
        var line = new StringBuilder();
        var buffer = new char[1024];
        Exception? observerFailure = null;
        int read;
        while ((read = await _process.StandardError.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                var character = buffer[i];
                all.Append(character);
                if (character is '\r' or '\n')
                    FlushLine();
                else
                    line.Append(character);
            }
        }

        FlushLine();
        if (observerFailure is not null)
            ExceptionDispatchInfo.Throw(observerFailure);
        return all.ToString();

        void FlushLine()
        {
            if (line.Length == 0)
                return;
            var text = line.ToString();
            line.Clear();
            if (progress is null || observerFailure is not null || !GitProgressParser.TryParse(text, out var parsed))
                return;

            // A failing observer must not stop the drain, or git blocks on a full stderr pipe; the failure
            // surfaces from Completion once git has exited.
            try
            {
                progress.Report(parsed);
            }
            catch (Exception exception)
            {
                observerFailure = exception;
            }
        }
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitRunnerTests`
Expected: PASS, 9 tests. `Cancellation_kills_the_whole_process_tree` and `Disposing_a_started_process_stops_its_tree` finishing in under 10 seconds is the proof that `sh.exe` and `sleep.exe` died with git: without the tree kill, `sleep` keeps the stderr pipe open for 30 seconds and `Completion` cannot finish.

- [ ] **Step 6: Run every Git test so far**

Run: `tools/test.sh Darkraise.Tests.Git`
Expected: PASS, 40 tests (13 + 8 + 3 + 7 + 9).

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitInvocation.cs src/Darkraise/Git/Execution/GitRunner.cs tests/Darkraise.Tests/Git/GitRunnerTests.cs
git add src/Darkraise/Git/Execution/GitInvocation.cs src/Darkraise/Git/Execution/GitRunner.cs tests/Darkraise.Tests/Git/GitRunnerTests.cs
git commit -m "feat(git): run git with argv, stdin and tree kill"
```

---

### Task 6: Test environment helper

**Files:**
- Create: `tests/Darkraise.Tests/Git/GitTestEnvironment.cs`
- Test: `tests/Darkraise.Tests/Git/GitTestEnvironmentTests.cs`

**Interfaces:**
- Consumes: `GitExecutable`, `GitRunner`, `GitRunnerOptions`, `GitIsolation`, `GitInvocation` (Contracts)
- Produces: `GitTestEnvironment` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitTestEnvironmentTests.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitTestEnvironmentTests
{
    [Fact]
    public async Task CommitFileAsync_returns_the_new_head_with_the_isolated_identity()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");

        var sha = await environment.CommitFileAsync(repository, "docs/readme.md", "hello", "first");

        Assert.Matches("^[0-9a-f]{40}$", sha);
        Assert.Equal("Darkraise Test", await environment.GitAsync(repository, "log", "-1", "--format=%an"));
        Assert.Equal("main", await environment.GitAsync(repository, "branch", "--show-current"));
    }

    [Fact]
    public async Task GitAsync_throws_with_the_error_text()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            environment.GitAsync(repository, "rev-parse", "--verify", "no-such-ref")
        );

        Assert.Contains("fatal: Needed a single revision", error.Message);
    }

    [Fact]
    public async Task The_owner_global_config_is_not_read()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");

        var result = await environment.Runner.RunAsync(
            new GitInvocation(repository, ["config", "--global", "--get", "user.name"])
        );

        Assert.Equal(1, result.ExitCode);
    }

    [Fact]
    public async Task Dispose_removes_the_root_including_read_only_objects()
    {
        var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");
        await environment.CommitFileAsync(repository, "a.txt", "a", "first");

        environment.Dispose();

        Assert.False(Directory.Exists(environment.Root));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitTestEnvironmentTests`
Expected: build fails with CS0246 (`GitTestEnvironment` could not be found).

- [ ] **Step 3: Write the implementation**

Create `tests/Darkraise.Tests/Git/GitTestEnvironment.cs`:

```csharp
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

internal sealed class GitTestEnvironment : IDisposable
{
    private static readonly Version RequiredVersion = new(2, 45);

    // The tests create reftable repositories, which need git 2.45 even though the engine supports 2.40.
    private static readonly Lazy<GitExecutable> Git = new(() =>
    {
        var git =
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("Git for Windows is required to run the Git tests.");
        if (git.Version < RequiredVersion)
            throw new InvalidOperationException($"The Git tests need git {RequiredVersion}+; found {git.Version}.");
        return git;
    });

    public GitTestEnvironment()
    {
        Root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
        Home = Path.Combine(Root, "home");
        Directory.CreateDirectory(Home);
        File.WriteAllText(Path.Combine(Home, ".gitconfig"), string.Empty);
        Runner = new GitRunner(Git.Value, new GitRunnerOptions { Isolation = new GitIsolation(Home) });
    }

    public string Root { get; }

    public string Home { get; }

    public GitRunner Runner { get; }

    public string CreateDirectory(string relativePath)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(path);
        return path;
    }

    public async Task<string> GitAsync(string workingDirectory, params string[] arguments)
    {
        var result = await Runner.RunAsync(new GitInvocation(workingDirectory, arguments) { IsRead = false });
        if (!result.Success)
        {
            throw new InvalidOperationException(
                $"git {string.Join(' ', arguments)} failed ({result.ExitCode}): {result.StandardError}"
            );
        }

        return result.OutputText.TrimEnd('\n');
    }

    public async Task<string> InitRepositoryAsync(string name, params string[] initArguments)
    {
        var path = CreateDirectory(name);
        await GitAsync(path, ["init", "-q", .. initArguments]);
        return path;
    }

    public async Task<string> CommitFileAsync(
        string repository,
        string relativePath,
        string content,
        string message,
        params string[] commitArguments
    )
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, content, new UTF8Encoding(false));
        await GitAsync(repository, "add", "--", relativePath);
        await GitAsync(repository, ["commit", "-q", "-m", message, .. commitArguments]);
        return await GitAsync(repository, "rev-parse", "HEAD");
    }

    public void Dispose() => DeleteDirectory(Root);

    internal static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        // git writes object files read-only, and Directory.Delete refuses read-only files.
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(path, recursive: true);
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitTestEnvironmentTests`
Expected: PASS, 4 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/GitTestEnvironment.cs tests/Darkraise.Tests/Git/GitTestEnvironmentTests.cs
git add tests/Darkraise.Tests/Git/GitTestEnvironment.cs tests/Darkraise.Tests/Git/GitTestEnvironmentTests.cs
git commit -m "test(git): add an isolated git test environment"
```

---

### Task 7: Repository layout resolution

**Files:**
- Create: `src/Darkraise/Git/Layout/RepositoryLayout.cs`
- Create: `src/Darkraise/Git/Layout/RepositoryLocator.cs`
- Test: `tests/Darkraise.Tests/Git/RepositoryLocatorTests.cs`

**Interfaces:**
- Consumes: `GitRunner`, `GitInvocation`, `GitRunResult` (Task 5); `GitTestEnvironment` (Task 6)
- Produces: `ObjectFormat`, `RefStorage`, `RepositoryLayout`, `RepositoryOpenError`, `RepositoryOpenResult`, `RepositoryLocator` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/RepositoryLocatorTests.cs`:

```csharp
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class RepositoryLocatorTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // %TEMP% may be reported in 8.3 form while git reports long paths, so compare the part under Root.
    private static void AssertPathEndsWith(string? actual, params string[] segments)
    {
        Assert.NotNull(actual);
        Assert.EndsWith(Path.Combine(segments), actual, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<RepositoryLayout> OpenAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, $"{result.Error}: {result.Message}");
        return result.Layout;
    }

    [Fact]
    public async Task A_normal_repository_resolves_from_its_root_and_from_a_subdirectory()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "src/a.txt", "a", "first");

        var fromRoot = await OpenAsync(repository);
        var fromSubdirectory = await OpenAsync(Path.Combine(repository, "src"));

        AssertPathEndsWith(fromRoot.WorkTree, "repo");
        AssertPathEndsWith(fromRoot.GitDir, "repo", ".git");
        Assert.Equal(fromRoot.GitDir, fromRoot.CommonDir);
        Assert.False(fromRoot.IsBare);
        Assert.False(fromRoot.IsLinkedWorktree);
        Assert.False(fromRoot.IsSubmodule);
        Assert.Equal(ObjectFormat.Sha1, fromRoot.ObjectFormat);
        Assert.Equal(RefStorage.Files, fromRoot.RefStorage);
        Assert.Equal(fromRoot.WorkTree, fromRoot.CommandDirectory);
        Assert.Equal(fromRoot, fromSubdirectory);
    }

    [Fact]
    public async Task A_bare_repository_has_no_work_tree()
    {
        var repository = await _environment.InitRepositoryAsync("bare.git", "--bare");

        var layout = await OpenAsync(repository);

        Assert.True(layout.IsBare);
        Assert.Null(layout.WorkTree);
        AssertPathEndsWith(layout.GitDir, "bare.git");
        Assert.Equal(layout.GitDir, layout.CommandDirectory);
    }

    [Fact]
    public async Task A_linked_worktree_points_at_the_main_common_dir()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "worktree", "add", "-q", Path.Combine(_environment.Root, "wt"), "-b", "wt");

        var layout = await OpenAsync(Path.Combine(_environment.Root, "wt"));

        Assert.True(layout.IsLinkedWorktree);
        AssertPathEndsWith(layout.WorkTree, "wt");
        AssertPathEndsWith(layout.GitDir, "repo", ".git", "worktrees", "wt");
        AssertPathEndsWith(layout.CommonDir, "repo", ".git");
    }

    [Fact]
    public async Task A_submodule_reports_its_modules_git_dir()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib", "library");
        var super = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(super, "app.txt", "app", "app");
        await _environment.GitAsync(super, "submodule", "add", "-q", library, "mod");

        var layout = await OpenAsync(Path.Combine(super, "mod"));

        Assert.True(layout.IsSubmodule);
        Assert.False(layout.IsLinkedWorktree);
        AssertPathEndsWith(layout.WorkTree, "super", "mod");
        AssertPathEndsWith(layout.GitDir, "super", ".git", "modules", "mod");
    }

    [Fact]
    public async Task Object_format_and_ref_storage_are_detected()
    {
        var sha256 = await _environment.InitRepositoryAsync("sha256", "--object-format=sha256");
        var reftable = await _environment.InitRepositoryAsync("reftable", "--ref-format=reftable");

        Assert.Equal(ObjectFormat.Sha256, (await OpenAsync(sha256)).ObjectFormat);
        Assert.Equal(RefStorage.Reftable, (await OpenAsync(reftable)).RefStorage);
    }

    [Fact]
    public async Task A_stray_reftable_directory_does_not_change_ref_storage()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        Directory.CreateDirectory(Path.Combine(repository, ".git", "reftable"));

        Assert.Equal(RefStorage.Files, (await OpenAsync(repository)).RefStorage);
    }

    [Fact]
    public async Task Missing_and_plain_directories_are_reported()
    {
        var plain = _environment.CreateDirectory("plain");

        var missing = await RepositoryLocator.OpenAsync(_environment.Runner, Path.Combine(_environment.Root, "nope"));
        var notRepository = await RepositoryLocator.OpenAsync(_environment.Runner, plain);

        Assert.Equal(RepositoryOpenError.NotFound, missing.Error);
        Assert.False(missing.Success);
        Assert.Equal(RepositoryOpenError.NotARepository, notRepository.Error);
        Assert.Contains("not a git repository", notRepository.Message);
    }

    [Theory]
    [InlineData("fatal: detected dubious ownership in repository at 'D:/share/repo'", RepositoryOpenError.DubiousOwnership)]
    [InlineData("fatal: not a git repository (or any of the parent directories): .git", RepositoryOpenError.NotARepository)]
    [InlineData("fatal: something else", RepositoryOpenError.GitFailed)]
    public void Classify_maps_git_errors(string standardError, RepositoryOpenError expected)
    {
        Assert.Equal(expected, RepositoryLocator.Classify(standardError));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.RepositoryLocatorTests`
Expected: build fails with CS0246 (`RepositoryLocator` could not be found).

- [ ] **Step 3: Write the layout types**

Create `src/Darkraise/Git/Layout/RepositoryLayout.cs`:

```csharp
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Git.Layout;

public enum ObjectFormat
{
    Sha1,
    Sha256,
}

public enum RefStorage
{
    Files,
    Reftable,
}

public sealed record RepositoryLayout(
    string? WorkTree,
    string GitDir,
    string CommonDir,
    bool IsBare,
    bool IsLinkedWorktree,
    bool IsSubmodule,
    ObjectFormat ObjectFormat,
    RefStorage RefStorage
)
{
    public string CommandDirectory => WorkTree ?? GitDir;
}

public enum RepositoryOpenError
{
    None,
    NotFound,
    NotARepository,
    DubiousOwnership,
    GitFailed,
}

public sealed record RepositoryOpenResult(RepositoryLayout? Layout, RepositoryOpenError Error, string? Message)
{
    [MemberNotNullWhen(true, nameof(Layout))]
    public bool Success => Layout is not null;
}
```

- [ ] **Step 4: Write the locator**

Create `src/Darkraise/Git/Layout/RepositoryLocator.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Git.Layout;

public static class RepositoryLocator
{
    public static async Task<RepositoryOpenResult> OpenAsync(
        GitRunner runner,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(path);

        if (!Directory.Exists(path))
            return new RepositoryOpenResult(null, RepositoryOpenError.NotFound, $"Directory not found: {path}");

        var probe = await runner
            .RunAsync(
                new GitInvocation(
                    path,
                    [
                        "rev-parse",
                        "--path-format=absolute",
                        "--absolute-git-dir",
                        "--git-common-dir",
                        "--is-bare-repository",
                        "--show-object-format",
                        "--show-superproject-working-tree",
                    ]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!probe.Success)
            return Failure(probe);

        var lines = probe.OutputText.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        if (lines.Length < 4)
        {
            return new RepositoryOpenResult(
                null,
                RepositoryOpenError.GitFailed,
                $"Unexpected rev-parse output: {probe.OutputText}"
            );
        }

        var gitDir = NormalizePath(lines[0]);
        var commonDir = NormalizePath(lines[1]);
        var isBare = lines[2] == "true";
        var objectFormat = lines[3] == "sha256" ? ObjectFormat.Sha256 : ObjectFormat.Sha1;
        var isSubmodule = lines.Length > 4;

        string? workTree = null;
        if (!isBare)
        {
            var top = await runner
                .RunAsync(new GitInvocation(path, ["rev-parse", "--show-toplevel"]), cancellationToken)
                .ConfigureAwait(false);
            if (!top.Success)
                return Failure(top);
            workTree = NormalizePath(top.OutputText.Trim());
        }

        // extensions.refStorage is git's own record of the backend; a directory named reftable is not proof.
        var refFormat = await runner
            .RunAsync(new GitInvocation(path, ["config", "--local", "--get", "extensions.refStorage"]), cancellationToken)
            .ConfigureAwait(false);
        if (refFormat.ExitCode is not (0 or 1))
            return Failure(refFormat);
        var refStorage = refFormat.Success && refFormat.OutputText.Trim() == "reftable"
            ? RefStorage.Reftable
            : RefStorage.Files;
        var isLinkedWorktree = !string.Equals(gitDir, commonDir, StringComparison.OrdinalIgnoreCase);

        var layout = new RepositoryLayout(
            workTree,
            gitDir,
            commonDir,
            isBare,
            isLinkedWorktree,
            isSubmodule,
            objectFormat,
            refStorage
        );
        return new RepositoryOpenResult(layout, RepositoryOpenError.None, null);
    }

    internal static RepositoryOpenError Classify(string standardError)
    {
        if (standardError.Contains("dubious ownership", StringComparison.OrdinalIgnoreCase))
            return RepositoryOpenError.DubiousOwnership;
        if (standardError.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
            return RepositoryOpenError.NotARepository;
        return RepositoryOpenError.GitFailed;
    }

    private static RepositoryOpenResult Failure(GitRunResult result) =>
        new(null, Classify(result.StandardError), result.StandardError.Trim());

    private static string NormalizePath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.RepositoryLocatorTests`
Expected: PASS, 10 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Layout/RepositoryLayout.cs src/Darkraise/Git/Layout/RepositoryLocator.cs tests/Darkraise.Tests/Git/RepositoryLocatorTests.cs
git add src/Darkraise/Git/Layout tests/Darkraise.Tests/Git/RepositoryLocatorTests.cs
git commit -m "feat(git): resolve repository layout once per open"
```

---

### Task 8: Ref store

**Files:**
- Create: `src/Darkraise/Git/Refs/GitRef.cs`
- Create: `src/Darkraise/Git/Refs/RefStore.cs`
- Test: `tests/Darkraise.Tests/Git/RefStoreTests.cs`

**Interfaces:**
- Consumes: `GitRunner`, `GitInvocation`, `GitCommandException` (Task 5); `GitTestEnvironment` (Task 6); `RepositoryLayout`, `RefStorage`, `RepositoryLocator` (Task 7)
- Produces: `RefKind`, `GitRef`, `HeadState`, `RefSnapshot`, `RefStore` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/RefStoreTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

public sealed class RefStoreTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // main: c1 - c2 (HEAD), feature at c1, v1 lightweight and v2 annotated at c2,
    // refs/remotes/origin/main at c2, refs/remotes/origin/HEAD -> origin/main.
    private async Task<string> BuildRepositoryAsync(string name = "repo", params string[] initArguments)
    {
        var repository = await _environment.InitRepositoryAsync(name, initArguments);
        var c1 = await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        var c2 = await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        await _environment.GitAsync(repository, "branch", "feature", c1);
        await _environment.GitAsync(repository, "tag", "v1");
        await _environment.GitAsync(repository, "tag", "-a", "v2", "-m", "annotated");
        await _environment.GitAsync(repository, "update-ref", "refs/remotes/origin/main", c2);
        await _environment.GitAsync(repository, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        return repository;
    }

    private async Task<Dictionary<string, (string Target, string? Peeled)>> ExpectedRefsAsync(string repository)
    {
        var output = await _environment.GitAsync(
            repository,
            "for-each-ref",
            "--format=%(refname)%00%(objectname)%00%(*objectname)"
        );
        var expected = new Dictionary<string, (string, string?)>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0');
            expected[parts[0]] = (parts[1], parts[2].Length == 0 ? null : parts[2]);
        }
        return expected;
    }

    private async Task AssertMatchesGitAsync(string repository, RefSnapshot snapshot)
    {
        var expected = await ExpectedRefsAsync(repository);

        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), snapshot.Refs.Select(r => r.Name));
        foreach (var gitRef in snapshot.Refs)
        {
            Assert.Equal(expected[gitRef.Name].Target, gitRef.Target);
            Assert.Equal(expected[gitRef.Name].Peeled, gitRef.PeeledTarget);
        }
    }

    [Fact]
    public async Task Loose_refs_match_git()
    {
        var repository = await BuildRepositoryAsync();

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, snapshot);
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        Assert.Equal(new HeadState(head, "main", IsDetached: false), snapshot.Head);
        var originHead = snapshot.Refs.Single(r => r.Name == "refs/remotes/origin/HEAD");
        Assert.Equal("refs/remotes/origin/main", originHead.SymbolicTarget);
        Assert.Equal(RefKind.RemoteBranch, originHead.Kind);
        Assert.Equal("origin/HEAD", originHead.ShortName);
        var feature = snapshot.Refs.Single(r => r.Name == "refs/heads/feature");
        Assert.Equal((RefKind.LocalBranch, "feature"), (feature.Kind, feature.ShortName));
        var annotated = snapshot.Refs.Single(r => r.Name == "refs/tags/v2");
        Assert.Equal((RefKind.Tag, "v2", head), (annotated.Kind, annotated.ShortName, annotated.CommitTarget));
    }

    [Fact]
    public async Task Packed_refs_match_git()
    {
        var repository = await BuildRepositoryAsync();
        await _environment.GitAsync(repository, "pack-refs", "--all");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, snapshot);
    }

    [Fact]
    public async Task A_loose_ref_overrides_its_packed_copy()
    {
        var repository = await BuildRepositoryAsync();
        await _environment.GitAsync(repository, "pack-refs", "--all");
        var c3 = await _environment.CommitFileAsync(repository, "a.txt", "3", "three");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, snapshot);
        Assert.Equal(c3, snapshot.Refs.Single(r => r.Name == "refs/heads/main").Target);
        Assert.Equal(c3, snapshot.Head.Sha);
    }

    [Fact]
    public async Task A_detached_head_is_reported()
    {
        var repository = await BuildRepositoryAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "--detach", "feature");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        var feature = await _environment.GitAsync(repository, "rev-parse", "feature");
        Assert.Equal(new HeadState(feature, null, IsDetached: true), snapshot.Head);
    }

    [Fact]
    public async Task An_unborn_head_has_no_sha()
    {
        var repository = await _environment.InitRepositoryAsync("empty");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.True(snapshot.Head.IsUnborn);
        Assert.Equal("main", snapshot.Head.Branch);
        Assert.Empty(snapshot.Refs);
    }

    [Fact]
    public async Task Each_worktree_sees_the_shared_refs_and_only_its_own_private_refs()
    {
        var repository = await BuildRepositoryAsync();
        var worktree = Path.Combine(_environment.Root, "wt");
        await _environment.GitAsync(repository, "worktree", "add", "-q", worktree, "-b", "wt", "feature");
        var feature = await _environment.GitAsync(repository, "rev-parse", "feature");
        await _environment.GitAsync(repository, "update-ref", "refs/bisect/bad", feature);
        await _environment.GitAsync(worktree, "update-ref", "refs/worktree/note", feature);

        var main = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));
        var linked = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(worktree));

        await AssertMatchesGitAsync(repository, main);
        await AssertMatchesGitAsync(worktree, linked);
        Assert.Contains(main.Refs, r => r.Name == "refs/bisect/bad");
        Assert.DoesNotContain(main.Refs, r => r.Name == "refs/worktree/note");
        Assert.Contains(linked.Refs, r => r.Name == "refs/worktree/note");
        Assert.DoesNotContain(linked.Refs, r => r.Name == "refs/bisect/bad");
        Assert.Contains(linked.Refs, r => r.Name == "refs/heads/main");
        Assert.Equal("wt", linked.Head.Branch);
        Assert.Equal(feature, linked.Head.Sha);
    }

    [Fact]
    public async Task A_symbolic_tag_alias_peels_through_its_target()
    {
        var repository = await BuildRepositoryAsync();
        await _environment.GitAsync(repository, "symbolic-ref", "refs/tags/alias", "refs/tags/v2");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var loose = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));
        await AssertMatchesGitAsync(repository, loose);
        await _environment.GitAsync(repository, "pack-refs", "--all");
        var packed = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, packed);
        var alias = packed.Refs.Single(r => r.Name == "refs/tags/alias");
        Assert.Equal("refs/tags/v2", alias.SymbolicTarget);
        Assert.Equal(head, alias.CommitTarget);
    }

    [Fact]
    public async Task Reading_honours_an_already_cancelled_token()
    {
        var repository = await BuildRepositoryAsync();
        var layout = await LayoutAsync(repository);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RefStore.ReadAsync(_environment.Runner, layout, cancellation.Token)
        );
    }

    [Fact]
    public async Task A_missing_head_is_an_error_not_an_unborn_branch()
    {
        var repository = await BuildRepositoryAsync();
        var layout = await LayoutAsync(repository);
        File.Delete(Path.Combine(repository, ".git", "HEAD"));

        await Assert.ThrowsAsync<InvalidDataException>(() => RefStore.ReadAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task An_unreadable_ref_file_is_an_error_not_a_missing_ref()
    {
        var repository = await BuildRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var featurePath = Path.Combine(repository, ".git", "refs", "heads", "feature");
        using var exclusive = new FileStream(featurePath, FileMode.Open, FileAccess.Read, FileShare.None);

        await Assert.ThrowsAnyAsync<IOException>(() => RefStore.ReadAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task Reftable_repositories_are_read_through_git()
    {
        var repository = await BuildRepositoryAsync("reftable", "--ref-format=reftable");

        var snapshot = await RefStore.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        await AssertMatchesGitAsync(repository, snapshot);
        Assert.Equal("main", snapshot.Head.Branch);
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "HEAD"), snapshot.Head.Sha);
        Assert.Equal(
            "refs/remotes/origin/main",
            snapshot.Refs.Single(r => r.Name == "refs/remotes/origin/HEAD").SymbolicTarget
        );
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.RefStoreTests`
Expected: build fails with CS0246 (`RefStore` / `RefSnapshot` could not be found).

- [ ] **Step 3: Write the ref types**

Create `src/Darkraise/Git/Refs/GitRef.cs`:

```csharp
namespace Darkraise.Git.Refs;

public enum RefKind
{
    LocalBranch,
    RemoteBranch,
    Tag,
    Other,
}

public sealed record GitRef(
    string Name,
    RefKind Kind,
    string ShortName,
    string Target,
    string? PeeledTarget,
    string? SymbolicTarget
)
{
    public string CommitTarget => PeeledTarget ?? Target;
}

public sealed record HeadState(string? Sha, string? Branch, bool IsDetached)
{
    public bool IsUnborn => Sha is null;
}

public sealed record RefSnapshot(HeadState Head, IReadOnlyList<GitRef> Refs);
```

- [ ] **Step 4: Write the store**

Create `src/Darkraise/Git/Refs/RefStore.cs`:

```csharp
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Refs;

public static class RefStore
{
    private const string HeadsPrefix = "refs/heads/";
    private const string RemotesPrefix = "refs/remotes/";
    private const string TagsPrefix = "refs/tags/";

    private static readonly string[] WorktreeRefPrefixes = ["refs/bisect/", "refs/worktree/", "refs/rewritten/"];

    public static Task<RefSnapshot> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        return layout.RefStorage == RefStorage.Reftable
            ? ReadWithGitAsync(runner, layout, cancellationToken)
            : ReadFromFilesAsync(runner, layout, cancellationToken);
    }

    private sealed class RawRef
    {
        public string? Target { get; init; }

        public string? Peeled { get; set; }

        public string? Symbolic { get; init; }

        public bool PeelUnknown { get; init; }
    }

    private static async Task<RefSnapshot> ReadFromFilesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        // A repository can hold thousands of loose ref files; keep that IO off the caller's (often UI) thread.
        var (refs, head, needsPeel) = await Task.Run(() => ReadFiles(layout, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        if (needsPeel)
            refs = await PeelTagsAsync(runner, layout, refs, cancellationToken).ConfigureAwait(false);

        return new RefSnapshot(head, refs);
    }

    private static (List<GitRef> Refs, HeadState Head, bool NeedsPeel) ReadFiles(
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var raw = new Dictionary<string, RawRef>(StringComparer.Ordinal);
        var packedFullyPeeled = ReadPackedRefs(Path.Combine(layout.CommonDir, "packed-refs"), raw);

        // A linked worktree owns refs/bisect, refs/worktree and refs/rewritten; the common dir's copies
        // belong to the main worktree.
        ReadLooseRefs(
            layout.CommonDir,
            raw,
            name => !layout.IsLinkedWorktree || !IsWorktreeRef(name),
            cancellationToken
        );
        if (layout.IsLinkedWorktree)
            ReadLooseRefs(layout.GitDir, raw, IsWorktreeRef, cancellationToken);

        var refs = Resolve(raw, packedFullyPeeled, out var needsPeel, cancellationToken);
        return (refs, ReadHead(Path.Combine(layout.GitDir, "HEAD"), refs), needsPeel);
    }

    private static bool ReadPackedRefs(string path, Dictionary<string, RawRef> raw)
    {
        var content = TryReadShared(path);
        if (content is null)
            return true;

        var fullyPeeled = false;
        RawRef? previous = null;
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
                continue;
            if (line[0] == '#')
            {
                fullyPeeled = line.Contains(" fully-peeled", StringComparison.Ordinal);
                continue;
            }
            if (line[0] == '^')
            {
                if (previous is not null)
                    previous.Peeled = line[1..].Trim();
                continue;
            }

            var space = line.IndexOf(' ');
            if (space <= 0)
                continue;
            previous = new RawRef { Target = line[..space] };
            raw[line[(space + 1)..].Trim()] = previous;
        }

        return fullyPeeled;
    }

    private static void ReadLooseRefs(
        string gitDirectory,
        Dictionary<string, RawRef> raw,
        Func<string, bool> include,
        CancellationToken cancellationToken
    )
    {
        var refsRoot = Path.Combine(gitDirectory, "refs");
        if (!Directory.Exists(refsRoot))
            return;

        foreach (var file in Directory.EnumerateFiles(refsRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
                continue;

            var name = "refs/" + Path.GetRelativePath(refsRoot, file).Replace('\\', '/');
            if (!include(name))
                continue;

            var content = TryReadShared(file)?.Trim();
            if (string.IsNullOrEmpty(content))
                continue;

            if (content.StartsWith("ref: ", StringComparison.Ordinal))
            {
                raw[name] = new RawRef { Symbolic = content[5..].Trim() };
            }
            else if (IsObjectId(content))
            {
                var packed = raw.GetValueOrDefault(name);
                var samePacked = packed is not null && packed.Target == content;
                raw[name] = new RawRef
                {
                    Target = content,
                    Peeled = samePacked ? packed!.Peeled : null,
                    PeelUnknown = !samePacked,
                };
            }
        }
    }

    private static List<GitRef> Resolve(
        Dictionary<string, RawRef> raw,
        bool packedFullyPeeled,
        out bool needsPeel,
        CancellationToken cancellationToken
    )
    {
        needsPeel = false;
        var refs = new List<GitRef>(raw.Count);
        foreach (var (name, entry) in raw)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A symbolic ref takes both the object id and the peeled commit of the ref it finally points at.
            var final = ResolveFinal(raw, name, depth: 0);
            if (final?.Target is null)
                continue;

            var (kind, shortName) = Classify(name);
            if (kind == RefKind.Tag && final.Peeled is null && (final.PeelUnknown || !packedFullyPeeled))
                needsPeel = true;
            refs.Add(new GitRef(name, kind, shortName, final.Target, final.Peeled, entry.Symbolic));
        }

        refs.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        return refs;
    }

    private static RawRef? ResolveFinal(Dictionary<string, RawRef> raw, string name, int depth)
    {
        if (depth > 5 || !raw.TryGetValue(name, out var entry))
            return null;
        return entry.Symbolic is { } next ? ResolveFinal(raw, next, depth + 1) : entry;
    }

    private static async Task<List<GitRef>> PeelTagsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        List<GitRef> refs,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["for-each-ref", "--format=%(refname)%00%(*objectname)", "refs/tags"]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);

        var peeled = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in result.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0');
            if (parts.Length >= 2 && parts[1].Length > 0)
                peeled[parts[0]] = parts[1];
        }

        return refs.ConvertAll(r =>
            r.Kind == RefKind.Tag && r.PeeledTarget is null && peeled.TryGetValue(r.Name, out var commit)
                ? r with { PeeledTarget = commit }
                : r
        );
    }

    private static HeadState ReadHead(string headPath, IReadOnlyList<GitRef> refs)
    {
        var content = TryReadShared(headPath)?.Trim();
        if (content is not null && content.StartsWith("ref: ", StringComparison.Ordinal))
        {
            var target = content[5..].Trim();
            var sha = refs.FirstOrDefault(r => r.Name == target)?.Target;
            return new HeadState(sha, ShortBranchName(target), IsDetached: false);
        }

        if (content is not null && IsObjectId(content))
            return new HeadState(content, null, IsDetached: true);

        throw new InvalidDataException($"HEAD at '{headPath}' is missing or malformed.");
    }

    private static async Task<RefSnapshot> ReadWithGitAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        var directory = layout.CommandDirectory;
        var list = await runner
            .RunAsync(
                new GitInvocation(
                    directory,
                    ["for-each-ref", "--format=%(refname)%00%(objectname)%00%(*objectname)%00%(symref)"]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!list.Success)
            throw new GitCommandException(list);

        var refs = new List<GitRef>();
        foreach (var line in list.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\0');
            if (parts.Length < 4)
                continue;
            var (kind, shortName) = Classify(parts[0]);
            refs.Add(
                new GitRef(
                    parts[0],
                    kind,
                    shortName,
                    parts[1],
                    parts[2].Length == 0 ? null : parts[2],
                    parts[3].Length == 0 ? null : parts[3]
                )
            );
        }
        refs.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));

        // reftable keeps a placeholder HEAD file ("ref: refs/heads/.invalid"), so HEAD must come from git.
        var symbolic = await runner
            .RunAsync(new GitInvocation(directory, ["symbolic-ref", "-q", "HEAD"]), cancellationToken)
            .ConfigureAwait(false);
        var resolved = await runner
            .RunAsync(new GitInvocation(directory, ["rev-parse", "-q", "--verify", "HEAD"]), cancellationToken)
            .ConfigureAwait(false);

        // Exit 1 means "detached" (symbolic-ref) or "unborn" (rev-parse); anything else is a real failure.
        if (symbolic.ExitCode is not (0 or 1))
            throw new GitCommandException(symbolic);
        if (resolved.ExitCode is not (0 or 1))
            throw new GitCommandException(resolved);

        var sha = resolved.Success ? resolved.OutputText.Trim() : null;
        var head = symbolic.Success
            ? new HeadState(sha, ShortBranchName(symbolic.OutputText.Trim()), IsDetached: false)
            : new HeadState(sha, null, IsDetached: sha is not null);
        return new RefSnapshot(head, refs);
    }

    internal static (RefKind Kind, string ShortName) Classify(string name)
    {
        if (name.StartsWith(HeadsPrefix, StringComparison.Ordinal))
            return (RefKind.LocalBranch, name[HeadsPrefix.Length..]);
        if (name.StartsWith(RemotesPrefix, StringComparison.Ordinal))
            return (RefKind.RemoteBranch, name[RemotesPrefix.Length..]);
        if (name.StartsWith(TagsPrefix, StringComparison.Ordinal))
            return (RefKind.Tag, name[TagsPrefix.Length..]);
        return (RefKind.Other, name);
    }

    private static string ShortBranchName(string target) =>
        target.StartsWith(HeadsPrefix, StringComparison.Ordinal) ? target[HeadsPrefix.Length..] : target;

    private static bool IsWorktreeRef(string name)
    {
        foreach (var prefix in WorktreeRefPrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool IsObjectId(string value) =>
        value.Length is 40 or 64 && value.All(char.IsAsciiHexDigitLower);

    // git replaces ref files by renaming lock files over them; sharing Delete keeps our read from blocking that.
    private static string? TryReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            );
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (FileNotFoundException)
        {
            // Deleted between enumeration and read: the ref no longer exists.
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.RefStoreTests`
Expected: PASS, 11 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Refs/GitRef.cs src/Darkraise/Git/Refs/RefStore.cs tests/Darkraise.Tests/Git/RefStoreTests.cs
git add src/Darkraise/Git/Refs tests/Darkraise.Tests/Git/RefStoreTests.cs
git commit -m "feat(git): read refs from disk with reftable fallback"
```

---

### Task 9: NUL record reader

**Files:**
- Create: `src/Darkraise/Git/Log/NulRecordReader.cs`
- Test: `tests/Darkraise.Tests/Git/NulRecordReaderTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `NulRecordReader` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/NulRecordReaderTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class NulRecordReaderTests
{
    private sealed class TrickleStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            base.Read(buffer, offset, Math.Min(count, chunk));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], cancellationToken);
    }

    private static async Task<List<string>> ReadAllAsync(Stream stream)
    {
        var records = new List<string>();
        await foreach (var record in NulRecordReader.ReadAsync(stream))
            records.Add(Encoding.UTF8.GetString(record));
        return records;
    }

    [Fact]
    public async Task Terminated_records_are_split_on_nul()
    {
        var records = await ReadAllAsync(new MemoryStream("a\0bb\0ccc\0"u8.ToArray()));

        Assert.Equal(new[] { "a", "bb", "ccc" }, records);
    }

    [Fact]
    public async Task A_final_unterminated_record_is_returned()
    {
        var records = await ReadAllAsync(new MemoryStream("a\0tail"u8.ToArray()));

        Assert.Equal(new[] { "a", "tail" }, records);
    }

    [Fact]
    public async Task Records_spanning_reads_are_joined()
    {
        var records = await ReadAllAsync(new TrickleStream("first record\0second\0"u8.ToArray(), chunk: 3));

        Assert.Equal(new[] { "first record", "second" }, records);
    }

    [Fact]
    public async Task Empty_input_and_empty_records_yield_nothing()
    {
        Assert.Empty(await ReadAllAsync(new MemoryStream([])));
        Assert.Equal(new[] { "x" }, await ReadAllAsync(new MemoryStream("\0\0x\0"u8.ToArray())));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.NulRecordReaderTests`
Expected: build fails with CS0103/CS0246 (`NulRecordReader` could not be found).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Log/NulRecordReader.cs`:

```csharp
using System.Runtime.CompilerServices;

namespace Darkraise.Git.Log;

internal static class NulRecordReader
{
    public static async IAsyncEnumerable<byte[]> ReadAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);

        var buffer = new byte[64 * 1024];
        var pending = new MemoryStream();
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
        {
            var start = 0;
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] != 0)
                    continue;

                pending.Write(buffer, start, i - start);
                start = i + 1;
                if (pending.Length == 0)
                    continue;

                yield return pending.ToArray();
                pending.SetLength(0);
            }

            pending.Write(buffer, start, read - start);
        }

        if (pending.Length > 0)
            yield return pending.ToArray();
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.NulRecordReaderTests`
Expected: PASS, 4 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Log/NulRecordReader.cs tests/Darkraise.Tests/Git/NulRecordReaderTests.cs
git add src/Darkraise/Git/Log/NulRecordReader.cs tests/Darkraise.Tests/Git/NulRecordReaderTests.cs
git commit -m "feat(git): split streamed output on NUL records"
```

---

### Task 10: Streaming commit log

**Files:**
- Create: `src/Darkraise/Git/Log/CommitInfo.cs`
- Create: `src/Darkraise/Git/Log/GitLog.cs`
- Test: `tests/Darkraise.Tests/Git/GitLogTests.cs`

**Interfaces:**
- Consumes: `GitRunner`, `GitInvocation`, `GitCommandException` (Task 5); `GitTestEnvironment` (Task 6); `RepositoryLayout`, `RepositoryLocator` (Task 7); `RefSnapshot`, `RefStore` (Task 8); `NulRecordReader` (Task 9)
- Produces: `GitSignature`, `CommitInfo`, `LogQuery`, `GitLog` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitLogTests.cs`:

```csharp
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

public sealed class GitLogTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<List<CommitInfo>> ReadAllAsync(RepositoryLayout layout, LogQuery query)
    {
        var commits = new List<CommitInfo>();
        await foreach (var commit in GitLog.ReadAsync(_environment.Runner, layout, query))
            commits.Add(commit);
        return commits;
    }

    // main: c1 - c2 - M, feature: c1 - c3, M merges feature.
    private async Task<string> BuildMergedRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.GitAsync(repository, "branch", "feature");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        await _environment.GitAsync(repository, "checkout", "-q", "feature");
        await _environment.CommitFileAsync(repository, "b.txt", "3", "three");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge feature", "feature");
        return repository;
    }

    [Fact]
    public async Task All_refs_are_read_in_topological_order()
    {
        var repository = await BuildMergedRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var commits = await ReadAllAsync(layout, LogQuery.AllRefs(refs));

        var count = await _environment.GitAsync(repository, "rev-list", "--count", "--branches", "--remotes", "--tags", "HEAD");
        Assert.Equal(int.Parse(count), commits.Count);
        var index = commits.Select((commit, position) => (commit.Sha, position)).ToDictionary();
        foreach (var commit in commits)
        {
            foreach (var parent in commit.Parents)
                Assert.True(index[parent] > index[commit.Sha], $"{parent} is listed before its child {commit.Sha}");
        }
        Assert.Equal("merge feature", commits[0].Subject);
        Assert.Equal(2, commits[0].Parents.Count);
        Assert.Empty(commits[^1].Parents);
    }

    [Fact]
    public async Task Signatures_apply_mailmap_and_keep_offsets_and_unicode()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            ".mailmap",
            "New Name <new@example.com> Old Name <old@example.com>\n",
            "add mailmap"
        );
        await _environment.CommitFileAsync(
            repository,
            "vi.txt",
            "xin chào",
            "Thêm tiếng Việt ✓",
            "--author=Old Name <old@example.com>",
            "--date=2026-10-04T20:53:36+07:00"
        );
        var layout = await LayoutAsync(repository);

        var commits = await ReadAllAsync(layout, new LogQuery(["HEAD"], MaxCount: 1));

        var commit = Assert.Single(commits);
        Assert.Equal("Thêm tiếng Việt ✓", commit.Subject);
        Assert.Equal("New Name", commit.Author.Name);
        Assert.Equal("new@example.com", commit.Author.Email);
        Assert.Equal(new DateTimeOffset(2026, 10, 4, 20, 53, 36, TimeSpan.FromHours(7)), commit.Author.When);
        Assert.Equal(TimeSpan.FromHours(7), commit.Author.When.Offset);
        Assert.Equal("Darkraise Test", commit.Committer.Name);
    }

    [Fact]
    public async Task An_empty_repository_has_no_commits()
    {
        var repository = await _environment.InitRepositoryAsync("empty");
        var layout = await LayoutAsync(repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var query = LogQuery.AllRefs(refs);

        Assert.Empty(query.Revisions);
        Assert.Empty(await ReadAllAsync(layout, query));
    }

    [Fact]
    public async Task MaxCount_limits_the_stream()
    {
        var repository = await BuildMergedRepositoryAsync();

        var commits = await ReadAllAsync(await LayoutAsync(repository), new LogQuery(["HEAD"], MaxCount: 2));

        Assert.Equal(2, commits.Count);
    }

    [Fact]
    public async Task Stopping_early_ends_the_git_process()
    {
        // 3,000 commits is about 600 KB of log output, far beyond a pipe buffer: git is still blocked writing
        // when the loop breaks, so disposal only returns if it really terminates the process.
        var repository = await _environment.InitRepositoryAsync("big");
        var script = new System.Text.StringBuilder();
        for (var i = 1; i <= 3000; i++)
        {
            script.Append("commit refs/heads/main\n");
            script.Append($"mark :{i}\n");
            script.Append($"committer Bench <bench@example.invalid> {1_700_000_000 + i} +0000\n");
            script.Append($"data <<EOF\ncommit number {i} with a subject long enough to fill the pipe\nEOF\n");
            if (i > 1)
                script.Append($"from :{i - 1}\n");
            script.Append('\n');
        }
        var import = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["fast-import", "--quiet"])
            {
                IsRead = false,
                StandardInput = System.Text.Encoding.UTF8.GetBytes(script.ToString()),
            }
        );
        Assert.True(import.Success, import.StandardError);
        var layout = await LayoutAsync(repository);

        async Task<CommitInfo?> ReadFirstAsync()
        {
            await foreach (var commit in GitLog.ReadAsync(_environment.Runner, layout, new LogQuery(["HEAD"])))
                return commit;
            return null;
        }

        // WaitAsync turns a regression (disposal that no longer kills git) into a failure instead of a hang.
        var first = await ReadFirstAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(first);
        Assert.Equal("commit number 3000 with a subject long enough to fill the pipe", first.Subject);
    }

    [Fact]
    public async Task An_unknown_revision_throws_after_the_stream()
    {
        var repository = await BuildMergedRepositoryAsync();
        var layout = await LayoutAsync(repository);

        var error = await Assert.ThrowsAsync<GitCommandException>(() =>
            ReadAllAsync(layout, new LogQuery(["does-not-exist"]))
        );

        Assert.NotEqual(0, error.Result.ExitCode);
    }

    [Fact]
    public void AllRefs_includes_head_only_when_it_is_born()
    {
        var born = new RefSnapshot(new HeadState(new string('a', 40), "main", IsDetached: false), []);
        var unbornWithBranches = new RefSnapshot(
            new HeadState(null, "orphan", IsDetached: false),
            [new GitRef("refs/heads/main", RefKind.LocalBranch, "main", new string('a', 40), null, null)]
        );

        Assert.Equal(new[] { "--branches", "--remotes", "--tags", "HEAD" }, LogQuery.AllRefs(born).Revisions);
        Assert.Equal(new[] { "--branches", "--remotes", "--tags" }, LogQuery.AllRefs(unbornWithBranches).Revisions);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitLogTests`
Expected: build fails with CS0246 (`GitLog` / `CommitInfo` / `LogQuery` could not be found).

- [ ] **Step 3: Write the commit types**

Create `src/Darkraise/Git/Log/CommitInfo.cs`:

```csharp
using Darkraise.Git.Refs;

namespace Darkraise.Git.Log;

public sealed record GitSignature(string Name, string Email, DateTimeOffset When);

public sealed record CommitInfo(
    string Sha,
    IReadOnlyList<string> Parents,
    GitSignature Author,
    GitSignature Committer,
    string Subject
);

public sealed record LogQuery(IReadOnlyList<string> Revisions, int? MaxCount = null)
{
    public static LogQuery AllRefs(RefSnapshot refs)
    {
        ArgumentNullException.ThrowIfNull(refs);

        if (refs.Refs.Count == 0 && refs.Head.IsUnborn)
            return new LogQuery([]);

        var revisions = new List<string> { "--branches", "--remotes", "--tags" };
        if (!refs.Head.IsUnborn)
            revisions.Add("HEAD");
        return new LogQuery(revisions);
    }
}
```

- [ ] **Step 4: Write the log reader**

Create `src/Darkraise/Git/Log/GitLog.cs`:

```csharp
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Log;

public static class GitLog
{
    // One field per line; %s never contains a newline, so the subject is always the ninth line.
    internal const string Format = "%H%n%P%n%aN%n%aE%n%aI%n%cN%n%cE%n%cI%n%s";

    public static async IAsyncEnumerable<CommitInfo> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(query);

        if (query.Revisions.Count == 0)
            yield break;

        var arguments = new List<string> { "log", "--topo-order", "--no-show-signature", "-z", "--format=" + Format };
        if (query.MaxCount is { } maxCount)
            arguments.Add("--max-count=" + maxCount.ToString(CultureInfo.InvariantCulture));
        arguments.AddRange(query.Revisions);
        arguments.Add("--");

        var process = runner.Start(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken);
        await using (process.ConfigureAwait(false))
        {
            await foreach (
                var record in NulRecordReader
                    .ReadAsync(process.StandardOutput, cancellationToken)
                    .ConfigureAwait(false)
            )
                yield return CommitParser.Parse(record);

            var result = await process.Completion.ConfigureAwait(false);
            if (!result.Success)
                throw new GitCommandException(result);
        }
    }
}

internal static class CommitParser
{
    internal static CommitInfo Parse(byte[] record)
    {
        var text = Encoding.UTF8.GetString(record).TrimStart('\n');
        var fields = text.Split('\n', 9);
        if (fields.Length < 9)
            throw new FormatException($"Unexpected git log record: {text}");

        var parents = fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new CommitInfo(
            fields[0],
            parents,
            new GitSignature(fields[2], fields[3], ParseDate(fields[4])),
            new GitSignature(fields[5], fields[6], ParseDate(fields[7])),
            fields[8].TrimEnd('\n')
        );
    }

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.None);
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitLogTests`
Expected: PASS, 7 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Log/CommitInfo.cs src/Darkraise/Git/Log/GitLog.cs tests/Darkraise.Tests/Git/GitLogTests.cs
git add src/Darkraise/Git/Log/CommitInfo.cs src/Darkraise/Git/Log/GitLog.cs tests/Darkraise.Tests/Git/GitLogTests.cs
git commit -m "feat(git): stream the commit log in topo order"
```

---

### Task 11: Commit details

**Files:**
- Create: `src/Darkraise/Git/Log/CommitDetails.cs`
- Create: `src/Darkraise/Git/Log/GitCommitDetails.cs`
- Test: `tests/Darkraise.Tests/Git/GitCommitDetailsTests.cs`

**Interfaces:**
- Consumes: `GitRunner`, `GitInvocation`, `GitCommandException` (Task 5); `GitTestEnvironment` (Task 6); `RepositoryLayout`, `RepositoryLocator` (Task 7); `CommitInfo`, `LogQuery`, `GitLog` (Task 10)
- Produces: `ChangeKind`, `FileChange`, `CommitDetails`, `GitCommitDetails`, `NameStatusParser` (Contracts)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitCommitDetailsTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class GitCommitDetailsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<(RepositoryLayout Layout, CommitInfo Commit)> HeadAsync(string repository, string revision = "HEAD")
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        CommitInfo? commit = null;
        await foreach (var item in GitLog.ReadAsync(_environment.Runner, open.Layout, new LogQuery([revision], MaxCount: 1)))
            commit = item;
        Assert.NotNull(commit);
        return (open.Layout, commit);
    }

    [Fact]
    public void NameStatusParser_reads_plain_renamed_and_unicode_entries()
    {
        var output = Encoding.UTF8.GetBytes("M\0a.txt\0R086\0old.txt\0new.txt\0A\0tài liệu/ghi chú.md\0");

        var changes = NameStatusParser.Parse(output);

        Assert.Equal(
            new[]
            {
                new FileChange(ChangeKind.Modified, "a.txt"),
                new FileChange(ChangeKind.Renamed, "new.txt", "old.txt", 86),
                new FileChange(ChangeKind.Added, "tài liệu/ghi chú.md"),
            },
            changes
        );
    }

    [Theory]
    [InlineData("D", ChangeKind.Deleted)]
    [InlineData("T", ChangeKind.TypeChanged)]
    [InlineData("U", ChangeKind.Unmerged)]
    [InlineData("X", ChangeKind.Unknown)]
    public void NameStatusParser_maps_status_letters(string status, ChangeKind expected)
    {
        var changes = NameStatusParser.Parse(Encoding.UTF8.GetBytes($"{status}\0file\0"));

        Assert.Equal(expected, Assert.Single(changes).Kind);
    }

    [Fact]
    public async Task A_root_commit_lists_its_files_as_added()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var (layout, commit) = await HeadAsync(repository);

        var details = await GitCommitDetails.ReadAsync(_environment.Runner, layout, commit);

        Assert.Equal(commit.Sha, details.Sha);
        Assert.Equal("first", details.Message);
        Assert.Equal(new[] { new FileChange(ChangeKind.Added, "a.txt") }, details.Changes);
    }

    [Fact]
    public async Task Renames_deletes_and_multi_line_messages_are_read()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "alpha content that stays the same\n", "first");
        await _environment.CommitFileAsync(repository, "b.txt", "bravo content that stays the same\n", "second");
        await _environment.GitAsync(repository, "mv", "b.txt", "c.txt");
        await _environment.GitAsync(repository, "rm", "-q", "a.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "subject line", "-m", "body line");
        var (layout, commit) = await HeadAsync(repository);

        var details = await GitCommitDetails.ReadAsync(_environment.Runner, layout, commit);

        Assert.Equal("subject line\n\nbody line", details.Message);
        Assert.Equal(
            new[] { new FileChange(ChangeKind.Deleted, "a.txt"), new FileChange(ChangeKind.Renamed, "c.txt", "b.txt", 100) },
            details.Changes
        );
    }

    [Fact]
    public async Task A_merge_commit_is_compared_with_its_first_parent()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        await _environment.GitAsync(repository, "branch", "feature");
        await _environment.CommitFileAsync(repository, "main.txt", "m", "on main");
        await _environment.GitAsync(repository, "checkout", "-q", "feature");
        await _environment.CommitFileAsync(repository, "feature.txt", "f", "on feature");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge", "feature");
        var (layout, commit) = await HeadAsync(repository);

        var details = await GitCommitDetails.ReadAsync(_environment.Runner, layout, commit);

        Assert.Equal(new[] { new FileChange(ChangeKind.Added, "feature.txt") }, details.Changes);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitCommitDetailsTests`
Expected: build fails with CS0246 (`GitCommitDetails` / `FileChange` could not be found).

- [ ] **Step 3: Write the detail types**

Create `src/Darkraise/Git/Log/CommitDetails.cs`:

```csharp
namespace Darkraise.Git.Log;

public enum ChangeKind
{
    Added,
    Modified,
    Deleted,
    Renamed,
    Copied,
    TypeChanged,
    Unmerged,
    Unknown,
}

public sealed record FileChange(ChangeKind Kind, string Path, string? OldPath = null, int? Similarity = null);

public sealed record CommitDetails(string Sha, string Message, IReadOnlyList<FileChange> Changes);
```

- [ ] **Step 4: Write the reader and parser**

Create `src/Darkraise/Git/Log/GitCommitDetails.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Log;

public static class GitCommitDetails
{
    public static async Task<CommitDetails> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitInfo commit,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(commit);

        var directory = layout.CommandDirectory;
        var message = await runner
            .RunAsync(
                new GitInvocation(directory, ["show", "-s", "--no-show-signature", "--format=%B", commit.Sha]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!message.Success)
            throw new GitCommandException(message);

        string[] diffArguments = commit.Parents.Count == 0
            ? ["diff-tree", "-r", "-z", "--no-commit-id", "--name-status", "-M", "--root", commit.Sha]
            : ["diff-tree", "-r", "-z", "--name-status", "-M", commit.Parents[0], commit.Sha];
        var diff = await runner
            .RunAsync(new GitInvocation(directory, diffArguments), cancellationToken)
            .ConfigureAwait(false);
        if (!diff.Success)
            throw new GitCommandException(diff);

        return new CommitDetails(commit.Sha, message.OutputText.TrimEnd('\n'), NameStatusParser.Parse(diff.StandardOutput));
    }
}

internal static class NameStatusParser
{
    internal static IReadOnlyList<FileChange> Parse(ReadOnlySpan<byte> output)
    {
        var tokens = Encoding.UTF8.GetString(output).Split('\0');
        var changes = new List<FileChange>();
        var index = 0;
        while (index < tokens.Length)
        {
            var status = tokens[index++];
            if (status.Length == 0)
                continue;

            var kind = ToKind(status[0]);
            int? similarity =
                status.Length > 1
                && int.TryParse(status.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var score)
                    ? score
                    : null;

            if (kind is ChangeKind.Renamed or ChangeKind.Copied)
            {
                if (index + 1 >= tokens.Length)
                    break;
                changes.Add(new FileChange(kind, tokens[index + 1], tokens[index], similarity));
                index += 2;
            }
            else
            {
                if (index >= tokens.Length)
                    break;
                changes.Add(new FileChange(kind, tokens[index], null, similarity));
                index += 1;
            }
        }

        return changes;
    }

    private static ChangeKind ToKind(char status) =>
        status switch
        {
            'A' => ChangeKind.Added,
            'M' => ChangeKind.Modified,
            'D' => ChangeKind.Deleted,
            'R' => ChangeKind.Renamed,
            'C' => ChangeKind.Copied,
            'T' => ChangeKind.TypeChanged,
            'U' => ChangeKind.Unmerged,
            _ => ChangeKind.Unknown,
        };
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitCommitDetailsTests`
Expected: PASS, 8 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Log/CommitDetails.cs src/Darkraise/Git/Log/GitCommitDetails.cs tests/Darkraise.Tests/Git/GitCommitDetailsTests.cs
git add src/Darkraise/Git/Log/CommitDetails.cs src/Darkraise/Git/Log/GitCommitDetails.cs tests/Darkraise.Tests/Git/GitCommitDetailsTests.cs
git commit -m "feat(git): read commit message and changed files"
```

---

### Task 12: Lane layout

**Files:**
- Create: `src/Darkraise/Git/Graph/GraphRow.cs`
- Create: `src/Darkraise/Git/Graph/LaneLayoutBuilder.cs`
- Test: `tests/Darkraise.Tests/Git/LaneLayoutBuilderTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `GraphEdgeKind`, `GraphEdge`, `GraphRow`, `LaneLayoutBuilder` (Contracts, including the edge semantics)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/LaneLayoutBuilderTests.cs`:

```csharp
using Darkraise.Git.Graph;

namespace Darkraise.Tests.Git;

public sealed class LaneLayoutBuilderTests
{
    private static (string Sha, IReadOnlyList<string> Parents) C(string sha, params string[] parents) => (sha, parents);

    private static GraphEdge In(int from, int to, int color) => new(GraphEdgeKind.Incoming, from, to, color);

    private static GraphEdge Pass(int lane, int color) => new(GraphEdgeKind.PassThrough, lane, lane, color);

    private static GraphEdge Out(int from, int to, int color) => new(GraphEdgeKind.Outgoing, from, to, color);

    private static void AssertRow(GraphRow row, int lane, int color, int laneCount, params GraphEdge[] edges)
    {
        Assert.Equal(lane, row.Lane);
        Assert.Equal(color, row.Color);
        Assert.Equal(laneCount, row.LaneCount);
        Assert.Equal(edges, row.Edges);
    }

    [Fact]
    public void A_criss_cross_merge_keeps_both_merge_lanes_until_the_shared_ancestors()
    {
        // m2 merges a1 into b1's line and m1 merges b1 into a1's line: both share a1 and b1 as parents.
        var rows = LaneLayoutBuilder.Compute([C("m2", "b1", "a1"), C("m1", "a1", "b1"), C("b1", "o"), C("a1", "o"), C("o")]);

        AssertRow(rows[0], 0, 0, 2, Out(0, 0, 0), Out(0, 1, 1));
        AssertRow(rows[1], 2, 2, 3, Pass(0, 0), Pass(1, 1), Out(2, 2, 2), Out(2, 0, 0));
        AssertRow(rows[2], 0, 0, 3, In(0, 0, 0), Pass(1, 1), Pass(2, 2), Out(0, 0, 0));
        AssertRow(rows[3], 1, 1, 3, In(1, 1, 1), In(2, 1, 2), Pass(0, 0), Out(1, 1, 1));
        AssertRow(rows[4], 0, 0, 2, In(0, 0, 0), In(1, 0, 1));
    }

    [Fact]
    public void A_linear_history_stays_in_lane_zero()
    {
        var rows = LaneLayoutBuilder.Compute([C("a", "b"), C("b", "c"), C("c")]);

        AssertRow(rows[0], 0, 0, 1, Out(0, 0, 0));
        AssertRow(rows[1], 0, 0, 1, In(0, 0, 0), Out(0, 0, 0));
        AssertRow(rows[2], 0, 0, 1, In(0, 0, 0));
    }

    [Fact]
    public void A_merge_opens_a_lane_that_converges_on_the_common_parent()
    {
        var rows = LaneLayoutBuilder.Compute([C("m", "b", "c"), C("c", "a"), C("b", "a"), C("a")]);

        AssertRow(rows[0], 0, 0, 2, Out(0, 0, 0), Out(0, 1, 1));
        AssertRow(rows[1], 1, 1, 2, In(1, 1, 1), Pass(0, 0), Out(1, 1, 1));
        AssertRow(rows[2], 0, 0, 2, In(0, 0, 0), Pass(1, 1), Out(0, 0, 0));
        AssertRow(rows[3], 0, 0, 2, In(0, 0, 0), In(1, 0, 1));
    }

    [Fact]
    public void An_octopus_merge_opens_one_lane_per_extra_parent()
    {
        var rows = LaneLayoutBuilder.Compute([C("o", "p1", "p2", "p3"), C("p3"), C("p2"), C("p1")]);

        AssertRow(rows[0], 0, 0, 3, Out(0, 0, 0), Out(0, 1, 1), Out(0, 2, 2));
        AssertRow(rows[1], 2, 2, 3, In(2, 2, 2), Pass(0, 0), Pass(1, 1));
        AssertRow(rows[2], 1, 1, 2, In(1, 1, 1), Pass(0, 0));
        AssertRow(rows[3], 0, 0, 1, In(0, 0, 0));
    }

    [Fact]
    public void Two_children_of_one_parent_converge()
    {
        var rows = LaneLayoutBuilder.Compute([C("c1", "p"), C("c2", "p"), C("p")]);

        AssertRow(rows[0], 0, 0, 1, Out(0, 0, 0));
        AssertRow(rows[1], 1, 1, 2, Pass(0, 0), Out(1, 1, 1));
        AssertRow(rows[2], 0, 0, 2, In(0, 0, 0), In(1, 0, 1));
    }

    [Fact]
    public void Unrelated_roots_reuse_lane_zero_with_new_colors()
    {
        var rows = LaneLayoutBuilder.Compute([C("x"), C("y")]);

        AssertRow(rows[0], 0, 0, 1);
        AssertRow(rows[1], 0, 1, 1);
    }

    [Fact]
    public void A_merge_parent_already_in_a_lane_is_joined_not_duplicated()
    {
        var rows = LaneLayoutBuilder.Compute([C("t", "a"), C("m", "b", "a"), C("b", "a"), C("a")]);

        AssertRow(rows[1], 1, 1, 2, Pass(0, 0), Out(1, 1, 1), Out(1, 0, 0));
        AssertRow(rows[2], 1, 1, 2, In(1, 1, 1), Pass(0, 0), Out(1, 1, 1));
        AssertRow(rows[3], 0, 0, 2, In(0, 0, 0), In(1, 0, 1));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.LaneLayoutBuilderTests`
Expected: build fails with CS0246 (`LaneLayoutBuilder` / `GraphEdge` could not be found).

- [ ] **Step 3: Write the graph types**

Create `src/Darkraise/Git/Graph/GraphRow.cs`:

```csharp
namespace Darkraise.Git.Graph;

public enum GraphEdgeKind
{
    PassThrough,
    Incoming,
    Outgoing,
}

public readonly record struct GraphEdge(GraphEdgeKind Kind, int FromLane, int ToLane, int Color);

public sealed record GraphRow(int Lane, int Color, IReadOnlyList<GraphEdge> Edges, int LaneCount);
```

- [ ] **Step 4: Write the builder**

Create `src/Darkraise/Git/Graph/LaneLayoutBuilder.cs`:

```csharp
namespace Darkraise.Git.Graph;

// Input must be in topological order (children before parents), as `git log --topo-order` emits it.
public sealed class LaneLayoutBuilder
{
    private readonly List<string?> _lanes = [];
    private readonly List<int> _colors = [];
    private int _nextColor;

    public static IReadOnlyList<GraphRow> Compute(IEnumerable<(string Sha, IReadOnlyList<string> Parents)> commits)
    {
        ArgumentNullException.ThrowIfNull(commits);

        var builder = new LaneLayoutBuilder();
        var rows = new List<GraphRow>();
        foreach (var (sha, parents) in commits)
            rows.Add(builder.Add(sha, parents));
        return rows;
    }

    public GraphRow Add(string sha, IReadOnlyList<string> parents)
    {
        ArgumentNullException.ThrowIfNull(sha);
        ArgumentNullException.ThrowIfNull(parents);

        var edges = new List<GraphEdge>();
        var lane = -1;
        for (var i = 0; i < _lanes.Count; i++)
        {
            if (_lanes[i] != sha)
                continue;
            if (lane < 0)
                lane = i;
            edges.Add(new GraphEdge(GraphEdgeKind.Incoming, i, lane, _colors[i]));
            _lanes[i] = null;
        }

        int color;
        if (lane < 0)
        {
            lane = FreeLane();
            color = _nextColor++;
        }
        else
        {
            color = _colors[lane];
        }

        for (var j = 0; j < _lanes.Count; j++)
        {
            if (_lanes[j] is not null)
                edges.Add(new GraphEdge(GraphEdgeKind.PassThrough, j, j, _colors[j]));
        }

        if (parents.Count > 0)
        {
            _lanes[lane] = parents[0];
            _colors[lane] = color;
            edges.Add(new GraphEdge(GraphEdgeKind.Outgoing, lane, lane, color));

            for (var p = 1; p < parents.Count; p++)
            {
                var target = _lanes.IndexOf(parents[p]);
                if (target < 0)
                {
                    target = FreeLane();
                    _lanes[target] = parents[p];
                    _colors[target] = _nextColor++;
                }
                edges.Add(new GraphEdge(GraphEdgeKind.Outgoing, lane, target, _colors[target]));
            }
        }

        var maxLane = lane;
        foreach (var edge in edges)
            maxLane = Math.Max(maxLane, Math.Max(edge.FromLane, edge.ToLane));

        while (_lanes.Count > 0 && _lanes[^1] is null)
        {
            _lanes.RemoveAt(_lanes.Count - 1);
            _colors.RemoveAt(_colors.Count - 1);
        }

        return new GraphRow(lane, color, edges, maxLane + 1);
    }

    private int FreeLane()
    {
        var index = _lanes.IndexOf(null);
        if (index >= 0)
            return index;

        _lanes.Add(null);
        _colors.Add(0);
        return _lanes.Count - 1;
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.LaneLayoutBuilderTests`
Expected: PASS, 7 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Graph/GraphRow.cs src/Darkraise/Git/Graph/LaneLayoutBuilder.cs tests/Darkraise.Tests/Git/LaneLayoutBuilderTests.cs
git add src/Darkraise/Git/Graph tests/Darkraise.Tests/Git/LaneLayoutBuilderTests.cs
git commit -m "feat(git): lay out commit graph lanes"
```

---

### Task 13: Graph benchmark

**Files:**
- Test: `tests/Darkraise.Tests/Git/GraphBenchmarkTests.cs`

**Interfaces:**
- Consumes: `GitInvocation` (Task 5); `GitTestEnvironment` (Task 6); `RepositoryLayout`, `RepositoryLocator` (Task 7); `RefStore` (Task 8); `LogQuery`, `GitLog` (Task 10); `LaneLayoutBuilder` (Task 12)
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Executor:** codex gpt-6-sol / low
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 0 = 2

This task measures the spec's v0.1a quality bar (full graph of a 50,000-commit repository in under 2 seconds on the `git log` path) and records whether `--topo-order` streams with and without a commit-graph file (spec 6.1 "Log ordering", "to be verified in v0.1a").

- [ ] **Step 1: Write the benchmark test**

Create `tests/Darkraise.Tests/Git/GraphBenchmarkTests.cs`:

```csharp
using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Graph;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;
using Xunit.Abstractions;

namespace Darkraise.Tests.Git;

// Wall-clock timings are meaningless under the full suite's parallel load, so this runs only on request.
public sealed class BenchmarkFactAttribute : FactAttribute
{
    public BenchmarkFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH") != "1")
            Skip = "Set DARKRAISE_GIT_BENCH=1 to run the git graph benchmark.";
    }
}

public sealed class GraphBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int CommitCount = 50_000;

    private readonly GitTestEnvironment _environment = new();

    // A main line with a two-parent merge every 50 commits, so the lane builder sees real merges.
    private static byte[] FastImportScript()
    {
        var script = new StringBuilder();
        for (var i = 1; i <= CommitCount; i++)
        {
            script.Append("commit refs/heads/main\n");
            script.Append($"mark :{i}\n");
            script.Append($"committer Bench <bench@example.invalid> {1_700_000_000 + i} +0000\n");
            script.Append($"data <<EOF\ncommit {i}\nEOF\n");
            if (i > 1)
                script.Append($"from :{i - 1}\n");
            if (i > 2 && i % 50 == 0)
                script.Append($"merge :{i - 2}\n");
            script.Append('\n');
        }
        return Encoding.UTF8.GetBytes(script.ToString());
    }

    private async Task<(TimeSpan First, TimeSpan Full, int Count)> MeasureAsync(RepositoryLayout layout)
    {
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var builder = new LaneLayoutBuilder();
        var stopwatch = Stopwatch.StartNew();
        TimeSpan? first = null;
        var count = 0;
        await foreach (var commit in GitLog.ReadAsync(_environment.Runner, layout, LogQuery.AllRefs(refs)))
        {
            builder.Add(commit.Sha, commit.Parents);
            first ??= stopwatch.Elapsed;
            count++;
        }
        return (first ?? stopwatch.Elapsed, stopwatch.Elapsed, count);
    }

    [BenchmarkFact]
    public async Task Fifty_thousand_commits_stream_and_lay_out_within_two_seconds()
    {
        var repository = await _environment.InitRepositoryAsync("big");
        var import = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["fast-import", "--quiet"]) { IsRead = false, StandardInput = FastImportScript() }
        );
        Assert.True(import.Success, import.StandardError);
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var withoutGraph = await MeasureAsync(open.Layout);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var withGraph = await MeasureAsync(open.Layout);

        output.WriteLine(
            $"no commit-graph: first commit {withoutGraph.First.TotalMilliseconds:F0} ms, full graph {withoutGraph.Full.TotalMilliseconds:F0} ms"
        );
        output.WriteLine(
            $"commit-graph:    first commit {withGraph.First.TotalMilliseconds:F0} ms, full graph {withGraph.Full.TotalMilliseconds:F0} ms"
        );
        Assert.Equal(CommitCount, withoutGraph.Count);
        Assert.Equal(CommitCount, withGraph.Count);
        Assert.True(withGraph.Full < TimeSpan.FromSeconds(2), $"full graph with a commit-graph took {withGraph.Full}");
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Confirm it is skipped by default**

Run: `tools/test.sh Darkraise.Tests.Git.GraphBenchmarkTests`
Expected: 0 failed, 1 skipped.

- [ ] **Step 3: Run the benchmark and record the timings**

```bash
DARKRAISE_GIT_BENCH=1 tools/test.sh Darkraise.Tests.Git.GraphBenchmarkTests
DARKRAISE_GIT_BENCH=1 dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-build --filter "FullyQualifiedName~GraphBenchmarkTests" --logger "console;verbosity=detailed" | grep -E "commit-graph"
dotnet build-server shutdown
```

Expected: the first command passes 1 test. If the 2-second assertion fails, stop and report both timing lines: that is a finding against the spec's quality bar, not something to tune away in this task. The second command prints the two timing lines.

Append the two printed lines, with today's date, under a `## Measurements` heading at the end of this plan file. They answer the spec's open question of whether `--topo-order` streams without a commit-graph (compare "first commit" with "full graph" on each line).

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/GraphBenchmarkTests.cs
git add tests/Darkraise.Tests/Git/GraphBenchmarkTests.cs
git add -f docs/superpowers/plans/2026-10-05-darkraise-git-engine-v0.1a.md
git commit -m "test(git): benchmark a 50k-commit graph"
```

---

### Task 14: Self-contained GitConfigFile scheme and docs

**Files:**
- Modify: `src/Darkraise/Git/GitConfigFile.cs:1-45`
- Modify: `CLAUDE.md` (the "Error Handling & Results", "Interface & Type Design", "Git Utilities" and "Namespace Conventions" sections)
- Test: `tests/Darkraise.Tests/Git/GitConfigFileTests.cs`

**Interfaces:**
- Consumes: the public API of Tasks 1, 5, 7, 8, 10 and 12 (Contracts) for the CLAUDE.md example
- Produces: nothing new

**Implementer:** dr-superpowers:impl-sonnet-low
**Executor:** codex gpt-6-sol / low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write a characterization test**

Create `tests/Darkraise.Tests/Git/GitConfigFileTests.cs`:

```csharp
using Darkraise.Git;

namespace Darkraise.Tests.Git;

public sealed class GitConfigFileTests
{
    private const string Content =
        "[core]\n\trepositoryformatversion = 0\n\tbare = false\n[user]\n\tname = Darkraise\n\temail = d@example.invalid\n[remote \"origin\"]\n\turl = https://example.invalid/repo.git\n\tfetch = +refs/heads/*:refs/remotes/origin/*\n";

    [Fact]
    public void Parse_reads_core_user_and_remote_sections()
    {
        var config = GitConfigFile.Parse(Content);

        Assert.False(config.IsBare);
        Assert.Equal(0, config.RepositoryFormatVersion);
        Assert.Equal("Darkraise", config.UserName);
        Assert.Equal("d@example.invalid", config.UserEmail);
        Assert.Equal("https://example.invalid/repo.git", config.GetRemote("origin")?.Url);
    }

    [Fact]
    public void Parse_reflects_different_content_and_absent_sections()
    {
        var config = GitConfigFile.Parse(
            "[core]\n\trepositoryformatversion = 1\n\tbare = true\n[remote \"upstream\"]\n\turl = https://example.invalid/other.git\n"
        );

        Assert.True(config.IsBare);
        Assert.Equal(1, config.RepositoryFormatVersion);
        Assert.Null(config.UserName);
        Assert.Null(config.UserEmail);
        Assert.Null(config.GetRemote("origin"));
        Assert.Equal("https://example.invalid/other.git", config.GetRemote("upstream")?.Url);
    }
}
```

- [ ] **Step 2: Run it against the current code**

Run: `tools/test.sh Darkraise.Tests.Git.GitConfigFileTests`
Expected: PASS, 2 tests. This pins today's behaviour before the refactor. If it fails, stop and report the failure instead of changing the test: it means the current parser already disagrees with this content.

- [ ] **Step 3: Move the scheme into GitConfigFile**

In `src/Darkraise/Git/GitConfigFile.cs`, add this field directly after `private readonly IniFile _iniFile;`:

```csharp
    private static readonly IniScheme Scheme = new IniSchemeBuilder()
        .SectionStartBy("[")
        .SectionEndBy("]")
        .SectionValueStartBy("\"")
        .SectionValueEndBy("\"")
        .HasPropertyAssignment("=")
        .WriteIndentation(true)
        .IndentBy('\t')
        .IndentMultiplyBy(1)
        .CommentStartBy(";")
        .AllowBlankLines(false)
        .Build();
```

Then replace both occurrences of `new IniParser(GitHelper.DefaultGitConfigScheme)` in the same file with `new IniParser(Scheme)`.

- [ ] **Step 4: Run the test again**

Run: `tools/test.sh Darkraise.Tests.Git.GitConfigFileTests`
Expected: PASS, 2 tests.

- [ ] **Step 5: Update CLAUDE.md**

In `CLAUDE.md`, replace this line:

```markdown
- **Result types over exceptions** — `ActionResult<T>` (class, `Success()`/`Failed()`), `OperationResult<T>` (record, `Ok()`/`Fail()`), `RestResponse<T>`, `GitResult`, `SendResult`. Exceptions only for disposal, invalid config, or truly unrecoverable conditions.
```

with:

```markdown
- **Result types over exceptions** — `ActionResult<T>` (class, `Success()`/`Failed()`), `OperationResult<T>` (record, `Ok()`/`Fail()`), `RestResponse<T>`, `GitRunResult`, `SendResult`. Exceptions only for disposal, invalid config, or truly unrecoverable conditions.
```

Replace this line:

```markdown
- **Records for data transfer** — `OperationResult`, `GitProgressReporter`, `Reporter`. Classes for mutable results (`ActionResult`, `SendResult`)
```

with:

```markdown
- **Records for data transfer** — `OperationResult`, `GitProgress`, `Reporter`. Classes for mutable results (`ActionResult`, `SendResult`)
```

Replace the whole `### Git Utilities` section (its heading, the code block, and nothing after it) with:

````markdown
### Git Utilities

```csharp
var git = await GitExecutable.ResolveAsync() ?? throw new InvalidOperationException("Git not found");
var runner = new GitRunner(git);                       // argv, fixed environment, job-object tree kill
var open = await RepositoryLocator.OpenAsync(runner, @"D:\repo");
if (!open.Success) return;                             // open.Error: NotFound, NotARepository, DubiousOwnership
var refs = await RefStore.ReadAsync(runner, open.Layout);
var lanes = new LaneLayoutBuilder();
await foreach (var commit in GitLog.ReadAsync(runner, open.Layout, LogQuery.AllRefs(refs)))
{
    var row = lanes.Add(commit.Sha, commit.Parents);   // lane, color and edges for one graph row
}
```

Namespaces: `Darkraise.Git.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`. Reads set `GIT_OPTIONAL_LOCKS=0`; pass
`IsRead = false` on a `GitInvocation` that writes. Tests use `GitRunnerOptions.Isolation` so they never read the
owner's git config.
````

In the `## Namespace Conventions` paragraph, replace `` `Git`, `` with `` `Git` (`.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`), ``.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/GitConfigFile.cs tests/Darkraise.Tests/Git/GitConfigFileTests.cs
git add src/Darkraise/Git/GitConfigFile.cs tests/Darkraise.Tests/Git/GitConfigFileTests.cs CLAUDE.md
git commit -m "refactor(git): give GitConfigFile its own scheme"
```

---

### Task 15: Remove the old Git module

**Files:**
- Delete: `src/Darkraise/Git/GitArguments.cs`
- Delete: `src/Darkraise/Git/GitCommand.cs`
- Delete: `src/Darkraise/Git/GitCommandExtensions.cs`
- Delete: `src/Darkraise/Git/GitHelper.cs`
- Delete: `src/Darkraise/Git/GitRepository.cs`
- Delete: `src/Darkraise/Git/GitResult.cs`
- Delete: `src/Darkraise/Git/GitWorkingDirectory.cs`

**Interfaces:**
- Consumes: Task 14 (`GitConfigFile` no longer references `GitHelper`); the baseline log from Task 1
- Produces: nothing; removes the old public API (`GitCommand`, `GitRepository`, `GitResult`, `GitProgressReporter`, `GitArguments`, `GitCommandExtensions`, `GitHelper`, `GitWorkingDirectory`)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 0 - spec 0 - coupling 3 - risk 1 = 4

- [ ] **Step 1: Confirm nothing else uses the old types**

Run (Grep tool, or from Git Bash):

```bash
grep -rnE "\b(GitCommand|GitRepository|GitResult|GitProgressReporter|GitArguments|GitCommandExtensions|GitHelper|GitWorkingDirectory)\b" --include=*.cs src tests samples \
  | grep -vE "^src/Darkraise/Git/(GitArguments|GitCommand|GitCommandExtensions|GitHelper|GitRepository|GitResult|GitWorkingDirectory)\.cs:"
grep -rn "Darkraise.Git" --include=*.cs ../darkraise-modder 2>/dev/null | grep -v "/obj/" | head
```

Expected: both print nothing. The first scan covers everything except the seven files being deleted, so it includes the retained `GitConfigFile.cs` and `GitConsts.cs`. If either prints a match, stop and report it instead of deleting.

- [ ] **Step 2: Delete the files**

```bash
git rm -q src/Darkraise/Git/GitArguments.cs src/Darkraise/Git/GitCommand.cs src/Darkraise/Git/GitCommandExtensions.cs src/Darkraise/Git/GitHelper.cs src/Darkraise/Git/GitRepository.cs src/Darkraise/Git/GitResult.cs src/Darkraise/Git/GitWorkingDirectory.cs
ls src/Darkraise/Git
```

Expected: `ls` shows `Execution  GitConfigFile.cs  GitConsts.cs  Graph  Layout  Log  Refs`.

- [ ] **Step 3: Build the whole solution**

Run: `tools/build.sh --warnings`
Expected: build succeeds with 0 errors, and no listed warning mentions a file under `src/Darkraise/Git/`.

- [ ] **Step 4: Run the Git tests**

Run: `tools/test.sh Darkraise.Tests.Git`
Expected: 93 passed and 1 skipped (Tasks 1-14: 13 + 8 + 3 + 7 + 9 + 4 + 10 + 11 + 4 + 7 + 8 + 7 + 2 passed, each theory row counted separately; Task 13's benchmark is skipped without `DARKRAISE_GIT_BENCH=1`).

- [ ] **Step 5: Run the full suite and compare with the baseline**

```bash
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/final-test.log 2>&1
grep -E "^\s*Failed " .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/baseline-test.log | sed -E 's/ \[[^]]*\]$//' | sort -u > .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/baseline-failed.txt
grep -E "^\s*Failed " .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/final-test.log | sed -E 's/ \[[^]]*\]$//' | sort -u > .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/final-failed.txt
comm -13 .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/baseline-failed.txt .superpowers/sdd/2026-10-05-darkraise-git-engine-v0.1a/final-failed.txt
```

Run the first command as a background task with the tool's timeout. Expected: the `comm` output (failures that are new since Task 1's baseline) is empty. A failure that appears in both logs is pre-existing: list it in your report, do not fix it here. Any new failure is a defect in this branch: stop and report it.

- [ ] **Step 6: Commit**

```bash
git commit -m "refactor(git)!: remove the string-based wrapper" -m "GitRunner, RepositoryLocator, RefStore, GitLog and LaneLayoutBuilder
replace GitCommand, GitRepository, GitArguments and friends. Nothing in
the framework or darkraise-modder consumed the old types."
```
