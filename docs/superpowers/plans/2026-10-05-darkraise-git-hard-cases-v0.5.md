# Darkraise.Git Hard Cases v0.5 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add the engine side of the Sourced v0.5 hard cases: an editor bridge so git's to-do lists and commit messages are edited in the host, the interactive rebase to-do model and its start command, conflict listing, three-way documents and resolution, bisect, and reflog-based undo.

**Architecture:** The editor bridge mirrors F4's askpass bridge but is opt-in per git run: for a `GitInvocation` with `UseEditor`, `GitEnvironment` points `GIT_EDITOR` and `GIT_SEQUENCE_EDITOR` at the host's own executable (shell-quoted, because git runs editors through `sh`, followed by a `--darkraise-editor` marker); every other run keeps F0's accepting `true` editor. The host's `Main` hands that invocation to `EditorClient`, which asks the host's in-process `EditorServer` over a named pipe, which calls the host's `IGitEditor`. `RebaseTodo` parses and formats the to-do list git writes; `GitInteractiveRebase.StartAsync` and `ContinueAsync` run `rebase` through that bridge. `GitConflicts` lists unmerged paths from F4's `GitStatus`, reads index stages, builds a `ConflictDocument` from `git merge-file --diff3` output, and resolves a path by content or by side. `GitBisect` wraps `git bisect`; `GitUndo` derives undo entries by walking the HEAD reflog (F5's `GitReflog`) and restores them with `reset --keep`, `switch` or `branch --force`, only while the ref is still where the step left it. Everything lives in core `Darkraise` under `src/Darkraise/Git/`, BCL only.

**Tech Stack:** .NET 10 (`net10.0`; tests `net10.0-windows`), C# latest, xUnit 2.9 (`tests/Darkraise.Tests`), `System.IO.Pipes` named pipes, `[GeneratedRegex]`, Git for Windows 2.40+ (2.53.0 on the development machine).

**Spec:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md`

**Execution:** subagent — `claude --model sonnet --effort high` — darkraise-framework's CLAUDE.md standing rule: "Plans are executed subagent-driven"; four tasks are heavy (Tasks 3, 5, 11 and 14: the shared `GitInvocation` record, the cross-process editor server, and the two tasks that overwrite or delete work-tree files and move branches) and nine carry Codex executor lines.

**Program:** `../sourced/docs/superpowers/specs/2026-10-05-sourced-product-design.md` — sub-project 1 of 3 — next: Sourced app
**Plan review:** 2026-10-06 — dr-superpowers:judge-opus — executability 17 / coherence 17 / coverage 17 / assumptions 14 (round 1; Codex off for quota; Important findings fixed after the round)

> **External executors:** codex

## Global Constraints

- Work happens in `D:\Repositories\Personal\darkraise-framework` on branch `feat/git-hard-cases-v0.5`, created in place from `master` after plans F0 (`feat/git-engine-v0.1a`), F1 (`feat/git-objects-v0.1b`), F2 (`feat/git-history-v0.1b`), F3 (`feat/git-browse-v0.2`), F4 (`feat/git-commit-loop-v0.3`) and F5 (`feat/git-branching-v0.4`) have been merged (no worktree: `darkraise-modder` and Sourced reference this repo by relative project path).
- Core `Darkraise` targets `net10.0`, uses only the .NET BCL, and has `IsAotCompatible=true`: no new `PackageReference` in `src/Darkraise`, no reflection, no `dynamic`; regular expressions use `[GeneratedRegex]`.
- New engine code lives under `src/Darkraise/Git/<Folder>/` with namespace `Darkraise.Git.<Folder>`: this plan adds `Editing`, `Rebase`, `Conflicts`, `Bisect` and `Undo`, modifies four F0/F4 files in `Execution` (`GitRunnerOptions`, `GitEnvironment`, `GitInvocation`, one line of `GitRunner`) and F4's test host `tests/Darkraise.Tests.AskpassHost/Program.cs`, and changes no F5 file.
- File-scoped namespaces, nullable enabled, `ArgumentNullException.ThrowIfNull` on public entry points, `CancellationToken cancellationToken = default` as the last parameter, `Async` suffix, `ConfigureAwait(false)` on every await in library code.
- No XML doc comments are required (CS1591 is suppressed). Add a code comment only when the reason is non-obvious.
- Git minimum version at runtime: 2.40. The test suite needs git 2.45+ (`GitTestEnvironment` checks this). The development machine has 2.53.0.
- Tests: `tests/Darkraise.Tests/Git/`, namespace `Darkraise.Tests.Git`, xUnit 2.9 (`[Fact]`, `[Theory]`). Git tests run real git through `GitTestEnvironment`'s isolated runner and never read the owner's global or system git config; no test opens a window or contacts the network. A test that starts a process waits for it with a timeout.
- Run tests with `tools/test.sh <filter>` (the filter becomes `FullyQualifiedName~<filter>`). Build with `tools/build.sh --warnings <project>` (without `--warnings` the script hides warning text).
- Format every changed `.cs` file with `csharpier format <files>` before committing (the standalone CLI, not `dotnet csharpier`).
- Commits: `<type>(<scope>): <subject>`, imperative, ≤50 characters, local only. Never push.
- `docs/superpowers/` is git-ignored: this plan file is tracked because it was force-added; `.superpowers/` holds run logs.

## Contracts

All paths are relative to the darkraise-framework root. Program-contract names (`docs/superpowers/specs/2026-10-05-sourced-program-contracts.md` in the Sourced repository, section 3 "F6") are reproduced exactly; members marked *(plan addition)* are additive public members the program contracts do not list.

**Consumed from plan F0** (on `master` before Task 1)
- `Darkraise.Git.Execution`: `GitInvocation(string WorkingDirectory, IReadOnlyList<string> Arguments) { bool IsRead = true; ReadOnlyMemory<byte>? StandardInput; string? OperationId; }`; `GitRunResult(IReadOnlyList<string> Arguments, int ExitCode, byte[] StandardOutput, string StandardError, TimeSpan Duration) { string OperationId; bool Success; string OutputText; }`; `GitCommandException(GitRunResult)`; `GitRunner { GitExecutable Git; GitRunnerOptions Options; Task<GitRunResult> RunAsync(GitInvocation, CancellationToken); }`; `GitEnvironment.AskpassPipeVariable = "DARKRAISE_ASKPASS_PIPE"`, `GitEnvironment.OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID"`, `internal static void Apply(IDictionary<string, string?> environment, GitRunnerOptions options, bool isRead, string operationId)` — which sets `GIT_EDITOR=true` and `GIT_SEQUENCE_EDITOR=true` (Task 2 quotes the lines it changes); `GitRunner` calls it once, in F4's `StartCore` (Task 3 quotes that line).
- `Darkraise.Git.Layout`: `RepositoryLayout(string? WorkTree, string GitDir, string CommonDir, ...) { string CommandDirectory; }`; `RepositoryLocator.OpenAsync(GitRunner, string path, CancellationToken)` → `RepositoryOpenResult { RepositoryLayout? Layout; bool Success; string? Message; }`.
- `Darkraise.Git.Refs`: `RefStore.ReadAsync(GitRunner, RepositoryLayout, CancellationToken)` → `RefSnapshot(HeadState Head, IReadOnlyList<GitRef> Refs)`; `HeadState(string? Sha, string? Branch, bool IsDetached) { bool IsUnborn; }` (`Branch` is the short name); `GitRef { string Name; }` (full name, `refs/heads/main`).
- `tests/Darkraise.Tests/Git/GitTestEnvironment.cs`: `GitTestEnvironment { string Root; string Home; GitRunner Runner; string CreateDirectory(string); Task<string> GitAsync(string workingDirectory, params string[] arguments); Task<string> InitRepositoryAsync(string name, params string[] initArguments); Task<string> CommitFileAsync(string repository, string relativePath, string content, string message, params string[] commitArguments); internal static void DeleteDirectory(string path); }` — `GitAsync` runs as a write, throws `InvalidOperationException` with stderr on failure and returns stdout without trailing newlines; `CommitFileAsync` stages only `relativePath` and returns the new HEAD SHA; repositories start on `main` with `core.autocrlf=false`. This plan does not modify it.

**Consumed from plan F3** (on `master` before Task 1)
- `Darkraise.Git.State`: `OperationKind { None, Merge, Rebase, CherryPick, Revert, Bisect }`; `OperationState(OperationKind Kind, int? Step, int? Total, string? StoppedAt, string? Onto, string? HeadName)`; `OperationStateReader.Read(RepositoryLayout)` (files only; `Bisect` while `BISECT_LOG`/`BISECT_START` exist; `Rebase` with `Step`/`Total` from `rebase-merge/msgnum`/`end` and the short `HeadName`).
- `Darkraise.Git.Diff`: `TextDecoding { static string Decode(ReadOnlySpan<byte> bytes, string? workingTreeEncoding = null); static bool LooksBinary(ReadOnlySpan<byte> bytes); }` (BOM, else UTF-8 when valid, else the ANSI code page; binary = a NUL in the first 8000 bytes, except UTF-16/32 text with a BOM).

**Consumed from plan F4** (final version, 2026-10-06; on `master` before Task 1)
- `Darkraise.Git.Execution`: `GitRunnerOptions { string? AskpassExecutable; string? AskpassPipeName; GitIsolation? Isolation; IGitRunObserver? Observer; }` (Task 2 quotes the line it inserts after); `GitInvocation` with F4's `string? OperationId { get; init; }` as its last property, and `GitRunner.StartCore`'s call `GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId);` (Task 3 quotes both); `GitIsolation(string HomeDirectory) { IReadOnlyList<string> ExtraConfig; }` (`key=value` pairs passed with `-c` after the isolation defaults, so `core.autocrlf=true` overrides them); `PathspecArguments.Build(IReadOnlyList<string> paths)` → `(IReadOnlyList<string> Arguments, ReadOnlyMemory<byte>? StandardInput)` (one path gives `["--", ":(literal)<path>"]`, no stdin).
- `Darkraise.Git.Errors`: `GitErrorKind { None, AuthenticationFailed, Conflict, ... Unknown }`; `GitOperationResult(GitRunResult Run, GitErrorKind Error) { bool Success; static GitOperationResult From(GitRunResult run); }` — F4 also returns a refusal it decides itself as `new GitOperationResult(new GitRunResult([], 1, [], message, TimeSpan.Zero), GitErrorKind.Unknown)`, and Task 14 does the same.
- `Darkraise.Git.Status`: `FileState` flags (`None`, `Added`, `Deleted`, `Unmerged`, ...); `StatusEntry(string Path, string? OriginalPath, FileState Index, FileState WorkTree, bool IsUntracked, bool IsConflicted, SubmoduleChange Submodule)` — a conflicted entry holds `Unmerged` plus `Added`/`Deleted` for each side's `A`/`D` (ours in `Index`, theirs in `WorkTree`; `U` adds nothing); `StatusOptions { bool IncludeUntracked = true; }`; `GitStatus.ReadAsync(GitRunner, RepositoryLayout, StatusOptions?, CancellationToken)` → `StatusSnapshot(BranchStatus Branch, IReadOnlyList<StatusEntry> Entries)`.
- `Darkraise.Git.Credentials`: `internal static class AskpassProtocol { const byte Answered = 1; const byte Cancelled = 0; static Task WriteStringAsync(Stream, string, CancellationToken); static Task<string> ReadStringAsync(Stream, CancellationToken); }` (little-endian `Int32` byte count + UTF-8; oversized → `InvalidDataException`, short read → `EndOfStreamException`); `AskpassServer`, `AskpassClient { static bool IsHelperInvocation(); static int Run(string[] args); }`, `IGitCredentialPrompt`, `CredentialPrompt`. The editor server below copies `AskpassServer`'s accept loop as F4 left it, including the retry on a failed pipe creation and its `FailInstanceCreationForTest` seam.
- `tests/Darkraise.Tests.AskpassHost/` (an `Exe` the test project references; `Darkraise.Tests.AskpassHost.exe` sits in `AppContext.BaseDirectory`); `Program.cs` as F4 Task 16 wrote it (Task 6 quotes and replaces it).
- `Darkraise.Git.State`: `GitOperationControl.AbortAsync(GitRunner, RepositoryLayout, OperationKind, CancellationToken)` — `bisect reset` for `Bisect`. Not used here; `GitBisect.ResetAsync` is the program contract's own entry point for the same command.

