# Darkraise.Git Commit Loop v0.3 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add the write side the Sourced v0.3 commit loop needs: operation ids and a run observer for the command log, long path lists through stdin, classified write results, porcelain-v2 status, working-tree and untracked diffs, line-level partial staging, stage/unstage/discard, commits, fetch/pull/push with progress, the askpass bridge, the per-repository write queue, and aborting an operation in progress.

**Architecture:** `GitRunner` gains an operation id per run and reports every run to an optional `IGitRunObserver` (the host's command log). Write commands are `public static class`es over F0's runner and layout that return `GitOperationResult`, a run plus the `GitErrorKind` that `GitErrorClassifier` reads from git's English output. `GitStatus` parses `status --porcelain=v2 -z`; `GitDiff` reads index/work-tree diffs with the `diff-files`/`diff-index` plumbing; `PartialPatchBuilder` turns a selection of `DiffLine`s into a patch that `GitStaging.ApplyPatchAsync` feeds to `git apply` on stdin. The askpass bridge is a named-pipe `AskpassServer` in the host and an `AskpassClient` that the host's own executable runs when git starts it as `GIT_ASKPASS`. `GitWriteQueue` serialises writes per common dir. Everything lives in core `Darkraise` under `src/Darkraise/Git/`, BCL only.

**Tech Stack:** .NET 10 (`net10.0`; tests `net10.0-windows`), C# latest, xUnit 2.9 (`tests/Darkraise.Tests`), `System.IO.Pipes` named pipes, `TcpListener` (a Basic-auth HTTP server in the tests), Git for Windows 2.40+ (2.53.0 on the development machine).

**Spec:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md`

**Execution:** subagent — `claude --model sonnet --effort high` — darkraise-framework's CLAUDE.md standing rule: "Plans are executed subagent-driven"; eight tasks are heavy (Tasks 1, 2, 9, 10, 13, 15, 18 and 20: the shared runner, patch building, discarding, force-pushing, two concurrency tasks and aborting) and eleven carry Codex executor lines.

**Program:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md` — sub-project 1 of 3 — next: Sourced app
**Plan review:** 2026-10-06 — dr-superpowers:judge-opus — executability 17 / coherence 18 / coverage 16 / assumptions 14 (round 1; Codex off for quota; Important findings fixed after the round)

> **External executors:** codex

## Global Constraints

- Work happens in `D:\Repositories\Personal\darkraise-framework` on branch `feat/git-commit-loop-v0.3`, created in place from `master` after plans F0 (`feat/git-engine-v0.1a`), F1 (`feat/git-objects-v0.1b`), F2 (`feat/git-history-v0.1b`) and F3 (`feat/git-browse-v0.2`) have been merged (no worktree: `darkraise-modder` and Sourced reference this repo by relative project path).
- Core `Darkraise` targets `net10.0`, uses only the .NET BCL, and has `IsAotCompatible=true`: no new `PackageReference` in `src/Darkraise`, no reflection, no `dynamic`; regular expressions use `[GeneratedRegex]`.
- New engine code lives under `src/Darkraise/Git/<Folder>/` with namespace `Darkraise.Git.<Folder>`: this plan adds `Status`, `Staging`, `Commits`, `Remotes`, `Credentials`, `Errors`, `Writing`, adds `PathspecArguments` to `Execution` and `GitOperationControl` to F3's `State`, and modifies four F0 files in `Execution` and F3's `Diff/GitDiff.cs`.
- File-scoped namespaces, nullable enabled, `ArgumentNullException.ThrowIfNull` on public entry points, `CancellationToken cancellationToken = default` as the last parameter, `Async` suffix, `ConfigureAwait(false)` on every await in library code.
- No XML doc comments are required (CS1591 is suppressed). Add a code comment only when the reason is non-obvious.
- Git minimum version at runtime: 2.40. The test suite needs git 2.45+ (`GitTestEnvironment` checks this). The development machine has 2.53.0.
- Tests: `tests/Darkraise.Tests/Git/`, namespace `Darkraise.Tests.Git`, xUnit 2.9 (`[Fact]`, `[Theory]`). Git tests run real git through `GitTestEnvironment`'s isolated runner and never read the owner's global or system git config; no test uses a credential helper, opens a window, or contacts anything but `127.0.0.1`. A test that starts a process waits for it with a timeout.
- Run tests with `tools/test.sh <filter>` (the filter becomes `FullyQualifiedName~<filter>`). Build with `tools/build.sh --warnings <project>` (without `--warnings` the script hides warning text).
- Format every changed `.cs` file with `csharpier format <files>` before committing (the standalone CLI, not `dotnet csharpier`).
- Commits: `<type>(<scope>): <subject>`, imperative, ≤50 characters, local only. Never push.
- `docs/superpowers/` is git-ignored: this plan file is tracked because it was force-added; `.superpowers/` holds run logs.

## Contracts

All paths are relative to the darkraise-framework root. Program-contract names (`docs/superpowers/specs/2026-10-05-sourced-program-contracts.md` in the Sourced repository, section 3 "F4") are reproduced exactly; members marked *(plan addition)* are additive public members the program contracts do not list.

**Consumed from plan F0** (all on `master` before Task 1)
- `Darkraise.Git.Execution`: `GitExecutable`; `GitRunnerOptions { string? AskpassExecutable; string? AskpassPipeName; GitIsolation? Isolation; }`; `GitIsolation(string HomeDirectory) { string UserName; string UserEmail; }`; `GitEnvironment { const string AskpassPipeVariable = "DARKRAISE_ASKPASS_PIPE"; const string OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID"; internal static void Apply(IDictionary<string, string?> environment, GitRunnerOptions options, bool isRead, string operationId); internal static IReadOnlyList<string> BuildArguments(IReadOnlyList<string> commandArguments, bool isRead, GitIsolation? isolation); }` — the isolated runner passes `-c core.autocrlf=false -c commit.gpgsign=false -c init.defaultBranch=main -c protocol.file.allow=always`, which beat repository config; `GitProgress(string Phase, int? Percent, string Line)`; `GitInvocation`, `GitRunResult`, `GitCommandException`, `GitRunner`, `GitProcess` (F0 Task 5; Tasks 1-2 below quote the code they change).
- `Darkraise.Git.Layout`: `RepositoryLayout(string? WorkTree, string GitDir, string CommonDir, bool IsBare, bool IsLinkedWorktree, bool IsSubmodule, ObjectFormat ObjectFormat, RefStorage RefStorage) { string CommandDirectory; }`; `RepositoryLocator.OpenAsync(GitRunner, string path, CancellationToken)` → `RepositoryOpenResult { RepositoryLayout? Layout; bool Success; string? Message; }`.
- `Darkraise.Git.Log`: `ChangeKind { Added, Modified, Deleted, Renamed, Copied, TypeChanged, Unmerged, Unknown }`; `FileChange(ChangeKind Kind, string Path, string? OldPath, int? Similarity)`; `internal static class NameStatusParser { static IReadOnlyList<FileChange> Parse(ReadOnlySpan<byte> output); }`.
- `tests/Darkraise.Tests/Git/GitTestEnvironment.cs`: `GitTestEnvironment { string Root; string Home; GitRunner Runner; string CreateDirectory(string); Task<string> GitAsync(string workingDirectory, params string[] arguments); Task<string> InitRepositoryAsync(string name, params string[] initArguments); Task<string> CommitFileAsync(string repository, string relativePath, string content, string message, params string[] commitArguments); }` — `GitAsync` runs as a write and returns stdout without trailing newlines; this plan does not modify it.

**Consumed from plan F3** (on `master` before Task 1)
- `Darkraise.Git.Diff`: `DiffLineKind { Context, Added, Deleted, NoNewlineMarker }`; `DiffLine(DiffLineKind Kind, int? OldLine, int? NewLine, string Text)` (`Text` excludes the marker and `\n`, keeps a trailing `\r`; a no-newline marker follows the line it applies to); `DiffHunk(int OldStart, int OldCount, int NewStart, int NewCount, string Header, IReadOnlyList<DiffLine> Lines)`; `FileDiff(string? OldPath, string? NewPath, ChangeKind Kind, bool IsBinary, string? OldMode, string? NewMode, int? Similarity, IReadOnlyList<DiffHunk> Hunks, bool IsTruncated)`; `DiffOptions { int ContextLines = 3; bool IgnoreWhitespace; int MaxLines = 5000; int MaxBytes = 1_048_576; }`; `UnifiedDiffParser.Parse(ReadOnlySpan<byte>, DiffOptions)` and `internal Parse(ReadOnlySpan<byte>, DiffOptions, int fallbackCodePage)`; `GitDiff` with private helpers `RunAsync(GitRunner, RepositoryLayout, IReadOnlyList<string>, CancellationToken)` → `Task<byte[]>` (throws `GitCommandException`) and `Literal(IEnumerable<string>)` (yields `--` then `:(literal)<path>`), and `internal static string[] PatchArguments(DiffOptions options)`.
- `Darkraise.Git.State`: `OperationKind { None, Merge, Rebase, CherryPick, Revert, Bisect }`; `OperationStateReader.Read(RepositoryLayout)` → `OperationState` (files only).
- `Darkraise.Git.Diff`: `internal static class GitQuotedPath { static string Read(ReadOnlySpan<byte> text); }` (C-unquotes a quoted name, passes a plain one through).
- `Darkraise.Git.Watching`: `RepositoryWatcher(RepositoryLayout, RepositoryWatcherOptions?) { event EventHandler<RepositoryChangedEventArgs>? Changed; IDisposable SuppressDuringWrite(); void Start(); }`, `RepositoryWatcherOptions { TimeSpan Debounce; }`, `RepositoryChangeKind.Full` — suppression swallows events until disposed, then raises one `Full`.

**`src/Darkraise/Git/Execution/GitInvocation.cs`, `GitRunner.cs`** (Task 1; program contract F4)
- `GitInvocation` gains `string? OperationId { get; init; }`; `GitRunResult` gains `string OperationId { get; init; } = ""`. The runner uses the given id or a new 32-hex-digit GUID, sets `DARKRAISE_GIT_OPERATION_ID` to it, and puts it on the result.

**`src/Darkraise/Git/Execution/GitRunnerOptions.cs`, `GitRunner.cs`** (Task 2; program contract F4)
- `public interface IGitRunObserver { void OnStarted(GitRunStarted run); void OnCompleted(GitRunCompleted run); }`; `public sealed record GitRunStarted(string OperationId, string WorkingDirectory, IReadOnlyList<string> Arguments, DateTimeOffset StartedAt)`; `public sealed record GitRunCompleted(string OperationId, int? ExitCode, bool Cancelled, TimeSpan Duration, string StandardError, string? StandardOutputPreview)`; `GitRunnerOptions` gains `IGitRunObserver? Observer { get; init; }`.
- Semantics: every `OnStarted` (caller's thread, before git starts; `Arguments` is the full argv) is followed by exactly one `OnCompleted`, which may run on any thread (usually a thread-pool thread; a UI observer marshals to its own). `RunAsync` reports the first `GitRunner.OutputPreviewBytes` (*internal const, 4096*) bytes of stdout decoded as UTF-8 (`""` when git printed nothing); `Start` reports `null` because the caller reads stdout. A run cancelled through its token, or stopped by disposing its `GitProcess` before git exited, reports `Cancelled = true` and `ExitCode = null`. A run that cannot start reports `ExitCode = null`, `Cancelled = false`, the exception message as `StandardError`, and rethrows. Observer exceptions are swallowed.

**`src/Darkraise/Git/Execution/GitRunnerOptions.cs`, `GitEnvironment.cs`** (Task 3; *plan addition*)
- `GitIsolation` gains `IReadOnlyList<string> ExtraConfig { get; init; } = []` — `key=value` settings passed as `-c` after the fixed isolation settings, so they win. Tests use it for `core.autocrlf=true` and `commit.gpgsign=true`.

**`src/Darkraise/Git/Execution/PathspecArguments.cs`** (Task 4; program contract F4)
- `public static class PathspecArguments { const int InlineLimit = 100; internal const int InlineCharacterLimit = 8000; static (IReadOnlyList<string> Arguments, ReadOnlyMemory<byte>? StandardInput) Build(IReadOnlyList<string> paths); }` — every path becomes `:(literal)<path>`; inline form `["--", ...]` with no stdin when there are at most 100 paths and their total length (each `:(literal)` + path + 1) is at most 8,000; otherwise `["--pathspec-from-file=-", "--pathspec-file-nul"]` with the NUL-terminated list as UTF-8 stdin. An empty list, an empty path or a path holding NUL throws `ArgumentException`. Callers append `Arguments` after their own options.

**`src/Darkraise/Git/Errors/GitOperationResult.cs`, `GitErrorClassifier.cs`** (Task 5; program contract F4)
- `public enum GitErrorKind { None, AuthenticationFailed, Conflict, IndexLocked, NonFastForward, DubiousOwnership, HookFailed, SigningFailed, FileLocked, FilenameTooLong, NetworkFailure, NothingToCommit, Unknown }`
- `public sealed record GitOperationResult(GitRunResult Run, GitErrorKind Error) { bool Success => Error == GitErrorKind.None; static GitOperationResult From(GitRunResult run); }` (`From` is a *plan addition*: `new(run, GitErrorClassifier.Classify(run))`)
- `public static class GitErrorClassifier { static GitErrorKind Classify(GitRunResult result); static string? LockPath(GitRunResult result); internal static string? Subcommand(IReadOnlyList<string> arguments); }` — `None` whenever the exit code is 0; otherwise the first rule that matches, in the order of the enum's table in Task 5 (stderr, plus stdout for conflicts and "nothing to commit"); `HookFailed` for remote "hook declined", for `commit` exiting 1 without "Aborting commit", and for a `push` that "failed to push some refs" with no `[rejected]`/`[remote rejected]` ref; `Unknown` otherwise. `LockPath` (*plan addition*) returns the lock file named by `Unable to create '<path>.lock': File exists` (forward slashes, as git printed it), or null, so the host removes exactly that file.

**`src/Darkraise/Git/Status/GitStatus.cs`** (Task 7; program contract F4)
- `[Flags] public enum FileState { None = 0, Modified = 1, Added = 2, Deleted = 4, Renamed = 8, Copied = 16, TypeChanged = 32, Unmerged = 64 }`; `[Flags] public enum SubmoduleChange { None = 0, CommitChanged = 1, ModifiedContent = 2, UntrackedContent = 4 }`; `public sealed record StatusEntry(string Path, string? OriginalPath, FileState Index, FileState WorkTree, bool IsUntracked, bool IsConflicted, SubmoduleChange Submodule)`; `public sealed record BranchStatus(string? Head, string? Upstream, int Ahead, int Behind, bool IsDetached)`; `public sealed record StatusSnapshot(BranchStatus Branch, IReadOnlyList<StatusEntry> Entries)`; `public sealed record StatusOptions { bool IncludeUntracked = true; bool IgnoreSubmoduleDirt; }`; `public static class GitStatus { static Task<StatusSnapshot> ReadAsync(GitRunner runner, RepositoryLayout layout, StatusOptions? options = null, CancellationToken cancellationToken = default); internal static StatusSnapshot Parse(ReadOnlySpan<byte> output); }`
- Semantics: `status --porcelain=v2 -z --branch --renames --untracked-files=all|no --ignore-submodules=none|dirty`, run as a read; entries in git's order (tracked, then untracked); `Head` is the branch name, null when detached; `Upstream` is short (`origin/main`), `Ahead`/`Behind` 0 when there is no `branch.ab` line (no upstream, or upstream gone); an intent-to-add file is `Index = None, WorkTree = Added`; a conflicted entry has `IsConflicted`, and `Index`/`WorkTree` hold `Unmerged` plus `Added` or `Deleted` for each side's `A`/`D` (`UU` is `Unmerged` on both); throws `GitCommandException` when git fails and `FormatException` for a malformed record.

**`src/Darkraise/Git/Diff/GitDiff.cs`** (Task 8; program contract F4)
- `GitDiff` gains `static Task<FileDiff?> ReadWorkTreeAsync(GitRunner runner, RepositoryLayout layout, string path, bool staged, DiffOptions options, CancellationToken cancellationToken = default)` and `static Task<FileDiff?> ReadUntrackedAsync(GitRunner runner, RepositoryLayout layout, string path, DiffOptions options, CancellationToken cancellationToken = default)`.
- Semantics: unstaged is `diff-files` (index against work tree); staged is `diff-index --cached --ita-invisible-in-index -M` against HEAD, or against the empty tree of the repository's object format on an unborn branch; a staged rename is found by name-status first and read with both paths; null when the path has no change, when it is conflicted (name-status `U`), or, without `IgnoreWhitespace`, when only its stat data changed; with `IgnoreWhitespace` a whitespace-only change is a hunk-less entry, and so is a stat-only change (the two cannot be told apart; `GitStatus` does not list a stat-only change). Untracked: `diff --no-index` against `/dev/null` with pinned prefixes and no external diff or textconv (git still converts the file as `git add` would, so CRLF reads as LF under `core.autocrlf=true`); null when the file is missing; a file larger than `MaxBytes` is returned truncated without running git; throws `InvalidOperationException` for a bare repository.

**`src/Darkraise/Git/Staging/PartialPatchBuilder.cs`** (Task 9; program contract F4)
- `public enum ApplyMode { Stage, Unstage, DiscardWorkTree }`; `public readonly record struct DiffLineRef(int Hunk, int Line)` (indexes into `FileDiff.Hunks` and `DiffHunk.Lines`); `public static class PartialPatchBuilder { static byte[] Build(FileDiff diff, IReadOnlySet<DiffLineRef> selected, ApplyMode mode); static byte[] BuildHunk(FileDiff diff, int hunkIndex, ApplyMode mode); static bool CanPartiallyApply(FileDiff diff); }`
- Semantics: `CanPartiallyApply` is false for binary, truncated or hunk-less diffs, kinds other than `Modified`/`Added`/`Deleted`, gitlinks (`160000`), mode changes, and LFS pointers (a line starting `version https://git-lfs.github.com/spec/v1`); `Build` throws `ArgumentException` for those. Only `Added`/`Deleted` lines count as selected. `Stage` builds a forward patch (unselected deletions become context in place, unselected additions are dropped); `Unstage` and `DiscardWorkTree` build a patch applied in reverse (unselected additions become context, unselected deletions are dropped). Headers are recounted; a context line without a final newline that kept lines now follow is rewritten as `-line` + marker + `+line`, and a restored line without newline that kept lines follow loses its marker. An added file is written as a new file except for a reverse partial selection (a modification); a deleted file is written as a deletion except for a forward partial selection. Paths are C-quoted when they hold `"`, `\` or control characters, and `---`/`+++` names holding a space get a trailing tab, as git writes them. Returns an empty array when the selection changes nothing. Diffs must be read with `IgnoreWhitespace = false`; text is written back as UTF-8.

**`src/Darkraise/Git/Staging/GitStaging.cs`** (Task 10; program contract F4)
- `public static class GitStaging { static Task<GitOperationResult> StageAsync(GitRunner, RepositoryLayout, IReadOnlyList<string> paths, CancellationToken = default); static Task<GitOperationResult> UnstageAsync(GitRunner, RepositoryLayout, IReadOnlyList<string> paths, CancellationToken = default); static Task<GitOperationResult> DiscardAsync(GitRunner, RepositoryLayout, IReadOnlyList<string> paths, bool includeUntracked, CancellationToken = default); static Task<GitOperationResult> ApplyPatchAsync(GitRunner, RepositoryLayout, byte[] patch, ApplyMode mode, CancellationToken = default); static Task<string?> CreateSnapshotAsync(GitRunner, RepositoryLayout, CancellationToken = default); }`
- Semantics: `add`, `reset -q` (works on an unborn branch), both through `PathspecArguments`. `DiscardAsync` reads status first, restores tracked work-tree changes with `restore --worktree` (staged changes stay), and only with `includeUntracked` removes intent-to-add entries (`rm --cached`) and deletes untracked and intent-to-add files (`clean -f`, whose `-- :(literal)<path>` arguments are built in runs of at most 100 paths and 8,000 characters because `clean` has no `--pathspec-from-file`); conflicted and unchanged paths are skipped; when nothing needed discarding the result is a synthetic success whose `Run.Arguments` is empty. `ApplyPatchAsync` first refuses a patch that holds a non-ASCII byte when either side of the diff it came from is not valid UTF-8 (Stage and DiscardWorkTree: the index blob `:<path>` and the work-tree file; Unstage: `HEAD:<path>` and `:<path>`; a side without the file is skipped): the result is a synthetic failure (`Run.Arguments` empty, exit code 1, `StandardError` starting "'<path>' is not UTF-8 text", `Error = Unknown`), because the builder writes UTF-8 and git would store the lines it does not have to match transcoded. Otherwise it runs `apply --whitespace=nowarn` plus `--cached` (Stage, Unstage), `--reverse` (Unstage, DiscardWorkTree), and `--ignore-whitespace` for DiscardWorkTree when the effective `core.autocrlf` is true; an empty patch throws `ArgumentException`. `CreateSnapshotAsync` returns a `stash create` SHA (index and tracked changes, not untracked files), null when nothing changed or HEAD is unborn, and throws `GitCommandException` when git fails. All writes run with `IsRead = false`.

**`src/Darkraise/Git/Commits/GitCommits.cs`** (Task 12; program contract F4)
- `public sealed record CommitRequest(string Message) { bool Amend; bool AllowEmpty; bool? Sign; bool NoVerify; }` (init-only); `public static class GitCommits { static Task<GitOperationResult> CreateAsync(GitRunner, RepositoryLayout, CommitRequest request, CancellationToken = default); static Task<string?> ReadTemplateAsync(GitRunner, RepositoryLayout, CancellationToken = default); static Task<string?> ReadHeadMessageAsync(GitRunner, RepositoryLayout, CancellationToken = default); internal static byte[] EncodeMessage(string message); }`
- Semantics: `commit -F -` with the message as UTF-8 (no BOM, CRLF normalised to LF) on stdin, then `--amend`, `--allow-empty`, `-S` / `--no-gpg-sign` (Sign true / false; null follows `commit.gpgsign`), `--no-verify`, in that order; hooks run (prepare-commit-msg may edit the message); git's default `-F` cleanup keeps `#` lines. `ReadTemplateAsync` reads the file `commit.template` names (`--type=path`; relative to the work tree), null when unset or missing. `ReadHeadMessageAsync` returns HEAD's full message without trailing newlines, null on an unborn branch.

**`src/Darkraise/Git/Remotes/GitRemoteOperations.cs`** (Task 13; program contract F4)
- `public enum PullMode { FastForwardOnly, Rebase, Merge }`; `public sealed record FetchRequest { string? Remote; bool All; bool Prune; bool Tags; }`; `public sealed record PullRequest(string Remote, string Branch) { PullMode Mode = PullMode.FastForwardOnly; bool AutoStash; }`; `public sealed record PushRequest(string Remote, string LocalBranch) { string? RemoteBranch; bool SetUpstream; bool ForceWithLease; bool Tags; }`; `public static class GitRemoteOperations { static Task<GitOperationResult> FetchAsync(GitRunner, RepositoryLayout, FetchRequest, IProgress<GitProgress>? progress = null, CancellationToken = default); static Task<GitOperationResult> PullAsync(GitRunner, RepositoryLayout, PullRequest, IProgress<GitProgress>? progress = null, CancellationToken = default); static Task<GitOperationResult> PushAsync(GitRunner, RepositoryLayout, PushRequest, IProgress<GitProgress>? progress = null, CancellationToken = default); }`
- Semantics: all pass `--progress` and `--end-of-options` before names; fetch `[--prune --no-prune-tags] [--tags] (--all | <remote> | nothing)` (`--no-prune-tags` keeps a user's `fetch.pruneTags` from deleting local-only tags); pull `--no-rebase --ff-only` / `--rebase` / `--no-rebase --ff --no-edit`, then `--autostash` or `--no-autostash`, then `<remote> <branch>`; push `[--set-upstream] [--force-with-lease --force-if-includes] [--tags] <remote> refs/heads/<local>:refs/heads/<RemoteBranch ?? local>` (`--force-if-includes` refuses to overwrite remote work that a background fetch brought in but the branch never integrated; git rejects it as "remote ref updated since checkout", classified `NonFastForward`).

**`src/Darkraise/Git/Credentials/CredentialPrompt.cs`** (Task 14; program contract F4 for the public types)
- `public enum CredentialPromptKind { Username, Password, Passphrase, Confirmation, Other }`; `public sealed record CredentialPrompt(string OperationId, string Text, CredentialPromptKind Kind)`; `public interface IGitCredentialPrompt { Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken); }` (null cancels)
- `internal static class AskpassProtocol { const int MaxStringBytes = 64 * 1024; const byte Answered = 1; const byte Cancelled = 0; static Task WriteStringAsync(Stream, string, CancellationToken); static Task<string> ReadStringAsync(Stream, CancellationToken); static CredentialPromptKind Classify(string text); }` — a string is a little-endian `Int32` byte count then UTF-8; request = operation id, prompt text; response = status byte, answer string; oversized strings throw `InvalidDataException`, a short read `EndOfStreamException`

**`src/Darkraise/Git/Credentials/AskpassServer.cs`, `AskpassClient.cs`** (Task 15; program contract F4)
- `public sealed class AskpassServer : IAsyncDisposable { AskpassServer(IGitCredentialPrompt prompt, string? pipeName = null); string PipeName; TimeSpan PromptTimeout { get; init; } = 5 min (plan addition); void Start(); ValueTask DisposeAsync(); internal void FailInstanceCreationForTest(int count); }` — default pipe name `darkraise-askpass-<pid>-<guid>`; current user only; each connection served on its own task; a prompt that is cancelled, fails, times out or is still open at `DisposeAsync` answers "cancelled"; a pipe instance that cannot be created (`IOException`, `UnauthorizedAccessException`) is retried every 100 ms until the server stops, so the accept loop never ends silently; `Start` is idempotent and throws `ObjectDisposedException` after disposal
- `public static class AskpassClient { static bool IsHelperInvocation(); static int Run(string[] args); internal static Task<int> RunAsync(string[] args, string? pipeName, string? operationId, Stream output, TimeSpan connectTimeout, TimeSpan responseTimeout); internal static readonly TimeSpan ConnectTimeout = 5 s; internal static readonly TimeSpan ResponseTimeout = 15 min; }` — `IsHelperInvocation` is true when `DARKRAISE_ASKPASS_PIPE` is set and non-empty; `Run` sends `DARKRAISE_GIT_OPERATION_ID` and the arguments joined by spaces, writes the answer plus `\n` (UTF-8, no BOM) to stdout and returns 0, or returns 1 on cancel, timeout, no server or a protocol error

**`tests/Darkraise.Tests.AskpassHost/`** (Task 16)
- An `Exe` project referencing core `Darkraise` whose `Program` returns `AskpassClient.Run(args)` when `AskpassClient.IsHelperInvocation()`, else writes to stderr and returns 2. `Darkraise.Tests` references it, so the build copies `Darkraise.Tests.AskpassHost.exe` next to the test assembly; tests find it at `Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.AskpassHost.exe")`.

**`tests/Darkraise.Tests/Git/BasicAuthGitServer.cs`** (Task 17)
- `internal sealed class BasicAuthGitServer : IAsyncDisposable { BasicAuthGitServer(string root, string user, string password); int Port; int AuthorizedRequests; string Url(string relativePath); }` — serves files under `root` on `127.0.0.1` over git's dumb HTTP protocol, answering 401 with `WWW-Authenticate: Basic` until the right credentials arrive

**`src/Darkraise/Git/Writing/GitWriteQueue.cs`** (Task 18; program contract F4)
- `public sealed class GitWriteQueue { static GitWriteQueue For(RepositoryLayout layout); Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default); }` — one instance per full common-dir path, compared case-insensitively and without a trailing separator, kept for the life of the process; operations run one at a time in the order queued; a token cancelled while waiting removes the operation without running it; a running operation gets the token and the next one starts when it ends however it ends; not reentrant.

**`src/Darkraise/Git/State/GitOperationControl.cs`** (Task 20; program contract F4, amended 2026-10-06)
- `public static class GitOperationControl { static Task<GitOperationResult> AbortAsync(GitRunner runner, RepositoryLayout layout, OperationKind kind, CancellationToken cancellationToken = default); }` — `merge --abort`, `rebase --abort`, `cherry-pick --abort`, `revert --abort`, `bisect reset` for `Merge`, `Rebase`, `CherryPick`, `Revert`, `Bisect`, run as a write in `CommandDirectory`; `None` throws `ArgumentOutOfRangeException`; a kind with nothing in progress is git's failure ("There is no merge to abort", `Unknown`). The program contracts name no namespace; it sits in F3's `Darkraise.Git.State` beside `OperationKind`. F5's `GitBranching.AbortAsync` delegates to it.

## Assumptions (evidence)

- Git 2.53.0.windows.2, .NET SDK 10.0.401, csharpier 1.2.6 (checked 2026-10-06).
- **Every code block in this plan was compiled and run on 2026-10-06** in a scratch copy outside every repository: the scratch tree plan F3's planner built on 2026-10-05 (darkraise-framework `master` with F0's and F3's code blocks applied, `tools/test.sh Darkraise.Tests.Git` 278 passed, 1 skipped), copied, with this plan's files added. The plan's code blocks are generated from those files after `csharpier format`, not retyped; the four F0 and one F3 source files this plan changes matched their plans' code blocks byte for byte before the change. Results: every task's expected count below is what that run printed; `dotnet test --filter FullyQualifiedName~Darkraise.Tests.Git` passed 481 with 1 skipped (the 278 of F0 and F3 plus this plan's 203), through the real `Darkraise.Tests` project with the new host project referenced; the timing-sensitive suites (askpass, write queue, suppression, run observer, F3's watcher; 54 tests) passed three consecutive runs; the build listed no warning in any file this plan adds or changes. The intermediate states after Task 1 (20 tests: 4 new, F0's 9 runner and 7 log tests) and after Task 2 (29 tests) were built and run in a second copy, because those tasks replace whole files that later tasks change again. After review round 1 (2026-10-06) the changed code was verified the same way: all 481 again, the timing suites three more times, and the Task 2 state once more. F1 and F2 were not in the scratch copy; neither changes a file this plan touches (checked by grep of their plans, 2026-10-06), but they add tests, so Task 21 counts relative to the Task 1 baseline.
- Mutation checks, same scratch copy, 2026-10-06: each mutation was applied alone, rebuilt, and the named test run. Removing `_abandoned = true` fails `A_stream_its_owner_stops_early_is_reported_as_cancelled` (Task 2); disabling the forward newline fix-up fails `A_line_added_after_a_last_line_without_newline` and the reverse one fails `Restoring_a_deleted_last_line_without_newline_before_a_kept_addition` (Task 11); serving askpass connections one at a time fails `Prompts_from_parallel_operations_are_served_at_the_same_time`, and dropping the `WaitAsync` on the host's prompt fails `An_unanswered_prompt_times_out_as_a_cancel` (Task 15; that test first hung in its disposal under this mutation, so it now bounds `DisposeAsync` to 10 seconds); taking the semaphore out of the queue fails `Operations_never_overlap` (Task 18); treating an intent-to-add file as tracked fails `Discarding_with_untracked_files_deletes_them_and_intent_to_add_files` (Task 10); dropping `--renames` fails `Renames_are_reported_even_when_the_user_turned_them_off` (Task 7). Removing `--ita-invisible-in-index` failed `An_intent_to_add_file_shows_all_its_lines_as_unstaged` during development (Task 8). After review round 1: removing the UTF-8 check from `ApplyPatchAsync` fails `Lines_of_a_file_that_is_not_utf8_are_refused` (Task 11); dropping `--no-prune-tags` fails `Fetching_can_prune_take_tags_and_visit_every_remote` and dropping `--force-if-includes` fails `A_lease_refuses_remote_work_that_was_fetched_but_never_integrated` (Task 13); no longer retrying a failed pipe creation fails `A_failing_pipe_creation_is_retried_rather_than_ending_the_server` (Task 15); no longer skipping a conflicted path fails `Unchanged_and_conflicted_paths_have_no_diff` (Task 8).
- `status --porcelain=v2 -z --branch` (probes, 2026-10-06): headers `# branch.oid <sha>|(initial)`, `# branch.head <name>|(detached)`, `# branch.upstream <short>`, `# branch.ab +A -B` (absent when the upstream is gone); records `1 XY sub mH mI mW hH hI path`, `2 XY sub mH mI mW hH hI R100 path` followed by the original path as its own NUL record, `u XY sub m1 m2 m3 mW h1 h2 h3 path` (seen: `AA`, `UU`, `DU`, `UD`), `? path`; an intent-to-add file is `1 .A N... 000000 000000 100644`; the submodule field is `N...` or `S<C|.><M|.><U|.>` (seen `SC..`, `S.M.`, `S..U`, `S.MU`, `SCM.`), and `--ignore-submodules=dirty` keeps only `C`; `--untracked-files=all` lists files inside untracked directories; `--renames` overrides `status.renames=false`.
- Working-tree diffs (probes, 2026-10-06): `diff-files -p` prints nothing for a file whose stat data changed but content did not (`--name-status` still lists it, so `ReadWorkTreeAsync` returns null for it); `diff-index --cached` shows an intent-to-add file as a staged empty new file unless `--ita-invisible-in-index` is given; `diff-files`, `diff-index` ignore `diff.noprefix`, `diff.mnemonicPrefix`, `diff.external` and `diff.relative` (Task 8 test); `diff --no-index -- /dev/null <path>` works on Windows, prints `new file mode 100644` and `+++ b/<path>\t` for a name with a space, and exits 1 when the files differ; the empty tree is `4b825dc642cb6eb9a060e54bf8d69288fbee4904` (SHA-1) and `6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321` (SHA-256, `git hash-object -t tree /dev/null` in a SHA-256 repository).
- `git apply` (probes, 2026-10-06): `--cached` accepts a `new file mode` patch for an intent-to-add entry and for a path absent from the index, and a modification patch from an empty old side; `--reverse` of a whole new-file patch deletes the work-tree file. With `core.autocrlf=true` on a CRLF work tree, a discard patch with LF lines applies with and without `--ignore-whitespace` and the file keeps its CRLF endings (git's `read_old_data` converts the work-tree file with `convert_to_git` unless the patch's old side holds CRs). Decision: `ApplyPatchAsync` still adds `--ignore-whitespace` for a discard under `core.autocrlf=true`, because spec 6.1 requires it and the Task 11 CRLF test shows it changes nothing; the extra `git config --get core.autocrlf` run costs one process per discard.
- Partial-selection semantics, decided here: an unselected deletion stays where it was, so staging `-3 +three` out of `-3 -4 +three +four` yields `4` then `three` (GitHub Desktop's in-place rule; Task 11 pins it).
- Non-UTF-8 files (corrected after review round 1): `FileDiff` carries no encoding, and F3 decodes a whole file section with a fallback code page when any of its lines is not UTF-8, so a patch built from it re-encodes text as UTF-8. git rejects such a patch only where it has to match lines (context, and the lines a mode removes); the lines a patch writes (additions when staging, restored deletions when unstaging or discarding) would be stored transcoded, silently, and a new file has nothing to match at all. `GitStaging.ApplyPatchAsync` therefore refuses a patch with a non-ASCII byte when either side of the diff it came from is not valid UTF-8 (Task 10; Task 11's `Lines_of_a_file_that_is_not_utf8_are_refused` covers an untracked Latin-1 file and a tracked ASCII file gaining a Latin-1 line, and fails when the check is removed). ASCII-only patches round-trip under any fallback code page, so they skip the check. The refusal is conservative for a file with a `working-tree-encoding` attribute (git converts it to UTF-8 for the diff, but its work-tree bytes are not UTF-8): such a file stages only as a whole.
- Discard (probes, 2026-10-06): `git restore` on an intent-to-add path empties the file instead of removing it, hence the status-driven split in `DiscardAsync`; `git restore` on an untracked path fails with "pathspec ... did not match"; `git clean` has no `--pathspec-from-file` but accepts `:(literal)` pathspecs; `restore --staged` fails on an unborn branch ("could not resolve 'HEAD'") while `reset -q -- <path>` works; `add`, `reset`, `restore` and `rm` accept `--pathspec-from-file=- --pathspec-file-nul` with `:(literal)` entries, and `ls-files` does not. `git stash create` prints nothing for a clean tree, ignores untracked files, and exits 1 with "You do not have the initial commit yet" on an unborn branch.
- Adjacent finding for Sourced plan A3 (reported to the controller): spec section 2 backs up a discard with "a `git stash create` object or a patch"; `stash create` does not hold untracked files, so discarding untracked files needs another backup (copying the files) in A3.
- Commit (probes, 2026-10-06): with `-F`, git's default cleanup is `whitespace`, so `#` lines stay (and an all-blank message aborts with "Aborting commit due to empty commit message.", exit 1); a failing `pre-commit` or `commit-msg` hook prints only its own output and git exits 1, and a failing `pre-push` hook prints its output and "error: failed to push some refs" with no `[rejected]` line — git names no hook, hence the command-based `HookFailed` rule; a missing `gpg.program` gives "error: gpg failed to sign the data" (exit 128) and an SSH signing key that cannot be read gives "error: Couldn't load public key ..." (exit 128). The tests never run the real `gpg` (it could start a `gpg-agent` that outlives the test); they point `gpg.program` at a missing program.
- Error texts (probes, 2026-10-06, git 2.53 under `LC_ALL=C.UTF-8`; every row of Task 5's theory is copied from them): index lock "Unable to create '...index.lock': File exists."; conflicts on stdout ("CONFLICT (content): ...", "Automatic merge failed") and, for rebase, "error: could not apply" on stderr; push "! [rejected] main -> main (fetch first)" / "(stale info)"; pull "fatal: Not possible to fast-forward, aborting."; remote hook "! [remote rejected] main -> main (pre-receive hook declined)"; "nothing to commit, working tree clean" and "nothing added to commit but untracked files present" on stdout; HTTP without credentials "could not read Username for '...': terminal prompts disabled", wrong credentials "Authentication failed for '...'"; closed port "Failed to connect to 127.0.0.1 port 1 after 2022 ms: Could not connect to server", unknown host "Could not resolve host"; a file held open with `FileShare.None` makes `checkout -- <path>` fail with "unable to unlink old '<path>': Invalid argument" (exit 255), `rm` with "git rm: '<path>': Invalid argument", `stash` with "open(\"<path>\"): Permission denied"; `core.longpaths=false` with a path over 260 characters gives "cannot create directory at '...': Filename too long". Dubious ownership: `GIT_TEST_ASSUME_DIFFERENT_OWNER=1` produced "fatal: detected dubious ownership in repository at '...'"; that variable is process-wide, so Task 6 has no live case for it and Task 5 uses the recorded text.
- Askpass and credentials (probes, 2026-10-06): with `GIT_TERMINAL_PROMPT=0` git still runs `GIT_ASKPASS`; git starts `GIT_ASKPASS` directly, not through a shell (`GIT_ASKPASS='echo alice'` failed with "cannot spawn echo alice"), and a path with spaces works — this settles one of the spec's three unverified risks. Windows OpenSSH 9.5p2's `ssh-keygen -y` on a passphrase-protected key called `SSH_ASKPASS` (a `.cmd`) with `SSH_ASKPASS_REQUIRE=force` and `DISPLAY=1` (prompt "Enter passphrase: "), but could not start a shell script ("CreateProcessW failed error:193"); Git's own OpenSSH 10.2 called it with "Enter passphrase for \"k\": ". `ssh.exe` itself shares that prompt code but was not run against a server: **unverified**, so the spec's "Windows OpenSSH ignores SSH_ASKPASS" is contradicted only for `ssh-keygen`. Owner of the check: Sourced plan A3's manual acceptance, which connects with `core.sshCommand` pointing at `C:\Windows\System32\OpenSSH\ssh.exe` to an SSH remote with a passphrase-protected key (and an unknown host key) and confirms both prompts appear in-app. Git Credential Manager: with `GCM_INTERACTIVE=never` GCM fails ("Cannot prompt because user interactivity has been disabled") and git falls back to `GIT_ASKPASS`; GCM's behaviour with only `GIT_TERMINAL_PROMPT=0` would open a window and was not probed: **unverified**, left to the same A3 manual acceptance. (That probe let GCM store a test credential for `127.0.0.1:18754`; it was erased with `git credential-manager erase` the same day and `cmdkey /list` shows no `127.0.0.1` entry.)
- Untracked line staging under `core.autocrlf=true` (probe, 2026-10-06, raised by review round 1): `git diff --no-index -- /dev/null <path>` inside a repository reads the file through git's conversion, so a CRLF file diffs as LF lines and the staged lines land in the index as LF, exactly as `git add` would store them; staging through `add -N` gives the same patch. The direct route stays, and Task 11's `Crlf_lines_of_an_untracked_file_are_staged_normalised_under_autocrlf` pins it. Clean filters other than EOL conversion (LFS) were not probed through `--no-index`; an LFS-tracked untracked file is expected to show its raw content, so A3 offers whole-file staging for files with a `filter` attribute (**unverified**).
- The end-to-end askpass test uses git's dumb HTTP protocol (a static file server after `git update-server-info`) behind Basic authentication on `127.0.0.1`, chosen over SSH because no SSH server exists on the machine and the HTTP server is 120 lines of test code with no dependency; git's `ls-remote` and `fetch` both work over it (probe with a Python server, then the C# server, 2026-10-06). A referenced `Exe` project's apphost (`.exe`) is copied into the test output (scratch build, 2026-10-06), so `GIT_ASKPASS` is the helper's full exe path, as a real host passes its own exe.
- Remote operations (probes, 2026-10-06): `--progress` makes git print `Counting objects`/`Writing objects` progress to a pipe for local-path remotes too (fetch, pull and push); `--end-of-options` is accepted by fetch, pull and push; `push --set-upstream origin refs/heads/x:refs/heads/x` sets `branch.x.remote` and `branch.x.merge`.
- Tag pruning (probe, 2026-10-06, raised by review round 1): on git 2.53, `fetch --prune --tags` keeps a tag that exists only locally; what deletes it is `fetch.pruneTags=true` (or `remote.<name>.pruneTags`) together with `--prune`, and `--no-prune-tags` overrides that. `FetchAsync` passes `--no-prune-tags` whenever `Prune` is set, and Task 13's test sets `fetch.pruneTags=true` and asserts the local-only tag survives (it fails without the flag). Whether git 2.40-2.52 prunes tags for `--prune --tags` without the config is **unverified** (not installed); `--no-prune-tags` exists since 2.17.
- Force pushes (probe, 2026-10-06, raised by review round 1): after a background fetch brought the remote's new tip into `origin/main`, `push --force-with-lease` alone overwrote it ("forced update"); with `--force-if-includes` git refused with "! [rejected] main -> main (remote ref updated since checkout)" and the hint "Updates were rejected because the tip of the remote-tracking branch has been updated since the last checkout"; rewriting only one's own pushed commit (amend, no foreign work fetched) is still accepted. `--force-if-includes` needs git 2.30.
- Spec 7's locale test has two halves: a hook printing Vietnamese text is covered here (Tasks 6 and 12 assert the hook output arrives intact); a gpg key with a non-ASCII user ID needs a generated key and a running `gpg-agent`, so it is left to plan F7, which owns signing (`.Signing`).
- Contract interpretations, decided here: `BranchStatus.Head` is the branch name and null when detached; `Build` returns an empty array for a selection that changes nothing; `CreateSnapshotAsync` returns null on an unborn branch; `GitRunCompleted.ExitCode` is null for a cancelled run; `GitOperationControl` lives in `Darkraise.Git.State`. Additive public members not in the program contracts: `GitOperationResult.From`, `GitIsolation.ExtraConfig`, `AskpassServer.PromptTimeout` (recorded by the program contracts on 2026-10-06), and `GitErrorClassifier.LockPath` (added after review round 1) — the last is a new contract amendment request.
- Review round 1 (Opus judge, run by the controller; executability 17, coherence 18, coverage 16, assumptions 14, no Critical): every finding was fixed. Important: non-UTF-8 files refused before `git apply` (Task 10, test in Task 11); `--no-prune-tags` with `Prune` and `--force-if-includes` with `ForceWithLease` (Task 13, two tests); the untracked CRLF question answered by the probe above and a Task 11 test; `GitOperationControl.AbortAsync` added as Task 20 for the new program contract. Minor: `ReadWorkTreeAsync` returns null for a conflicted path also with `IgnoreWhitespace`, and documents stat-only changes under `-w` (Task 8); `OnCompleted` may run on any thread, and an early dispose marks a run cancelled only when git had not already exited (Task 2; the race the second change closes cannot be produced deterministically, so it has no test); `LockPath` exposes the lock file (Task 5, recorded and live tests); the askpass accept loop retries a failed pipe creation instead of ending, and the client disposes its pipe with `ConfigureAwait(false)` (Task 15); `git clean` pathspecs are built directly (Task 10); the owner of the `ssh.exe` check is named above. Task 13's risk was raised from 1 to 2 (it now carries the force-push safety), which makes it heavy and removes its Codex line.
- Codex executor lines: the Codex gate reported `usable=false reason=quota` on 2026-10-06 (until 2026-10-10, per the controller). The lines stay on the eligible tasks; if the gate is still closed at execution time, those tasks fall back to the agent on their `**Implementer:**` line. For the same reason the planner ran no Codex review round; the controller reviews the plan on an Opus judge seat.
- `plan-lint` may warn that the Execution line disputes the majority rule (8 of 21 tasks are heavy); the subagent mode follows the repository's standing rule quoted on the Execution line, as plans F0 to F3 do.

## Task index

1. Operation ids on runs
2. Run observer
3. Isolation config overrides for tests
4. Pathspec arguments
5. Operation results and error classification
6. Error classification against live git
7. Working-tree status
8. Working-tree and untracked diffs
9. Partial patch builder
10. Staging, discarding and snapshots
11. Line staging round trips
12. Commits
13. Fetch, pull and push
14. Askpass prompts and wire protocol
15. Askpass server and client
16. Askpass host executable
17. Askpass end to end through git
18. Write queue
19. Queued writes under watcher suppression
20. Abort an operation in progress
21. Documentation and final verification

---

### Task 1: Operation ids on runs

**Files:**
- Modify: `src/Darkraise/Git/Execution/GitInvocation.cs` (whole file)
- Modify: `src/Darkraise/Git/Execution/GitRunner.cs` (`GitRunner.Start`, `GitProcess` fields, constructor, `Start` and `CompleteAsync`)
- Test: `tests/Darkraise.Tests/Git/GitOperationIdTests.cs`

**Interfaces:**
- Consumes: F0's `GitInvocation`, `GitRunResult`, `GitRunner`, `GitProcess`, `GitEnvironment.OperationIdVariable`, `GitTestEnvironment` (Contracts, "Consumed from plan F0")
- Produces: `GitInvocation.OperationId`, `GitRunResult.OperationId` (Contracts, Task 1)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2: every git call in the engine goes through this code path.

- [ ] **Step 1: Confirm the prerequisites and create the branch**

Run this as one Bash call. Each check exits before the branch is created:

```bash
cd D:/Repositories/Personal/darkraise-framework || exit 1
test -z "$(git status --porcelain)" || { echo "STOP: the working tree is not clean"; exit 1; }
git switch -q master || exit 1
for file in src/Darkraise/Git/Execution/GitRunner.cs src/Darkraise/Git/Diff/GitDiff.cs src/Darkraise/Git/State/OperationStateReader.cs src/Darkraise/Git/Watching/RepositoryWatcher.cs tests/Darkraise.Tests/Git/GitTestEnvironment.cs; do
  test -f "$file" || { echo "STOP: $file is missing, so F0 or F3 is not on master"; exit 1; }
done
for branch in feat/git-engine-v0.1a feat/git-objects-v0.1b feat/git-history-v0.1b feat/git-browse-v0.2; do
  if git rev-parse -q --verify "$branch" >/dev/null; then
    git merge-base --is-ancestor "$branch" master || { echo "STOP: $branch is not merged into master"; exit 1; }
  fi
done
git switch -c feat/git-commit-loop-v0.3 master && echo "READY"
```

Expected: `READY`. Any `STOP:` line means stop and report it: the repository's standing rule forbids cutting a branch off a stale `master`.

- [ ] **Step 2: Record the test-suite baseline**

Run both commands as background tasks, one after the other, and wait for each to finish before going on: a test file added mid-run breaks the build, and parallel `tools/test.sh` runs kill each other's test hosts.

```bash
mkdir -p .superpowers/sdd/2026-10-05-darkraise-git-commit-loop-v0.3
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-commit-loop-v0.3/baseline-test.log 2>&1
tools/test.sh Darkraise.Tests.Git > .superpowers/sdd/2026-10-05-darkraise-git-commit-loop-v0.3/baseline-git.log 2>&1
tail -3 .superpowers/sdd/2026-10-05-darkraise-git-commit-loop-v0.3/baseline-git.log
```

Expected: each log ends with a summary. Note the `Passed:` number of the Git log; Task 21 expects exactly 203 more. Failures listed in the full log are pre-existing; Task 21 compares against it.

- [ ] **Step 3: Confirm the runner is still F0's**

```bash
grep -c 'GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, Guid.NewGuid().ToString("N"));' src/Darkraise/Git/Execution/GitRunner.cs
grep -c 'return GitProcess.Start(startInfo, arguments, invocation, cancellationToken);' src/Darkraise/Git/Execution/GitRunner.cs
grep -c 'return new GitProcess(process, job, arguments, invocation, cancellationToken);' src/Darkraise/Git/Execution/GitRunner.cs
grep -c 'return new GitRunResult(_arguments, _process.ExitCode, \[\], standardError, stopwatch.Elapsed);' src/Darkraise/Git/Execution/GitRunner.cs
grep -c 'OperationId' src/Darkraise/Git/Execution/GitInvocation.cs src/Darkraise/Git/Execution/GitRunner.cs
```

Expected: `1`, `1`, `1`, `1`, then both files with `:0`. Anything else means another plan changed the runner: stop and report what you found.

- [ ] **Step 4: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitOperationIdTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitOperationIdTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Prints the operation id git's own environment carries, so the test sees what an askpass helper would.
    private GitInvocation PrintOperationId(string? operationId) =>
        new(_environment.Root, ["-c", "alias.opid=!printf '%s' \"$DARKRAISE_GIT_OPERATION_ID\"", "opid"])
        {
            OperationId = operationId,
        };

    [Fact]
    public async Task A_given_operation_id_reaches_git_and_the_result()
    {
        var result = await _environment.Runner.RunAsync(PrintOperationId("op-42"));

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("op-42", result.OutputText);
        Assert.Equal("op-42", result.OperationId);
    }

    [Fact]
    public async Task A_missing_operation_id_is_generated_per_run()
    {
        var first = await _environment.Runner.RunAsync(PrintOperationId(null));
        var second = await _environment.Runner.RunAsync(PrintOperationId(null));

        Assert.Matches("^[0-9a-f]{32}$", first.OperationId);
        Assert.Equal(first.OperationId, first.OutputText);
        Assert.Equal(second.OperationId, second.OutputText);
        Assert.NotEqual(first.OperationId, second.OperationId);
    }

    [Fact]
    public async Task A_started_process_carries_its_operation_id_to_completion()
    {
        await using var process = _environment.Runner.Start(PrintOperationId("op-stream"));
        using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);

        var printed = await reader.ReadToEndAsync();
        var result = await process.Completion;

        Assert.Equal("op-stream", printed);
        Assert.Equal("op-stream", result.OperationId);
    }

    [Fact]
    public void Results_built_by_hand_have_an_empty_operation_id()
    {
        var result = new GitRunResult(["status"], 0, [], "", TimeSpan.Zero);

        Assert.Equal("", result.OperationId);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 5: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitOperationIdTests`
Expected: build fails with CS0117 (`GitInvocation` does not contain a definition for `OperationId`).

- [ ] **Step 6: Add the id to the invocation and the result**

Replace the whole of `src/Darkraise/Git/Execution/GitInvocation.cs` with:

```csharp
using System.Text;

namespace Darkraise.Git.Execution;

public sealed record GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments)
{
    public bool IsRead { get; init; } = true;

    public ReadOnlyMemory<byte>? StandardInput { get; init; }

    public IProgress<GitProgress>? Progress { get; init; }

    // Ties the run to its command-log entry and its askpass prompts; the runner generates one when null.
    public string? OperationId { get; init; }
}

public sealed record GitRunResult(
    IReadOnlyList<string> Arguments,
    int ExitCode,
    byte[] StandardOutput,
    string StandardError,
    TimeSpan Duration
)
{
    public string OperationId { get; init; } = "";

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

- [ ] **Step 7: Thread the id through the runner**

Make these six edits in `src/Darkraise/Git/Execution/GitRunner.cs`.

In `GitRunner.Start`, replace:

```csharp
        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, Guid.NewGuid().ToString("N"));

        return GitProcess.Start(startInfo, arguments, invocation, cancellationToken);
```

with:

```csharp
        var operationId = invocation.OperationId ?? Guid.NewGuid().ToString("N");
        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId);

        return GitProcess.Start(startInfo, arguments, invocation, operationId, cancellationToken);
```

In `GitProcess`, directly after the field `    private readonly IReadOnlyList<string> _arguments;`, insert:

```csharp
    private readonly string _operationId;
```

In the private `GitProcess` constructor, add the parameter `string operationId,` directly after `GitInvocation invocation,`, and directly after the line `        _arguments = arguments;` insert:

```csharp
        _operationId = operationId;
```

In `internal static GitProcess Start(...)`, add the parameter `string operationId,` directly after `GitInvocation invocation,`, and replace its last line:

```csharp
        return new GitProcess(process, job, arguments, invocation, cancellationToken);
```

with:

```csharp
        return new GitProcess(process, job, arguments, invocation, operationId, cancellationToken);
```

In `CompleteAsync`, replace:

```csharp
        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, stopwatch.Elapsed);
```

with:

```csharp
        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, stopwatch.Elapsed)
        {
            OperationId = _operationId,
        };
```

For checking only: after the edits the file is F0's with exactly these differences (`diff` of F0's version against the edited one):

```text
@@ -28,9 +28,10 @@
         };
         foreach (var argument in arguments)
             startInfo.ArgumentList.Add(argument);
-        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, Guid.NewGuid().ToString("N"));
+        var operationId = invocation.OperationId ?? Guid.NewGuid().ToString("N");
+        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId);
 
-        return GitProcess.Start(startInfo, arguments, invocation, cancellationToken);
+        return GitProcess.Start(startInfo, arguments, invocation, operationId, cancellationToken);
     }
 
     public async Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default)
@@ -52,6 +53,7 @@
     private readonly Process _process;
     private readonly JobObject _job;
     private readonly IReadOnlyList<string> _arguments;
+    private readonly string _operationId;
     private readonly CancellationTokenRegistration _cancellation;
 
     private GitProcess(
@@ -59,12 +61,14 @@
         JobObject job,
         IReadOnlyList<string> arguments,
         GitInvocation invocation,
+        string operationId,
         CancellationToken cancellationToken
     )
     {
         _process = process;
         _job = job;
         _arguments = arguments;
+        _operationId = operationId;
         StandardOutput = process.StandardOutput.BaseStream;
         _cancellation = cancellationToken.Register(static state => ((GitProcess)state!).Terminate(), this);
         Completion = CompleteAsync(invocation, cancellationToken);
@@ -78,6 +82,7 @@
         ProcessStartInfo startInfo,
         IReadOnlyList<string> arguments,
         GitInvocation invocation,
+        string operationId,
         CancellationToken cancellationToken
     )
     {
@@ -115,7 +120,7 @@
             throw;
         }
 
-        return new GitProcess(process, job, arguments, invocation, cancellationToken);
+        return new GitProcess(process, job, arguments, invocation, operationId, cancellationToken);
     }
 
     public async ValueTask DisposeAsync()
@@ -179,7 +184,10 @@
         await input.ConfigureAwait(false);
 
         cancellationToken.ThrowIfCancellationRequested();
-        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, stopwatch.Elapsed);
+        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, stopwatch.Elapsed)
+        {
+            OperationId = _operationId,
+        };
     }
 
     private async Task WriteInputAsync(ReadOnlyMemory<byte>? input)
```

- [ ] **Step 8: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.GitOperationIdTests
tools/test.sh Darkraise.Tests.Git.GitRunnerTests
```

Expected: PASS, 4 tests; then F0's runner tests still PASS, 9 tests.

- [ ] **Step 9: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitInvocation.cs src/Darkraise/Git/Execution/GitRunner.cs tests/Darkraise.Tests/Git/GitOperationIdTests.cs
git add src/Darkraise/Git/Execution/GitInvocation.cs src/Darkraise/Git/Execution/GitRunner.cs tests/Darkraise.Tests/Git/GitOperationIdTests.cs
git commit -m "feat(git): give every git run an operation id"
```

---

### Task 2: Run observer

**Files:**
- Modify: `src/Darkraise/Git/Execution/GitRunnerOptions.cs` (whole file)
- Modify: `src/Darkraise/Git/Execution/GitRunner.cs` (whole file)
- Test: `tests/Darkraise.Tests/Git/GitRunObserverTests.cs`

**Interfaces:**
- Consumes: Task 1's operation ids; F0's `GitRunner`, `GitProcess`, `JobObject`, `GitProgressParser`, `GitTestEnvironment` (Contracts)
- Produces: `IGitRunObserver`, `GitRunStarted`, `GitRunCompleted`, `GitRunnerOptions.Observer`, `GitRunner.OutputPreviewBytes` and their semantics (Contracts, Task 2)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2: the shared runner. The rewrite keeps every F0 behaviour (job-object kill, stderr drain while a progress observer throws, `Completion` throwing on cancellation) and adds: a private `StartCore` used by both `Start` and `RunAsync`, so `RunAsync` can report the stdout preview itself; `GitProcess.ReportCompleted`, guarded so each run reports once; and an `_abandoned` flag set when `DisposeAsync` stops a run early.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitRunObserverTests.cs`:

```csharp
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitRunObserverTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private sealed class RecordingObserver(bool throws = false) : IGitRunObserver
    {
        public ConcurrentQueue<GitRunStarted> Started { get; } = new();

        public ConcurrentQueue<GitRunCompleted> Completed { get; } = new();

        public void OnStarted(GitRunStarted run)
        {
            Started.Enqueue(run);
            if (throws)
                throw new InvalidOperationException("observer failed");
        }

        public void OnCompleted(GitRunCompleted run)
        {
            Completed.Enqueue(run);
            if (throws)
                throw new InvalidOperationException("observer failed");
        }
    }

    private GitRunner Runner(IGitRunObserver observer) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );

    private async Task<string> RepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    // sleep holds stdout and stderr open for 30 seconds; "ready" proves the tree is running.
    private static GitInvocation SlowAlias(string repository) =>
        new(repository, ["-c", "alias.slow=!sleep 30 & echo ready; wait", "slow"]);

    [Fact]
    public async Task A_run_is_reported_when_it_starts_and_when_it_completes()
    {
        var observer = new RecordingObserver();

        var result = await Runner(observer).RunAsync(new GitInvocation(_environment.Root, ["version"]) { OperationId = "op-1" });

        var started = Assert.Single(observer.Started);
        var completed = Assert.Single(observer.Completed);
        Assert.Equal(("op-1", _environment.Root), (started.OperationId, started.WorkingDirectory));
        Assert.Equal(result.Arguments, started.Arguments);
        Assert.Equal("--no-pager", started.Arguments[0]);
        Assert.Equal("version", started.Arguments[^1]);
        Assert.True(DateTimeOffset.Now - started.StartedAt < TimeSpan.FromMinutes(1));
        Assert.Equal(("op-1", 0, false), (completed.OperationId, completed.ExitCode, completed.Cancelled));
        Assert.StartsWith("git version", completed.StandardOutputPreview);
        Assert.Equal(result.Duration, completed.Duration);
    }

    [Fact]
    public async Task The_output_preview_is_capped_and_the_result_keeps_everything()
    {
        var repository = await RepositoryAsync();
        var content = Encoding.ASCII.GetBytes(new string('x', 10_000));
        var write = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"]) { IsRead = false, StandardInput = content }
        );
        var observer = new RecordingObserver();

        var read = await Runner(observer).RunAsync(new GitInvocation(repository, ["cat-file", "blob", write.OutputText.Trim()]));

        Assert.Equal(10_000, read.StandardOutput.Length);
        Assert.Equal(new string('x', GitRunner.OutputPreviewBytes), Assert.Single(observer.Completed).StandardOutputPreview);
    }

    [Fact]
    public async Task A_failing_run_reports_its_exit_code_and_full_error()
    {
        var repository = await RepositoryAsync();
        var observer = new RecordingObserver();

        var result = await Runner(observer).RunAsync(new GitInvocation(repository, ["rev-parse", "--verify", "no-such-ref"]));

        var completed = Assert.Single(observer.Completed);
        Assert.Equal((128, false), (completed.ExitCode, completed.Cancelled));
        Assert.Equal(result.StandardError, completed.StandardError);
        Assert.Contains("fatal: Needed a single revision", completed.StandardError);
        Assert.Equal("", completed.StandardOutputPreview);
    }

    [Fact]
    public async Task A_streamed_run_reports_no_preview()
    {
        var observer = new RecordingObserver();

        await using (var process = Runner(observer).Start(new GitInvocation(_environment.Root, ["version"])))
        {
            using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
            await reader.ReadToEndAsync();
            await process.Completion;
        }

        var completed = Assert.Single(observer.Completed);
        Assert.Equal(0, completed.ExitCode);
        Assert.Null(completed.StandardOutputPreview);
        Assert.Equal(Assert.Single(observer.Started).OperationId, completed.OperationId);
    }

    [Fact]
    public async Task A_cancelled_run_is_reported_as_cancelled_without_an_exit_code()
    {
        var repository = await RepositoryAsync();
        var observer = new RecordingObserver();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Runner(observer).RunAsync(SlowAlias(repository), cancellation.Token).WaitAsync(TimeSpan.FromSeconds(10))
        );

        var completed = Assert.Single(observer.Completed);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
        Assert.Null(completed.StandardOutputPreview);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task A_stream_its_owner_stops_early_is_reported_as_cancelled()
    {
        var repository = await RepositoryAsync();
        var observer = new RecordingObserver();
        var process = Runner(observer).Start(SlowAlias(repository));
        try
        {
            var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
            Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));

            await process.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

            var completed = Assert.Single(observer.Completed);
            Assert.True(completed.Cancelled);
            Assert.Null(completed.ExitCode);
        }
        finally
        {
            await process.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_throwing_observer_does_not_affect_the_run()
    {
        var observer = new RecordingObserver(throws: true);

        var result = await Runner(observer).RunAsync(new GitInvocation(_environment.Root, ["version"]));

        Assert.True(result.Success, result.StandardError);
        Assert.Single(observer.Started);
        Assert.Single(observer.Completed);
    }

    [Fact]
    public async Task A_run_that_cannot_start_still_reports_its_completion()
    {
        var observer = new RecordingObserver();
        var missing = Path.Combine(_environment.Root, "missing");

        await Assert.ThrowsAnyAsync<Exception>(() => Runner(observer).RunAsync(new GitInvocation(missing, ["version"])));

        var started = Assert.Single(observer.Started);
        var completed = Assert.Single(observer.Completed);
        Assert.Equal(started.OperationId, completed.OperationId);
        Assert.Equal((null, false), (completed.ExitCode, completed.Cancelled));
        Assert.NotEmpty(completed.StandardError);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitRunObserverTests`
Expected: build fails with CS0246 (`IGitRunObserver` could not be found).

- [ ] **Step 3: Add the observer types and option**

Replace the whole of `src/Darkraise/Git/Execution/GitRunnerOptions.cs` with:

```csharp
namespace Darkraise.Git.Execution;

public sealed class GitRunnerOptions
{
    public string? AskpassExecutable { get; init; }

    public string? AskpassPipeName { get; init; }

    public GitIsolation? Isolation { get; init; }

    public IGitRunObserver? Observer { get; init; }
}

public sealed record GitIsolation(string HomeDirectory)
{
    public string UserName { get; init; } = "Darkraise Test";

    public string UserEmail { get; init; } = "test@darkraise.invalid";
}

// OnStarted runs on the thread that starts git; OnCompleted may run on any thread, so a UI observer marshals to its
// own. Exceptions are swallowed.
public interface IGitRunObserver
{
    void OnStarted(GitRunStarted run);

    void OnCompleted(GitRunCompleted run);
}

public sealed record GitRunStarted(
    string OperationId,
    string WorkingDirectory,
    IReadOnlyList<string> Arguments,
    DateTimeOffset StartedAt
);

public sealed record GitRunCompleted(
    string OperationId,
    int? ExitCode,
    bool Cancelled,
    TimeSpan Duration,
    string StandardError,
    string? StandardOutputPreview
);
```

- [ ] **Step 4: Report runs from the runner**

Replace the whole of `src/Darkraise/Git/Execution/GitRunner.cs` with:

```csharp
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Darkraise.Git.Execution;

public sealed class GitRunner(GitExecutable git, GitRunnerOptions? options = null)
{
    // RunAsync shows the observer this much of the captured stdout; Start reports none because the caller reads it.
    internal const int OutputPreviewBytes = 4096;

    public GitExecutable Git { get; } = git ?? throw new ArgumentNullException(nameof(git));

    public GitRunnerOptions Options { get; } = options ?? new GitRunnerOptions();

    public GitProcess Start(GitInvocation invocation, CancellationToken cancellationToken = default) =>
        StartCore(invocation, reportCompletion: true, cancellationToken);

    public async Task<GitRunResult> RunAsync(GitInvocation invocation, CancellationToken cancellationToken = default)
    {
        var process = StartCore(invocation, reportCompletion: false, cancellationToken);
        await using (process.ConfigureAwait(false))
        {
            using var output = new MemoryStream();
            try
            {
                var copy = process.StandardOutput.CopyToAsync(output, cancellationToken);
                var result = await process.Completion.ConfigureAwait(false);
                await copy.ConfigureAwait(false);
                var bytes = output.ToArray();
                process.ReportCompleted(Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, OutputPreviewBytes)));
                return result with { StandardOutput = bytes };
            }
            catch
            {
                process.ReportCompleted(null);
                throw;
            }
        }
    }

    private GitProcess StartCore(GitInvocation invocation, bool reportCompletion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        var operationId = invocation.OperationId ?? Guid.NewGuid().ToString("N");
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
        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId);

        var observer = Options.Observer;
        GitRunNotifier.Started(
            observer,
            new GitRunStarted(operationId, invocation.WorkingDirectory, arguments, DateTimeOffset.Now)
        );
        try
        {
            return GitProcess.Start(startInfo, arguments, invocation, operationId, observer, reportCompletion, cancellationToken);
        }
        catch (Exception exception)
        {
            // Every reported start gets a completion, even when git never ran.
            GitRunNotifier.Completed(
                observer,
                new GitRunCompleted(
                    operationId,
                    null,
                    exception is OperationCanceledException,
                    TimeSpan.Zero,
                    exception.Message,
                    null
                )
            );
            throw;
        }
    }
}

// A failing observer must not fail the git run it is watching.
internal static class GitRunNotifier
{
    internal static void Started(IGitRunObserver? observer, GitRunStarted run)
    {
        if (observer is null)
            return;
        try
        {
            observer.OnStarted(run);
        }
        catch (Exception)
        {
            // Swallowed by design.
        }
    }

    internal static void Completed(IGitRunObserver? observer, GitRunCompleted run)
    {
        if (observer is null)
            return;
        try
        {
            observer.OnCompleted(run);
        }
        catch (Exception)
        {
            // Swallowed by design.
        }
    }
}

public sealed class GitProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly JobObject _job;
    private readonly IReadOnlyList<string> _arguments;
    private readonly string _operationId;
    private readonly IGitRunObserver? _observer;
    private readonly bool _reportOnCompletion;
    private readonly CancellationTokenRegistration _cancellation;
    private int _reported;
    private volatile bool _abandoned;
    private int? _exitCode;
    private bool _cancelled;
    private string _standardError = "";
    private TimeSpan _duration;

    private GitProcess(
        Process process,
        JobObject job,
        IReadOnlyList<string> arguments,
        GitInvocation invocation,
        string operationId,
        IGitRunObserver? observer,
        bool reportOnCompletion,
        CancellationToken cancellationToken
    )
    {
        _process = process;
        _job = job;
        _arguments = arguments;
        _operationId = operationId;
        _observer = observer;
        _reportOnCompletion = reportOnCompletion;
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
        string operationId,
        IGitRunObserver? observer,
        bool reportOnCompletion,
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

        return new GitProcess(process, job, arguments, invocation, operationId, observer, reportOnCompletion, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        _cancellation.Dispose();
        try
        {
            if (!Completion.IsCompleted)
            {
                // A run its owner stopped early is reported as cancelled, not as git's kill exit code. A git that
                // already exited and is only draining stderr keeps its real exit code.
                if (!_process.HasExited)
                    _abandoned = true;
                Terminate();
            }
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

    // Reports the completion once; RunAsync calls it with the stdout preview, Start's Completion without one.
    internal void ReportCompleted(string? standardOutputPreview)
    {
        if (_observer is null || Interlocked.Exchange(ref _reported, 1) == 1)
            return;
        GitRunNotifier.Completed(
            _observer,
            new GitRunCompleted(_operationId, _exitCode, _cancelled, _duration, _standardError, standardOutputPreview)
        );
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
        var (standardError, observerFailure) = await error.ConfigureAwait(false);
        await input.ConfigureAwait(false);

        _duration = stopwatch.Elapsed;
        _standardError = standardError;
        _cancelled = cancellationToken.IsCancellationRequested || _abandoned;
        _exitCode = _cancelled ? null : _process.ExitCode;
        if (_reportOnCompletion)
            ReportCompleted(null);

        if (observerFailure is not null)
            ExceptionDispatchInfo.Throw(observerFailure);
        cancellationToken.ThrowIfCancellationRequested();
        return new GitRunResult(_arguments, _process.ExitCode, [], standardError, _duration) { OperationId = _operationId };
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

    private async Task<(string Text, Exception? ObserverFailure)> ReadErrorAsync(IProgress<GitProgress>? progress)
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
        return (all.ToString(), observerFailure);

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

- [ ] **Step 5: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.GitRunObserverTests
tools/test.sh Darkraise.Tests.Git.GitRunnerTests
tools/test.sh Darkraise.Tests.Git.GitOperationIdTests
```

Expected: PASS, 8 tests; then 9 and 4 tests still PASS. `A_stream_its_owner_stops_early_is_reported_as_cancelled` fails if the `_abandoned` flag is removed (mutation check, see Assumptions).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitRunner.cs tests/Darkraise.Tests/Git/GitRunObserverTests.cs
git add src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitRunner.cs tests/Darkraise.Tests/Git/GitRunObserverTests.cs
git commit -m "feat(git): report every git run to an observer"
```

---

### Task 3: Isolation config overrides for tests

**Files:**
- Modify: `src/Darkraise/Git/Execution/GitRunnerOptions.cs` (`GitIsolation`)
- Modify: `src/Darkraise/Git/Execution/GitEnvironment.cs` (`BuildArguments`)
- Test: `tests/Darkraise.Tests/Git/GitIsolationConfigTests.cs`

**Interfaces:**
- Consumes: F0's `GitIsolation`, `GitEnvironment.BuildArguments`, `GitTestEnvironment` (Contracts)
- Produces: `GitIsolation.ExtraConfig` (Contracts, Task 3), used by Tasks 8, 11 and 12

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

The isolated runner passes `-c core.autocrlf=false`, which beats a repository's own `core.autocrlf=true`, so the CRLF tests need a later `-c` to override it.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitIsolationConfigTests.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitIsolationConfigTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public void Extra_config_follows_the_fixed_isolation_settings()
    {
        var isolation = new GitIsolation(@"C:\temp\home") { ExtraConfig = ["core.autocrlf=true", "user.useConfigOnly=true"] };

        var arguments = GitEnvironment.BuildArguments(["status"], isRead: true, isolation);

        Assert.Equal(
            new[] { "-c", "protocol.file.allow=always", "-c", "core.autocrlf=true", "-c", "user.useConfigOnly=true", "status" },
            arguments.Skip(arguments.Count - 7)
        );
    }

    [Fact]
    public void Isolation_has_no_extra_config_by_default()
    {
        Assert.Empty(new GitIsolation(@"C:\temp\home").ExtraConfig);
    }

    [Fact]
    public async Task Extra_config_overrides_the_isolation_defaults()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var overriding = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );

        var plain = await _environment.Runner.RunAsync(new GitInvocation(repository, ["config", "--get", "core.autocrlf"]));
        var overridden = await overriding.RunAsync(new GitInvocation(repository, ["config", "--get", "core.autocrlf"]));

        Assert.Equal("false", plain.OutputText.Trim());
        Assert.Equal("true", overridden.OutputText.Trim());
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitIsolationConfigTests`
Expected: build fails with CS0117 (`GitIsolation` does not contain a definition for `ExtraConfig`).

- [ ] **Step 3: Add the property**

In `src/Darkraise/Git/Execution/GitRunnerOptions.cs`, inside `public sealed record GitIsolation(string HomeDirectory)`, directly after the line `    public string UserEmail { get; init; } = "test@darkraise.invalid";`, insert:

```csharp

    // "key=value" settings passed with -c after the fixed isolation settings, so a test can override them.
    public IReadOnlyList<string> ExtraConfig { get; init; } = [];
```

- [ ] **Step 4: Pass the settings to git**

In `src/Darkraise/Git/Execution/GitEnvironment.cs`, inside `BuildArguments`, the `if (isolation is not null)` block holds one `arguments.AddRange(...)` statement that adds the four fixed settings ending with `"protocol.file.allow=always"`. Directly after that statement (after its closing `);`), still inside the block, insert:

```csharp
            foreach (var setting in isolation.ExtraConfig)
            {
                arguments.Add("-c");
                arguments.Add(setting);
            }
```

For checking only: the block then reads (csharpier may lay out the `AddRange` call either way):

```csharp
        if (isolation is not null)
        {
            arguments.AddRange([
                "-c",
                "core.autocrlf=false",
                "-c",
                "commit.gpgsign=false",
                "-c",
                "init.defaultBranch=main",
                "-c",
                "protocol.file.allow=always",
            ]);
            foreach (var setting in isolation.ExtraConfig)
            {
                arguments.Add("-c");
                arguments.Add(setting);
            }
        }
```

- [ ] **Step 5: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.GitIsolationConfigTests
tools/test.sh Darkraise.Tests.Git.GitEnvironmentTests
```

Expected: PASS, 3 tests; then F0's environment tests still PASS, 8 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitEnvironment.cs tests/Darkraise.Tests/Git/GitIsolationConfigTests.cs
git add src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitEnvironment.cs tests/Darkraise.Tests/Git/GitIsolationConfigTests.cs
git commit -m "test(git): let isolated runs override settings"
```

---

### Task 4: Pathspec arguments

**Files:**
- Create: `src/Darkraise/Git/Execution/PathspecArguments.cs`
- Test: `tests/Darkraise.Tests/Git/PathspecArgumentsTests.cs`

**Interfaces:**
- Consumes: F0's `GitInvocation`, `GitTestEnvironment` (Contracts)
- Produces: `PathspecArguments` (Contracts, Task 4), used by Task 10

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/PathspecArgumentsTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class PathspecArgumentsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static string[] Names(int count) => Enumerable.Range(0, count).Select(i => $"f{i}.txt").ToArray();

    [Fact]
    public void A_short_list_is_passed_inline_as_literal_pathspecs()
    {
        var (arguments, input) = PathspecArguments.Build(["a.txt", "dir/b c.txt", "a[1].txt"]);

        Assert.Equal(new[] { "--", ":(literal)a.txt", ":(literal)dir/b c.txt", ":(literal)a[1].txt" }, arguments);
        Assert.Null(input);
    }

    [Fact]
    public void More_than_the_inline_limit_goes_through_stdin()
    {
        var (atLimit, atLimitInput) = PathspecArguments.Build(Names(PathspecArguments.InlineLimit));
        var (overLimit, overLimitInput) = PathspecArguments.Build(Names(PathspecArguments.InlineLimit + 1));

        Assert.Equal(PathspecArguments.InlineLimit + 1, atLimit.Count);
        Assert.Null(atLimitInput);
        Assert.Equal(new[] { "--pathspec-from-file=-", "--pathspec-file-nul" }, overLimit);
        Assert.NotNull(overLimitInput);
        var entries = Encoding.UTF8.GetString(overLimitInput.Value.Span).Split('\0');
        Assert.Equal(PathspecArguments.InlineLimit + 2, entries.Length);
        Assert.Equal(":(literal)f0.txt", entries[0]);
        Assert.Equal("", entries[^1]);
    }

    [Fact]
    public void A_long_total_length_goes_through_stdin()
    {
        // Each inline path costs ":(literal)" (10) plus its length plus one separator.
        var fits = new string('a', PathspecArguments.InlineCharacterLimit - 11);
        var tooLong = new string('a', PathspecArguments.InlineCharacterLimit - 10);

        Assert.Null(PathspecArguments.Build([fits]).StandardInput);
        Assert.NotNull(PathspecArguments.Build([tooLong]).StandardInput);
    }

    [Fact]
    public void Empty_lists_and_bad_paths_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => PathspecArguments.Build([]));
        Assert.Throws<ArgumentException>(() => PathspecArguments.Build([""]));
        Assert.Throws<ArgumentException>(() => PathspecArguments.Build(["a\0b"]));
        Assert.Throws<ArgumentNullException>(() => PathspecArguments.Build(null!));
    }

    private async Task<string> RepositoryWithFilesAsync(IEnumerable<string> names)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        foreach (var name in names)
            await File.WriteAllTextAsync(Path.Combine(repository, name), name);
        return repository;
    }

    private async Task<GitRunResult> AddAsync(string repository, IReadOnlyList<string> paths)
    {
        var (arguments, input) = PathspecArguments.Build(paths);
        return await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["add", .. arguments]) { IsRead = false, StandardInput = input }
        );
    }

    [Fact]
    public async Task Git_reads_both_forms_and_treats_glob_characters_literally()
    {
        var many = Names(150).Append("a[1].txt").ToArray();
        var repository = await RepositoryWithFilesAsync([.. many, "a1.txt", "tài liệu.md"]);

        var inline = await AddAsync(repository, ["tài liệu.md"]);
        var fromStdin = await AddAsync(repository, many);

        Assert.True(inline.Success, inline.StandardError);
        Assert.True(fromStdin.Success, fromStdin.StandardError);
        var staged = (await _environment.GitAsync(repository, "diff", "--cached", "--name-only", "-z")).Split(
            '\0',
            StringSplitOptions.RemoveEmptyEntries
        );
        Assert.Equal(152, staged.Length);
        Assert.Contains("a[1].txt", staged);
        Assert.Contains("tài liệu.md", staged);
        Assert.DoesNotContain("a1.txt", staged);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.PathspecArgumentsTests`
Expected: build fails with CS0103 (`PathspecArguments` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Execution/PathspecArguments.cs`:

```csharp
using System.Text;

namespace Darkraise.Git.Execution;

// Windows caps a command line at 32,767 characters, so a long path list goes to git on stdin instead.
// Every path is a literal pathspec: "a[1].txt" names that file, not a glob.
public static class PathspecArguments
{
    public const int InlineLimit = 100;

    internal const int InlineCharacterLimit = 8000;

    private const string LiteralMagic = ":(literal)";

    public static (IReadOnlyList<string> Arguments, ReadOnlyMemory<byte>? StandardInput) Build(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        // An empty pathspec means "everything" to add, reset and restore, which no caller ever wants by accident.
        if (paths.Count == 0)
            throw new ArgumentException("At least one path is required.", nameof(paths));

        var characters = 0;
        foreach (var path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.Contains('\0'))
                throw new ArgumentException("Paths must be non-empty and must not contain NUL.", nameof(paths));
            characters += LiteralMagic.Length + path.Length + 1;
        }

        if (paths.Count <= InlineLimit && characters <= InlineCharacterLimit)
        {
            var arguments = new string[paths.Count + 1];
            arguments[0] = "--";
            for (var i = 0; i < paths.Count; i++)
                arguments[i + 1] = LiteralMagic + paths[i];
            return (arguments, null);
        }

        var input = new StringBuilder(characters);
        foreach (var path in paths)
            input.Append(LiteralMagic).Append(path).Append('\0');
        return (["--pathspec-from-file=-", "--pathspec-file-nul"], Encoding.UTF8.GetBytes(input.ToString()));
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.PathspecArgumentsTests`
Expected: PASS, 5 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/PathspecArguments.cs tests/Darkraise.Tests/Git/PathspecArgumentsTests.cs
git add src/Darkraise/Git/Execution/PathspecArguments.cs tests/Darkraise.Tests/Git/PathspecArgumentsTests.cs
git commit -m "feat(git): pass long path lists on stdin"
```

---

### Task 5: Operation results and error classification

**Files:**
- Create: `src/Darkraise/Git/Errors/GitOperationResult.cs`
- Create: `src/Darkraise/Git/Errors/GitErrorClassifier.cs`
- Test: `tests/Darkraise.Tests/Git/GitErrorClassifierTests.cs`

**Interfaces:**
- Consumes: F0's `GitRunResult` (Contracts)
- Produces: `GitErrorKind`, `GitOperationResult`, `GitErrorClassifier` including `LockPath` (Contracts, Task 5), returned by every write in Tasks 10, 12, 13 and 20

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

The rules run in this order, because a later, broader text can appear in an earlier failure's output (an authentication failure can also say "Could not read from remote repository"; a rejected push also says "failed to push some refs"):

| Order | Kind | Matched in stderr (stdout where noted), case-insensitively |
|---|---|---|
| 1 | DubiousOwnership | `detected dubious ownership` |
| 2 | IndexLocked | `.lock': File exists` |
| 3 | AuthenticationFailed | `Authentication failed`, `could not read Username`/`Password`, `terminal prompts disabled`, `Permission denied (publickey`, `HTTP Basic: Access denied`, `Invalid username or password`, `returned error: 401`/`403`, `Host key verification failed` |
| 4 | NetworkFailure | `Could not resolve host`/`hostname`, `Failed to connect to`, `Could not connect to server`, `Connection timed out`/`refused`/`reset`, `Network is unreachable`, `Operation timed out`, `ssh: connect to host` |
| 5 | SigningFailed | `gpg failed to sign`, `Couldn't load public key`, `signing failed` |
| 6 | FilenameTooLong | `Filename too long` |
| 7 | FileLocked | `unable to unlink`, `Permission denied`, `Device or resource busy`, `git rm: '` with `Invalid argument` |
| 8 | Conflict | `CONFLICT (`, `Automatic merge failed`, `could not apply`, `resolve your current index first`, `because you have unmerged files` (stderr or stdout) |
| 9 | NonFastForward | `(non-fast-forward)`, `(fetch first)`, `(stale info)`, `(remote ref updated since checkout)`, `Not possible to fast-forward`, `Updates were rejected because` |
| 10 | NothingToCommit | `nothing to commit`, `nothing added to commit`, `no changes added to commit` (stdout) |
| 11 | HookFailed | `hook declined`; `commit` exiting 1 without `Aborting commit`; `push` with `failed to push some refs` and no `[rejected]`/`[remote rejected]` |
| 12 | Unknown | anything else |

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitErrorClassifierTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

// Every text below was printed by git 2.53.0.windows.2 under LC_ALL=C.UTF-8 (probes, 2026-10-06).
public sealed class GitErrorClassifierTests
{
    private static GitRunResult Run(string command, int exitCode, string standardOutput, string standardError) =>
        new(
            ["--no-pager", "-c", "core.quotepath=off", command],
            exitCode,
            Encoding.UTF8.GetBytes(standardOutput),
            standardError,
            TimeSpan.Zero
        );

    public static TheoryData<string, int, string, string, GitErrorKind> RecordedFailures =>
        new()
        {
            {
                "status",
                128,
                "",
                "fatal: detected dubious ownership in repository at 'C:/work/repo'\nTo add an exception for this directory, call:\n\n\tgit config --global --add safe.directory C:/work/repo\n",
                GitErrorKind.DubiousOwnership
            },
            {
                "commit",
                128,
                "",
                "fatal: Unable to create 'C:/work/repo/.git/index.lock': File exists.\n\nAnother git process seems to be running in this repository, e.g.\nan editor opened by 'git commit'. Please make sure all processes\nare terminated then try again. If it still fails, a git process\nmay have crashed in this repository earlier:\nremove the file manually to continue.\n",
                GitErrorKind.IndexLocked
            },
            {
                "fetch",
                128,
                "",
                "fatal: could not read Username for 'http://127.0.0.1:18751': terminal prompts disabled\n",
                GitErrorKind.AuthenticationFailed
            },
            {
                "fetch",
                128,
                "",
                "fatal: Authentication failed for 'http://127.0.0.1:18751/repo.git/'\n",
                GitErrorKind.AuthenticationFailed
            },
            {
                "fetch",
                128,
                "",
                "fatal: unable to access 'http://127.0.0.1:1/x.git/': Failed to connect to 127.0.0.1 port 1 after 2022 ms: Could not connect to server\n",
                GitErrorKind.NetworkFailure
            },
            {
                "fetch",
                128,
                "",
                "fatal: unable to access 'https://nonexistent.invalid/x.git/': Could not resolve host: nonexistent.invalid\n",
                GitErrorKind.NetworkFailure
            },
            {
                "commit",
                128,
                "",
                "error: cannot spawn bogus-gpg-xyz: No such file or directory\nerror: gpg failed to sign the data:\n(no gpg output)\nfatal: failed to write commit object\n",
                GitErrorKind.SigningFailed
            },
            {
                "commit",
                128,
                "",
                "error: Couldn't load public key C:/keys/nokey: No such file or directory?\n\nfatal: failed to write commit object\n",
                GitErrorKind.SigningFailed
            },
            {
                "checkout",
                128,
                "",
                "fatal: cannot create directory at 'dddddddddddddddddddddddddddddddddddddddd': Filename too long\n",
                GitErrorKind.FilenameTooLong
            },
            { "checkout", 255, "", "error: unable to unlink old 'a.txt': Invalid argument\n", GitErrorKind.FileLocked },
            { "rm", 128, "", "fatal: git rm: 'a.txt': Invalid argument\n", GitErrorKind.FileLocked },
            {
                "stash",
                1,
                "",
                "error: open(\"a.txt\"): Permission denied\nfatal: Unable to process path a.txt\nCannot save the current worktree state\n",
                GitErrorKind.FileLocked
            },
            {
                "merge",
                1,
                "Auto-merging a.txt\nCONFLICT (content): Merge conflict in a.txt\nAutomatic merge failed; fix conflicts and then commit the result.\n",
                "",
                GitErrorKind.Conflict
            },
            {
                "rebase",
                1,
                "Auto-merging a.txt\nCONFLICT (content): Merge conflict in a.txt\n",
                "Rebasing (1/1)error: could not apply 5c5d181... m\nhint: Resolve all conflicts manually, mark them as resolved with\nhint: \"git add/rm <conflicted_files>\", then run \"git rebase --continue\".\nCould not apply 5c5d181... # m\n",
                GitErrorKind.Conflict
            },
            {
                "push",
                1,
                "",
                "To ../e1r.git\n ! [rejected]        main -> main (fetch first)\nerror: failed to push some refs to '../e1r.git'\nhint: Updates were rejected because the remote contains work that you do not\nhint: have locally. This is usually caused by another repository pushing to\nhint: the same ref. If you want to integrate the remote changes, use\nhint: 'git pull' before pushing again.\n",
                GitErrorKind.NonFastForward
            },
            {
                "push",
                1,
                "",
                "To ../e1r.git\n ! [rejected]        main -> main (stale info)\nerror: failed to push some refs to '../e1r.git'\n",
                GitErrorKind.NonFastForward
            },
            {
                "push",
                1,
                "",
                "To ../fi.git\n ! [rejected]        main -> main (remote ref updated since checkout)\nerror: failed to push some refs to '../fi.git'\n",
                GitErrorKind.NonFastForward
            },
            {
                "pull",
                128,
                "",
                "From ../e1r\n * branch            main       -> FETCH_HEAD\nhint: Diverging branches can't be fast-forwarded, you need to either:\nhint:\nhint: \tgit merge --no-ff\nhint:\nhint: or:\nhint:\nhint: \tgit rebase\nfatal: Not possible to fast-forward, aborting.\n",
                GitErrorKind.NonFastForward
            },
            { "commit", 1, "On branch main\nnothing to commit, working tree clean\n", "", GitErrorKind.NothingToCommit },
            {
                "commit",
                1,
                "On branch main\nUntracked files:\n  (use \"git add <file>...\" to include in what will be committed)\n\tm.txt\n\nnothing added to commit but untracked files present (use \"git add\" to track)\n",
                "",
                GitErrorKind.NothingToCommit
            },
            { "commit", 1, "", "pre-commit: lỗi định dạng (Vietnamese)\non stdout\n", GitErrorKind.HookFailed },
            { "commit", 1, "", "commit-msg: subject must be conventional\n", GitErrorKind.HookFailed },
            {
                "push",
                1,
                "",
                "pre-push: tests failed\nerror: failed to push some refs to '../e3r.git'\n",
                GitErrorKind.HookFailed
            },
            {
                "push",
                1,
                "",
                "remote: remote says no        \nTo ../e3r.git\n ! [remote rejected] main -> main (pre-receive hook declined)\nerror: failed to push some refs to '../e3r.git'\n",
                GitErrorKind.HookFailed
            },
            { "commit", 1, "", "Aborting commit due to empty commit message.\n", GitErrorKind.Unknown },
            {
                "fetch",
                128,
                "",
                "fatal: 'C:/work/nope.git' does not appear to be a git repository\nfatal: Could not read from remote repository.\n\nPlease make sure you have the correct access rights\nand the repository exists.\n",
                GitErrorKind.Unknown
            },
        };

    [Theory]
    [MemberData(nameof(RecordedFailures))]
    public void Recorded_git_failures_are_classified(
        string command,
        int exitCode,
        string standardOutput,
        string standardError,
        GitErrorKind expected
    )
    {
        Assert.Equal(expected, GitErrorClassifier.Classify(Run(command, exitCode, standardOutput, standardError)));
    }

    [Fact]
    public void A_successful_run_is_not_an_error_whatever_it_printed()
    {
        var result = GitOperationResult.From(Run("merge", 0, "CONFLICT (content): looks scary", "fatal: also scary"));

        Assert.Equal(GitErrorKind.None, result.Error);
        Assert.True(result.Success);
    }

    [Fact]
    public void From_keeps_the_run_and_its_classification()
    {
        var run = Run("commit", 1, "nothing to commit, working tree clean\n", "");

        var result = GitOperationResult.From(run);

        Assert.Same(run, result.Run);
        Assert.Equal(GitErrorKind.NothingToCommit, result.Error);
        Assert.False(result.Success);
    }

    [Theory]
    [InlineData(
        "fatal: Unable to create 'C:/work/repo/.git/index.lock': File exists.\n\nAnother git process seems to be running",
        "C:/work/repo/.git/index.lock"
    )]
    [InlineData(
        "error: cannot lock ref 'refs/heads/main': Unable to create 'C:/work/repo/.git/refs/heads/main.lock': File exists.\n",
        "C:/work/repo/.git/refs/heads/main.lock"
    )]
    [InlineData("fatal: Authentication failed for 'https://example.com/'\n", null)]
    public void The_lock_path_is_read_from_the_error(string standardError, string? expected)
    {
        Assert.Equal(expected, GitErrorClassifier.LockPath(Run("commit", 128, "", standardError)));
    }

    [Theory]
    [InlineData(new[] { "--no-pager", "-c", "a=b", "-C", "dir", "commit", "-F", "-" }, "commit")]
    [InlineData(new[] { "--no-pager", "--literal-pathspecs", "push", "origin" }, "push")]
    [InlineData(new[] { "--no-pager", "-c", "a=b" }, null)]
    public void The_subcommand_follows_gits_own_options(string[] arguments, string? expected)
    {
        Assert.Equal(expected, GitErrorClassifier.Subcommand(arguments));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitErrorClassifierTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Errors` does not exist).

- [ ] **Step 3: Write the result types**

Create `src/Darkraise/Git/Errors/GitOperationResult.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Git.Errors;

public enum GitErrorKind
{
    None,
    AuthenticationFailed,
    Conflict,
    IndexLocked,
    NonFastForward,
    DubiousOwnership,
    HookFailed,
    SigningFailed,
    FileLocked,
    FilenameTooLong,
    NetworkFailure,
    NothingToCommit,
    Unknown,
}

public sealed record GitOperationResult(GitRunResult Run, GitErrorKind Error)
{
    public bool Success => Error == GitErrorKind.None;

    public static GitOperationResult From(GitRunResult run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return new GitOperationResult(run, GitErrorClassifier.Classify(run));
    }
}
```

- [ ] **Step 4: Write the classifier**

Create `src/Darkraise/Git/Errors/GitErrorClassifier.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Git.Errors;

// Maps a failed run to the action the host offers. The runner forces LC_ALL=C.UTF-8, so git's messages are
// English. Checks run in order: the earlier ones name a cause that later, broader texts would also match.
public static class GitErrorClassifier
{
    private static readonly string[] AuthenticationTexts =
    [
        "Authentication failed",
        "could not read Username",
        "could not read Password",
        "terminal prompts disabled",
        "Permission denied (publickey",
        "HTTP Basic: Access denied",
        "Invalid username or password",
        "The requested URL returned error: 401",
        "The requested URL returned error: 403",
        "Host key verification failed",
    ];

    private static readonly string[] NetworkTexts =
    [
        "Could not resolve host",
        "Could not resolve hostname",
        "Failed to connect to",
        "Could not connect to server",
        "Connection timed out",
        "Connection refused",
        "Connection reset",
        "Network is unreachable",
        "Operation timed out",
        "ssh: connect to host",
    ];

    private static readonly string[] SigningTexts = ["gpg failed to sign", "Couldn't load public key", "signing failed"];

    private static readonly string[] FileLockedTexts = ["unable to unlink", "Permission denied", "Device or resource busy"];

    private static readonly string[] ConflictTexts =
    [
        "CONFLICT (",
        "Automatic merge failed",
        "could not apply",
        "you need to resolve your current index first",
        "because you have unmerged files",
    ];

    private static readonly string[] NonFastForwardTexts =
    [
        "(non-fast-forward)",
        "(fetch first)",
        "(stale info)",
        "(remote ref updated since checkout)",
        "Not possible to fast-forward",
        "Updates were rejected because",
    ];

    private static readonly string[] NothingToCommitTexts =
    [
        "nothing to commit",
        "nothing added to commit",
        "no changes added to commit",
    ];

    public static GitErrorKind Classify(GitRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Success)
            return GitErrorKind.None;

        var error = result.StandardError;
        var output = result.OutputText;
        if (Has(error, "detected dubious ownership"))
            return GitErrorKind.DubiousOwnership;
        if (Has(error, ".lock': File exists"))
            return GitErrorKind.IndexLocked;
        if (HasAny(error, AuthenticationTexts))
            return GitErrorKind.AuthenticationFailed;
        if (HasAny(error, NetworkTexts))
            return GitErrorKind.NetworkFailure;
        if (HasAny(error, SigningTexts))
            return GitErrorKind.SigningFailed;
        if (Has(error, "Filename too long"))
            return GitErrorKind.FilenameTooLong;
        if (HasAny(error, FileLockedTexts) || (Has(error, "git rm: '") && Has(error, "Invalid argument")))
            return GitErrorKind.FileLocked;
        if (HasAny(error, ConflictTexts) || HasAny(output, ConflictTexts))
            return GitErrorKind.Conflict;
        if (HasAny(error, NonFastForwardTexts))
            return GitErrorKind.NonFastForward;
        if (HasAny(output, NothingToCommitTexts))
            return GitErrorKind.NothingToCommit;
        if (IsHookFailure(result, error))
            return GitErrorKind.HookFailed;
        return GitErrorKind.Unknown;
    }

    // The lock file an IndexLocked failure names (index.lock, or a ref's .lock), as git printed it with forward
    // slashes, so the host checks and removes that file and no other. Null when the run names none.
    public static string? LockPath(GitRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        const string start = "Unable to create '";
        const string end = ".lock': File exists";
        var error = result.StandardError;
        var close = error.IndexOf(end, StringComparison.OrdinalIgnoreCase);
        if (close < 0)
            return null;
        var open = error.LastIndexOf(start, close, StringComparison.OrdinalIgnoreCase);
        return open < 0 ? null : error[(open + start.Length)..(close + ".lock".Length)];
    }

    // A failing pre-commit, commit-msg or pre-push hook prints only its own output, so the command and its
    // exit code are the evidence: git commit exits 1 for a hook, and a push a hook stopped names no ref as rejected.
    private static bool IsHookFailure(GitRunResult result, string error)
    {
        if (Has(error, "hook declined"))
            return true;

        var command = Subcommand(result.Arguments);
        if (command == "commit")
            return result.ExitCode == 1 && !Has(error, "Aborting commit");
        if (command == "push")
            return Has(error, "failed to push some refs") && !Has(error, "[rejected]") && !Has(error, "[remote rejected]");
        return false;
    }

    // The first argument after git's own options ("-c key=value", "-C dir", "--no-pager").
    internal static string? Subcommand(IReadOnlyList<string> arguments)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument is "-c" or "-C")
            {
                i++;
                continue;
            }
            if (!argument.StartsWith('-'))
                return argument;
        }
        return null;
    }

    private static bool Has(string text, string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static bool HasAny(string text, string[] values)
    {
        foreach (var value in values)
        {
            if (Has(text, value))
                return true;
        }
        return false;
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitErrorClassifierTests`
Expected: PASS, 34 tests (26 + 3 + 3 theory rows, 2 facts).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Errors/GitOperationResult.cs src/Darkraise/Git/Errors/GitErrorClassifier.cs tests/Darkraise.Tests/Git/GitErrorClassifierTests.cs
git add src/Darkraise/Git/Errors tests/Darkraise.Tests/Git/GitErrorClassifierTests.cs
git commit -m "feat(git): classify failed git runs"
```

---

### Task 6: Error classification against live git

**Files:**
- Test: `tests/Darkraise.Tests/Git/GitErrorLiveTests.cs`

**Interfaces:**
- Consumes: `GitOperationResult`, `GitErrorKind` (Task 5); F0's `GitInvocation`, `GitTestEnvironment` (Contracts)
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

These tests produce each failure with the installed git through raw runs, so a change in git's wording fails here. They pass against Task 5's classifier as written; if one fails, git printed something the recorded texts do not cover: stop and report the run's stderr rather than loosening the test. No test runs the real `gpg` (a missing `gpg.program` is used instead) and the network case only touches a closed port on `127.0.0.1`.

- [ ] **Step 1: Write the tests**

Create `tests/Darkraise.Tests/Git/GitErrorLiveTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

// Produces each failure with the installed git, so a change in git's wording fails here, not in the app.
public sealed class GitErrorLiveTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<GitOperationResult> RunAsync(string directory, string[] arguments, string? input = null)
    {
        var run = await _environment.Runner.RunAsync(
            new GitInvocation(directory, arguments)
            {
                IsRead = false,
                StandardInput = input is null ? null : Encoding.UTF8.GetBytes(input),
            }
        );
        return GitOperationResult.From(run);
    }

    private async Task<string> RepositoryAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    // origin has a commit the local clone lacks, and the clone has one origin lacks.
    private async Task<string> DivergedCloneAsync()
    {
        var remote = await _environment.InitRepositoryAsync("remote.git", "--bare");
        var seed = await RepositoryAsync("seed");
        await _environment.GitAsync(seed, "push", "-q", remote, "main");
        var local = Path.Combine(_environment.Root, "local");
        await _environment.GitAsync(_environment.Root, "clone", "-q", remote, local);
        await _environment.CommitFileAsync(seed, "other.txt", "other\n", "theirs");
        await _environment.GitAsync(seed, "push", "-q", remote, "main");
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");
        return local;
    }

    [Fact]
    public async Task A_held_index_lock()
    {
        var repository = await RepositoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "index.lock"), "");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "changed\n");

        var result = await RunAsync(repository, ["add", "a.txt"]);

        Assert.Equal(GitErrorKind.IndexLocked, result.Error);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(repository, ".git", "index.lock")),
            Path.GetFullPath(GitErrorClassifier.LockPath(result.Run)!),
            StringComparer.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task A_merge_conflict()
    {
        var repository = await RepositoryAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");

        var result = await RunAsync(repository, ["merge", "topic"]);

        Assert.Equal(GitErrorKind.Conflict, result.Error);
    }

    [Fact]
    public async Task A_rejected_push_and_a_refused_fast_forward()
    {
        var local = await DivergedCloneAsync();

        var push = await RunAsync(local, ["push", "origin", "main"]);
        var pull = await RunAsync(local, ["pull", "--ff-only", "origin", "main"]);

        Assert.Equal(GitErrorKind.NonFastForward, push.Error);
        Assert.Equal(GitErrorKind.NonFastForward, pull.Error);
    }

    [Fact]
    public async Task A_lease_on_stale_remote_information()
    {
        var local = await DivergedCloneAsync();
        await _environment.GitAsync(local, "fetch", "-q", "origin");
        var seed = Path.Combine(_environment.Root, "seed");
        await _environment.CommitFileAsync(seed, "other.txt", "other 2\n", "theirs again");
        await _environment.GitAsync(seed, "push", "-q", Path.Combine(_environment.Root, "remote.git"), "main");

        var result = await RunAsync(local, ["push", "--force-with-lease", "origin", "main"]);

        Assert.Equal(GitErrorKind.NonFastForward, result.Error);
    }

    [Fact]
    public async Task A_pre_commit_hook_that_fails_keeps_its_vietnamese_output()
    {
        var repository = await RepositoryAsync();
        await File.WriteAllTextAsync(
            Path.Combine(repository, ".git", "hooks", "pre-commit"),
            "#!/bin/sh\necho \"pre-commit: lỗi định dạng\" >&2\nexit 1\n"
        );
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "changed\n");
        await _environment.GitAsync(repository, "add", "a.txt");

        var result = await RunAsync(repository, ["commit", "-F", "-"], "blocked\n");

        Assert.Equal(GitErrorKind.HookFailed, result.Error);
        Assert.Contains("pre-commit: lỗi định dạng", result.Run.StandardError);
    }

    [Fact]
    public async Task A_signing_program_that_cannot_run()
    {
        var repository = await RepositoryAsync();

        var result = await RunAsync(
            repository,
            ["-c", "gpg.program=darkraise-no-such-gpg", "commit", "--allow-empty", "-S", "-F", "-"],
            "signed\n"
        );

        Assert.Equal(GitErrorKind.SigningFailed, result.Error);
    }

    [Fact]
    public async Task A_file_another_program_holds_open()
    {
        var repository = await RepositoryAsync();
        var file = Path.Combine(repository, "a.txt");
        await File.WriteAllTextAsync(file, "changed\n");

        GitOperationResult result;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            result = await RunAsync(repository, ["checkout", "--", "a.txt"]);

        Assert.Equal(GitErrorKind.FileLocked, result.Error);
    }

    [Fact]
    public async Task A_path_longer_than_windows_allows()
    {
        var repository = await RepositoryAsync();
        var longPath = $"{new string('d', 120)}/{new string('e', 120)}/{new string('f', 40)}.txt";
        var blob = (
            await _environment.Runner.RunAsync(
                new GitInvocation(repository, ["hash-object", "-w", "--stdin"])
                {
                    IsRead = false,
                    StandardInput = "x\n"u8.ToArray(),
                }
            )
        ).OutputText.Trim();
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"100644,{blob},{longPath}");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "long path");

        var result = await RunAsync(repository, ["-c", "core.longpaths=false", "checkout", "--", "."]);

        Assert.Equal(GitErrorKind.FilenameTooLong, result.Error);
    }

    [Fact]
    public async Task A_remote_nobody_listens_on()
    {
        var repository = await RepositoryAsync();

        var result = await RunAsync(repository, ["ls-remote", "http://127.0.0.1:1/x.git"]);

        Assert.Equal(GitErrorKind.NetworkFailure, result.Error);
    }

    [Fact]
    public async Task A_commit_with_nothing_staged()
    {
        var repository = await RepositoryAsync();

        var result = await RunAsync(repository, ["commit", "-F", "-"], "empty\n");

        Assert.Equal(GitErrorKind.NothingToCommit, result.Error);
    }

    [Fact]
    public async Task A_failure_without_a_known_cause()
    {
        var repository = await RepositoryAsync();

        var result = await RunAsync(repository, ["ls-remote", Path.Combine(_environment.Root, "missing.git")]);

        Assert.Equal(GitErrorKind.Unknown, result.Error);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run them**

Run: `tools/test.sh Darkraise.Tests.Git.GitErrorLiveTests`
Expected: PASS, 11 tests (about 10 seconds; the closed-port case waits for curl's connect retries).

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/GitErrorLiveTests.cs
git add tests/Darkraise.Tests/Git/GitErrorLiveTests.cs
git commit -m "test(git): classify failures produced by real git"
```

---

### Task 7: Working-tree status

**Files:**
- Create: `src/Darkraise/Git/Status/GitStatus.cs`
- Test: `tests/Darkraise.Tests/Git/GitStatusTests.cs`

**Interfaces:**
- Consumes: F0's `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment` (Contracts)
- Produces: `FileState`, `SubmoduleChange`, `StatusEntry`, `BranchStatus`, `StatusSnapshot`, `StatusOptions`, `GitStatus` (Contracts, Task 7), used by Task 10

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitStatusTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Status;

namespace Darkraise.Tests.Git;

public sealed class GitStatusTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static StatusSnapshot Parse(params string[] records) =>
        GitStatus.Parse(Encoding.UTF8.GetBytes(string.Join('\0', records) + "\0"));

    private static StatusEntry Entry(
        string path,
        FileState index,
        FileState workTree,
        string? originalPath = null,
        SubmoduleChange submodule = SubmoduleChange.None
    ) => new(path, originalPath, index, workTree, false, false, submodule);

    private static StatusEntry Untracked(string path) =>
        new(path, null, FileState.None, FileState.None, true, false, SubmoduleChange.None);

    private static StatusEntry Conflicted(string path, FileState ours, FileState theirs) =>
        new(path, null, FileState.Unmerged | ours, FileState.Unmerged | theirs, false, true, SubmoduleChange.None);

    private const string Sha = "78981922613b2afb6025042ff6bd878ac1994e85";
    private const string Zero = "0000000000000000000000000000000000000000";

    [Fact]
    public void Ordinary_renamed_and_untracked_records_are_parsed()
    {
        var snapshot = Parse(
            $"# branch.oid {Sha}",
            "# branch.head main",
            $"1 .M N... 100644 100644 100644 {Sha} {Sha} a.txt",
            $"1 MM N... 100644 100644 100644 {Sha} {Sha} b.txt",
            $"2 R. N... 100644 100644 100644 {Sha} {Sha} R100 c renamed é.txt",
            "c.txt",
            $"1 D. N... 100644 000000 000000 {Sha} {Zero} d.txt",
            $"1 AM N... 000000 100644 100644 {Zero} {Sha} new.txt",
            $"1 .A N... 000000 000000 100644 {Zero} {Zero} ita.txt",
            "? dir/sub/u1.txt",
            "? dir/u 2.txt"
        );

        Assert.Equal(new BranchStatus("main", null, 0, 0, false), snapshot.Branch);
        Assert.Equal(
            new[]
            {
                Entry("a.txt", FileState.None, FileState.Modified),
                Entry("b.txt", FileState.Modified, FileState.Modified),
                Entry("c renamed é.txt", FileState.Renamed, FileState.None, "c.txt"),
                Entry("d.txt", FileState.Deleted, FileState.None),
                Entry("new.txt", FileState.Added, FileState.Modified),
                Entry("ita.txt", FileState.None, FileState.Added),
                Untracked("dir/sub/u1.txt"),
                Untracked("dir/u 2.txt"),
            },
            snapshot.Entries
        );
    }

    [Theory]
    [InlineData("# branch.head main|# branch.upstream origin/main|# branch.ab +1 -0", "main", "origin/main", 1, 0, false)]
    [InlineData("# branch.head topic|# branch.upstream origin/topic|# branch.ab +2 -3", "topic", "origin/topic", 2, 3, false)]
    [InlineData("# branch.head main|# branch.upstream origin/gone", "main", "origin/gone", 0, 0, false)]
    [InlineData("# branch.oid (initial)|# branch.head main", "main", null, 0, 0, false)]
    [InlineData("# branch.head (detached)", null, null, 0, 0, true)]
    public void Branch_headers_are_parsed(string records, string? head, string? upstream, int ahead, int behind, bool detached)
    {
        var snapshot = Parse(records.Split('|'));

        Assert.Equal(new BranchStatus(head, upstream, ahead, behind, detached), snapshot.Branch);
        Assert.Empty(snapshot.Entries);
    }

    [Fact]
    public void Unmerged_records_keep_both_sides()
    {
        var snapshot = Parse(
            $"u AA N... 000000 100644 100644 100644 {Zero} {Sha} {Sha} both.txt",
            $"u UU N... 100644 100644 100644 100644 {Sha} {Sha} {Sha} f.txt",
            $"u DU N... 100644 000000 100644 100644 {Sha} {Zero} {Sha} g.txt",
            $"u UD N... 100644 100644 000000 100644 {Sha} {Sha} {Zero} h with space.txt"
        );

        Assert.Equal(
            new[]
            {
                Conflicted("both.txt", FileState.Added, FileState.Added),
                Conflicted("f.txt", FileState.None, FileState.None),
                Conflicted("g.txt", FileState.Deleted, FileState.None),
                Conflicted("h with space.txt", FileState.None, FileState.Deleted),
            },
            snapshot.Entries
        );
    }

    [Fact]
    public void The_submodule_field_is_parsed()
    {
        var snapshot = Parse(
            $"1 .M SC.. 160000 160000 160000 {Sha} {Sha} mod",
            $"1 .M S.MU 160000 160000 160000 {Sha} {Sha} mod2",
            $"1 MM SCM. 160000 160000 160000 {Sha} {Sha} mod3"
        );

        Assert.Equal(
            new[]
            {
                SubmoduleChange.CommitChanged,
                SubmoduleChange.ModifiedContent | SubmoduleChange.UntrackedContent,
                SubmoduleChange.CommitChanged | SubmoduleChange.ModifiedContent,
            },
            snapshot.Entries.Select(entry => entry.Submodule)
        );
    }

    [Fact]
    public void Malformed_records_are_rejected()
    {
        Assert.Throws<FormatException>(() => Parse("1 .M N... truncated"));
    }

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static async Task WriteAsync(string repository, string relativePath, string content)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, content);
    }

    [Fact]
    public async Task A_working_repository_reports_every_kind_of_change()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "a.txt", "a\n");
        await WriteAsync(repository, "b.txt", "b\n");
        await WriteAsync(repository, "c.txt", "c\nc2\nc3\nc4\nc5\n");
        await WriteAsync(repository, "d.txt", "d\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await WriteAsync(repository, "a.txt", "a2\n");
        Directory.CreateDirectory(Path.Combine(repository, "tài liệu"));
        await _environment.GitAsync(repository, "mv", "c.txt", "tài liệu/c renamed.txt");
        await _environment.GitAsync(repository, "rm", "-q", "d.txt");
        await WriteAsync(repository, "b.txt", "b2\n");
        await _environment.GitAsync(repository, "add", "b.txt");
        await WriteAsync(repository, "b.txt", "b3\n");
        await WriteAsync(repository, "new.txt", "n\n");
        await _environment.GitAsync(repository, "add", "new.txt");
        await WriteAsync(repository, "ita.txt", "i\n");
        await _environment.GitAsync(repository, "add", "-N", "ita.txt");
        await WriteAsync(repository, "dir/sub/u1.txt", "u");
        await WriteAsync(repository, "dir/u 2.txt", "u");
        var layout = await LayoutAsync(repository);

        var all = await GitStatus.ReadAsync(_environment.Runner, layout);
        var tracked = await GitStatus.ReadAsync(_environment.Runner, layout, new StatusOptions { IncludeUntracked = false });

        Assert.Equal(new BranchStatus("main", null, 0, 0, false), all.Branch);
        var expected = new[]
        {
            Entry("a.txt", FileState.None, FileState.Modified),
            Entry("b.txt", FileState.Modified, FileState.Modified),
            Entry("d.txt", FileState.Deleted, FileState.None),
            Entry("ita.txt", FileState.None, FileState.Added),
            Entry("new.txt", FileState.Added, FileState.None),
            Entry("tài liệu/c renamed.txt", FileState.Renamed, FileState.None, "c.txt"),
            Untracked("dir/sub/u1.txt"),
            Untracked("dir/u 2.txt"),
        };
        Assert.Equal(expected, all.Entries);
        Assert.Equal(expected.Where(entry => !entry.IsUntracked), tracked.Entries);
    }

    [Fact]
    public async Task Renames_are_reported_even_when_the_user_turned_them_off()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "old.txt", "same content\n", "base");
        await _environment.GitAsync(repository, "config", "status.renames", "false");
        await _environment.GitAsync(repository, "mv", "old.txt", "new.txt");

        var snapshot = await GitStatus.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(new[] { Entry("new.txt", FileState.Renamed, FileState.None, "old.txt") }, snapshot.Entries);
    }

    [Fact]
    public async Task Upstream_distance_detached_and_unborn_heads_are_reported()
    {
        var remote = await _environment.InitRepositoryAsync("remote.git", "--bare");
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "remote", "add", "origin", remote);
        await _environment.GitAsync(repository, "push", "-q", "-u", "origin", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.CommitFileAsync(repository, "a.txt", "3\n", "three");
        var layout = await LayoutAsync(repository);

        var ahead = await GitStatus.ReadAsync(_environment.Runner, layout);
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");
        var detached = await GitStatus.ReadAsync(_environment.Runner, layout);
        var unborn = await GitStatus.ReadAsync(
            _environment.Runner,
            await LayoutAsync(await _environment.InitRepositoryAsync("empty"))
        );

        Assert.Equal(new BranchStatus("main", "origin/main", 2, 0, false), ahead.Branch);
        Assert.Equal(new BranchStatus(null, null, 0, 0, true), detached.Branch);
        Assert.Equal(new BranchStatus("main", null, 0, 0, false), unborn.Branch);
    }

    [Fact]
    public async Task Merge_conflicts_are_reported_with_both_sides()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "f.txt", "base\n");
        await WriteAsync(repository, "g.txt", "base\n");
        await WriteAsync(repository, "h.txt", "base\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await WriteAsync(repository, "f.txt", "main\n");
        await _environment.GitAsync(repository, "rm", "-q", "g.txt");
        await WriteAsync(repository, "h.txt", "main\n");
        await WriteAsync(repository, "both.txt", "main\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await WriteAsync(repository, "f.txt", "topic\n");
        await WriteAsync(repository, "g.txt", "topic\n");
        await _environment.GitAsync(repository, "rm", "-q", "h.txt");
        await WriteAsync(repository, "both.txt", "topic\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var merge = await _environment.Runner.RunAsync(
            new Darkraise.Git.Execution.GitInvocation(repository, ["merge", "topic"]) { IsRead = false }
        );
        Assert.Equal(1, merge.ExitCode);

        var snapshot = await GitStatus.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                Conflicted("both.txt", FileState.Added, FileState.Added),
                Conflicted("f.txt", FileState.None, FileState.None),
                Conflicted("g.txt", FileState.Deleted, FileState.None),
                Conflicted("h.txt", FileState.None, FileState.Deleted),
            },
            snapshot.Entries
        );
    }

    [Fact]
    public async Task Submodule_changes_are_reported_unless_dirt_is_ignored()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "l.txt", "l\n", "library");
        var repository = await _environment.InitRepositoryAsync("super");
        await _environment.CommitFileAsync(repository, "s.txt", "s\n", "super");
        foreach (var name in new[] { "moved", "dirty", "untracked" })
            await _environment.GitAsync(repository, "submodule", "add", "-q", library, name);
        await _environment.GitAsync(repository, "commit", "-q", "-m", "submodules");
        await _environment.CommitFileAsync(Path.Combine(repository, "moved"), "l.txt", "l2\n", "move on");
        await WriteAsync(Path.Combine(repository, "dirty"), "l.txt", "dirty\n");
        await WriteAsync(Path.Combine(repository, "untracked"), "new.txt", "u\n");
        var layout = await LayoutAsync(repository);

        var full = await GitStatus.ReadAsync(_environment.Runner, layout);
        var fast = await GitStatus.ReadAsync(_environment.Runner, layout, new StatusOptions { IgnoreSubmoduleDirt = true });

        Assert.Equal(
            new[]
            {
                Entry("dirty", FileState.None, FileState.Modified, submodule: SubmoduleChange.ModifiedContent),
                Entry("moved", FileState.None, FileState.Modified, submodule: SubmoduleChange.CommitChanged),
                Entry("untracked", FileState.None, FileState.Modified, submodule: SubmoduleChange.UntrackedContent),
            },
            full.Entries
        );
        Assert.Equal(
            new[] { Entry("moved", FileState.None, FileState.Modified, submodule: SubmoduleChange.CommitChanged) },
            fast.Entries
        );
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitStatusTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Status` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Status/GitStatus.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Status;

[Flags]
public enum FileState
{
    None = 0,
    Modified = 1,
    Added = 2,
    Deleted = 4,
    Renamed = 8,
    Copied = 16,
    TypeChanged = 32,
    Unmerged = 64,
}

[Flags]
public enum SubmoduleChange
{
    None = 0,
    CommitChanged = 1,
    ModifiedContent = 2,
    UntrackedContent = 4,
}

public sealed record StatusEntry(
    string Path,
    string? OriginalPath,
    FileState Index,
    FileState WorkTree,
    bool IsUntracked,
    bool IsConflicted,
    SubmoduleChange Submodule
);

public sealed record BranchStatus(string? Head, string? Upstream, int Ahead, int Behind, bool IsDetached);

public sealed record StatusSnapshot(BranchStatus Branch, IReadOnlyList<StatusEntry> Entries);

public sealed record StatusOptions
{
    public bool IncludeUntracked { get; init; } = true;

    public bool IgnoreSubmoduleDirt { get; init; }
}

public static class GitStatus
{
    public static async Task<StatusSnapshot> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        StatusOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        options ??= new StatusOptions();

        // --renames overrides status.renames=false; untracked files are listed one by one, not as directories.
        string[] arguments =
        [
            "status",
            "--porcelain=v2",
            "-z",
            "--branch",
            "--renames",
            options.IncludeUntracked ? "--untracked-files=all" : "--untracked-files=no",
            options.IgnoreSubmoduleDirt ? "--ignore-submodules=dirty" : "--ignore-submodules=none",
        ];
        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
            throw new GitCommandException(result);
        return Parse(result.StandardOutput);
    }

    // porcelain v2 with -z: "1 XY sub mH mI mW hH hI path", "2 XY sub mH mI mW hH hI Xscore path" followed by
    // the original path as its own record, "u XY sub m1 m2 m3 mW h1 h2 h3 path", "? path", "# branch.* value".
    internal static StatusSnapshot Parse(ReadOnlySpan<byte> output)
    {
        var records = Encoding.UTF8.GetString(output).Split('\0');
        string? head = null;
        string? upstream = null;
        int ahead = 0,
            behind = 0;
        var detached = false;
        var entries = new List<StatusEntry>();
        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            if (record.Length < 2)
                continue;
            switch (record[0])
            {
                case '#':
                    ReadHeader(record, ref head, ref upstream, ref ahead, ref behind, ref detached);
                    break;
                case '1':
                {
                    var fields = Fields(record, 9);
                    entries.Add(Changed(fields[1], fields[2], fields[8], null));
                    break;
                }
                case '2':
                {
                    var fields = Fields(record, 10);
                    var original = i + 1 < records.Length ? records[++i] : null;
                    entries.Add(Changed(fields[1], fields[2], fields[9], original));
                    break;
                }
                case 'u':
                {
                    var fields = Fields(record, 11);
                    entries.Add(
                        new StatusEntry(
                            fields[10],
                            null,
                            FileState.Unmerged | State(fields[1][0]),
                            FileState.Unmerged | State(fields[1][1]),
                            IsUntracked: false,
                            IsConflicted: true,
                            Submodule(fields[2])
                        )
                    );
                    break;
                }
                case '?':
                    entries.Add(
                        new StatusEntry(record[2..], null, FileState.None, FileState.None, true, false, SubmoduleChange.None)
                    );
                    break;
            }
        }

        return new StatusSnapshot(new BranchStatus(head, upstream, ahead, behind, detached), entries);
    }

    private static string[] Fields(string record, int count)
    {
        var fields = record.Split(' ', count);
        if (fields.Length < count || fields[1].Length != 2)
            throw new FormatException($"Unexpected git status record: {record}");
        return fields;
    }

    private static StatusEntry Changed(string xy, string submodule, string path, string? originalPath) =>
        new(path, originalPath, State(xy[0]), State(xy[1]), false, false, Submodule(submodule));

    private static void ReadHeader(
        string record,
        ref string? head,
        ref string? upstream,
        ref int ahead,
        ref int behind,
        ref bool detached
    )
    {
        if (record.StartsWith("# branch.head ", StringComparison.Ordinal))
        {
            var value = record["# branch.head ".Length..];
            detached = value == "(detached)";
            head = detached ? null : value;
        }
        else if (record.StartsWith("# branch.upstream ", StringComparison.Ordinal))
        {
            upstream = record["# branch.upstream ".Length..];
        }
        else if (record.StartsWith("# branch.ab ", StringComparison.Ordinal))
        {
            // "+<ahead> -<behind>"
            var parts = record["# branch.ab ".Length..].Split(' ');
            if (parts.Length == 2)
            {
                ahead = int.Parse(parts[0].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
                behind = int.Parse(parts[1].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
            }
        }
    }

    // In an unmerged record X and Y name the two sides; 'U' means that side modified the path.
    private static FileState State(char code) =>
        code switch
        {
            'M' => FileState.Modified,
            'A' => FileState.Added,
            'D' => FileState.Deleted,
            'R' => FileState.Renamed,
            'C' => FileState.Copied,
            'T' => FileState.TypeChanged,
            _ => FileState.None,
        };

    // "N..." for an ordinary path; "S<c><m><u>" for a submodule.
    private static SubmoduleChange Submodule(string field)
    {
        if (field.Length != 4 || field[0] != 'S')
            return SubmoduleChange.None;
        var change = SubmoduleChange.None;
        if (field[1] == 'C')
            change |= SubmoduleChange.CommitChanged;
        if (field[2] == 'M')
            change |= SubmoduleChange.ModifiedContent;
        if (field[3] == 'U')
            change |= SubmoduleChange.UntrackedContent;
        return change;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitStatusTests`
Expected: PASS, 14 tests (5 theory rows, 9 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Status/GitStatus.cs tests/Darkraise.Tests/Git/GitStatusTests.cs
git add src/Darkraise/Git/Status tests/Darkraise.Tests/Git/GitStatusTests.cs
git commit -m "feat(git): read working-tree status"
```

---

### Task 8: Working-tree and untracked diffs

**Files:**
- Modify: `src/Darkraise/Git/Diff/GitDiff.cs` (new members before `PatchArguments`)
- Test: `tests/Darkraise.Tests/Git/GitWorkTreeDiffTests.cs`

**Interfaces:**
- Consumes: F3's `GitDiff` (its private `RunAsync` and `Literal`), `UnifiedDiffParser`, `FileDiff`, `DiffOptions`; F0's `NameStatusParser`, `FileChange`, `ObjectFormat`; `GitIsolation.ExtraConfig` (Task 3) (Contracts)
- Produces: `GitDiff.ReadWorkTreeAsync`, `GitDiff.ReadUntrackedAsync` (Contracts, Task 8), used by Tasks 10 and 11

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitWorkTreeDiffTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class GitWorkTreeDiffTests : IDisposable
{
    private static readonly DiffOptions Defaults = new();

    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path, GitRunner? runner = null)
    {
        var result = await RepositoryLocator.OpenAsync(runner ?? _environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static async Task WriteAsync(string repository, string relativePath, string content)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, Encoding.UTF8.GetBytes(content));
    }

    private static string[] Texts(FileDiff? diff) =>
        diff!.Hunks.SelectMany(hunk => hunk.Lines).Select(line => line.Text).ToArray();

    private static DiffLineKind[] Kinds(FileDiff? diff) =>
        diff!.Hunks.SelectMany(hunk => hunk.Lines).Select(line => line.Kind).ToArray();

    private Task<FileDiff?> WorkTreeAsync(RepositoryLayout layout, string path, bool staged, DiffOptions? options = null) =>
        GitDiff.ReadWorkTreeAsync(_environment.Runner, layout, path, staged, options ?? Defaults);

    [Fact]
    public async Task Staged_and_unstaged_changes_of_one_file_are_read_separately()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "b.txt", "one\ntwo\n", "base");
        await WriteAsync(repository, "b.txt", "one\nTWO\n");
        await _environment.GitAsync(repository, "add", "b.txt");
        await WriteAsync(repository, "b.txt", "one\nTWO\nthree\n");
        var layout = await LayoutAsync(repository);

        var staged = await WorkTreeAsync(layout, "b.txt", staged: true);
        var unstaged = await WorkTreeAsync(layout, "b.txt", staged: false);

        Assert.Equal((ChangeKind.Modified, "b.txt", "b.txt"), (staged!.Kind, staged.OldPath, staged.NewPath));
        Assert.Equal(new[] { "one", "two", "TWO" }, Texts(staged));
        Assert.Equal(new[] { "one", "TWO", "three" }, Texts(unstaged));
        Assert.Equal(new[] { DiffLineKind.Context, DiffLineKind.Context, DiffLineKind.Added }, Kinds(unstaged));
    }

    [Fact]
    public async Task A_staged_rename_keeps_its_old_path()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var numbers = string.Concat(Enumerable.Range(1, 20).Select(i => $"{i}\n"));
        await _environment.CommitFileAsync(repository, "old name.txt", numbers, "base");
        Directory.CreateDirectory(Path.Combine(repository, "tài liệu"));
        await _environment.GitAsync(repository, "mv", "old name.txt", "tài liệu/new name.txt");
        await WriteAsync(repository, "tài liệu/new name.txt", numbers.Replace("10\n", "ten\n"));
        await _environment.GitAsync(repository, "add", "-A");
        var layout = await LayoutAsync(repository);

        var diff = await WorkTreeAsync(layout, "tài liệu/new name.txt", staged: true);

        Assert.Equal((ChangeKind.Renamed, "old name.txt", "tài liệu/new name.txt"), (diff!.Kind, diff.OldPath, diff.NewPath));
        Assert.Contains(new DiffLine(DiffLineKind.Added, null, 10, "ten"), diff.Hunks[0].Lines);
    }

    [Fact]
    public async Task A_file_staged_on_an_unborn_branch_is_added()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "first.txt", "hello\n");
        await _environment.GitAsync(repository, "add", "first.txt");

        var diff = await WorkTreeAsync(await LayoutAsync(repository), "first.txt", staged: true);

        Assert.Equal((ChangeKind.Added, null, "first.txt", "100644"), (diff!.Kind, diff.OldPath, diff.NewPath, diff.NewMode));
        Assert.Equal(new[] { new DiffLine(DiffLineKind.Added, null, 1, "hello") }, diff.Hunks[0].Lines);
    }

    [Fact]
    public async Task An_intent_to_add_file_shows_all_its_lines_as_unstaged()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await WriteAsync(repository, "new.txt", "one\ntwo\n");
        await _environment.GitAsync(repository, "add", "-N", "new.txt");
        var layout = await LayoutAsync(repository);

        var unstaged = await WorkTreeAsync(layout, "new.txt", staged: false);
        var staged = await WorkTreeAsync(layout, "new.txt", staged: true);

        Assert.Equal((ChangeKind.Added, null, "new.txt"), (unstaged!.Kind, unstaged.OldPath, unstaged.NewPath));
        Assert.Equal(new[] { "one", "two" }, Texts(unstaged));
        Assert.Null(staged);
    }

    [Fact]
    public async Task Unchanged_and_conflicted_paths_have_no_diff()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");
        await _environment.CommitFileAsync(repository, "b.txt", "b\n", "b");
        await _environment.Runner.RunAsync(new GitInvocation(repository, ["merge", "topic"]) { IsRead = false });
        var layout = await LayoutAsync(repository);

        Assert.Null(await WorkTreeAsync(layout, "b.txt", staged: false));
        Assert.Null(await WorkTreeAsync(layout, "b.txt", staged: true));
        Assert.Null(await WorkTreeAsync(layout, "a.txt", staged: false));
        Assert.Null(await WorkTreeAsync(layout, "a.txt", staged: false, new DiffOptions { IgnoreWhitespace = true }));
    }

    [Fact]
    public async Task A_whitespace_only_change_is_hunkless_with_whitespace_ignored_and_a_touched_file_has_no_diff()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "w.txt", "a b\n", "base");
        await _environment.CommitFileAsync(repository, "t.txt", "same\n", "touched");
        await WriteAsync(repository, "w.txt", "a   b\n");
        File.SetLastWriteTimeUtc(Path.Combine(repository, "t.txt"), DateTime.UtcNow.AddMinutes(5));
        var layout = await LayoutAsync(repository);

        var ignored = await WorkTreeAsync(layout, "w.txt", staged: false, new DiffOptions { IgnoreWhitespace = true });
        var shown = await WorkTreeAsync(layout, "w.txt", staged: false);
        var touched = await WorkTreeAsync(layout, "t.txt", staged: false);

        Assert.Equal((ChangeKind.Modified, "w.txt"), (ignored!.Kind, ignored.NewPath));
        Assert.Empty(ignored.Hunks);
        Assert.Single(shown!.Hunks);
        Assert.Null(touched);
    }

    [Fact]
    public async Task The_users_diff_settings_do_not_change_the_patch()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        foreach (
            var setting in new[] { "diff.noprefix=true", "diff.mnemonicPrefix=true", "diff.external=false", "diff.relative=true" }
        )
        {
            var parts = setting.Split('=');
            await _environment.GitAsync(repository, "config", parts[0], parts[1]);
        }
        await WriteAsync(repository, "a.txt", "a\nb\n");
        await _environment.GitAsync(repository, "add", "a.txt");
        await WriteAsync(repository, "a.txt", "a\nb\nc\n");
        await WriteAsync(repository, "u.txt", "u\n");
        var layout = await LayoutAsync(repository);

        var unstaged = await WorkTreeAsync(layout, "a.txt", staged: false);
        var staged = await WorkTreeAsync(layout, "a.txt", staged: true);
        var untracked = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "u.txt", Defaults);

        Assert.Equal(new[] { "a", "b", "c" }, Texts(unstaged));
        Assert.Equal(new[] { "a", "b" }, Texts(staged));
        Assert.Equal(new[] { "u" }, Texts(untracked));
    }

    [Fact]
    public async Task An_untracked_file_reads_as_all_added()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await WriteAsync(repository, "sub dir/tài liệu.txt", "one\ntwo");
        var layout = await LayoutAsync(repository);

        var diff = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "sub dir/tài liệu.txt", Defaults);

        Assert.NotNull(diff);
        Assert.Equal(
            (ChangeKind.Added, null, "sub dir/tài liệu.txt", "100644"),
            (diff.Kind, diff.OldPath, diff.NewPath, diff.NewMode)
        );
        Assert.Equal(
            new[]
            {
                new DiffLine(DiffLineKind.Added, null, 1, "one"),
                new DiffLine(DiffLineKind.Added, null, 2, "two"),
                new DiffLine(DiffLineKind.NoNewlineMarker, null, null, "No newline at end of file"),
            },
            diff.Hunks[0].Lines
        );
    }

    [Fact]
    public async Task Binary_large_and_missing_untracked_files()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), [0, 1, 2, 3]);
        await WriteAsync(repository, "big.txt", new string('x', 2000));
        var layout = await LayoutAsync(repository);

        var binary = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "bin.dat", Defaults);
        var big = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "big.txt", new DiffOptions { MaxBytes = 1000 });
        var missing = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "missing.txt", Defaults);

        Assert.True(binary!.IsBinary);
        Assert.Empty(binary.Hunks);
        Assert.Equal((true, "big.txt"), (big!.IsTruncated, big.NewPath));
        Assert.Empty(big.Hunks);
        Assert.Null(missing);
    }

    [Fact]
    public async Task A_crlf_work_tree_under_autocrlf_diffs_as_lf()
    {
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "f.txt", "l1\r\nl2\r\n");
        await runner.RunAsync(new GitInvocation(repository, ["add", "f.txt"]) { IsRead = false });
        await runner.RunAsync(new GitInvocation(repository, ["commit", "-q", "-m", "base"]) { IsRead = false });
        await WriteAsync(repository, "f.txt", "l1\r\nl2 changed\r\n");
        var layout = await LayoutAsync(repository, runner);

        var diff = await GitDiff.ReadWorkTreeAsync(runner, layout, "f.txt", staged: false, Defaults);

        Assert.Equal(new[] { "l1", "l2", "l2 changed" }, Texts(diff));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitWorkTreeDiffTests`
Expected: build fails with CS0117 (`GitDiff` does not contain a definition for `ReadWorkTreeAsync`).

- [ ] **Step 3: Check the anchor**

Run: `grep -c '    internal static string\[\] PatchArguments(DiffOptions options)' src/Darkraise/Git/Diff/GitDiff.cs; grep -cE 'using Darkraise\.Git\.(Layout|Log);|using System\.Globalization;' src/Darkraise/Git/Diff/GitDiff.cs`
Expected: `1`, then `3`. Anything else means F3's `GitDiff` changed: stop and report it.

- [ ] **Step 4: Add the readers**

In `src/Darkraise/Git/Diff/GitDiff.cs`, directly before the line `    internal static string[] PatchArguments(DiffOptions options)`, insert:

```csharp
    // Unstaged: index against work tree (diff-files). Staged: HEAD, or the empty tree on an unborn branch, against
    // the index (diff-index --cached), with rename detection. Both are plumbing, so the user's diff.* settings do not
    // change the patch. Null for a path without changes and for a conflicted path.
    public static async Task<FileDiff?> ReadWorkTreeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool staged,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        string[] command = staged ? ["diff-index", "--cached", "--ita-invisible-in-index", "-M"] : ["diff-files"];
        string[] baseTree = staged ? [await StagedBaseAsync(runner, layout, cancellationToken).ConfigureAwait(false)] : [];
        var changes = await RunAsync(
                runner,
                layout,
                [.. command, "-r", "-z", "--name-status", .. baseTree, "--"],
                cancellationToken
            )
            .ConfigureAwait(false);
        FileChange? change = null;
        foreach (var candidate in NameStatusParser.Parse(changes))
        {
            if (candidate.Path == path)
            {
                change = candidate;
                break;
            }
        }
        // A conflicted path has no two-sided diff; the conflict resolver reads its stages instead.
        if (change is null || change.Kind == ChangeKind.Unmerged)
            return null;

        string[] pathspec = change.OldPath is { } oldPath ? [oldPath, change.Path] : [change.Path];
        var patch = await RunAsync(
                runner,
                layout,
                [.. command, .. WorkTreePatchArguments(options), .. baseTree, .. Literal(pathspec)],
                cancellationToken
            )
            .ConfigureAwait(false);
        foreach (var diff in UnifiedDiffParser.Parse(patch, options))
        {
            if ((diff.NewPath ?? diff.OldPath) == change.Path)
                return diff;
        }

        // -w prints nothing for a whitespace-only change; without -w an empty patch means the file only looked
        // modified because its stat data changed. With -w the two cannot be told apart, so a stat-only change also
        // reads as a hunk-less entry; git status (which refreshes the stat data) does not list such a file.
        return options.IgnoreWhitespace
            ? new FileDiff(
                change.Kind == ChangeKind.Added ? null : change.OldPath ?? change.Path,
                change.Kind == ChangeKind.Deleted ? null : change.Path,
                change.Kind,
                false,
                null,
                null,
                change.Similarity,
                [],
                false
            )
            : null;
    }

    // An untracked file as an all-added diff. diff --no-index is porcelain, so the prefixes, external drivers and
    // textconv are pinned explicitly; it exits 1 when the files differ.
    public static async Task<FileDiff?> ReadUntrackedAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        DiffOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);

        var workTree = layout.WorkTree ?? throw new InvalidOperationException("A bare repository has no untracked files.");
        var file = new FileInfo(Path.Combine(workTree, path));
        if (!file.Exists)
            return null;
        if (file.Length > options.MaxBytes)
            return new FileDiff(null, path, ChangeKind.Added, false, null, null, null, [], true);

        var result = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    [
                        "diff",
                        "--no-index",
                        "--no-color",
                        "--no-ext-diff",
                        "--no-textconv",
                        "--src-prefix=a/",
                        "--dst-prefix=b/",
                        .. ContextArguments(options),
                        "--",
                        "/dev/null",
                        path,
                    ]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (result.ExitCode is not (0 or 1))
            throw new GitCommandException(result);
        foreach (var diff in UnifiedDiffParser.Parse(result.StandardOutput, options))
        {
            if (diff.NewPath == path)
                return diff;
        }
        return null;
    }

    private static string[] WorkTreePatchArguments(DiffOptions options) => ["-p", "--no-color", .. ContextArguments(options)];

    private static string[] ContextArguments(DiffOptions options)
    {
        var context = "-U" + Math.Max(0, options.ContextLines).ToString(CultureInfo.InvariantCulture);
        return options.IgnoreWhitespace ? [context, "-w"] : [context];
    }

    private static async Task<string> StagedBaseAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        var head = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "-q", "--verify", "HEAD^{commit}"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (head.Success)
            return head.OutputText.Trim();
        if (head.ExitCode != 1)
            throw new GitCommandException(head);
        return layout.ObjectFormat == ObjectFormat.Sha256 ? EmptyTreeSha256 : EmptyTreeSha1;
    }

    private const string EmptyTreeSha1 = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string EmptyTreeSha256 = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";
```

- [ ] **Step 5: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.GitWorkTreeDiffTests
tools/test.sh Darkraise.Tests.Git.GitDiffTests
```

Expected: PASS, 10 tests; then F3's commit-diff tests still PASS, 8 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Diff/GitDiff.cs tests/Darkraise.Tests/Git/GitWorkTreeDiffTests.cs
git add src/Darkraise/Git/Diff/GitDiff.cs tests/Darkraise.Tests/Git/GitWorkTreeDiffTests.cs
git commit -m "feat(git): diff the index, work tree and new files"
```

---

### Task 9: Partial patch builder

**Files:**
- Create: `src/Darkraise/Git/Staging/PartialPatchBuilder.cs`
- Test: `tests/Darkraise.Tests/Git/PartialPatchBuilderTests.cs`

**Interfaces:**
- Consumes: F3's `FileDiff`, `DiffHunk`, `DiffLine`, `DiffLineKind`, `UnifiedDiffParser` (internal overload), `DiffOptions`; F0's `ChangeKind` (Contracts)
- Produces: `ApplyMode`, `DiffLineRef`, `PartialPatchBuilder` and their semantics (Contracts, Task 9), used by Tasks 10 and 11

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2: a patch that selects the wrong lines discards the wrong lines (Task 10). `git apply` refuses a patch whose context does not match, so a malformed patch fails safely; the tests below pin the exact patch text, and Task 11 applies real ones. Worked example for the recount, forward (`Stage`): a hunk `@@ -1,7 +1,7 @@` with lines ` 1 2 3 +3.5 4 5 -6 7` and only `+3.5` selected keeps `-6` as context, so the old side stays 7 lines and the new side becomes 8: `@@ -1,7 +1,8 @@`. A later hunk's new start moves by the lines earlier emitted hunks added (`+9,4` becomes `+10,4`). In reverse (`Unstage`, `DiscardWorkTree`) the new side is unchanged and the old start moves instead.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/PartialPatchBuilderTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Staging;

namespace Darkraise.Tests.Git;

public sealed class PartialPatchBuilderTests
{
    private static FileDiff Diff(string patch) =>
        Assert.Single(UnifiedDiffParser.Parse(Encoding.UTF8.GetBytes(patch), new DiffOptions(), 1252));

    private static string Build(FileDiff diff, ApplyMode mode, params (int Hunk, int Line)[] lines) =>
        Encoding.UTF8.GetString(
            PartialPatchBuilder.Build(diff, lines.Select(l => new DiffLineRef(l.Hunk, l.Line)).ToHashSet(), mode)
        );

    // Old: 1 2 3 4 5 6 7 8 9 10 11 12. New: 1 2 3 three-and-a-half 4 5 7 8 9 10 11 twelve.
    private const string TwoHunks =
        "diff --git a/f.txt b/f.txt\n"
        + "index 1111111..2222222 100644\n"
        + "--- a/f.txt\n"
        + "+++ b/f.txt\n"
        + "@@ -1,7 +1,7 @@\n"
        + " 1\n 2\n 3\n+3.5\n 4\n 5\n-6\n 7\n"
        + "@@ -9,4 +9,4 @@\n"
        + " 9\n 10\n 11\n-12\n+twelve\n";

    [Fact]
    public void Staging_one_added_line_keeps_unselected_deletions_as_context()
    {
        var patch = Build(Diff(TwoHunks), ApplyMode.Stage, (0, 3));

        Assert.Equal(
            "diff --git a/f.txt b/f.txt\n--- a/f.txt\n+++ b/f.txt\n@@ -1,7 +1,8 @@\n 1\n 2\n 3\n+3.5\n 4\n 5\n 6\n 7\n",
            patch
        );
    }

    [Fact]
    public void A_later_hunk_is_shifted_by_the_lines_an_earlier_one_adds()
    {
        var patch = Build(Diff(TwoHunks), ApplyMode.Stage, (0, 3), (1, 3), (1, 4));

        Assert.Equal(
            "diff --git a/f.txt b/f.txt\n--- a/f.txt\n+++ b/f.txt\n"
                + "@@ -1,7 +1,8 @@\n 1\n 2\n 3\n+3.5\n 4\n 5\n 6\n 7\n"
                + "@@ -9,4 +10,4 @@\n 9\n 10\n 11\n-12\n+twelve\n",
            patch
        );
    }

    [Fact]
    public void Unstaging_one_deleted_line_drops_unselected_deletions_and_keeps_unselected_additions()
    {
        var patch = Build(Diff(TwoHunks), ApplyMode.Unstage, (0, 6), (1, 4));

        Assert.Equal(
            "diff --git a/f.txt b/f.txt\n--- a/f.txt\n+++ b/f.txt\n"
                + "@@ -1,8 +1,7 @@\n 1\n 2\n 3\n 3.5\n 4\n 5\n-6\n 7\n"
                + "@@ -10,3 +9,4 @@\n 9\n 10\n 11\n+twelve\n",
            patch
        );
    }

    [Fact]
    public void Build_hunk_selects_every_changed_line_of_that_hunk()
    {
        var diff = Diff(TwoHunks);

        Assert.Equal(
            Build(diff, ApplyMode.DiscardWorkTree, (1, 3), (1, 4)),
            Encoding.UTF8.GetString(PartialPatchBuilder.BuildHunk(diff, 1, ApplyMode.DiscardWorkTree))
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => PartialPatchBuilder.BuildHunk(diff, 2, ApplyMode.Stage));
    }

    [Fact]
    public void Nothing_selected_builds_an_empty_patch()
    {
        Assert.Empty(PartialPatchBuilder.Build(Diff(TwoHunks), new HashSet<DiffLineRef> { new(0, 0) }, ApplyMode.Stage));
        Assert.Empty(PartialPatchBuilder.Build(Diff(TwoHunks), new HashSet<DiffLineRef>(), ApplyMode.Unstage));
    }

    // Old: "a\nb" without a final newline. New: "a\nc\n".
    private const string NoNewline =
        "diff --git a/n.txt b/n.txt\n"
        + "index 1111111..2222222 100644\n"
        + "--- a/n.txt\n"
        + "+++ b/n.txt\n"
        + "@@ -1,2 +1,2 @@\n"
        + " a\n-b\n\\ No newline at end of file\n+c\n";

    [Fact]
    public void Staging_a_line_after_a_last_line_without_newline_gives_that_line_one()
    {
        var patch = Build(Diff(NoNewline), ApplyMode.Stage, (0, 3));

        Assert.Equal(
            "diff --git a/n.txt b/n.txt\n--- a/n.txt\n+++ b/n.txt\n@@ -1,2 +1,3 @@\n a\n-b\n\\ No newline at end of file\n+b\n+c\n",
            patch
        );
    }

    [Fact]
    public void Staging_only_the_deletion_keeps_the_marker_on_the_removed_line()
    {
        var patch = Build(Diff(NoNewline), ApplyMode.Stage, (0, 1));

        Assert.Equal(
            "diff --git a/n.txt b/n.txt\n--- a/n.txt\n+++ b/n.txt\n@@ -1,2 +1,1 @@\n a\n-b\n\\ No newline at end of file\n",
            patch
        );
    }

    [Fact]
    public void Restoring_a_line_without_newline_before_kept_lines_gives_it_one()
    {
        var patch = Build(Diff(NoNewline), ApplyMode.DiscardWorkTree, (0, 1));

        Assert.Equal("diff --git a/n.txt b/n.txt\n--- a/n.txt\n+++ b/n.txt\n@@ -1,3 +1,2 @@\n a\n-b\n c\n", patch);
    }

    private const string AddedFile =
        "diff --git a/new file.txt b/new file.txt\n"
        + "new file mode 100644\n"
        + "index 0000000..2222222\n"
        + "--- /dev/null\n"
        + "+++ b/new file.txt\t\n"
        + "@@ -0,0 +1,3 @@\n"
        + "+one\n+two\n+three\n";

    [Fact]
    public void An_added_file_stages_selected_lines_as_a_new_file()
    {
        var patch = Build(Diff(AddedFile), ApplyMode.Stage, (0, 0), (0, 2));

        Assert.Equal(
            "diff --git a/new file.txt b/new file.txt\nnew file mode 100644\n--- /dev/null\n+++ b/new file.txt\t\n@@ -0,0 +1,2 @@\n+one\n+three\n",
            patch
        );
    }

    [Fact]
    public void An_added_file_unstages_some_lines_as_a_modification_and_all_lines_as_a_new_file()
    {
        var some = Build(Diff(AddedFile), ApplyMode.Unstage, (0, 1));
        var all = Build(Diff(AddedFile), ApplyMode.Unstage, (0, 0), (0, 1), (0, 2));

        Assert.Equal(
            "diff --git a/new file.txt b/new file.txt\n--- a/new file.txt\t\n+++ b/new file.txt\t\n@@ -1,2 +1,3 @@\n one\n+two\n three\n",
            some
        );
        Assert.Equal(
            "diff --git a/new file.txt b/new file.txt\nnew file mode 100644\n--- /dev/null\n+++ b/new file.txt\t\n@@ -0,0 +1,3 @@\n+one\n+two\n+three\n",
            all
        );
    }

    private const string DeletedFile =
        "diff --git a/gone.txt b/gone.txt\n"
        + "deleted file mode 100644\n"
        + "index 2222222..0000000\n"
        + "--- a/gone.txt\n"
        + "+++ /dev/null\n"
        + "@@ -1,3 +0,0 @@\n"
        + "-one\n-two\n-three\n";

    [Fact]
    public void A_deleted_file_stages_some_lines_as_a_modification_and_all_lines_as_a_deletion()
    {
        var some = Build(Diff(DeletedFile), ApplyMode.Stage, (0, 1));
        var all = Build(Diff(DeletedFile), ApplyMode.Stage, (0, 0), (0, 1), (0, 2));

        Assert.Equal(
            "diff --git a/gone.txt b/gone.txt\n--- a/gone.txt\n+++ b/gone.txt\n@@ -1,3 +1,2 @@\n one\n-two\n three\n",
            some
        );
        Assert.Equal(
            "diff --git a/gone.txt b/gone.txt\ndeleted file mode 100644\n--- a/gone.txt\n+++ /dev/null\n@@ -1,3 +0,0 @@\n-one\n-two\n-three\n",
            all
        );
    }

    [Fact]
    public void Restoring_lines_of_a_deleted_file_recreates_it_from_the_selection()
    {
        var patch = Build(Diff(DeletedFile), ApplyMode.DiscardWorkTree, (0, 0), (0, 2));

        Assert.Equal(
            "diff --git a/gone.txt b/gone.txt\ndeleted file mode 100644\n--- a/gone.txt\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-one\n-three\n",
            patch
        );
    }

    [Theory]
    [InlineData("diff --git a/b.dat b/b.dat\nindex 1111111..2222222 100644\nBinary files a/b.dat and b/b.dat differ\n")]
    [InlineData("diff --git a/m.sh b/m.sh\nold mode 100644\nnew mode 100755\n")]
    [InlineData(
        "diff --git a/m.sh b/m.sh\nold mode 100644\nnew mode 100755\nindex 1111111..2222222\n--- a/m.sh\n+++ b/m.sh\n@@ -1 +1 @@\n-a\n+b\n"
    )]
    [InlineData(
        "diff --git a/old.txt b/new.txt\nsimilarity index 90%\nrename from old.txt\nrename to new.txt\nindex 1111111..2222222 100644\n--- a/old.txt\n+++ b/new.txt\n@@ -1 +1 @@\n-a\n+b\n"
    )]
    [InlineData(
        "diff --git a/mod b/mod\nindex 1111111..2222222 160000\n--- a/mod\n+++ b/mod\n@@ -1 +1 @@\n-Subproject commit 1111111111111111111111111111111111111111\n+Subproject commit 2222222222222222222222222222222222222222\n"
    )]
    [InlineData(
        "diff --git a/big.psd b/big.psd\nindex 1111111..2222222 100644\n--- a/big.psd\n+++ b/big.psd\n@@ -1,3 +1,3 @@\n version https://git-lfs.github.com/spec/v1\n-oid sha256:aaaa\n+oid sha256:bbbb\n size 10\n"
    )]
    public void Whole_file_changes_cannot_be_applied_partially(string patch)
    {
        var diff = Diff(patch);

        Assert.False(PartialPatchBuilder.CanPartiallyApply(diff));
        Assert.Throws<ArgumentException>(() => PartialPatchBuilder.Build(diff, new HashSet<DiffLineRef>(), ApplyMode.Stage));
    }

    [Fact]
    public void A_truncated_diff_cannot_be_applied_partially()
    {
        var diff = Assert.Single(
            UnifiedDiffParser.Parse(Encoding.UTF8.GetBytes(TwoHunks), new DiffOptions { MaxLines = 3 }, 1252)
        );

        Assert.True(diff.IsTruncated);
        Assert.False(PartialPatchBuilder.CanPartiallyApply(diff));
    }

    [Fact]
    public void Text_changes_to_modified_added_and_deleted_files_can_be_applied_partially()
    {
        Assert.True(PartialPatchBuilder.CanPartiallyApply(Diff(TwoHunks)));
        Assert.True(PartialPatchBuilder.CanPartiallyApply(Diff(AddedFile)));
        Assert.True(PartialPatchBuilder.CanPartiallyApply(Diff(DeletedFile)));
    }

    [Fact]
    public void Names_git_would_quote_are_quoted()
    {
        var diff = new FileDiff(
            "say \"hi\".txt",
            "say \"hi\".txt",
            Darkraise.Git.Log.ChangeKind.Modified,
            false,
            "100644",
            "100644",
            null,
            [
                new DiffHunk(
                    1,
                    1,
                    1,
                    1,
                    "@@ -1 +1 @@",
                    [new DiffLine(DiffLineKind.Deleted, 1, null, "a"), new DiffLine(DiffLineKind.Added, null, 1, "b")]
                ),
            ],
            false
        );

        var patch = Build(diff, ApplyMode.Stage, (0, 0), (0, 1));

        Assert.StartsWith(
            "diff --git \"a/say \\\"hi\\\".txt\" \"b/say \\\"hi\\\".txt\"\n--- \"a/say \\\"hi\\\".txt\"\n+++ \"b/say \\\"hi\\\".txt\"\n",
            patch
        );
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.PartialPatchBuilderTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Staging` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Staging/PartialPatchBuilder.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;

namespace Darkraise.Git.Staging;

public enum ApplyMode
{
    Stage,
    Unstage,
    DiscardWorkTree,
}

public readonly record struct DiffLineRef(int Hunk, int Line);

// Builds a patch holding only the selected lines of a diff read with IgnoreWhitespace off (spec 6.1). Stage applies
// it forward to the index; Unstage and DiscardWorkTree apply it in reverse, to the index and to the work tree.
// Forward, an unselected deletion stays as context where it was and an unselected addition is dropped; in reverse
// the roles swap. So staging "-3 +three" of "-3 -4 +three +four" yields "4" then "three".
// Hunk headers are recounted and "\ No newline at end of file" markers kept, so git apply needs no fuzz.
public static class PartialPatchBuilder
{
    private const string GitlinkMode = "160000";
    private const string LfsPointerStart = "version https://git-lfs.github.com/spec/v1";

    private readonly record struct PatchLine(char Marker, string Text, bool NoNewline);

    // Binary, LFS pointer, submodule, mode-change, rename, copy and type-change diffs stage only as a whole file.
    public static bool CanPartiallyApply(FileDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        if (diff.IsBinary || diff.IsTruncated || diff.Hunks.Count == 0)
            return false;
        if (diff.Kind is not (ChangeKind.Modified or ChangeKind.Added or ChangeKind.Deleted))
            return false;
        if (diff.OldMode == GitlinkMode || diff.NewMode == GitlinkMode)
            return false;
        if (diff.OldMode is not null && diff.NewMode is not null && diff.OldMode != diff.NewMode)
            return false;
        foreach (var hunk in diff.Hunks)
        {
            foreach (var line in hunk.Lines)
            {
                if (line.Text.StartsWith(LfsPointerStart, StringComparison.Ordinal))
                    return false;
            }
        }
        return true;
    }

    public static byte[] BuildHunk(FileDiff diff, int hunkIndex, ApplyMode mode)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentOutOfRangeException.ThrowIfNegative(hunkIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(hunkIndex, diff.Hunks.Count);

        var selected = new HashSet<DiffLineRef>();
        var lines = diff.Hunks[hunkIndex].Lines;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Kind is DiffLineKind.Added or DiffLineKind.Deleted)
                selected.Add(new DiffLineRef(hunkIndex, i));
        }
        return Build(diff, selected, mode);
    }

    // Returns an empty array when the selection changes nothing.
    public static byte[] Build(FileDiff diff, IReadOnlySet<DiffLineRef> selected, ApplyMode mode)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentNullException.ThrowIfNull(selected);
        if (!CanPartiallyApply(diff))
            throw new ArgumentException("This change can only be staged, unstaged or discarded as a whole file.", nameof(diff));

        var reverse = mode != ApplyMode.Stage;
        var wholeFile = true;
        var delta = 0;
        var body = new StringBuilder();
        for (var h = 0; h < diff.Hunks.Count; h++)
        {
            var hunk = diff.Hunks[h];
            var lines = reverse ? Reverse(hunk, h, selected, ref wholeFile) : Forward(hunk, h, selected, ref wholeFile);
            if (!lines.Exists(line => line.Marker != ' '))
                continue;

            var oldCount = lines.Count(line => line.Marker != '+');
            var newCount = lines.Count(line => line.Marker != '-');
            int oldStart,
                newStart;
            // A side with no lines names the line before the change, so convert to "first line" and back.
            if (reverse)
            {
                newStart = hunk.NewStart;
                var oldFirst = (hunk.NewCount == 0 ? hunk.NewStart + 1 : hunk.NewStart) - delta;
                oldStart = oldCount == 0 ? oldFirst - 1 : oldFirst;
            }
            else
            {
                oldStart = hunk.OldStart;
                var newFirst = (hunk.OldCount == 0 ? hunk.OldStart + 1 : hunk.OldStart) + delta;
                newStart = newCount == 0 ? newFirst - 1 : newFirst;
            }
            delta += newCount - oldCount;

            body.Append(CultureInfo.InvariantCulture, $"@@ -{oldStart},{oldCount} +{newStart},{newCount} @@\n");
            foreach (var line in lines)
            {
                body.Append(line.Marker).Append(line.Text).Append('\n');
                if (line.NoNewline)
                    body.Append("\\ No newline at end of file\n");
            }
        }

        if (body.Length == 0)
            return [];
        return Encoding.UTF8.GetBytes(Header(diff, reverse, wholeFile) + body);
    }

    private static List<PatchLine> Forward(DiffHunk hunk, int hunkIndex, IReadOnlySet<DiffLineRef> selected, ref bool wholeFile)
    {
        var output = new List<PatchLine>(hunk.Lines.Count);
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            var line = hunk.Lines[i];
            var noNewline = EndsWithoutNewline(hunk, i);
            var isSelected = selected.Contains(new DiffLineRef(hunkIndex, i));
            switch (line.Kind)
            {
                case DiffLineKind.Context:
                    output.Add(new PatchLine(' ', line.Text, noNewline));
                    break;
                case DiffLineKind.Added when isSelected:
                    output.Add(new PatchLine('+', line.Text, noNewline));
                    break;
                case DiffLineKind.Deleted when isSelected:
                    output.Add(new PatchLine('-', line.Text, noNewline));
                    break;
                case DiffLineKind.Added:
                    wholeFile = false;
                    break;
                case DiffLineKind.Deleted:
                    wholeFile = false;
                    output.Add(new PatchLine(' ', line.Text, noNewline));
                    break;
            }
        }

        // The old file's last line had no newline; if kept lines now follow it, the new side must give it one.
        for (var j = 0; j < output.Count; j++)
        {
            if (output[j] is { Marker: ' ', NoNewline: true } last && output.Skip(j + 1).Any(line => line.Marker == '+'))
            {
                output[j] = last with { Marker = '-' };
                output.Insert(j + 1, new PatchLine('+', last.Text, false));
                break;
            }
        }
        return output;
    }

    private static List<PatchLine> Reverse(DiffHunk hunk, int hunkIndex, IReadOnlySet<DiffLineRef> selected, ref bool wholeFile)
    {
        var output = new List<PatchLine>(hunk.Lines.Count);
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            var line = hunk.Lines[i];
            var noNewline = EndsWithoutNewline(hunk, i);
            var isSelected = selected.Contains(new DiffLineRef(hunkIndex, i));
            switch (line.Kind)
            {
                case DiffLineKind.Context:
                    output.Add(new PatchLine(' ', line.Text, noNewline));
                    break;
                case DiffLineKind.Added when isSelected:
                    output.Add(new PatchLine('+', line.Text, noNewline));
                    break;
                case DiffLineKind.Deleted when isSelected:
                    output.Add(new PatchLine('-', line.Text, noNewline));
                    break;
                case DiffLineKind.Added:
                    wholeFile = false;
                    output.Add(new PatchLine(' ', line.Text, noNewline));
                    break;
                case DiffLineKind.Deleted:
                    wholeFile = false;
                    break;
            }
        }

        // A restored line that had no newline gets one when kept lines now follow it on the old side.
        for (var j = 0; j < output.Count; j++)
        {
            if (output[j] is { Marker: '-', NoNewline: true } restored && output.Skip(j + 1).Any(line => line.Marker == ' '))
                output[j] = restored with { NoNewline = false };
        }
        return output;
    }

    private static bool EndsWithoutNewline(DiffHunk hunk, int index) =>
        index + 1 < hunk.Lines.Count && hunk.Lines[index + 1].Kind == DiffLineKind.NoNewlineMarker;

    // A partial selection of an added or deleted file is written as a modification, so it neither creates nor
    // deletes the file; the reverse of a deletion recreates the file from the selected lines.
    private static string Header(FileDiff diff, bool reverse, bool wholeFile)
    {
        var path = diff.NewPath ?? diff.OldPath!;
        var header = new StringBuilder();
        header.Append("diff --git ").Append(Quote("a/" + path)).Append(' ').Append(Quote("b/" + path)).Append('\n');
        if (diff.Kind == ChangeKind.Added && (!reverse || wholeFile))
        {
            header.Append("new file mode ").Append(diff.NewMode ?? "100644").Append('\n');
            header.Append("--- /dev/null\n");
            header.Append("+++ ").Append(PatchName("b/" + path)).Append('\n');
        }
        else if (diff.Kind == ChangeKind.Deleted && (reverse || wholeFile))
        {
            header.Append("deleted file mode ").Append(diff.OldMode ?? "100644").Append('\n');
            header.Append("--- ").Append(PatchName("a/" + path)).Append('\n');
            header.Append("+++ /dev/null\n");
        }
        else
        {
            header.Append("--- ").Append(PatchName("a/" + path)).Append('\n');
            header.Append("+++ ").Append(PatchName("b/" + path)).Append('\n');
        }
        return header.ToString();
    }

    // git appends a tab to a ---/+++ name that holds a space, so the name's end is unambiguous.
    private static string PatchName(string name)
    {
        var quoted = Quote(name);
        return quoted[0] != '"' && quoted.Contains(' ') ? quoted + "\t" : quoted;
    }

    // C-style quoting, as git writes names holding '"', '\' or control characters (core.quotepath=off keeps
    // other non-ASCII characters raw).
    private static string Quote(string name)
    {
        if (!name.Any(c => c is '"' or '\\' or < ' ' or '\x7f'))
            return name;

        var quoted = new StringBuilder("\"");
        foreach (var c in name)
        {
            quoted.Append(
                c switch
                {
                    '"' => "\\\"",
                    '\\' => "\\\\",
                    '\a' => "\\a",
                    '\b' => "\\b",
                    '\t' => "\\t",
                    '\n' => "\\n",
                    '\v' => "\\v",
                    '\f' => "\\f",
                    '\r' => "\\r",
                    < ' ' or '\x7f' => "\\" + Convert.ToString(c, 8).PadLeft(3, '0'),
                    _ => c.ToString(),
                }
            );
        }
        return quoted.Append('"').ToString();
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.PartialPatchBuilderTests`
Expected: PASS, 21 tests (6 theory rows, 15 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Staging/PartialPatchBuilder.cs tests/Darkraise.Tests/Git/PartialPatchBuilderTests.cs
git add src/Darkraise/Git/Staging/PartialPatchBuilder.cs tests/Darkraise.Tests/Git/PartialPatchBuilderTests.cs
git commit -m "feat(git): build patches from selected diff lines"
```

---

### Task 10: Staging, discarding and snapshots

**Files:**
- Create: `src/Darkraise/Git/Staging/GitStaging.cs`
- Test: `tests/Darkraise.Tests/Git/GitStagingTests.cs`

**Interfaces:**
- Consumes: `PathspecArguments` (Task 4); `GitOperationResult`, `GitErrorKind` (Task 5); `GitStatus`, `StatusEntry`, `FileState` (Task 7); `GitDiff.ReadWorkTreeAsync` (Task 8); `PartialPatchBuilder`, `ApplyMode` (Task 9); F3's `GitQuotedPath.Read`; F0's `GitRunner`, `GitInvocation`, `GitRunResult`, `GitCommandException`, `RepositoryLayout`, `GitTestEnvironment` (Contracts)
- Produces: `GitStaging` (Contracts, Task 10), used by Tasks 11 and 19

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

Risk 3 (data loss): `DiscardAsync` overwrites work-tree changes and deletes files. It deletes only what status reports as untracked or intent-to-add, only with `includeUntracked`, and never passes an intent-to-add path to `git restore`, which would empty the file. `ApplyPatchAsync` refuses a non-UTF-8 file before git runs, because a patch written as UTF-8 would silently transcode the lines git does not have to match (Task 11 tests this).

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitStagingTests.cs`:

```csharp
using Darkraise.Git.Diff;
using Darkraise.Git.Errors;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;
using Darkraise.Git.Status;

namespace Darkraise.Tests.Git;

public sealed class GitStagingTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static async Task WriteAsync(string repository, string relativePath, string content)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, content);
    }

    private async Task<Dictionary<string, StatusEntry>> StatusAsync(RepositoryLayout layout) =>
        (await GitStatus.ReadAsync(_environment.Runner, layout)).Entries.ToDictionary(entry => entry.Path);

    // base: a.txt, b.txt, gone.txt committed; then a.txt edited, gone.txt deleted, three new files.
    private async Task<(string Repository, RepositoryLayout Layout)> ChangedRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "a.txt", "a\n");
        await WriteAsync(repository, "b.txt", "b\n");
        await WriteAsync(repository, "gone.txt", "gone\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await WriteAsync(repository, "a.txt", "a changed\n");
        File.Delete(Path.Combine(repository, "gone.txt"));
        await WriteAsync(repository, "tài liệu/new file.txt", "new\n");
        await WriteAsync(repository, "a[1].txt", "glob\n");
        await WriteAsync(repository, "a1.txt", "not a glob match\n");
        return (repository, await LayoutAsync(repository));
    }

    [Fact]
    public async Task Staging_records_edits_deletions_and_new_files_and_unstaging_reverts_it()
    {
        var (_, layout) = await ChangedRepositoryAsync();
        string[] paths = ["a.txt", "gone.txt", "tài liệu/new file.txt", "a[1].txt"];

        var staged = await GitStaging.StageAsync(_environment.Runner, layout, paths);
        var afterStage = await StatusAsync(layout);
        var unstaged = await GitStaging.UnstageAsync(_environment.Runner, layout, paths);
        var afterUnstage = await StatusAsync(layout);

        Assert.True(staged.Success, staged.Run.StandardError);
        Assert.Equal(FileState.Modified, afterStage["a.txt"].Index);
        Assert.Equal(FileState.Deleted, afterStage["gone.txt"].Index);
        Assert.Equal(FileState.Added, afterStage["tài liệu/new file.txt"].Index);
        Assert.Equal(FileState.Added, afterStage["a[1].txt"].Index);
        Assert.True(afterStage["a1.txt"].IsUntracked);
        Assert.True(unstaged.Success, unstaged.Run.StandardError);
        Assert.Equal(FileState.Modified, afterUnstage["a.txt"].WorkTree);
        Assert.Equal(FileState.Deleted, afterUnstage["gone.txt"].WorkTree);
        Assert.True(afterUnstage["tài liệu/new file.txt"].IsUntracked);
        Assert.True(afterUnstage["a[1].txt"].IsUntracked);
    }

    [Fact]
    public async Task Unstaging_works_on_an_unborn_branch()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "first.txt", "first\n");
        var layout = await LayoutAsync(repository);
        await GitStaging.StageAsync(_environment.Runner, layout, ["first.txt"]);

        var result = await GitStaging.UnstageAsync(_environment.Runner, layout, ["first.txt"]);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.True((await StatusAsync(layout))["first.txt"].IsUntracked);
    }

    [Fact]
    public async Task More_paths_than_fit_inline_are_staged_through_stdin()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        var names = Enumerable.Range(0, 150).Select(i => $"files/f{i}.txt").ToArray();
        foreach (var name in names)
            await WriteAsync(repository, name, name);
        var layout = await LayoutAsync(repository);

        var result = await GitStaging.StageAsync(_environment.Runner, layout, names);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Contains("--pathspec-from-file=-", result.Run.Arguments);
        Assert.All((await StatusAsync(layout)).Values, entry => Assert.Equal(FileState.Added, entry.Index));
    }

    [Fact]
    public async Task Discarding_restores_the_index_version_and_keeps_new_files_unless_asked()
    {
        var (repository, layout) = await ChangedRepositoryAsync();
        await WriteAsync(repository, "b.txt", "b staged\n");
        await GitStaging.StageAsync(_environment.Runner, layout, ["b.txt"]);
        await WriteAsync(repository, "b.txt", "b staged and edited\n");

        var result = await GitStaging.DiscardAsync(
            _environment.Runner,
            layout,
            ["a.txt", "b.txt", "gone.txt", "tài liệu/new file.txt", "not-there.txt"],
            includeUntracked: false
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(repository, "a.txt")));
        Assert.Equal("b staged\n", await File.ReadAllTextAsync(Path.Combine(repository, "b.txt")));
        Assert.Equal("gone\n", await File.ReadAllTextAsync(Path.Combine(repository, "gone.txt")));
        Assert.True(File.Exists(Path.Combine(repository, "tài liệu", "new file.txt")));
        var status = await StatusAsync(layout);
        Assert.Equal((FileState.Modified, FileState.None), (status["b.txt"].Index, status["b.txt"].WorkTree));
        Assert.False(status.ContainsKey("a.txt"));
    }

    [Fact]
    public async Task Discarding_with_untracked_files_deletes_them_and_intent_to_add_files()
    {
        var (repository, layout) = await ChangedRepositoryAsync();
        await WriteAsync(repository, "ita.txt", "keep me unless asked\n");
        await _environment.GitAsync(repository, "add", "-N", "ita.txt");

        var kept = await GitStaging.DiscardAsync(_environment.Runner, layout, ["ita.txt"], includeUntracked: false);
        var keptContent = await File.ReadAllTextAsync(Path.Combine(repository, "ita.txt"));
        var deleted = await GitStaging.DiscardAsync(
            _environment.Runner,
            layout,
            ["ita.txt", "tài liệu/new file.txt", "a[1].txt"],
            includeUntracked: true
        );

        Assert.True(kept.Success, kept.Run.StandardError);
        Assert.Empty(kept.Run.Arguments);
        Assert.Equal("keep me unless asked\n", keptContent);
        Assert.True(deleted.Success, deleted.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(repository, "ita.txt")));
        Assert.False(File.Exists(Path.Combine(repository, "tài liệu", "new file.txt")));
        Assert.False(File.Exists(Path.Combine(repository, "a[1].txt")));
        Assert.True(File.Exists(Path.Combine(repository, "a1.txt")));
        var status = await StatusAsync(layout);
        Assert.False(status.ContainsKey("ita.txt"));
        Assert.True(status["a1.txt"].IsUntracked);
    }

    [Fact]
    public async Task Discarding_more_untracked_files_than_fit_inline_deletes_them_all()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        var names = Enumerable.Range(0, 230).Select(i => $"junk/j{i}.txt").ToArray();
        foreach (var name in names)
            await WriteAsync(repository, name, "x");
        var layout = await LayoutAsync(repository);

        var result = await GitStaging.DiscardAsync(_environment.Runner, layout, names, includeUntracked: true);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(repository, "junk")));
    }

    [Fact]
    public async Task A_file_held_open_cannot_be_discarded()
    {
        var (repository, layout) = await ChangedRepositoryAsync();

        GitOperationResult result;
        using (new FileStream(Path.Combine(repository, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            result = await GitStaging.DiscardAsync(_environment.Runner, layout, ["a.txt"], includeUntracked: false);

        Assert.Equal(GitErrorKind.FileLocked, result.Error);
    }

    [Fact]
    public async Task A_hunk_is_staged_unstaged_and_discarded_through_apply()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n2\n3\n", "base");
        await WriteAsync(repository, "f.txt", "1\ntwo\n3\n");
        var layout = await LayoutAsync(repository);

        var unstagedDiff = await GitDiff.ReadWorkTreeAsync(_environment.Runner, layout, "f.txt", false, new DiffOptions());
        var stage = await GitStaging.ApplyPatchAsync(
            _environment.Runner,
            layout,
            PartialPatchBuilder.BuildHunk(unstagedDiff!, 0, ApplyMode.Stage),
            ApplyMode.Stage
        );
        var stagedText = await _environment.GitAsync(repository, "show", ":f.txt");
        var stagedDiff = await GitDiff.ReadWorkTreeAsync(_environment.Runner, layout, "f.txt", true, new DiffOptions());
        var unstage = await GitStaging.ApplyPatchAsync(
            _environment.Runner,
            layout,
            PartialPatchBuilder.BuildHunk(stagedDiff!, 0, ApplyMode.Unstage),
            ApplyMode.Unstage
        );
        var unstagedText = await _environment.GitAsync(repository, "show", ":f.txt");
        var discard = await GitStaging.ApplyPatchAsync(
            _environment.Runner,
            layout,
            PartialPatchBuilder.BuildHunk(unstagedDiff!, 0, ApplyMode.DiscardWorkTree),
            ApplyMode.DiscardWorkTree
        );

        Assert.True(stage.Success, stage.Run.StandardError);
        Assert.Equal("1\ntwo\n3", stagedText);
        Assert.True(unstage.Success, unstage.Run.StandardError);
        Assert.Equal("1\n2\n3", unstagedText);
        Assert.True(discard.Success, discard.Run.StandardError);
        Assert.Equal("1\n2\n3\n", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));
        Assert.Equal(new[] { "apply", "--whitespace=nowarn", "--reverse", "-" }, discard.Run.Arguments.TakeLast(4));
    }

    [Fact]
    public async Task A_stale_patch_is_refused_and_a_locked_index_is_reported()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n2\n3\n", "base");
        await WriteAsync(repository, "f.txt", "1\ntwo\n3\n");
        var layout = await LayoutAsync(repository);
        var diff = await GitDiff.ReadWorkTreeAsync(_environment.Runner, layout, "f.txt", false, new DiffOptions());
        var patch = PartialPatchBuilder.BuildHunk(diff!, 0, ApplyMode.Stage);

        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "index.lock"), "");
        var locked = await GitStaging.ApplyPatchAsync(_environment.Runner, layout, patch, ApplyMode.Stage);
        File.Delete(Path.Combine(repository, ".git", "index.lock"));
        await _environment.CommitFileAsync(repository, "f.txt", "1\nchanged elsewhere\n3\n", "moved on");
        var stale = await GitStaging.ApplyPatchAsync(_environment.Runner, layout, patch, ApplyMode.Stage);

        Assert.Equal(GitErrorKind.IndexLocked, locked.Error);
        Assert.Equal(GitErrorKind.Unknown, stale.Error);
        Assert.Contains("patch does not apply", stale.Run.StandardError);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitStaging.ApplyPatchAsync(_environment.Runner, layout, [], ApplyMode.Stage)
        );
    }

    [Fact]
    public async Task A_snapshot_records_changes_without_touching_the_work_tree_or_the_stash_list()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        var unborn = await GitStaging.CreateSnapshotAsync(_environment.Runner, layout);
        await _environment.CommitFileAsync(repository, "f.txt", "1\n", "base");
        var clean = await GitStaging.CreateSnapshotAsync(_environment.Runner, layout);
        await WriteAsync(repository, "f.txt", "1 changed\n");

        var snapshot = await GitStaging.CreateSnapshotAsync(_environment.Runner, layout);

        Assert.Null(unborn);
        Assert.Null(clean);
        Assert.Matches("^[0-9a-f]{40}$", snapshot);
        Assert.Equal("1 changed", await _environment.GitAsync(repository, "show", $"{snapshot}:f.txt"));
        Assert.Equal("1 changed\n", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));
        Assert.Equal("", await _environment.GitAsync(repository, "stash", "list"));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitStagingTests`
Expected: build fails with CS0103 (`GitStaging` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Staging/GitStaging.cs`:

```csharp
using System.Text;
using System.Text.Unicode;
using Darkraise.Git.Diff;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Status;

namespace Darkraise.Git.Staging;

public static class GitStaging
{
    // git add records modifications, deletions and new files of the given paths alike.
    public static Task<GitOperationResult> StageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default
    ) => RunWithPathsAsync(runner, layout, ["add"], paths, cancellationToken);

    // reset rather than restore --staged: restore needs a HEAD commit, reset also works on an unborn branch.
    public static Task<GitOperationResult> UnstageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default
    ) => RunWithPathsAsync(runner, layout, ["reset", "-q"], paths, cancellationToken);

    // Discards work-tree changes, keeping staged ones. Untracked and intent-to-add files are deleted only with
    // includeUntracked: git restore would empty an intent-to-add file rather than remove it. Conflicted paths and
    // paths without changes are left alone. When nothing needed discarding, Run is a synthetic success with no
    // arguments.
    public static async Task<GitOperationResult> DiscardAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> paths,
        bool includeUntracked,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(paths);

        var status = await GitStatus.ReadAsync(runner, layout, new StatusOptions(), cancellationToken).ConfigureAwait(false);
        var entries = new Dictionary<string, StatusEntry>(StringComparer.Ordinal);
        foreach (var entry in status.Entries)
            entries[entry.Path] = entry;

        var tracked = new List<string>();
        var intentToAdd = new List<string>();
        var newFiles = new List<string>();
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            if (!entries.TryGetValue(path, out var entry) || entry.IsConflicted)
                continue;
            if (entry.IsUntracked)
            {
                newFiles.Add(path);
            }
            else if (entry is { Index: FileState.None, WorkTree: FileState.Added })
            {
                intentToAdd.Add(path);
                newFiles.Add(path);
            }
            else if (entry.WorkTree != FileState.None)
            {
                tracked.Add(path);
            }
        }

        GitOperationResult? last = null;
        if (tracked.Count > 0)
        {
            last = await RunWithPathsAsync(runner, layout, ["restore", "--worktree"], tracked, cancellationToken)
                .ConfigureAwait(false);
            if (!last.Success)
                return last;
        }

        if (includeUntracked && newFiles.Count > 0)
        {
            if (intentToAdd.Count > 0)
            {
                last = await RunWithPathsAsync(runner, layout, ["rm", "--cached", "-q"], intentToAdd, cancellationToken)
                    .ConfigureAwait(false);
                if (!last.Success)
                    return last;
            }

            // git clean has no --pathspec-from-file, so a long list goes in several inline runs.
            foreach (var pathspec in InlinePathspecs(newFiles))
            {
                last = await RunAsync(runner, layout, ["clean", "-f", "-q", .. pathspec], null, cancellationToken)
                    .ConfigureAwait(false);
                if (!last.Success)
                    return last;
            }
        }

        return last ?? new GitOperationResult(new GitRunResult([], 0, [], "", TimeSpan.Zero), GitErrorKind.None);
    }

    // The patch comes from PartialPatchBuilder for the same mode and is fed on stdin from the work-tree root.
    public static async Task<GitOperationResult> ApplyPatchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        byte[] patch,
        ApplyMode mode,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(patch);
        if (patch.Length == 0)
            throw new ArgumentException("The patch is empty.", nameof(patch));

        // PartialPatchBuilder writes text as UTF-8. Lines of a file that is not UTF-8 were decoded with a fallback
        // code page, and git would store the lines a patch writes transcoded (it only checks the lines it matches),
        // so such a file is refused before git runs.
        if (
            patch.AsSpan().ContainsAnyInRange((byte)0x80, (byte)0xFF)
            && await FindNonUtf8FileAsync(runner, layout, patch, mode, cancellationToken).ConfigureAwait(false) is { } path
        )
        {
            var message =
                $"'{path}' is not UTF-8 text, so its lines cannot be applied one by one; stage, unstage or discard the whole file.";
            return new GitOperationResult(new GitRunResult([], 1, [], message, TimeSpan.Zero), GitErrorKind.Unknown);
        }

        var arguments = new List<string> { "apply", "--whitespace=nowarn" };
        if (mode != ApplyMode.DiscardWorkTree)
            arguments.Add("--cached");
        if (mode != ApplyMode.Stage)
            arguments.Add("--reverse");
        // Spec 6.1: patches carry LF lines, so a discard on a core.autocrlf work tree also ignores whitespace.
        if (mode == ApplyMode.DiscardWorkTree && await IsAutoCrlfAsync(runner, layout, cancellationToken).ConfigureAwait(false))
            arguments.Add("--ignore-whitespace");
        arguments.Add("-");

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, StandardInput = patch },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    // A stash commit holding the index and the tracked work-tree changes, for the host's discard backups. It is not
    // added to the stash list. Untracked files are not in it. Null when nothing is changed or HEAD is unborn.
    public static async Task<string?> CreateSnapshotAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var head = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "-q", "--verify", "HEAD^{commit}"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (head.ExitCode == 1)
            return null;
        if (!head.Success)
            throw new GitCommandException(head);

        var stash = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, ["stash", "create"]) { IsRead = false }, cancellationToken)
            .ConfigureAwait(false);
        if (!stash.Success)
            throw new GitCommandException(stash);
        var sha = stash.OutputText.Trim();
        return sha.Length == 0 ? null : sha;
    }

    private static async Task<GitOperationResult> RunWithPathsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string[] command,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var (pathspec, input) = PathspecArguments.Build(paths);
        return await RunAsync(runner, layout, [.. command, .. pathspec], input, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte>? input,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, StandardInput = input },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    // Both sides of the diff a patch was built from must be UTF-8: Stage and DiscardWorkTree diff the index against
    // the work tree, Unstage diffs HEAD against the index. A side that does not hold the file has no lines.
    private static async Task<string?> FindNonUtf8FileAsync(
        GitRunner runner,
        RepositoryLayout layout,
        byte[] patch,
        ApplyMode mode,
        CancellationToken cancellationToken
    )
    {
        var path = PatchPath(patch);
        if (path is null)
            return null;

        string[] blobs = mode == ApplyMode.Unstage ? ["HEAD:" + path, ":" + path] : [":" + path];
        foreach (var blob in blobs)
        {
            var result = await runner
                .RunAsync(new GitInvocation(layout.CommandDirectory, ["cat-file", "blob", blob]), cancellationToken)
                .ConfigureAwait(false);
            if (result.Success && !Utf8.IsValid(result.StandardOutput))
                return path;
        }

        if (mode != ApplyMode.Unstage && layout.WorkTree is { } workTree)
        {
            var file = Path.Combine(workTree, path);
            if (File.Exists(file) && !Utf8.IsValid(await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false)))
                return path;
        }
        return null;
    }

    // The file a PartialPatchBuilder patch changes: its "+++" name, or its "---" name for a deletion.
    private static string? PatchPath(byte[] patch)
    {
        string? minus = null;
        string? plus = null;
        foreach (var line in Encoding.UTF8.GetString(patch).Split('\n'))
        {
            if (line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                plus = line[4..];
                break;
            }
            if (minus is null && line.StartsWith("--- ", StringComparison.Ordinal))
                minus = line[4..];
        }

        var name = plus is not null and not "/dev/null" ? plus : minus;
        if (name is null or "/dev/null")
            return null;
        name = GitQuotedPath.Read(Encoding.UTF8.GetBytes(name.TrimEnd('\t')));
        return name.Length > 2 && name[1] == '/' ? name[2..] : name;
    }

    // "--" and ":(literal)<path>" arguments, at most PathspecArguments' inline limits per run.
    private static IEnumerable<List<string>> InlinePathspecs(List<string> paths)
    {
        var pathspec = new List<string> { "--" };
        var characters = 0;
        foreach (var path in paths)
        {
            var argument = ":(literal)" + path;
            if (
                pathspec.Count > 1
                && (
                    pathspec.Count > PathspecArguments.InlineLimit
                    || characters + argument.Length + 1 > PathspecArguments.InlineCharacterLimit
                )
            )
            {
                yield return pathspec;
                pathspec = ["--"];
                characters = 0;
            }
            pathspec.Add(argument);
            characters += argument.Length + 1;
        }
        if (pathspec.Count > 1)
            yield return pathspec;
    }

    private static async Task<bool> IsAutoCrlfAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, ["config", "--get", "core.autocrlf"]), cancellationToken)
            .ConfigureAwait(false);
        if (result.ExitCode == 1)
            return false;
        if (!result.Success)
            throw new GitCommandException(result);
        return result.OutputText.Trim().ToLowerInvariant() is "true" or "yes" or "on" or "1";
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitStagingTests`
Expected: PASS, 10 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Staging/GitStaging.cs tests/Darkraise.Tests/Git/GitStagingTests.cs
git add src/Darkraise/Git/Staging/GitStaging.cs tests/Darkraise.Tests/Git/GitStagingTests.cs
git commit -m "feat(git): stage, unstage and discard changes"
```