**Consumed from plan F5** (program contract section 3 "F5"; F5's plan was not written when this plan was, so Task 1 pins what this plan relies on)
- `Darkraise.Git.Reflog`: `public sealed record ReflogEntry(string Sha, string PreviousSha, string Selector, string Message, DateTimeOffset When)`; `public static class GitReflog { static Task<IReadOnlyList<ReflogEntry>> ReadAsync(GitRunner runner, RepositoryLayout layout, string reference = "HEAD", int maxCount = 200, CancellationToken cancellationToken = default); }`.
- Interpretation this plan relies on, checked by Task 1's `GitReflogContractTests`: entries come newest first; `Sha` is the value the entry set and `PreviousSha` the value before it (all zeros, or empty, for the entry that created the ref); `Message` is git's reflog message exactly as `%gs` prints it (`reset: moving to HEAD~1`); `reference` accepts `"HEAD"` and a full ref name (`refs/heads/main`); `maxCount` caps the list; `When` is the entry's time. No F5 file is changed.

**`src/Darkraise/Git/Execution/GitRunnerOptions.cs`, `GitEnvironment.cs`** (Task 2; program contract F6)
- `GitRunnerOptions` gains `string? EditorExecutable { get; init; }` and `string? EditorPipeName { get; init; }`.
- `GitEnvironment` gains `public const string EditorPipeVariable = "DARKRAISE_EDITOR_PIPE"`, `public const string EditorArgument = "--darkraise-editor"` and `internal static string EditorCommand(string executable)` → `'<executable>' --darkraise-editor` (single-quoted for `sh`; a `'` inside becomes `'\''`); `Apply` gains a last parameter `bool useEditor = false`, so existing callers compile unchanged.
- Semantics: only when `useEditor` is true **and** `EditorExecutable` is set does `Apply` set both `GIT_EDITOR` and `GIT_SEQUENCE_EDITOR` to `EditorCommand(EditorExecutable)`, and `DARKRAISE_EDITOR_PIPE` to `EditorPipeName` when that is set; otherwise both stay `true` (F0 behaviour) and no pipe variable is set. git runs the command through `sh` and appends the absolute path of the file to edit.

**`src/Darkraise/Git/Execution/GitInvocation.cs`, `GitRunner.cs`** (Task 3; program contract F6)
- `GitInvocation` gains `bool UseEditor { get; init; }` (default false); `GitRunner` passes it to `GitEnvironment.Apply`. A write that does not opt in keeps git's `true` editor, which accepts every message and to-do list unchanged — `merge --continue`, `cherry-pick --continue`, `revert --continue` and `rebase --continue` all complete that way (Assumptions) — so only `GitInteractiveRebase` (Task 8) opts in.

**`src/Darkraise/Git/Editing/EditorRequest.cs`** (Task 4; program contract F6)
- `public enum EditorRequestKind { RebaseTodo, CommitMessage, Other }`; `public sealed record EditorRequest(string OperationId, string FilePath, EditorRequestKind Kind)`; `public interface IGitEditor { Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken); }` — the host edits `FilePath` in place and returns true to let git go on, false to make git abort.
- `internal static class EditorProtocol { static EditorRequestKind Classify(string filePath); }` — by file name, case-insensitive: `git-rebase-todo` → `RebaseTodo`; `COMMIT_EDITMSG`, `MERGE_MSG`, `SQUASH_MSG` → `CommitMessage`; anything else → `Other`.

**`src/Darkraise/Git/Editing/EditorServer.cs`, `EditorClient.cs`** (Task 5; program contract F6)
- `public sealed class EditorServer : IAsyncDisposable { EditorServer(IGitEditor editor, string? pipeName = null); string PipeName; TimeSpan EditTimeout { get; init; } = Timeout.InfiniteTimeSpan (plan addition); void Start(); ValueTask DisposeAsync(); internal void FailInstanceCreationForTest(int count); }` — default pipe name `darkraise-editor-<pid>-<guid>`; current user only; one task per connection; request = operation id then the full file path (AskpassProtocol strings); reply = one status byte (`Answered` when the editor returned true, else `Cancelled`); an edit that is declined, fails, times out or is still open at `DisposeAsync` answers `Cancelled`; `Start` is idempotent and throws `ObjectDisposedException` after disposal.
- `public static class EditorClient { static bool IsHelperInvocation(); static int Run(string[] args); internal static Task<int> RunAsync(string[] args, string? pipeName, string? operationId, TimeSpan connectTimeout); internal static readonly TimeSpan ConnectTimeout = 5 s; }` — `IsHelperInvocation` is true when `DARKRAISE_EDITOR_PIPE` is non-empty **and** the first command-line argument is `--darkraise-editor`; `Run` strips the marker, needs exactly one file argument, sends `DARKRAISE_GIT_OPERATION_ID` and `Path.GetFullPath(file)`, and returns 0 when the host accepted, 1 when it declined, or on a missing pipe, a missing or extra argument, no server, or a protocol error. No response timeout. A host checks `EditorClient.IsHelperInvocation()` before `AskpassClient.IsHelperInvocation()`, because an editor helper also inherits the askpass variables.

**`tests/Darkraise.Tests.AskpassHost/Program.cs`** (Task 6)
- The test host runs `EditorClient.Run(args)` when `EditorClient.IsHelperInvocation()`, else `AskpassClient.Run(args)` when `AskpassClient.IsHelperInvocation()`, else writes to stderr and returns 2. Tasks 6 and 8 use it as `GIT_EDITOR`.

**`src/Darkraise/Git/Rebase/RebaseTodo.cs`** (Task 7; program contract F6)
- `public enum RebaseAction { Pick, Reword, Edit, Squash, Fixup, Drop, Exec, Break, Label, Reset, Merge, UpdateRef }`; `public sealed record RebaseTodoItem(RebaseAction Action, string? Sha, string? Subject, string? Argument)`; `public static class RebaseTodo { static IReadOnlyList<RebaseTodoItem> Parse(string text); static string Format(IReadOnlyList<RebaseTodoItem> items); }`
- Field use: `Sha` is the commit operand (pick, reword, edit, squash, fixup, drop, and merge after `-C`/`-c`); `Subject` is the text after `#` (or after the commit when there is no `#`); `Argument` is `-C`/`-c`/null for fixup, the command for exec, the name for label and update-ref, the label for reset, and for merge the labels prefixed with `-C ` or `-c ` when the line names a commit (`merge -C abc side # x` → `Sha "abc"`, `Argument "-C side"`, `Subject "x"`).
- `Parse` accepts the full and one-letter command names, leading blanks and CRLF; skips blank lines, `noop`, and lines whose first non-blank character is not an ASCII letter or digit (any `core.commentChar`); throws `FormatException("Line <n>: ...")` for an unknown command or a missing operand. `Format` writes one line per item with full names, `" # " + Subject` when there is a subject, `\n` endings; an empty list gives `""` (git then aborts with "nothing to do"; `noop` would drop every commit); a missing operand, a fixup argument other than `-C`/`-c`, or a line break in a field throws `ArgumentException`.

**`src/Darkraise/Git/Rebase/GitInteractiveRebase.cs`** (Task 8; program contract F6)
- `public static class GitInteractiveRebase { static Task<GitOperationResult> StartAsync(GitRunner runner, RepositoryLayout layout, string upstream, bool autoStash, CancellationToken cancellationToken = default); static Task<GitOperationResult> ContinueAsync(GitRunner runner, RepositoryLayout layout, CancellationToken cancellationToken = default); }` — `StartAsync` runs `rebase --interactive --autostash|--no-autostash --end-of-options <upstream>` and `ContinueAsync` runs `rebase --continue`, both as writes with `UseEditor = true`, so a reword or squash after a stop still reaches the host; both throw `InvalidOperationException` when `runner.Options.EditorExecutable` is null. A declined to-do list fails with "there was a problem with the editor" and an emptied one with "nothing to do" (`Unknown`), both before anything changes; `edit`/`break` succeed with the rebase in progress; a conflict is `GitErrorKind.Conflict` with the rebase in progress.

**`src/Darkraise/Git/Conflicts/ConflictModel.cs`, `ConflictDocumentBuilder.cs`** (Task 9; program contract F6 for the public types)
- `public sealed record ConflictFile(string Path, bool HasBase, bool HasOurs, bool HasTheirs)`; `public sealed record ConflictStages(byte[]? Base, byte[]? Ours, byte[]? Theirs)` (raw blobs, repository form); `public enum ConflictRegionKind { Common, Conflict }`; `public sealed record ConflictRegion(ConflictRegionKind Kind, IReadOnlyList<string> Ours, IReadOnlyList<string> Base, IReadOnlyList<string> Theirs)` (lines without terminators; a `Common` region holds the merged lines in all three lists); `public sealed record ConflictDocument(string Path, IReadOnlyList<ConflictRegion> Regions, string LineEnding)` (`"\n"` or `"\r\n"`); `public sealed class BinaryConflictException(string path) : Exception { string Path; }` *(plan addition)*.
- `internal static class ConflictDocumentBuilder { const string OursLabel = "ours", BaseLabel = "base", TheirsLabel = "theirs"; static int MarkerSize(ConflictStages); static bool IsBinary(ConflictStages); static IReadOnlyList<ConflictRegion> WholeFile(ConflictStages); static IReadOnlyList<ConflictRegion> ParseMerged(string merged, int markerSize); static string DetectLineEnding(ReadOnlySpan<byte>); static IReadOnlyList<string> Lines(byte[]?); static List<string> SplitLines(string); }` — `MarkerSize` is the longest line of the three stages in bytes plus one, at least 7; `ParseMerged` reads `merge-file -p --diff3 --marker-size=<n> -L ours -L base -L theirs` output and throws `FormatException` when it ends inside a conflict; `WholeFile` is one `Conflict` region with each side's lines (an absent side empty); `DetectLineEnding` is `"\r\n"` only when CRLF line ends outnumber bare LF ones.

**`src/Darkraise/Git/Conflicts/GitConflicts.cs`** (Tasks 10 and 11; program contract F6)
- `public static class GitConflicts { static Task<IReadOnlyList<ConflictFile>> ListAsync(GitRunner, RepositoryLayout, CancellationToken = default); static Task<ConflictStages> ReadStagesAsync(GitRunner, RepositoryLayout, string path, CancellationToken = default); static Task<ConflictDocument> BuildDocumentAsync(GitRunner, RepositoryLayout, string path, CancellationToken = default); static Task<GitOperationResult> ResolveAsync(GitRunner, RepositoryLayout, string path, byte[] content, CancellationToken = default); static Task<GitOperationResult> TakeSideAsync(GitRunner, RepositoryLayout, string path, bool ours, CancellationToken = default); }`
- Semantics: `ListAsync` maps F4's conflicted status entries (codes AA, UU, DU, UD, AU, UA, DD) to stage presence; `ReadStagesAsync` reads `ls-files -u` and `cat-file blob` and throws `InvalidOperationException` for a path that is not conflicted; `BuildDocumentAsync` throws `BinaryConflictException` for binary content, uses `merge-file` when all three stages exist and `WholeFile` otherwise, and takes `LineEnding` from the conflicted work-tree file (else the stages); `ResolveAsync` writes `content` to the work tree as given and runs `add`; `TakeSideAsync` runs `checkout --ours|--theirs` then `add`, or `rm` when that side deleted the file, and throws `InvalidOperationException` for a path that is not conflicted.

**`src/Darkraise/Git/Bisect/GitBisect.cs`** (Task 12; program contract F6)
- `public enum BisectMark { Good, Bad, Skip }`; `public static class GitBisect { static Task<GitOperationResult> StartAsync(GitRunner, RepositoryLayout, string bad, string good, CancellationToken = default); static Task<GitOperationResult> MarkAsync(GitRunner, RepositoryLayout, BisectMark mark, string? revision = null, CancellationToken = default); static Task<GitOperationResult> ResetAsync(GitRunner, RepositoryLayout, CancellationToken = default); }` — `bisect start <bad> <good> --`, `bisect good|bad|skip [<revision>]`, `bisect reset`, all writes; the answer is git's "`<sha>` is the first bad commit" at the start of `Run.OutputText`.

**`src/Darkraise/Git/Undo/GitUndo.cs`** (Tasks 13 and 14; program contract F6)
- `public enum UndoKind { Reset, Rebase, Merge, Amend, Checkout, BranchDelete, Discard, StashDrop }`; `public sealed record UndoEntry(UndoKind Kind, string Description, string Reference, string RestoreTarget, string ResultSha, DateTimeOffset When)`; `public static partial class GitUndo { static Task<IReadOnlyList<UndoEntry>> ReadAsync(GitRunner, RepositoryLayout, int maxCount = 50, CancellationToken = default); static Task<GitOperationResult> UndoAsync(GitRunner, RepositoryLayout, UndoEntry entry, CancellationToken = default); internal static UndoKind? Classify(string message); }` (`partial` for `[GeneratedRegex]`)
- `ReadAsync` semantics: newest first, at most `maxCount` (`< 1` throws `ArgumentOutOfRangeException`), empty on an unborn branch. `Description` is git's reflog message; `Reference` is `HEAD` (a checkout, or a change on a detached HEAD) or `refs/heads/<branch>` (the branch the change moved); `RestoreTarget` is the entry's `PreviousSha`, the branch's pre-rebase tip for a rebase, or the name/SHA HEAD left for a checkout; `ResultSha` is the entry's `Sha`, where the step left `Reference` (for a checkout, HEAD's commit after it). Kinds: `reset: moving to` → Reset; `commit (amend):` → Amend; `merge <x>: `, `pull[ <args>]: ` and `commit (merge):` → Merge; a rebase `(finish): returning to refs/heads/<b>` → Rebase; `checkout: moving from <x> to <y>` → Checkout. Rebase steps, plain commits, cherry-picks, entries whose old and new values match and entries that created their ref are left out. Bisect's steps stay in the list as ordinary checkouts (decided here; `UndoAsync` refuses them while the session runs).
- `UndoAsync` semantics: a Checkout entry runs `switch --no-guess` (a branch name) or `switch --detach` (a SHA); an entry on the current branch, or on a detached HEAD while HEAD is still detached, runs `reset --keep`; an entry on another branch runs `branch --force`; every revision follows `--end-of-options`. Refused without running git, as `new GitOperationResult(new GitRunResult([], 1, [], message, TimeSpan.Zero), GitErrorKind.Unknown)`: an operation in progress (`"A merge is in progress; finish or abort it before undoing."`, with `cherry-pick`, `revert`, `rebase`, `bisect` likewise) a HEAD entry once HEAD is on a branch (`"HEAD is on branch '<b>' now; ..."`), a `Reference` that no longer exists (`"<ref> no longer exists."`, which also covers a renamed or deleted branch), and a `Reference` that no longer points at `ResultSha` (`"<ref> has moved since this step; undo the later steps first."`). `BranchDelete`, `Discard` and `StashDrop` throw `ArgumentException` (the host restores them from its backups).

## Assumptions (evidence)

- Git 2.53.0.windows.2, .NET SDK 10.0.401, csharpier 1.2.6 (checked 2026-10-06). The Bash shell on this machine exports `GIT_CONFIG_SYSTEM` pointing at Fork's bundled `gitconfig` (`core.autocrlf=true`, `rebase.autosquash=true`); the probes below set `GIT_CONFIG_NOSYSTEM=1`, as the isolated runner does.
- **Every code block in this plan was compiled and run on 2026-10-06** in a scratch copy outside every repository: F4's planner's scratch tree (darkraise-framework `master` with F0's, F3's and F4's code applied), with F4's whole-file code blocks re-synced from F4's final plan (21 tasks) that day, plus a stand-in for F5's `GitReflog` that reads the files backend directly (`logs/HEAD`, `logs/refs/heads/*`) with the semantics listed under "Consumed from plan F5". The plan's code blocks are generated from those files after `csharpier format`, not retyped. The run logs are saved in this plan's workspace, `.superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5/verification/` (git-ignored): `full-git-suite.log` — the whole Git suite through a quick test project that compiles `tests/Darkraise.Tests/Git/**` against core `Darkraise` and references the helper host: 600 passed, 1 skipped, this plan's 119 included (per-class counts in `f6-test-counts.txt`; every task's expected count below is what that run printed); `intermediate-after-task2.log` — the state after Task 2, before Task 3 changes `GitInvocation`/`GitRunner` and with F4's host, built and passed (22 tests); `intermediate-after-tasks-10-and-13-reads.log` — the states after Tasks 10 and 13, before Tasks 11 and 14 extend their files, built and passed (27 tests); `stability-run-{1,2,3}.log` — the timing-sensitive suites (editor server, editor host, opt-in, interactive rebase, undo; 59 tests) passed three consecutive runs. No warning was listed in a file this plan adds or changes.
- Mutation checks, same scratch copy, 2026-10-06 (`mutations.txt` in `.superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5/verification/`): each was applied alone, rebuilt, its suite run, and the change undone; every one fails at least one test. Fixing `MarkerSize` at 7 fails `Changes_on_one_side_merge_and_content_that_looks_like_markers_stays_content` (Task 10); letting `EditorClient.IsHelperInvocation` ignore the marker fails `The_host_routes_editor_requests_and_askpass_prompts_to_their_own_servers` (Task 6); dropping the shell quoting of `EditorCommand` fails `Git_asks_the_host_to_edit_a_commit_message` (Task 6); using the bridge without the opt-in fails three tests in Tasks 2, 3 and 6, among them `A_write_that_did_not_opt_in_never_reaches_the_host`; making `ContinueAsync` not opt in fails `Continuing_after_a_conflict_asks_the_host_for_the_reworded_message` (Task 8); removing the deleted-side branch of `TakeSideAsync` fails `Taking_the_side_that_deleted_the_file_deletes_it` (Task 11); not skipping rebase steps in the undo walk fails `A_rebase_restores_the_branch_tip_from_before_it_and_hides_its_steps` (Task 13); dropping the moved-ref and the missing-ref refusals fails `A_branch_that_moved_on_since_the_step_is_refused_without_running_git` and `A_branch_that_no_longer_exists_is_refused_without_running_git` (Task 14).
- Editor invocation (probes, 2026-10-06, with an exe that logs its argv): git runs `GIT_EDITOR` and `GIT_SEQUENCE_EDITOR` through `sh`. An unquoted Windows path fails ("line 1: C:Users...: command not found", backslashes eaten, split at the space); a single-quoted path works with backslashes or forward slashes, with spaces, `$`, Vietnamese characters, and a `'` written as `'\''`; extra words after the quoted path become arguments before the file. git passes one argument, the absolute path with forward slashes (`C:/.../.git/COMMIT_EDITMSG`, `.../.git/rebase-merge/git-rebase-todo`), with the repository root as the working directory. reword and squash both pass `.git/COMMIT_EDITMSG`; a squash message starts with "# This is a combination of 2 commits."; `merge --edit` passes `MERGE_MSG`; `tag -a` passes `TAG_EDITMSG`; `merge` and `revert` without `--edit` open no editor when git has no terminal. An editor that exits non-zero makes `rebase -i` fail with "error: there was a problem with the editor '<command>'" (exit 1) and leaves no rebase in progress.
- Why the marker: a host sets both bridges on one runner, so an editor helper inherits `DARKRAISE_ASKPASS_PIPE` too and F4's `AskpassClient.IsHelperInvocation()` would claim it; askpass is started directly with a prompt as its only argument (F4's probe), so `--darkraise-editor` as the first argument is the one reliable difference. This makes `GIT_EDITOR` the quoted executable plus the marker rather than the bare path the program contract describes (contract amendment request).
- The bridge is opt-in per git run (program contract F6, amended 2026-10-06 after this plan's first review): with the bridge off (`GIT_EDITOR=true`), `merge --continue`, `cherry-pick --continue`, `revert --continue` and `rebase --continue` after a conflicting `reword` all exit 0 and commit with git's prepared message (probe, 2026-10-06, `probe-continue-without-bridge.txt` in `.superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5/verification/`), so writes other than `GitInteractiveRebase` lose nothing by keeping `true`, and a host editor never pops up for F4's or F5's commands. A continued rebase can still reword or squash, hence `ContinueAsync` opts in. F5's `GitBranching.ContinueAsync(OperationKind.Rebase)` does not, so a rebase resumed through it auto-accepts its remaining messages; the host uses `GitInteractiveRebase.ContinueAsync` for an interactive rebase.
- To-do lists (probes, 2026-10-06; captured files are Task 7's fixtures): git 2.53 writes `pick <sha> # <subject>`, `fixup -C <sha> # <subject>` for `amend!` commits under `--autosquash`, `label`/`reset <label>[ # <subject>]`/`merge -C <sha> <label> # <oneline>` under `--rebase-merges`, `update-ref refs/heads/<b>` under `--update-refs`, `exec <cmd>` under `--exec`, `# Branch <name>` comments inside the list, and `noop` for an empty range; `rebase.abbreviateCommands=true` writes `p`/`f`, and `core.commentChar=';'` comments with `;`. git accepts the short names, `pick <sha> # x`, `exec echo hi # not a comment` (the whole rest is the command), `fixup -c` (opens the editor), `break`, `edit` (stops with exit 0, `msgnum` 2 of `end` 3 in the probe). An empty or comment-only list fails with "error: nothing to do" (exit 1, nothing left in progress); a list holding only `noop` succeeds and drops every commit in the range, hence `Format([])` = `""`; an unknown command leaves the rebase stopped ("invalid line 1"). Older releases write `pick <sha> <subject>` without the `#`; `Parse` accepts that form (Task 7 test `Subjects_without_a_hash_crlf_lines_and_indentation_are_accepted`), but no list was captured from a release before 2.53 and the release that started writing `#` was not determined: **unverified**, only git 2.53 is installed. git ignores the text after the commit when it reads a line, so `Format`'s `# ` form is read the same by every release (inference from the probes: 2.53 accepts both forms).
- `--end-of-options` is accepted by `rebase`, `reset`, `branch`, `switch` and `merge-file` (probe, 2026-10-06), not by `bisect` ("unrecognized option"), so `GitBisect.StartAsync` ends its revisions with `--`. git added `--end-of-options` to its option parser in 2.24, below the 2.40 floor.
- Conflicts (probes, 2026-10-06): one merge produced every unmerged code — AA (add/add: stages 2, 3), UU (content and binary: 1, 2, 3), DU (modify/delete and rename/delete deleted by us: 1, 3), UD (deleted by them: 1, 2), AU (rename/rename, our new name: 2), UA (their new name: 3), DD (the renamed source: 1); `ls-files -u` agrees with the derivation in Task 10. `checkout --ours`/`--theirs` fails with "does not have our/their version" when that stage is missing; `rm` resolves such a path whether or not the file exists. `merge-file -p --diff3 --marker-size=<n> -L ours -L base -L theirs` prints `<<<<<<<<<<<< ours` / `|||||||||||| base` / `============` / `>>>>>>>>>>>> theirs` (n characters), carries CRLF onto its markers for CRLF input, adds a newline to a last line that had none, exits 1 with conflicts and 0 when clean, and exits 255 with "Cannot merge binary files" or "Could not stat". Under `core.autocrlf=true` the stage blobs hold LF and git writes the conflicted work-tree file with CRLF, so the document's line ending comes from the work-tree file. `merge-file --object-id` (git 2.43) is not used because of the 2.40 floor; temporary files are.
- Conflict document limits, decided here and passed to Sourced plan A5: lines are decoded with F3's `TextDecoding` and carry no terminators, so a resolution is re-encoded by the host (UTF-8 in practice), loses a byte-order mark, and ends with a line break even when the file had none; mixed line endings collapse to the majority. A submodule (gitlink) conflict has no blob, so `ReadStagesAsync` fails with `GitCommandException` and the host resolves it with `TakeSideAsync`.
- Reflog messages (probes, 2026-10-06): `reset: moving to <rev>`, `commit (amend): <subject>`, `merge <name>: Fast-forward`, `merge <name>: Merge made by the 'ort' strategy.`, `commit (merge): <subject>`, `checkout: moving from <branch-or-full-sha> to <what was typed>`, `rebase (start): checkout <upstream>`, `rebase (pick|reword|squash): <subject>`, `rebase (finish): returning to refs/heads/<b>` in the HEAD reflog and `rebase (finish): refs/heads/<b> onto <sha>` in the branch reflog (one entry, old value = the pre-rebase tip); `pull --rebase` uses the whole command as the action (`pull -q --rebase origin main (finish): returning to refs/heads/main`); `stash` writes `reset: moving to HEAD` with equal old and new values; bisect writes `checkout: moving from <sha> to <sha>` per step and `checkout: moving from <sha> to main` on reset.
- `reset --keep` (probes, 2026-10-06) refuses, changing nothing, when a file it would change has an unstaged edit ("error: Entry 'f' not uptodate. Cannot merge.", exit 128), a staged edit ("would be overwritten by merge"), or an untracked file in its way ("Untracked working tree file 'new' would be overwritten by merge."), and keeps local edits to files it does not change; `switch` refuses a checkout that would overwrite local changes (exit 1) and `--no-guess` stops it creating a branch from a remote one. These refusals are the undo safety checks.
- Bisect (probes, 2026-10-06): `bisect start <bad> <good> --` checks out the midpoint and writes `BISECT_LOG`/`BISECT_START`; each mark prints "Bisecting: ..." and, when done, "<sha> is the first bad commit" on stdout; `bisect reset` switches back to the starting branch; a mark without a session fails with "You need to start by "git bisect start"" (exit 1).
- Coordination: F4 changed after this plan was first drafted (final version committed 2026-10-06, 21 tasks); the Modify steps of Tasks 2, 3 and 6 quote F4's final text, `EditorServer` copies F4's final accept loop, and Task 14 follows F4's synthetic-refusal pattern. F4 now owns `GitOperationControl.AbortAsync` (`Darkraise.Git.State`), which F5's `GitBranching.AbortAsync` delegates to; this plan needs neither.
- Codex executor lines: the Codex gate is off for quota until 2026-10-10 (controller's ruling, 2026-10-06). The lines stay on the eligible tasks; if the gate is still closed at execution time, those tasks fall back to the agent on their `**Implementer:**` line. For the same reason no Codex plan-review round was run.
- `plan-lint` reports a placeholder in Task 4: the match is `"GIT-REBASE-TODO"`, git's own name for the to-do list file, not unfinished work.
- `plan-lint` may warn that the Execution line disputes the majority rule (3 of 14 tasks are heavy); the subagent mode follows the repository's standing rule quoted on the Execution line, as plans F0 to F4 do.

## Task index

1. Prerequisites, baseline and the reflog contract
2. Editor bridge settings in the runner
3. Opting in per git run
4. Editor requests
5. Editor server and client
6. One helper host for both bridges
7. Rebase to-do lists
8. Interactive rebase through the bridge
9. Conflict model and document builder
10. Reading conflicts
11. Resolving conflicts
12. Bisect
13. Undo entries from the reflogs
14. Undoing an entry
15. Documentation and final verification

---

### Task 1: Prerequisites, baseline and the reflog contract

**Files:**
- Test: `tests/Darkraise.Tests/Git/GitReflogContractTests.cs`

**Interfaces:**
- Consumes: F5's `GitReflog`, `ReflogEntry`; F0's `RepositoryLocator`, `GitTestEnvironment` (Contracts)
- Produces: the baseline logs Task 15 compares against; a test that fails if F5's reflog reader means something else than Tasks 13-14 assume

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Confirm the prerequisites and create the branch**

Run this as one Bash call. Each check exits before the branch is created:

```bash
cd D:/Repositories/Personal/darkraise-framework || exit 1
test -z "$(git status --porcelain)" || { echo "STOP: the working tree is not clean"; exit 1; }
git switch -q master || exit 1
for file in src/Darkraise/Git/Execution/GitRunner.cs src/Darkraise/Git/Status/GitStatus.cs src/Darkraise/Git/Credentials/AskpassServer.cs src/Darkraise/Git/State/GitOperationControl.cs src/Darkraise/Git/State/OperationStateReader.cs tests/Darkraise.Tests.AskpassHost/Program.cs tests/Darkraise.Tests/Git/GitTestEnvironment.cs; do
  test -f "$file" || { echo "STOP: $file is missing, so F0, F3 or F4 is not on master"; exit 1; }
done
grep -rlq "public static class GitReflog" src/Darkraise/Git/Reflog || { echo "STOP: F5's GitReflog is not on master"; exit 1; }
for branch in feat/git-engine-v0.1a feat/git-objects-v0.1b feat/git-history-v0.1b feat/git-browse-v0.2 feat/git-commit-loop-v0.3 feat/git-branching-v0.4; do
  if git rev-parse -q --verify "$branch" >/dev/null; then
    git merge-base --is-ancestor "$branch" master || { echo "STOP: $branch is not merged into master"; exit 1; }
  fi
done
test ! -e src/Darkraise/Git/Editing || { echo "STOP: src/Darkraise/Git/Editing already exists"; exit 1; }
git switch -c feat/git-hard-cases-v0.5 master && echo "READY"
```

Expected: `READY`. Any `STOP:` line means stop and report it: the repository's standing rule forbids cutting a branch off a stale `master`.

- [ ] **Step 2: Record the test-suite baseline**

Run both commands as background tasks, one after the other, and wait for each to finish before going on: a test file added mid-run breaks the build, and parallel `tools/test.sh` runs kill each other's test hosts.

```bash
mkdir -p .superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5/baseline-test.log 2>&1
tools/test.sh Darkraise.Tests.Git > .superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5/baseline-git.log 2>&1
tail -3 .superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5/baseline-git.log
```

Expected: each log ends with a summary. Note the `Passed:` number of the Git log; Task 15 expects exactly 119 more. Failures listed in the full log are pre-existing; Task 15 compares against it.

- [ ] **Step 3: Write the contract test**

Create `tests/Darkraise.Tests/Git/GitReflogContractTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Reflog;

namespace Darkraise.Tests.Git;

// Pins the meaning of plan F5's ReflogEntry fields that GitUndo relies on.
public sealed class GitReflogContractTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task Entries_are_newest_first_with_old_and_new_values_and_gits_message()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "second");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var head = await GitReflog.ReadAsync(_environment.Runner, open.Layout);
        var branch = await GitReflog.ReadAsync(_environment.Runner, open.Layout, "refs/heads/main");
        var limited = await GitReflog.ReadAsync(_environment.Runner, open.Layout, "HEAD", 2);

        Assert.Equal(3, head.Count);
        Assert.Equal((first, second, "reset: moving to HEAD~1"), (head[0].Sha, head[0].PreviousSha, head[0].Message));
        Assert.Equal((second, first, "commit: second"), (head[1].Sha, head[1].PreviousSha, head[1].Message));
        Assert.Equal((first, "commit (initial): first"), (head[2].Sha, head[2].Message));
        Assert.True(DateTimeOffset.Now - head[0].When < TimeSpan.FromMinutes(5), head[0].When.ToString("O"));
        Assert.Equal(
            head.Select(entry => (entry.Sha, entry.PreviousSha, entry.Message)),
            branch.Select(entry => (entry.Sha, entry.PreviousSha, entry.Message))
        );
        Assert.Equal(2, limited.Count);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 4: Run it**

Run: `tools/test.sh Darkraise.Tests.Git.GitReflogContractTests`
Expected: PASS, 1 test. A build error naming `GitReflog` or `ReflogEntry`, or a failure, means F5 shaped or filled the reflog entries differently from the program contract as this plan reads it (Contracts, "Consumed from plan F5"): stop and report the failure message. Do not change the test or any F5 file.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Git/GitReflogContractTests.cs
git add tests/Darkraise.Tests/Git/GitReflogContractTests.cs
git commit -m "test(git): pin the reflog entry fields undo uses"
```

---

### Task 2: Editor bridge settings in the runner

**Files:**
- Modify: `src/Darkraise/Git/Execution/GitRunnerOptions.cs` (two properties after `AskpassPipeName`)
- Modify: `src/Darkraise/Git/Execution/GitEnvironment.cs` (two constants, one parameter of `Apply`, its editor lines, one new `if`, one new method)
- Test: `tests/Darkraise.Tests/Git/GitEditorEnvironmentTests.cs`

**Interfaces:**
- Consumes: F0's `GitEnvironment.Apply`, F4's final `GitRunnerOptions` (Contracts)
- Produces: `GitRunnerOptions.EditorExecutable`, `EditorPipeName`, `GitEnvironment.EditorPipeVariable`, `EditorArgument`, `EditorCommand`, `Apply(..., bool useEditor = false)` (Contracts, Task 2), used by Tasks 3, 5, 6 and 8

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

Every git run reads this environment. The bridge applies only to a run that opts in and only when the host set `EditorExecutable`; every other run keeps F0's `true` editors. The new parameter is optional, so the runner's call and F0's tests compile unchanged until Task 3 passes it.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitEditorEnvironmentTests.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitEditorEnvironmentTests
{
    private static readonly GitRunnerOptions Bridged = new()
    {
        EditorExecutable = @"C:\Program Files\It's Host\Host.exe",
        EditorPipeName = "pipe-7",
    };

    private static Dictionary<string, string?> Apply(GitRunnerOptions options, bool useEditor)
    {
        var environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["PATH"] = @"C:\tools" };
        GitEnvironment.Apply(environment, options, isRead: false, "op-1", useEditor);
        return environment;
    }

    [Fact]
    public void Without_an_editor_bridge_git_never_opens_an_editor()
    {
        var environment = Apply(new GitRunnerOptions(), useEditor: true);

        Assert.Equal("true", environment["GIT_EDITOR"]);
        Assert.Equal("true", environment["GIT_SEQUENCE_EDITOR"]);
        Assert.False(environment.ContainsKey(GitEnvironment.EditorPipeVariable));
    }

    [Fact]
    public void A_run_that_did_not_opt_in_keeps_the_accepting_editor_even_with_a_bridge()
    {
        var environment = Apply(Bridged, useEditor: false);

        Assert.Equal("true", environment["GIT_EDITOR"]);
        Assert.Equal("true", environment["GIT_SEQUENCE_EDITOR"]);
        Assert.False(environment.ContainsKey(GitEnvironment.EditorPipeVariable));
    }

    [Fact]
    public void An_opted_in_run_points_both_editors_at_the_quoted_executable_with_the_marker()
    {
        var environment = Apply(Bridged, useEditor: true);

        Assert.Equal(@"'C:\Program Files\It'\''s Host\Host.exe' --darkraise-editor", environment["GIT_EDITOR"]);
        Assert.Equal(environment["GIT_EDITOR"], environment["GIT_SEQUENCE_EDITOR"]);
        Assert.Equal("pipe-7", environment[GitEnvironment.EditorPipeVariable]);
        Assert.Equal("--darkraise-editor", GitEnvironment.EditorArgument);
    }

    [Fact]
    public void An_editor_without_a_pipe_sets_no_pipe_variable()
    {
        var environment = Apply(new GitRunnerOptions { EditorExecutable = @"C:\Apps\Host.exe" }, useEditor: true);

        Assert.Equal(@"'C:\Apps\Host.exe' --darkraise-editor", environment["GIT_EDITOR"]);
        Assert.False(environment.ContainsKey(GitEnvironment.EditorPipeVariable));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitEditorEnvironmentTests`
Expected: build fails with CS0117 (`GitRunnerOptions` does not contain a definition for `EditorExecutable`) and CS1501 (no overload of `Apply` takes 5 arguments).

- [ ] **Step 3: Check the anchors**

```bash
grep -c '^    public string? AskpassPipeName { get; init; }$' src/Darkraise/Git/Execution/GitRunnerOptions.cs
grep -c '^    public const string OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID";$' src/Darkraise/Git/Execution/GitEnvironment.cs
grep -c '^        string operationId$' src/Darkraise/Git/Execution/GitEnvironment.cs
grep -c '^        environment\["GIT_EDITOR"\] = "true";$' src/Darkraise/Git/Execution/GitEnvironment.cs
grep -c '^        environment\["GIT_SEQUENCE_EDITOR"\] = "true";$' src/Darkraise/Git/Execution/GitEnvironment.cs
grep -c '^        if (options.Isolation is { } isolation)$' src/Darkraise/Git/Execution/GitEnvironment.cs
grep -c '^    internal static IReadOnlyList<string> BuildArguments($' src/Darkraise/Git/Execution/GitEnvironment.cs
grep -c 'Editor' src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitEnvironment.cs
```

Expected: `1` seven times, then both files with `:0`. Anything else means F0's or F4's text changed: stop and report what you found.

- [ ] **Step 4: Add the options**

In `src/Darkraise/Git/Execution/GitRunnerOptions.cs`, directly after the line `    public string? AskpassPipeName { get; init; }`, insert:

```csharp

    public string? EditorExecutable { get; init; }

    public string? EditorPipeName { get; init; }
```

- [ ] **Step 5: Set the editor variables**

Make these five edits in `src/Darkraise/Git/Execution/GitEnvironment.cs`.

Directly after the line `    public const string OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID";`, insert:

```csharp
    public const string EditorPipeVariable = "DARKRAISE_EDITOR_PIPE";

    // git appends the file to edit; the marker in front of it tells the host it is an editor request.
    public const string EditorArgument = "--darkraise-editor";
```

In the parameter list of `Apply`, replace the line `        string operationId` (the last parameter, directly above `    )`) with:

```csharp
        string operationId,
        bool useEditor = false
```

Replace these two lines of `Apply`:

```csharp
        environment["GIT_EDITOR"] = "true";
        environment["GIT_SEQUENCE_EDITOR"] = "true";
```

with:

```csharp
        // The bridge is used only by a run that opted in; every other write keeps `true`, which accepts git's text.
        var bridge = useEditor ? options.EditorExecutable : null;
        var editor = bridge is null ? "true" : EditorCommand(bridge);
        environment["GIT_EDITOR"] = editor;
        environment["GIT_SEQUENCE_EDITOR"] = editor;
```

Directly before the line `        if (options.Isolation is { } isolation)`, insert:

```csharp
        if (bridge is not null && options.EditorPipeName is { } editorPipe)
            environment[EditorPipeVariable] = editorPipe;

```

Directly before the line `    internal static IReadOnlyList<string> BuildArguments(`, insert:

```csharp
    // git runs the editor through sh, which splits on spaces and eats backslashes, so the path is single-quoted
    // (a quote inside it is closed, escaped and reopened). git appends the file after the marker argument.
    internal static string EditorCommand(string executable) =>
        "'" + executable.Replace("'", @"'\''", StringComparison.Ordinal) + "' " + EditorArgument;

```

For checking only: the top of the file through the end of `EditorCommand` then reads:

```csharp
namespace Darkraise.Git.Execution;

public static class GitEnvironment
{
    public const string AskpassPipeVariable = "DARKRAISE_ASKPASS_PIPE";
    public const string OperationIdVariable = "DARKRAISE_GIT_OPERATION_ID";
    public const string EditorPipeVariable = "DARKRAISE_EDITOR_PIPE";

    // git appends the file to edit; the marker in front of it tells the host it is an editor request.
    public const string EditorArgument = "--darkraise-editor";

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
        string operationId,
        bool useEditor = false
    )
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);

        foreach (var name in RemovedVariables)
            environment.Remove(name);

        // C.UTF-8 keeps git's messages in English while MSYS2 tools (ssh, gpg, hook shells) stay UTF-8 clean.
        environment["LC_ALL"] = "C.UTF-8";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        // The bridge is used only by a run that opted in; every other write keeps `true`, which accepts git's text.
        var bridge = useEditor ? options.EditorExecutable : null;
        var editor = bridge is null ? "true" : EditorCommand(bridge);
        environment["GIT_EDITOR"] = editor;
        environment["GIT_SEQUENCE_EDITOR"] = editor;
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

        if (bridge is not null && options.EditorPipeName is { } editorPipe)
            environment[EditorPipeVariable] = editorPipe;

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

    // git runs the editor through sh, which splits on spaces and eats backslashes, so the path is single-quoted
    // (a quote inside it is closed, escaped and reopened). git appends the file after the marker argument.
    internal static string EditorCommand(string executable) =>
        "'" + executable.Replace("'", @"'\''", StringComparison.Ordinal) + "' " + EditorArgument;

```

- [ ] **Step 6: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.GitEditorEnvironmentTests
tools/test.sh Darkraise.Tests.Git.GitEnvironmentTests
tools/test.sh Darkraise.Tests.Git.GitRunnerTests
```

Expected: PASS, 4 tests; then F0's environment tests still PASS, 8 tests, and F0's runner tests (including `The_editor_is_disabled`) still PASS, 9 tests.

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitEnvironment.cs tests/Darkraise.Tests/Git/GitEditorEnvironmentTests.cs
git add src/Darkraise/Git/Execution/GitRunnerOptions.cs src/Darkraise/Git/Execution/GitEnvironment.cs tests/Darkraise.Tests/Git/GitEditorEnvironmentTests.cs
git commit -m "feat(git): point git's editors at a host executable"
```

---

### Task 3: Opting in per git run

**Files:**
- Modify: `src/Darkraise/Git/Execution/GitInvocation.cs` (one property after `OperationId`)
- Modify: `src/Darkraise/Git/Execution/GitRunner.cs` (one line in `StartCore`)
- Test: `tests/Darkraise.Tests/Git/GitEditorOptInTests.cs`

**Interfaces:**
- Consumes: `GitEnvironment.Apply(..., bool useEditor)`, `GitRunnerOptions.EditorExecutable`, `EditorPipeName` (Task 2); F4's final `GitInvocation`, `GitRunner`; F0's `GitTestEnvironment` (Contracts)
- Produces: `GitInvocation.UseEditor` (Contracts, Task 3), used by Tasks 6 and 8

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2: every git call in the engine goes through this record and this line of the runner. The property defaults to false, so no existing caller changes behaviour.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitEditorOptInTests.cs`:

```csharp
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitEditorOptInTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private GitRunner BridgedRunner() =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                EditorExecutable = @"C:\Apps\Host.exe",
                EditorPipeName = "pipe-7",
            }
        );

    private static async Task<string> VariableAsync(GitRunner runner, string repository, string name, bool useEditor)
    {
        var result = await runner.RunAsync(new GitInvocation(repository, ["var", name]) { UseEditor = useEditor });
        Assert.True(result.Success, result.StandardError);
        return result.OutputText.Trim();
    }

    [Fact]
    public void Invocations_do_not_use_the_editor_unless_asked()
    {
        Assert.False(new GitInvocation(_environment.Root, ["status"]).UseEditor);
    }

    [Fact]
    public async Task Git_sees_the_bridge_only_in_a_run_that_opted_in()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var runner = BridgedRunner();

        var editor = await VariableAsync(runner, repository, "GIT_EDITOR", useEditor: true);
        var sequence = await VariableAsync(runner, repository, "GIT_SEQUENCE_EDITOR", useEditor: true);
        var other = await VariableAsync(runner, repository, "GIT_EDITOR", useEditor: false);
        var otherSequence = await VariableAsync(runner, repository, "GIT_SEQUENCE_EDITOR", useEditor: false);

        Assert.Equal(@"'C:\Apps\Host.exe' --darkraise-editor", editor);
        Assert.Equal(@"'C:\Apps\Host.exe' --darkraise-editor", sequence);
        Assert.Equal(("true", "true"), (other, otherSequence));
    }

    [Fact]
    public async Task Opting_in_without_a_bridge_keeps_the_accepting_editor()
    {
        var repository = await _environment.InitRepositoryAsync("repo");

        Assert.Equal("true", await VariableAsync(_environment.Runner, repository, "GIT_EDITOR", useEditor: true));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitEditorOptInTests`
Expected: build fails with CS0117 (`GitInvocation` does not contain a definition for `UseEditor`).

- [ ] **Step 3: Check the anchors**

```bash
grep -c '^    public string? OperationId { get; init; }$' src/Darkraise/Git/Execution/GitInvocation.cs
grep -c '^        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId);$' src/Darkraise/Git/Execution/GitRunner.cs
grep -c 'UseEditor' src/Darkraise/Git/Execution/GitInvocation.cs src/Darkraise/Git/Execution/GitRunner.cs
```

Expected: `1`, `1`, then both files with `:0`. Anything else means F4's runner changed: stop and report what you found.

- [ ] **Step 4: Add the property and pass it on**

In `src/Darkraise/Git/Execution/GitInvocation.cs`, directly after the line `    public string? OperationId { get; init; }`, insert:

```csharp

    // Sends git's editor requests to the runner's editor bridge. Without it git's editor is `true`, which accepts
    // every message and to-do list unchanged, so only commands the host means to edit opt in.
    public bool UseEditor { get; init; }
```

In `src/Darkraise/Git/Execution/GitRunner.cs`, replace the line:

```csharp
        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId);
```

with:

```csharp
        GitEnvironment.Apply(startInfo.Environment, Options, invocation.IsRead, operationId, invocation.UseEditor);
```

- [ ] **Step 5: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.GitEditorOptInTests
tools/test.sh Darkraise.Tests.Git.GitOperationIdTests
tools/test.sh Darkraise.Tests.Git.GitRunObserverTests
```

Expected: PASS, 3 tests; then F4's operation-id and run-observer tests still PASS (12 tests between them).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Execution/GitInvocation.cs src/Darkraise/Git/Execution/GitRunner.cs tests/Darkraise.Tests/Git/GitEditorOptInTests.cs
git add src/Darkraise/Git/Execution/GitInvocation.cs src/Darkraise/Git/Execution/GitRunner.cs tests/Darkraise.Tests/Git/GitEditorOptInTests.cs
git commit -m "feat(git): let a git run opt in to the editor"
```

---

### Task 4: Editor requests

**Files:**
- Create: `src/Darkraise/Git/Editing/EditorRequest.cs`
- Test: `tests/Darkraise.Tests/Git/EditorProtocolTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `EditorRequestKind`, `EditorRequest`, `IGitEditor`, `EditorProtocol` (Contracts, Task 4), used by Tasks 5, 6 and 8

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/EditorProtocolTests.cs`:

```csharp
using Darkraise.Git.Editing;

namespace Darkraise.Tests.Git;

public sealed class EditorProtocolTests
{
    // The first five paths have the shape git 2.53 passed to the editor in the 2026-10-06 probes.
    [Theory]
    [InlineData("C:/work/repo/.git/rebase-merge/git-rebase-todo", EditorRequestKind.RebaseTodo)]
    [InlineData(@"C:\work\repo\.git\rebase-merge\git-rebase-todo", EditorRequestKind.RebaseTodo)]
    [InlineData("C:/work/repo/.git/COMMIT_EDITMSG", EditorRequestKind.CommitMessage)]
    [InlineData("C:/work/repo/.git/MERGE_MSG", EditorRequestKind.CommitMessage)]
    [InlineData("C:/work/repo/.git/TAG_EDITMSG", EditorRequestKind.Other)]
    [InlineData("C:/work/repo/.git/worktrees/wt/COMMIT_EDITMSG", EditorRequestKind.CommitMessage)]
    [InlineData("C:/work/repo/.git/SQUASH_MSG", EditorRequestKind.CommitMessage)]
    [InlineData("C:/work/repo/.git/addp-hunk-edit.diff", EditorRequestKind.Other)]
    public void Requests_are_classified_by_the_file_git_asks_to_edit(string path, EditorRequestKind expected)
    {
        Assert.Equal(expected, EditorProtocol.Classify(path));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.EditorProtocolTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Editing` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Editing/EditorRequest.cs`:

```csharp
namespace Darkraise.Git.Editing;

public enum EditorRequestKind
{
    RebaseTodo,
    CommitMessage,
    Other,
}

public sealed record EditorRequest(string OperationId, string FilePath, EditorRequestKind Kind);

// The host's editor UI. Edit the file at FilePath in place, then return true to let git go on, or false to cancel,
// which makes git abort the command. Honour the token: it is cancelled on timeout and when the server closes.
public interface IGitEditor
{
    Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken);
}

internal static class EditorProtocol
{
    // git names the file after its purpose: the interactive rebase to-do list, or the message of a commit, reword,
    // squash or merge. Anything else (a tag message, a hunk to edit) is Other.
    internal static EditorRequestKind Classify(string filePath) =>
        Path.GetFileName(filePath).ToUpperInvariant() switch
        {
            "GIT-REBASE-TODO" => EditorRequestKind.RebaseTodo,
            "COMMIT_EDITMSG" or "MERGE_MSG" or "SQUASH_MSG" => EditorRequestKind.CommitMessage,
            _ => EditorRequestKind.Other,
        };
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.EditorProtocolTests`
Expected: PASS, 8 tests (8 theory rows).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Editing/EditorRequest.cs tests/Darkraise.Tests/Git/EditorProtocolTests.cs
git add src/Darkraise/Git/Editing/EditorRequest.cs tests/Darkraise.Tests/Git/EditorProtocolTests.cs
git commit -m "feat(git): define editor requests from git"
```

---

### Task 5: Editor server and client

**Files:**
- Create: `src/Darkraise/Git/Editing/EditorServer.cs`
- Create: `src/Darkraise/Git/Editing/EditorClient.cs`
- Test: `tests/Darkraise.Tests/Git/EditorServerTests.cs`

**Interfaces:**
- Consumes: `EditorRequest`, `EditorRequestKind`, `IGitEditor`, `EditorProtocol` (Task 4); `GitEnvironment.EditorPipeVariable`, `EditorArgument` (Task 2); F4's `AskpassProtocol`, F0's `GitEnvironment.OperationIdVariable`, `GitTestEnvironment.DeleteDirectory` (Contracts)
- Produces: `EditorServer`, `EditorClient` (Contracts, Task 5), used by Tasks 6 and 8

**Implementer:** dr-superpowers:impl-opus-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 3 = 6

Risk 3 (concurrency, cross-process): the accept loop, per-connection handlers, timeouts and the disposal race. The server is F4's `AskpassServer` with an edit in place of a prompt and a one-byte reply; keep the two in step. The tests drive the client in process through `EditorClient.RunAsync`; Task 6 covers the process boundary and real git. The client has no response timeout by design, so every test server except the two that test timeouts sets `EditTimeout` to 60 seconds: a broken reply fails the test instead of hanging the suite.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/EditorServerTests.cs`:

```csharp
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Darkraise.Git.Editing;

namespace Darkraise.Tests.Git;

public sealed class EditorServerTests : IDisposable
{
    private static readonly TimeSpan Connect = TimeSpan.FromSeconds(2);

    // The helper has no response timeout, so every test server bounds its edits; a hang fails instead of stalling.
    private static EditorServer Server(IGitEditor editor) => new(editor) { EditTimeout = TimeSpan.FromSeconds(60) };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));

    public EditorServerTests() => Directory.CreateDirectory(_root);

    private sealed class ScriptedEditor(Func<EditorRequest, CancellationToken, Task<bool>> edit) : IGitEditor
    {
        public ConcurrentQueue<EditorRequest> Received { get; } = new();

        public Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken)
        {
            Received.Enqueue(request);
            return edit(request, cancellationToken);
        }
    }

    private string File(string name, string content)
    {
        var path = Path.Combine(_root, name);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    private static Task<int> EditAsync(string pipeName, string path, string operationId = "op-1") =>
        EditorClient.RunAsync(["--darkraise-editor", path], pipeName, operationId, Connect);

    [Fact]
    public async Task An_accepted_edit_reaches_the_host_and_the_helper_succeeds()
    {
        var todo = File("git-rebase-todo", "pick 1234567 # one\n");
        var editor = new ScriptedEditor(
            async (request, token) =>
            {
                await System.IO.File.WriteAllTextAsync(request.FilePath, "drop 1234567 # one\n", token);
                return true;
            }
        );
        await using var server = Server(editor);
        server.Start();

        var exitCode = await EditAsync(server.PipeName, todo, "op-42");

        Assert.Equal(0, exitCode);
        Assert.Equal("drop 1234567 # one\n", await System.IO.File.ReadAllTextAsync(todo));
        Assert.Equal(new EditorRequest("op-42", todo, EditorRequestKind.RebaseTodo), Assert.Single(editor.Received));
    }

    [Fact]
    public async Task A_declined_or_failing_edit_makes_the_helper_fail()
    {
        var message = File("COMMIT_EDITMSG", "subject\n");
        await using var declining = Server(new ScriptedEditor((_, _) => Task.FromResult(false)));
        await using var failing = Server(
            new ScriptedEditor((_, _) => Task.FromException<bool>(new InvalidOperationException("editor failed")))
        );
        declining.Start();
        failing.Start();

        Assert.Equal(1, await EditAsync(declining.PipeName, message));
        Assert.Equal(1, await EditAsync(failing.PipeName, message));
    }

    [Fact]
    public async Task Requests_from_parallel_operations_are_served_at_the_same_time()
    {
        var bothArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        var editor = new ScriptedEditor(
            async (_, token) =>
            {
                if (Interlocked.Increment(ref arrived) == 2)
                    bothArrived.SetResult();
                // A server that served one request at a time would never let the second one arrive.
                await bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
                return true;
            }
        );
        await using var server = Server(editor);
        server.Start();

        var first = EditAsync(server.PipeName, File("a", "a"), "op-a");
        var second = EditAsync(server.PipeName, File("b", "b"), "op-b");

        Assert.Equal(0, await first);
        Assert.Equal(0, await second);
        Assert.Equal(new[] { "op-a", "op-b" }, editor.Received.Select(request => request.OperationId).Order());
    }

    [Fact]
    public async Task An_edit_that_outlasts_the_timeout_is_cancelled()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Ignores its token and never completes, so only the server's own timeout can answer the helper.
        var editor = new ScriptedEditor(
            (_, token) =>
            {
                token.Register(() => cancelled.TrySetResult());
                return new TaskCompletionSource<bool>().Task;
            }
        );
        var server = new EditorServer(editor) { EditTimeout = TimeSpan.FromMilliseconds(300) };
        server.Start();
        var stopwatch = Stopwatch.StartNew();

        var exitCode = await EditAsync(server.PipeName, File("COMMIT_EDITMSG", "subject\n"));
        var elapsed = stopwatch.Elapsed;
        // Bounded, so a server still waiting on the abandoned edit fails the test instead of hanging it.
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, exitCode);
        Assert.True(elapsed < TimeSpan.FromSeconds(10), $"took {elapsed}");
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Edits_have_no_time_limit_by_default()
    {
        var server = new EditorServer(new ScriptedEditor((_, _) => Task.FromResult(true)));

        Assert.Equal(Timeout.InfiniteTimeSpan, server.EditTimeout);
    }

    [Fact]
    public async Task A_helper_without_a_server_a_pipe_or_exactly_one_file_fails_quickly()
    {
        var file = File("COMMIT_EDITMSG", "subject\n");
        var stopwatch = Stopwatch.StartNew();

        var noServer = await EditAsync($"darkraise-editor-nobody-{Guid.NewGuid():N}", file);
        var noPipe = await EditorClient.RunAsync(["--darkraise-editor", file], null, "op", Connect);
        var noFile = await EditorClient.RunAsync(["--darkraise-editor"], "pipe", "op", Connect);
        var twoFiles = await EditorClient.RunAsync(["--darkraise-editor", file, file], "pipe", "op", Connect);

        Assert.Equal((1, 1, 1, 1), (noServer, noPipe, noFile, twoFiles));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task A_helper_started_without_the_marker_still_sends_its_file()
    {
        var editor = new ScriptedEditor((_, _) => Task.FromResult(true));
        await using var server = Server(editor);
        server.Start();
        var file = File("MERGE_MSG", "merge\n");

        var exitCode = await EditorClient.RunAsync([file], server.PipeName, "op-plain", Connect);

        Assert.Equal(0, exitCode);
        Assert.Equal(new EditorRequest("op-plain", file, EditorRequestKind.CommitMessage), Assert.Single(editor.Received));
    }

    [Fact]
    public async Task Each_server_answers_on_its_own_pipe()
    {
        var first = new ScriptedEditor((_, _) => Task.FromResult(true));
        var second = new ScriptedEditor((_, _) => Task.FromResult(false));
        await using var firstServer = Server(first);
        await using var secondServer = Server(second);
        firstServer.Start();
        secondServer.Start();
        var file = File("COMMIT_EDITMSG", "subject\n");

        Assert.NotEqual(firstServer.PipeName, secondServer.PipeName);
        Assert.Contains(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), firstServer.PipeName);
        Assert.Equal(0, await EditAsync(firstServer.PipeName, file));
        Assert.Equal(1, await EditAsync(secondServer.PipeName, file));
        Assert.Single(first.Received);
        Assert.Single(second.Received);
    }

    [Fact]
    public async Task Closing_the_server_cancels_a_pending_edit_and_refuses_later_ones()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = Server(
            new ScriptedEditor(
                async (_, token) =>
                {
                    waiting.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    return true;
                }
            )
        );
        server.Start();
        var file = File("git-rebase-todo", "noop\n");
        var pending = EditAsync(server.PipeName, file);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        var afterClose = await EditAsync(server.PipeName, file);

        Assert.Equal(1, await pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, afterClose);
        Assert.Throws<ObjectDisposedException>(server.Start);
        await server.DisposeAsync();
    }

    [Fact]
    public async Task A_malformed_request_does_not_stop_the_server()
    {
        await using var server = Server(new ScriptedEditor((_, _) => Task.FromResult(true)));
        server.Start();
        server.Start();

        await using (var rogue = new NamedPipeClientStream(".", server.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await rogue.ConnectAsync(2000);
            await rogue.WriteAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F });
            await rogue.FlushAsync();
        }

        Assert.Equal(0, await EditAsync(server.PipeName, File("COMMIT_EDITMSG", "subject\n")));
    }

    [Fact]
    public async Task The_server_keeps_listening_after_failing_to_create_a_pipe_instance()
    {
        await using var server = Server(new ScriptedEditor((_, _) => Task.FromResult(true)));
        server.Start();
        server.FailInstanceCreationForTest(3);
        var file = File("COMMIT_EDITMSG", "subject\n");

        // The first edit uses the instance Start created; the next one needs the instance created after three failures.
        Assert.Equal(0, await EditAsync(server.PipeName, file));
        Assert.Equal(0, await EditAsync(server.PipeName, file));
    }

    [Fact]
    public void The_test_process_is_not_an_editor_helper()
    {
        Assert.False(EditorClient.IsHelperInvocation());
    }

    public void Dispose() => GitTestEnvironment.DeleteDirectory(_root);
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.EditorServerTests`
Expected: build fails with CS0246 (`EditorServer` could not be found).

- [ ] **Step 3: Write the server**

Create `src/Darkraise/Git/Editing/EditorServer.cs`:

```csharp
using System.IO.Pipes;
using Darkraise.Git.Credentials;

namespace Darkraise.Git.Editing;

// Listens on a named pipe for EditorClient helpers that git starts as GIT_EDITOR / GIT_SEQUENCE_EDITOR, and hands
// each file to the host's IGitEditor. It mirrors AskpassServer: one task per connection, current user only, and the
// request strings use AskpassProtocol's framing. The reply is one status byte (Answered or Cancelled).
public sealed class EditorServer : IAsyncDisposable
{
    private readonly IGitEditor _editor;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly HashSet<Task> _handlers = [];
    private Task? _acceptLoop;
    private bool _disposed;
    private int _createFailuresForTest;

    public EditorServer(IGitEditor editor, string? pipeName = null)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        PipeName = pipeName ?? $"darkraise-editor-{Environment.ProcessId}-{Guid.NewGuid():N}";
    }

    public string PipeName { get; }

    // Editing a to-do list takes as long as the user needs, so there is no limit unless the host sets one.
    public TimeSpan EditTimeout { get; init; } = Timeout.InfiniteTimeSpan;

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

            // The next instance listens before this request is served.
            next = await CreateInstanceAsync().ConfigureAwait(false);
            Track(HandleAsync(server));
        }
    }

    // Creating an instance can fail for a while (the system's pipe or handle limits). The loop retries instead of
    // ending, because an ended loop would fail every later edit without a trace. Null once the server stops.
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
                var server = (EditorServer)state!;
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
                timeout.CancelAfter(EditTimeout);
                var operationId = await AskpassProtocol.ReadStringAsync(server, timeout.Token).ConfigureAwait(false);
                var filePath = await AskpassProtocol.ReadStringAsync(server, timeout.Token).ConfigureAwait(false);

                bool accepted;
                try
                {
                    var request = new EditorRequest(operationId, filePath, EditorProtocol.Classify(filePath));
                    // WaitAsync answers on timeout or shutdown even when the host's editor ignores its token.
                    accepted = await _editor.EditAsync(request, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Timeout, shutdown or a failing editor all mean git is told to abort.
                    accepted = false;
                }

                await server
                    .WriteAsync(new[] { accepted ? AskpassProtocol.Answered : AskpassProtocol.Cancelled })
                    .ConfigureAwait(false);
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

Create `src/Darkraise/Git/Editing/EditorClient.cs`:

```csharp
using System.IO.Pipes;
using Darkraise.Git.Credentials;
using Darkraise.Git.Execution;

namespace Darkraise.Git.Editing;

// The helper side. git runs GitEnvironment's editor command through sh as `<host exe> --darkraise-editor <file>`.
// A host executable checks IsHelperInvocation() first thing in Main, before AskpassClient.IsHelperInvocation():
// an editor helper also inherits the askpass variables, and only the marker argument tells the two apart. Exit code
// 0 means the host accepted the edit; 1 means it cancelled, the request failed, or no host was listening, and git
// then aborts the command.
public static class EditorClient
{
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    public static bool IsHelperInvocation()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GitEnvironment.EditorPipeVariable)))
            return false;
        var arguments = Environment.GetCommandLineArgs();
        return arguments.Length >= 2 && arguments[1] == GitEnvironment.EditorArgument;
    }

    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return RunAsync(
                args,
                Environment.GetEnvironmentVariable(GitEnvironment.EditorPipeVariable),
                Environment.GetEnvironmentVariable(GitEnvironment.OperationIdVariable),
                ConnectTimeout
            )
            .GetAwaiter()
            .GetResult();
    }

    // args are Main's arguments: the marker (optional here), then the one file git asks to edit.
    internal static async Task<int> RunAsync(string[] args, string? pipeName, string? operationId, TimeSpan connectTimeout)
    {
        var files = args.Length > 0 && args[0] == GitEnvironment.EditorArgument ? args[1..] : args;
        if (string.IsNullOrEmpty(pipeName) || files.Length != 1 || string.IsNullOrEmpty(files[0]))
            return 1;

        try
        {
            // git passes an absolute path; a relative one would be relative to git's directory, which the helper
            // inherits, so the host always receives a full path.
            var path = Path.GetFullPath(files[0]);
            var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            );
            await using (pipe.ConfigureAwait(false))
            {
                await pipe.ConnectAsync((int)connectTimeout.TotalMilliseconds).ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(pipe, operationId ?? "", CancellationToken.None).ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(pipe, path, CancellationToken.None).ConfigureAwait(false);
                await pipe.FlushAsync().ConfigureAwait(false);

                // No response timeout: the user edits for as long as they need, and cancelling the git operation
                // kills this helper through the runner's job object.
                var status = new byte[1];
                await pipe.ReadExactlyAsync(status).ConfigureAwait(false);
                return status[0] == AskpassProtocol.Answered ? 0 : 1;
            }
        }
        catch (Exception exception)
            when (exception
                    is TimeoutException
                        or IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or OperationCanceledException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            return 1;
        }
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.EditorServerTests`
Expected: PASS, 12 tests.

- [ ] **Step 6: Check the timing-sensitive suite for flakiness**

Run this three times: `tools/test.sh Darkraise.Tests.Git.EditorServerTests`
Expected: PASS, 12 tests, every time. A failure in one run of three is a defect to fix, not a test to retry.

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise/Git/Editing/EditorServer.cs src/Darkraise/Git/Editing/EditorClient.cs tests/Darkraise.Tests/Git/EditorServerTests.cs
git add src/Darkraise/Git/Editing/EditorServer.cs src/Darkraise/Git/Editing/EditorClient.cs tests/Darkraise.Tests/Git/EditorServerTests.cs
git commit -m "feat(git): bridge editor requests over a named pipe"
```