---

### Task 11: Line staging round trips

**Files:**
- Test: `tests/Darkraise.Tests/Git/LineStagingRoundTripTests.cs`

**Interfaces:**
- Consumes: `GitIsolation.ExtraConfig` (Task 3); `GitDiff.ReadWorkTreeAsync`, `GitDiff.ReadUntrackedAsync` (Task 8); `PartialPatchBuilder`, `DiffLineRef`, `ApplyMode` (Task 9); `GitStaging.ApplyPatchAsync` (Task 10) (Contracts)
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Executor:** codex gpt-6-sol / low
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 0 = 2

Each test reads a real diff, applies a selection, and compares the index (`cat-file blob :<path>`) and the work tree byte for byte: single lines of pure additions, pure deletions and mixed hunks, staged, unstaged and discarded; a second hunk after a first that changed length; last lines without a newline in both directions; a CRLF work tree under `core.autocrlf=true` and CRLF content stored in the index; a Vietnamese path with spaces; untracked files staged directly and after `add -N`; new and deleted files. The suite passes against Tasks 8-10 as written; a failure means one of them regressed: stop and report it.

- [ ] **Step 1: Write the tests**

Create `tests/Darkraise.Tests/Git/LineStagingRoundTripTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;

namespace Darkraise.Tests.Git;

// Each test reads a real diff, applies a selection of its lines, and compares the index and work tree byte for byte.
public sealed class LineStagingRoundTripTests : IDisposable
{
    private const string Base = "1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n";

    private readonly GitTestEnvironment _environment = new();
    private GitRunner _runner;

    public LineStagingRoundTripTests() => _runner = _environment.Runner;

    private void UseAutoCrlf() =>
        _runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );

    private async Task<string> GitAsync(string repository, params string[] arguments)
    {
        var result = await _runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
        Assert.True(result.Success, result.StandardError);
        return result.OutputText;
    }

    private async Task<(string Repository, RepositoryLayout Layout)> RepositoryAsync(string path, string content)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, path, content);
        await GitAsync(repository, "add", "--", path);
        await GitAsync(repository, "commit", "-q", "-m", "base");
        var open = await RepositoryLocator.OpenAsync(_runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout);
    }

    private static async Task WriteAsync(string repository, string path, string content)
    {
        var file = Path.Combine(repository, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, Encoding.UTF8.GetBytes(content));
    }

    private static Task<string> WorkTreeAsync(string repository, string path) =>
        File.ReadAllTextAsync(Path.Combine(repository, path), new UTF8Encoding(false));

    private Task<string> IndexAsync(string repository, string path) => GitAsync(repository, "cat-file", "blob", ":" + path);

    private async Task<FileDiff> DiffAsync(RepositoryLayout layout, string path, bool staged)
    {
        var diff = await GitDiff.ReadWorkTreeAsync(_runner, layout, path, staged, new DiffOptions());
        Assert.NotNull(diff);
        return diff;
    }

    // Selects the changed lines whose marker and text match, e.g. "+three" or "-4".
    private static HashSet<DiffLineRef> Select(FileDiff diff, params string[] lines)
    {
        var selected = new HashSet<DiffLineRef>();
        foreach (var wanted in lines)
        {
            var kind = wanted[0] == '+' ? DiffLineKind.Added : DiffLineKind.Deleted;
            var found = false;
            for (var h = 0; h < diff.Hunks.Count; h++)
            {
                for (var l = 0; l < diff.Hunks[h].Lines.Count; l++)
                {
                    var line = diff.Hunks[h].Lines[l];
                    if (line.Kind == kind && line.Text == wanted[1..])
                    {
                        selected.Add(new DiffLineRef(h, l));
                        found = true;
                    }
                }
            }
            Assert.True(found, $"no line {wanted} in the diff");
        }
        return selected;
    }

    private async Task<Darkraise.Git.Errors.GitOperationResult> ApplyAsync(
        RepositoryLayout layout,
        FileDiff diff,
        ApplyMode mode,
        params string[] lines
    )
    {
        var result = await GitStaging.ApplyPatchAsync(
            _runner,
            layout,
            PartialPatchBuilder.Build(diff, Select(diff, lines), mode),
            mode
        );
        Assert.True(result.Success, result.Run.StandardError);
        return result;
    }

    [Fact]
    public async Task Staging_one_line_of_a_pure_addition()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        var changed = Base.Replace("2\n", "2\n2.5\n").Replace("8\n", "8\n8.5\n");
        await WriteAsync(repository, "f.txt", changed);

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "+8.5");

        Assert.Equal(Base.Replace("8\n", "8\n8.5\n"), await IndexAsync(repository, "f.txt"));
        Assert.Equal(changed, await WorkTreeAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Staging_one_line_of_a_pure_deletion()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        await WriteAsync(repository, "f.txt", Base.Replace("4\n5\n", ""));

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "-5");

        Assert.Equal(Base.Replace("5\n", ""), await IndexAsync(repository, "f.txt"));
    }

    // An unselected deletion stays where it was, so an addition staged without its partner lands after it.
    [Fact]
    public async Task Staging_lines_of_a_mixed_hunk_in_two_steps()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        var changed = Base.Replace("3\n4\n", "three\nfour\n");
        await WriteAsync(repository, "f.txt", changed);

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "-3", "+three");
        var afterFirst = await IndexAsync(repository, "f.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "+four");
        var afterSecond = await IndexAsync(repository, "f.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "-4");

        Assert.Equal(Base.Replace("3\n4\n", "4\nthree\n"), afterFirst);
        Assert.Equal(Base.Replace("3\n4\n", "4\nthree\nfour\n"), afterSecond);
        Assert.Equal(changed, await IndexAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Unstaging_an_added_line_and_a_deleted_line()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        await WriteAsync(repository, "f.txt", Base.Replace("3\n4\n", "three\nfour\n"));
        await GitAsync(repository, "add", "f.txt");

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: true), ApplyMode.Unstage, "+three");
        var afterAddedLine = await IndexAsync(repository, "f.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: true), ApplyMode.Unstage, "-4");

        Assert.Equal(Base.Replace("3\n4\n", "four\n"), afterAddedLine);
        Assert.Equal(Base.Replace("3\n4\n", "4\nfour\n"), await IndexAsync(repository, "f.txt"));
        Assert.Equal(Base.Replace("3\n4\n", "three\nfour\n"), await WorkTreeAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Discarding_an_added_line_and_restoring_a_deleted_line()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", Base);
        await WriteAsync(repository, "f.txt", Base.Replace("3\n4\n", "three\nfour\n"));

        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.DiscardWorkTree, "+three");
        var afterAddedLine = await WorkTreeAsync(repository, "f.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.DiscardWorkTree, "-3");

        Assert.Equal(Base.Replace("3\n4\n", "four\n"), afterAddedLine);
        Assert.Equal(Base.Replace("3\n4\n", "3\nfour\n"), await WorkTreeAsync(repository, "f.txt"));
        Assert.Equal(Base, await IndexAsync(repository, "f.txt"));
    }

    [Fact]
    public async Task Discarding_a_line_in_a_second_hunk_after_a_first_that_changed_length()
    {
        var (repository, layout) = await RepositoryAsync("f.txt", string.Concat(Enumerable.Range(1, 30).Select(i => $"{i}\n")));
        var changed = string.Concat(
            Enumerable
                .Range(1, 30)
                .Select(i =>
                    i switch
                    {
                        3 => "3\nextra a\nextra b\n",
                        25 => "twenty-five\n",
                        _ => $"{i}\n",
                    }
                )
        );
        await WriteAsync(repository, "f.txt", changed);
        var diff = await DiffAsync(layout, "f.txt", staged: false);
        Assert.Equal(2, diff.Hunks.Count);

        await ApplyAsync(layout, diff, ApplyMode.DiscardWorkTree, "-25", "+twenty-five");
        await ApplyAsync(layout, await DiffAsync(layout, "f.txt", staged: false), ApplyMode.Stage, "+extra b");

        Assert.Equal(changed.Replace("twenty-five\n", "25\n"), await WorkTreeAsync(repository, "f.txt"));
        Assert.Equal(
            string.Concat(Enumerable.Range(1, 30).Select(i => i == 3 ? "3\nextra b\n" : $"{i}\n")),
            await IndexAsync(repository, "f.txt")
        );
    }

    [Fact]
    public async Task A_line_added_after_a_last_line_without_newline()
    {
        var (repository, layout) = await RepositoryAsync("n.txt", "a\nb");
        await WriteAsync(repository, "n.txt", "a\nb\nc\n");

        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.Stage, "+c");
        var staged = await IndexAsync(repository, "n.txt");
        await GitAsync(repository, "reset", "-q", "--", "n.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.DiscardWorkTree, "+c");

        Assert.Equal("a\nb\nc\n", staged);
        Assert.Equal("a\nb\n", await WorkTreeAsync(repository, "n.txt"));
    }

    [Fact]
    public async Task Only_the_missing_newline_is_staged()
    {
        var (repository, layout) = await RepositoryAsync("n.txt", "a\nb");
        await WriteAsync(repository, "n.txt", "a\nb\nc\n");

        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.Stage, "-b", "+b");

        Assert.Equal("a\nb\n", await IndexAsync(repository, "n.txt"));
    }

    [Fact]
    public async Task A_new_last_line_without_newline_is_staged_and_unstaged()
    {
        var (repository, layout) = await RepositoryAsync("n.txt", "a\nb\n");
        await WriteAsync(repository, "n.txt", "a\nb\nc");

        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.Stage, "+c");
        var staged = await IndexAsync(repository, "n.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: true), ApplyMode.Unstage, "+c");

        Assert.Equal("a\nb\nc", staged);
        Assert.Equal("a\nb\n", await IndexAsync(repository, "n.txt"));
    }

    [Fact]
    public async Task Restoring_a_deleted_last_line_without_newline_before_a_kept_addition()
    {
        var (repository, layout) = await RepositoryAsync("n.txt", "a\nx");
        await WriteAsync(repository, "n.txt", "a\ny\n");

        await ApplyAsync(layout, await DiffAsync(layout, "n.txt", staged: false), ApplyMode.DiscardWorkTree, "-x");

        Assert.Equal("a\nx\ny\n", await WorkTreeAsync(repository, "n.txt"));
    }

    [Fact]
    public async Task Crlf_work_trees_under_autocrlf_keep_their_line_endings()
    {
        UseAutoCrlf();
        var (repository, layout) = await RepositoryAsync("w.txt", "l1\r\nl2\r\nl3\r\nl4\r\n");
        await WriteAsync(repository, "w.txt", "l1\r\nL2\r\nl3\r\nnew\r\nl4\r\n");

        await ApplyAsync(layout, await DiffAsync(layout, "w.txt", staged: false), ApplyMode.Stage, "+new");
        var staged = await IndexAsync(repository, "w.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "w.txt", staged: true), ApplyMode.Unstage, "+new");
        var unstaged = await IndexAsync(repository, "w.txt");
        var discard = await ApplyAsync(
            layout,
            await DiffAsync(layout, "w.txt", staged: false),
            ApplyMode.DiscardWorkTree,
            "+new"
        );

        Assert.Equal("l1\nl2\nl3\nnew\nl4\n", staged);
        Assert.Equal("l1\nl2\nl3\nl4\n", unstaged);
        Assert.Equal("l1\r\nL2\r\nl3\r\nl4\r\n", await WorkTreeAsync(repository, "w.txt"));
        Assert.Contains("--ignore-whitespace", discard.Run.Arguments);
    }

    [Fact]
    public async Task Crlf_content_stored_in_the_index_is_patched_as_is()
    {
        var (repository, layout) = await RepositoryAsync("c.txt", "x\r\ny\r\nz\r\n");
        await WriteAsync(repository, "c.txt", "x\r\nY\r\nz\r\nw\r\n");

        await ApplyAsync(layout, await DiffAsync(layout, "c.txt", staged: false), ApplyMode.Stage, "+w\r");
        var staged = await IndexAsync(repository, "c.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "c.txt", staged: false), ApplyMode.DiscardWorkTree, "-y\r", "+Y\r");

        Assert.Equal("x\r\ny\r\nz\r\nw\r\n", staged);
        Assert.Equal("x\r\ny\r\nz\r\nw\r\n", await WorkTreeAsync(repository, "c.txt"));
    }

    [Fact]
    public async Task Unicode_and_spaced_paths_round_trip()
    {
        var (repository, layout) = await RepositoryAsync("tài liệu/ghi chú mới.md", "một\nhai\nba\n");
        await WriteAsync(repository, "tài liệu/ghi chú mới.md", "một\nHAI\nba\nbốn\n");

        await ApplyAsync(layout, await DiffAsync(layout, "tài liệu/ghi chú mới.md", staged: false), ApplyMode.Stage, "+bốn");

        Assert.Equal("một\nhai\nba\nbốn\n", await IndexAsync(repository, "tài liệu/ghi chú mới.md"));
    }

    [Fact]
    public async Task Lines_of_an_untracked_file_are_staged_directly_or_after_intent_to_add()
    {
        var (repository, layout) = await RepositoryAsync("base.txt", "base\n");
        await WriteAsync(repository, "direct.txt", "one\ntwo\nthree\n");
        await WriteAsync(repository, "marked.txt", "one\ntwo\nthree\n");
        await GitAsync(repository, "add", "-N", "marked.txt");

        var untracked = await GitDiff.ReadUntrackedAsync(_runner, layout, "direct.txt", new DiffOptions());
        await ApplyAsync(layout, untracked!, ApplyMode.Stage, "+one", "+three");
        await ApplyAsync(layout, await DiffAsync(layout, "marked.txt", staged: false), ApplyMode.Stage, "+two");

        Assert.Equal("one\nthree\n", await IndexAsync(repository, "direct.txt"));
        Assert.Equal("two\n", await IndexAsync(repository, "marked.txt"));
        Assert.Equal("one\ntwo\nthree\n", await WorkTreeAsync(repository, "marked.txt"));
    }

    [Fact]
    public async Task Part_of_a_new_file_is_unstaged_and_part_of_an_untracked_file_is_discarded()
    {
        var (repository, layout) = await RepositoryAsync("base.txt", "base\n");
        await WriteAsync(repository, "staged.txt", "one\ntwo\nthree\n");
        await GitAsync(repository, "add", "staged.txt");
        await WriteAsync(repository, "loose.txt", "one\ntwo\nthree\n");

        await ApplyAsync(layout, await DiffAsync(layout, "staged.txt", staged: true), ApplyMode.Unstage, "+two");
        var untracked = await GitDiff.ReadUntrackedAsync(_runner, layout, "loose.txt", new DiffOptions());
        await ApplyAsync(layout, untracked!, ApplyMode.DiscardWorkTree, "+two");

        Assert.Equal("one\nthree\n", await IndexAsync(repository, "staged.txt"));
        Assert.Equal("one\nthree\n", await WorkTreeAsync(repository, "loose.txt"));
    }

    [Fact]
    public async Task All_lines_of_a_staged_new_file_unstage_it_completely()
    {
        var (repository, layout) = await RepositoryAsync("base.txt", "base\n");
        await WriteAsync(repository, "staged.txt", "one\ntwo\n");
        await GitAsync(repository, "add", "staged.txt");

        await ApplyAsync(layout, await DiffAsync(layout, "staged.txt", staged: true), ApplyMode.Unstage, "+one", "+two");

        Assert.Equal("", await GitAsync(repository, "ls-files", "--", "staged.txt"));
        Assert.Equal("one\ntwo\n", await WorkTreeAsync(repository, "staged.txt"));
    }

    [Fact]
    public async Task Lines_of_a_deleted_file_are_staged_unstaged_and_restored()
    {
        var (repository, layout) = await RepositoryAsync("d.txt", "1\n2\n3\n");
        File.Delete(Path.Combine(repository, "d.txt"));

        await ApplyAsync(layout, await DiffAsync(layout, "d.txt", staged: false), ApplyMode.Stage, "-2");
        var partlyStaged = await IndexAsync(repository, "d.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "d.txt", staged: false), ApplyMode.DiscardWorkTree, "-3");
        var restored = await WorkTreeAsync(repository, "d.txt");
        await GitAsync(repository, "rm", "-q", "-f", "--cached", "d.txt");
        await ApplyAsync(layout, await DiffAsync(layout, "d.txt", staged: true), ApplyMode.Unstage, "-1", "-3");

        Assert.Equal("1\n3\n", partlyStaged);
        Assert.Equal("3\n", restored);
        Assert.Equal("1\n3\n", await IndexAsync(repository, "d.txt"));
    }

    // F3 decodes a file that is not UTF-8 with a fallback code page and the patch re-encodes it as UTF-8, so git would
    // store transcoded text wherever the patch adds lines without context to match.
    [Fact]
    public async Task Lines_of_a_file_that_is_not_utf8_are_refused()
    {
        var (repository, layout) = await RepositoryAsync("ascii.txt", "a\nb\nc\n");
        await File.WriteAllBytesAsync(Path.Combine(repository, "latin.txt"), Encoding.Latin1.GetBytes("café\nplain\n"));
        await File.WriteAllBytesAsync(Path.Combine(repository, "ascii.txt"), Encoding.Latin1.GetBytes("a\nb\nnaïve\nc\n"));

        var untracked = await GitDiff.ReadUntrackedAsync(_runner, layout, "latin.txt", new DiffOptions());
        var newFile = await GitStaging.ApplyPatchAsync(
            _runner,
            layout,
            PartialPatchBuilder.BuildHunk(untracked!, 0, ApplyMode.Stage),
            ApplyMode.Stage
        );
        var modified = await GitStaging.ApplyPatchAsync(
            _runner,
            layout,
            PartialPatchBuilder.BuildHunk(await DiffAsync(layout, "ascii.txt", staged: false), 0, ApplyMode.Stage),
            ApplyMode.Stage
        );

        Assert.False(newFile.Success);
        Assert.Contains("'latin.txt' is not UTF-8", newFile.Run.StandardError);
        Assert.False(modified.Success);
        Assert.Contains("'ascii.txt' is not UTF-8", modified.Run.StandardError);
        Assert.Equal("", await GitAsync(repository, "ls-files", "--", "latin.txt"));
        Assert.Equal("a\nb\nc\n", await IndexAsync(repository, "ascii.txt"));
    }

    // diff --no-index reads the file through git's conversion, so the patch holds LF lines, as git add would store.
    [Fact]
    public async Task Crlf_lines_of_an_untracked_file_are_staged_normalised_under_autocrlf()
    {
        UseAutoCrlf();
        var (repository, layout) = await RepositoryAsync("base.txt", "base\n");
        await WriteAsync(repository, "new.txt", "one\r\ntwo\r\nthree\r\n");

        var untracked = await GitDiff.ReadUntrackedAsync(_runner, layout, "new.txt", new DiffOptions());
        await ApplyAsync(layout, untracked!, ApplyMode.Stage, "+one", "+three");

        Assert.Equal("one\nthree\n", await IndexAsync(repository, "new.txt"));
        Assert.Equal("one\r\ntwo\r\nthree\r\n", await WorkTreeAsync(repository, "new.txt"));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run them**

Run: `tools/test.sh Darkraise.Tests.Git.LineStagingRoundTripTests`
Expected: PASS, 19 tests.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/LineStagingRoundTripTests.cs
git add tests/Darkraise.Tests/Git/LineStagingRoundTripTests.cs
git commit -m "test(git): round-trip line staging through git"
```

---

### Task 12: Commits

**Files:**
- Create: `src/Darkraise/Git/Commits/GitCommits.cs`
- Test: `tests/Darkraise.Tests/Git/GitCommitsTests.cs`

**Interfaces:**
- Consumes: `GitIsolation.ExtraConfig` (Task 3); `GitOperationResult`, `GitErrorKind` (Task 5); F0's `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment` (Contracts)
- Produces: `CommitRequest`, `GitCommits` (Contracts, Task 12)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitCommitsTests.cs`:

```csharp
using Darkraise.Git.Commits;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitCommitsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path, GitRunner? runner = null)
    {
        var result = await RepositoryLocator.OpenAsync(runner ?? _environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<(string Repository, RepositoryLayout Layout)> StagedChangeAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "a changed\n");
        await _environment.GitAsync(repository, "add", "a.txt");
        return (repository, await LayoutAsync(repository));
    }

    private Task<string> MessageAsync(string repository, string revision = "HEAD") =>
        _environment.GitAsync(repository, "show", "-s", "--format=%B", revision);

    private static Task WriteHookAsync(string repository, string name, string script) =>
        File.WriteAllTextAsync(Path.Combine(repository, ".git", "hooks", name), "#!/bin/sh\n" + script + "\n");

    [Fact]
    public async Task A_multi_line_message_is_committed_through_stdin()
    {
        var (repository, layout) = await StagedChangeAsync();

        var result = await GitCommits.CreateAsync(
            _environment.Runner,
            layout,
            new CommitRequest("feat: thêm tiếng Việt ✓\r\n\r\n#123 stays, it is not a comment\r\nsecond \"quoted\" line\r\n")
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "commit", "-F", "-" }, result.Run.Arguments.TakeLast(3));
        Assert.Equal(
            "feat: thêm tiếng Việt ✓\n\n#123 stays, it is not a comment\nsecond \"quoted\" line",
            await MessageAsync(repository)
        );
    }

    [Fact]
    public async Task Amending_replaces_the_message_and_adds_the_staged_change()
    {
        var (repository, layout) = await StagedChangeAsync();
        var original = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var result = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("amended") { Amend = true });

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("amended", await MessageAsync(repository));
        Assert.Equal("1", await _environment.GitAsync(repository, "rev-list", "--count", "HEAD"));
        Assert.NotEqual(original, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
        Assert.Equal("a changed", await _environment.GitAsync(repository, "show", "HEAD:a.txt"));
    }

    [Fact]
    public async Task An_empty_commit_needs_allow_empty()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        var layout = await LayoutAsync(repository);

        var refused = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("empty"));
        var allowed = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("empty") { AllowEmpty = true });

        Assert.Equal(GitErrorKind.NothingToCommit, refused.Error);
        Assert.True(allowed.Success, allowed.Run.StandardError);
        Assert.Equal("empty", await MessageAsync(repository));
    }

    [Fact]
    public async Task A_failing_hook_stops_the_commit_unless_verification_is_skipped()
    {
        var (repository, layout) = await StagedChangeAsync();
        await WriteHookAsync(repository, "pre-commit", "echo \"pre-commit: thiếu kiểm thử\" >&2\nexit 1");

        var blocked = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("blocked"));
        var skipped = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("skipped") { NoVerify = true });

        Assert.Equal(GitErrorKind.HookFailed, blocked.Error);
        Assert.Contains("pre-commit: thiếu kiểm thử", blocked.Run.StandardError);
        Assert.True(skipped.Success, skipped.Run.StandardError);
        Assert.Equal("skipped", await MessageAsync(repository));
    }

    [Fact]
    public async Task The_prepare_commit_msg_hook_can_edit_the_message()
    {
        var (repository, layout) = await StagedChangeAsync();
        await WriteHookAsync(repository, "prepare-commit-msg", "printf '\\nRefs: TICKET-1\\n' >> \"$1\"");

        var result = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("subject"));

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("subject\n\nRefs: TICKET-1", await MessageAsync(repository));
    }

    [Fact]
    public async Task Signing_follows_the_request_over_the_configuration()
    {
        var signing = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = new GitIsolation(_environment.Home)
                {
                    ExtraConfig = ["commit.gpgsign=true", "gpg.program=darkraise-no-such-gpg"],
                },
            }
        );
        var (_, plainLayout) = await StagedChangeAsync();
        var layout = await LayoutAsync(plainLayout.CommandDirectory, signing);
        await _environment.GitAsync(layout.CommandDirectory, "config", "gpg.program", "darkraise-no-such-gpg");

        var configured = await GitCommits.CreateAsync(signing, layout, new CommitRequest("configured"));
        var forced = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("forced") { Sign = true });
        var unsigned = await GitCommits.CreateAsync(signing, layout, new CommitRequest("unsigned") { Sign = false });

        Assert.Equal(GitErrorKind.SigningFailed, configured.Error);
        Assert.Equal(GitErrorKind.SigningFailed, forced.Error);
        Assert.True(unsigned.Success, unsigned.Run.StandardError);
        Assert.Contains("--no-gpg-sign", unsigned.Run.Arguments);
    }

    [Fact]
    public async Task The_first_commit_of_an_unborn_branch_is_created()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, "first.txt"), "first\n");
        await _environment.GitAsync(repository, "add", "first.txt");

        var result = await GitCommits.CreateAsync(_environment.Runner, await LayoutAsync(repository), new CommitRequest("root"));

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("root", await MessageAsync(repository));
    }

    [Fact]
    public async Task The_template_is_read_from_the_configured_file()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        var unset = await GitCommits.ReadTemplateAsync(_environment.Runner, layout);
        await File.WriteAllTextAsync(Path.Combine(repository, ".gitmessage"), "type(scope): subject\n\n# why\n");
        await _environment.GitAsync(repository, "config", "commit.template", ".gitmessage");
        var relative = await GitCommits.ReadTemplateAsync(_environment.Runner, layout);
        await _environment.GitAsync(repository, "config", "commit.template", "missing.txt");
        var missing = await GitCommits.ReadTemplateAsync(_environment.Runner, layout);

        Assert.Null(unset);
        Assert.Equal("type(scope): subject\n\n# why\n", relative);
        Assert.Null(missing);
    }

    [Fact]
    public async Task The_head_message_prefills_an_amend()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        var unborn = await GitCommits.ReadHeadMessageAsync(_environment.Runner, layout);
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "subject line", "-m", "body line");

        var message = await GitCommits.ReadHeadMessageAsync(_environment.Runner, layout);

        Assert.Null(unborn);
        Assert.Equal("subject line\n\nbody line", message);
    }

    [Fact]
    public void Messages_are_utf8_without_a_byte_order_mark_and_with_lf_endings()
    {
        Assert.Equal("a\nb\n"u8.ToArray(), GitCommits.EncodeMessage("a\r\nb\r\n"));
        Assert.Equal("ệ"u8.ToArray(), GitCommits.EncodeMessage("ệ"));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitCommitsTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Commits` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Commits/GitCommits.cs`:

```csharp
using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Commits;

public sealed record CommitRequest(string Message)
{
    public bool Amend { get; init; }

    public bool AllowEmpty { get; init; }

    // true signs (-S), false never signs (--no-gpg-sign), null follows commit.gpgsign.
    public bool? Sign { get; init; }

    public bool NoVerify { get; init; }
}

public static class GitCommits
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // The message goes through stdin (-F -), so it may hold any number of lines. With -F, git's default cleanup
    // keeps lines starting with '#'; the prepare-commit-msg and commit-msg hooks still run unless NoVerify.
    public static async Task<GitOperationResult> CreateAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CommitRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Message);

        var arguments = new List<string> { "commit", "-F", "-" };
        if (request.Amend)
            arguments.Add("--amend");
        if (request.AllowEmpty)
            arguments.Add("--allow-empty");
        if (request.Sign is { } sign)
            arguments.Add(sign ? "-S" : "--no-gpg-sign");
        if (request.NoVerify)
            arguments.Add("--no-verify");

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments)
                {
                    IsRead = false,
                    StandardInput = EncodeMessage(request.Message),
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    // The file commit.template names (a relative path is taken from the work tree), or null when unset or missing.
    public static async Task<string?> ReadTemplateAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var result = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["config", "--type=path", "--get", "commit.template"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (result.ExitCode == 1)
            return null;
        if (!result.Success)
            throw new GitCommandException(result);

        var path = Path.Combine(layout.CommandDirectory, result.OutputText.Trim());
        if (!File.Exists(path))
            return null;
        return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
    }

    // HEAD's full message, to prefill an amend; null on an unborn branch.
    public static async Task<string?> ReadHeadMessageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var head = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["rev-parse", "-q", "--verify", "HEAD^{commit}"]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (head.ExitCode == 1)
            return null;
        if (!head.Success)
            throw new GitCommandException(head);

        var message = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["show", "-s", "--no-show-signature", "--format=%B", head.OutputText.Trim()]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!message.Success)
            throw new GitCommandException(message);
        return message.OutputText.TrimEnd('\n');
    }

    // A Windows text box gives CRLF; under commit.cleanup=verbatim git would keep every CR.
    internal static byte[] EncodeMessage(string message) => Utf8NoBom.GetBytes(message.ReplaceLineEndings("\n"));
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitCommitsTests`
Expected: PASS, 10 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Commits/GitCommits.cs tests/Darkraise.Tests/Git/GitCommitsTests.cs
git add src/Darkraise/Git/Commits tests/Darkraise.Tests/Git/GitCommitsTests.cs
git commit -m "feat(git): commit and amend through stdin"
```

---

### Task 13: Fetch, pull and push

**Files:**
- Create: `src/Darkraise/Git/Remotes/GitRemoteOperations.cs`
- Test: `tests/Darkraise.Tests/Git/GitRemoteOperationsTests.cs`

**Interfaces:**
- Consumes: `GitOperationResult`, `GitErrorKind` (Task 5); F3's `OperationStateReader`, `OperationKind`; F0's `GitRunner`, `GitInvocation`, `GitProgress`, `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment` (Contracts)
- Produces: `PullMode`, `FetchRequest`, `PullRequest`, `PushRequest`, `GitRemoteOperations` (Contracts, Task 13), used by Task 17

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2: a force push overwrites remote work. `--force-with-lease` alone is defeated by the host's periodic fetch, so `--force-if-includes` goes with it; `--no-prune-tags` keeps `Prune` from deleting local-only tags under a user's `fetch.pruneTags`. The tests run against local bare remotes. A conflicting pull leaves a merge or rebase in progress, which F3's `OperationStateReader` reports (the v0.3 banner's input).

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitRemoteOperationsTests.cs`:

```csharp
using System.Collections.Concurrent;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Remotes;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitRemoteOperationsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Records on the reporting thread; Progress<T> would post to a synchronization context instead.
    private sealed class Recorder : IProgress<GitProgress>
    {
        public ConcurrentQueue<GitProgress> Reports { get; } = new();

        public void Report(GitProgress value) => Reports.Enqueue(value);
    }

    private string Remote => Path.Combine(_environment.Root, "remote.git");

    private string Seed => Path.Combine(_environment.Root, "seed");

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // remote.git holds main (one commit); seed and local are clones of it.
    private async Task<(string Local, RepositoryLayout Layout)> CloneAsync()
    {
        await _environment.InitRepositoryAsync("remote.git", "--bare");
        var seed = await _environment.InitRepositoryAsync("seed");
        await _environment.CommitFileAsync(seed, "a.txt", "1\n2\n3\n", "base");
        await _environment.GitAsync(seed, "remote", "add", "origin", Remote);
        await _environment.GitAsync(seed, "push", "-q", "-u", "origin", "main");
        var local = Path.Combine(_environment.Root, "local");
        await _environment.GitAsync(_environment.Root, "clone", "-q", Remote, local);
        return (local, await LayoutAsync(local));
    }

    private async Task PushFromSeedAsync(string path, string content, string message)
    {
        await _environment.CommitFileAsync(Seed, path, content, message);
        await _environment.GitAsync(Seed, "push", "-q", "origin", "main");
    }

    private Task<string> RevParseAsync(string repository, string revision) =>
        _environment.GitAsync(repository, "rev-parse", revision);

    [Fact]
    public async Task Fetching_updates_remote_branches_and_reports_progress()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("b.txt", "b\n", "theirs");
        var progress = new Recorder();

        var result = await GitRemoteOperations.FetchAsync(
            _environment.Runner,
            layout,
            new FetchRequest { Remote = "origin" },
            progress
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(await RevParseAsync(Seed, "HEAD"), await RevParseAsync(local, "origin/main"));
        Assert.NotEmpty(progress.Reports);
        Assert.Contains(progress.Reports, report => report.Percent == 100);
    }

    [Fact]
    public async Task Fetching_can_prune_take_tags_and_visit_every_remote()
    {
        var (local, layout) = await CloneAsync();
        await _environment.GitAsync(Seed, "push", "-q", "origin", "main:refs/heads/doomed");
        await GitRemoteOperations.FetchAsync(_environment.Runner, layout, new FetchRequest { Remote = "origin" });
        await _environment.GitAsync(Seed, "push", "-q", "origin", "--delete", "doomed");
        await _environment.GitAsync(Seed, "tag", "-a", "v1", "-m", "release");
        await _environment.GitAsync(Seed, "push", "-q", "origin", "v1");
        var second = await _environment.InitRepositoryAsync("second.git", "--bare");
        await _environment.GitAsync(Seed, "push", "-q", second, "main:refs/heads/elsewhere");
        await _environment.GitAsync(local, "remote", "add", "second", second);
        await _environment.GitAsync(local, "tag", "local-only");
        await _environment.GitAsync(local, "config", "fetch.pruneTags", "true");

        var result = await GitRemoteOperations.FetchAsync(
            _environment.Runner,
            layout,
            new FetchRequest
            {
                All = true,
                Prune = true,
                Tags = true,
            }
        );

        Assert.True(result.Success, result.Run.StandardError);
        var refs = await _environment.GitAsync(local, "for-each-ref", "--format=%(refname)");
        Assert.DoesNotContain("refs/remotes/origin/doomed", refs);
        Assert.Contains("refs/tags/v1", refs);
        Assert.Contains("refs/remotes/second/elsewhere", refs);
        Assert.Contains("refs/tags/local-only", refs);
    }

    [Fact]
    public async Task Pulling_fast_forwards_by_default_and_refuses_diverged_history()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("b.txt", "b\n", "theirs");

        var forward = await GitRemoteOperations.PullAsync(_environment.Runner, layout, new PullRequest("origin", "main"));
        await PushFromSeedAsync("c.txt", "c\n", "theirs again");
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");
        var mine = await RevParseAsync(local, "HEAD");
        var diverged = await GitRemoteOperations.PullAsync(_environment.Runner, layout, new PullRequest("origin", "main"));

        Assert.True(forward.Success, forward.Run.StandardError);
        Assert.Contains("--ff-only", forward.Run.Arguments);
        Assert.Equal(GitErrorKind.NonFastForward, diverged.Error);
        Assert.Equal(mine, await RevParseAsync(local, "HEAD"));
    }

    [Fact]
    public async Task Pulling_with_rebase_replays_local_commits_on_top()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("b.txt", "b\n", "theirs");
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");

        var result = await GitRemoteOperations.PullAsync(
            _environment.Runner,
            layout,
            new PullRequest("origin", "main") { Mode = PullMode.Rebase }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("mine\ntheirs\nbase", await _environment.GitAsync(local, "log", "--format=%s"));
    }

    [Fact]
    public async Task Pulling_with_merge_creates_a_merge_commit()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("b.txt", "b\n", "theirs");
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");

        var result = await GitRemoteOperations.PullAsync(
            _environment.Runner,
            layout,
            new PullRequest("origin", "main") { Mode = PullMode.Merge }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(2, (await _environment.GitAsync(local, "show", "-s", "--format=%P", "HEAD")).Split(' ').Length);
    }

    [Theory]
    [InlineData(PullMode.Merge, OperationKind.Merge)]
    [InlineData(PullMode.Rebase, OperationKind.Rebase)]
    public async Task A_conflicting_pull_leaves_an_operation_in_progress(PullMode mode, OperationKind expected)
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("a.txt", "1\ntheirs\n3\n", "theirs");
        await _environment.CommitFileAsync(local, "a.txt", "1\nmine\n3\n", "mine");

        var result = await GitRemoteOperations.PullAsync(
            _environment.Runner,
            layout,
            new PullRequest("origin", "main") { Mode = mode }
        );

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        Assert.Equal(expected, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task Autostash_keeps_local_edits_across_a_pull()
    {
        var (local, layout) = await CloneAsync();
        await PushFromSeedAsync("a.txt", "1\n2\n3\n4\n", "theirs");
        await File.WriteAllTextAsync(Path.Combine(local, "a.txt"), "1\n2\n3\nlocal\n");

        var refused = await GitRemoteOperations.PullAsync(_environment.Runner, layout, new PullRequest("origin", "main"));
        await File.WriteAllTextAsync(Path.Combine(local, "a.txt"), "local\n1\n2\n3\n");
        var stashed = await GitRemoteOperations.PullAsync(
            _environment.Runner,
            layout,
            new PullRequest("origin", "main") { AutoStash = true }
        );

        Assert.False(refused.Success);
        Assert.Contains("would be overwritten", refused.Run.StandardError);
        Assert.True(stashed.Success, stashed.Run.StandardError);
        Assert.Equal("local\n1\n2\n3\n4\n", await File.ReadAllTextAsync(Path.Combine(local, "a.txt")));
        Assert.Equal("", await _environment.GitAsync(local, "stash", "list"));
    }

    [Fact]
    public async Task Pushing_a_new_branch_sets_its_upstream_and_reports_progress()
    {
        var (local, layout) = await CloneAsync();
        await _environment.GitAsync(local, "checkout", "-q", "-b", "feature");
        await _environment.CommitFileAsync(local, "f.txt", "f\n", "feature");
        var progress = new Recorder();

        var result = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "feature") { RemoteBranch = "team/feature", SetUpstream = true },
            progress
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(await RevParseAsync(local, "feature"), await RevParseAsync(Remote, "team/feature"));
        Assert.Equal("origin", await _environment.GitAsync(local, "config", "branch.feature.remote"));
        Assert.Equal("refs/heads/team/feature", await _environment.GitAsync(local, "config", "branch.feature.merge"));
        Assert.Contains(progress.Reports, report => report.Phase == "Writing objects");
    }

    [Fact]
    public async Task A_lease_lets_a_rewrite_of_your_own_work_through()
    {
        var (local, layout) = await CloneAsync();
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");
        await GitRemoteOperations.PushAsync(_environment.Runner, layout, new PushRequest("origin", "main"));
        await _environment.GitAsync(local, "commit", "-q", "--amend", "-m", "mine, reworded");

        var plain = await GitRemoteOperations.PushAsync(_environment.Runner, layout, new PushRequest("origin", "main"));
        var leased = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "main") { ForceWithLease = true }
        );

        Assert.Equal(GitErrorKind.NonFastForward, plain.Error);
        Assert.True(leased.Success, leased.Run.StandardError);
        Assert.Contains("--force-if-includes", leased.Run.Arguments);
        Assert.Equal(await RevParseAsync(local, "HEAD"), await RevParseAsync(Remote, "main"));
    }

    // The host's periodic fetch keeps origin/main current, which alone would satisfy a bare lease.
    [Fact]
    public async Task A_lease_refuses_remote_work_that_was_fetched_but_never_integrated()
    {
        var (local, layout) = await CloneAsync();
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");
        await GitRemoteOperations.PushAsync(_environment.Runner, layout, new PushRequest("origin", "main"));
        await _environment.GitAsync(Seed, "pull", "-q", "--ff-only", "origin", "main");
        await PushFromSeedAsync("theirs.txt", "theirs\n", "theirs");
        await _environment.GitAsync(local, "commit", "-q", "--amend", "-m", "mine, reworded");
        var theirs = await RevParseAsync(Remote, "main");

        var stale = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "main") { ForceWithLease = true }
        );
        await GitRemoteOperations.FetchAsync(_environment.Runner, layout, new FetchRequest { Remote = "origin" });
        var fetched = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "main") { ForceWithLease = true }
        );

        Assert.Equal(GitErrorKind.NonFastForward, stale.Error);
        Assert.Contains("(stale info)", stale.Run.StandardError);
        Assert.Equal(GitErrorKind.NonFastForward, fetched.Error);
        Assert.Contains("(remote ref updated since checkout)", fetched.Run.StandardError);
        Assert.Equal(theirs, await RevParseAsync(Remote, "main"));
    }

    [Fact]
    public async Task Pushing_with_tags_sends_them_along()
    {
        var (local, layout) = await CloneAsync();
        await _environment.GitAsync(local, "tag", "v2");

        var result = await GitRemoteOperations.PushAsync(
            _environment.Runner,
            layout,
            new PushRequest("origin", "main") { Tags = true }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(await RevParseAsync(local, "v2"), await RevParseAsync(Remote, "v2"));
    }

    [Fact]
    public async Task An_unreachable_remote_is_a_network_failure()
    {
        var (local, layout) = await CloneAsync();
        await _environment.GitAsync(local, "remote", "add", "offline", "http://127.0.0.1:1/x.git");

        var result = await GitRemoteOperations.FetchAsync(_environment.Runner, layout, new FetchRequest { Remote = "offline" });

        Assert.Equal(GitErrorKind.NetworkFailure, result.Error);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitRemoteOperationsTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Remotes` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Remotes/GitRemoteOperations.cs`:

```csharp
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Remotes;

public enum PullMode
{
    FastForwardOnly,
    Rebase,
    Merge,
}

public sealed record FetchRequest
{
    // Null fetches git's default remote; All fetches every remote and ignores Remote.
    public string? Remote { get; init; }

    public bool All { get; init; }

    public bool Prune { get; init; }

    public bool Tags { get; init; }
}

public sealed record PullRequest(string Remote, string Branch)
{
    public PullMode Mode { get; init; } = PullMode.FastForwardOnly;

    public bool AutoStash { get; init; }
}

public sealed record PushRequest(string Remote, string LocalBranch)
{
    // Null pushes to the branch of the same name.
    public string? RemoteBranch { get; init; }

    public bool SetUpstream { get; init; }

    public bool ForceWithLease { get; init; }

    public bool Tags { get; init; }
}

// Each run passes --progress, so git reports progress even though stderr is a pipe. Every mode and switch is
// spelled out (--no-rebase, --no-autostash, --ff), so pull.rebase, pull.ff and rebase.autoStash cannot change
// what the request asked for. --end-of-options keeps a remote or branch name from being read as an option.
public static class GitRemoteOperations
{
    public static Task<GitOperationResult> FetchAsync(
        GitRunner runner,
        RepositoryLayout layout,
        FetchRequest request,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var arguments = new List<string> { "fetch", "--progress" };
        // --no-prune-tags: a user's fetch.pruneTags would otherwise delete tags that exist only locally.
        if (request.Prune)
            arguments.AddRange(["--prune", "--no-prune-tags"]);
        if (request.Tags)
            arguments.Add("--tags");
        if (request.All)
            arguments.Add("--all");
        else if (request.Remote is { } remote)
            arguments.AddRange(["--end-of-options", remote]);
        return RunAsync(runner, layout, arguments, progress, cancellationToken);
    }

    public static Task<GitOperationResult> PullAsync(
        GitRunner runner,
        RepositoryLayout layout,
        PullRequest request,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Remote);
        ArgumentNullException.ThrowIfNull(request.Branch);

        var arguments = new List<string> { "pull", "--progress" };
        arguments.AddRange(
            request.Mode switch
            {
                PullMode.FastForwardOnly => ["--no-rebase", "--ff-only"],
                PullMode.Rebase => ["--rebase"],
                PullMode.Merge => ["--no-rebase", "--ff", "--no-edit"],
                _ => throw new ArgumentOutOfRangeException(nameof(request), request.Mode, "Unknown pull mode."),
            }
        );
        arguments.Add(request.AutoStash ? "--autostash" : "--no-autostash");
        arguments.AddRange(["--end-of-options", request.Remote, request.Branch]);
        return RunAsync(runner, layout, arguments, progress, cancellationToken);
    }

    // Full ref names on both sides, so a tag that shares the branch's name cannot be pushed instead.
    public static Task<GitOperationResult> PushAsync(
        GitRunner runner,
        RepositoryLayout layout,
        PushRequest request,
        IProgress<GitProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Remote);
        ArgumentNullException.ThrowIfNull(request.LocalBranch);

        var arguments = new List<string> { "push", "--progress" };
        if (request.SetUpstream)
            arguments.Add("--set-upstream");
        // A lease alone checks the remote-tracking ref, which a background fetch keeps current; --force-if-includes
        // also requires that ref's tip to have been integrated locally, so fetched-but-unseen work is not overwritten.
        if (request.ForceWithLease)
            arguments.AddRange(["--force-with-lease", "--force-if-includes"]);
        if (request.Tags)
            arguments.Add("--tags");
        arguments.AddRange([
            "--end-of-options",
            request.Remote,
            $"refs/heads/{request.LocalBranch}:refs/heads/{request.RemoteBranch ?? request.LocalBranch}",
        ]);
        return RunAsync(runner, layout, arguments, progress, cancellationToken);
    }

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        List<string> arguments,
        IProgress<GitProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, Progress = progress },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitRemoteOperationsTests`
Expected: PASS, 13 tests (2 theory rows, 11 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Remotes/GitRemoteOperations.cs tests/Darkraise.Tests/Git/GitRemoteOperationsTests.cs
git add src/Darkraise/Git/Remotes tests/Darkraise.Tests/Git/GitRemoteOperationsTests.cs
git commit -m "feat(git): fetch, pull and push with progress"
```