---

### Task 6: One helper host for both bridges

**Files:**
- Modify: `tests/Darkraise.Tests.AskpassHost/Program.cs` (whole file)
- Test: `tests/Darkraise.Tests/Git/EditorHostTests.cs`

**Interfaces:**
- Consumes: `EditorServer`, `EditorClient` (Task 5); `EditorRequest`, `EditorRequestKind`, `IGitEditor` (Task 4); `GitInvocation.UseEditor` (Task 3); `GitRunnerOptions.EditorExecutable`, `EditorPipeName`, `GitEnvironment.EditorPipeVariable` (Task 2); F4's `AskpassServer`, `AskpassClient`, `IGitCredentialPrompt`, `CredentialPrompt`, the helper host exe; F0's `GitTestEnvironment` (Contracts)
- Produces: the helper host as an editor (Contracts, Task 6), used by Task 8

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

A real host is one executable for both bridges, so this test host becomes one too, and the tests prove it routes an editor request and an askpass prompt to the right server while both pipe variables are set, that a run with `UseEditor` reaches the host, and that a write without it never does even though the bridge is configured. F4's `AskpassHostTests` and `AskpassEndToEndTests` must keep passing.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/EditorHostTests.cs`:

```csharp
using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Credentials;
using Darkraise.Git.Editing;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

// The helper host is one executable for both bridges, as a real host is, so it must tell an editor request from an
// askpass prompt even though both see the same environment.
public sealed class EditorHostTests : IDisposable
{
    // The test project references Darkraise.Tests.AskpassHost, so the build copies its exe next to the tests.
    private static readonly string HostExe = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.AskpassHost.exe");

    // Bounds every edit, so a helper that never gets its answer fails the test instead of hanging it.
    private static readonly TimeSpan EditLimit = TimeSpan.FromSeconds(60);

    private readonly GitTestEnvironment _environment = new();

    private sealed class ScriptedEditor(Func<EditorRequest, string?> rewrite) : IGitEditor
    {
        public ConcurrentQueue<EditorRequest> Received { get; } = new();

        // Writes what rewrite returns; null declines the edit.
        public async Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken)
        {
            Received.Enqueue(request);
            var text = rewrite(request);
            if (text is null)
                return false;
            await File.WriteAllTextAsync(request.FilePath, text, cancellationToken);
            return true;
        }
    }

    private sealed class RecordingPrompt(string answer) : IGitCredentialPrompt
    {
        public ConcurrentQueue<CredentialPrompt> Received { get; } = new();

        public Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken)
        {
            Received.Enqueue(prompt);
            return Task.FromResult<string?>(answer);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunHostAsync(
        IReadOnlyList<string> arguments,
        string askpassPipe,
        string editorPipe
    )
    {
        var start = new ProcessStartInfo(HostExe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment[GitEnvironment.AskpassPipeVariable] = askpassPipe;
        start.Environment[GitEnvironment.EditorPipeVariable] = editorPipe;
        start.Environment[GitEnvironment.OperationIdVariable] = "op-host";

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
    public async Task The_host_routes_editor_requests_and_askpass_prompts_to_their_own_servers()
    {
        var message = Path.Combine(_environment.CreateDirectory("files"), "COMMIT_EDITMSG");
        await File.WriteAllTextAsync(message, "old\n");
        var editor = new ScriptedEditor(_ => "new\n");
        var prompt = new RecordingPrompt("alice");
        await using var editorServer = new EditorServer(editor) { EditTimeout = EditLimit };
        await using var askpassServer = new AskpassServer(prompt);
        editorServer.Start();
        askpassServer.Start();

        var edited = await RunHostAsync(["--darkraise-editor", message], askpassServer.PipeName, editorServer.PipeName);
        var asked = await RunHostAsync(["Username for 'https://example.com': "], askpassServer.PipeName, editorServer.PipeName);

        Assert.Equal((0, ""), edited);
        Assert.Equal("new\n", await File.ReadAllTextAsync(message));
        Assert.Equal(new EditorRequest("op-host", message, EditorRequestKind.CommitMessage), Assert.Single(editor.Received));
        Assert.Equal((0, "alice\n"), asked);
        Assert.Equal("Username for 'https://example.com': ", Assert.Single(prompt.Received).Text);
    }

    private GitRunner BridgedRunner(EditorServer server) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                EditorExecutable = HostExe,
                EditorPipeName = server.PipeName,
            }
        );

    [Fact]
    public async Task Git_asks_the_host_to_edit_a_commit_message()
    {
        var repository = await _environment.InitRepositoryAsync("tài liệu repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first subject");
        var editor = new ScriptedEditor(_ => "edited through the bridge\n");
        await using var server = new EditorServer(editor) { EditTimeout = EditLimit };
        server.Start();

        var result = await BridgedRunner(server)
            .RunAsync(
                new GitInvocation(repository, ["commit", "--amend"])
                {
                    IsRead = false,
                    OperationId = "op-amend",
                    UseEditor = true,
                }
            );

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("edited through the bridge", await _environment.GitAsync(repository, "log", "-1", "--format=%s"));
        var request = Assert.Single(editor.Received);
        Assert.Equal(("op-amend", EditorRequestKind.CommitMessage), (request.OperationId, request.Kind));
        Assert.EndsWith(
            Path.Combine("tài liệu repo", ".git", "COMMIT_EDITMSG"),
            request.FilePath,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task A_declined_edit_makes_git_abort()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first subject");
        await using var server = new EditorServer(new ScriptedEditor(_ => null)) { EditTimeout = EditLimit };
        server.Start();

        var result = await BridgedRunner(server)
            .RunAsync(new GitInvocation(repository, ["commit", "--amend"]) { IsRead = false, UseEditor = true });

        Assert.False(result.Success);
        Assert.Contains("problem with the editor", result.StandardError);
        Assert.Equal("first subject", await _environment.GitAsync(repository, "log", "-1", "--format=%s"));
    }

    [Fact]
    public async Task A_write_that_did_not_opt_in_never_reaches_the_host()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first subject");
        var editor = new ScriptedEditor(_ => "must not be used\n");
        await using var server = new EditorServer(editor) { EditTimeout = EditLimit };
        server.Start();

        var result = await BridgedRunner(server)
            .RunAsync(new GitInvocation(repository, ["commit", "--amend"]) { IsRead = false });

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("first subject", await _environment.GitAsync(repository, "log", "-1", "--format=%s"));
        Assert.Empty(editor.Received);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.EditorHostTests`