---

### Task 14: Askpass prompts and wire protocol

**Files:**
- Create: `src/Darkraise/Git/Credentials/CredentialPrompt.cs`
- Test: `tests/Darkraise.Tests/Git/AskpassProtocolTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `CredentialPromptKind`, `CredentialPrompt`, `IGitCredentialPrompt`, `AskpassProtocol` (Contracts, Task 14), used by Tasks 15-17

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/AskpassProtocolTests.cs`:

```csharp
using Darkraise.Git.Credentials;

namespace Darkraise.Tests.Git;

public sealed class AskpassProtocolTests
{
    [Fact]
    public async Task Strings_round_trip_with_a_length_prefix()
    {
        using var stream = new MemoryStream();

        await AskpassProtocol.WriteStringAsync(stream, "op-1", CancellationToken.None);
        await AskpassProtocol.WriteStringAsync(stream, "Mật khẩu cho 'https://ví dụ': ", CancellationToken.None);
        await AskpassProtocol.WriteStringAsync(stream, "", CancellationToken.None);
        stream.Position = 0;

        Assert.Equal(new byte[] { 4, 0, 0, 0 }, stream.ToArray()[..4]);
        Assert.Equal("op-1", await AskpassProtocol.ReadStringAsync(stream, CancellationToken.None));
        Assert.Equal("Mật khẩu cho 'https://ví dụ': ", await AskpassProtocol.ReadStringAsync(stream, CancellationToken.None));
        Assert.Equal("", await AskpassProtocol.ReadStringAsync(stream, CancellationToken.None));
    }

    [Fact]
    public async Task Oversized_and_truncated_messages_are_rejected()
    {
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            AskpassProtocol.WriteStringAsync(output, new string('x', AskpassProtocol.MaxStringBytes + 1), CancellationToken.None)
        );

        using var oversized = new MemoryStream([0xFF, 0xFF, 0xFF, 0x7F]);
        await Assert.ThrowsAsync<InvalidDataException>(() => AskpassProtocol.ReadStringAsync(oversized, CancellationToken.None));

        using var truncated = new MemoryStream([5, 0, 0, 0, (byte)'a']);
        await Assert.ThrowsAsync<EndOfStreamException>(() => AskpassProtocol.ReadStringAsync(truncated, CancellationToken.None));
    }

    // The first four are what git 2.53 and the two OpenSSH builds printed in the 2026-10-06 probes; the rest are
    // OpenSSH's own prompt strings.
    [Theory]
    [InlineData("Username for 'http://127.0.0.1:18751': ", CredentialPromptKind.Username)]
    [InlineData("Password for 'http://alice@127.0.0.1:18751': ", CredentialPromptKind.Password)]
    [InlineData("Enter passphrase for \"k\": ", CredentialPromptKind.Passphrase)]
    [InlineData("Enter passphrase: ", CredentialPromptKind.Passphrase)]
    [InlineData("Enter passphrase for key '/c/Users/me/.ssh/id_ed25519': ", CredentialPromptKind.Passphrase)]
    [InlineData("git@example.com's password: ", CredentialPromptKind.Password)]
    [InlineData("Enter PIN for ECDSA-SK key /c/Users/me/.ssh/id_ecdsa_sk: ", CredentialPromptKind.Passphrase)]
    [InlineData(
        "The authenticity of host 'example.com (192.0.2.1)' can't be established.\nED25519 key fingerprint is SHA256:abc.\nAre you sure you want to continue connecting (yes/no/[fingerprint])? ",
        CredentialPromptKind.Confirmation
    )]
    [InlineData("Allow this?", CredentialPromptKind.Other)]
    public void Prompts_are_classified(string text, CredentialPromptKind expected)
    {
        Assert.Equal(expected, AskpassProtocol.Classify(text));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.AskpassProtocolTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Credentials` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Credentials/CredentialPrompt.cs`:

```csharp
using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Git.Credentials;

public enum CredentialPromptKind
{
    Username,
    Password,
    Passphrase,
    Confirmation,
    Other,
}

public sealed record CredentialPrompt(string OperationId, string Text, CredentialPromptKind Kind);

// The host's UI. Return null to cancel; honour the token, which is cancelled on timeout and when the server closes.
public interface IGitCredentialPrompt
{
    Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken);
}

// Wire format: the helper sends two strings (operation id, prompt text); the server answers with a status byte
// (1 = answered, 0 = cancelled) and one string. A string is a little-endian Int32 byte count and UTF-8 bytes.
internal static class AskpassProtocol
{
    internal const int MaxStringBytes = 64 * 1024;
    internal const byte Answered = 1;
    internal const byte Cancelled = 0;

    internal static async Task WriteStringAsync(Stream stream, string value, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > MaxStringBytes)
            throw new InvalidDataException("An askpass message is too long.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<string> ReadStringAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > MaxStringBytes)
            throw new InvalidDataException("An askpass message has an invalid length.");
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    // git asks "Username for '<url>': " and "Password for '<url>': "; ssh asks "<user>@<host>'s password: ",
    // "Enter passphrase for key '<path>': " and "... continue connecting (yes/no/[fingerprint])? ".
    internal static CredentialPromptKind Classify(string text)
    {
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("Username", StringComparison.OrdinalIgnoreCase))
            return CredentialPromptKind.Username;
        if (
            trimmed.Contains("passphrase", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Enter PIN", StringComparison.Ordinal)
        )
            return CredentialPromptKind.Passphrase;
        if (
            trimmed.StartsWith("Password", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("password:", StringComparison.OrdinalIgnoreCase)
        )
            return CredentialPromptKind.Password;
        if (
            trimmed.Contains("(yes/no", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("continue connecting", StringComparison.OrdinalIgnoreCase)
        )
            return CredentialPromptKind.Confirmation;
        return CredentialPromptKind.Other;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.AskpassProtocolTests`
Expected: PASS, 11 tests (9 theory rows, 2 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Credentials/CredentialPrompt.cs tests/Darkraise.Tests/Git/AskpassProtocolTests.cs
git add src/Darkraise/Git/Credentials/CredentialPrompt.cs tests/Darkraise.Tests/Git/AskpassProtocolTests.cs
git commit -m "feat(git): define askpass prompts and wire format"
```

---

### Task 15: Askpass server and client

**Files:**
- Create: `src/Darkraise/Git/Credentials/AskpassServer.cs`
- Create: `src/Darkraise/Git/Credentials/AskpassClient.cs`
- Test: `tests/Darkraise.Tests/Git/AskpassServerTests.cs`

**Interfaces:**
- Consumes: `CredentialPrompt`, `IGitCredentialPrompt`, `AskpassProtocol` (Task 14); F0's `GitEnvironment.AskpassPipeVariable`, `GitEnvironment.OperationIdVariable` (Contracts)
- Produces: `AskpassServer`, `AskpassClient` (Contracts, Task 15), used by Tasks 16 and 17

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

Risk 3 (concurrency, credentials): the accept loop, per-connection handlers, timeouts and disposal race, and the pipe carries secrets. The pipe is created with `PipeOptions.CurrentUserOnly` on both ends. The tests drive the client in process through `AskpassClient.RunAsync`, so they cover the protocol, concurrency, timeout and shutdown without starting processes; Task 16 covers the process boundary.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/AskpassServerTests.cs`:

```csharp
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using Darkraise.Git.Credentials;

namespace Darkraise.Tests.Git;

public sealed class AskpassServerTests
{
    private static readonly TimeSpan Connect = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Response = TimeSpan.FromSeconds(20);

    private sealed class ScriptedPrompt(Func<CredentialPrompt, CancellationToken, Task<string?>> answer) : IGitCredentialPrompt
    {
        public ConcurrentQueue<CredentialPrompt> Received { get; } = new();

        public Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken)
        {
            Received.Enqueue(prompt);
            return answer(prompt, cancellationToken);
        }
    }

    private static async Task<(int ExitCode, string Output)> AskAsync(string pipeName, string prompt, string operationId = "op-1")
    {
        using var output = new MemoryStream();
        var exitCode = await AskpassClient.RunAsync([prompt], pipeName, operationId, output, Connect, Response);
        return (exitCode, Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public async Task An_answer_reaches_the_helpers_stdout_with_the_prompt_and_operation_id()
    {
        var prompt = new ScriptedPrompt((_, _) => Task.FromResult<string?>("s3cret ✓"));
        await using var server = new AskpassServer(prompt);
        server.Start();

        var (exitCode, output) = await AskAsync(server.PipeName, "Password for 'https://example.com': ", "op-42");

        Assert.Equal(0, exitCode);
        Assert.Equal("s3cret ✓\n", output);
        Assert.Equal(
            new CredentialPrompt("op-42", "Password for 'https://example.com': ", CredentialPromptKind.Password),
            Assert.Single(prompt.Received)
        );
    }

    [Fact]
    public async Task A_cancelled_or_failing_prompt_makes_the_helper_fail()
    {
        await using var cancelling = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>(null)));
        await using var failing = new AskpassServer(
            new ScriptedPrompt((_, _) => Task.FromException<string?>(new InvalidOperationException("dialog failed")))
        );
        cancelling.Start();
        failing.Start();

        Assert.Equal((1, ""), await AskAsync(cancelling.PipeName, "Username for 'https://example.com': "));
        Assert.Equal((1, ""), await AskAsync(failing.PipeName, "Username for 'https://example.com': "));
    }

    [Fact]
    public async Task Prompts_from_parallel_operations_are_served_at_the_same_time()
    {
        var bothArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        var prompt = new ScriptedPrompt(
            async (request, token) =>
            {
                if (Interlocked.Increment(ref arrived) == 2)
                    bothArrived.SetResult();
                // A server that served one prompt at a time would never let the second one arrive.
                await bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
                return "answer for " + request.OperationId;
            }
        );
        await using var server = new AskpassServer(prompt);
        server.Start();

        var first = AskAsync(server.PipeName, "Username for 'https://a': ", "op-a");
        var second = AskAsync(server.PipeName, "Username for 'https://b': ", "op-b");

        Assert.Equal((0, "answer for op-a\n"), await first);
        Assert.Equal((0, "answer for op-b\n"), await second);
    }

    [Fact]
    public async Task An_unanswered_prompt_times_out_as_a_cancel()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Ignores its token and never completes, so only the server's own timeout can answer the helper.
        var prompt = new ScriptedPrompt(
            (_, token) =>
            {
                token.Register(() => cancelled.TrySetResult());
                return new TaskCompletionSource<string?>().Task;
            }
        );
        var server = new AskpassServer(prompt) { PromptTimeout = TimeSpan.FromMilliseconds(300) };
        server.Start();
        var stopwatch = Stopwatch.StartNew();

        var (exitCode, output) = await AskAsync(server.PipeName, "Password for 'https://example.com': ");
        var elapsed = stopwatch.Elapsed;
        // Bounded, so a server still waiting on the abandoned prompt fails the test instead of hanging it.
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((1, ""), (exitCode, output));
        Assert.True(elapsed < TimeSpan.FromSeconds(10), $"took {elapsed}");
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_helper_with_no_server_fails_quickly()
    {
        var stopwatch = Stopwatch.StartNew();

        var (exitCode, _) = await AskAsync($"darkraise-askpass-nobody-{Guid.NewGuid():N}", "Username: ");
        using var output = new MemoryStream();
        var noVariable = await AskpassClient.RunAsync(["Username: "], null, "op", output, Connect, Response);

        Assert.Equal(1, exitCode);
        Assert.Equal(1, noVariable);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task Each_server_answers_on_its_own_pipe()
    {
        await using var first = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>("first")));
        await using var second = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>("second")));
        first.Start();
        second.Start();

        Assert.NotEqual(first.PipeName, second.PipeName);
        Assert.Contains(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), first.PipeName);
        Assert.Equal((0, "first\n"), await AskAsync(first.PipeName, "Username: "));
        Assert.Equal((0, "second\n"), await AskAsync(second.PipeName, "Username: "));
    }