Expected: 2 of 4 tests fail. `The_host_routes_editor_requests_and_askpass_prompts_to_their_own_servers` fails because F4's host answers the editor request as an askpass prompt, and `Git_asks_the_host_to_edit_a_commit_message` fails because that host exits 2 without the askpass variable, so git reports "problem with the editor". `A_declined_edit_makes_git_abort` already passes for the same reason and starts to mean something after Step 4; `A_write_that_did_not_opt_in_never_reaches_the_host` passes before and after, because Task 3 already keeps such a run on the `true` editor.

- [ ] **Step 3: Check the host**

Run: `cat tests/Darkraise.Tests.AskpassHost/Program.cs`
Expected, exactly F4 Task 16's file:

```csharp
using Darkraise.Git.Credentials;

// Stands in for a host executable in the askpass tests: the helper check runs before anything else.
if (AskpassClient.IsHelperInvocation())
    return AskpassClient.Run(args);

Console.Error.WriteLine("Darkraise.Tests.AskpassHost only runs as an askpass helper.");
return 2;
```

Anything else means F4's host changed: stop and report it.

- [ ] **Step 4: Route editor requests first**

Replace the whole of `tests/Darkraise.Tests.AskpassHost/Program.cs` with:

```csharp
using Darkraise.Git.Credentials;
using Darkraise.Git.Editing;

// Stands in for a host executable in the askpass and editor tests: the helper checks run before anything else, the
// editor's first, because an editor helper also inherits the askpass variables.
if (EditorClient.IsHelperInvocation())
    return EditorClient.Run(args);
if (AskpassClient.IsHelperInvocation())
    return AskpassClient.Run(args);

Console.Error.WriteLine("Darkraise.Tests.AskpassHost only runs as an askpass or editor helper.");
return 2;
```

- [ ] **Step 5: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.EditorHostTests
tools/test.sh Darkraise.Tests.Git.AskpassHostTests
tools/test.sh Darkraise.Tests.Git.AskpassEndToEndTests
```

Expected: PASS, 4 tests; then F4's host tests still PASS, 2 tests, and F4's end-to-end tests still PASS, 3 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format tests/Darkraise.Tests.AskpassHost/Program.cs tests/Darkraise.Tests/Git/EditorHostTests.cs
git add tests/Darkraise.Tests.AskpassHost/Program.cs tests/Darkraise.Tests/Git/EditorHostTests.cs
git commit -m "test(git): let the helper host serve as git's editor"
```

---

### Task 7: Rebase to-do lists

**Files:**
- Create: `src/Darkraise/Git/Rebase/RebaseTodo.cs`
- Test: `tests/Darkraise.Tests/Git/RebaseTodoTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `RebaseAction`, `RebaseTodoItem`, `RebaseTodo` and their field semantics (Contracts, Task 7), used by Task 8 and by Sourced plan A5's to-do editor

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

The fixtures are to-do lists git 2.53 wrote on 2026-10-06 (Assumptions); Task 8 adds a live capture.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/RebaseTodoTests.cs`:

```csharp
using Darkraise.Git.Rebase;

namespace Darkraise.Tests.Git;

public sealed class RebaseTodoTests
{
    // Captured from git 2.53.0 on 2026-10-06: `rebase -i --rebase-merges --update-refs --autosquash --exec "make test"`
    // over a merged side branch, with fixup!/amend!/squash! commits and a second branch in the range.
    private const string RebaseMerges =
        "label onto\n"
        + "\n"
        + "# Branch side\n"
        + "reset onto\n"
        + "pick 1da5d73 # side work\n"
        + "exec make test\n"
        + "update-ref refs/heads/side\n"
        + "\n"
        + "label side\n"
        + "\n"
        + "reset onto\n"
        + "pick ac5573a # commit a\n"
        + "exec make test\n"
        + "pick f8903f0 # commit b\n"
        + "squash cf2736d # squash! commit b\n"
        + "exec make test\n"
        + "update-ref refs/heads/stack-1\n"
        + "\n"
        + "merge -C e6a32a5 side # Merge branch 'side'\n"
        + "exec make test\n"
        + "pick 8374c8f # commit c\n"
        + "fixup b757b01 # fixup! commit c\n"
        + "fixup -C 4e83c68 # amend! commit c\n"
        + "exec make test\n"
        + "\n"
        + "# Rebase 0042955..cf2736d onto 0042955 (19 commands)\n"
        + "#\n"
        + "# Commands:\n"
        + "# p, pick <commit> = use commit\n"
        + "# r, reword <commit> = use commit, but edit the commit message\n"
        + "# e, edit <commit> = use commit, but stop for amending\n"
        + "# s, squash <commit> = use commit, but meld into previous commit\n"
        + "# f, fixup [-C | -c] <commit> = like \"squash\" but keep only the previous\n"
        + "#                    commit's log message, unless -C is used, in which case\n"
        + "#                    keep only this commit's message; -c is same as -C but\n"
        + "#                    opens the editor\n"
        + "# x, exec <command> = run command (the rest of the line) using shell\n"
        + "# b, break = stop here (continue rebase later with 'git rebase --continue')\n"
        + "# d, drop <commit> = remove commit\n"
        + "# l, label <label> = label current HEAD with a name\n"
        + "# t, reset <label> = reset HEAD to a label\n"
        + "# m, merge [-C <commit> | -c <commit>] <label> [# <oneline>]\n"
        + "#         create a merge commit using the original merge commit's\n"
        + "#         message (or the oneline, if no original merge commit was\n"
        + "#         specified); use -c <commit> to reword the commit message\n"
        + "# u, update-ref <ref> = track a placeholder for the <ref> to be updated\n"
        + "#                       to this position in the new commits. The <ref> is\n"
        + "#                       updated at the end of the rebase\n"
        + "#\n"
        + "# These lines can be re-ordered; they are executed from top to bottom.\n"
        + "#\n"
        + "# If you remove a line here THAT COMMIT WILL BE LOST.\n"
        + "#\n"
        + "# However, if you remove everything, the rebase will be aborted.\n"
        + "#\n";

    // Captured the same day from `rebase -i --rebase-merges=rebase-cousins --root` (help comments cut).
    private const string Root =
        "label onto\n"
        + "\n"
        + "# Branch side\n"
        + "reset onto\n"
        + "pick 0042955 # base\n"
        + "label branch-point\n"
        + "pick 1da5d73 # side work\n"
        + "label side\n"
        + "\n"
        + "reset branch-point # base\n"
        + "pick ac5573a # commit a\n"
        + "pick f8903f0 # commit b\n"
        + "merge -C e6a32a5 side # Merge branch 'side'\n"
        + "pick 8374c8f # commit c\n"
        + "pick b757b01 # fixup! commit c\n"
        + "pick 4e83c68 # amend! commit c\n"
        + "pick cf2736d # squash! commit b\n"
        + "\n"
        + "# Rebase cf2736d onto 806481e (14 commands)\n"
        + "#\n";

    // Captured with -c rebase.abbreviateCommands=true -c core.commentChar=';' (help comments cut).
    private const string Abbreviated =
        "p 8374c8f # commit c\n"
        + "f b757b01 # fixup! commit c\n"
        + "f -C 4e83c68 # amend! commit c\n"
        + "p cf2736d # squash! commit b\n"
        + "\n"
        + "; Rebase e6a32a5..cf2736d onto e6a32a5 (4 commands)\n"
        + ";\n";

    private static RebaseTodoItem Item(
        RebaseAction action,
        string? sha = null,
        string? subject = null,
        string? argument = null
    ) => new(action, sha, subject, argument);

    private static string CommandLines(string text) =>
        string.Concat(text.Split('\n').Where(line => line.Length > 0 && char.IsAsciiLetter(line[0])).Select(line => line + "\n"));

    [Fact]
    public void A_rebase_merges_list_is_parsed_line_by_line()
    {
        var items = RebaseTodo.Parse(RebaseMerges);

        Assert.Equal(
            new[]
            {
                Item(RebaseAction.Label, argument: "onto"),
                Item(RebaseAction.Reset, argument: "onto"),
                Item(RebaseAction.Pick, "1da5d73", "side work"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.UpdateRef, argument: "refs/heads/side"),
                Item(RebaseAction.Label, argument: "side"),
                Item(RebaseAction.Reset, argument: "onto"),
                Item(RebaseAction.Pick, "ac5573a", "commit a"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.Pick, "f8903f0", "commit b"),
                Item(RebaseAction.Squash, "cf2736d", "squash! commit b"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.UpdateRef, argument: "refs/heads/stack-1"),
                Item(RebaseAction.Merge, "e6a32a5", "Merge branch 'side'", "-C side"),
                Item(RebaseAction.Exec, argument: "make test"),
                Item(RebaseAction.Pick, "8374c8f", "commit c"),
                Item(RebaseAction.Fixup, "b757b01", "fixup! commit c"),
                Item(RebaseAction.Fixup, "4e83c68", "amend! commit c", "-C"),
                Item(RebaseAction.Exec, argument: "make test"),
            },
            items
        );
    }

    [Theory]
    [InlineData(RebaseMerges)]
    [InlineData(Root)]
    public void Formatting_gits_own_lists_gives_back_their_command_lines(string captured)
    {
        var items = RebaseTodo.Parse(captured);

        var formatted = RebaseTodo.Format(items);

        Assert.Equal(CommandLines(captured), formatted);
        Assert.Equal(items, RebaseTodo.Parse(formatted));
    }

    [Fact]
    public void A_reset_keeps_its_subject()
    {
        var items = RebaseTodo.Parse(Root);

        Assert.Equal(14, items.Count);
        Assert.Equal(Item(RebaseAction.Reset, subject: "base", argument: "branch-point"), items[6]);
    }

    [Fact]
    public void Abbreviated_commands_and_another_comment_character_read_the_same()
    {
        var items = RebaseTodo.Parse(Abbreviated);

        Assert.Equal(
            new[]
            {
                Item(RebaseAction.Pick, "8374c8f", "commit c"),
                Item(RebaseAction.Fixup, "b757b01", "fixup! commit c"),
                Item(RebaseAction.Fixup, "4e83c68", "amend! commit c", "-C"),
                Item(RebaseAction.Pick, "cf2736d", "squash! commit b"),
            },
            items
        );
        Assert.Equal(
            "pick 8374c8f # commit c\nfixup b757b01 # fixup! commit c\nfixup -C 4e83c68 # amend! commit c\npick cf2736d # squash! commit b\n",
            RebaseTodo.Format(items)
        );
    }

    [Fact]
    public void Every_command_and_operand_form_round_trips()
    {
        const string text =
            "reword 1111111 # first\n"
            + "edit 2222222 # second\n"
            + "drop 3333333 # third\n"
            + "fixup -c 4444444 # fourth\n"
            + "break\n"
            + "exec echo hi # not a comment\n"
            + "merge -c 5555555 topic # Merge topic\n"
            + "merge -C 6666666 one two # Merge branches 'one' and 'two'\n"
            + "merge feature # Merge feature\n"
            + "merge plain\n"
            + "pick 7777777\n";

        var items = RebaseTodo.Parse(text);

        Assert.Equal(
            new[]
            {
                Item(RebaseAction.Reword, "1111111", "first"),
                Item(RebaseAction.Edit, "2222222", "second"),
                Item(RebaseAction.Drop, "3333333", "third"),
                Item(RebaseAction.Fixup, "4444444", "fourth", "-c"),
                Item(RebaseAction.Break),
                Item(RebaseAction.Exec, argument: "echo hi # not a comment"),
                Item(RebaseAction.Merge, "5555555", "Merge topic", "-c topic"),
                Item(RebaseAction.Merge, "6666666", "Merge branches 'one' and 'two'", "-C one two"),
                Item(RebaseAction.Merge, null, "Merge feature", "feature"),
                Item(RebaseAction.Merge, argument: "plain"),
                Item(RebaseAction.Pick, "7777777"),
            },
            items
        );
        Assert.Equal(text, RebaseTodo.Format(items));
    }

    [Fact]
    public void Subjects_without_a_hash_crlf_lines_and_indentation_are_accepted()
    {
        var items = RebaseTodo.Parse("  pick 1111111 an old style subject\r\n\tsquash 2222222\r\n");

        Assert.Equal(
            new[] { Item(RebaseAction.Pick, "1111111", "an old style subject"), Item(RebaseAction.Squash, "2222222") },
            items
        );
    }

    [Fact]
    public void Noop_and_comment_only_lists_are_empty_and_an_empty_list_formats_as_nothing()
    {
        Assert.Empty(RebaseTodo.Parse("noop\n\n# Rebase 29183e6..d4a6cdb onto 29183e6 (1 command)\n#\n"));
        Assert.Empty(RebaseTodo.Parse(""));
        Assert.Equal("", RebaseTodo.Format([]));
    }

    [Theory]
    [InlineData("frobnicate 1234567", "Line 1: unknown rebase command 'frobnicate'.")]
    [InlineData("pick 1111111\npick", "Line 2: expected a commit.")]
    [InlineData("exec", "Line 1: expected a command.")]
    [InlineData("label   ", "Line 1: expected a name.")]
    [InlineData("merge -C 1234567", "Line 1: merge needs a label.")]
    [InlineData("1234567 pick", "Line 1: unknown rebase command '1234567'.")]
    public void Malformed_lines_are_rejected_with_their_line_number(string text, string message)
    {
        Assert.Equal(message, Assert.Throws<FormatException>(() => RebaseTodo.Parse(text)).Message);
    }

    [Fact]
    public void Items_that_git_could_not_read_are_refused()
    {
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Pick)]));
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Fixup, "1234567", argument: "-x")]));
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Exec, argument: "a\nb")]));
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Pick, "1234567", "two\nlines")]));
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([Item(RebaseAction.Merge, "1234567")]));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.RebaseTodoTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Rebase` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Rebase/RebaseTodo.cs`:

```csharp
using System.Text;

namespace Darkraise.Git.Rebase;

public enum RebaseAction
{
    Pick,
    Reword,
    Edit,
    Squash,
    Fixup,
    Drop,
    Exec,
    Break,
    Label,
    Reset,
    Merge,
    UpdateRef,
}

// Sha is the commit operand; Subject the text after "#"; Argument the rest: "-C"/"-c" for fixup, the command for
// exec, the label for label and reset, the ref for update-ref, and for merge the labels, preceded by "-C " or "-c "
// when the line names a commit.
public sealed record RebaseTodoItem(RebaseAction Action, string? Sha, string? Subject, string? Argument);

// The interactive rebase to-do list, as git 2.40-2.53 writes and reads it. Comments and blank lines are dropped.
public static class RebaseTodo
{
    public static IReadOnlyList<RebaseTodoItem> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var items = new List<RebaseTodoItem>();
        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].TrimEnd('\r').TrimStart(' ', '\t');
            // A command starts with a letter; any other first character is core.commentChar ('#' unless the user
            // changed it).
            if (line.Length == 0 || !char.IsAsciiLetterOrDigit(line[0]))
                continue;

            var blank = line.IndexOfAny([' ', '\t']);
            var word = blank < 0 ? line : line[..blank];
            var rest = blank < 0 ? "" : line[blank..].TrimStart(' ', '\t');
            // git writes "noop" for an empty list; it does nothing.
            if (word == "noop")
                continue;
            if (!TryParseAction(word, out var action))
                throw new FormatException($"Line {index + 1}: unknown rebase command '{word}'.");
            items.Add(ParseItem(action, rest, index + 1));
        }

        return items;
    }

    // One line per item with the full command names. An empty list gives empty text, which makes git abort the
    // rebase ("nothing to do"); writing "noop" instead would drop every commit.
    public static string Format(IReadOnlyList<RebaseTodoItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var text = new StringBuilder();
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            text.Append(FormatItem(item)).Append('\n');
        }
        return text.ToString();
    }

    private static RebaseTodoItem ParseItem(RebaseAction action, string rest, int lineNumber)
    {
        switch (action)
        {
            case RebaseAction.Pick or RebaseAction.Reword or RebaseAction.Edit or RebaseAction.Squash or RebaseAction.Drop:
            {
                var (sha, subject) = SplitCommit(rest, lineNumber);
                return new RebaseTodoItem(action, sha, subject, null);
            }
            case RebaseAction.Fixup:
            {
                string? flag = null;
                if (rest.Length > 2 && rest[0] == '-' && rest[1] is 'C' or 'c' && rest[2] is ' ' or '\t')
                {
                    flag = rest[..2];
                    rest = rest[2..].TrimStart(' ', '\t');
                }
                var (sha, subject) = SplitCommit(rest, lineNumber);
                return new RebaseTodoItem(action, sha, subject, flag);
            }
            case RebaseAction.Exec:
                return new RebaseTodoItem(action, null, null, Required(rest, lineNumber, "a command"));
            case RebaseAction.Break:
                return new RebaseTodoItem(action, null, null, null);
            case RebaseAction.Label:
            case RebaseAction.UpdateRef:
                return new RebaseTodoItem(action, null, null, Required(rest.TrimEnd(), lineNumber, "a name"));
            case RebaseAction.Reset:
            {
                var (operands, subject) = SplitComment(rest);
                var label = operands.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                return new RebaseTodoItem(action, null, subject, Required(label ?? "", lineNumber, "a label"));
            }
            default:
            {
                var (operands, subject) = SplitComment(rest);
                var words = operands.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (words.Length >= 3 && words[0] is "-C" or "-c")
                    return new RebaseTodoItem(action, words[1], subject, $"{words[0]} {string.Join(' ', words[2..])}");
                if (words.Length == 0 || words[0].StartsWith('-'))
                    throw new FormatException($"Line {lineNumber}: merge needs a label.");
                return new RebaseTodoItem(action, null, subject, string.Join(' ', words));
            }
        }
    }

    private static string FormatItem(RebaseTodoItem item)
    {
        var name = Name(item.Action);
        return item.Action switch
        {
            RebaseAction.Pick or RebaseAction.Reword or RebaseAction.Edit or RebaseAction.Squash or RebaseAction.Drop =>
                $"{name} {Require(item.Sha, item)}{Comment(item.Subject)}",
            RebaseAction.Fixup => $"{name}{FixupFlag(item)} {Require(item.Sha, item)}{Comment(item.Subject)}",
            RebaseAction.Exec or RebaseAction.Label or RebaseAction.UpdateRef => $"{name} {Require(item.Argument, item)}",
            RebaseAction.Break => name,
            RebaseAction.Reset => $"{name} {Require(item.Argument, item)}{Comment(item.Subject)}",
            _ => $"{name} {MergeOperands(item)}{Comment(item.Subject)}",
        };
    }

    private static string FixupFlag(RebaseTodoItem item) =>
        item.Argument switch
        {
            null => "",
            "-C" or "-c" => " " + item.Argument,
            _ => throw new ArgumentException($"A fixup's argument is -C, -c or null, not '{item.Argument}'."),
        };

    private static string MergeOperands(RebaseTodoItem item)
    {
        var argument = Require(item.Argument, item);
        if (item.Sha is null)
            return argument;
        var flag = argument.StartsWith("-c ", StringComparison.Ordinal) ? "-c" : "-C";
        var labels =
            argument.StartsWith("-C ", StringComparison.Ordinal) || argument.StartsWith("-c ", StringComparison.Ordinal)
                ? argument[3..]
                : argument;
        return $"{flag} {Require(item.Sha, item)} {labels}";
    }

    private static string Comment(string? subject) => subject is null ? "" : " # " + Clean(subject);

    private static string Require(string? value, RebaseTodoItem item)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"A {Name(item.Action)} item is missing an operand: {item}.");
        return Clean(value);
    }

    private static string Clean(string value) =>
        value.Contains('\n') || value.Contains('\r')
            ? throw new ArgumentException("A to-do item cannot hold a line break.")
            : value;

    // "<sha>", "<sha> <subject>" or "<sha> # <subject>" (git 2.53 writes the last form).
    private static (string Sha, string? Subject) SplitCommit(string rest, int lineNumber)
    {
        var blank = rest.IndexOfAny([' ', '\t']);
        var sha = Required(blank < 0 ? rest : rest[..blank], lineNumber, "a commit");
        var subject = blank < 0 ? "" : rest[blank..].Trim(' ', '\t');
        if (subject.StartsWith('#'))
            subject = subject[1..].TrimStart(' ', '\t');
        return (sha, subject.Length == 0 ? null : subject);
    }

    // Splits "<operands> # <subject>" at the first '#' that starts a word.
    private static (string Operands, string? Subject) SplitComment(string rest)
    {
        for (var i = 0; i < rest.Length; i++)
        {
            if (rest[i] == '#' && (i == 0 || rest[i - 1] is ' ' or '\t'))
            {
                var subject = rest[(i + 1)..].Trim(' ', '\t');
                return (rest[..i].Trim(' ', '\t'), subject.Length == 0 ? null : subject);
            }
        }
        return (rest.Trim(' ', '\t'), null);
    }

    private static string Required(string value, int lineNumber, string what) =>
        value.Length == 0 ? throw new FormatException($"Line {lineNumber}: expected {what}.") : value;

    private static string Name(RebaseAction action) =>
        action switch
        {
            RebaseAction.Pick => "pick",
            RebaseAction.Reword => "reword",
            RebaseAction.Edit => "edit",
            RebaseAction.Squash => "squash",
            RebaseAction.Fixup => "fixup",
            RebaseAction.Drop => "drop",
            RebaseAction.Exec => "exec",
            RebaseAction.Break => "break",
            RebaseAction.Label => "label",
            RebaseAction.Reset => "reset",
            RebaseAction.Merge => "merge",
            RebaseAction.UpdateRef => "update-ref",
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };

    // The full names and the one-letter forms rebase.abbreviateCommands writes.
    private static bool TryParseAction(string word, out RebaseAction action)
    {
        RebaseAction? parsed = word switch
        {
            "pick" or "p" => RebaseAction.Pick,
            "reword" or "r" => RebaseAction.Reword,
            "edit" or "e" => RebaseAction.Edit,
            "squash" or "s" => RebaseAction.Squash,
            "fixup" or "f" => RebaseAction.Fixup,
            "drop" or "d" => RebaseAction.Drop,
            "exec" or "x" => RebaseAction.Exec,
            "break" or "b" => RebaseAction.Break,
            "label" or "l" => RebaseAction.Label,
            "reset" or "t" => RebaseAction.Reset,
            "merge" or "m" => RebaseAction.Merge,
            "update-ref" or "u" => RebaseAction.UpdateRef,
            _ => null,
        };
        action = parsed ?? default;
        return parsed is not null;
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.RebaseTodoTests`
Expected: PASS, 15 tests (8 theory rows, 7 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Rebase/RebaseTodo.cs tests/Darkraise.Tests/Git/RebaseTodoTests.cs
git add src/Darkraise/Git/Rebase/RebaseTodo.cs tests/Darkraise.Tests/Git/RebaseTodoTests.cs
git commit -m "feat(git): parse and format rebase to-do lists"
```

---

### Task 8: Interactive rebase through the bridge

**Files:**
- Create: `src/Darkraise/Git/Rebase/GitInteractiveRebase.cs`
- Test: `tests/Darkraise.Tests/Git/GitInteractiveRebaseTests.cs`

**Interfaces:**
- Consumes: `RebaseTodo`, `RebaseTodoItem`, `RebaseAction` (Task 7); `EditorServer` (Task 5); `IGitEditor`, `EditorRequest`, `EditorRequestKind` (Task 4); the helper host as editor (Task 6); `GitInvocation.UseEditor` (Task 3); `GitRunnerOptions.EditorExecutable`, `EditorPipeName` (Task 2); F4's `GitOperationResult`, `GitErrorKind`; F3's `OperationStateReader`, `OperationKind`; F0's `GitTestEnvironment` (Contracts)
- Produces: `GitInteractiveRebase` (Contracts, Task 8)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

Every test runs real git, which starts the helper host as its sequence editor and editor; the host asks the in-process `EditorServer`, whose `IGitEditor` test double rewrites the files with `RebaseTodo`. Each test server bounds edits at 60 seconds (`EditTimeout`), so a broken reply fails rather than hangs. `Continuing_after_a_conflict_asks_the_host_for_the_reworded_message` proves `ContinueAsync` opts in; the suite takes about 15 seconds.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitInteractiveRebaseTests.cs`:

```csharp
using System.Collections.Concurrent;
using Darkraise.Git.Editing;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Rebase;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

// Every rebase here runs real git, which starts the helper host as its sequence editor and editor; the host asks
// the in-process EditorServer, whose IGitEditor rewrites the files.
public sealed class GitInteractiveRebaseTests : IDisposable
{
    private static readonly string HostExe = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.AskpassHost.exe");

    private readonly GitTestEnvironment _environment = new();

    // Bounds every edit, so a helper that never gets its answer fails the test instead of hanging it.
    private static EditorServer Server(IGitEditor editor) => new(editor) { EditTimeout = TimeSpan.FromSeconds(60) };

    // Rewrites the to-do list with `todo` (null declines) and each message with `message` (null declines).
    private sealed class RebaseEditor(
        Func<IReadOnlyList<RebaseTodoItem>, IReadOnlyList<RebaseTodoItem>?> todo,
        Func<string, string?>? message = null
    ) : IGitEditor
    {
        public ConcurrentQueue<(EditorRequest Request, string Text)> Received { get; } = new();

        public async Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken)
        {
            var text = await File.ReadAllTextAsync(request.FilePath, cancellationToken);
            Received.Enqueue((request, text));
            string? replacement;
            if (request.Kind == EditorRequestKind.RebaseTodo)
                replacement = todo(RebaseTodo.Parse(text)) is { } items ? RebaseTodo.Format(items) : null;
            else
                replacement = message is null ? text : message(text);
            if (replacement is null)
                return false;
            await File.WriteAllTextAsync(request.FilePath, replacement, cancellationToken);
            return true;
        }
    }

    private GitRunner BridgedRunner(EditorServer server) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                EditorExecutable = HostExe,
                EditorPipeName = server.PipeName,
            }
        );

    // main: base, then "commit a" to "commit d", each adding its own file.
    private async Task<(string Repository, RepositoryLayout Layout, string Base)> FourCommitsAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        foreach (var name in new[] { "a", "b", "c", "d" })
            await _environment.CommitFileAsync(repository, $"{name}.txt", $"{name}\n", $"commit {name}");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout, baseSha);
    }

    private async Task<string[]> SubjectsAsync(string repository) =>
        (await _environment.GitAsync(repository, "log", "--format=%s")).Split('\n');

    private static RebaseTodoItem Find(IReadOnlyList<RebaseTodoItem> items, string subject) =>
        items.Single(item => item.Subject == subject);

    private async Task<(GitOperationResult Result, RebaseEditor Editor)> RebaseAsync(
        RepositoryLayout layout,
        string upstream,
        Func<IReadOnlyList<RebaseTodoItem>, IReadOnlyList<RebaseTodoItem>?> todo,
        Func<string, string?>? message = null,
        bool autoStash = false
    )
    {
        var editor = new RebaseEditor(todo, message);
        await using var server = Server(editor);
        server.Start();
        var result = await GitInteractiveRebase.StartAsync(BridgedRunner(server), layout, upstream, autoStash);
        return (result, editor);
    }

    [Fact]
    public async Task Commits_are_reordered_and_dropped_as_the_host_rewrote_the_list()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();

        var (result, editor) = await RebaseAsync(
            layout,
            baseSha,
            items =>
                [
                    Find(items, "commit c"),
                    Find(items, "commit a"),
                    Find(items, "commit b") with
                    {
                        Action = RebaseAction.Drop,
                    },
                    Find(items, "commit d"),
                ]
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "commit d", "commit a", "commit c", "base" }, await SubjectsAsync(repository));
        Assert.False(File.Exists(Path.Combine(repository, "b.txt")));
        var (request, text) = Assert.Single(editor.Received);
        Assert.Equal(EditorRequestKind.RebaseTodo, request.Kind);
        Assert.EndsWith(Path.Combine("rebase-merge", "git-rebase-todo"), request.FilePath);
        Assert.Equal(
            new[] { "commit a", "commit b", "commit c", "commit d" },
            RebaseTodo.Parse(text).Select(item => item.Subject)
        );
    }

    [Fact]
    public async Task A_reword_asks_the_host_for_the_new_message()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();

        var (result, editor) = await RebaseAsync(
            layout,
            baseSha,
            items => [.. items.Select(item => item.Subject == "commit a" ? item with { Action = RebaseAction.Reword } : item)],
            text => text.StartsWith("commit a\n", StringComparison.Ordinal) ? "a, reworded\n" : null
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "commit d", "commit c", "commit b", "a, reworded", "base" }, await SubjectsAsync(repository));
        Assert.Equal(
            new[] { EditorRequestKind.RebaseTodo, EditorRequestKind.CommitMessage },
            editor.Received.Select(received => received.Request.Kind)
        );
        Assert.EndsWith("COMMIT_EDITMSG", editor.Received.Last().Request.FilePath);
    }

    [Fact]
    public async Task A_squash_combines_two_commits_under_the_message_the_host_writes()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();

        var (result, editor) = await RebaseAsync(
            layout,
            baseSha,
            items => [.. items.Select(item => item.Subject == "commit b" ? item with { Action = RebaseAction.Squash } : item)],
            text => text.Contains("# This is a combination of 2 commits.", StringComparison.Ordinal) ? "a and b\n" : null
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "commit d", "commit c", "a and b", "base" }, await SubjectsAsync(repository));
        Assert.Equal("a.txt\nb.txt", await _environment.GitAsync(repository, "show", "--name-only", "--format=", "HEAD~2"));
        Assert.Equal(2, editor.Received.Count);
    }

    [Fact]
    public async Task A_declined_list_aborts_before_anything_changes()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var (result, _) = await RebaseAsync(layout, baseSha, _ => null);

        Assert.False(result.Success);
        Assert.Contains("problem with the editor", result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task An_emptied_list_aborts_with_nothing_to_do()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var (result, _) = await RebaseAsync(layout, baseSha, _ => []);

        Assert.False(result.Success);
        Assert.Contains("nothing to do", result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task An_edit_item_stops_with_the_rebase_in_progress()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();

        var (result, _) = await RebaseAsync(
            layout,
            baseSha,
            items => [.. items.Select(item => item.Subject == "commit a" ? item with { Action = RebaseAction.Edit } : item)]
        );

        Assert.True(result.Success, result.Run.StandardError);
        var state = OperationStateReader.Read(layout);
        Assert.Equal((OperationKind.Rebase, 1, 4, "main"), (state.Kind, state.Step, state.Total, state.HeadName));
        await _environment.GitAsync(repository, "rebase", "--abort");
    }

    [Fact]
    public async Task A_reordering_that_conflicts_stops_as_a_conflict()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "f.txt", "0\n", "base");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n", "one");
        await _environment.CommitFileAsync(repository, "f.txt", "2\n", "two");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var (result, _) = await RebaseAsync(open.Layout, baseSha, items => [.. items.Reverse()]);

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        var state = OperationStateReader.Read(open.Layout);
        Assert.Equal((OperationKind.Rebase, 1, 2), (state.Kind, state.Step, state.Total));
        await _environment.GitAsync(repository, "rebase", "--abort");
    }

    [Fact]
    public async Task Local_changes_are_stashed_only_when_asked()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "d.txt"), "local change\n");

        var (refused, _) = await RebaseAsync(layout, baseSha, items => [.. items.Reverse()]);
        var (stashed, _) = await RebaseAsync(layout, baseSha, items => [.. items.Reverse()], autoStash: true);

        Assert.False(refused.Success);
        Assert.Contains("You have unstaged changes", refused.Run.StandardError);
        Assert.True(stashed.Success, stashed.Run.StandardError);
        Assert.Equal(new[] { "commit a", "commit b", "commit c", "commit d", "base" }, await SubjectsAsync(repository));
        Assert.Equal("local change\n", await File.ReadAllTextAsync(Path.Combine(repository, "d.txt")));
    }

    [Fact]
    public async Task A_rebase_with_nothing_to_replay_offers_noop_and_succeeds_unchanged()
    {
        var (repository, layout, _) = await FourCommitsAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var received = new ConcurrentQueue<string>();
        var editor = new DelegateEditor(
            async (request, token) =>
            {
                received.Enqueue(await File.ReadAllTextAsync(request.FilePath, token));
                return true;
            }
        );
        await using var server = Server(editor);
        server.Start();

        var result = await GitInteractiveRebase.StartAsync(BridgedRunner(server), layout, "HEAD", autoStash: false);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.StartsWith("noop\n", Assert.Single(received));
        Assert.Empty(RebaseTodo.Parse(received.Single()));
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
    }

    private sealed class DelegateEditor(Func<EditorRequest, CancellationToken, Task<bool>> edit) : IGitEditor
    {
        public Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken) =>
            edit(request, cancellationToken);
    }

    [Fact]
    public async Task A_list_git_writes_for_merges_and_branches_round_trips()
    {
        // base - side work (branch side) and base - a (branch stack) - merge of side - c on main.
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "side");
        await _environment.CommitFileAsync(repository, "s.txt", "s\n", "side work");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "commit a");
        await _environment.GitAsync(repository, "branch", "stack");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "Merge branch 'side'", "side");
        await _environment.CommitFileAsync(repository, "c.txt", "c\n", "commit c");
        var captured = new ConcurrentQueue<string>();
        await using var server = Server(
            new DelegateEditor(
                async (request, token) =>
                {
                    captured.Enqueue(await File.ReadAllTextAsync(request.FilePath, token));
                    return false;
                }
            )
        );
        server.Start();

        var result = await BridgedRunner(server)
            .RunAsync(
                new GitInvocation(repository, ["rebase", "-i", "--rebase-merges", "--update-refs", "--exec", "true", baseSha])
                {
                    IsRead = false,
                    UseEditor = true,
                }
            );

        Assert.False(result.Success);
        var text = Assert.Single(captured);
        var items = RebaseTodo.Parse(text);
        var commandLines = string.Concat(
            text.Split('\n').Where(line => line.Length > 0 && char.IsAsciiLetter(line[0])).Select(line => line + "\n")
        );
        Assert.Equal(commandLines, RebaseTodo.Format(items));
        Assert.Equal(items, RebaseTodo.Parse(RebaseTodo.Format(items)));
        Assert.Equal(
            new[]
            {
                RebaseAction.Pick,
                RebaseAction.Exec,
                RebaseAction.Label,
                RebaseAction.Reset,
                RebaseAction.Merge,
                RebaseAction.UpdateRef,
            },
            items.Select(item => item.Action).Distinct().Order()
        );
        Assert.Contains(new RebaseTodoItem(RebaseAction.UpdateRef, null, null, "refs/heads/stack"), items);
    }

    [Fact]
    public async Task Without_an_editor_bridge_the_rebase_is_refused()
    {
        var (_, layout, baseSha) = await FourCommitsAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitInteractiveRebase.StartAsync(_environment.Runner, layout, baseSha, autoStash: false)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitInteractiveRebase.ContinueAsync(_environment.Runner, layout)
        );
    }

    [Fact]
    public async Task Continuing_after_a_conflict_asks_the_host_for_the_reworded_message()
    {
        // work rewrites f.txt, main rewrites it differently, so rewording work onto main stops on a conflict first.
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "0\n", "base");
        await _environment.GitAsync(repository, "branch", "work");
        await _environment.CommitFileAsync(repository, "f.txt", "main\n", "main change");
        await _environment.GitAsync(repository, "checkout", "-q", "work");
        await _environment.CommitFileAsync(repository, "f.txt", "work\n", "work change");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var editor = new RebaseEditor(
            items => [.. items.Select(item => item with { Action = RebaseAction.Reword })],
            text => text.StartsWith("work change\n", StringComparison.Ordinal) ? "work, reworded after the conflict\n" : null
        );
        await using var server = Server(editor);
        server.Start();
        var runner = BridgedRunner(server);

        var started = await GitInteractiveRebase.StartAsync(runner, open.Layout, "main", autoStash: false);
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "main and work\n");
        await _environment.GitAsync(repository, "add", "f.txt");
        var continued = await GitInteractiveRebase.ContinueAsync(runner, open.Layout);

        Assert.Equal(GitErrorKind.Conflict, started.Error);
        Assert.True(continued.Success, continued.Run.StandardError);
        Assert.Equal(new[] { "work, reworded after the conflict", "main change", "base" }, await SubjectsAsync(repository));
        Assert.Equal(
            new[] { EditorRequestKind.RebaseTodo, EditorRequestKind.CommitMessage },
            editor.Received.Select(received => received.Request.Kind)
        );
        Assert.Equal(OperationKind.None, OperationStateReader.Read(open.Layout).Kind);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitInteractiveRebaseTests`
Expected: build fails with CS0103 (`GitInteractiveRebase` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Rebase/GitInteractiveRebase.cs`:

```csharp
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Rebase;

public static class GitInteractiveRebase
{
    // git hands the to-do list, then every reword or squash message, to the runner's editor bridge; the host edits
    // them with RebaseTodo. A declined or empty to-do list aborts before anything changes; an "edit" or "break" item,
    // or a conflict, leaves the rebase in progress for the host to continue, skip or abort.
    public static Task<GitOperationResult> StartAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string upstream,
        bool autoStash,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(upstream);
        return RunAsync(
            runner,
            layout,
            ["rebase", "--interactive", autoStash ? "--autostash" : "--no-autostash", "--end-of-options", upstream],
            cancellationToken
        );
    }

    // Resumes after a stop (a conflict the host resolved, an "edit" or "break" item). The rest of the to-do list may
    // still reword or squash, so this run opts in to the editor bridge too.
    public static Task<GitOperationResult> ContinueAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, ["rebase", "--continue"], cancellationToken);

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string[] arguments,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        if (runner.Options.EditorExecutable is null)
        {
            throw new InvalidOperationException(
                "An interactive rebase needs the runner's editor bridge (GitRunnerOptions.EditorExecutable)."
            );
        }

        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false, UseEditor = true },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitInteractiveRebaseTests`