    [Fact]
    public async Task Closing_the_server_cancels_a_pending_prompt_and_refuses_later_ones()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new AskpassServer(
            new ScriptedPrompt(
                async (_, token) =>
                {
                    waiting.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    return "never";
                }
            )
        );
        server.Start();
        var pending = AskAsync(server.PipeName, "Password: ");
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        var afterClose = await AskAsync(server.PipeName, "Password: ");

        Assert.Equal((1, ""), await pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal((1, ""), afterClose);
        Assert.Throws<ObjectDisposedException>(server.Start);
        await server.DisposeAsync();
    }

    [Fact]
    public async Task A_malformed_request_does_not_stop_the_server()
    {
        await using var server = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>("still here")));
        server.Start();
        server.Start();

        await using (var rogue = new NamedPipeClientStream(".", server.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await rogue.ConnectAsync(2000);
            await rogue.WriteAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F });
            await rogue.FlushAsync();
        }

        Assert.Equal((0, "still here\n"), await AskAsync(server.PipeName, "Username: "));
    }

    [Fact]
    public async Task A_failing_pipe_creation_is_retried_rather_than_ending_the_server()
    {
        await using var server = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>("answer")));
        server.Start();
        server.FailInstanceCreationForTest(3);

        // The first prompt uses the instance Start created; the next one needs the instance created after three failures.
        Assert.Equal((0, "answer\n"), await AskAsync(server.PipeName, "Username: "));
        Assert.Equal((0, "answer\n"), await AskAsync(server.PipeName, "Username: "));
    }

    [Fact]
    public void The_test_process_is_not_a_helper()
    {
        Assert.False(AskpassClient.IsHelperInvocation());
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.AskpassServerTests`
Expected: build fails with CS0246 (`AskpassServer` could not be found).

- [ ] **Step 3: Write the server**

Create `src/Darkraise/Git/Credentials/AskpassServer.cs`:

```csharp
using System.IO.Pipes;

namespace Darkraise.Git.Credentials;

// Listens on a named pipe for AskpassClient helpers that git and ssh start, and answers each through the host's
// IGitCredentialPrompt. Every connection is served on its own task, so prompts from parallel operations do not wait
// for each other. The pipe accepts the current user only.
public sealed class AskpassServer : IAsyncDisposable
{
    private readonly IGitCredentialPrompt _prompt;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly HashSet<Task> _handlers = [];
    private Task? _acceptLoop;
    private bool _disposed;
    private int _createFailuresForTest;

    public AskpassServer(IGitCredentialPrompt prompt, string? pipeName = null)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        _prompt = prompt;
        PipeName = pipeName ?? $"darkraise-askpass-{Environment.ProcessId}-{Guid.NewGuid():N}";
    }

    public string PipeName { get; }

    // How long one prompt may stay unanswered before the helper is told to cancel.
    public TimeSpan PromptTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_acceptLoop is not null)
                return;
            // The first instance exists before Start returns, so a helper started right afterwards finds the pipe.
            var first = CreateInstance();
            _acceptLoop = Task.Run(() => AcceptLoopAsync(first));
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? acceptLoop;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            acceptLoop = _acceptLoop;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        if (acceptLoop is not null)
            await acceptLoop.ConfigureAwait(false);

        Task[] handlers;
        lock (_gate)
            handlers = [.. _handlers];
        await Task.WhenAll(handlers).ConfigureAwait(false);
        _stop.Dispose();
    }

    private NamedPipeServerStream CreateInstance() =>
        new(
            PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );

    private async Task AcceptLoopAsync(NamedPipeServerStream first)
    {
        NamedPipeServerStream? next = first;
        while (true)
        {
            next ??= await CreateInstanceAsync().ConfigureAwait(false);
            if (next is null)
                return;
            var server = next;
            next = null;
            try
            {
                await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                return;
            }
            catch (IOException)
            {
                // A helper that connected and vanished at once; listen again.
                await server.DisposeAsync().ConfigureAwait(false);
                continue;
            }

            // The next instance listens before this prompt is served.
            next = await CreateInstanceAsync().ConfigureAwait(false);
            Track(HandleAsync(server));
        }
    }

    // Creating an instance can fail for a while (the system's pipe or handle limits). The loop retries instead of
    // ending, because an ended loop would fail every later prompt without a trace. Null once the server stops.
    private async Task<NamedPipeServerStream?> CreateInstanceAsync()
    {
        while (true)
        {
            try
            {
                if (Interlocked.Decrement(ref _createFailuresForTest) >= 0)
                    throw new IOException("Simulated pipe creation failure.");
                return CreateInstance();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }
        }
    }

    // Makes the next n instance creations fail, so a test can drive the retry path.
    internal void FailInstanceCreationForTest(int count) => Volatile.Write(ref _createFailuresForTest, count);

    private void Track(Task handler)
    {
        lock (_gate)
            _handlers.Add(handler);
        _ = handler.ContinueWith(
            static (task, state) =>
            {
                var server = (AskpassServer)state!;
                lock (server._gate)
                    server._handlers.Remove(task);
            },
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    private async Task HandleAsync(NamedPipeServerStream server)
    {
        await using (server.ConfigureAwait(false))
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(PromptTimeout);
                var operationId = await AskpassProtocol.ReadStringAsync(server, timeout.Token).ConfigureAwait(false);
                var text = await AskpassProtocol.ReadStringAsync(server, timeout.Token).ConfigureAwait(false);

                string? answer;
                try
                {
                    // WaitAsync answers on timeout even when the host's prompt ignores its token.
                    answer = await _prompt
                        .PromptAsync(new CredentialPrompt(operationId, text, AskpassProtocol.Classify(text)), timeout.Token)
                        .WaitAsync(timeout.Token)
                        .ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Timeout, shutdown or a failing prompt all mean the helper reports a cancel.
                    answer = null;
                }

                await server
                    .WriteAsync(new[] { answer is null ? AskpassProtocol.Cancelled : AskpassProtocol.Answered })
                    .ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(server, answer ?? "", CancellationToken.None).ConfigureAwait(false);
                await server.FlushAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A helper that went away or sent a malformed request; the server keeps serving others.
            }
        }
    }
}
```

- [ ] **Step 4: Write the client**

Create `src/Darkraise/Git/Credentials/AskpassClient.cs`:

```csharp
using System.IO.Pipes;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Git.Credentials;