Expected: PASS, 12 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Rebase/GitInteractiveRebase.cs tests/Darkraise.Tests/Git/GitInteractiveRebaseTests.cs
git add src/Darkraise/Git/Rebase/GitInteractiveRebase.cs tests/Darkraise.Tests/Git/GitInteractiveRebaseTests.cs
git commit -m "feat(git): start an interactive rebase via the bridge"
```

---

### Task 9: Conflict model and document builder

**Files:**
- Create: `src/Darkraise/Git/Conflicts/ConflictModel.cs`
- Create: `src/Darkraise/Git/Conflicts/ConflictDocumentBuilder.cs`
- Test: `tests/Darkraise.Tests/Git/ConflictDocumentBuilderTests.cs`

**Interfaces:**
- Consumes: F3's `TextDecoding` (Contracts)
- Produces: `ConflictFile`, `ConflictStages`, `ConflictRegionKind`, `ConflictRegion`, `ConflictDocument`, `BinaryConflictException`, `ConflictDocumentBuilder` (Contracts, Task 9), used by Tasks 10 and 11 and by Sourced plan A5's `MergeView`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

`ConflictDocumentBuilderTests.Shape` is `internal` because Task 10's tests reuse it: records compare lists by reference, so regions are compared through tuples of joined lines.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/ConflictDocumentBuilderTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Conflicts;

namespace Darkraise.Tests.Git;

public sealed class ConflictDocumentBuilderTests
{
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    // ConflictRegion holds lists, which records compare by reference, so regions are compared through this shape.
    internal static (ConflictRegionKind, string, string, string)[] Shape(IEnumerable<ConflictRegion> regions) =>
        [
            .. regions.Select(region =>
                (region.Kind, string.Join("|", region.Ours), string.Join("|", region.Base), string.Join("|", region.Theirs))
            ),
        ];

    [Fact]
    public void Diff3_output_becomes_common_and_conflict_regions()
    {
        // `git merge-file -p --diff3 --marker-size=12 -L ours -L base -L theirs` output (probe, 2026-10-06).
        const string merged =
            "ONE\ntwo\nthree\n<<<<<<<<<<<< ours\nfour main\n|||||||||||| base\nfour\n============\nfour topic\n>>>>>>>>>>>> theirs\nfive\nsix\n";

        var regions = ConflictDocumentBuilder.ParseMerged(merged, 12);

        Assert.Equal(
            new[]
            {
                (ConflictRegionKind.Common, "ONE|two|three", "ONE|two|three", "ONE|two|three"),
                (ConflictRegionKind.Conflict, "four main", "four", "four topic"),
                (ConflictRegionKind.Common, "five|six", "five|six", "five|six"),
            },
            Shape(regions)
        );
    }

    [Fact]
    public void Crlf_output_loses_its_carriage_returns_and_an_empty_side_stays_empty()
    {
        const string merged = "<<<<<<< ours\r\nTWO o\r\n||||||| base\r\n=======\r\n>>>>>>> theirs\r\nthree\r\n\r\n";

        var regions = ConflictDocumentBuilder.ParseMerged(merged, 7);

        Assert.Equal(
            new[] { (ConflictRegionKind.Conflict, "TWO o", "", ""), (ConflictRegionKind.Common, "three|", "three|", "three|") },
            Shape(regions)
        );
        Assert.Empty(regions[0].Base);
        Assert.Empty(regions[0].Theirs);
    }

    [Fact]
    public void Lines_that_only_look_like_shorter_markers_are_content()
    {
        const string merged =
            "=======\n<<<<<<<<< ours\n<<<<<<< ours\n||||||||| base\n=======\n=========\n>>>>>>> theirs\n>>>>>>>>> theirs\n";

        var regions = ConflictDocumentBuilder.ParseMerged(merged, 9);

        Assert.Equal(
            new[]
            {
                (ConflictRegionKind.Common, "=======", "=======", "======="),
                (ConflictRegionKind.Conflict, "<<<<<<< ours", "=======", ">>>>>>> theirs"),
            },
            Shape(regions)
        );
    }

    [Fact]
    public void Output_that_ends_inside_a_conflict_is_rejected()
    {
        Assert.Throws<FormatException>(() => ConflictDocumentBuilder.ParseMerged("<<<<<<< ours\na\n", 7));
    }

    [Fact]
    public void The_marker_is_longer_than_every_line_and_at_least_seven()
    {
        var stages = new ConflictStages(Bytes("short\n"), Bytes(new string('=', 40) + "\r\nx"), null);

        Assert.Equal(42, ConflictDocumentBuilder.MarkerSize(stages));
        Assert.Equal(7, ConflictDocumentBuilder.MarkerSize(new ConflictStages(Bytes("a\n"), Bytes(""), Bytes("b"))));
    }

    [Fact]
    public void A_missing_stage_makes_the_whole_file_one_conflict()
    {
        var addAdd = ConflictDocumentBuilder.WholeFile(new ConflictStages(null, Bytes("main\n"), Bytes("topic\n")));
        var deletedByThem = ConflictDocumentBuilder.WholeFile(
            new ConflictStages(Bytes("keep\nme\n"), Bytes("changed\r\nme\r\n"), null)
        );

        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "main", "", "topic") }, Shape(addAdd));
        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "changed|me", "keep|me", "") }, Shape(deletedByThem));
    }

    [Theory]
    [InlineData("a\r\nb\r\nc\n", "\r\n")]
    [InlineData("a\nb\r\nc\n", "\n")]
    [InlineData("a\r\nb\n", "\n")]
    [InlineData("no line break", "\n")]
    public void The_line_ending_is_the_one_most_lines_use(string content, string expected)
    {
        Assert.Equal(expected, ConflictDocumentBuilder.DetectLineEnding(Bytes(content)));
    }

    [Fact]
    public void Binary_stages_are_recognised()
    {
        Assert.True(ConflictDocumentBuilder.IsBinary(new ConflictStages(null, [0, 1, 2], Bytes("text"))));
        Assert.False(ConflictDocumentBuilder.IsBinary(new ConflictStages(Bytes("a"), Bytes("b"), null)));
    }

    [Fact]
    public void Splitting_keeps_empty_lines_but_not_the_final_line_break()
    {
        Assert.Equal(new[] { "a", "", "b" }, ConflictDocumentBuilder.SplitLines("a\n\nb\n"));
        Assert.Equal(new[] { "a", "b" }, ConflictDocumentBuilder.SplitLines("a\r\nb"));
        Assert.Empty(ConflictDocumentBuilder.SplitLines(""));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.ConflictDocumentBuilderTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Conflicts` does not exist).

- [ ] **Step 3: Write the model**

Create `src/Darkraise/Git/Conflicts/ConflictModel.cs`:

```csharp
namespace Darkraise.Git.Conflicts;

// Which index stages exist: 1 base, 2 ours, 3 theirs. A side that deleted the file has no stage.
public sealed record ConflictFile(string Path, bool HasBase, bool HasOurs, bool HasTheirs);

// The raw blob of each stage (repository form, before any end-of-line conversion); null when the stage is absent.
public sealed record ConflictStages(byte[]? Base, byte[]? Ours, byte[]? Theirs);

public enum ConflictRegionKind
{
    Common,
    Conflict,
}

// Lines carry no terminators. A Common region holds the merged text in all three lists.
public sealed record ConflictRegion(
    ConflictRegionKind Kind,
    IReadOnlyList<string> Ours,
    IReadOnlyList<string> Base,
    IReadOnlyList<string> Theirs
);

// LineEnding ("\n" or "\r\n") is the one the work-tree file uses, for joining a resolution's lines.
public sealed record ConflictDocument(string Path, IReadOnlyList<ConflictRegion> Regions, string LineEnding);

public sealed class BinaryConflictException(string path)
    : Exception($"'{path}' is a binary file, so its conflict cannot be shown as text; take one side instead.")
{
    public string Path { get; } = path;
}
```

- [ ] **Step 4: Write the builder**

Create `src/Darkraise/Git/Conflicts/ConflictDocumentBuilder.cs`:

```csharp
using Darkraise.Git.Diff;

namespace Darkraise.Git.Conflicts;

// Turns a conflict's stages, or git merge-file's diff3 output for them, into ConflictDocument regions.
internal static class ConflictDocumentBuilder
{
    internal const string OursLabel = "ours";
    internal const string BaseLabel = "base";
    internal const string TheirsLabel = "theirs";

    // Markers longer than every line of the three inputs can never be mistaken for content, however the file
    // happens to use runs of '<', '|', '=' or '>'.
    internal static int MarkerSize(ConflictStages stages)
    {
        ArgumentNullException.ThrowIfNull(stages);

        var longest = 0;
        foreach (var content in new[] { stages.Base, stages.Ours, stages.Theirs })
        {
            if (content is null)
                continue;
            var start = 0;
            for (var i = 0; i <= content.Length; i++)
            {
                if (i < content.Length && content[i] != (byte)'\n')
                    continue;
                longest = Math.Max(longest, i - start);
                start = i + 1;
            }
        }
        return Math.Max(7, longest + 1);
    }

    internal static bool IsBinary(ConflictStages stages) =>
        (stages.Base is { } b && TextDecoding.LooksBinary(b))
        || (stages.Ours is { } o && TextDecoding.LooksBinary(o))
        || (stages.Theirs is { } t && TextDecoding.LooksBinary(t));

    // A missing stage (add/add, modify/delete, both deleted) leaves nothing to merge line by line: the whole file
    // is one conflict, and an absent side is an empty list.
    internal static IReadOnlyList<ConflictRegion> WholeFile(ConflictStages stages) =>
        [new ConflictRegion(ConflictRegionKind.Conflict, Lines(stages.Ours), Lines(stages.Base), Lines(stages.Theirs))];

    // Reads `git merge-file -p --diff3 --marker-size=<markerSize> -L ours -L base -L theirs` output.
    internal static IReadOnlyList<ConflictRegion> ParseMerged(string merged, int markerSize)
    {
        ArgumentNullException.ThrowIfNull(merged);

        var open = new string('<', markerSize) + " " + OursLabel;
        var middle = new string('|', markerSize) + " " + BaseLabel;
        var separator = new string('=', markerSize);
        var close = new string('>', markerSize) + " " + TheirsLabel;

        var regions = new List<ConflictRegion>();
        var common = new List<string>();
        List<string> ours = [],
            @base = [],
            theirs = [];
        var section = 0; // 0 common, 1 ours, 2 base, 3 theirs
        foreach (var line in SplitLines(merged))
        {
            switch (section)
            {
                case 0 when line == open:
                    if (common.Count > 0)
                        regions.Add(new ConflictRegion(ConflictRegionKind.Common, common, common, common));
                    common = [];
                    ours = [];
                    section = 1;
                    break;
                case 0:
                    common.Add(line);
                    break;
                case 1 when line == middle:
                    @base = [];
                    section = 2;
                    break;
                case 1:
                    ours.Add(line);
                    break;
                case 2 when line == separator:
                    theirs = [];
                    section = 3;
                    break;
                case 2:
                    @base.Add(line);
                    break;
                case 3 when line == close:
                    regions.Add(new ConflictRegion(ConflictRegionKind.Conflict, ours, @base, theirs));
                    section = 0;
                    break;
                default:
                    theirs.Add(line);
                    break;
            }
        }

        if (section != 0)
            throw new FormatException("git merge-file output ended inside a conflict.");
        if (common.Count > 0)
            regions.Add(new ConflictRegion(ConflictRegionKind.Common, common, common, common));
        return regions;
    }

    // The ending most lines use; "\n" when there is a tie or no line break at all.
    internal static string DetectLineEnding(ReadOnlySpan<byte> content)
    {
        int crlf = 0,
            lf = 0;
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] != (byte)'\n')
                continue;
            if (i > 0 && content[i - 1] == (byte)'\r')
                crlf++;
            else
                lf++;
        }
        return crlf > lf ? "\r\n" : "\n";
    }

    internal static IReadOnlyList<string> Lines(byte[]? content) =>
        content is null ? [] : SplitLines(TextDecoding.Decode(content));

    // Splits on '\n' and drops one trailing '\r' per line; a final line break does not start another line.
    internal static List<string> SplitLines(string text)
    {
        var lines = new List<string>(text.Split('\n'));
        if (lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].EndsWith('\r'))
                lines[i] = lines[i][..^1];
        }
        return lines;
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.ConflictDocumentBuilderTests`
Expected: PASS, 12 tests (4 theory rows, 8 facts).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Conflicts/ConflictModel.cs src/Darkraise/Git/Conflicts/ConflictDocumentBuilder.cs tests/Darkraise.Tests/Git/ConflictDocumentBuilderTests.cs
git add src/Darkraise/Git/Conflicts tests/Darkraise.Tests/Git/ConflictDocumentBuilderTests.cs
git commit -m "feat(git): model three-way conflict documents"
```

---

### Task 10: Reading conflicts

**Files:**
- Create: `src/Darkraise/Git/Conflicts/GitConflicts.cs`
- Test: `tests/Darkraise.Tests/Git/GitConflictsTests.cs`

**Interfaces:**
- Consumes: `ConflictFile`, `ConflictStages`, `ConflictDocument`, `BinaryConflictException`, `ConflictDocumentBuilder` (Task 9); F4's `GitStatus`, `StatusOptions`, `FileState`, `GitIsolation.ExtraConfig`; F3's `TextDecoding`; F0's `GitRunner`, `GitInvocation`, `GitCommandException`, `RepositoryLayout`, `GitTestEnvironment` (Contracts)
- Produces: `GitConflicts.ListAsync`, `ReadStagesAsync`, `BuildDocumentAsync` (Contracts, Tasks 10 and 11); the test helpers `GitConflictsTests.ConflictedMergeAsync`, `MergeExpectingConflictAsync` and `WriteAsync` (`internal static`), used by Task 11

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

One merge in the test fixture produces every unmerged status code git has (Assumptions). Task 11 extends this file.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitConflictsTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Conflicts;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitConflictsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static (ConflictRegionKind, string, string, string)[] Shape(IEnumerable<ConflictRegion> regions) =>
        ConflictDocumentBuilderTests.Shape(regions);

    internal static async Task WriteAsync(string repository, string path, string content) =>
        await File.WriteAllBytesAsync(Path.Combine(repository, path), Encoding.UTF8.GetBytes(content));

    private async Task<RepositoryLayout> LayoutAsync(string repository, GitRunner? runner = null)
    {
        var open = await RepositoryLocator.OpenAsync(runner ?? _environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    // Merging topic into main conflicts in every way git 2.53 reported in the 2026-10-06 probe: content (text.txt,
    // bin.dat), add/add, modify/delete both ways, rename/delete and rename/rename.
    internal static async Task<string> ConflictedMergeAsync(GitTestEnvironment environment)
    {
        var repository = await environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "text.txt", "one\ntwo\nthree\n");
        await WriteAsync(repository, "moddel.txt", "keep\n");
        await WriteAsync(repository, "delmod.txt", "keep\n");
        await WriteAsync(repository, "ren.txt", "x\n");
        await WriteAsync(repository, "rr.txt", "r\nr\nr\nr\nr\nr\n");
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), [0, 1, (byte)'b']);
        await environment.GitAsync(repository, "add", "-A");
        await environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await environment.GitAsync(repository, "branch", "topic");

        await WriteAsync(repository, "text.txt", "one\nTWO main\nthree\n");
        await WriteAsync(repository, "addadd.txt", "main\n");
        await WriteAsync(repository, "moddel.txt", "changed main\n");
        await environment.GitAsync(repository, "rm", "-q", "delmod.txt", "ren.txt");
        await environment.GitAsync(repository, "mv", "rr.txt", "rr-main.txt");
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), [0, 1, (byte)'m']);
        await environment.GitAsync(repository, "add", "-A");
        await environment.GitAsync(repository, "commit", "-q", "-m", "main");

        await environment.GitAsync(repository, "checkout", "-q", "topic");
        await WriteAsync(repository, "text.txt", "one\nTWO topic\nthree\n");
        await WriteAsync(repository, "addadd.txt", "topic\n");
        await environment.GitAsync(repository, "rm", "-q", "moddel.txt");
        await WriteAsync(repository, "delmod.txt", "changed topic\n");
        await environment.GitAsync(repository, "mv", "ren.txt", "ren-topic.txt");
        await environment.GitAsync(repository, "mv", "rr.txt", "rr-topic.txt");
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), [0, 1, (byte)'t']);
        await environment.GitAsync(repository, "add", "-A");
        await environment.GitAsync(repository, "commit", "-q", "-m", "topic");

        await environment.GitAsync(repository, "checkout", "-q", "main");
        await MergeExpectingConflictAsync(environment.Runner, repository);
        return repository;
    }

    internal static async Task MergeExpectingConflictAsync(GitRunner runner, string repository)
    {
        var merge = await runner.RunAsync(new GitInvocation(repository, ["merge", "topic"]) { IsRead = false });
        Assert.Equal(1, merge.ExitCode);
    }

    [Fact]
    public async Task Every_kind_of_conflict_is_listed_with_the_stages_it_has()
    {
        var repository = await ConflictedMergeAsync(_environment);

        var files = await GitConflicts.ListAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                new ConflictFile("addadd.txt", false, true, true),
                new ConflictFile("bin.dat", true, true, true),
                new ConflictFile("delmod.txt", true, false, true),
                new ConflictFile("moddel.txt", true, true, false),
                new ConflictFile("ren-topic.txt", true, false, true),
                new ConflictFile("rr-main.txt", false, true, false),
                new ConflictFile("rr-topic.txt", false, false, true),
                new ConflictFile("rr.txt", true, false, false),
                new ConflictFile("text.txt", true, true, true),
            },
            files
        );
    }

    [Fact]
    public async Task The_listed_stages_match_the_index()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        foreach (var file in await GitConflicts.ListAsync(_environment.Runner, layout))
        {
            var stages = await GitConflicts.ReadStagesAsync(_environment.Runner, layout, file.Path);
            Assert.Equal(
                (file.Path, file.HasBase, file.HasOurs, file.HasTheirs),
                (file.Path, stages.Base is not null, stages.Ours is not null, stages.Theirs is not null)
            );
        }
    }

    [Fact]
    public async Task Stages_hold_each_sides_bytes()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var text = await GitConflicts.ReadStagesAsync(_environment.Runner, layout, "text.txt");
        var binary = await GitConflicts.ReadStagesAsync(_environment.Runner, layout, "bin.dat");

        Assert.Equal("one\ntwo\nthree\n", Encoding.UTF8.GetString(text.Base!));
        Assert.Equal("one\nTWO main\nthree\n", Encoding.UTF8.GetString(text.Ours!));
        Assert.Equal("one\nTWO topic\nthree\n", Encoding.UTF8.GetString(text.Theirs!));
        Assert.Equal(new byte[] { 0, 1, (byte)'t' }, binary.Theirs);
    }

    [Fact]
    public async Task A_path_without_a_conflict_is_refused()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);
        await WriteAsync(repository, "clean.txt", "clean\n");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.ReadStagesAsync(_environment.Runner, layout, "clean.txt")
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "nothing-here.txt")
        );
    }

    [Fact]
    public async Task A_text_conflict_becomes_common_and_conflict_regions()
    {
        var repository = await ConflictedMergeAsync(_environment);

        var document = await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "text.txt");

        Assert.Equal(("text.txt", "\n"), (document.Path, document.LineEnding));
        Assert.Equal(
            new[]
            {
                (ConflictRegionKind.Common, "one", "one", "one"),
                (ConflictRegionKind.Conflict, "TWO main", "two", "TWO topic"),
                (ConflictRegionKind.Common, "three", "three", "three"),
            },
            Shape(document.Regions)
        );
    }

    [Fact]
    public async Task Add_add_and_modify_delete_conflicts_are_one_whole_file_region()
    {
        var repository = await ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var addAdd = await GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "addadd.txt");
        var modifiedHere = await GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "moddel.txt");
        var modifiedThere = await GitConflicts.BuildDocumentAsync(_environment.Runner, layout, "delmod.txt");

        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "main", "", "topic") }, Shape(addAdd.Regions));
        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "changed main", "keep", "") }, Shape(modifiedHere.Regions));
        Assert.Equal(new[] { (ConflictRegionKind.Conflict, "", "keep", "changed topic") }, Shape(modifiedThere.Regions));
    }

    [Fact]
    public async Task A_binary_conflict_has_no_text_document()
    {
        var repository = await ConflictedMergeAsync(_environment);

        var error = await Assert.ThrowsAsync<BinaryConflictException>(async () =>
            await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "bin.dat")
        );

        Assert.Equal("bin.dat", error.Path);
    }

    [Fact]
    public async Task Changes_on_one_side_merge_and_content_that_looks_like_markers_stays_content()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "a\n=======\nc\n<<<<<<< ours\ne\n", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "A\n=======\nc main\n<<<<<<< ours\ne\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "a\n=======\nc topic\n<<<<<<< ours\nE\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await MergeExpectingConflictAsync(_environment.Runner, repository);

        var document = await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "f.txt");

        Assert.Equal(
            new[]
            {
                (ConflictRegionKind.Common, "A|=======", "A|=======", "A|======="),
                (ConflictRegionKind.Conflict, "c main", "c", "c topic"),
                (ConflictRegionKind.Common, "<<<<<<< ours|E", "<<<<<<< ours|E", "<<<<<<< ours|E"),
            },
            Shape(document.Regions)
        );
    }

    [Fact]
    public async Task A_file_committed_with_crlf_reads_without_carriage_returns()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "one\r\ntwo\r\nthree\r\n", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "one\r\nTWO main\r\nthree\r\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "one\r\nTWO topic\r\nthree\r\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await MergeExpectingConflictAsync(_environment.Runner, repository);

        var document = await GitConflicts.BuildDocumentAsync(_environment.Runner, await LayoutAsync(repository), "f.txt");

        Assert.Equal("\r\n", document.LineEnding);
        Assert.Equal((ConflictRegionKind.Conflict, "TWO main", "two", "TWO topic"), Shape(document.Regions)[1]);
    }

    [Fact]
    public async Task Under_autocrlf_the_line_ending_is_the_work_trees()
    {
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );
        var repository = await _environment.InitRepositoryAsync("repo");
        // Every step runs under core.autocrlf=true: a run without it would see the CRLF work tree as modified.
        async Task GitAsync(params string[] arguments)
        {
            var run = await runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
            Assert.True(run.Success, run.StandardError);
        }
        async Task CommitAsync(string content, string message)
        {
            await WriteAsync(repository, "f.txt", content);
            await GitAsync("add", "f.txt");
            await GitAsync("commit", "-q", "-m", message);
        }
        await CommitAsync("one\r\ntwo\r\n", "base");
        await GitAsync("branch", "topic");
        await CommitAsync("one\r\nTWO main\r\n", "main");
        await GitAsync("checkout", "-q", "topic");
        await CommitAsync("one\r\nTWO topic\r\n", "topic");
        await GitAsync("checkout", "-q", "main");
        await MergeExpectingConflictAsync(runner, repository);
        var layout = await LayoutAsync(repository, runner);

        var stages = await GitConflicts.ReadStagesAsync(runner, layout, "f.txt");
        var document = await GitConflicts.BuildDocumentAsync(runner, layout, "f.txt");

        Assert.Equal("one\nTWO main\n", Encoding.UTF8.GetString(stages.Ours!));
        Assert.Equal("\r\n", document.LineEnding);
        Assert.Equal((ConflictRegionKind.Conflict, "TWO main", "two", "TWO topic"), Shape(document.Regions)[1]);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitConflictsTests`
Expected: build fails with CS0103 (`GitConflicts` does not exist in the current context).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Conflicts/GitConflicts.cs`:

```csharp
using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Status;

namespace Darkraise.Git.Conflicts;

public static class GitConflicts
{
    // The conflicted entries of git status, in its order. Which stages exist follows from the two sides' codes:
    // AA has no base, DU and UA no ours, UD and AU no theirs, DD only a base.
    public static async Task<IReadOnlyList<ConflictFile>> ListAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);

        var status = await GitStatus
            .ReadAsync(runner, layout, new StatusOptions { IncludeUntracked = false }, cancellationToken)
            .ConfigureAwait(false);
        var files = new List<ConflictFile>();
        foreach (var entry in status.Entries)
        {
            if (!entry.IsConflicted)
                continue;
            var ours = entry.Index & ~FileState.Unmerged;
            var theirs = entry.WorkTree & ~FileState.Unmerged;
            files.Add(
                new ConflictFile(
                    entry.Path,
                    HasBase: ours != FileState.Added && theirs != FileState.Added,
                    HasOurs: ours == FileState.Added || (ours == FileState.None && theirs != FileState.Added),
                    HasTheirs: theirs == FileState.Added || (theirs == FileState.None && ours != FileState.Added)
                )
            );
        }
        return files;
    }

    // The raw blob of each index stage. Throws InvalidOperationException when the path is not conflicted.
    public static async Task<ConflictStages> ReadStagesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var stages = await ReadIndexStagesAsync(runner, layout, path, cancellationToken).ConfigureAwait(false);
        if (stages.Count == 0)
            throw new InvalidOperationException($"'{path}' is not conflicted.");

        return new ConflictStages(
            await ReadStageAsync(runner, layout, stages, 1, cancellationToken).ConfigureAwait(false),
            await ReadStageAsync(runner, layout, stages, 2, cancellationToken).ConfigureAwait(false),
            await ReadStageAsync(runner, layout, stages, 3, cancellationToken).ConfigureAwait(false)
        );
    }

    // Regions come from `git merge-file --diff3` over the three stages, so the user's merge.conflictStyle and any
    // edits to the conflicted file do not matter. A missing stage gives one whole-file conflict. The line ending is
    // the one the conflicted work-tree file uses (git wrote it through core.autocrlf and eol attributes), else the
    // stages'. Throws BinaryConflictException for binary content.
    public static async Task<ConflictDocument> BuildDocumentAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken = default
    )
    {
        var stages = await ReadStagesAsync(runner, layout, path, cancellationToken).ConfigureAwait(false);
        if (ConflictDocumentBuilder.IsBinary(stages))
            throw new BinaryConflictException(path);

        var regions = stages is { Base: not null, Ours: not null, Theirs: not null }
            ? await MergeAsync(runner, layout, path, stages, cancellationToken).ConfigureAwait(false)
            : ConflictDocumentBuilder.WholeFile(stages);
        var sample =
            await ReadWorkTreeFileAsync(layout, path, cancellationToken).ConfigureAwait(false)
            ?? [.. stages.Ours ?? [], .. stages.Theirs ?? [], .. stages.Base ?? []];
        return new ConflictDocument(path, regions, ConflictDocumentBuilder.DetectLineEnding(sample));
    }

    // ls-files -u prints "<mode> <sha> <stage>\t<path>" per stage; a literal pathspec still matches files below a
    // directory of that name, so only the exact path counts.
    private static async Task<Dictionary<int, string>> ReadIndexStagesAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken
    )
    {
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, ["ls-files", "-u", "-z", "--", ":(literal)" + path]),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!run.Success)
            throw new GitCommandException(run);

        var stages = new Dictionary<int, string>();
        foreach (var record in Encoding.UTF8.GetString(run.StandardOutput).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = record.IndexOf('\t');
            if (tab < 0 || record[(tab + 1)..] != path)
                continue;
            var fields = record[..tab].Split(' ');
            if (fields.Length == 3 && int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var stage))
                stages[stage] = fields[1];
        }
        return stages;
    }

    private static async Task<byte[]?> ReadStageAsync(
        GitRunner runner,
        RepositoryLayout layout,
        Dictionary<int, string> stages,
        int stage,
        CancellationToken cancellationToken
    )
    {
        if (!stages.TryGetValue(stage, out var sha))
            return null;
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, ["cat-file", "blob", sha]), cancellationToken)
            .ConfigureAwait(false);
        return run.Success ? run.StandardOutput : throw new GitCommandException(run);
    }

    // git merge-file needs files; they go to a private temporary directory that is removed afterwards.
    private static async Task<IReadOnlyList<ConflictRegion>> MergeAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        ConflictStages stages,
        CancellationToken cancellationToken
    )
    {
        var directory = Path.Combine(Path.GetTempPath(), "darkraise-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var ours = Path.Combine(directory, "ours");
            var @base = Path.Combine(directory, "base");
            var theirs = Path.Combine(directory, "theirs");
            await File.WriteAllBytesAsync(ours, stages.Ours!, cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(@base, stages.Base!, cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(theirs, stages.Theirs!, cancellationToken).ConfigureAwait(false);

            var markerSize = ConflictDocumentBuilder.MarkerSize(stages);
            string[] arguments =
            [
                "merge-file",
                "-p",
                "--diff3",
                "--marker-size=" + markerSize.ToString(CultureInfo.InvariantCulture),
                "-L",
                ConflictDocumentBuilder.OursLabel,
                "-L",
                ConflictDocumentBuilder.BaseLabel,
                "-L",
                ConflictDocumentBuilder.TheirsLabel,
                "--end-of-options",
                ours,
                @base,
                theirs,
            ];
            var run = await runner
                .RunAsync(new GitInvocation(layout.CommandDirectory, arguments), cancellationToken)
                .ConfigureAwait(false);
            // The exit code counts conflicts (0 when clean); a negative result, such as refusing binary content
            // that LooksBinary let through (UTF-16 text), comes back as 255.
            if (run.ExitCode is < 0 or > 127)
            {
                throw run.StandardError.Contains("Cannot merge binary files", StringComparison.Ordinal)
                    ? new BinaryConflictException(path)
                    : new GitCommandException(run);
            }
            return ConflictDocumentBuilder.ParseMerged(TextDecoding.Decode(run.StandardOutput), markerSize);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A scanner or indexer holding a file open must not turn a finished merge into a failure; the
                // directory is in the temp folder and holds only copies of index blobs.
            }
        }
    }

    private static async Task<byte[]?> ReadWorkTreeFileAsync(
        RepositoryLayout layout,
        string path,
        CancellationToken cancellationToken
    )
    {
        if (layout.WorkTree is null)
            return null;
        try
        {
            return await File.ReadAllBytesAsync(Path.Combine(layout.WorkTree, path), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitConflictsTests`
Expected: PASS, 10 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Conflicts/GitConflicts.cs tests/Darkraise.Tests/Git/GitConflictsTests.cs
git add src/Darkraise/Git/Conflicts/GitConflicts.cs tests/Darkraise.Tests/Git/GitConflictsTests.cs
git commit -m "feat(git): list conflicts and build their documents"
```

---

### Task 11: Resolving conflicts

**Files:**
- Modify: `src/Darkraise/Git/Conflicts/GitConflicts.cs` (three methods before `ReadIndexStagesAsync`)
- Test: `tests/Darkraise.Tests/Git/GitConflictResolutionTests.cs`

**Interfaces:**
- Consumes: Task 10's `GitConflicts` (its private `ReadIndexStagesAsync`) and test helpers; `ConflictRegionKind` (Task 9); F4's `PathspecArguments`, `GitOperationResult`, `GitIsolation.ExtraConfig`; F3's `OperationStateReader`; F0's `GitTestEnvironment` (Contracts)
- Produces: `GitConflicts.ResolveAsync`, `TakeSideAsync` (Contracts, Tasks 10 and 11)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2 (work-tree data): both methods overwrite the conflicted file, which may hold the user's partial edits, and taking a side that deleted the file deletes it. The host confirms before calling them; here the tests pin that only the named path changes.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitConflictResolutionTests.cs`:

```csharp
using System.Text;
using Darkraise.Git.Conflicts;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitConflictResolutionTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string repository, GitRunner? runner = null)
    {
        var open = await RepositoryLocator.OpenAsync(runner ?? _environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    private async Task<string> UnmergedAsync(string repository, string path) =>
        await _environment.GitAsync(repository, "ls-files", "-u", "--", path);

    [Fact]
    public async Task Taking_a_side_keeps_that_version_and_ends_the_conflict()
    {
        var repository = await GitConflictsTests.ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var ours = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "text.txt", ours: true);
        var theirs = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "addadd.txt", ours: false);
        var binary = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "bin.dat", ours: false);

        Assert.True(ours.Success, ours.Run.StandardError);
        Assert.True(theirs.Success, theirs.Run.StandardError);
        Assert.True(binary.Success, binary.Run.StandardError);
        Assert.Equal("one\nTWO main\nthree\n", await File.ReadAllTextAsync(Path.Combine(repository, "text.txt")));
        Assert.Equal("one\nTWO main\nthree", await _environment.GitAsync(repository, "show", ":text.txt"));
        Assert.Equal("topic\n", await File.ReadAllTextAsync(Path.Combine(repository, "addadd.txt")));
        Assert.Equal(new byte[] { 0, 1, (byte)'t' }, await File.ReadAllBytesAsync(Path.Combine(repository, "bin.dat")));
        Assert.Equal("", await UnmergedAsync(repository, "text.txt"));
        Assert.Equal("", await UnmergedAsync(repository, "addadd.txt"));
        Assert.Equal("", await UnmergedAsync(repository, "bin.dat"));
    }

    [Fact]
    public async Task Taking_the_side_that_deleted_the_file_deletes_it()
    {
        var repository = await GitConflictsTests.ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var theirs = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "moddel.txt", ours: false);
        var ours = await GitConflicts.TakeSideAsync(_environment.Runner, layout, "delmod.txt", ours: true);

        Assert.True(theirs.Success, theirs.Run.StandardError);
        Assert.True(ours.Success, ours.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(repository, "moddel.txt")));
        Assert.False(File.Exists(Path.Combine(repository, "delmod.txt")));
        Assert.Equal("", await _environment.GitAsync(repository, "ls-files", "--", "moddel.txt", "delmod.txt"));
    }

    [Fact]
    public async Task A_path_without_a_conflict_is_refused()
    {
        var repository = await GitConflictsTests.ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitConflicts.TakeSideAsync(_environment.Runner, layout, "no-such-file.txt", ours: true)
        );
    }

    [Fact]
    public async Task Resolved_content_is_written_and_staged()
    {
        var repository = await GitConflictsTests.ConflictedMergeAsync(_environment);
        var layout = await LayoutAsync(repository);

        var result = await GitConflicts.ResolveAsync(
            _environment.Runner,
            layout,
            "text.txt",
            Encoding.UTF8.GetBytes("one\nTWO both\nthree\n")
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("one\nTWO both\nthree\n", await File.ReadAllTextAsync(Path.Combine(repository, "text.txt")));
        Assert.Equal("one\nTWO both\nthree", await _environment.GitAsync(repository, "show", ":text.txt"));
        Assert.Equal("", await UnmergedAsync(repository, "text.txt"));
    }

    [Fact]
    public async Task Once_every_path_is_resolved_the_merge_can_be_committed()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "base\n", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "main\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "f.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await GitConflictsTests.MergeExpectingConflictAsync(_environment.Runner, repository);
        var layout = await LayoutAsync(repository);

        var resolved = await GitConflicts.ResolveAsync(_environment.Runner, layout, "f.txt", "main and topic\n"u8.ToArray());
        await _environment.GitAsync(repository, "commit", "-q", "--no-edit");

        Assert.True(resolved.Success, resolved.Run.StandardError);
        Assert.Empty(await GitConflicts.ListAsync(_environment.Runner, layout));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("main and topic", await _environment.GitAsync(repository, "show", "HEAD:f.txt"));
    }

    [Fact]
    public async Task A_resolution_joined_with_the_documents_line_ending_keeps_the_work_trees_crlf()
    {
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );
        var repository = await _environment.InitRepositoryAsync("repo");
        async Task GitAsync(params string[] arguments)
        {
            var run = await runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
            Assert.True(run.Success, run.StandardError);
        }
        async Task CommitAsync(string content, string message)
        {
            await GitConflictsTests.WriteAsync(repository, "f.txt", content);
            await GitAsync("add", "f.txt");
            await GitAsync("commit", "-q", "-m", message);
        }
        await CommitAsync("one\r\ntwo\r\n", "base");
        await GitAsync("branch", "topic");
        await CommitAsync("one\r\nTWO main\r\n", "main");
        await GitAsync("checkout", "-q", "topic");
        await CommitAsync("one\r\nTWO topic\r\n", "topic");
        await GitAsync("checkout", "-q", "main");
        await GitConflictsTests.MergeExpectingConflictAsync(runner, repository);
        var layout = await LayoutAsync(repository, runner);
        var document = await GitConflicts.BuildDocumentAsync(runner, layout, "f.txt");
        var lines = document.Regions.SelectMany(region => region.Kind == ConflictRegionKind.Common ? region.Ours : region.Theirs);

        var result = await GitConflicts.ResolveAsync(
            runner,
            layout,
            "f.txt",
            Encoding.UTF8.GetBytes(string.Concat(lines.Select(line => line + document.LineEnding)))
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("one\r\nTWO topic\r\n", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));
        var staged = await runner.RunAsync(new GitInvocation(repository, ["cat-file", "blob", ":f.txt"]));
        Assert.Equal("one\nTWO topic\n", staged.OutputText);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitConflictResolutionTests`
Expected: build fails with CS0117 (`GitConflicts` does not contain a definition for `TakeSideAsync`).

- [ ] **Step 3: Check the anchor**

Run: `grep -cF '    // ls-files -u prints "<mode> <sha> <stage>' src/Darkraise/Git/Conflicts/GitConflicts.cs; grep -c 'ResolveAsync' src/Darkraise/Git/Conflicts/GitConflicts.cs`
Expected: `1`, then `0`. Anything else means Task 10's file differs from its plan: stop and report it.

- [ ] **Step 4: Add resolution**

In `src/Darkraise/Git/Conflicts/GitConflicts.cs`, directly before the comment line that starts `    // ls-files -u prints "<mode> <sha> <stage>` (the comment above the private `ReadIndexStagesAsync`), insert:

```csharp
    // Writes the resolved content to the work tree as given (the host joins lines with the document's LineEnding)
    // and stages it, which ends the conflict for that path.
    public static async Task<GitOperationResult> ResolveAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        byte[] content,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(content);
        var workTree = layout.WorkTree ?? throw new InvalidOperationException("A bare repository has no work tree.");

        var file = Path.Combine(workTree, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, content, cancellationToken).ConfigureAwait(false);
        return await RunWithPathAsync(runner, layout, ["add"], path, cancellationToken).ConfigureAwait(false);
    }

    // Keeps one side's version: checkout --ours/--theirs, then add. When that side deleted the file, the
    // resolution is the deletion (git rm), since git has no version to check out.
    public static async Task<GitOperationResult> TakeSideAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string path,
        bool ours,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var stages = await ReadIndexStagesAsync(runner, layout, path, cancellationToken).ConfigureAwait(false);
        if (stages.Count == 0)
            throw new InvalidOperationException($"'{path}' is not conflicted.");
        if (!stages.ContainsKey(ours ? 2 : 3))
            return await RunWithPathAsync(runner, layout, ["rm", "-q"], path, cancellationToken).ConfigureAwait(false);

        var checkout = await RunWithPathAsync(runner, layout, ["checkout", ours ? "--ours" : "--theirs"], path, cancellationToken)
            .ConfigureAwait(false);
        if (!checkout.Success)
            return checkout;
        return await RunWithPathAsync(runner, layout, ["add"], path, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<GitOperationResult> RunWithPathAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string[] command,
        string path,
        CancellationToken cancellationToken
    )
    {
        var (pathspec, input) = PathspecArguments.Build([path]);
        var run = await runner
            .RunAsync(
                new GitInvocation(layout.CommandDirectory, [.. command, .. pathspec]) { IsRead = false, StandardInput = input },
                cancellationToken
            )
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

```

- [ ] **Step 5: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.GitConflictResolutionTests
tools/test.sh Darkraise.Tests.Git.GitConflictsTests
```

Expected: PASS, 6 tests; then Task 10's tests still PASS, 10 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Conflicts/GitConflicts.cs tests/Darkraise.Tests/Git/GitConflictResolutionTests.cs
git add src/Darkraise/Git/Conflicts/GitConflicts.cs tests/Darkraise.Tests/Git/GitConflictResolutionTests.cs
git commit -m "feat(git): resolve conflicts by content or side"
```

---

### Task 12: Bisect

**Files:**
- Create: `src/Darkraise/Git/Bisect/GitBisect.cs`
- Test: `tests/Darkraise.Tests/Git/GitBisectTests.cs`

**Interfaces:**
- Consumes: F4's `GitOperationResult`; F3's `OperationStateReader`, `OperationKind`; F0's `GitRunner`, `GitInvocation`, `RepositoryLayout`, `GitTestEnvironment` (Contracts)
- Produces: `BisectMark`, `GitBisect` (Contracts, Task 12)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitBisectTests.cs`:

```csharp
using Darkraise.Git.Bisect;
using Darkraise.Git.Errors;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitBisectTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // c1 to c8 on main; c5 adds bug.txt, so every commit from c5 on is bad.
    private async Task<(string Repository, RepositoryLayout Layout, string[] Commits)> HistoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var commits = new string[8];
        for (var i = 1; i <= 8; i++)
        {
            if (i == 5)
            {
                await File.WriteAllTextAsync(Path.Combine(repository, "bug.txt"), "bug\n");
                await _environment.GitAsync(repository, "add", "bug.txt");
            }
            commits[i - 1] = await _environment.CommitFileAsync(repository, "n.txt", $"{i}\n", $"c{i}");
        }
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout, commits);
    }

    [Fact]
    public async Task A_session_finds_the_first_bad_commit_and_reset_returns_to_the_branch()
    {
        var (repository, layout, commits) = await HistoryAsync();

        var start = await GitBisect.StartAsync(_environment.Runner, layout, commits[7], commits[0]);
        var during = OperationStateReader.Read(layout);
        GitOperationResult mark;
        var steps = 0;
        do
        {
            var bad = File.Exists(Path.Combine(repository, "bug.txt"));
            mark = await GitBisect.MarkAsync(_environment.Runner, layout, bad ? BisectMark.Bad : BisectMark.Good);
            Assert.True(mark.Success, mark.Run.StandardError);
            Assert.True(++steps < 10, "bisect did not converge");
        } while (!mark.Run.OutputText.Contains("is the first bad commit", StringComparison.Ordinal));
        var reset = await GitBisect.ResetAsync(_environment.Runner, layout);

        Assert.True(start.Success, start.Run.StandardError);
        Assert.Equal((OperationKind.Bisect, "main"), (during.Kind, during.HeadName));
        Assert.StartsWith($"{commits[4]} is the first bad commit", mark.Run.OutputText);
        Assert.True(reset.Success, reset.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal("main", await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.Equal(commits[7], await _environment.GitAsync(repository, "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task Marking_a_named_revision_narrows_the_range()
    {
        var (repository, layout, commits) = await HistoryAsync();
        await GitBisect.StartAsync(_environment.Runner, layout, commits[7], commits[0]);

        var good = await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Good, commits[3]);
        var bad = await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Bad, commits[5]);
        var last = File.Exists(Path.Combine(repository, "bug.txt"))
            ? await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Bad)
            : await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Good);

        Assert.True(good.Success, good.Run.StandardError);
        Assert.True(bad.Success, bad.Run.StandardError);
        Assert.StartsWith($"{commits[4]} is the first bad commit", last.Run.OutputText);
        await GitBisect.ResetAsync(_environment.Runner, layout);
    }

    [Fact]
    public async Task Skipping_moves_to_another_commit()
    {
        var (repository, layout, commits) = await HistoryAsync();
        await GitBisect.StartAsync(_environment.Runner, layout, commits[7], commits[0]);
        var before = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var skip = await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Skip);

        Assert.True(skip.Success, skip.Run.StandardError);
        Assert.NotEqual(before, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
        Assert.Equal(OperationKind.Bisect, OperationStateReader.Read(layout).Kind);
        await GitBisect.ResetAsync(_environment.Runner, layout);
    }

    [Fact]
    public async Task Marking_without_a_session_fails()
    {
        var (_, layout, _) = await HistoryAsync();

        var result = await GitBisect.MarkAsync(_environment.Runner, layout, BisectMark.Good);

        Assert.False(result.Success);
        Assert.Contains("git bisect start", result.Run.StandardError + result.Run.OutputText);
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitBisectTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Bisect` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Bisect/GitBisect.cs`:

```csharp
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Bisect;

public enum BisectMark
{
    Good,
    Bad,
    Skip,
}

// Each step checks out the next commit to test; OperationStateReader reports Bisect until ResetAsync. git prints
// "<sha> is the first bad commit" on stdout once the answer is known. bisect has no --end-of-options, so the
// revisions of StartAsync are closed with "--".
public static class GitBisect
{
    public static Task<GitOperationResult> StartAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string bad,
        string good,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(bad);
        ArgumentException.ThrowIfNullOrEmpty(good);
        return RunAsync(runner, layout, ["bisect", "start", bad, good, "--"], cancellationToken);
    }

    // Marks the commit checked out now, or revision when given.
    public static Task<GitOperationResult> MarkAsync(
        GitRunner runner,
        RepositoryLayout layout,
        BisectMark mark,
        string? revision = null,
        CancellationToken cancellationToken = default
    )
    {
        var term = mark switch
        {
            BisectMark.Good => "good",
            BisectMark.Bad => "bad",
            BisectMark.Skip => "skip",
            _ => throw new ArgumentOutOfRangeException(nameof(mark), mark, null),
        };
        string[] arguments = revision is null ? ["bisect", term] : ["bisect", term, revision];
        return RunAsync(runner, layout, arguments, cancellationToken);
    }

    // Ends the session and checks out the branch or commit bisect started from.
    public static Task<GitOperationResult> ResetAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken = default
    ) => RunAsync(runner, layout, ["bisect", "reset"], cancellationToken);

    private static async Task<GitOperationResult> RunAsync(
        GitRunner runner,
        RepositoryLayout layout,
        string[] arguments,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false }, cancellationToken)
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitBisectTests`
Expected: PASS, 4 tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Bisect/GitBisect.cs tests/Darkraise.Tests/Git/GitBisectTests.cs
git add src/Darkraise/Git/Bisect tests/Darkraise.Tests/Git/GitBisectTests.cs
git commit -m "feat(git): run bisect sessions"
```

---

### Task 13: Undo entries from the reflogs

**Files:**
- Create: `src/Darkraise/Git/Undo/GitUndo.cs`
- Test: `tests/Darkraise.Tests/Git/GitUndoReadTests.cs`

**Interfaces:**
- Consumes: F5's `GitReflog`, `ReflogEntry` as Task 1 pinned them; F0's `RefStore`, `RefSnapshot`, `HeadState`; F3's `OperationStateReader`; F0's `GitTestEnvironment` (Contracts)
- Produces: `UndoKind`, `UndoEntry`, `GitUndo.ReadAsync`, `GitUndo.Classify` (Contracts, Tasks 13 and 14)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Executor:** codex gpt-6-sol / high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

The walk keeps track of the branch HEAD was on at each HEAD-reflog entry, so a reset or amend undoes on the branch it moved even after the user switched branches. Task 14 extends this file.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitUndoReadTests.cs`:

```csharp
using Darkraise.Git.Layout;
using Darkraise.Git.Undo;

namespace Darkraise.Tests.Git;

public sealed class GitUndoReadTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string repository)
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    private Task<string> ShaAsync(string repository, string revision = "HEAD") =>
        _environment.GitAsync(repository, "rev-parse", revision);

    private static (UndoKind, string, string, string, string)[] Shape(IEnumerable<UndoEntry> entries) =>
        [.. entries.Select(entry => (entry.Kind, entry.Reference, entry.RestoreTarget, entry.ResultSha, entry.Description))];

    // Reflog messages git 2.53 wrote in the 2026-10-06 probes.
    [Theory]
    [InlineData("reset: moving to HEAD~1", UndoKind.Reset)]
    [InlineData("commit (amend): one amended", UndoKind.Amend)]
    [InlineData("merge topic: Fast-forward", UndoKind.Merge)]
    [InlineData("merge topic: Merge made by the 'ort' strategy.", UndoKind.Merge)]
    [InlineData("commit (merge): Merge branch 'topic'", UndoKind.Merge)]
    [InlineData("pull: Fast-forward", UndoKind.Merge)]
    [InlineData("pull origin main: Merge made by the 'ort' strategy.", UndoKind.Merge)]
    [InlineData("commit: two", null)]
    [InlineData("commit (initial): base", null)]
    [InlineData("cherry-pick: e1", null)]
    [InlineData("clone: from C:/work/origin", null)]
    public void Reflog_messages_are_classified(string message, UndoKind? expected)
    {
        Assert.Equal(expected, GitUndo.Classify(message));
    }

    [Fact]
    public async Task Resets_amends_merges_and_checkouts_are_listed_newest_first_with_the_branch_they_moved()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        await _environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "one amended");
        var amended = await ShaAsync(repository);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge topic", "topic");
        var merged = await ShaAsync(repository);

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            new[]
            {
                (UndoKind.Merge, "refs/heads/main", amended, merged, "merge topic: Merge made by the 'ort' strategy."),
                (UndoKind.Checkout, "HEAD", "topic", amended, "checkout: moving from topic to main"),
                (UndoKind.Checkout, "HEAD", "main", amended, "checkout: moving from main to topic"),
                (UndoKind.Amend, "refs/heads/main", first, amended, "commit (amend): one amended"),
                (UndoKind.Reset, "refs/heads/main", second, first, "reset: moving to HEAD~1"),
            },
            Shape(entries)
        );
        Assert.All(entries, entry => Assert.True(DateTimeOffset.Now - entry.When < TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public async Task A_rebase_restores_the_branch_tip_from_before_it_and_hides_its_steps()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "t1.txt", "1\n", "topic 1");
        var beforeReset = await _environment.CommitFileAsync(repository, "t2.txt", "2\n", "topic 2");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "m.txt", "m\n", "main work");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        var beforeRebase = await ShaAsync(repository);
        await _environment.GitAsync(repository, "rebase", "-q", "main");
        var rebased = await ShaAsync(repository);

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        // The reset sits between the rebase's start and the checkout before it, so only the hand-over at "start"
        // tells the walk it moved topic.
        Assert.Equal(
            new[]
            {
                (UndoKind.Rebase, "refs/heads/topic", beforeRebase, rebased, "rebase (finish): returning to refs/heads/topic"),
                (UndoKind.Reset, "refs/heads/topic", beforeReset, beforeRebase, "reset: moving to HEAD~1"),
                (UndoKind.Checkout, "HEAD", "main", beforeReset, "checkout: moving from main to topic"),
                (UndoKind.Checkout, "HEAD", "topic", baseSha, "checkout: moving from topic to main"),
                (UndoKind.Checkout, "HEAD", "main", baseSha, "checkout: moving from main to topic"),
            },
            Shape(entries)
        );
    }

    [Fact]
    public async Task A_pull_with_rebase_is_a_rebase_and_its_steps_are_not_merges()
    {
        var origin = await _environment.InitRepositoryAsync("origin");
        await _environment.CommitFileAsync(origin, "a.txt", "a\n", "base");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", origin, clone);
        await _environment.CommitFileAsync(origin, "o.txt", "o\n", "upstream");
        var local = await _environment.CommitFileAsync(clone, "l.txt", "l\n", "local");
        await _environment.GitAsync(clone, "pull", "-q", "--rebase", "origin", "main");

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(clone));

        var entry = Assert.Single(entries);
        Assert.Equal(
            (UndoKind.Rebase, "refs/heads/main", local, await ShaAsync(clone)),
            (entry.Kind, entry.Reference, entry.RestoreTarget, entry.ResultSha)
        );
        Assert.EndsWith("(finish): returning to refs/heads/main", entry.Description);
    }

    [Fact]
    public async Task Changes_that_moved_nothing_and_plain_commits_are_left_out()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "stashed\n");
        await _environment.GitAsync(repository, "stash", "-q");

        Assert.Empty(await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository)));
    }

    [Fact]
    public async Task Changes_on_a_detached_head_name_head()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");
        var detached = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "two amended");

        var entries = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.Equal(
            (UndoKind.Amend, "HEAD", detached, await ShaAsync(repository)),
            (entries[0].Kind, entries[0].Reference, entries[0].RestoreTarget, entries[0].ResultSha)
        );
        Assert.Equal((UndoKind.Checkout, "HEAD", "main"), (entries[1].Kind, entries[1].Reference, entries[1].RestoreTarget));
    }

    [Fact]
    public async Task The_list_stops_at_max_count_and_an_unborn_branch_has_none()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        for (var i = 0; i < 3; i++)
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"b{i}");
            await _environment.GitAsync(repository, "checkout", "-q", "main");
        }
        var empty = await _environment.InitRepositoryAsync("empty");

        var limited = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository), maxCount: 2);
        var none = await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(empty));

        Assert.Equal(2, limited.Count);
        Assert.Empty(none);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await GitUndo.ReadAsync(_environment.Runner, await LayoutAsync(repository), maxCount: 0)
        );
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitUndoReadTests`
Expected: build fails with CS0234 (the namespace `Darkraise.Git.Undo` does not exist).

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Git/Undo/GitUndo.cs`:

```csharp
using System.Text.RegularExpressions;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Reflog;
using Darkraise.Git.Refs;
using Darkraise.Git.State;

namespace Darkraise.Git.Undo;

// BranchDelete, Discard and StashDrop come from the host's own backup log; ReadAsync produces the other five.
public enum UndoKind
{
    Reset,
    Rebase,
    Merge,
    Amend,
    Checkout,
    BranchDelete,
    Discard,
    StashDrop,
}

// Reference is "HEAD" (a checkout, or a change made on a detached HEAD) or the branch the change moved
// ("refs/heads/<name>"). RestoreTarget is the commit that ref held before, or for a checkout the branch name or
// commit HEAD left. ResultSha is where the change left Reference. Description is git's reflog message.
public sealed record UndoEntry(
    UndoKind Kind,
    string Description,
    string Reference,
    string RestoreTarget,
    string ResultSha,
    DateTimeOffset When
);

public static partial class GitUndo
{
    private const string HeadsPrefix = "refs/heads/";

    // Walks the HEAD reflog newest first and keeps track of the branch HEAD was on at each entry: a checkout means
    // the entries before it ran on the branch it left, and a rebase runs on a detached HEAD between its start and its
    // finish. A rebase's restore target is the branch's tip before the rebase, read from the branch's own reflog.
    // Entries that changed nothing (stash's "reset: moving to HEAD") and plain commits are left out. Bisect's steps
    // are listed as ordinary checkouts; UndoAsync refuses them while the session is still in progress.
    public static async Task<IReadOnlyList<UndoEntry>> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        int maxCount = 50,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);

        var refs = await RefStore.ReadAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        if (refs.Head.IsUnborn)
            return [];

        var readCount = Math.Max(200, maxCount * 4);
        var log = await GitReflog.ReadAsync(runner, layout, "HEAD", readCount, cancellationToken).ConfigureAwait(false);
        var operation = OperationStateReader.Read(layout);
        string? branch = refs.Head.IsDetached ? null : refs.Head.Branch;
        string? rebasing = operation.Kind == OperationKind.Rebase ? operation.HeadName : null;
        var branchLogs = new Dictionary<string, IReadOnlyList<ReflogEntry>>(StringComparer.Ordinal);
        var entries = new List<UndoEntry>();

        foreach (var entry in log)
        {
            if (entries.Count == maxCount)
                break;

            var message = entry.Message;
            var rebase = RebaseStep().Match(message);
            if (rebase.Success)
            {
                // The steps in between (pick, reword, squash, continue...) run on a detached HEAD and move no branch.
                var step = rebase.Groups["step"].Value;
                if (step is not ("start" or "finish" or "abort"))
                    continue;
                if (step == "start")
                {
                    // Before the rebase started, HEAD was on the branch it rewrote.
                    branch = rebasing;
                    rebasing = null;
                    continue;
                }

                var returning = ReturningTo().Match(rebase.Groups["rest"].Value);
                rebasing = returning.Success ? returning.Groups["branch"].Value : null;
                branch = null;
                if (step == "finish" && rebasing is not null)
                {
                    var tip = await PreRebaseTipAsync(
                            runner,
                            layout,
                            refs,
                            rebasing,
                            entry.Sha,
                            readCount,
                            branchLogs,
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    if (tip is not null && tip != entry.Sha)
                        entries.Add(new UndoEntry(UndoKind.Rebase, message, HeadsPrefix + rebasing, tip, entry.Sha, entry.When));
                }
                continue;
            }

            var checkout = Checkout().Match(message);
            if (checkout.Success)
            {
                var from = checkout.Groups["from"].Value;
                entries.Add(new UndoEntry(UndoKind.Checkout, message, "HEAD", from, entry.Sha, entry.When));
                branch = IsObjectId(from) ? null : from;
                continue;
            }

            if (Classify(message) is { } kind && !IsNone(entry.PreviousSha) && entry.PreviousSha != entry.Sha)
            {
                var reference = branch is null ? "HEAD" : HeadsPrefix + branch;
                entries.Add(new UndoEntry(kind, message, reference, entry.PreviousSha, entry.Sha, entry.When));
            }
        }

        return entries;
    }

    internal static UndoKind? Classify(string message)
    {
        if (message.StartsWith("reset: moving to ", StringComparison.Ordinal))
            return UndoKind.Reset;
        if (message.StartsWith("commit (amend): ", StringComparison.Ordinal))
            return UndoKind.Amend;
        if (message.StartsWith("commit (merge): ", StringComparison.Ordinal) || Merge().IsMatch(message))
            return UndoKind.Merge;
        return null;
    }

    // The branch reflog holds one entry for the whole rebase, "<action> (finish): refs/heads/<branch> onto <sha>",
    // whose old value is the tip before the rebase.
    private static async Task<string?> PreRebaseTipAsync(
        GitRunner runner,
        RepositoryLayout layout,
        RefSnapshot refs,
        string branch,
        string rebasedSha,
        int readCount,
        Dictionary<string, IReadOnlyList<ReflogEntry>> branchLogs,
        CancellationToken cancellationToken
    )
    {
        var reference = HeadsPrefix + branch;
        if (!refs.Refs.Any(r => r.Name == reference))
            return null;
        if (!branchLogs.TryGetValue(branch, out var log))
        {
            log = await GitReflog.ReadAsync(runner, layout, reference, readCount, cancellationToken).ConfigureAwait(false);
            branchLogs[branch] = log;
        }
        foreach (var entry in log)
        {
            if (entry.Sha == rebasedSha && BranchFinish().IsMatch(entry.Message) && !IsNone(entry.PreviousSha))
                return entry.PreviousSha;
        }
        return null;
    }

    private static bool IsObjectId(string value) => value.Length is 40 or 64 && value.All(char.IsAsciiHexDigitLower);

    // A reflog entry that created its ref has no old value: all zeros (or empty, however the reader renders it).
    private static bool IsNone(string sha) => sha.All(c => c == '0');

    // Every entry a rebase writes: "rebase (start): checkout main", "rebase (pick): subject",
    // "rebase -i (finish): returning to refs/heads/topic", "pull --rebase origin main (abort): returning to ...".
    [GeneratedRegex(@"^[^:(]*\brebase\b[^:(]* \((?<step>[^)]+)\): (?<rest>.*)$")]
    private static partial Regex RebaseStep();

    [GeneratedRegex(@"^returning to refs/heads/(?<branch>\S+)$")]
    private static partial Regex ReturningTo();

    [GeneratedRegex(@"^[^:(]*\brebase\b[^:(]* \(finish\): refs/heads/\S+ onto \S+$")]
    private static partial Regex BranchFinish();

    [GeneratedRegex(@"^checkout: moving from (?<from>\S+) to \S")]
    private static partial Regex Checkout();

    // "merge topic: Fast-forward", "merge topic: Merge made by the 'ort' strategy.", "pull: Fast-forward",
    // "pull origin main: Merge made by the 'ort' strategy."
    [GeneratedRegex(@"^(merge|pull)\b[^:]*: ")]
    private static partial Regex Merge();
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `tools/test.sh Darkraise.Tests.Git.GitUndoReadTests`
Expected: PASS, 17 tests (11 theory rows, 6 facts).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Git/Undo/GitUndo.cs tests/Darkraise.Tests/Git/GitUndoReadTests.cs
git add src/Darkraise/Git/Undo/GitUndo.cs tests/Darkraise.Tests/Git/GitUndoReadTests.cs
git commit -m "feat(git): list undoable steps from the reflogs"
```

---

### Task 14: Undoing an entry

**Files:**
- Modify: `src/Darkraise/Git/Undo/GitUndo.cs` (three members before `Classify`)
- Test: `tests/Darkraise.Tests/Git/GitUndoTests.cs`

**Interfaces:**
- Consumes: Task 13's `GitUndo`, `UndoEntry`, `UndoKind`; F4's `GitOperationResult`, `GitErrorKind`, F4's synthetic-refusal pattern; F3's `OperationStateReader`; F0's `RefStore`, `GitTestEnvironment` (Contracts)
- Produces: `GitUndo.UndoAsync` (Contracts, Tasks 13 and 14)

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Risk 2 (branches and work tree): an undo moves a branch and may rewrite work-tree files. The safety checks are git's own (`reset --keep` and `switch` refuse to overwrite local changes; `branch --force` never touches the work tree) plus refusals decided here — an operation in progress, a detached-HEAD entry after HEAD moved to a branch, and a ref that no longer exists or has moved since the step (`ResultSha`), so an undo never silently discards later work; the tests pin each.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Git/GitUndoTests.cs`:

```csharp
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Undo;

namespace Darkraise.Tests.Git;

public sealed class GitUndoTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string repository)
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    private Task<string> ShaAsync(string repository, string revision = "HEAD") =>
        _environment.GitAsync(repository, "rev-parse", revision);

    private async Task<UndoEntry> LatestAsync(RepositoryLayout layout, UndoKind kind) =>
        (await GitUndo.ReadAsync(_environment.Runner, layout)).First(entry => entry.Kind == kind);

    private async Task<GitOperationResult> UndoLatestAsync(RepositoryLayout layout, UndoKind kind) =>
        await GitUndo.UndoAsync(_environment.Runner, layout, await LatestAsync(layout, kind));

    // main: one (a.txt, k.txt) - two (a.txt changed, b.txt added), then reset back to one.
    private async Task<(string Repository, string Two)> ResetRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, "k.txt"), "k\n");
        await _environment.GitAsync(repository, "add", "k.txt");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b\n");
        await _environment.GitAsync(repository, "add", "b.txt");
        var two = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        return (repository, two);
    }

    [Fact]
    public async Task Undoing_a_reset_brings_the_commit_back_and_keeps_unrelated_local_changes()
    {
        var (repository, two) = await ResetRepositoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "k.txt"), "k edited\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "c.txt"), "untracked and unrelated\n");
        var layout = await LayoutAsync(repository);

        var result = await UndoLatestAsync(layout, UndoKind.Reset);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(two, await ShaAsync(repository));
        Assert.Equal("2\n", await File.ReadAllTextAsync(Path.Combine(repository, "a.txt")));
        Assert.Equal("k edited\n", await File.ReadAllTextAsync(Path.Combine(repository, "k.txt")));
        Assert.Equal("untracked and unrelated\n", await File.ReadAllTextAsync(Path.Combine(repository, "c.txt")));
    }

    [Fact]
    public async Task Undoing_an_amend_or_a_merge_restores_the_commit_before_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var original = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "one amended");
        var layout = await LayoutAsync(repository);

        var amend = await UndoLatestAsync(layout, UndoKind.Amend);
        var beforeMerge = await ShaAsync(repository);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge topic", "topic");
        var merge = await UndoLatestAsync(layout, UndoKind.Merge);

        Assert.True(amend.Success, amend.Run.StandardError);
        Assert.Equal(original, beforeMerge);
        Assert.True(merge.Success, merge.Run.StandardError);
        Assert.Equal(original, await ShaAsync(repository));
        Assert.False(File.Exists(Path.Combine(repository, "t.txt")));
    }

    [Fact]
    public async Task Undoing_a_rebase_puts_the_branch_back_where_it_was()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        var topic = await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "m.txt", "m\n", "main work");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.GitAsync(repository, "rebase", "-q", "main");
        var layout = await LayoutAsync(repository);

        var result = await UndoLatestAsync(layout, UndoKind.Rebase);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(topic, await ShaAsync(repository, "topic"));
        Assert.Equal("topic", await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.False(File.Exists(Path.Combine(repository, "m.txt")));
    }

    [Fact]
    public async Task Undoing_a_checkout_switches_back()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        var layout = await LayoutAsync(repository);

        var back = await UndoLatestAsync(layout, UndoKind.Checkout);
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        var detachedAgain = await UndoLatestAsync(layout, UndoKind.Checkout);

        Assert.True(back.Success, back.Run.StandardError);
        Assert.True(detachedAgain.Success, detachedAgain.Run.StandardError);
        Assert.Equal("", await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.Equal(first, await ShaAsync(repository));
    }

    [Fact]
    public async Task A_local_change_the_undo_would_overwrite_stops_it_and_nothing_changes()
    {
        var (repository, _) = await ResetRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);
        var head = await ShaAsync(repository);

        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "local edit\n");
        var modified = await GitUndo.UndoAsync(_environment.Runner, layout, entry);
        await _environment.GitAsync(repository, "checkout", "--", "a.txt");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "untracked in the way\n");
        var untracked = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.False(modified.Success);
        Assert.Contains("not uptodate", modified.Run.StandardError);
        Assert.False(untracked.Success);
        Assert.Contains("would be overwritten", untracked.Run.StandardError);
        Assert.Equal(head, await ShaAsync(repository));
        Assert.Equal("untracked in the way\n", await File.ReadAllTextAsync(Path.Combine(repository, "b.txt")));
    }

    [Fact]
    public async Task An_operation_in_progress_is_refused_without_running_git()
    {
        var (repository, _) = await ResetRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");
        await _environment.Runner.RunAsync(new GitInvocation(repository, ["merge", "topic"]) { IsRead = false });

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.False(result.Success);
        Assert.Empty(result.Run.Arguments);
        Assert.Equal("A merge is in progress; finish or abort it before undoing.", result.Run.StandardError);
    }

    [Fact]
    public async Task A_branch_that_is_not_checked_out_moves_without_touching_the_work_tree()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        var topic = await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var main = await ShaAsync(repository);
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.Equal("refs/heads/topic", entry.Reference);
        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(topic, await ShaAsync(repository, "topic"));
        Assert.Equal(main, await ShaAsync(repository));
        Assert.Equal("main", await _environment.GitAsync(repository, "branch", "--show-current"));
    }

    [Fact]
    public async Task A_detached_head_entry_is_refused_once_head_is_on_a_branch()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");
        await _environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "amended while detached");
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Amend);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.Equal("HEAD", entry.Reference);
        Assert.False(result.Success);
        Assert.Contains("HEAD is on branch 'main' now", result.Run.StandardError);
    }

    [Fact]
    public async Task Entries_from_the_hosts_backup_log_are_not_undone_here()
    {
        var (repository, two) = await ResetRepositoryAsync();
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitUndo.UndoAsync(
                _environment.Runner,
                layout,
                new UndoEntry(UndoKind.BranchDelete, "deleted topic", "refs/heads/topic", two, two, DateTimeOffset.Now)
            )
        );
    }

    [Fact]
    public async Task A_branch_that_moved_on_since_the_step_is_refused_without_running_git()
    {
        var (repository, _) = await ResetRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);
        var later = await _environment.CommitFileAsync(repository, "later.txt", "later\n", "later work");

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.False(result.Success);
        Assert.Empty(result.Run.Arguments);
        Assert.Equal("refs/heads/main has moved since this step; undo the later steps first.", result.Run.StandardError);
        Assert.Equal(later, await ShaAsync(repository));
    }

    [Fact]
    public async Task A_branch_that_no_longer_exists_is_refused_without_running_git()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);
        await _environment.GitAsync(repository, "branch", "-m", "topic", "renamed");

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.Equal("refs/heads/topic", entry.Reference);
        Assert.False(result.Success);
        Assert.Empty(result.Run.Arguments);
        Assert.Equal("refs/heads/topic no longer exists.", result.Run.StandardError);
        Assert.Equal("", await _environment.GitAsync(repository, "branch", "--list", "topic"));
    }

    public void Dispose() => _environment.Dispose();
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh Darkraise.Tests.Git.GitUndoTests`
Expected: build fails with CS0117 (`GitUndo` does not contain a definition for `UndoAsync`).

- [ ] **Step 3: Check the anchor**

Run: `grep -c '^    internal static UndoKind? Classify(string message)$' src/Darkraise/Git/Undo/GitUndo.cs`
Expected: `1`. Anything else means Task 13's file differs from its plan: stop and report it.

- [ ] **Step 4: Add the undo**

In `src/Darkraise/Git/Undo/GitUndo.cs`, directly before the line `    internal static UndoKind? Classify(string message)`, insert:

```csharp
    // Moves entry.Reference back to entry.RestoreTarget. The current branch moves with reset --keep and a checkout is
    // undone with switch; both change nothing when a local change (staged, unstaged, or an untracked file in the way)
    // would be overwritten, and git's refusal comes back as the failed result. A branch that is not checked out moves
    // with branch --force, which leaves the work tree alone. Refused without running git, as a failed result with
    // empty arguments: an operation in progress, a detached-HEAD entry once HEAD is on a branch again, and a
    // Reference that no longer exists or no longer points at ResultSha (undoing it would discard later work).
    public static async Task<GitOperationResult> UndoAsync(
        GitRunner runner,
        RepositoryLayout layout,
        UndoEntry entry,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Kind is UndoKind.BranchDelete or UndoKind.Discard or UndoKind.StashDrop)
            throw new ArgumentException(
                $"A {entry.Kind} entry comes from the host's backup log; the host restores it.",
                nameof(entry)
            );

        var operation = OperationStateReader.Read(layout);
        if (operation.Kind != OperationKind.None)
            return Refused($"A {Describe(operation.Kind)} is in progress; finish or abort it before undoing.");

        var refs = await RefStore.ReadAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        var head = refs.Head;
        var target = entry.RestoreTarget;
        string[] arguments;
        if (entry.Kind == UndoKind.Checkout)
        {
            arguments = IsObjectId(target)
                ? ["switch", "--detach", "--end-of-options", target]
                : ["switch", "--no-guess", "--end-of-options", target];
        }
        else if (entry.Reference == "HEAD")
        {
            if (!head.IsDetached)
                return Refused($"HEAD is on branch '{head.Branch}' now; this entry undoes a change made on a detached HEAD.");
            arguments = ["reset", "--keep", "--end-of-options", target];
        }
        else if (entry.Reference.StartsWith(HeadsPrefix, StringComparison.Ordinal))
        {
            var name = entry.Reference[HeadsPrefix.Length..];
            arguments =
                !head.IsDetached && head.Branch == name
                    ? ["reset", "--keep", "--end-of-options", target]
                    : ["branch", "--force", "--end-of-options", name, target];
        }
        else
        {
            throw new ArgumentException($"'{entry.Reference}' is neither HEAD nor a local branch.", nameof(entry));
        }

        var current = entry.Reference == "HEAD" ? head.Sha : refs.Refs.FirstOrDefault(r => r.Name == entry.Reference)?.Target;
        if (current is null)
            return Refused($"{entry.Reference} no longer exists.");
        if (current != entry.ResultSha)
            return Refused($"{entry.Reference} has moved since this step; undo the later steps first.");

        var run = await runner
            .RunAsync(new GitInvocation(layout.CommandDirectory, arguments) { IsRead = false }, cancellationToken)
            .ConfigureAwait(false);
        return GitOperationResult.From(run);
    }

    private static GitOperationResult Refused(string message) =>
        new(new GitRunResult([], 1, [], message, TimeSpan.Zero), GitErrorKind.Unknown);

    private static string Describe(OperationKind kind) =>
        kind switch
        {
            OperationKind.Merge => "merge",
            OperationKind.Rebase => "rebase",
            OperationKind.CherryPick => "cherry-pick",
            OperationKind.Revert => "revert",
            _ => "bisect",
        };

```

- [ ] **Step 5: Run the tests to verify they pass**

```bash
tools/test.sh Darkraise.Tests.Git.GitUndoTests
tools/test.sh Darkraise.Tests.Git.GitUndoReadTests
```

Expected: PASS, 11 tests; then Task 13's tests still PASS, 17 tests.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Git/Undo/GitUndo.cs tests/Darkraise.Tests/Git/GitUndoTests.cs
git add src/Darkraise/Git/Undo/GitUndo.cs tests/Darkraise.Tests/Git/GitUndoTests.cs
git commit -m "feat(git): undo resets, rebases, merges and checkouts"
```

---

### Task 15: Documentation and final verification

**Files:**
- Modify: `CLAUDE.md` (the `Namespaces:` line of the `### Git Utilities` section and the `` `Git` (...) `` entry of the `## Namespace Conventions` paragraph, both as plans F0 to F5 left them; one new paragraph)

**Interfaces:**
- Consumes: every earlier task; the baseline logs from Task 1
- Produces: nothing

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Add the new namespaces to CLAUDE.md**

Plans F1 to F5 also edit these two places, so append to whatever list is there instead of replacing fixed text. Run from the framework root:

```bash
python - <<'EOF'
import re
path = "CLAUDE.md"
text = open(path, encoding="utf-8").read()
added = ", `.Editing`, `.Rebase`, `.Conflicts`, `.Bisect`, `.Undo`"
utilities = re.compile(r"(Namespaces: `Darkraise\.Git\.Execution`(?:, `\.[A-Za-z]+`)*)\.")
conventions = re.compile(r"(`Git` \(`\.Execution`(?:, `\.[A-Za-z]+`)*)\)")
if len(utilities.findall(text)) != 1 or len(conventions.findall(text)) != 1:
    raise SystemExit("STOP: CLAUDE.md does not hold exactly one of each namespace list")
text = utilities.sub(lambda m: m.group(1) + added + ".", text)
text = conventions.sub(lambda m: m.group(1) + added + ")", text)
open(path, "w", encoding="utf-8", newline="\n").write(text)
print("UPDATED")
EOF
grep -n '`.Undo`' CLAUDE.md
```

Expected: `UPDATED`, then two lines: the `Namespaces:` line of `### Git Utilities` and the `## Namespace Conventions` line, each now ending its list with `` `.Editing`, `.Rebase`, `.Conflicts`, `.Bisect`, `.Undo` ``. A `STOP:` line means the earlier plans left different text: stop and report it.

Then, in `CLAUDE.md`'s `### Git Utilities` section, add this paragraph directly after the paragraph that starts with `Writes return \`GitOperationResult\`` (plan F4's; if F5 added a paragraph after it, after F5's):

```markdown
A host that edits git's to-do lists and messages runs an `EditorServer` with its `IGitEditor`, sets
`GitRunnerOptions.EditorExecutable` to its own exe and `EditorPipeName` to the server's pipe, and returns
`EditorClient.Run(args)` from `Main` when `EditorClient.IsHelperInvocation()` — checked before
`AskpassClient.IsHelperInvocation()`, since git starts the editor as `<exe> --darkraise-editor <file>` with the
askpass variables inherited. Only a `GitInvocation` with `UseEditor` reaches the bridge; every other write keeps git's
`true` editor. `GitInteractiveRebase.StartAsync`/`ContinueAsync` opt in; `RebaseTodo` parses and formats the to-do list. `GitConflicts` lists unmerged paths, builds a `ConflictDocument` from `git merge-file --diff3`, and
resolves by content or side; `GitBisect` wraps `git bisect`; `GitUndo` lists reflog steps and undoes them with
`reset --keep`, `switch` or `branch --force`, refusing when the ref has moved since the step (`UndoEntry.ResultSha`).
```

- [ ] **Step 2: Confirm no IL or AOT warnings were introduced**

Run: `tools/build.sh --warnings src/Darkraise/Darkraise.csproj`
Expected: build succeeds; no listed warning names a file under `src/Darkraise/Git/Editing/`, `Rebase/`, `Conflicts/`, `Bisect/`, `Undo/`, or `src/Darkraise/Git/Execution/GitRunnerOptions.cs` / `GitEnvironment.cs`.

- [ ] **Step 3: Run the Git tests**

Run: `tools/test.sh Darkraise.Tests.Git`
Expected: 0 failed. The `Passed:` count is the count recorded in Task 1's `baseline-git.log` plus 119 (1 + 4 + 3 + 8 + 12 + 4 + 15 + 12 + 12 + 10 + 6 + 4 + 17 + 11 for Tasks 1-14).

- [ ] **Step 4: Run the full suite and compare with the baseline**

First run the suite as a background task and wait for its completion notification before going on:

```bash
tools/test.sh > .superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5/final-test.log 2>&1
```

Then confirm the run completed, and only then compare failures with the baseline:

```bash
W=.superpowers/sdd/2026-10-05-darkraise-git-hard-cases-v0.5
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
git commit -m "docs(git): document the v0.5 hard cases"
```