// The helper side. A host executable checks IsHelperInvocation() first thing in Main, before any UI or services,
// and returns Run(args): git and ssh start it as GIT_ASKPASS / SSH_ASKPASS with the prompt as the argument and read
// the answer from stdout. Exit code 0 means answered; 1 means cancelled, timed out, or no host listening.
public static class AskpassClient
{
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    // A backstop only: the server answers within its own PromptTimeout, and cancelling the git operation kills
    // the helper through the runner's job object.
    internal static readonly TimeSpan ResponseTimeout = TimeSpan.FromMinutes(15);

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static bool IsHelperInvocation() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GitEnvironment.AskpassPipeVariable));

    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        using var output = Console.OpenStandardOutput();
        return RunAsync(
                args,
                Environment.GetEnvironmentVariable(GitEnvironment.AskpassPipeVariable),
                Environment.GetEnvironmentVariable(GitEnvironment.OperationIdVariable),
                output,
                ConnectTimeout,
                ResponseTimeout
            )
            .GetAwaiter()
            .GetResult();
    }

    internal static async Task<int> RunAsync(
        string[] args,
        string? pipeName,
        string? operationId,
        Stream output,
        TimeSpan connectTimeout,
        TimeSpan responseTimeout
    )
    {
        if (string.IsNullOrEmpty(pipeName))
            return 1;

        try
        {
            using var cancellation = new CancellationTokenSource(responseTimeout);
            var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await using (pipe.ConfigureAwait(false))
            {
                await pipe.ConnectAsync((int)connectTimeout.TotalMilliseconds, cancellation.Token).ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(pipe, operationId ?? "", cancellation.Token).ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(pipe, string.Join(' ', args), cancellation.Token).ConfigureAwait(false);
                await pipe.FlushAsync(cancellation.Token).ConfigureAwait(false);

                var status = new byte[1];
                await pipe.ReadExactlyAsync(status, cancellation.Token).ConfigureAwait(false);
                var answer = await AskpassProtocol.ReadStringAsync(pipe, cancellation.Token).ConfigureAwait(false);
                if (status[0] != AskpassProtocol.Answered)
                    return 1;

                var bytes = Utf8NoBom.GetBytes(answer + "\n");
                await output.WriteAsync(bytes, CancellationToken.None).ConfigureAwait(false);
                await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                return 0;
            }
        }
        catch (Exception exception)
            when (exception
                    is TimeoutException
                        or IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or OperationCanceledException
            )
        {
            return 1;
        }
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.AskpassServerTests`
Expected: PASS, 10 tests.

- [ ] **Step 6: Check the timing-sensitive suite for flakiness**

Run this three times: `tools/test.sh Darkraise.Tests.Git.AskpassServerTests`
Expected: PASS, 10 tests, every time. A failure in one run of three is a defect to fix, not a test to retry.

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise/Git/Credentials/AskpassServer.cs src/Darkraise/Git/Credentials/AskpassClient.cs tests/Darkraise.Tests/Git/AskpassServerTests.cs
git add src/Darkraise/Git/Credentials/AskpassServer.cs src/Darkraise/Git/Credentials/AskpassClient.cs tests/Darkraise.Tests/Git/AskpassServerTests.cs
git commit -m "feat(git): bridge askpass prompts over a named pipe"
```

---

### Task 16: Askpass host executable

**Files:**
- Create: `tests/Darkraise.Tests.AskpassHost/Darkraise.Tests.AskpassHost.csproj`
- Create: `tests/Darkraise.Tests.AskpassHost/Program.cs`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (one `ProjectReference`)
- Modify: `Darkraise Framework.slnx` (one `Project` entry)
- Test: `tests/Darkraise.Tests/Git/AskpassHostTests.cs`

**Interfaces:**
- Consumes: `AskpassClient`, `AskpassServer`, `CredentialPrompt` (Tasks 14-15); F0's `GitEnvironment` variable names (Contracts)
- Produces: the `Darkraise.Tests.AskpassHost.exe` next to the test assembly (Contracts, Task 16), used by Task 17

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

A host application checks `AskpassClient.IsHelperInvocation()` first thing in `Main`; this project is that host for the tests. The build copies a referenced `Exe` project's apphost into the test output (verified in the scratch build), so tests and git can start the exe directly.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/AskpassHostTests.cs`:

```csharp
using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Credentials;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class AskpassHostTests
{
    // The test project references Darkraise.Tests.AskpassHost, so the build copies its exe next to the tests.
    private static readonly string HostExe = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.AskpassHost.exe");

    private sealed class RecordingPrompt(string answer) : IGitCredentialPrompt
    {
        public ConcurrentQueue<CredentialPrompt> Received { get; } = new();

        public Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken)
        {
            Received.Enqueue(prompt);
            return Task.FromResult<string?>(answer);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunHostAsync(string? pipeName, string prompt)
    {
        var start = new ProcessStartInfo(HostExe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(prompt);
        start.Environment.Remove(GitEnvironment.AskpassPipeVariable);
        start.Environment[GitEnvironment.OperationIdVariable] = "op-host";
        if (pipeName is not null)
            start.Environment[GitEnvironment.AskpassPipeVariable] = pipeName;

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        await error;
        return (process.ExitCode, await output);
    }

    [Fact]
    public void The_host_executable_is_built_next_to_the_tests()
    {
        Assert.True(File.Exists(HostExe), HostExe);
    }

    [Fact]
    public async Task The_host_answers_only_when_started_as_a_helper()
    {
        var prompt = new RecordingPrompt("alice");
        await using var askpass = new AskpassServer(prompt);
        askpass.Start();

        var helper = await RunHostAsync(askpass.PipeName, "Username for 'https://example.com': ");
        var standalone = await RunHostAsync(null, "Username for 'https://example.com': ");

        Assert.Equal((0, "alice\n"), helper);
        Assert.Equal(
            new CredentialPrompt("op-host", "Username for 'https://example.com': ", CredentialPromptKind.Username),
            Assert.Single(prompt.Received)
        );
        Assert.Equal((2, ""), standalone);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.AskpassHostTests`
Expected: 2 tests fail: `The_host_executable_is_built_next_to_the_tests` (Assert.True failure naming the missing exe) and `The_host_answers_only_when_started_as_a_helper` (a `Win32Exception`: the file cannot be found).

- [ ] **Step 3: Create the host project**

Create `tests/Darkraise.Tests.AskpassHost/Darkraise.Tests.AskpassHost.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\Darkraise\Darkraise.csproj" />
  </ItemGroup>
</Project>
```

Create `tests/Darkraise.Tests.AskpassHost/Program.cs`:

```csharp
using Darkraise.Git.Credentials;

// Stands in for a host executable in the askpass tests: the helper check runs before anything else.
if (AskpassClient.IsHelperInvocation())
    return AskpassClient.Run(args);

Console.Error.WriteLine("Darkraise.Tests.AskpassHost only runs as an askpass helper.");
return 2;
```

- [ ] **Step 4: Reference it from the tests and the solution**

In `tests/Darkraise.Tests/Darkraise.Tests.csproj`, directly after the line `    <ProjectReference Include="..\..\src\Darkraise\Darkraise.csproj" />`, insert:

```xml
    <ProjectReference Include="..\Darkraise.Tests.AskpassHost\Darkraise.Tests.AskpassHost.csproj" />
```

In `Darkraise Framework.slnx`, inside `<Folder Name="/tests/">`, directly before the line `    <Project Path="tests/Darkraise.Tests/Darkraise.Tests.csproj" />`, insert:

```xml
    <Project Path="tests/Darkraise.Tests.AskpassHost/Darkraise.Tests.AskpassHost.csproj" />
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.AskpassHostTests`
Expected: PASS, 2 tests. Then run `ls tests/Darkraise.Tests/bin/Debug/net10.0-windows/Darkraise.Tests.AskpassHost.exe` and expect the path to be printed.

- [ ] **Step 6: Build the solution**

Run: `tools/build.sh --warnings`
Expected: build succeeds with 0 errors; no listed warning names a file under `tests/Darkraise.Tests.AskpassHost/`.

- [ ] **Step 7: Commit**

```bash
csharpier format tests/Darkraise.Tests.AskpassHost/Program.cs tests/Darkraise.Tests/Git/AskpassHostTests.cs
git add tests/Darkraise.Tests.AskpassHost tests/Darkraise.Tests/Darkraise.Tests.csproj "Darkraise Framework.slnx" tests/Darkraise.Tests/Git/AskpassHostTests.cs
git commit -m "test(git): add an askpass helper host for tests"
```

---

### Task 17: Askpass end to end through git

**Files:**
- Create: `tests/Darkraise.Tests/Git/BasicAuthGitServer.cs`
- Test: `tests/Darkraise.Tests/Git/AskpassEndToEndTests.cs`

**Interfaces:**
- Consumes: `AskpassServer`, `CredentialPrompt`, `CredentialPromptKind`, `IGitCredentialPrompt` (Tasks 14-15); the host exe (Task 16); `GitOperationResult`, `GitErrorKind` (Task 5); `GitRemoteOperations`, `FetchRequest` (Task 13); F0's `GitRunnerOptions.AskpassExecutable`/`AskpassPipeName`, `GitTestEnvironment` (Contracts)
- Produces: `BasicAuthGitServer` (Contracts, Task 17)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

git asks for a username and password over HTTP, starts the host exe as `GIT_ASKPASS`, and the exe asks the in-process `AskpassServer` over the pipe. The server listens on `127.0.0.1` only, on a port the OS picks, and stops in `DisposeAsync`.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/AskpassEndToEndTests.cs`:

```csharp
using System.Collections.Concurrent;
using Darkraise.Git.Credentials;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Remotes;

namespace Darkraise.Tests.Git;

// git asks for credentials over HTTP, runs the helper process, and the helper asks the in-process AskpassServer.
public sealed class AskpassEndToEndTests : IDisposable
{
    // The test project references Darkraise.Tests.AskpassHost, so the build copies its exe next to the tests.
    private static readonly string HostExe = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.AskpassHost.exe");

    private readonly GitTestEnvironment _environment = new();

    private sealed class ScriptedPrompt(Func<CredentialPrompt, string?> answer) : IGitCredentialPrompt
    {
        public ConcurrentQueue<CredentialPrompt> Received { get; } = new();

        public Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken)
        {
            Received.Enqueue(prompt);
            return Task.FromResult(answer(prompt));
        }
    }

    private static string? Alice(CredentialPrompt prompt, string password) =>
        prompt.Kind switch
        {
            CredentialPromptKind.Username => "alice",
            CredentialPromptKind.Password => password,
            _ => null,
        };

    // served/repo.git holds one commit on main, prepared for dumb HTTP.
    private async Task<(BasicAuthGitServer Server, string Sha)> ServeAsync()
    {
        var bare = await _environment.InitRepositoryAsync(Path.Combine("served", "repo.git"), "--bare");
        var seed = await _environment.InitRepositoryAsync("seed");
        var sha = await _environment.CommitFileAsync(seed, "a.txt", "a\n", "served commit");
        await _environment.GitAsync(seed, "push", "-q", bare, "main");
        await _environment.GitAsync(bare, "update-server-info");
        return (new BasicAuthGitServer(Path.Combine(_environment.Root, "served"), "alice", "s3cret"), sha);
    }

    private GitRunner BridgedRunner(AskpassServer askpass) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                AskpassExecutable = HostExe,
                AskpassPipeName = askpass.PipeName,
            }
        );

    [Fact]
    public async Task Git_prompts_through_the_bridge_and_authenticates()
    {
        var (server, sha) = await ServeAsync();
        await using var _ = server;
        var prompt = new ScriptedPrompt(request => Alice(request, "s3cret"));
        await using var askpass = new AskpassServer(prompt);
        askpass.Start();

        var result = await BridgedRunner(askpass)
            .RunAsync(new GitInvocation(_environment.Root, ["ls-remote", server.Url("repo.git")]) { OperationId = "op-e2e" });

        Assert.True(result.Success, result.StandardError);
        Assert.Contains($"{sha}\trefs/heads/main", result.OutputText);
        Assert.Equal(
            new[] { CredentialPromptKind.Username, CredentialPromptKind.Password },
            prompt.Received.Select(received => received.Kind)
        );
        Assert.All(prompt.Received, received => Assert.Equal("op-e2e", received.OperationId));
        Assert.True(server.AuthorizedRequests > 0);
    }

    [Fact]
    public async Task A_fetch_through_the_bridge_downloads_the_commit()
    {
        var (server, sha) = await ServeAsync();
        await using var _ = server;
        await using var askpass = new AskpassServer(new ScriptedPrompt(request => Alice(request, "s3cret")));
        askpass.Start();
        var runner = BridgedRunner(askpass);
        var local = await _environment.InitRepositoryAsync("local");
        await _environment.GitAsync(local, "remote", "add", "origin", server.Url("repo.git"));
        var open = await RepositoryLocator.OpenAsync(runner, local);
        Assert.True(open.Success, open.Message);

        var result = await GitRemoteOperations.FetchAsync(runner, open.Layout, new FetchRequest { Remote = "origin" });

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(sha, await _environment.GitAsync(local, "rev-parse", "origin/main"));
    }

    [Fact]
    public async Task A_wrong_password_and_a_cancelled_prompt_are_authentication_failures()
    {
        var (server, _) = await ServeAsync();
        await using var __ = server;
        await using var wrong = new AskpassServer(new ScriptedPrompt(request => Alice(request, "wrong")));
        await using var cancelled = new AskpassServer(new ScriptedPrompt(_ => null));
        wrong.Start();
        cancelled.Start();
        var invocation = new GitInvocation(_environment.Root, ["ls-remote", server.Url("repo.git")]);

        var rejected = GitOperationResult.From(await BridgedRunner(wrong).RunAsync(invocation));
        var abandoned = GitOperationResult.From(await BridgedRunner(cancelled).RunAsync(invocation));
        var unbridged = GitOperationResult.From(await _environment.Runner.RunAsync(invocation));

        Assert.Equal(GitErrorKind.AuthenticationFailed, rejected.Error);
        Assert.Contains("Authentication failed", rejected.Run.StandardError);
        Assert.Equal(GitErrorKind.AuthenticationFailed, abandoned.Error);
        Assert.Equal(GitErrorKind.AuthenticationFailed, unbridged.Error);
        Assert.Contains("terminal prompts disabled", unbridged.Run.StandardError);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.AskpassEndToEndTests`
Expected: build fails with CS0246 (`BasicAuthGitServer` could not be found).

- [ ] **Step 3: Write the HTTP server**

Create `tests/Darkraise.Tests/Git/BasicAuthGitServer.cs`:

```csharp
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Tests.Git;

// Serves the files under a root over git's dumb HTTP protocol, demanding Basic authentication on every request.
// One request per connection; git copes with "Connection: close".
internal sealed class BasicAuthGitServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly string _root;
    private readonly string _expected;
    private readonly Task _loop;
    private int _authorized;

    public BasicAuthGitServer(string root, string user, string password)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        _expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    public int AuthorizedRequests => Volatile.Read(ref _authorized);

    public string Url(string relativePath) => $"http://127.0.0.1:{Port}/{relativePath}";

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _loop;
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception exception)
                when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var lines = (await ReadHeaderAsync(stream)).Split("\r\n");
                var target = lines[0].Split(' ')[1];
                var authorization = lines
                    .Skip(1)
                    .FirstOrDefault(line => line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                    ?["Authorization:".Length..].Trim();
                if (authorization != _expected)
                {
                    await RespondAsync(stream, "401 Unauthorized", "WWW-Authenticate: Basic realm=\"darkraise\"\r\n", []);
                    return;
                }

                Interlocked.Increment(ref _authorized);
                var file = Path.GetFullPath(Path.Combine(_root, Uri.UnescapeDataString(target.Split('?')[0]).TrimStart('/')));
                if (!file.StartsWith(_root, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                {
                    await RespondAsync(stream, "404 Not Found", "", []);
                    return;
                }
                await RespondAsync(stream, "200 OK", "", await File.ReadAllBytesAsync(file));
            }
            catch (Exception exception) when (exception is IOException or SocketException or IndexOutOfRangeException)
            {
                // A client that hung up or sent something that is not HTTP.
            }
        }
    }

    private static async Task<string> ReadHeaderAsync(NetworkStream stream)
    {
        var header = new List<byte>();
        var one = new byte[1];
        while (header.Count < 65536 && await stream.ReadAsync(one) == 1)
        {
            header.Add(one[0]);
            if (header.Count >= 4 && header[^4] == '\r' && header[^3] == '\n' && header[^2] == '\r' && header[^1] == '\n')
                break;
        }
        return Encoding.ASCII.GetString(header.ToArray());
    }

    private static async Task RespondAsync(NetworkStream stream, string status, string extraHeaders, byte[] body)
    {
        var head =
            $"HTTP/1.1 {status}\r\n{extraHeaders}Content-Type: application/octet-stream\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.AskpassEndToEndTests`
Expected: PASS, 3 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/BasicAuthGitServer.cs tests/Darkraise.Tests/Git/AskpassEndToEndTests.cs
git add tests/Darkraise.Tests/Git/BasicAuthGitServer.cs tests/Darkraise.Tests/Git/AskpassEndToEndTests.cs
git commit -m "test(git): prove the askpass bridge with real git"
```

---

### Task 18: Write queue

**Files:**
- Create: `src/Darkraise/Git/Writing/GitWriteQueue.cs`
- Test: `tests/Darkraise.Tests/Git/GitWriteQueueTests.cs`

**Interfaces:**
- Consumes: F0's `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment` (Contracts)
- Produces: `GitWriteQueue` (Contracts, Task 18), used by Task 19

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 3 = 5

Risk 3 (concurrency). The queue is a `SemaphoreSlim(1, 1)` per common dir: its `WaitAsync` waiters are released first in, first out, a cancelled `WaitAsync` leaves the queue without taking the slot, and `Release` sits in a `finally` so a failing or cancelled operation frees it. The tests use their own made-up common-dir paths, because the registry lives for the whole test process.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitWriteQueueTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Writing;

namespace Darkraise.Tests.Git;

public sealed class GitWriteQueueTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    // The queue registry is process-wide, so every test uses its own made-up common dir.
    private static RepositoryLayout Layout(string? commonDir = null)
    {
        commonDir ??= Path.Combine(Path.GetTempPath(), "darkraise-queue-tests", Guid.NewGuid().ToString("N"), ".git");
        return new RepositoryLayout(
            Path.GetDirectoryName(commonDir),
            commonDir,
            commonDir,
            false,
            false,
            false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );
    }

    [Fact]
    public void One_queue_serves_every_spelling_of_a_common_dir()
    {
        var layout = Layout();
        var shouted = Layout(layout.CommonDir.ToUpperInvariant() + Path.DirectorySeparatorChar);

        Assert.Same(GitWriteQueue.For(layout), GitWriteQueue.For(shouted));
        Assert.NotSame(GitWriteQueue.For(layout), GitWriteQueue.For(Layout()));
        Assert.Throws<ArgumentNullException>(() => GitWriteQueue.For(null!));
    }

    [Fact]
    public async Task A_linked_worktree_shares_the_queue_of_its_main_worktree()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");
        await environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var linked = Path.Combine(environment.Root, "linked");
        await environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);

        var main = await RepositoryLocator.OpenAsync(environment.Runner, repository);
        var worktree = await RepositoryLocator.OpenAsync(environment.Runner, linked);

        Assert.Same(GitWriteQueue.For(main.Layout!), GitWriteQueue.For(worktree.Layout!));
    }

    [Fact]
    public async Task Operations_never_overlap()
    {
        var queue = GitWriteQueue.For(Layout());
        var active = 0;
        var maximum = 0;

        var runs = Enumerable
            .Range(0, 20)
            .Select(i =>
                queue.RunAsync(async _ =>
                {
                    var now = Interlocked.Increment(ref active);
                    InterlockedMax(ref maximum, now);
                    await Task.Delay(5);
                    Interlocked.Decrement(ref active);
                    return i;
                })
            )
            .ToArray();
        var results = await Task.WhenAll(runs).WaitAsync(Wait);

        Assert.Equal(1, maximum);
        Assert.Equal(Enumerable.Range(0, 20), results);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (
            (current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current
        ) { }
    }

    [Fact]
    public async Task Operations_start_in_the_order_they_were_queued()
    {
        var queue = GitWriteQueue.For(Layout());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = queue.RunAsync(async _ =>
        {
            await release.Task;
            return 0;
        });
        var order = new List<int>();
        var queued = Enumerable
            .Range(1, 5)
            .Select(i =>
                queue.RunAsync(_ =>
                {
                    lock (order)
                        order.Add(i);
                    return Task.FromResult(i);
                })
            )
            .ToArray();

        release.SetResult();
        await Task.WhenAll([first, .. queued]).WaitAsync(Wait);

        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, order);
    }

    [Fact]
    public async Task A_cancelled_waiter_leaves_the_queue_without_running()
    {
        var queue = GitWriteQueue.For(Layout());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = queue.RunAsync(async _ =>
        {
            await release.Task;
            return "first";
        });
        using var cancellation = new CancellationTokenSource();
        var ranCancelled = false;
        var cancelled = queue.RunAsync(
            _ =>
            {
                ranCancelled = true;
                return Task.FromResult("cancelled");
            },
            cancellation.Token
        );
        var third = queue.RunAsync(_ => Task.FromResult("third"));

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Wait));
        Assert.False(third.IsCompleted);
        release.SetResult();

        Assert.Equal("first", await first.WaitAsync(Wait));
        Assert.Equal("third", await third.WaitAsync(Wait));
        Assert.False(ranCancelled);
    }

    [Fact]
    public async Task A_failing_or_cancelled_operation_frees_the_queue()
    {
        var queue = GitWriteQueue.For(Layout());
        using var cancellation = new CancellationTokenSource();

        var failing = queue.RunAsync<int>(_ => throw new InvalidOperationException("write failed"));
        var running = queue.RunAsync(
            async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return 1;
            },
            cancellation.Token
        );
        var next = queue.RunAsync(_ => Task.FromResult(2));
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.WaitAsync(Wait));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Wait));
        Assert.Equal(2, await next.WaitAsync(Wait));
        await Assert.ThrowsAsync<ArgumentNullException>(() => queue.RunAsync<int>(null!));
    }

    [Fact]
    public async Task Different_repositories_write_in_parallel()
    {
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        async Task<bool> WaitForTheOther(CancellationToken _)
        {
            if (Interlocked.Increment(ref started) == 2)
                both.SetResult();
            await both.Task.WaitAsync(Wait);
            return true;
        }

        var results = await Task.WhenAll(
            GitWriteQueue.For(Layout()).RunAsync(WaitForTheOther),
            GitWriteQueue.For(Layout()).RunAsync(WaitForTheOther)
        );

        Assert.Equal(new[] { true, true }, results);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitWriteQueueTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Writing` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Writing/GitWriteQueue.cs`:

```csharp
using System.Collections.Concurrent;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Writing;

// One queue per common dir: worktrees of one repository share refs, packs and config, so their writes run one at
// a time even though each has its own index.lock (spec 6.2). Operations start in the order they were queued.
// Not reentrant: an operation that queues another on the same repository and awaits it never finishes.
public sealed class GitWriteQueue
{
    private static readonly ConcurrentDictionary<string, GitWriteQueue> Queues = new(StringComparer.OrdinalIgnoreCase);

    // SemaphoreSlim releases waiting WaitAsync callers first in, first out.
    private readonly SemaphoreSlim _gate = new(1, 1);

    private GitWriteQueue() { }

    public static GitWriteQueue For(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(layout.CommonDir));
        return Queues.GetOrAdd(key, static _ => new GitWriteQueue());
    }

    // A token cancelled while the operation waits removes it from the queue without running it; once running,
    // the operation receives the token and the next one starts when it finishes, whatever its outcome.
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await operation(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}
```

- [ ] **Step 4: Run the test to verify it passes, three times**

Run this three times: `tools/test.sh Darkraise.Tests.Git.GitWriteQueueTests`
Expected: PASS, 7 tests, every time.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Writing/GitWriteQueue.cs tests/Darkraise.Tests/Git/GitWriteQueueTests.cs
git add src/Darkraise/Git/Writing tests/Darkraise.Tests/Git/GitWriteQueueTests.cs
git commit -m "feat(git): serialise writes per repository"
```

---

### Task 19: Queued writes under watcher suppression

**Files:**
- Test: `tests/Darkraise.Tests/Git/GitWriteSuppressionTests.cs`

**Interfaces:**
- Consumes: `GitWriteQueue` (Task 18); `GitStaging.StageAsync` (Task 10); F3's `RepositoryWatcher`, `RepositoryWatcherOptions`, `RepositoryChangeKind` (Contracts)
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Executor:** codex gpt-6-sol / low
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 0 = 2

This pins the composition Sourced plan A3's `RunWriteAsync` builds (program contracts 4.1): a write runs inside `GitWriteQueue.RunAsync` and inside `RepositoryWatcher.SuppressDuringWrite()`, and the watcher then reports exactly one `Full` change instead of the index churn. It passes against Tasks 10 and 18 and F3's watcher as written.

- [ ] **Step 1: Write the test**

Create `tests/Darkraise.Tests/Git/GitWriteSuppressionTests.cs`:

```csharp
using System.Threading.Channels;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;
using Darkraise.Git.Watching;
using Darkraise.Git.Writing;

namespace Darkraise.Tests.Git;

public sealed class GitWriteSuppressionTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static async Task<(RepositoryChangeKind Kinds, int Count)> CollectAsync(
        ChannelReader<RepositoryChangeKind> events,
        TimeSpan period
    )
    {
        var kinds = RepositoryChangeKind.None;
        var count = 0;
        using var cancellation = new CancellationTokenSource(period);
        try
        {
            while (true)
            {
                kinds |= await events.ReadAsync(cancellation.Token);
                count++;
            }
        }
        catch (OperationCanceledException) { }
        return (kinds, count);
    }

    [Fact]
    public async Task A_queued_write_under_suppression_ends_in_one_full_refresh()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "changed\n");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var layout = open.Layout;
        using var watcher = new RepositoryWatcher(
            layout,
            new RepositoryWatcherOptions { Debounce = TimeSpan.FromMilliseconds(150) }
        );
        var events = Channel.CreateUnbounded<RepositoryChangeKind>();
        watcher.Changed += (_, e) => events.Writer.TryWrite(e.Kinds);
        watcher.Start();

        var result = await GitWriteQueue
            .For(layout)
            .RunAsync(async token =>
            {
                using (watcher.SuppressDuringWrite())
                {
                    var staged = await GitStaging.StageAsync(_environment.Runner, layout, ["a.txt"], token);
                    var during = await CollectAsync(events.Reader, TimeSpan.FromSeconds(1));
                    return (staged, during);
                }
            });
        var after = await CollectAsync(events.Reader, TimeSpan.FromSeconds(1.5));

        Assert.True(result.staged.Success, result.staged.Run.StandardError);
        Assert.Equal((RepositoryChangeKind.None, 0), result.during);
        Assert.Equal((RepositoryChangeKind.Full, 1), after);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run it three times**

Run this three times: `tools/test.sh Darkraise.Tests.Git.GitWriteSuppressionTests`
Expected: PASS, 1 test, every time.

- [ ] **Step 3: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/GitWriteSuppressionTests.cs
git add tests/Darkraise.Tests/Git/GitWriteSuppressionTests.cs
git commit -m "test(git): suppress the watcher during queued writes"
```

---

### Task 20: Abort an operation in progress

**Files:**
- Create: `src/Darkraise/Git/State/GitOperationControl.cs`
- Test: `tests/Darkraise.Tests/Git/GitOperationControlTests.cs`

**Interfaces:**
- Consumes: `GitOperationResult`, `GitErrorKind` (Task 5); F3's `OperationKind`, `OperationStateReader`; F0's `GitRunner`, `GitInvocation`, `RepositoryLayout`, `RepositoryLocator`, `GitTestEnvironment` (Contracts)
- Produces: `GitOperationControl` (Contracts, Task 20), the v0.3 banner's Abort

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2: aborting throws away the work done inside the operation (resolved conflicts), as git's own `--abort` does; the host confirms first. Each test stops a real operation on a conflict (merge, rebase with both backends, a cherry-pick sequence, revert) or starts a bisect, aborts it, and checks that `OperationStateReader` reports nothing, and that the branch, HEAD and a clean work tree are back.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitOperationControlTests.cs`:

```csharp
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

// Each test stops a real operation on a conflict, aborts it, and checks the repository is back where it started.
public sealed class GitOperationControlTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // A command expected to stop on a conflict exits non-zero, so it bypasses GitAsync's exit check.
    private async Task ExpectStopAsync(string repository, params string[] arguments)
    {
        var result = await _environment.Runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
        Assert.NotEqual(0, result.ExitCode);
    }

    // main: base - main 1 - main 2 (both rewrite f.txt); topic: base - topic 1 (rewrites f.txt) - topic 2.
    private async Task<(string Repository, Dictionary<string, string> Commits)> BuildDivergedAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commits = new Dictionary<string, string>
        {
            ["base"] = await _environment.CommitFileAsync(repository, "f.txt", "base\n", "base"),
        };
        await _environment.GitAsync(repository, "branch", "topic");
        commits["main 1"] = await _environment.CommitFileAsync(repository, "f.txt", "main 1\n", "main 1");
        commits["main 2"] = await _environment.CommitFileAsync(repository, "f.txt", "main 2\n", "main 2");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        commits["topic 1"] = await _environment.CommitFileAsync(repository, "f.txt", "topic\n", "topic 1");
        commits["topic 2"] = await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic 2");
        return (repository, commits);
    }

    private async Task AbortsBackToAsync(string repository, OperationKind kind, string branch, string head)
    {
        var layout = await LayoutAsync(repository);
        Assert.Equal(kind, OperationStateReader.Read(layout).Kind);

        var result = await GitOperationControl.AbortAsync(_environment.Runner, layout, kind);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(branch, await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
        Assert.Equal("", await _environment.GitAsync(repository, "status", "--porcelain"));
    }

    [Fact]
    public async Task A_conflicted_merge_is_aborted()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "merge", "topic");

        await AbortsBackToAsync(repository, OperationKind.Merge, "main", commits["main 2"]);
    }

    [Theory]
    [InlineData("--merge")]
    [InlineData("--apply")]
    public async Task A_stopped_rebase_is_aborted_with_either_backend(string backend)
    {
        var (repository, commits) = await BuildDivergedAsync();
        await ExpectStopAsync(repository, "rebase", backend, "main");

        await AbortsBackToAsync(repository, OperationKind.Rebase, "topic", commits["topic 2"]);
    }

    [Fact]
    public async Task A_stopped_cherry_pick_sequence_is_aborted()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "cherry-pick", commits["topic 1"], commits["topic 2"]);

        await AbortsBackToAsync(repository, OperationKind.CherryPick, "main", commits["main 2"]);
    }

    [Fact]
    public async Task A_conflicted_revert_is_aborted()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "revert", "--no-edit", commits["main 1"]);

        await AbortsBackToAsync(repository, OperationKind.Revert, "main", commits["main 2"]);
    }

    [Fact]
    public async Task A_bisect_session_is_reset_to_where_it_started()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "bisect", "start");
        await _environment.GitAsync(repository, "bisect", "bad");
        await _environment.GitAsync(repository, "bisect", "good", commits["base"]);

        await AbortsBackToAsync(repository, OperationKind.Bisect, "main", commits["main 2"]);
    }

    [Fact]
    public async Task Aborting_with_nothing_in_progress_fails_and_none_is_rejected()
    {
        var (repository, _) = await BuildDivergedAsync();
        var layout = await LayoutAsync(repository);

        var result = await GitOperationControl.AbortAsync(_environment.Runner, layout, OperationKind.Merge);

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("There is no merge to abort", result.Run.StandardError);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            GitOperationControl.AbortAsync(_environment.Runner, layout, OperationKind.None)
        );
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitOperationControlTests`
Expected: build fails with CS0103 (`GitOperationControl` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/State/GitOperationControl.cs`:

```csharp
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.State;

// Ends the operation OperationStateReader reports, restoring the branch and work tree from before it started.
public static class GitOperationControl
{
    public static async Task<GitOperationResult> AbortAsync(
        GitRunner runner,
        RepositoryLayout layout,
        OperationKind kind,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        string[] arguments = kind switch
        {
            OperationKind.Merge => ["merge", "--abort"],
            OperationKind.Rebase => ["rebase", "--abort"],
            OperationKind.CherryPick => ["cherry-pick", "--abort"],
            OperationKind.Revert => ["revert", "--abort"],
            OperationKind.Bisect => ["bisect", "reset"],
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "There is no operation to abort."),
        };
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false }, cancellationToken)
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitOperationControlTests`
Expected: PASS, 7 tests (2 theory rows, 5 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/State/GitOperationControl.cs tests/Darkraise.Tests/Git/GitOperationControlTests.cs
git add src/Darkraise/Git/State/GitOperationControl.cs tests/Darkraise.Tests/Git/GitOperationControlTests.cs
git commit -m "feat(git): abort a merge, rebase or bisect"
```

---

### Task 21: Documentation and final verification

**Files:**
- Modify: `CLAUDE.md` (the `Namespaces:` line of the `### Git Utilities` section and the `` `Git` (...) `` entry of the `## Namespace Conventions` paragraph, both as plans F0 to F3 left them)

**Interfaces:**
- Consumes: every earlier task; the baseline logs from Task 1
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Add the new namespaces to CLAUDE.md**

Plans F1 to F3 also edit these two places, so append to whatever list is there instead of replacing fixed text. Run from the framework root:

```bash
python - <<'EOF'
import re
path = "CLAUDE.md"
text = open(path, encoding="utf-8").read()
added = ", `.Status`, `.Staging`, `.Commits`, `.Remotes`, `.Credentials`, `.Errors`, `.Writing`"
utilities = re.compile(r"(Namespaces: `Darkraise\.Git\.Execution`(?:, `\.[A-Za-z]+`)*)\.")
conventions = re.compile(r"(`Git` \(`\.Execution`(?:, `\.[A-Za-z]+`)*)\)")
if len(utilities.findall(text)) != 1 or len(conventions.findall(text)) != 1:
    raise SystemExit("STOP: CLAUDE.md does not hold exactly one of each namespace list")
text = utilities.sub(lambda m: m.group(1) + added + ".", text)
text = conventions.sub(lambda m: m.group(1) + added + ")", text)
open(path, "w", encoding="utf-8", newline="\n").write(text)
print("UPDATED")
EOF
grep -n '`.Writing`' CLAUDE.md
```

Expected: `UPDATED`, then two lines: the `Namespaces:` line of `### Git Utilities` and the `## Namespace Conventions` line, each now ending its list with `` `.Status`, `.Staging`, `.Commits`, `.Remotes`, `.Credentials`, `.Errors`, `.Writing` ``. A `STOP:` line means plans F0 to F3 left different text: stop and report it.

Then, in `CLAUDE.md`'s `### Git Utilities` section, add this paragraph directly after the paragraph that starts with `Browsing readers are static classes` (plan F3's; if it is missing, directly after the paragraph that starts with `Namespaces: \`Darkraise.Git.Execution\``):

```markdown
Writes return `GitOperationResult` (`Run` plus a `GitErrorKind` from `GitErrorClassifier`): `GitStaging` (paths,
`ApplyPatchAsync` with a `PartialPatchBuilder` patch for hunks and lines, `CreateSnapshotAsync` for discard
backups), `GitCommits` (message through `-F -`), `GitRemoteOperations` (fetch, pull `--ff-only` by default, push,
with `IProgress<GitProgress>`). `GitStatus` reads porcelain v2; `GitDiff.ReadWorkTreeAsync`/`ReadUntrackedAsync`
read local changes. Pass long path lists through `PathspecArguments`. Run a host's writes through
`GitWriteQueue.For(layout)` inside `RepositoryWatcher.SuppressDuringWrite()`; `GitOperationControl.AbortAsync` ends the operation `OperationStateReader` reports. A host that wants in-app credential
prompts runs an `AskpassServer`, sets `GitRunnerOptions.AskpassExecutable` to its own exe and `AskpassPipeName` to
the server's pipe, and returns `AskpassClient.Run(args)` from `Main` when `AskpassClient.IsHelperInvocation()`;
`GitRunnerOptions.Observer` sees every run for a command log.
```

- [ ] **Step 2: Confirm no IL or AOT warnings were introduced**

Run: `tools/build.sh --warnings src/Darkraise/Darkraise.csproj`
Expected: build succeeds; no listed warning names a file under `src/Darkraise/Git/Status/`, `Staging/`, `Commits/`, `Remotes/`, `Credentials/`, `Errors/`, `Writing/`, `src/Darkraise/Git/Execution/`, `src/Darkraise/Git/State/GitOperationControl.cs` or `src/Darkraise/Git/Diff/GitDiff.cs`.

- [ ] **Step 3: Run the Git tests**

Run: `tools/test.sh Darkraise.Tests.Git`
Expected: 0 failed. The `Passed:` count is the count recorded in Task 1's `baseline-git.log` plus 203 (4 + 8 + 3 + 5 + 34 + 11 + 14 + 10 + 21 + 10 + 19 + 10 + 13 + 11 + 10 + 2 + 3 + 7 + 1 + 7 for Tasks 1-20).

- [ ] **Step 4: Run the full suite and compare with the baseline**

First run the suite as a background task and wait for its completion notification before going on:

```bash
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-commit-loop-v0.3/final-test.log 2>&1
```

Then confirm the run completed, and only then compare failures with the baseline:

```bash
W=.superpowers/sdd/2026-10-05-darkraise-git-commit-loop-v0.3
sed -n '/^--- build errors/,/^--- failed tests/p' $W/final-test.log
grep -E "^(  Total tests|Passed!|Failed!|Test summary|TIMED OUT|exit [0-9]+)" $W/final-test.log
grep -E "^\s*Failed " $W/baseline-test.log | sed -E 's/ \[[^]]*\]$//' | sort -u > $W/baseline-failed.txt
grep -E "^\s*Failed " $W/final-test.log | sed -E 's/ \[[^]]*\]$//' | sort -u > $W/final-failed.txt
wc -l < $W/final-failed.txt
comm -13 $W/baseline-failed.txt $W/final-failed.txt
```

Expected: the build-errors block holds only its two heading lines; the summary grep shows a `Passed!` or `Failed!` totals line, an `exit` line, and no `TIMED OUT`. A missing totals line, a `TIMED OUT`, or a build error means the run did not complete: stop and report it, because an empty comparison then proves nothing. `tools/test.sh` lists at most 100 failed tests, so if `wc -l` prints 100 or more, stop and report. Otherwise the `comm` output (failures that are new since Task 1's baseline) must be empty. A failure in both logs is pre-existing: list it in your report, do not fix it here. Any new failure is a defect in this branch: stop and report it.

- [ ] **Step 5: Confirm nothing you started is still running**

Run: `pwsh -NoProfile -File tools/orphans.ps1`
Expected: no `testhost`, `dotnet` build node, `Darkraise.Tests.AskpassHost` or `git` process that this plan's runs started. Stop any that are yours with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`; never kill a process you did not start.

- [ ] **Step 6: Commit**

```bash
git add CLAUDE.md
git commit -m "docs(git): document the v0.3 commit loop"
```
